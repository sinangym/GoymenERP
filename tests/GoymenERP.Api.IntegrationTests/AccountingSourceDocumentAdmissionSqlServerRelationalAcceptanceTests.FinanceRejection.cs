using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>S9a / FNS-D224, D235–D237 on real SQL Server: constraints, the draft-row fence and the forward-fix Down guard.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid FinanceRejecter = Guid.Parse("e0420000-0000-4000-8000-0000000000f1");
    private static readonly Guid FinanceRecorder = Guid.Parse("e0420000-0000-4000-8000-0000000000f2");

    [SqlServerFact]
    public async Task Finance_rejection_proposes_on_the_rejection_day_refuses_rejecter_and_recorder_and_its_Down_guard_keeps_it()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceRejectionReversals().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA));
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var journal = posted.JournalId!.Value;
        var day = await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journal));
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, posted.PeriodId!.Value);

        var rejection = FinanceRejection(payment, DateOnly.FromDateTime(day));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c",
            ("@c", CompanyA)));
        var proposal = await run.ScalarAsync<Guid>("SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e",
            ("@c", CompanyA), ("@e", rejection.EventId));
        Assert.Equal(FinanceRejecter, await run.ScalarAsync<Guid>(
            "SELECT ProposedByUserId FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND AccountingDate=@d AND Status=1",
            ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@d", day)));

        foreach (var excluded in new[] { FinanceRecorder, FinanceRejecter })
        {
            var refused = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, proposal, excluded));
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, refused.Code);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        var reversed = await ApproveSourceReversal(run, proposal, ReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines a JOIN accounting.JournalLines b ON a.CompanyId=b.CompanyId AND a.LineNumber=b.LineNumber WHERE a.CompanyId=@c AND a.JournalId=@s AND b.JournalId=@r AND (a.AccountId<>b.AccountId OR a.Debit<>b.Credit OR a.Credit<>b.Debit)",
            ("@c", CompanyA), ("@s", journal), ("@r", reversed.ReversalJournalId!.Value)));

        // The database itself refuses a rejection that names one person as both rejecter and recorder.
        var same = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO accounting.FinanceRejectionReversals (CompanyId, EventId, SourceKind, SourceId, RejectedBy, RecordedBy, RejectedAtUtc, ReversalOn, Reason, RequestHash, CorrelationId, ReceivedAtUtc, Status, ProposalId, UpdatedAtUtc) "
            + "VALUES ('" + CompanyA.ToString("D") + "', NEWID(), 'expense-payment', NEWID(), '" + FinanceRejecter.ToString("D") + "', '"
            + FinanceRejecter.ToString("D") + "', SYSUTCDATETIME(), '2026-11-10', N'SENTETIK', REPLICATE('A',64), N'c', SYSUTCDATETIME(), 1, NULL, SYSUTCDATETIME())"));
        Assert.Equal(547, same.Number);

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52610, kept.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Finance_rejection_of_an_unposted_draft_waits_and_moves_only_the_draft_row_version()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var payment = Guid.NewGuid();
        var draft = await SeedDraftOnly(run, payment);
        var before = await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i",
            ("@c", CompanyA), ("@i", draft));

        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal,
            await AcceptFinanceRejection(run, FinanceRejection(payment, new DateOnly(2026, 11, 10))));

        Assert.NotEqual(before, await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i",
            ("@c", CompanyA), ("@i", draft)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@i AND Status=1 AND Version=1 AND PostedJournalId IS NULL",
            ("@c", CompanyA), ("@i", draft)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    private static AccountingFinanceRejectionV1 FinanceRejection(Guid payment, DateOnly day) => new(CompanyA, Guid.NewGuid(),
        AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, payment, FinanceRejecter, FinanceRecorder,
        DateTimeOffset.Parse("2026-11-10T09:00:00Z"), day, "SENTETIK yanlış kasa", "SENTETIK-rejection", "SENTETIK-cause");

    private static async Task<AccountingFinanceRejectionReversalStatusV1> AcceptFinanceRejection(Run run, AccountingFinanceRejectionV1 rejection)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionReversalStoreV1>().AcceptAsync(rejection);
    }

    private static Task SeedPostedNormalDraft(Run run, Guid sourceId, Guid journalId, Guid periodId) =>
        SeedNormalDraft(run, sourceId, journalId, periodId);

    private static async Task<Guid> SeedDraftOnly(Run run, Guid sourceId)
    {
        var id = Guid.NewGuid();
        await SeedNormalDraft(run, sourceId, id, null);
        return id;
    }

    /// <summary>A synthetic Finance normal draft (posted when a period is given: its id is the posted journal's).</summary>
    private static async Task SeedNormalDraft(Run run, Guid sourceId, Guid id, Guid? periodId)
    {
        var currency = await run.ScalarAsync<Guid>("SELECT TOP(1) CurrencyId FROM accounting.Journals WHERE CompanyId=@c " +
            "UNION ALL SELECT NEWID() WHERE NOT EXISTS (SELECT 1 FROM accounting.Journals WHERE CompanyId=@c)", ("@c", CompanyA));
        var posted = periodId is not null;
        Assert.Equal(1, await run.ScalarAsync<int>(
            "INSERT INTO accounting.NormalJournalDrafts (Id, CompanyId, Status, Version, ContentHash, PreparedByUserId, PreparedAtUtc, " +
            "ApprovedByUserId, ApprovedAtUtc, PeriodId, PostedJournalId, Consumer, MessageId, SourceId, PostingPurpose, PostingRuleVersion, " +
            "CurrencyId, TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, AccountPlanSourceVersion, AccountPlanSourceSha256, " +
            "AccountPlanApprovedByUserId, AccountPlanApprovedAtUtc, PostingRuleApprovedByUserId, PostingRuleApprovedAtUtc, CreatedAtUtc, UpdatedAtUtc) " +
            "VALUES (@id, @c, @status, 1, REPLICATE('A',64), @maker, SYSUTCDATETIME(), @approver, @approvedAt, @period, @journal, N'SENTETIK', " +
            "@message, @source, N'SENTETIK-expense', N'1', @currency, '2026-11-05', '2026-11-05', NULL, SYSUTCDATETIME(), N'1', REPLICATE('B',64), " +
            "@maker, SYSUTCDATETIME(), @maker, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME()); SELECT @@ROWCOUNT;",
            ("@id", id), ("@c", CompanyA), ("@status", posted ? 2 : 1), ("@maker", VoucherChecker),
            ("@approver", posted ? (object)ReversalChecker : DBNull.Value), ("@approvedAt", posted ? (object)DateTimeOffset.Parse("2026-11-10T08:00:00Z") : DBNull.Value),
            ("@period", periodId is { } p ? (object)p : DBNull.Value), ("@journal", posted ? (object)id : DBNull.Value),
            ("@message", "SENTETIK-" + id.ToString("N")), ("@source", sourceId), ("@currency", currency)));
    }
}
