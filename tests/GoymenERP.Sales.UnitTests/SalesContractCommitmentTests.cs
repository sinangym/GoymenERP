using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-079 / AG-108 — bağlantı (SAT-D524, K-04), the domain half: 100 t bağlantı, bound lines never above it (refused, nothing
/// moves), remaining = committed − last revisions, a revision moves only its difference (20 → 22 moves 2, remaining 78), the
/// allocation id is stable, withdrawal and the server's release (cancel → 0, close → shipped) re-open the remaining, and the strict
/// restore. Every identity is synthetic.
/// </summary>
public sealed class SalesContractCommitmentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 12, 20);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Account = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Profile = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid Ton = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Product = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private const string Seller = "synthetic-seller";
    private const string Planner = "synthetic-planner";

    private static SalesContract ActiveContract() => SalesContract.Create(Guid.NewGuid(), Company, 1, Party, Account,
        new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Profile, "3", Day, true, new DateOnly(2026, 9, 1),
            null, 2),
        new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null,
        Seller, T0);

    private static SalesContractCommitment Commitment(decimal committed = 100m) =>
        SalesContractCommitment.Create(ActiveContract(), Ton, committed, Seller, T0);

    private const string OrderApprover = "synthetic-order-approver";

    private static SalesContractBindableLine Line(decimal quantity = 60m, Guid? lineId = null, bool open = true, Guid? party = null,
        Guid? unit = null, Guid? orderId = null, string? approvedBy = OrderApprover) =>
        new(Company, orderId ?? Guid.NewGuid(), lineId ?? Guid.NewGuid(), party ?? Party, Account, Product, unit ?? Ton, quantity, 3,
            open) { ApprovedBy = approvedBy, SubmittedBy = "synthetic-order-preparer", ApprovedRevision = approvedBy is null ? null : 0 };

    /// <summary>R8: the facts of every bound line of <paramref name="commitment"/> (line quantity = allocation unless given).</summary>
    private static SalesContractIncreaseApprovalFacts Facts(SalesContractCommitment commitment, bool inEffect = true, decimal shipped = 0m,
        decimal? lineQuantity = null) =>
        new(inEffect, [.. commitment.Allocations.Where(item => item.Quantity > 0m).Select(item =>
            new SalesContractBoundLineFacts(item.OrderLineId, lineQuantity ?? item.Quantity, item.Quantity, shipped))], 0);

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    [Fact]
    public void A_new_commitment_has_the_whole_quantity_remaining_at_version_one()
    {
        var commitment = Commitment();

        Assert.Equal(100m, commitment.CommittedQuantity);
        Assert.Equal(0m, commitment.AllocatedQuantity);
        Assert.Equal(100m, commitment.Remaining);
        Assert.Equal(1, commitment.Version);
        Assert.Empty(commitment.Revisions);
    }

    [Fact]
    public void A_commitment_is_recorded_only_on_an_active_contract_with_a_positive_exact_quantity()
    {
        var pending = SalesContract.Create(Guid.NewGuid(), Company, 2, Party, Account,
            new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Profile, "3", Day, true,
                new DateOnly(2026, 9, 1), null, 2),
            new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)],
            [new SalesContractDiscountRuleInput(SalesContractDiscountKind.Line, "SENTETIK", 5m)], null, null, Seller, T0);

        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => SalesContractCommitment.Create(pending, Ton, 100m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractCommitmentQuantityInvalid,
            CodeOf(() => SalesContractCommitment.Create(ActiveContract(), Ton, 0m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractCommitmentQuantityInvalid,
            CodeOf(() => SalesContractCommitment.Create(ActiveContract(), Ton, 1.2345m, Seller, T0)));
    }

    [Fact]
    public void Bound_lines_reduce_the_remaining_and_the_total_can_never_exceed_the_commitment()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(60m), 60m, Seller, T0);
        commitment.Bind(2, Guid.NewGuid(), Line(40m), 40m, Seller, T0);

        Assert.Equal(100m, commitment.AllocatedQuantity);
        Assert.Equal(0m, commitment.Remaining);
        Assert.Equal(3, commitment.Version);

        Assert.Equal(SalesRuleCodes.ContractCommitmentExceeded,
            CodeOf(() => commitment.Bind(3, Guid.NewGuid(), Line(1m), 0.001m, Seller, T0)));
        Assert.Equal(100m, commitment.AllocatedQuantity);
        Assert.Equal(3, commitment.Version);
        Assert.Equal(2, commitment.Revisions.Count);
    }

    [Fact]
    public void A_revision_keeps_the_allocation_id_and_moves_only_the_difference_twenty_to_twenty_two_leaves_seventy_eight()
    {
        var commitment = Commitment();
        var allocation = Guid.NewGuid();
        var line = Line(30m);
        commitment.Bind(1, allocation, line, 20m, Seller, T0);
        Assert.Equal(80m, commitment.Remaining);

        var revision = commitment.Revise(2, allocation, line, 22m, Seller, null, T0);

        Assert.Equal(allocation, revision.AllocationId);
        Assert.Equal(2, revision.Revision);
        Assert.Equal(2m, revision.Delta);
        Assert.Equal(22m, commitment.AllocatedQuantity);
        Assert.Equal(78m, commitment.Remaining);
        var current = Assert.Single(commitment.Allocations);
        Assert.Equal(22m, current.Quantity);
    }

    [Fact]
    public void A_revision_above_the_remaining_is_refused_and_moves_nothing()
    {
        var commitment = Commitment();
        var first = Guid.NewGuid();
        var line = Line(90m);
        commitment.Bind(1, first, line, 70m, Seller, T0);
        commitment.Bind(2, Guid.NewGuid(), Line(30m), 25m, Seller, T0);

        Assert.Equal(SalesRuleCodes.ContractCommitmentExceeded, CodeOf(() => commitment.Revise(3, first, line, 76m, Seller, null, T0)));
        Assert.Equal(95m, commitment.AllocatedQuantity);
        Assert.Equal(3, commitment.Version);

        commitment.Revise(3, first, line, 75m, Seller, null, T0);
        Assert.Equal(0m, commitment.Remaining);
    }

    [Fact]
    public void The_same_line_is_never_bound_twice_and_a_bind_follows_the_line_and_the_customer()
    {
        var commitment = Commitment();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        commitment.Bind(1, Guid.NewGuid(), Line(50m, lineId, orderId: orderId), 10m, Seller, T0);

        Assert.Equal(SalesRuleCodes.ContractCommitmentLineAlreadyBound,
            CodeOf(() => commitment.Bind(2, Guid.NewGuid(), Line(50m, lineId, orderId: orderId), 5m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractAllocationAboveLine,
            CodeOf(() => commitment.Bind(2, Guid.NewGuid(), Line(5m), 6m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractCommitmentCustomerMismatch,
            CodeOf(() => commitment.Bind(2, Guid.NewGuid(), Line(5m, party: Guid.NewGuid()), 5m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.UnitMismatch,
            CodeOf(() => commitment.Bind(2, Guid.NewGuid(), Line(5m, unit: Guid.NewGuid()), 5m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.Bind(2, Guid.NewGuid(), Line(5m, open: false), 5m, Seller, T0)));
        Assert.Equal(10m, commitment.AllocatedQuantity);
    }

    [Fact]
    public void A_stale_expected_version_is_a_version_conflict()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(), 10m, Seller, T0);

        Assert.Throws<SalesVersionConflictException>(() => commitment.Bind(1, Guid.NewGuid(), Line(), 10m, Seller, T0));
    }

    [Fact]
    public void Withdrawal_and_release_reopen_the_remaining_and_a_release_never_raises_an_allocation()
    {
        var commitment = Commitment();
        var withdrawn = Guid.NewGuid();
        var cancelled = Guid.NewGuid();
        var closed = Guid.NewGuid();
        commitment.Bind(1, withdrawn, Line(), 20m, Seller, T0);
        commitment.Bind(2, cancelled, Line(), 30m, Seller, T0);
        commitment.Bind(3, closed, Line(), 40m, Seller, T0);
        Assert.Equal(10m, commitment.Remaining);

        Assert.Equal(SalesRuleCodes.ContractReasonRequired, CodeOf(() => commitment.Withdraw(4, withdrawn, Seller, " ", T0)));
        commitment.Withdraw(4, withdrawn, Seller, "SENTETIK müşteri vazgeçti", T0);
        Assert.Equal(30m, commitment.Remaining);

        Assert.NotNull(commitment.Release(cancelled, 0m, Planner, "SENTETIK iptal", T0));
        Assert.NotNull(commitment.Release(closed, 15m, Planner, "SENTETIK kapama", T0));
        Assert.Null(commitment.Release(closed, 25m, Planner, "SENTETIK kapama", T0));
        Assert.Equal(15m, commitment.AllocatedQuantity);
        Assert.Equal(85m, commitment.Remaining);

        // The withdrawn allocation may be bound again by a revision of the same id.
        commitment.Revise(5, withdrawn, Line(60m, commitment.Current(withdrawn)!.OrderLineId, orderId: commitment.Current(withdrawn)!.OrderId),
            5m, Seller, "SENTETIK yeniden", T0);
        Assert.Equal(80m, commitment.Remaining);
    }

    [Fact]
    public void Restore_replays_the_revisions_and_refuses_a_ledger_that_disagrees_with_them()
    {
        var commitment = Commitment();
        var allocation = Guid.NewGuid();
        var line = Line(30m);
        commitment.Bind(1, allocation, line, 20m, Seller, T0);
        commitment.Revise(2, allocation, line, 22m, Seller, null, T0);

        var restored = SalesContractCommitment.Restore(commitment.ContractId, Company, Party, Account, Ton, 100m, 22m, Seller, T0, 3,
            T0, commitment.Revisions);
        Assert.Equal(78m, restored.Remaining);
        Assert.Empty(restored.PendingRevisions);

        Assert.Throws<InvalidOperationException>(() => SalesContractCommitment.Restore(commitment.ContractId, Company, Party, Account,
            Ton, 100m, 20m, Seller, T0, 3, T0, commitment.Revisions));
        Assert.Throws<InvalidOperationException>(() => SalesContractCommitment.Restore(commitment.ContractId, Company, Party, Account,
            Ton, 21m, 22m, Seller, T0, 3, T0, commitment.Revisions));
    }

    [Fact]
    public void An_increase_waits_for_another_persons_approval_and_the_ceiling_stays_until_then()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(100m), 100m, Seller, T0);
        var proposal = commitment.ProposeIncrease(2, Guid.NewGuid(), 120m, Seller, "SENTETIK ek ihtiyaç", T0);

        Assert.Equal(100m, commitment.CommittedQuantity);
        Assert.Equal(SalesRuleCodes.ContractCommitmentExceeded,
            CodeOf(() => commitment.Bind(3, Guid.NewGuid(), Line(10m), 5m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractSelfDecision,
            CodeOf(() => commitment.ApproveIncrease(3, proposal.ProposalId, Seller, Facts(commitment), T0)));
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ProposeIncrease(3, Guid.NewGuid(), 130m, Seller, null, T0)));

        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ApproveIncrease(3, proposal.ProposalId, Planner, Facts(commitment, inEffect: false), T0)));
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ApproveIncrease(3, proposal.ProposalId, Planner, Facts(commitment, shipped: 101m), T0)));
        Assert.Equal(100m, commitment.CommittedQuantity);

        commitment.ApproveIncrease(3, proposal.ProposalId, Planner, Facts(commitment, shipped: 15m), T0);

        Assert.Equal(120m, commitment.CommittedQuantity);
        Assert.Equal(20m, commitment.Remaining);
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ApproveIncrease(4, proposal.ProposalId, Planner, Facts(commitment), T0)));
    }

    [Fact]
    public void A_rejected_increase_keeps_the_old_quantity_and_needs_a_reason()
    {
        var commitment = Commitment();
        var proposal = commitment.ProposeIncrease(1, Guid.NewGuid(), 120m, Seller, null, T0);

        Assert.Equal(SalesRuleCodes.ContractReasonRequired,
            CodeOf(() => commitment.RejectIncrease(2, proposal.ProposalId, Planner, " ", T0)));
        commitment.RejectIncrease(2, proposal.ProposalId, Planner, "SENTETIK fiyat uymadı", T0);

        Assert.Equal(100m, commitment.CommittedQuantity);
        Assert.Equal(SalesContractIncreaseState.Rejected, Assert.Single(commitment.IncreaseProposals).State);
    }

    [Fact]
    public void An_increase_must_raise_the_quantity()
    {
        var commitment = Commitment();

        Assert.Equal(SalesRuleCodes.ContractCommitmentQuantityInvalid,
            CodeOf(() => commitment.ProposeIncrease(1, Guid.NewGuid(), 100m, Seller, null, T0)));
        Assert.Equal(SalesRuleCodes.ContractCommitmentQuantityInvalid,
            CodeOf(() => commitment.ProposeIncrease(1, Guid.NewGuid(), 90m, Seller, null, T0)));
    }

    [Fact]
    public void A_determination_increase_rides_on_an_order_approval_by_someone_else_and_never_on_the_actors_own_word()
    {
        var commitment = Commitment();
        var allocation = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        // R7: the order was approved by the same person who determines → no independent cover.
        Assert.Equal(SalesRuleCodes.ContractAllocationNeedsIndependentApproval,
            CodeOf(() => commitment.Bind(1, allocation, Line(22m, lineId, orderId: orderId, approvedBy: Seller), 20m, Seller, T0)));
        Assert.Equal(SalesRuleCodes.ContractAllocationNeedsIndependentApproval,
            CodeOf(() => commitment.Bind(1, allocation, Line(22m, lineId, orderId: orderId, approvedBy: null), 20m, Seller, T0)));

        // Approved line 20 t by another person: 20 t determined; 22 t is above the approved line (an order revision first).
        commitment.Bind(1, allocation, Line(20m, lineId, orderId: orderId), 20m, Seller, T0);
        Assert.Equal(SalesRuleCodes.ContractAllocationAboveLine,
            CodeOf(() => commitment.Revise(2, allocation, Line(20m, lineId, orderId: orderId), 22m, Seller, null, T0)));

        // After the order revision 20 → 22 t is approved by another person, the +2 t determination is covered and moves once.
        var revised = commitment.Revise(2, allocation, Line(22m, lineId, orderId: orderId), 22m, Seller, null, T0);
        Assert.Equal(2m, revised.Delta);
        Assert.Equal(78m, commitment.Remaining);

        // A decrease needs no commercial cover.
        commitment.Revise(3, allocation, Line(22m, lineId, orderId: orderId, approvedBy: Seller), 21m, Seller, null, T0);
        Assert.Equal(79m, commitment.Remaining);
    }

    [Fact]
    public void R8_a_fully_bound_20_t_line_shipped_21_t_refuses_the_increase_approval_although_the_display_caps_it_at_20()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(20m), 20m, Seller, T0);
        var proposal = commitment.ProposeIncrease(2, Guid.NewGuid(), 120m, Seller, null, T0);

        // The display S is min(allocation, shipped) = 20 (bound share first); the approval checks the RAW 21 t against the line.
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ApproveIncrease(3, proposal.ProposalId, Planner, Facts(commitment, shipped: 21m, lineQuantity: 20m), T0)));
        Assert.Equal(100m, commitment.CommittedQuantity);
    }

    [Fact]
    public void R8_a_30_t_line_with_20_t_bound_and_21_t_shipped_is_within_its_line_and_does_not_block_the_increase()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(30m), 20m, Seller, T0);
        var proposal = commitment.ProposeIncrease(2, Guid.NewGuid(), 120m, Seller, null, T0);

        // 21 t of a 30 t line: which share it consumed is not decided (display ASSUMPTION: bound share first → S = 20); the line
        // itself is not over-shipped, so the approval goes on and only +20 is applied once.
        commitment.ApproveIncrease(3, proposal.ProposalId, Planner, Facts(commitment, shipped: 21m, lineQuantity: 30m), T0);
        Assert.Equal(120m, commitment.CommittedQuantity);
    }

    [Fact]
    public void R8_an_increase_approval_without_the_facts_of_every_bound_line_is_refused()
    {
        var commitment = Commitment();
        commitment.Bind(1, Guid.NewGuid(), Line(20m), 20m, Seller, T0);
        var proposal = commitment.ProposeIncrease(2, Guid.NewGuid(), 120m, Seller, null, T0);

        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => commitment.ApproveIncrease(3, proposal.ProposalId, Planner, new SalesContractIncreaseApprovalFacts(true, [], 0), T0)));
    }

    [Fact]
    public void R8_the_covering_approval_must_be_independent_of_the_revision_preparer_and_is_recorded_as_evidence()
    {
        var commitment = Commitment();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var independentlyApproved = Line(22m, lineId, orderId: orderId);
        var preparerApproved = new SalesContractBindableLine(Company, orderId, lineId, Party, Account, Product, Ton, 22m, 3, true)
        {
            ApprovedBy = "synthetic-order-preparer", SubmittedBy = "synthetic-order-preparer", ApprovedRevision = 1,
        };

        Assert.Equal(SalesRuleCodes.ContractAllocationNeedsIndependentApproval,
            CodeOf(() => commitment.Bind(1, Guid.NewGuid(), preparerApproved, 22m, Seller, T0)));

        var bound = commitment.Bind(1, Guid.NewGuid(), independentlyApproved, 22m, Seller, T0);
        Assert.Equal((0, OrderApprover), (bound.CoveredByOrderRevision, bound.CoveredByApprover));
    }
}
