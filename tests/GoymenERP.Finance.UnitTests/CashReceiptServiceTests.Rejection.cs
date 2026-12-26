using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// #1414 K3 review: FNS-D214 (the rejection's reversal is booked on the company business day of the decision; any other date
/// is refused), the last authority fences of approve and reject, the skeleton refusals (forbidden, unregistered, stale version
/// recorded and replayed, same key with another payload, another company), and the readers after a rejection: the rejected
/// receipt and its reversal net to zero exactly once and the receipt can no longer be allocated. SENTETIK / NOT_ENV; the
/// real-SQL rollback proof of the late fence is <c>FinanceRecordSqlServerRelationalAcceptanceTests.CashReceipt</c>.
/// </summary>
public sealed partial class CashReceiptServiceTests
{
    [Fact]
    public async Task A_rejection_is_booked_on_the_business_day_and_a_backdated_or_future_date_is_refused_and_writes_nothing()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "dated")).Resource!;

        await using (var checker = run.Approvals(Checker))
        {
            foreach (var (day, key) in new[] { (OccurredOn, "backdated"), (Today.AddDays(1), "future") })
            {
                var refused = await checker.Service.RejectAsync(checker.Context, Key(key),
                    new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, day, "SENTETIK"),
                    CancellationToken.None);
                Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", ReceiptDraftService.RejectionNotBusinessDayCode),
                    (refused.Outcome, Assert.Single(refused.Issues).Field, refused.Issues[0].Code));
            }
        }

        await using (var db = run.Context())
        {
            Assert.Empty(await db.ReceiptRejections.ToListAsync());
            Assert.Single(await db.MoneyEvents.ToListAsync());
            Assert.Equal(ReceiptApprovalStatuses.Pending, (await db.ReceiptDrafts.SingleAsync()).ApprovalStatus);
            Assert.Empty(await db.Commands.Where(row => row.CommandName == ReceiptDraftService.RejectCashCommand).ToListAsync());
        }
        Assert.Empty(run.Balance.Days);

        await using (var checker = run.Approvals(Checker))
        {
            var rejected = await checker.Service.RejectAsync(checker.Context, Key("today"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }

        // FNS-D214: the reversal and its rejection are dated the decision day; the receipt's own day keeps its money.
        Assert.Equal([Today], run.Balance.Days);
        await using var after = run.Context();
        var rejection = await after.ReceiptRejections.SingleAsync();
        var reversalEvent = await after.MoneyEvents.SingleAsync(row => row.SourceId == rejection.ReversalSourceId);
        var reversalSource = await after.ReceiptDrafts.SingleAsync(row => row.Id == rejection.ReversalSourceId);
        Assert.Equal((Today, Today, Today), (rejection.OccurredOn, reversalEvent.OccurredOn, reversalSource.OccurredOn));
        Assert.Equal(OccurredOn, (await after.MoneyEvents.SingleAsync(row => row.SourceId == recorded.Source.Id)).OccurredOn);
    }

    [Fact]
    public async Task The_business_day_is_the_Istanbul_calendar_day_of_the_server_clock_not_the_UTC_day()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "zone")).Resource!;
        // 22:30 UTC on 11 December is 01:30 on 12 December in Europe/Istanbul.
        run.Clock.Now = new DateTimeOffset(2026, 12, 11, 22, 30, 0, TimeSpan.Zero);
        var istanbulDay = new DateOnly(2026, 12, 12);

        await using var checker = run.Approvals(Checker);
        var utcDay = await checker.Service.RejectAsync(checker.Context, Key("utc-day"),
            new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"), CancellationToken.None);
        Assert.Equal(ReceiptDraftService.RejectionNotBusinessDayCode, Assert.Single(utcDay.Issues).Code);
        var businessDay = await checker.Service.RejectAsync(checker.Context, Key("istanbul-day"),
            new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, istanbulDay, "SENTETIK"),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, businessDay.Outcome);

        await using var db = run.Context();
        Assert.Equal(istanbulDay, (await db.ReceiptRejections.SingleAsync()).OccurredOn);
    }

    [Fact]
    public async Task A_permission_lost_right_before_the_save_refuses_approve_and_reject_and_writes_nothing()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "fence-before-save")).Resource!;

        // The permission holds for every read and is withdrawn while the amount permission is asked, just before the save.
        run.Permissions.LoseAfterAmountRead(allowedDecisionChecks: 0);
        await using (var checker = run.Approvals(Checker))
        {
            var approve = await checker.Service.ApproveAsync(checker.Context, Key("late-approve"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, approve.Outcome);
        }

        run.Permissions.LoseAfterAmountRead(allowedDecisionChecks: 0);
        await using (var checker = run.Approvals(Checker))
        {
            var reject = await checker.Service.RejectAsync(checker.Context, Key("late-reject"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, reject.Outcome);
        }

        await AssertUntouchedAsync(run, recorded.Source.Id);
    }

    [Fact]
    public async Task A_permission_lost_during_the_rejection_save_is_answered_as_denied_never_as_succeeded()
    {
        // The fence before the save passes; the one before the commit (canCommit) fails. The real-SQL fact
        // A_permission_lost_during_the_cash_rejection_save_rolls_back_the_reversal_and_the_stored_answer proves the rollback;
        // the in-memory provider has no transaction, so here only the answer is proven.
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "fence-before-commit")).Resource!;

        run.Permissions.LoseAfterAmountRead(allowedDecisionChecks: 1);
        await using var checker = run.Approvals(Checker);
        var reject = await checker.Service.RejectAsync(checker.Context, Key("lost-at-commit"),
            new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Denied, reject.Outcome);
        Assert.Null(reject.Resource);
    }

    [Fact]
    public async Task Approve_and_reject_refuse_a_caller_without_the_permission_or_with_an_unregistered_one_and_write_nothing()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "forbidden")).Resource!;

        foreach (var (decision, outcome) in new[]
                 {
                     (PermissionDecision.Denied, CommandOutcome.Denied),
                     (PermissionDecision.Unavailable, CommandOutcome.Unavailable),
                 })
        {
            run.Permissions.Decision = decision;
            await using var checker = run.Approvals(Checker);
            var approve = await checker.Service.ApproveAsync(checker.Context, Key($"approve-{decision}"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            var reject = await checker.Service.RejectAsync(checker.Context, Key($"reject-{decision}"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal((outcome, outcome), (approve.Outcome, reject.Outcome));
        }

        await AssertUntouchedAsync(run, recorded.Source.Id);
    }

    [Fact]
    public async Task A_stale_version_is_a_recorded_conflict_that_replays_and_another_payload_under_the_same_key_conflicts()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "stale")).Resource!;
        const string Stale = "999";

        await using (var checker = run.Approvals(Checker))
        {
            var approve = new ApproveCashReceiptRequest(recorded.Source.Id, Stale);
            var stale = await checker.Service.ApproveAsync(checker.Context, Key("approve-stale"), approve, CancellationToken.None);
            var replay = await checker.Service.ApproveAsync(checker.Context, Key("approve-stale"), approve, CancellationToken.None);
            var other = await checker.Service.ApproveAsync(checker.Context, Key("approve-stale"),
                approve with { ExpectedVersion = recorded.Source.Version }, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, false), (stale.Outcome, stale.IsReplay));
            Assert.Equal((CommandOutcome.VersionConflict, true), (replay.Outcome, replay.IsReplay));
            Assert.Equal(CommandOutcome.IdempotencyConflict, other.Outcome);

            var reject = new RejectCashReceiptRequest(recorded.Source.Id, Stale, Today, "SENTETIK");
            var staleReject = await checker.Service.RejectAsync(checker.Context, Key("reject-stale"), reject, CancellationToken.None);
            var replayReject = await checker.Service.RejectAsync(checker.Context, Key("reject-stale"), reject, CancellationToken.None);
            var otherReject = await checker.Service.RejectAsync(checker.Context, Key("reject-stale"),
                reject with { ExpectedVersion = recorded.Source.Version }, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, false), (staleReject.Outcome, staleReject.IsReplay));
            Assert.Equal((CommandOutcome.VersionConflict, true), (replayReject.Outcome, replayReject.IsReplay));
            Assert.Equal(CommandOutcome.IdempotencyConflict, otherReject.Outcome);
        }

        await using var db = run.Context();
        Assert.Equal(2, await db.Commands.CountAsync(row => row.CommandName == ReceiptDraftService.ApproveCashCommand
            || row.CommandName == ReceiptDraftService.RejectCashCommand));
        Assert.Equal(ReceiptApprovalStatuses.Pending, (await db.ReceiptDrafts.SingleAsync()).ApprovalStatus);
        Assert.Empty(await db.ReceiptRejections.ToListAsync());
    }

    [Fact]
    public async Task Another_companys_cash_receipt_is_not_found_for_approve_and_reject()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "isolation")).Resource!;

        await using (var foreign = run.Approvals(Checker, OtherCompany))
        {
            var approve = await foreign.Service.ApproveAsync(foreign.Context, Key("foreign-approve"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            var reject = await foreign.Service.RejectAsync(foreign.Context, Key("foreign-reject"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_source_not_found"),
                (approve.Outcome, Assert.Single(approve.Issues).Code));
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_source_not_found"),
                (reject.Outcome, Assert.Single(reject.Issues).Code));
        }

        await using var db = run.Context();
        var receipt = await db.ReceiptDrafts.SingleAsync();
        Assert.Equal((ReceiptApprovalStatuses.Pending, (string?)null), (receipt.ApprovalStatus, receipt.ApprovedBy));
        Assert.Empty(await db.ReceiptRejections.IgnoreQueryFilters().ToListAsync());
        Assert.Single(await db.MoneyEvents.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task After_a_rejection_the_receipt_and_its_reversal_net_to_zero_once_in_every_reader_and_allocation_is_refused()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var kept = (await run.RecordCashAsync(cash, "500.00", "kept")).Resource!;
        var rejectedReceipt = (await run.RecordCashAsync(cash, "300.00", "rejected")).Resource!;
        CommandResult rejected;
        await using (var checker = run.Approvals(Checker))
        {
            rejected = await checker.Service.RejectAsync(checker.Context, Key("readers"),
                new RejectCashReceiptRequest(rejectedReceipt.Source.Id, rejectedReceipt.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
        }
        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        var reversalId = rejected.Resource!.ReversalSourceId!.Value;

        await using var readers = run.Readers(Checker);
        // Party ledger statement: both receipts are credits, the rejection's reversal is ONE debit pointing at its receipt.
        var statement = await readers.Ledger.ReadAuthorizedAsync(readers.Context,
            new PartyLedgerRequest(Party, Account, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);
        var currency = Assert.Single(statement.Ledger!.Currencies);
        Assert.Equal(3, currency.Entries.Count);
        var reversalRow = Assert.Single(currency.Entries, entry => entry.Kind == PartyLedgerEntryKind.ManualReceiptReversal);
        Assert.Equal((reversalId, (Guid?)rejectedReceipt.Source.Id, PartyLedgerSide.Debit, "300.00", Today),
            (reversalRow.SourceId, reversalRow.ReversesSourceId, reversalRow.Side, reversalRow.Amount.Money!.Amount,
                reversalRow.OccurredOn));
        Assert.Equal((PartyLedgerBalanceSide.Credit, "500.00"),
            (currency.ClosingBalance.Side!.Value, currency.ClosingBalance.Amount.Money!.Amount));

        // Party balance over every fact: only the kept receipt is left.
        var balance = Assert.Single((await readers.Ledger.SummarizeAuthorizedAsync(readers.Context,
            new PartyBalanceRequest(Party, Account), CancellationToken.None)).Balance!.Currencies);
        Assert.Equal((PartyLedgerBalanceSide.Credit, "500.00"), (balance.Balance.Side!.Value, balance.Balance.Amount.Money!.Amount));

        // Sales risk port: a rejected receipt is not a payment and its reversal event is never one. 2A (SENTETIK onay kaydı 2A,
        // 22 Aralık 2026): the kept receipt is still Pending, so it is not one yet either; once approved it is the only one.
        var pendingRisk = await readers.Risk.ReadPartyRiskAsync(Party, Account);
        Assert.Empty(pendingRisk.BalanceDeductions!.Amounts);
        await using (var checker = run.Approvals(Checker))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Service.ApproveAsync(checker.Context, Key("readers-approve-kept"),
                new ApproveCashReceiptRequest(kept.Source.Id, kept.Source.Version), CancellationToken.None)).Outcome);
        }

        var risk = await readers.Risk.ReadPartyRiskAsync(Party, Account);
        Assert.Equal([new GoymenERP.Modules.Sales.Application.Contracts.SalesPartyRiskAmountV1(Currency, 500m)],
            risk.BalanceDeductions!.Amounts);

        // Balance transfer snapshot: neither the rejected receipt nor its reversal can move.
        var snapshot = await FinancePartyBalanceTransferSnapshotReader.ReadAsync(readers.Db, readers.Ledger, readers.Context,
            Owner(), CancellationToken.None);
        Assert.Equal([kept.Source.Id], snapshot!.Sources.Where(source => source.Kind == FinanceBalanceAssignmentKinds.Receipt)
            .Select(source => source.SourceId).ToArray());

        // List: the rejected receipt reads as reversed, the kept one as recorded, the reversal once.
        var page = (await readers.Receipts.ListAuthorizedAsync(readers.Context, new SourceListRequest(null),
            CancellationToken.None)).Resource!;
        Assert.Equal(3, page.Items.Count);
        Assert.Equal(SourceStage.Reversed, page.Items.Single(item => item.Id == rejectedReceipt.Source.Id).Stage);
        Assert.Equal(SourceStage.Recorded, page.Items.Single(item => item.Id == kept.Source.Id).Stage);
        Assert.Single(page.Items, item => item.Id == reversalId);

        // FNS-D212: neither the rejected receipt nor its reversal can be allocated afterwards.
        var openItem = await run.SeedOpenItemAsync();
        foreach (var (sourceId, version, key) in new[]
                 {
                     (rejectedReceipt.Source.Id, rejected.Resource.Source.Version, "allocate-rejected"),
                     (reversalId, "1", "allocate-reversal"),
                 })
        {
            var allocation = await readers.Allocations.CreateAsync(readers.Context, Key(key),
                new CreateFinanceAllocationRequest(Guid.NewGuid(), sourceId, version, openItem, "1", "100.00", "SENTETIK"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "finance_source_already_reversed"),
                (allocation.Outcome, Assert.Single(allocation.Issues).Code));
        }
    }

    private static async Task AssertUntouchedAsync(Run run, Guid receiptId)
    {
        await using var db = run.Context();
        var receipt = await db.ReceiptDrafts.SingleAsync(row => row.Id == receiptId);
        Assert.Equal((ReceiptApprovalStatuses.Pending, (string?)null), (receipt.ApprovalStatus, receipt.ApprovedBy));
        Assert.Empty(await db.ReceiptRejections.ToListAsync());
        Assert.Single(await db.MoneyEvents.ToListAsync());
        Assert.Empty(await db.Commands.Where(row => row.CommandName == ReceiptDraftService.ApproveCashCommand
            || row.CommandName == ReceiptDraftService.RejectCashCommand).ToListAsync());
    }

    private static FinancePartyBalanceTransferOwnerProofV1 Owner() => new(Company, Party, Account, "1", "1",
        "SENTETIK-ONCEKI", "SENTETIK onceki cari", Guid.NewGuid(), Guid.NewGuid(), "1", "1", "SENTETIK-HALEF",
        "SENTETIK halef cari", FinancePartyBalanceTransferLinkKindV1.Succession, null, null, null);

    private sealed partial class Run
    {
        public sealed record ReaderScope(FinanceDbContext Db, FinanceContext Context, PartyLedgerService Ledger,
            FinanceSalesPartyRiskReadPortV1 Risk, IManualReceiptService Receipts, IFinanceAllocationService Allocations)
            : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => Db.DisposeAsync();
        }

        /// <summary>The readers of the same store, each through its real service.</summary>
        public ReaderScope Readers(string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            var collector = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            var user = new User(actor);
            var receipts = new ReceiptDraftService(db, companyContext, user, new AllowAll(), new BankReader(), new PartyPort(),
                new SettingsPort(), collector, new FinanceReceiptDraftBinding(FinanceMoneyOperations.ManualBankReceiptV1),
                Envelope(FinancePermissionNames.DraftSave), Clock, Envelope(FinancePermissionNames.Record), new OpenPeriod());
            return new ReaderScope(db, new FinanceContext(Company, actor, $"cash-readers-{Guid.NewGuid():N}", null),
                new PartyLedgerService(db, companyContext, user, new AllowAll()),
                new FinanceSalesPartyRiskReadPortV1(db, companyContext), receipts,
                new FinanceAllocationService(db, companyContext, user, new AllowAll(), collector,
                    Envelope(FinancePermissionNames.AllocationWrite), Clock));
        }

        public async Task<Guid> SeedOpenItemAsync()
        {
            await using var db = Context();
            var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
            var row = new FinanceOpenItemRow
            {
                Direction = FinanceOpenItemDirectionCodes.Receivable,
                Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency,
                OriginalAmountText = "1000.00", OutstandingAmountText = "1000.00", DueOn = new DateOnly(2026, 12, 31),
                Status = FinanceOpenItemStatuses.Open, Version = 1,
                CreatedBy = "SENTETIK", CreatedAtUtc = at, UpdatedBy = "SENTETIK", UpdatedAtUtc = at,
            };
            db.OpenItems.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        }
    }

    /// <summary>A settable server clock (a test input, not a time-zone policy).</summary>
    private sealed class SettableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>
    /// The approval permission as a test input: a fixed decision, or one that is withdrawn once the amount permission has been
    /// asked (after <c>allowedDecisionChecks</c> further approval checks), to reach the fences right before the save and the
    /// commit.
    /// </summary>
    private sealed class SwitchablePermissions : IFinancePermissionPort
    {
        private int? allowedAfterAmount;
        private int afterAmount = -1;

        public PermissionDecision Decision { get; set; } = PermissionDecision.Allowed;

        /// <summary>One action this person does not have (FNS-D263).</summary>
        public FinanceAction? Missing { get; set; }

        public void LoseAfterAmountRead(int allowedDecisionChecks)
        {
            allowedAfterAmount = allowedDecisionChecks;
            afterAmount = -1;
        }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            if (action == Missing) return Task.FromResult(PermissionDecision.Denied);
            if (action == FinanceAction.ReadAmount)
            {
                if (allowedAfterAmount is not null && afterAmount < 0) afterAmount = 0;
                return Task.FromResult(PermissionDecision.Allowed);
            }

            if (action != FinanceAction.ApproveRecordedReceipt) return Task.FromResult(PermissionDecision.Allowed);
            if (afterAmount >= 0 && afterAmount++ >= allowedAfterAmount) return Task.FromResult(PermissionDecision.Denied);
            return Task.FromResult(Decision);
        }
    }
}
