using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// S16 (Sinan, 20 Dec 2026) — a bound share never goes below the line's OPEN shipment requests (requested − shipped attributed
/// to them): 30 t line, 20 t bound, 18 t open requests → the share cannot become 10 t (422, nothing moves), 18 t is still fine,
/// and a withdrawal waits until the requests are withdrawn. An increase is not limited by requests. The race half (request and
/// share decrease at the same time) is the store's sales order line lock and counter-ledger re-read — real-SQL evidence.
/// </summary>
public sealed class SalesContractAllocationOpenRequestTests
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

    [Fact]
    public void A_share_with_eighteen_t_open_requests_cannot_go_down_to_ten_t_and_nothing_moves()
    {
        var (commitment, allocation, lineId, orderId) = Bound();

        Assert.Equal(SalesRuleCodes.ContractAllocationBelowOpenRequests,
            CodeOf(() => commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 18m), 10m, Seller, null, T0)));
        Assert.Equal((20m, 80m, 2L), (commitment.AllocatedQuantity, commitment.Remaining, commitment.Version));

        var lowered = commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 18m), 18m, Seller, null, T0);
        Assert.Equal(-2m, lowered.Delta);
        Assert.Equal(82m, commitment.Remaining);
    }

    [Fact]
    public void A_partly_shipped_line_keeps_its_shipped_part_and_its_open_requests_in_the_share()
    {
        // S29 decision (Sinan, 20 Dec 2026): share 18 t, 8 t shipped, 10 t still requested -> the floor is 8 + 10 = 18 t
        // (max(requested 18, shipped 8)).
        // Lowering to 10 t would return the shipped 8 t to the remaining (bound twice) and leave 18 t requested on a 10 t share.
        var (commitment, allocation, lineId, orderId) = Bound(18m);

        Assert.Equal(SalesRuleCodes.ContractAllocationBelowOpenRequests,
            CodeOf(() => commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 18m), 10m, Seller, null, T0)));
        Assert.Equal(SalesRuleCodes.ContractAllocationBelowOpenRequests,
            CodeOf(() => commitment.Withdraw(2, allocation, Seller, "SENTETIK vazgeçti", T0, shareFloor: 18m)));
        Assert.Equal((18m, 82m), (commitment.AllocatedQuantity, commitment.Remaining));

        // Shipped 8 t and nothing more requested: the share may go down to 8 t, never below.
        Assert.Equal(SalesRuleCodes.ContractAllocationBelowOpenRequests,
            CodeOf(() => commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 8m), 7m, Seller, null, T0)));
        commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 8m), 8m, Seller, null, T0);
        Assert.Equal(92m, commitment.Remaining);
    }

    [Fact]
    public void A_withdrawal_waits_until_the_open_requests_are_withdrawn()
    {
        var (commitment, allocation, _, _) = Bound();

        Assert.Equal(SalesRuleCodes.ContractAllocationBelowOpenRequests,
            CodeOf(() => commitment.Withdraw(2, allocation, Seller, "SENTETIK vazgeçti", T0, shareFloor: 0.5m)));
        Assert.Equal(20m, commitment.AllocatedQuantity);

        commitment.Withdraw(2, allocation, Seller, "SENTETIK vazgeçti", T0, shareFloor: 0m);
        Assert.Equal(0m, commitment.AllocatedQuantity);
    }

    [Fact]
    public void An_increase_is_not_limited_by_the_open_requests_and_a_negative_open_figure_is_a_caller_fault()
    {
        var (commitment, allocation, lineId, orderId) = Bound();

        var raised = commitment.Revise(2, allocation, Line(lineId, orderId, shareFloor: 25m), 25m, Seller, null, T0);
        Assert.Equal(5m, raised.Delta);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            commitment.Revise(3, allocation, Line(lineId, orderId, shareFloor: -1m), 22m, Seller, null, T0));
    }

    [Fact]
    public void S30_a_release_follows_AG_079_cancel_to_zero_and_close_to_the_shipped_quantity_whatever_the_requests()
    {
        // S30 decision (Sinan, 20 Dec 2026): the server's release is not held back by the share floor.
        var (cancelled, cancelledAllocation, _, _) = Bound(18m);
        Assert.NotNull(cancelled.Release(cancelledAllocation, 0m, "synthetic-planner", "SENTETIK iptal", T0));
        Assert.Equal((0m, 100m), (cancelled.AllocatedQuantity, cancelled.Remaining));

        var (closed, closedAllocation, _, _) = Bound(18m);
        Assert.NotNull(closed.Release(closedAllocation, 8m, "synthetic-planner", "SENTETIK kapama", T0));
        Assert.Equal((8m, 92m), (closed.AllocatedQuantity, closed.Remaining));
    }

    private static (SalesContractCommitment Commitment, Guid Allocation, Guid LineId, Guid OrderId) Bound(decimal bound = 20m)
    {
        var commitment = SalesContractCommitment.Create(ActiveContract(), Ton, 100m, Seller, T0);
        var allocation = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        commitment.Bind(1, allocation, Line(lineId, orderId), bound, Seller, T0);
        return (commitment, allocation, lineId, orderId);
    }

    private static SalesContract ActiveContract() => SalesContract.Create(Guid.NewGuid(), Company, 1, Party, Account,
        new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Profile, "3", Day, true, new DateOnly(2026, 9, 1),
            null, 2),
        new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null,
        Seller, T0);

    private static SalesContractBindableLine Line(Guid lineId, Guid orderId, decimal shareFloor = 0m) =>
        new(Company, orderId, lineId, Party, Account, Product, Ton, 30m, 3, true)
        {
            ApprovedBy = "synthetic-order-approver", SubmittedBy = "synthetic-order-preparer", ApprovedRevision = 0,
            ShareFloor = shareFloor,
        };

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;
}
