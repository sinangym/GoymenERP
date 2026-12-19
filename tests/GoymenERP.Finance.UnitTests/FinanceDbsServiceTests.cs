using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D201 (E-41; FNS-D3, DEC-FIN-008): DBS lines (maker-checker), usage and remaining limit, assignments with their
/// settlement by the bank payment's allocation and cancellation. SENTETIK / NOT_ENV service evidence; the real-SQL
/// constraints and the migration Down guard are proven in the relational acceptance tests.
/// </summary>
public sealed class FinanceDbsServiceTests
{
    private static readonly DateOnly InvoiceDay = new(2026, 12, 1);
    private static readonly DateOnly DueDay = new(2027, 1, 15);

    [Fact]
    public async Task An_approved_line_tracks_usage_and_remaining_limit_and_moves_no_money()
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "1000.00");
        var first = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "600.00");
        var second = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "300.00");

        var a = await run.Proposer.AssignAsync(run.ProposerContext, new("assign-1"), run.Assign(line, first, "600.00"), default);
        var b = await run.Proposer.AssignAsync(run.ProposerContext, new("assign-2"), run.Assign(line, second, "250.00"), default);

        Assert.Equal(CommandOutcome.Succeeded, b.Outcome);
        Assert.Equal(("850.00", "150.00", false, 2, (DateOnly?)DueDay),
            (b.Line!.UsedAmount, b.Line.RemainingAmount, b.Line.ExceedsLimit, b.Line.OpenAssignmentCount, b.Line.NextDueDate));
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.MoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToArrayAsync());
        Assert.Empty(await run.Db.Allocations.ToArrayAsync());
        Assert.All(await run.Db.OpenItems.ToArrayAsync(), item => Assert.Equal(1L, item.Version));
        var workspace = await run.Approver.WorkspaceAsync(run.ApproverContext, default);
        Assert.Equal("150.00", Assert.Single(workspace.Resource!.Lines).RemainingAmount);
        Assert.Equal(CommandOutcome.Succeeded, a.Outcome);
    }

    [Fact]
    public async Task Above_the_limit_the_assignment_is_recorded_with_a_warning()
    {
        // FNS-D95 analogy (ASSUMPTION, NEEDS-SINAN): a bank limit excess warns, it does not block the record.
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Payment, "100.00", counterparty: false);
        var item = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Payable, "150.00");

        var assigned = await run.Proposer.AssignAsync(run.ProposerContext, new("over"), run.Assign(line, item, "150.00"), default);

        Assert.Equal(CommandOutcome.Succeeded, assigned.Outcome);
        Assert.Equal(("150.00", "-50.00", true), (assigned.Line!.UsedAmount, assigned.Line.RemainingAmount, assigned.Line.ExceedsLimit));
        Assert.Contains("aşıldı", run.Audit.Events.Last().Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_proposer_cannot_approve_and_a_rejection_needs_a_reason_and_changes_nothing()
    {
        await using var run = new Run();
        var proposed = await run.Proposer.ProposeAsync(run.ProposerContext, new("open"), run.OpenRequest(FinanceDbsDirectionV1.Collection,
            "500.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);

        var self = await run.Proposer.ApproveAsync(run.ProposerContext, new("self"), proposed.Proposal!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.Denied, FinanceDbsCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var bare = await run.Approver.RejectAsync(run.ApproverContext, new("bare"), proposed.Proposal.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid), (bare.Outcome, bare.Code));
        var second = await run.Proposer.ProposeAsync(run.ProposerContext, new("twice"),
            run.OpenRequest(FinanceDbsDirectionV1.Collection, "600.00") with { LineId = proposed.Proposal.LineId }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AlreadyPending), (second.Outcome, second.Code));

        var rejected = await run.Approver.RejectAsync(run.ApproverContext, new("reject"), proposed.Proposal.Id,
            new("1", "SENTETIK banka teyidi yok"), default);

        Assert.Equal(FinanceDbsProposalStatusV1.Rejected, rejected.Proposal!.Status);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.DbsLines.ToArrayAsync());
        var again = await run.Approver.ApproveAsync(run.ApproverContext, new("late"), proposed.Proposal.Id, new("2", null), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceDbsCodesV1.NotPending), (again.Outcome, again.Code));
    }

    [Fact]
    public async Task A_limit_change_and_a_close_are_approved_at_the_line_version_and_an_open_assignment_blocks_the_close()
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "100.00");
        var item = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "40.00");
        var assigned = await run.Proposer.AssignAsync(run.ProposerContext, new("a"), run.Assign(line, item, "40.00"), default);

        var change = await run.Proposer.ProposeAsync(run.ProposerContext, new("change"), run.Change(line, "1", "250.00"), default);
        var changed = await run.Approver.ApproveAsync(run.ApproverContext, new("change-ok"), change.Proposal!.Id, new("1", null), default);
        Assert.Equal(("250.00", "210.00", "2"), (changed.Line!.LimitAmount, changed.Line.RemainingAmount, changed.Line.Version));

        var stale = await run.Proposer.ProposeAsync(run.ProposerContext, new("stale"), run.Change(line, "1", "300.00"), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), (stale.Outcome, stale.Code));
        var close = await run.Proposer.ProposeAsync(run.ProposerContext, new("close"), run.Close(line, "2"), default);
        var blocked = await run.Approver.ApproveAsync(run.ApproverContext, new("close-ok"), close.Proposal!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineHasOpenAssignments), (blocked.Outcome, blocked.Code));

        await run.Proposer.CancelAsync(run.ProposerContext, new("cancel"), assigned.Assignment!.Id, new("1", "SENTETIK banka reddetti"), default);
        var closed = await run.Approver.ApproveAsync(run.ApproverContext, new("close-ok-2"), close.Proposal.Id, new("1", null), default);
        Assert.Equal(FinanceDbsLineStatusV1.Closed, closed.Line!.Status);
        var after = await run.Proposer.AssignAsync(run.ProposerContext, new("after"), run.Assign(line, item, "10.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotActive), (after.Outcome, after.Code));
    }

    [Theory]
    [InlineData("direction")]
    [InlineData("account")]
    [InlineData("currency")]
    [InlineData("amount")]
    [InlineData("closed")]
    [InlineData("due")]
    [InlineData("twice")]
    public async Task An_assignment_outside_the_rules_is_a_stated_refusal(string fault)
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "1000.00");
        var item = fault switch
        {
            "direction" => await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Payable, "10.00"),
            "account" => await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00", account: Guid.NewGuid()),
            "currency" => await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00", currency: Guid.NewGuid()),
            "closed" => await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00", status: FinanceOpenItemStatuses.Closed),
            _ => await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00"),
        };
        if (fault == "twice") await run.Proposer.AssignAsync(run.ProposerContext, new("first"), run.Assign(line, item, "5.00"), default);
        var request = fault switch
        {
            "amount" => run.Assign(line, item, "10.01"),
            "due" => run.Assign(line, item, "10.00") with { DueDate = InvoiceDay.AddDays(-1) },
            _ => run.Assign(line, item, "5.00"),
        };
        var expected = fault switch
        {
            "direction" => FinanceDbsCodesV1.ItemDirectionMismatch,
            "account" => FinanceDbsCodesV1.ItemAccountMismatch,
            "currency" => FinanceDbsCodesV1.ItemCurrencyMismatch,
            "amount" => FinanceDbsCodesV1.AmountExceedsOutstanding,
            "closed" => FinanceDbsCodesV1.ItemNotOpen,
            "due" => FinanceDbsCodesV1.DueBeforeItem,
            _ => FinanceDbsCodesV1.ItemAlreadyAssigned,
        };

        var refused = await run.Proposer.AssignAsync(run.ProposerContext, new("refused"), request, default);

        Assert.Equal((CommandOutcome.ValidationFailed, expected), (refused.Outcome, refused.Code));
        run.Db.ChangeTracker.Clear();
        Assert.Equal(fault == "twice" ? 1 : 0, await run.Db.DbsAssignments.CountAsync());
    }

    [Fact]
    public async Task Only_the_bank_payments_allocation_on_the_same_item_and_amount_settles_an_assignment()
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "1000.00");
        var item = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "400.00");
        var other = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "400.00");
        var assigned = await run.Proposer.AssignAsync(run.ProposerContext, new("a"), run.Assign(line, item, "400.00"), default);
        var wrongItem = await run.SeedAllocationAsync(other, "400.00");
        var wrongAmount = await run.SeedAllocationAsync(item, "399.99");
        var bankPaid = await run.SeedAllocationAsync(item, "400.00");

        var earlier = await run.SeedAllocationAsync(item, "400.00", before: true);
        var cash = await run.SeedAllocationAsync(item, "400.00", cash: true);
        foreach (var (allocation, code) in new[] { (Guid.NewGuid(), FinanceDbsCodesV1.AllocationNotFound),
            (wrongItem, FinanceDbsCodesV1.AllocationMismatch), (wrongAmount, FinanceDbsCodesV1.AllocationMismatch),
            // Review B (#1470) P1: a collection recorded before the assignment is not the bank's DBS payment.
            (earlier, FinanceDbsCodesV1.AllocationBeforeAssignment),
            // Review A/B (#1470): a cash receipt never settles a DBS assignment.
            (cash, FinanceDbsCodesV1.AllocationNotBank) })
        {
            var refused = await run.Proposer.SettleAsync(run.ProposerContext, new("settle-" + code + allocation), assigned.Assignment!.Id,
                new("1", allocation), default);
            Assert.Equal((CommandOutcome.ValidationFailed, code), (refused.Outcome, refused.Code));
        }
        var settled = await run.Proposer.SettleAsync(run.ProposerContext, new("settle"), assigned.Assignment!.Id, new("1", bankPaid), default);

        Assert.Equal((FinanceDbsAssignmentStatusV1.Settled, (Guid?)bankPaid), (settled.Assignment!.Status, settled.Assignment.SettlementAllocationId));
        Assert.Equal(("0", "1000.00"), (settled.Line!.UsedAmount, settled.Line.RemainingAmount));
        var replay = await run.Proposer.SettleAsync(run.ProposerContext, new("settle"), assigned.Assignment.Id, new("1", bankPaid), default);
        Assert.True(replay.Replayed);
        var cancel = await run.Proposer.CancelAsync(run.ProposerContext, new("cancel"), assigned.Assignment.Id, new("2", "SENTETIK"), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceDbsCodesV1.AssignmentNotOpen), (cancel.Outcome, cancel.Code));
        // Review A/B (#1470) P2: once the settling allocation is released, the assignment uses the limit again and the
        // line does not close.
        await run.ReleaseAllocationAsync(bankPaid);
        var detail = await run.Approver.LineAsync(run.ApproverContext, line, default);
        Assert.Equal(("400.00", "600.00", 1), (detail.Resource!.Line.UsedAmount, detail.Resource.Line.RemainingAmount,
            detail.Resource.Line.OpenAssignmentCount));
        var close = await run.Proposer.ProposeAsync(run.ProposerContext, new("close"), run.Close(line, "1"), default);
        var blocked = await run.Approver.ApproveAsync(run.ApproverContext, new("close-ok"), close.Proposal!.Id, new("1", null), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineHasOpenAssignments), (blocked.Outcome, blocked.Code));

        // Review A (#1470 86725de) P2: the item cannot be assigned twice meanwhile; a new bank allocation re-settles it.
        var twice = await run.Proposer.AssignAsync(run.ProposerContext, new("twice"), run.Assign(line, item, "400.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemAlreadyAssigned), (twice.Outcome, twice.Code));
        var paidAgain = await run.SeedAllocationAsync(item, "400.00");
        var resettled = await run.Proposer.SettleAsync(run.ProposerContext, new("resettle"), assigned.Assignment.Id,
            new("2", paidAgain), default);
        Assert.Equal((FinanceDbsAssignmentStatusV1.Settled, (Guid?)paidAgain, "3"),
            (resettled.Assignment!.Status, resettled.Assignment.SettlementAllocationId, resettled.Assignment.Version));
        Assert.Equal("0", resettled.Line!.UsedAmount);
        // Settled by an active allocation, it is closed again.
        var cancelLive = await run.Proposer.CancelAsync(run.ProposerContext, new("cancel-live"), assigned.Assignment.Id,
            new("3", "SENTETIK"), default);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceDbsCodesV1.AssignmentNotOpen), (cancelLive.Outcome, cancelLive.Code));
        // Released again, it can be cancelled instead (the bank rejected the item), and the line then closes.
        await run.ReleaseAllocationAsync(paidAgain);
        var cancelled = await run.Proposer.CancelAsync(run.ProposerContext, new("cancel-stale"), assigned.Assignment.Id,
            new("3", "SENTETIK banka reddetti"), default);
        Assert.Equal((FinanceDbsAssignmentStatusV1.Cancelled, (Guid?)null), (cancelled.Assignment!.Status, cancelled.Assignment.SettlementAllocationId));
        var closed = await run.Approver.ApproveAsync(run.ApproverContext, new("close-ok-2"), close.Proposal.Id, new("1", null), default);
        Assert.Equal(FinanceDbsLineStatusV1.Closed, closed.Line!.Status);
    }

    [Fact]
    public async Task A_decided_proposal_and_a_closed_assignment_never_change_again_and_nothing_is_deleted()
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "10.00");
        var item = await run.SeedItemAsync(FinanceOpenItemDirectionCodes.Receivable, "10.00");
        var assigned = await run.Proposer.AssignAsync(run.ProposerContext, new("a"), run.Assign(line, item, "10.00"), default);
        await run.Proposer.CancelAsync(run.ProposerContext, new("c"), assigned.Assignment!.Id, new("1", "SENTETIK"), default);
        run.Db.ChangeTracker.Clear();

        var proposal = await run.Db.DbsProposals.SingleAsync();
        proposal.Status = FinanceDbsStates.Rejected;
        proposal.DecisionReason = "SENTETIK ikinci karar";
        proposal.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        var assignment = await run.Db.DbsAssignments.SingleAsync();
        assignment.Status = FinanceDbsStates.AssignmentSettled;
        assignment.Version++;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        run.Db.DbsLines.Remove(await run.Db.DbsLines.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(FinanceAction.ReadDbs)]
    [InlineData(FinanceAction.ProposeDbs)]
    [InlineData(FinanceAction.ReadPartyLedgerAmount)]
    public async Task Without_the_dbs_or_amount_permission_nothing_is_read_or_stored(FinanceAction denied)
    {
        await using var run = new Run();
        var service = run.ProposerWith(denied);
        var proposed = await service.ProposeAsync(run.ProposerContext, new("denied"), run.OpenRequest(FinanceDbsDirectionV1.Collection,
            "10.00"), default);
        Assert.Equal(CommandOutcome.Denied, proposed.Outcome);
        Assert.Equal(denied == FinanceAction.ProposeDbs ? ReadOutcome.Found : ReadOutcome.Denied,
            (await service.WorkspaceAsync(run.ProposerContext, default)).Outcome);
        run.Db.ChangeTracker.Clear();
        Assert.Empty(await run.Db.DbsProposals.ToArrayAsync());
    }

    [Fact]
    public async Task Another_companys_line_is_not_found_and_not_listed()
    {
        await using var run = new Run();
        var line = await run.OpenLineAsync(FinanceDbsDirectionV1.Collection, "10.00");
        var (other, context) = run.InOtherCompany();

        Assert.Equal(ReadOutcome.NotFound, (await other.LineAsync(context, line, default)).Outcome);
        Assert.Empty((await other.WorkspaceAsync(context, default)).Resource!.Lines);
        var change = await other.ProposeAsync(context, new("foreign"), run.Change(line, "1", "20.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotFound), (change.Outcome, change.Code));
    }

    [Fact]
    public async Task A_line_needs_an_available_bank_and_a_currency_candidate_and_a_collection_line_names_its_customer()
    {
        await using var run = new Run();
        run.Parties.Status = FinanceCreditLenderStatusV1.Inactive;
        var inactive = await run.Proposer.ProposeAsync(run.ProposerContext, new("inactive"),
            run.OpenRequest(FinanceDbsDirectionV1.Collection, "10.00"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.BankNotAvailable), (inactive.Outcome, inactive.Code));
        run.Parties.Status = FinanceCreditLenderStatusV1.Available;
        var currency = await run.Proposer.ProposeAsync(run.ProposerContext, new("currency"),
            run.OpenRequest(FinanceDbsDirectionV1.Collection, "10.00") with { CurrencyId = Guid.NewGuid() }, default);
        Assert.Equal((CommandOutcome.ValidationFailed, "currency_not_a_candidate"), (currency.Outcome, currency.Code));
        var noCustomer = await run.Proposer.ProposeAsync(run.ProposerContext, new("no-customer"),
            run.OpenRequest(FinanceDbsDirectionV1.Collection, "10.00") with { CounterpartyPartyId = null, CounterpartyCompanyAccountId = null },
            default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid), (noCustomer.Outcome, noCustomer.Code));
    }

    [Fact]
    public void The_finance_names_match_the_central_catalogue_and_map_to_their_own_actions()
    {
        Assert.Equal(ErpPermissions.FinanceDbsRead, FinanceDbsPermissionsV1.Read);
        Assert.Equal(ErpPermissions.FinanceDbsPropose, FinanceDbsPermissionsV1.Propose);
        Assert.Equal(ErpPermissions.FinanceDbsApprove, FinanceDbsPermissionsV1.Approve);
        Assert.Equal(FinanceDbsPermissionsV1.Read, FinancePermissionPort.NameOf(FinanceAction.ReadDbs));
        Assert.Equal(FinanceDbsPermissionsV1.Propose, FinancePermissionPort.NameOf(FinanceAction.ProposeDbs));
        Assert.Equal(FinanceDbsPermissionsV1.Approve, FinancePermissionPort.NameOf(FinanceAction.ApproveDbs));
    }

    private sealed class Run : IAsyncDisposable
    {
        public const string ProposerId = "SENTETIK-hazirlayan";
        public const string ApproverId = "SENTETIK-onaylayan";
        public Guid Company { get; } = Guid.NewGuid();
        public Guid Customer { get; } = Guid.NewGuid();
        public Guid CustomerAccount { get; } = Guid.NewGuid();
        public Guid Bank { get; } = Guid.NewGuid();
        public Guid BankAccount { get; } = Guid.NewGuid();
        public Guid Lira { get; } = SettingsCurrencyIdentitiesV1.TurkishLira;
        public FinanceDbContext Db { get; }
        public FinanceContext ProposerContext { get; }
        public FinanceContext ApproverContext { get; }
        public FinanceDbsServiceV1 Proposer { get; }
        public FinanceDbsServiceV1 Approver { get; }
        public Collector Audit { get; } = new();
        public PartyPort Parties { get; } = new();
        public string DatabaseName { get; } = Guid.NewGuid().ToString();

        public Run()
        {
            var company = new CompanyContext(); company.Set(Company);
            Db = new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            ProposerContext = new(Company, ProposerId, "SENTETIK-correlation-1", null);
            ApproverContext = new(Company, ApproverId, "SENTETIK-correlation-2", null);
            Proposer = Service(Db, company, Company, ProposerId, null);
            Approver = Service(Db, company, Company, ApproverId, null);
        }

        private FinanceDbsServiceV1 Service(FinanceDbContext db, CompanyContext company, Guid companyId, string actor, FinanceAction? denied) =>
            new(db, company, new User(companyId, actor), new Permissions(denied), new Currencies(Lira), Parties, Audit,
                new(new(FinanceDbsPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"), new(FinanceDbsPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web")),
                TimeProvider.System);

        public FinanceDbsServiceV1 ProposerWith(FinanceAction denied)
        {
            var company = new CompanyContext(); company.Set(Company);
            return Service(Db, company, Company, ProposerId, denied);
        }

        public (FinanceDbsServiceV1 Service, FinanceContext Context) InOtherCompany()
        {
            var otherCompany = Guid.NewGuid();
            var company = new CompanyContext(); company.Set(otherCompany);
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(DatabaseName).Options, company);
            return (Service(db, company, otherCompany, ProposerId, null), new FinanceContext(otherCompany, ProposerId, "SENTETIK-correlation-3", null));
        }

        public ProposeFinanceDbsLineV1 OpenRequest(FinanceDbsDirectionV1 direction, string limit, bool counterparty = true) =>
            new(Guid.NewGuid(), FinanceDbsProposalKindV1.Open, Guid.NewGuid(), null, direction, Bank, BankAccount,
                counterparty ? Customer : null, counterparty ? CustomerAccount : null, Lira, limit, "SENTETIK banka DBS limiti");

        public ProposeFinanceDbsLineV1 Change(Guid line, string version, string limit) =>
            new(Guid.NewGuid(), FinanceDbsProposalKindV1.ChangeLimit, line, version, null, null, null, null, null, null, limit,
                "SENTETIK limit değişti");

        public ProposeFinanceDbsLineV1 Close(Guid line, string version) =>
            new(Guid.NewGuid(), FinanceDbsProposalKindV1.Close, line, version, null, null, null, null, null, null, null,
                "SENTETIK hat kapandı");

        public async Task<Guid> OpenLineAsync(FinanceDbsDirectionV1 direction, string limit, bool counterparty = true)
        {
            var proposed = await Proposer.ProposeAsync(ProposerContext, new("open-" + Guid.NewGuid().ToString("N")),
                OpenRequest(direction, limit, counterparty), default);
            var approved = await Approver.ApproveAsync(ApproverContext, new("open-ok-" + Guid.NewGuid().ToString("N")),
                proposed.Proposal!.Id, new("1", null), default);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            return approved.Line!.Id;
        }

        public AssignFinanceDbsV1 Assign(Guid line, Guid item, string amount) =>
            new(Guid.NewGuid(), line, item, "1", amount, DueDay, "SENTETIK-DBS-1");

        public async Task<Guid> SeedItemAsync(int direction, string amount, Guid? account = null, Guid? currency = null, int? status = null)
        {
            var id = Guid.NewGuid();
            Db.OpenItems.Add(new()
            {
                Id = id, CompanyId = Company, Direction = direction,
                SourceKind = direction == FinanceOpenItemDirectionCodes.Receivable
                    ? FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
                SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64), PartyId = Customer,
                CompanyAccountId = account ?? CustomerAccount, CurrencyId = currency ?? Lira, OriginalAmountText = amount,
                OutstandingAmountText = status == FinanceOpenItemStatuses.Closed ? "0" : amount,
                Status = status ?? FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = InvoiceDay,
                CreatedBy = ProposerId, UpdatedBy = ProposerId, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); return id;
        }

        /// <summary>A receipt allocation on the item; by default from a bank receipt, made now (after any earlier assignment).</summary>
        public async Task<Guid> SeedAllocationAsync(Guid item, string amount, bool before = false, bool cash = false)
        {
            var id = Guid.NewGuid();
            var receipt = Guid.NewGuid();
            Db.ReceiptDrafts.Add(new()
            {
                Id = receipt, CompanyId = Company, Version = 1, PartyId = Customer, CompanyAccountId = CustomerAccount,
                TreasuryAccountId = Guid.NewGuid(), CurrencyId = Lira, AmountText = amount, OccurredOn = DueDay,
                CreatedBy = ProposerId, UpdatedBy = ProposerId, TreasuryKind = cash ? TreasuryKinds.Cash : TreasuryKinds.Bank,
            });
            Db.Allocations.Add(new()
            {
                Id = id, CompanyId = Company, SourceId = receipt, OpenItemId = item, CurrencyId = Lira, AmountText = amount,
                Reason = "SENTETIK banka DBS ödemesi", Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = ProposerId,
                CreatedAtUtc = before ? DateTimeOffset.UnixEpoch : DateTimeOffset.UtcNow.AddMinutes(1), EconomicDate = DueDay,
            });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); return id;
        }

        public async Task ReleaseAllocationAsync(Guid allocation)
        {
            var row = await Db.Allocations.SingleAsync(x => x.Id == allocation);
            row.Status = FinanceAllocationStatuses.Released;
            row.Version++;
            row.ReleasedBy = ProposerId;
            row.ReleasedAtUtc = DateTimeOffset.UtcNow;
            row.ReleaseEconomicDate = DueDay;
            row.ReleaseReason = "SENTETIK";
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class PartyPort : IFinanceCreditLenderPortV1
    {
        public FinanceCreditLenderStatusV1 Status { get; set; } = FinanceCreditLenderStatusV1.Available;

        public Task<FinanceCreditLenderAnswerV1> ReadAsync(Guid companyId, Guid partyId, Guid companyPartyAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FinanceCreditLenderAnswerV1(companyId, partyId, companyPartyAccountId, Status, "SENTETIK Banka", 1, 1));
    }

    private sealed class Currencies(Guid lira) : ISettingsMoneyCandidateReaderV2
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(string operation,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(FinanceDbsServiceV1.CurrencyOperation, operation);
            return Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(lira, "TRY", "Türk lirası")]);
        }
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

    private sealed class Collector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];
        public void Enqueue(AuditEventDraft item) => Events.Add(item);
    }
}
