using System.Data;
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
/// migration's Down refuses (52589) while a rejection exists. FNS-D214: the reversal is dated the business day of the server
/// clock, the cash balance of that day must cover it, and a permission lost while the rejection saves rolls everything back.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    private const string CashRecorder = "SENTETIK-cash-receipt-recorder";
    private const string CashDecider = "SENTETIK-cash-receipt-decider";
    // FNS-D214: the decision day of the fixed clock below (09:00 UTC is 12:00 in Europe/Istanbul, the same calendar day).
    // Properties, not static readonly fields: OccurredOn is a static field of another partial file, and C# does not order
    // static initializers across partial files, so a field here could read OccurredOn before it is set (year 1).
    private static DateOnly RejectionDay => OccurredOn.AddDays(2);
    private static DateTimeOffset RejectionNow => new(RejectionDay.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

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
                new RejectCashReceiptRequest(toReject.Source.Id, toReject.Source.Version, RejectionDay, "SENTETIK sayım farkı"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptRejections WHERE OriginalSourceId = @o AND RecordedBy = @r AND RejectedBy = @d",
            ("@o", toReject.Source.Id), ("@r", CashRecorder), ("@d", CashDecider)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.MoneyEvents WHERE TreasuryKind = 1 AND TreasuryAccountId = @c AND Kind = 2 AND OccurredOn = @d",
            ("@c", cash), ("@d", RejectionDay.ToDateTime(TimeOnly.MinValue))));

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

    [SqlServerFact]
    public async Task A_permission_lost_during_the_cash_rejection_save_rolls_back_the_reversal_and_the_stored_answer()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00");
        var receipt = await RecordCashReceiptAsync(run, owners, cash, "300.00", OccurredOn, "cash-receipt-late-fence");

        // Every fence passes until the amount permission is read; the one before the save still passes, the one before the
        // commit fails: the Serializable transaction must roll the whole rejection back.
        var permissions = new LoseApprovalBeforeCommit();
        await using (var decider = run.CashReceiptService(CompanyA, owners, CashDecider, permissions))
        {
            var rejected = await ((ICashReceiptApprovalService)decider.Service).RejectAsync(decider.Context,
                Key("cash-receipt-late-fence-reject"),
                new RejectCashReceiptRequest(receipt.Source.Id, receipt.Source.Version, RejectionDay, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, rejected.Outcome);
        }

        Assert.True(permissions.LostAtCommit);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptRejections"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.MoneyEvents WHERE TreasuryAccountId = @c AND Kind = 2", ("@c", cash)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE CommandName = @n", ("@n", ReceiptDraftService.RejectCashCommand)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @r AND ApprovalStatus = 1", ("@r", receipt.Source.Id)));
    }

    [SqlServerFact]
    public async Task The_dated_cash_balance_guard_refuses_an_outflow_the_day_cannot_cover_even_when_a_later_inflow_covers_the_total()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00");
        // A later-dated cash receipt makes the all-time balance 400.00 while the rejection day's balance is 100.00. FNS-D216:
        // it is recorded on (not before) its own day, so the recording clock is that later day.
        await RecordCashReceiptAsync(run, owners, cash, "300.00", RejectionDay.AddDays(5), "cash-receipt-later-inflow",
            new FixedClock(RejectionNow.AddDays(5)));

        var companyContext = new CompanyContext();
        companyContext.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var guard = new InternalLedgerTreasuryBalanceGuard(db, companyContext);
        var context = new FinanceContext(CompanyA, CashDecider, $"e35-dated-guard-{Guid.NewGuid():N}", null);
        var money = new MoneyText("300.00", Currency);
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await guard.CheckOutgoingAsync(context, ExpensePaymentSourceKind.Cash,
            cash, money, CancellationToken.None)).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await guard.CheckOutgoingOnAsync(context,
            ExpensePaymentSourceKind.Cash, cash, money, RejectionDay, CancellationToken.None)).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await guard.CheckOutgoingOnAsync(context,
            ExpensePaymentSourceKind.Cash, cash, new MoneyText("100.00", Currency), RejectionDay, CancellationToken.None)).Outcome);
        await transaction.RollbackAsync();
    }

    [SqlServerFact]
    public async Task The_dated_cash_balance_guard_refuses_an_outflow_the_day_covers_when_a_later_outflow_leaves_the_latest_balance_short()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "400.00");
        // A later-dated cash payment of 300.00 leaves the latest balance at 100.00 while the rejection day's balance is 400.00.
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-maker"))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-later-outflow-draft"), new ManualBankPaymentDraftSaveRequest(null, null,
                new ManualBankPaymentPreparation(owners.Party, owners.Account, cash, new MoneyText("300.00", Currency),
                    new ProfileReference(ProfileId.ToString("D"), "1"), RejectionDay.AddDays(5), null, null, "SENTETIK kasa tediye",
                    ManualBankPaymentPurpose.SupplierPayment, FinanceTreasuryAccountKindV1.Cash), null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
            draft = await maker.Service.SubmitAsync(maker.Context, Key("cash-later-outflow-submit"), new SubmitManualBankPaymentRequest(draft.Resource!.Id,
                draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        }
        ManualBankPaymentCommandResult approved;
        await using (var checker = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-checker"))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("cash-later-outflow-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        }
        await using (var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-checker", realLedger: true))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Service.RecordAsync(recorder.Context, Key("cash-later-outflow-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None)).Outcome);
        }

        var companyContext = new CompanyContext();
        companyContext.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var guard = new InternalLedgerTreasuryBalanceGuard(db, companyContext);
        var context = new FinanceContext(CompanyA, CashDecider, $"e35-dated-guard-latest-{Guid.NewGuid():N}", null);
        Assert.Equal(TreasuryBalanceOutcome.Insufficient, (await guard.CheckOutgoingOnAsync(context,
            ExpensePaymentSourceKind.Cash, cash, new MoneyText("300.00", Currency), RejectionDay, CancellationToken.None)).Outcome);
        Assert.Equal(TreasuryBalanceOutcome.Sufficient, (await guard.CheckOutgoingOnAsync(context,
            ExpensePaymentSourceKind.Cash, cash, new MoneyText("100.00", Currency), RejectionDay, CancellationToken.None)).Outcome);
        await transaction.RollbackAsync();
    }

    private static async Task<SourceDetail> RecordCashReceiptAsync(Run run, Owners owners, Guid cash, string amount,
        DateOnly occurredOn, string key, TimeProvider? clock = null)
    {
        await using var recorder = run.CashReceiptService(CompanyA, owners, CashRecorder, clock: clock);
        var draft = await recorder.Service.DraftSaveAsync(recorder.Context, Key(key + "-draft"), new DraftSaveRequest(null, null,
            new ReceiptPreparation(owners.Party, owners.Account, cash, new MoneyText(amount, Currency),
                new ProfileReference(ProfileId.ToString("D"), "1"), occurredOn, null, null, "SENTETIK kasa tahsilat",
                TreasuryKind: FinanceTreasuryAccountKindV1.Cash)), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        var recorded = await recorder.Service.RecordAsync(recorder.Context, Key(key + "-record"),
            new RecordRequest(draft.Resource!.Source.Id, draft.Resource.Source.Version), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        return recorded.Resource!;
    }

    /// <summary>SENTETIK: a fixed server clock on <see cref="RejectionNow"/> (a test input, not a time-zone policy).</summary>
    private sealed class RejectionDayClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => RejectionNow;
    }

    /// <summary>SENTETIK: a fixed server clock on any instant (a test input, not a time-zone policy).</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>
    /// SENTETIK: every Finance action is allowed until the amount permission is read; after that the approval permission is
    /// allowed once more (the fence right before the save) and then withdrawn (the fence before the commit).
    /// </summary>
    private sealed class LoseApprovalBeforeCommit : IFinancePermissionPort
    {
        private int _afterAmount = -1;

        public bool LostAtCommit { get; private set; }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            if (action == FinanceAction.ReadAmount && _afterAmount < 0) _afterAmount = 0;
            if (action != FinanceAction.ApproveRecordedReceipt || _afterAmount < 0 || _afterAmount++ < 1)
                return Task.FromResult(PermissionDecision.Allowed);
            LostAtCommit = true;
            return Task.FromResult(PermissionDecision.Denied);
        }
    }

    private sealed partial class Run
    {
        /// <summary>The receipt service with its approval envelope, the real internal ledger guard and allocation gate.</summary>
        public CashReceiptServiceScope CashReceiptService(Guid company, Owners owners, string actor,
            IFinancePermissionPort? permissions = null, TimeProvider? clock = null)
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
                permissions ?? new SyntheticPermissions(), new SyntheticBank(owners), new SyntheticParty(owners),
                new SyntheticSettings(company),
                collector, new FinanceReceiptDraftBinding(Operation),
                new FinanceAuditEnvelope(ReceiptDraftService.SaveDraftCommand, ["SENTETIK-FINANCE"], "Web"),
                clock ?? new RejectionDayClock(),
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
