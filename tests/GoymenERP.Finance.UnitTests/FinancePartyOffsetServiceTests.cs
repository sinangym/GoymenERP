using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-F (FNS-D157, FNS-D144): the approved party offset — maker-checker, both items lowered once in one save, no money
/// movement, stated refusals, idempotent replay and the as-of open item read. SENTETIK / NOT_ENV service evidence; the
/// real-SQL constraints and the migration Down guard are proven in the relational acceptance tests.
/// </summary>
public sealed class FinancePartyOffsetServiceTests
{
    private static readonly DateOnly InvoiceDay = new(2026, 12, 1);
    private static readonly DateOnly OffsetDay = new(2026, 12, 5);

    [Fact]
    public async Task Approved_offset_lowers_both_items_once_without_any_money_movement_and_replays_the_same_answer()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "1000.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "400.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("offset-propose"),
            run.Request(receivable, payable, "400.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        Assert.Equal(FinancePartyOffsetStatusV1.Proposed, proposed.Resource!.Status);
        run.Db.ChangeTracker.Clear();
        Assert.All(await run.Db.OpenItems.ToArrayAsync(), item => Assert.Equal(1L, item.Version));

        var approved = await run.Approver.ApproveAsync(run.ApproverContext, new("offset-approve"), proposed.Resource.Id,
            new("1", null), default);

        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        Assert.Equal(FinancePartyOffsetStatusV1.Approved, approved.Resource!.Status);
        Assert.Equal(Run.ApproverId, approved.Resource.DecidedBy);
        run.Db.ChangeTracker.Clear();
        var receivableRow = await run.Db.OpenItems.SingleAsync(x => x.Id == receivable);
        var payableRow = await run.Db.OpenItems.SingleAsync(x => x.Id == payable);
        Assert.Equal(("600.00", FinanceOpenItemStatuses.Open, 2L),
            (receivableRow.OutstandingAmountText, receivableRow.Status, receivableRow.Version));
        Assert.Equal(("0.00", FinanceOpenItemStatuses.Closed, 2L),
            (payableRow.OutstandingAmountText, payableRow.Status, payableRow.Version));
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.Allocations.ToArrayAsync());
        Assert.Empty(await run.Db.PaymentAllocations.ToArrayAsync());
        Assert.Equal(["finance.party-offset.proposed.v1", "finance.party-offset.approved.v1"],
            run.Audit.Events.Select(x => x.EventType));

