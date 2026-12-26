using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// K-94: an advance payment Finance rejects, and a claim offset against the
/// receivable of its own rejected payment (FNS-D285). The payloads are written by hand after Finance's contract. SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// 4,200 posted, rejected: one counter journal, both accounts at zero, however often either consumer runs. The recorder and the one who
    /// rejected it do not approve it. A second advance whose voucher is still open only loses that draft; a late original makes none.
    /// </summary>
    [SqlServerFact]
    public async Task A_rejected_advance_payment_gets_one_counter_journal_and_an_open_draft_only_closes()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run);
        Guid posted = Guid.NewGuid(), open = Guid.NewGuid(), late = Guid.NewGuid();
        await DeliverAdvanceAsync(run, rejected: false, posted);
        await DeliverAdvanceAsync(run, rejected: false, open);
        await ApproveVoucher(run, await run.ScalarAsync<Guid>($"SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{posted}'"), _ => Task.CompletedTask);
        var events = new[] { posted, open, late }.Select(movement => AdvanceRejection(movement)).ToArray();

        // While its voucher can still be approved the rejection waits for it; only a closed one means nothing was posted.
        await DeliverPartyReversalAsync(run, events[1]);
        Assert.Equal(1, await RejectionStatus(open));

        // The order of the two consumers differs between the rounds; the second round changes nothing.
        foreach (var admissionFirst in new[] { false, true })
        {
            foreach (var envelope in events)
            {
                if (admissionFirst) await DeliverEmployeeAsync(run, envelope.EventId, envelope.EventType, envelope.PayloadJson);
                await DeliverPartyReversalAsync(run, envelope);
                if (!admissionFirst) await DeliverEmployeeAsync(run, envelope.EventId, envelope.EventType, envelope.PayloadJson);
            }
        }

        await DeliverAdvanceAsync(run, rejected: false, late);
        Assert.Equal((3, 0, 1), (await run.ScalarAsync<int>($"SELECT Status FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{open}'"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{late}'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals")));
        Assert.Equal((3, 6, 1), (await RejectionStatus(posted), await RejectionStatus(open), await RejectionStatus(late)));
        var proposal = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.JournalReversalProposals");
        foreach (var excluded in new[] { Guid.Parse(AdvanceRecorder), RejectingPerson })
        {
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired,
                (await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, proposal, excluded))).Code);
        }

        await ApproveSourceReversal(run, proposal, ReversalChecker);
        foreach (var envelope in events) await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal((2, 1, 0m, 0m), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"), await NetOf(run, Receivable120), await NetOf(run, Export601)));
        // The rejection of the posted one is taken back by a journal, so it is neither listed nor offered again.
        var done = await run.ScalarAsync<Guid>($"SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions WHERE InvoiceId = '{posted}' AND Status = 1");
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.False(await scope.ServiceProvider.GetRequiredService<IAccountingWaitingRetryAuditV1>().RecordRequestAsync(done, VoucherMetadata(VoucherChecker)));
        }

        // Only the late one is still in sight: its original has no voucher and never gets one.
        Assert.All(await Waiting(run, CompanyA), row => Assert.Equal(late, row.InvoiceId));

        Task<int> RejectionStatus(Guid movement) => run.ScalarAsync<int>($"SELECT Status FROM accounting.FinanceRejectionReversals WHERE SourceId = '{movement}'");
    }

    /// <summary>
    /// A 10,000 claim: 4,000 against an advance, 6,000 paid in cash; the payment is rejected and its cash is still out, so 6,000 is owed;
    /// the claim's rest is offset against that debt. The expense stays 10,000 once and nothing is owed.
    /// </summary>
    [SqlServerFact]
    public async Task A_claim_offset_against_the_receivable_of_its_own_rejected_payment_closes_it_and_books_the_expense_once()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateClaimMappingAsync(run, receivable: true);
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimOffset, "4000", department: true);
        await PostSplit("offset");
        await DeliverClaimAsync(run, AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, "6000", department: true);
        await PostSplit("payment");
        await DeliverRejectedClaimAsync(run, "6000");
        await ApproveVoucher(run, await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE Status = 1"), _ => Task.CompletedTask);
        Assert.Equal((4000m, 6000m), (await NetOf(run, Expense770), await NetOf(run, Payable320)));

        var second = Guid.NewGuid();
        var payload = $$"""
            {"eventId":"{{second}}","offset":{"claimId":"{{MovementBank}}","employeeId":"{{Employee}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a",
            "claimTotal":"10000","offset":"6000","remaining":"0","recordedBy":"{{AdvanceRecorder}}","recordedAtUtc":"2026-11-09T09:00:00+00:00","offsetOn":"2026-11-09",
            "parts":[{"advanceId":"{{SinglePayment}}","amount":"6000","remainingAfter":"0","receivableSource":{"kind":"ClaimPayment","paymentId":"{{MovementCash}}"} }],
            "lines":[{"lineNo":1,"expenseItemId":"{{MovementBank}}","costCenterId":"{{MovementBank}}","spentOn":"2026-11-07","amount":"6000","departmentId":"{{ClaimDepartment}}"}]}
            }
            """;
        for (var attempt = 0; attempt < 2; attempt++) await DeliverEmployeeAsync(run, second, AccountingEmployeeExpenseInboxV1.ClaimOffset, payload);
        await PostSplit("receivable");
        // Neither the same event nor another event of the same offset books it twice.
        await DeliverEmployeeAsync(run, second, AccountingEmployeeExpenseInboxV1.ClaimOffset, payload);
        var other = Guid.NewGuid();
        await DeliverEmployeeAsync(run, other, AccountingEmployeeExpenseInboxV1.ClaimOffset, payload.Replace(second.ToString(), other.ToString(), StringComparison.Ordinal));

        Assert.Equal((10000m, 0m, -4000m, -6000m, 4), (await NetOf(run, Expense770), await NetOf(run, Payable320), await NetOf(run, Receivable120),
            await NetOf(run, Export601), await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals")));
        Assert.Equal((2, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = N'expense-claim-offset'"),
            (await Waiting(run, CompanyA)).Count));

        async Task PostSplit(string key)
        {
            var held = Assert.Single(await Waiting(run, CompanyA));
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ExpenseVatPending, held.ReasonCode);
            var draft = (await SplitClaimAsync(run, held.SourceDocumentId, VoucherSplitter, "d285-" + key)).Resource!.VoucherDraftId!.Value;
            Assert.Equal("Posted", (await ApproveVoucher(run, draft, _ => Task.CompletedTask)).Status);
        }
    }

    /// <summary>
    /// 6,000 owed for a rejected payment is paid back to the cash desk: cash and that receivable move, the advance account does not.
    /// Finance sends a refund only once it is approved. A 10,000 advance from the bank is booked on that bank's own account.
    /// </summary>
    [SqlServerFact]
    public async Task A_refund_closes_the_receivable_it_names_and_a_bank_advance_uses_the_banks_account()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run,
            new { purpose = "rejected-expense", mappingKey = "rejected-expense-receivable", accountId = Payable320 },
            new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
            new { purpose = "treasury", mappingKey = "bank", accountId = VatInput191, treasuryAccountId = MovementBank },
            new { purpose = "employee-advance", mappingKey = "employee-advance", accountId = Receivable120 });
        Guid refund = Guid.NewGuid(), advance = Guid.NewGuid();
        var source = $$"""{"kind":"ClaimPayment","paymentId":"{{MovementCash}}"}""";

        await DeliverAndPost(refund, AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, "Refund", "Cash", MovementCash, "6000", source);
        Assert.Equal((6000m, -6000m, 0m), (await NetOf(run, Export601), await NetOf(run, Payable320), await NetOf(run, Receivable120)));

        await DeliverAndPost(advance, AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, "Payment", "Bank", MovementBank, "10000", "null");
        Assert.Equal((10000m, -10000m, 6000m), (await NetOf(run, Receivable120), await NetOf(run, VatInput191), await NetOf(run, Export601)));

        Assert.Empty(await Waiting(run, CompanyA));

        async Task DeliverAndPost(Guid movement, string type, string kind, string treasury, Guid account, string amount, string closes)
        {
            var id = Guid.NewGuid();
            await DeliverEmployeeAsync(run, id, type, $$"""
                {"eventId":"{{id}}","employeeId":"{{Employee}}","movement":{"id":"{{movement}}","advanceId":"{{MovementBank}}","version":"{{(kind == "Refund" ? 2 : 1)}}",
                "status":"{{(kind == "Refund" ? "Approved" : "Pending")}}","decidedBy":{{(kind == "Refund" ? $"\"{RejectingPerson}\"" : "null")}},
                "kind":"{{kind}}","sourceKind":"{{treasury}}","treasuryAccountId":"{{account}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a",
                "amount":"{{amount}}","occurredOn":"2026-11-08","recordedBy":"{{AdvanceRecorder}}","reversalOn":null},"receivableSource":{{closes}} }
                """);
            var draft = await run.ScalarAsync<Guid>($"SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE InvoiceId = '{movement}'");
            Assert.Equal("Posted", (await ApproveVoucher(run, draft, _ => Task.CompletedTask)).Status);
        }
    }

    private static Task<decimal> NetOf(Run run, Guid account) => run.ScalarAsync<decimal>(
        $"SELECT ISNULL(SUM(Debit - Credit), 0) FROM accounting.JournalLines WHERE AccountId = '{account}'");

    private static WorkInboxEventV1 AdvanceRejection(Guid movement, string amount = "4200", string source = "null")
    {
        var id = Guid.NewGuid();
        return new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, 1, $$"""
            {"eventId":"{{id}}","employeeId":"{{Employee}}","movement":{"id":"{{movement}}","advanceId":"{{MovementBank}}","version":"2","status":"Rejected",
            "kind":"Payment","sourceKind":"Cash","treasuryAccountId":"{{MovementCash}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a",
            "amount":"{{amount}}","occurredOn":"2026-11-08","recordedBy":"{{AdvanceRecorder}}","decidedBy":"{{RejectingPerson}}",
            "decidedAtUtc":"2026-11-09T09:00:00+00:00","rejectionReason":"SENTETIK yanlış kasa","reversalOn":"2026-11-09"},"receivableSource":{{source}} }
            """, new(2026, 11, 9, 9, 0, 0, TimeSpan.Zero), "SENTETIK-advance-rejection", null);
    }
}
