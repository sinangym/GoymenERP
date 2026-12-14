using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// E-35 (FNS-D207, FNS-D211, FNS-D212; FNS-D11) over real SQL and the real internal ledger guard: a cash receipt is recorded
/// into the cash book at once and waits; another person approves one and rejects another. The rejection writes its own
/// reversal in the cash book and a rejection record whose rejecter the database itself keeps apart from the recorder; the
/// migration's Down refuses (52589) while a rejection exists.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    private const string CashRecorder = "SENTETIK-cash-receipt-recorder";
    private const string CashDecider = "SENTETIK-cash-receipt-decider";

    [SqlServerFact]
    public async Task A_cash_receipt_is_recorded_then_approved_or_rejected_against_the_cash_book_and_its_checks_and_Down_guard_hold()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00");

        async Task<CommandResult> RecordedAsync(string key)
        {
            await using var recorder = run.CashReceiptService(CompanyA, owners, CashRecorder);
            var draft = await recorder.Service.DraftSaveAsync(recorder.Context, Key(key + "-draft"), new DraftSaveRequest(null, null,
                new ReceiptPreparation(owners.Party, owners.Account, cash, new MoneyText("300.00", Currency),
                    new ProfileReference(ProfileId.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK kasa tahsilat",
                    TreasuryKind: FinanceTreasuryAccountKindV1.Cash)), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
            var recorded = await recorder.Service.RecordAsync(recorder.Context, Key(key + "-record"),
                new RecordRequest(draft.Resource!.Source.Id, draft.Resource.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
            return recorded;
        }

        var toApprove = (await RecordedAsync("cash-receipt-approve")).Resource!;
        var toReject = (await RecordedAsync("cash-receipt-reject")).Resource!;
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE TreasuryKind = 1 AND ApprovalStatus = 1"));

        await using (var self = run.CashReceiptService(CompanyA, owners, CashRecorder))
        {
            var refused = await ((ICashReceiptApprovalService)self.Service).ApproveAsync(self.Context, Key("cash-receipt-self"),
                new ApproveCashReceiptRequest(toApprove.Source.Id, toApprove.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, refused.Outcome);
        }
        await using (var decider = run.CashReceiptService(CompanyA, owners, CashDecider))
        {
            var approvals = (ICashReceiptApprovalService)decider.Service;
            Assert.Equal(CommandOutcome.Succeeded, (await approvals.ApproveAsync(decider.Context, Key("cash-receipt-approved"),
                new ApproveCashReceiptRequest(toApprove.Source.Id, toApprove.Source.Version), CancellationToken.None)).Outcome);
            var rejected = await approvals.RejectAsync(decider.Context, Key("cash-receipt-rejected"),
                new RejectCashReceiptRequest(toReject.Source.Id, toReject.Source.Version, OccurredOn, "SENTETIK sayım farkı"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptRejections WHERE OriginalSourceId = @o AND RecordedBy = @r AND RejectedBy = @d",
            ("@o", toReject.Source.Id), ("@r", CashRecorder), ("@d", CashDecider)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.MoneyEvents WHERE TreasuryKind = 1 AND TreasuryAccountId = @c AND Kind = 2", ("@c", cash)));

        // The database keeps the rejecter apart from the recorder, and the rejection record is append-only.
        var sameActor = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.ReceiptRejections SET RejectedBy = RecordedBy; SELECT 0"));
        Assert.Equal(547, sameActor.Number);

        // The migration's Down refuses (52589) while a rejection exists, and nothing is lost.
        var guard = Assert.IsType<SqlOperation>(new AddCashReceiptRejections().DownOperations[0]).Sql;
        var refusedDown = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<object>(guard));
        Assert.Equal(52589, refusedDown.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptRejections"));
    }

    private sealed partial class Run
    {
        /// <summary>The receipt service with its approval envelope, the real internal ledger guard and allocation gate.</summary>
        public CashReceiptServiceScope CashReceiptService(Guid company, Owners owners, string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var currentUser = new FixedCurrentUser(actor, company);
            var collector = new AuditEventCollector();
            var dbContext = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext))
                .Options, companyContext);
            var service = new ReceiptDraftService(dbContext, companyContext, currentUser,
                new SyntheticPermissions(), new SyntheticBank(owners), new SyntheticParty(owners), new SyntheticSettings(company),
                collector, new FinanceReceiptDraftBinding(Operation),
                new FinanceAuditEnvelope(ReceiptDraftService.SaveDraftCommand, ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System,
                new FinanceAuditEnvelope(ReceiptDraftService.RecordCommand, ["SENTETIK-FINANCE"], "Web"),
                new SyntheticOpenPeriodRule(), documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new SyntheticFinanceBankEvidence(),
                approvalEnvelope: new FinanceAuditEnvelope(ReceiptDraftService.ApproveCashCommand, ["SENTETIK-FINANCE"], "Web"),
                balanceGuard: new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext),
                allocationGate: new FinanceAllocationReversalGate(dbContext, companyContext, currentUser));
            return new CashReceiptServiceScope(dbContext, service,
                new FinanceContext(company, actor, $"e35-cash-receipt-{Guid.NewGuid():N}", null));
        }
    }

    private sealed class CashReceiptServiceScope(FinanceDbContext dbContext, ReceiptDraftService service, FinanceContext context)
        : IAsyncDisposable
    {
        public IManualReceiptService Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }
}