        var replay = await run.Approver.ApproveAsync(run.ApproverContext, new("offset-approve"), proposed.Resource.Id,
            new("1", null), default);
        Assert.True(replay.Replayed);
        Assert.Equal(approved.Resource, replay.Resource);
        run.Db.ChangeTracker.Clear();
        Assert.Equal("600.00", (await run.Db.OpenItems.SingleAsync(x => x.Id == receivable)).OutstandingAmountText);
    }

    [Fact]
    public async Task The_proposer_cannot_approve_their_own_offset_and_nothing_changes()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("self-propose"),
            run.Request(receivable, payable, "100.00"), default);

        var self = await run.Proposer.ApproveAsync(run.ProposerContext, new("self-approve"), proposed.Resource!.Id,
            new("1", null), default);

        Assert.Equal((CommandOutcome.Denied, FinancePartyOffsetCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        run.Db.ChangeTracker.Clear();
        Assert.All(await run.Db.OpenItems.ToArrayAsync(), item => Assert.Equal(("100.00", 1L), (item.OutstandingAmountText, item.Version)));
        Assert.Equal(FinancePartyOffsetStatuses.Proposed, (await run.Db.PartyOffsets.SingleAsync()).Status);
    }

    [Theory]
    [InlineData("foreign", FinancePartyOffsetCodesV1.ForeignCurrencyPending)]
    [InlineData("currency", FinancePartyOffsetCodesV1.CurrencyMismatch)]
    [InlineData("account", FinancePartyOffsetCodesV1.AccountMismatch)]
    [InlineData("sides", FinancePartyOffsetCodesV1.SidesInvalid)]
    [InlineData("amount", FinancePartyOffsetCodesV1.AmountExceedsOutstanding)]
    [InlineData("before", FinancePartyOffsetCodesV1.BeforeItem)]
    [InlineData("closed", FinancePartyOffsetCodesV1.ItemNotOpen)]
    [InlineData("transferred", FinancePartyOffsetCodesV1.ItemTransferred)]
    public async Task A_proposal_outside_the_offset_rules_is_a_stated_refusal_that_stores_nothing(string fault, string code)
    {
        await using var run = new Run();
        var foreign = Guid.NewGuid();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00",
            currency: fault is "foreign" ? foreign : null, status: fault == "closed" ? FinanceOpenItemStatuses.Closed : null);
        var payable = await run.SeedAsync(fault == "sides" ? FinanceOpenItemDirectionCodes.Receivable : FinanceOpenItemDirectionCodes.Payable,
            "50.00", currency: fault is "foreign" or "currency" ? foreign : null, account: fault == "account" ? Guid.NewGuid() : null);
        if (fault == "transferred")
        {
            run.Db.PartyBalanceAssignments.Add(new() { CompanyId = run.Company, Kind = FinanceBalanceAssignmentKinds.OpenItem,
                SourceId = payable, OriginalPartyId = run.Party, OriginalAccountId = run.Account, CurrentPartyId = Guid.NewGuid(),
                CurrentAccountId = Guid.NewGuid(), CurrencyId = run.Lira, AvailableAmountText = "50.00", LastTransferId = Guid.NewGuid(), Version = 1 });
            await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        }
        var request = run.Request(receivable, payable, fault == "amount" ? "50.01" : "50.00") with
        {
            OccurredOn = fault == "before" ? InvoiceDay.AddDays(-1) : OffsetDay,
        };

        var result = await run.Proposer.ProposeAsync(run.ProposerContext, new($"rule-{fault}"), request, default);

        Assert.Equal((CommandOutcome.ValidationFailed, code), (result.Outcome, result.Code));
        Assert.Empty(await run.Db.PartyOffsets.ToArrayAsync());
        Assert.Empty(run.Audit.Events);
    }

    [Fact]
    public async Task A_stale_item_version_is_a_recorded_conflict_that_the_same_key_replays()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00");
        var stale = run.Request(receivable, payable, "10.00") with { PayableExpectedVersion = "2" };

        var first = await run.Proposer.ProposeAsync(run.ProposerContext, new("stale"), stale, default);
        var again = await run.Proposer.ProposeAsync(run.ProposerContext, new("stale"), stale, default);
        var otherPayload = await run.Proposer.ProposeAsync(run.ProposerContext, new("stale"),
            stale with { Amount = "11.00" }, default);

        Assert.Equal((CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), (first.Outcome, first.Code));
        Assert.True(again.Replayed);
        Assert.Equal(first.OriginalCorrelationId, again.OriginalCorrelationId);
        Assert.Equal(CommandOutcome.IdempotencyConflict, otherPayload.Outcome);
        Assert.Empty(await run.Db.PartyOffsets.ToArrayAsync());
    }

    [Fact]
    public async Task One_open_proposal_per_item_and_a_rejection_needs_a_reason_and_ends_the_proposal()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("one"), run.Request(receivable, payable, "10.00"), default);
        var second = await run.Proposer.ProposeAsync(run.ProposerContext, new("two"), run.Request(receivable, payable, "20.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.AlreadyPending), (second.Outcome, second.Code));

        var noReason = await run.Approver.RejectAsync(run.ApproverContext, new("reject-empty"), proposed.Resource!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid), (noReason.Outcome, noReason.Code));
        var rejected = await run.Approver.RejectAsync(run.ApproverContext, new("reject"), proposed.Resource.Id,
            new("1", "SENTETIK yanlış kalem"), default);
        Assert.Equal(FinancePartyOffsetStatusV1.Rejected, rejected.Resource!.Status);
        var late = await run.Approver.ApproveAsync(run.ApproverContext, new("late"), proposed.Resource.Id, new("2", null), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.NotPending), (late.Outcome, late.Code));
        run.Db.ChangeTracker.Clear();
        Assert.All(await run.Db.OpenItems.ToArrayAsync(), item => Assert.Equal(("100.00", 1L), (item.OutstandingAmountText, item.Version)));
        var pending = await run.Approver.PendingAuthorizedAsync(run.ApproverContext, default);
        Assert.Empty(pending.Pending!.Items);
    }

    [Fact]
    public async Task Without_the_offset_permission_nothing_is_read_or_stored()
    {
        await using var run = new Run(denied: FinanceAction.ProposePartyOffset);
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00");

        var result = await run.Proposer.ProposeAsync(run.ProposerContext, new("denied"), run.Request(receivable, payable, "10.00"), default);

        Assert.Equal(CommandOutcome.Denied, result.Outcome);
        Assert.Empty(await run.Db.PartyOffsets.ToArrayAsync());
        Assert.Empty(await run.Db.PartyOffsetCommands.ToArrayAsync());
    }

    [Fact]
    public async Task The_as_of_open_item_read_dates_an_approved_offset_by_its_own_day()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("dated"), run.Request(receivable, payable, "30.00"), default);
        await run.Approver.ApproveAsync(run.ApproverContext, new("dated-approve"), proposed.Resource!.Id, new("1", null), default);
        run.Db.ChangeTracker.Clear();

        foreach (var (day, expected) in new[] { (OffsetDay.AddDays(-1), "100.00"), (OffsetDay, "70.00") })
        {
            var company = new CompanyContext(); company.Set(run.Company);
            var read = await new FinanceOpenItemReadService(run.Db, company, new User(run.Company, Run.ProposerId), new Permissions(null))
                .ListAsOfAuthorizedAsync(run.ProposerContext, day, FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            Assert.Equal(expected, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
    }

    [Fact]
    public void The_finance_names_match_the_central_catalogue_and_map_to_their_own_actions()
    {
        Assert.Equal(ErpPermissions.FinancePartyOffsetsPropose, FinancePartyOffsetPermissionsV1.Propose);
        Assert.Equal(ErpPermissions.FinancePartyOffsetsApprove, FinancePartyOffsetPermissionsV1.Approve);
        Assert.Equal(FinancePartyOffsetPermissionsV1.Propose, FinancePermissionPort.NameOf(FinanceAction.ProposePartyOffset));
        Assert.Equal(FinancePartyOffsetPermissionsV1.Approve, FinancePermissionPort.NameOf(FinanceAction.ApprovePartyOffset));
    }

    [Fact]
    public async Task A_decided_offset_is_never_decided_again_even_past_the_service()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "10.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("guard"), run.Request(receivable, payable, "10.00"), default);
        await run.Approver.ApproveAsync(run.ApproverContext, new("guard-approve"), proposed.Resource!.Id, new("1", null), default);
        run.Db.ChangeTracker.Clear();

        var row = await run.Db.PartyOffsets.SingleAsync();
        row.Status = FinancePartyOffsetStatuses.Rejected;
        row.DecisionReason = "SENTETIK ikinci karar";
        row.Version++;

        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(FinanceAction.ApprovePartyOffset)]
    [InlineData(FinanceAction.ReadPartyLedgerAmount)]
    public async Task Without_the_decision_or_amount_permission_the_offset_is_neither_decided_nor_read(FinanceAction denied)
    {
        await using var allowed = new Run();
        var receivable = await allowed.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00");
        var payable = await allowed.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "10.00");
        var proposed = await allowed.Proposer.ProposeAsync(allowed.ProposerContext, new("perm"), allowed.Request(receivable, payable, "10.00"), default);
        var limited = allowed.ApproverWith(denied);

        var decision = await limited.ApproveAsync(allowed.ApproverContext, new("perm-approve"), proposed.Resource!.Id, new("1", null), default);

        Assert.Equal(CommandOutcome.Denied, decision.Outcome);
        Assert.Equal(FinancePartyOffsetStatuses.Proposed, (await allowed.Db.PartyOffsets.AsNoTracking().SingleAsync()).Status);
        if (denied == FinanceAction.ReadPartyLedgerAmount)
            Assert.Equal(ReadOutcome.Denied, (await limited.GetAuthorizedAsync(allowed.ApproverContext, proposed.Resource.Id, default)).Outcome);
    }

    [Fact]
    public async Task Another_companys_offset_is_not_found_and_its_items_are_not_offset()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "10.00");
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("company"), run.Request(receivable, payable, "10.00"), default);
        var other = run.InOtherCompany();

        Assert.Equal(ReadOutcome.NotFound, (await other.Service.GetAuthorizedAsync(other.Context, proposed.Resource!.Id, default)).Outcome);
        var foreign = await other.Service.ProposeAsync(other.Context, new("company-other"), run.Request(receivable, payable, "1.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ItemNotFound), (foreign.Outcome, foreign.Code));
    }

    private sealed class Run : IAsyncDisposable
    {
        public const string ProposerId = "SENTETIK-hazirlayan";
        public const string ApproverId = "SENTETIK-onaylayan";
        public Guid Company { get; } = Guid.NewGuid();
        public Guid Party { get; } = Guid.NewGuid();
        public Guid Account { get; } = Guid.NewGuid();
        public Guid Lira { get; } = Guid.NewGuid();
        public FinanceDbContext Db { get; }
        public FinanceContext ProposerContext { get; }
        public FinanceContext ApproverContext { get; }
        public FinancePartyOffsetServiceV1 Proposer { get; }
        public FinancePartyOffsetServiceV1 Approver { get; }
        public Collector Audit { get; } = new();
        public string DatabaseName { get; } = Guid.NewGuid().ToString();

        public Run(FinanceAction? denied = null)
        {
            var company = new CompanyContext(); company.Set(Company);
            Db = new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            ProposerContext = new(Company, ProposerId, "SENTETIK-correlation-1", null);
            ApproverContext = new(Company, ApproverId, "SENTETIK-correlation-2", null);
            var envelopes = new FinancePartyOffsetEnvelopes(
                new(FinancePartyOffsetPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                new(FinancePartyOffsetPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web"));
            Proposer = new(Db, company, new User(Company, ProposerId), new Permissions(denied), new Period(), new Rates(Lira),
                Audit, envelopes, TimeProvider.System);
            Approver = new(Db, company, new User(Company, ApproverId), new Permissions(denied), new Period(), new Rates(Lira),
                Audit, envelopes, TimeProvider.System);
        }

        public async Task<Guid> SeedAsync(int direction, string amount, Guid? currency = null, Guid? account = null, int? status = null)
        {
            var id = Guid.NewGuid();
            Db.OpenItems.Add(new()
            {
                Id = id, CompanyId = Company, Direction = direction,
                SourceKind = direction == FinanceOpenItemDirectionCodes.Receivable
                    ? FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
                SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64), PartyId = Party,
                CompanyAccountId = account ?? Account, CurrencyId = currency ?? Lira, OriginalAmountText = amount,
                OutstandingAmountText = status == FinanceOpenItemStatuses.Closed ? "0" : amount,
                Status = status ?? FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = InvoiceDay,
                CreatedBy = ProposerId, UpdatedBy = ProposerId, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); return id;
        }

        public FinancePartyOffsetServiceV1 ApproverWith(FinanceAction denied)
        {
            var company = new CompanyContext(); company.Set(Company);
            return new(Db, company, new User(Company, ApproverId), new Permissions(denied), new Period(), new Rates(Lira), Audit,
                new(new(FinancePartyOffsetPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                    new(FinancePartyOffsetPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web")), TimeProvider.System);
        }

        /// <summary>The same store seen from another company: its query filters hide this company's rows.</summary>
        public (FinancePartyOffsetServiceV1 Service, FinanceContext Context) InOtherCompany()
        {
            var otherCompany = Guid.NewGuid();
            var company = new CompanyContext(); company.Set(otherCompany);
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            return (new(db, company, new User(otherCompany, ProposerId), new Permissions(null), new Period(), new Rates(Lira), Audit,
                new(new(FinancePartyOffsetPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                    new(FinancePartyOffsetPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web")), TimeProvider.System),
                new FinanceContext(otherCompany, ProposerId, "SENTETIK-correlation-3", null));
        }

        public ProposeFinancePartyOffsetV1 Request(Guid receivable, Guid payable, string amount) =>
            new(Guid.NewGuid(), receivable, "1", payable, "1", amount, OffsetDay, "SENTETIK aynı cari mahsup");

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class User(Guid company, string userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid id) => id == company;
    }

    private sealed class Permissions(FinanceAction? denied) : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token) =>
            Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                PermissionDecision.Allowed, PermissionDecision.Allowed));

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id, CancellationToken token) =>
            Task.FromResult(action == denied ? PermissionDecision.Denied : PermissionDecision.Allowed);
    }

    private sealed class Period : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken token) => Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    private sealed class Rates(Guid lira) : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => lira;
        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An offset reads no rate.");
    }

    private sealed class Collector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];
        public void Enqueue(AuditEventDraft item) => Events.Add(item);
    }
}
