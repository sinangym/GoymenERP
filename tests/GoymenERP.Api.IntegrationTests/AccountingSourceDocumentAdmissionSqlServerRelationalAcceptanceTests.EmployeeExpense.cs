using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string AdvanceRecorder = "a7800000-0000-4000-8000-0000000000aa";
    private static readonly Guid Employee = Guid.Parse("a7800000-0000-4000-8000-0000000000e9");
    private static readonly Guid AdvanceMovement = Guid.Parse("a7800000-0000-4000-8000-000000000040");

    /// <summary>
    /// AG-078: 4,200 advanced to an employee waits for its accounts, becomes one draft that names the employee and no party, and is posted
    /// once by another person. The claim's 4,200 offset and its 800 payment are held without a draft, also when sent twice.
    /// </summary>
    [SqlServerFact]
    public async Task An_employee_advance_reaches_one_posted_journal_and_a_claim_without_its_VAT_is_held_with_its_lines()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await DeliverAdvanceAsync(run, rejected: false);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = N'employee-advance' AND ReasonCode = N'mapping_pending'"));

        await ActivateMovementMappingAsync(run,
            new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
            new { purpose = "employee-advance", mappingKey = "employee-advance", accountId = Receivable120 });
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await DeliverAdvanceAsync(run, rejected: false);
            await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200");
            await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800");
        }

        Assert.Equal(1, await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts
            WHERE DocumentKind = N'employee-advance' AND EmployeeId = '{Employee}' AND PartyId IS NULL AND FunctionalPayable = 4200 AND FunctionalVat = 0
            """));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal(2, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE Status = 1 AND RequestJson IS NOT NULL AND (
                (DocumentKind IN (N'expense-claim-offset', N'expense-claim-payment') AND ReasonCode = N'expense_department_vat_pending'
                    AND JSON_VALUE(RequestJson, '$.finance.expense.lines[0].amount') = JSON_VALUE(RequestJson, '$.documentTotals.payable')))
            """));

        // KLN-D124: the approval list asks for an employee's voucher too.
        await using (var owner = new VoucherApprovalScope(run))
        {
            var listed = await new AccountingSourceVoucherWorkInboxSourceV1(owner.Db, new(owner.Company, owner.User, owner.Authority), owner.Service, voucherOwners: new SyntheticVoucherOwner())
                .ListPendingAsync(new WorkInboxSourceContextV1(CompanyA, owner.User.UserId, "SENTETIK-employee", null), 10, CancellationToken.None);
            Assert.Equal((NativeApprovalQueueOutcomeV1.Found, 1), (listed.Outcome, listed.Items!.Count));
        }

        var id = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts");
        var posted = await ApproveVoucher(run, id, _ => Task.CompletedTask);

        Assert.Equal(("Posted", (Guid?)Employee, (Guid?)null), (posted.Status, posted.EmployeeId, posted.PartyId));
        await DeliverAdvanceAsync(run, rejected: false);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(2, await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = '{id}' AND (AccountId = '{Receivable120}' OR AccountId = '{Export601}')
            """));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    /// <summary>
    /// AG-078: three 4,200 advances are rejected: one with an open draft, one already posted, one whose rejection arrives first. The open
    /// draft closes and can no longer be approved, the posted voucher stays, the late original makes no draft; each rejection says so.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_advance_closes_its_open_draft_keeps_a_posted_voucher_and_stops_a_late_original()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run,
            new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
            new { purpose = "employee-advance", mappingKey = "employee-advance", accountId = Receivable120 });
        Guid open = Guid.NewGuid(), posted = Guid.NewGuid(), late = Guid.NewGuid();
        await DeliverAdvanceAsync(run, rejected: false, open);
        await DeliverAdvanceAsync(run, rejected: false, posted);
        await ApproveVoucher(run, await DraftOf(posted), _ => Task.CompletedTask);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var movement in new[] { open, posted, late })
            {
                await DeliverAdvanceAsync(run, rejected: true, movement);
            }
        }

        await DeliverAdvanceAsync(run, rejected: false, late);

        Assert.Equal((3, 2L), (await run.ScalarAsync<int>($"SELECT Status FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{open}'"),
            await run.ScalarAsync<long>($"SELECT Version FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{open}'")));
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT Status FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{posted}'"));
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{late}'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.source-voucher.source-rejected.v1' "
            + $"AND ActorType = N'System' AND ActorId = N'{AccountingEmployeeExpenseInboxV1.ActorId}'"));
        var closed = await DraftOf(open);
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => ApproveVoucher(run, closed, _ => Task.CompletedTask));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));

        var rows = await Waiting(run, CompanyA);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal((AccountingSourceDocumentKindsV1.EmployeeAdvance, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending),
            (row.DocumentKind, row.ReasonCode)));
        Assert.Equal((AccountingOriginalVoucherStatesV1.Closed, AccountingOriginalVoucherStatesV1.Posted, AccountingOriginalVoucherStatesV1.None),
            (State(open), State(posted), State(late)));
        Assert.Null(rows.Single(row => row.InvoiceId == late && row.FinalizedVersion == 1).OriginalVoucher);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var view = await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().FindAsync(closed);
            Assert.Equal(("Cancelled", AccountingEmployeeAdvanceRejectionV1.ClosedReason), (view!.Status, view.CancellationReason));
        }

        Assert.Empty(await Waiting(run, CompanyB));

        Task<Guid> DraftOf(Guid movement) => run.ScalarAsync<Guid>($"SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{movement}'");
        string? State(Guid movement) => rows.Single(row => row.InvoiceId == movement && row.FinalizedVersion == 2).OriginalVoucher;
    }

    /// <summary>
    /// AG-078: a 4,200 offset is separated into 3,500 expense and 700 VAT. The person who separated it cannot approve; another person posts
    /// one balanced journal. The same key answers the same draft, a second person makes none, and the other company sees nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_claim_with_its_VAT_separated_reaches_one_posted_journal_that_the_separating_person_cannot_approve()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200", department: true);
        var document = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var hash = await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions");

        // The active mapping names no account for the item and department yet: nothing is stored and the same key is sent again later.
        var waiting = await SplitClaimAsync(run, document, VoucherSplitter, "split-1", ("20", "700"));
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.MappingPending), (waiting.Resource!.Outcome, waiting.Resource.ReasonCode));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CommandName LIKE N'accounting.source-voucher.expense-vat%'"));
        await ActivateClaimMappingAsync(run);

        var drafted = await SplitClaimAsync(run, document, VoucherSplitter, "split-1", ("20", "700"));
        var again = await SplitClaimAsync(run, document, VoucherSplitter, "split-1", ("20", "700.00"));
        var second = await SplitClaimAsync(run, document, AdvanceApprover, "split-2");
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200", department: true);

        Assert.Equal(("drafted", true, drafted.Resource), (drafted.Resource!.Outcome, again.IsReplay, again.Resource));
        Assert.Equal(AccountingApiStatus.NotFound, second.Status);
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE EmployeeId = '{Employee}' AND FunctionalPayable = 4200"));
        Assert.Equal(hash, await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.source-voucher.expense-vat-split.v1' "
            + $"AND ActorType = N'User' AND ActorId = N'{VoucherSplitter}'"));
        var id = drafted.Resource.VoucherDraftId!.Value;
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync());
            Assert.Equal((id, (Guid?)VoucherSplitter), (listed.Id, listed.PreparedBy));
        }

        foreach (var refused in new[] { VoucherSplitter, Guid.Parse(AdvanceRecorder) })
        {
            await using var owner = new VoucherApprovalScope(run);
            owner.User.Actor = refused;
            Assert.Equal((AccountingApiStatus.Denied, "source_voucher_approval_refused"), await Refusal(owner.Service.ApproveAsync(id, 1, Key("split-approve"))));
        }

        var posted = await ApproveVoucher(run, id, _ => Task.CompletedTask);

        Assert.Equal(("Posted", (Guid?)Employee), (posted.Status, posted.EmployeeId));
        Assert.Equal(3, await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = '{id}' AND (
                (AccountId = '{Expense770}' AND Debit = 3500 AND Credit = 0) OR (AccountId = '{VatInput191}' AND Debit = 700 AND Credit = 0)
                OR (AccountId = '{Receivable120}' AND Debit = 0 AND Credit = 4200))
            """));
        Assert.Equal((1, 3), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"), await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines")));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));

        static async Task<(AccountingApiStatus, string?)> Refusal(Task<AccountingApiResult<AccountingSourceVoucherViewV1>> approval)
        {
            var answer = await approval;
            return (answer.Status, answer.Code);
        }
    }

    /// <summary>
    /// AG-078: an 800 claim payment wholly booked as expense is rejected while its draft is open: the draft closes and cannot be approved.
    /// Of two people who separate the same document at once one makes the draft. A payment rejected first never gets one.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_claim_payment_closes_its_open_draft_and_a_race_or_a_late_separation_makes_no_second_one()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var document = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");

        var race = await Task.WhenAll(SplitClaimAsync(run, document, VoucherSplitter, "race-1"), SplitClaimAsync(run, document, AdvanceApprover, "race-2"));

        Assert.Single(race, answer => answer.Resource?.Outcome == "drafted");
        Assert.Equal((1, 1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = N'{AccountingExpenseVatSplitRulesV1.Command}'"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = N'{AccountingExpenseVatSplitRulesV1.PreparerCommand}'")));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected, "800", rejected: true, department: true);
        }

        var id = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts");
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT Status FROM accounting.SourceDocumentVoucherDrafts"));
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => ApproveVoucher(run, id, _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        var held = Assert.Single(await Waiting(run, CompanyA));
        Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, AccountingOriginalVoucherStatesV1.Closed), (held.ReasonCode, held.OriginalVoucher));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var view = await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().FindAsync(id);
            Assert.Equal(("Cancelled", AccountingEmployeeAdvanceRejectionV1.ClosedPaymentReason), (view!.Status, view.CancellationReason));
        }

        await using var late = await Run.StartAsync(withMapping: true);
        await ActivateClaimMappingAsync(late);
        await DeliverClaimAsync(late, AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected, "800", rejected: true, department: true);
        await DeliverClaimAsync(late, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var answer = await SplitClaimAsync(late, document, VoucherSplitter, "late");
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending), (answer.Resource!.Outcome, answer.Resource.ReasonCode));
        Assert.Equal((0, 0), (await late.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"),
            await late.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CommandName LIKE N'accounting.source-voucher.expense-vat%'")));
    }

    /// <summary>
    /// AG-078: 70 VAT was entered instead of 700. The approver sends the voucher back; the document waits again, is separated as 3,500 and 700
    /// and is posted once. The preparer cannot send it back, the closed voucher cannot be approved and the same key answers the same return.
    /// </summary>
    [SqlServerFact]
    public async Task A_wrong_separation_is_sent_back_separated_again_and_posted_once_and_the_rollback_is_then_refused()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200", department: true);
        var document = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var hash = await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions");
        var wrong = (await SplitClaimAsync(run, document, VoucherSplitter, "wrong", ("20", "70"))).Resource!.VoucherDraftId!.Value;
        var guard = Assert.IsType<SqlOperation>(new AddSourceVoucherReturnsAndWeighingDifference().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        foreach (var refused in new[] { VoucherSplitter, Guid.Parse(AdvanceRecorder) })
        {
            Assert.Equal((AccountingApiStatus.Denied, "source_voucher_approval_refused"), Outcome(await ReturnAsync(run, wrong, 1, "SENTETIK", "own", refused)));
        }

        Assert.Equal(AccountingApiStatus.Invalid, (await ReturnAsync(run, wrong, 1, " ", "blank")).Status);
        var back = await ReturnAsync(run, wrong, 1, "KDV 700 olmalı", "back");
        Assert.Equal((AccountingApiStatus.Ok, null), Outcome(back));
        var again = await ReturnAsync(run, wrong, 1, "KDV 700 olmalı", "back");
        Assert.Equal((AccountingApiStatus.Ok, "Cancelled", "Geri gönderildi: KDV 700 olmalı"), (back.Status, back.Resource!.Status, back.Resource.CancellationReason));
        Assert.Equal((true, 2L), (again.IsReplay, again.Resource!.Version));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingSourceVoucherReturnRulesV1.NotReturnable), Outcome(await ReturnAsync(run, wrong, 2, "SENTETIK", "twice")));
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => ApproveVoucher(run, wrong, _ => Task.CompletedTask));
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4200", department: true);
        Assert.Equal((document, AccountingSourceDocumentAdmissionReasonsV1.ExpenseVatPending),
            Assert.Single((await Waiting(run, CompanyA)).Select(row => (row.SourceDocumentId, row.ReasonCode))));
        Assert.Equal(52670, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        var right = (await SplitClaimAsync(run, document, VoucherSplitter, "right", ("20", "700"))).Resource!.VoucherDraftId!.Value;
        await using (var owner = new VoucherApprovalScope(run))
        {
            owner.User.Actor = VoucherSplitter;
            Assert.Equal(AccountingApiStatus.Denied, (await owner.Service.ApproveAsync(right, 1, Key("own-second"))).Status);
        }

        Assert.Equal("Posted", (await ApproveVoucher(run, right, _ => Task.CompletedTask)).Status);
        Assert.Equal((1, 3), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"), await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = '{right}' AND (
                (AccountId = '{Expense770}' AND Debit = 3500) OR (AccountId = '{VatInput191}' AND Debit = 700) OR (AccountId = '{Receivable120}' AND Credit = 4200))
            """)));
        Assert.Equal((2, 1, hash), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.source-voucher.returned.v1' AND ActorType = N'User'"),
            await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions")));
        // The database itself holds one voucher that is open or posted per document, and a reason only on a closed one.
        Assert.Equal(2601, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.SourceDocumentVoucherDrafts SET Status = 1, ReturnReason = NULL WHERE Id = '{wrong}'"))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.SourceDocumentVoucherDrafts SET ReturnReason = N'SENTETIK' WHERE Id = '{right}'"))).Number);
        Assert.Equal(AccountingApiStatus.NotFound, (await ReturnAsync(run, Guid.NewGuid(), 1, "SENTETIK", "none")).Status);
    }

    /// <summary>AG-078: one approver posts and another sends the same open voucher back at once; exactly one of the two happens.</summary>
    [SqlServerFact]
    public async Task An_approval_and_a_return_at_once_leave_either_one_journal_or_one_waiting_document()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "800", department: true);
        var document = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions");
        var id = (await SplitClaimAsync(run, document, VoucherSplitter, "race")).Resource!.VoucherDraftId!.Value;

        var approval = Task.Run(async () => { await using var owner = new VoucherApprovalScope(run); return await owner.Service.ApproveAsync(id, 1, Key("race-approve")); });
        var back = Task.Run(() => ReturnAsync(run, id, 1, "SENTETIK", "race-back", AdvanceApprover));
        var posted = (await approval).Status == AccountingApiStatus.Ok;

        Assert.NotEqual(posted, (await back).Status == AccountingApiStatus.Ok);
        Assert.Equal(posted ? (1, 2, 0) : (0, 3, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"),
            await run.ScalarAsync<int>("SELECT Status FROM accounting.SourceDocumentVoucherDrafts"), (await Waiting(run, CompanyA)).Count));
    }

    /// <summary>SAT-D319: a weighing difference names neither a party nor an employee and carries no VAT; its two accounts are chosen in the mapping.</summary>
    [SqlServerFact]
    public async Task A_weighing_difference_names_no_owner_and_no_VAT_and_its_mapping_or_document_refuses_the_rollback()
    {
        const string plain = "PartyId = NULL, DocumentVat = 0, DocumentWithholding = 0, DocumentPayable = DocumentNet, FunctionalVat = 0, FunctionalWithholding = 0, "
            + "FunctionalPayable = FunctionalNet";
        var guard = Assert.IsType<SqlOperation>(new AddSourceVoucherReturnsAndWeighingDifference().DownOperations[0]).Sql;
        await using (var mapped = await Run.StartAsync(withMapping: true))
        {
            await mapped.ExecuteAsync(guard);
            await ActivateMovementMappingAsync(mapped, new { purpose = "weighing-difference", mappingKey = "weighing-difference-stock", accountId = Export601 },
                new { purpose = "weighing-difference", mappingKey = "weighing-difference-counter", accountId = Receivable120 });
            Assert.Equal(2, await mapped.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PostingAccountMappingRows WHERE Purpose = N'weighing-difference'"));
            Assert.Equal(52670, (await Assert.ThrowsAsync<SqlException>(() => mapped.ExecuteAsync(guard))).Number);
        }

        await using var run = await Run.StartAsync(withMapping: true);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await run.AdmitAsync(CompanyA, Request(CompanyA))).Outcome);
        foreach (var refused in new[] { "PartyId = PartyId", "PartyId = NULL", plain + ", EmployeeId = NEWID()" })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'weighing-difference', {refused}"))).Number);
        }

        await run.ExecuteAsync($"UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'weighing-difference-reversal', {plain}");
        Assert.Equal(52670, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        // The shared approval list names a party; a voucher without one must not make the whole list unavailable.
        await using var owner = new VoucherApprovalScope(run);
        var listed = await new AccountingSourceVoucherWorkInboxSourceV1(owner.Db, new(owner.Company, owner.User, owner.Authority), owner.Service, voucherOwners: new SyntheticVoucherOwner())
            .ListPendingAsync(new WorkInboxSourceContextV1(CompanyA, owner.User.UserId, "SENTETIK-weighing", null), 10, CancellationToken.None);
        Assert.Equal((NativeApprovalQueueOutcomeV1.Found, 0), (listed.Outcome, listed.Items!.Count));
    }

    private static (AccountingApiStatus, string?) Outcome(AccountingApiResult<AccountingSourceVoucherViewV1> answer) => (answer.Status, answer.Code);

    private static async Task<AccountingApiResult<AccountingSourceVoucherViewV1>> ReturnAsync(Run run, Guid id, long version, string reason, string key, Guid? person = null)
    {
        await using var owner = new VoucherApprovalScope(run);
        if (person is { } actor) owner.User.Actor = actor;
        return await owner.Service.ReturnAsync(id, new(version, reason), "SENTETIK-return-" + key);
    }

    private static readonly Guid ClaimDepartment = Guid.Parse("a7800000-0000-4000-8000-0000000000d1");
    private static readonly Guid VoucherSplitter = Guid.Parse("a7800000-0000-4000-8000-0000000000d2");
    private static readonly Guid AdvanceApprover = Guid.Parse("a7800000-0000-4000-8000-0000000000d3");

    private static Task ActivateClaimMappingAsync(Run run, bool receivable = false) => ActivateMovementMappingAsync(run, [.. receivable
        ? new object[] { new { purpose = "rejected-expense", mappingKey = "rejected-expense-receivable", accountId = Payable320 } } : [],
        new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
        new { purpose = "employee-advance", mappingKey = "employee-advance", accountId = Receivable120 },
        new { purpose = "expense-item", mappingKey = "expense", accountId = Expense770, expenseItemId = MovementBank, costCenterDepartmentId = ClaimDepartment },
        new { purpose = "purchase-invoice", mappingKey = "vat-input", accountId = VatInput191 }]);

    /// <summary>The real service, admission, stores and database; only the person, the permission, the rate list and the money profile are synthetic.</summary>
    private static async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> SplitClaimAsync(Run run, Guid document, Guid person, string key,
        params (string Code, string Amount)[] vat)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-split-" + key, null, SourceChannels.Web, null, null);
        var admission = new AccountingSourceDocumentAdmissionServiceV1(services.GetRequiredService<IAccountingSourceDocumentAdmissionStoreV1>(),
            services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new HostAuthority(), company, correlation,
            financeAccounts: services.GetRequiredService<IAccountingFinanceDocumentAccountReaderV1>());
        var service = new AccountingExpenseVatSplitServiceV1(services.GetRequiredService<IAccountingWaitingSourceDocumentReadV1>(), admission,
            services.GetRequiredService<IAccountingCommandLog>(), new SplitPerson(person),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            new SplitPerson(person), company, new VoucherApprovalUser { Actor = person }, correlation);
        return await service.SplitAsync(document, new([new(1, [.. vat.Select(part => new SplitAccountingExpenseClaimVatPartV1(part.Code, part.Amount))])]), key);
    }

    private sealed class SplitPerson(Guid person) : IErpAuthorityRevalidationService, ISettingsTaxRateListReaderV1
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal((NormalJournalPermissionNamesV1.DraftCreate, true), (permission, person != Guid.Empty));
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(["SENTETIK"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }

        public Task<SettingsTaxRateListResolutionV1> GetRateListAsync(string kind, DateOnly on, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsTaxRateListResolutionV1(CompanyA, kind, on, TaxResolutionStatesV1.Resolved, 1, on, [new("20", "SENTETIK 20", 20m)], null));
    }

    private static Task DeliverAdvanceAsync(Run run, bool rejected, Guid? movement = null)
    {
        var id = Guid.NewGuid();
        return DeliverEmployeeAsync(run, id, rejected ? AccountingEmployeeAdvanceMovementEventV1.RejectionReversed
            : AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, $$"""
            {"eventId":"{{id}}","employeeId":"{{Employee}}","movement":{"id":"{{movement ?? AdvanceMovement}}","advanceId":"{{MovementBank}}",
            "version":"{{(rejected ? 2 : 1)}}","kind":"Payment","sourceKind":"Cash","treasuryAccountId":"{{MovementCash}}",
            "currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","amount":"4200","occurredOn":"2026-11-08","recordedBy":"{{AdvanceRecorder}}",
            "reversalOn":{{(rejected ? "\"2026-11-09\"" : "null")}}}
            }
            """);
    }

    private static Task DeliverClaimAsync(Run run, string type, string amount, bool rejected = false, bool department = false)
    {
        var id = Guid.NewGuid();
        var unit = department ? $",\"departmentId\":\"{ClaimDepartment}\"" : "";
        var common = $$"""
            "claimId":"{{MovementBank}}","employeeId":"{{Employee}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","recordedBy":"{{AdvanceRecorder}}",
            "lines":[{"lineNo":1,"expenseItemId":"{{MovementBank}}","costCenterId":"{{MovementBank}}","spentOn":"2026-11-07","amount":"{{amount}}"{{unit}}}]
            """;
        return DeliverEmployeeAsync(run, id, type, type == AccountingEmployeeExpenseInboxV1.ClaimOffset
            ? $$"""
            {"eventId":"{{id}}","offset":{ {{common}},"offset":"{{amount}}","recordedAtUtc":"2026-11-08T09:00:00+00:00",
            "parts":[{"advanceId":"{{MovementBank}}","amount":"{{amount}}","receivableSource":{"kind":"EmployeeAdvance","paymentId":null} }]}
            }
            """
            : $$"""
            {"eventId":"{{id}}","payment":{ {{common}},"id":"{{MovementCash}}","version":"{{(rejected ? 2 : 1)}}","treasuryAccountId":"{{MovementCash}}",
            "amount":"{{amount}}","occurredOn":"2026-11-08","reversalOn":{{(rejected ? "\"2026-11-09\"" : "null")}}}
            }
            """);
    }

    private static Task DeliverEmployeeAsync(Run run, Guid id, string type, string json) =>
        WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingEmployeeExpenseInboxConsumerV1(admission, company).HandleAsync(
            new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-employee", null),
            CancellationToken.None));
}
