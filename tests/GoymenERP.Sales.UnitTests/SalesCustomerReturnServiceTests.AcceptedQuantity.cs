using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Domain;
using System.Reflection;
using System.Text.Json;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

public sealed partial class SalesCustomerReturnServiceTests
{
    // SAT-D554. The return is 1 unit of the shipment.
    [Theory]
    [InlineData("1", false, null)]
    [InlineData("0.999", false, SalesAcceptedReturnProblemCodesV1.Exceeded)]
    [InlineData("0", false, SalesAcceptedReturnProblemCodesV1.Exceeded)]
    [InlineData("2", true, null)]
    [InlineData("1.999", true, SalesAcceptedReturnProblemCodesV1.Exceeded)]
    public async Task Approval_takes_only_accepted_goods_no_earlier_return_has_used(string accepted, bool earlier, string? refusal)
    {
        var (service, store) = Approving(new Accepted(decimal.Parse(accepted, System.Globalization.CultureInfo.InvariantCulture)));
        if (earlier)
        {
            var first = SalesCustomerReturn.Create(Guid.NewGuid(), Company, OneLineInvoice(), ShipmentOf(1), "IADE-SENTETIK-ONCE",
                Day, [new SalesCustomerReturnLineInput(LineId(1), 1m)],
                new Dictionary<Guid, IReadOnlyList<SalesCustomerReturnPrior>>(), Preparer, Now);
            first.Submit(1, "SENTETIK-submitter", Now);
            first.Approve(2, Approver, Now);
            store.EarlierApproved.Add(first);
        }

        Task Approve() => service.ApproveCustomerReturnAsync(ReturnId, new("2"), Metadata);
        if (refusal is null)
        {
            await Approve();
            Assert.Equal(SalesCustomerReturnState.Approved, store.Stored!.State);
            return;
        }

        var refused = await Refused(Approve);
        Assert.Equal((409, refusal), (refused.Status, refused.Code));
        Assert.Equal(SalesCustomerReturnState.PendingApproval, store.Stored!.State);
        Assert.DoesNotContain("decide", store.Calls);
        Assert.Empty(store.Refusals);
    }

    [Fact]
    public async Task Another_product_accepted_on_the_same_shipment_does_not_cover_a_rejected_one()
    {
        var (service, store) = Approving(new Accepted(1_000m, Guid.NewGuid()));
        var refused = await Refused(() => service.ApproveCustomerReturnAsync(ReturnId, new("2"), Metadata));
        Assert.Equal((409, SalesAcceptedReturnProblemCodesV1.Exceeded), (refused.Status, refused.Code));
        Assert.DoesNotContain("decide", store.Calls);
    }

    [Fact]
    public async Task Goods_accepted_in_another_unit_than_the_invoice_line_are_never_compared_as_numbers()
    {
        var (service, store) = Approving(new Accepted(1_000m, unit: Guid.NewGuid()));
        var refused = await Refused(() => service.ApproveCustomerReturnAsync(ReturnId, new("2"), Metadata));
        Assert.Equal((503, SalesAcceptedReturnProblemCodesV1.Unreadable), (refused.Status, refused.Code));
        Assert.DoesNotContain("decide", store.Calls);
    }

    [Fact]
    public async Task Approval_stops_when_the_accepted_quantity_cannot_be_read()
    {
        foreach (var port in new ISalesAcceptedReturnReadPortV1?[] { null, new Accepted(null) })
        {
            var (service, store) = Approving(port);
            var refused = await Refused(() => service.ApproveCustomerReturnAsync(ReturnId, new("2"), Metadata));
            Assert.Equal((503, SalesAcceptedReturnProblemCodesV1.Unreadable), (refused.Status, refused.Code));
            Assert.DoesNotContain("decide", store.Calls);
        }
    }

    private static (GoymenERP.Modules.Sales.Application.SalesCustomerReturnService Service, Store Store) Approving(
        ISalesAcceptedReturnReadPortV1? port)
    {
        var store = new Store { Stored = Draft() };
        store.Stored.Submit(1, "SENTETIK-submitter", Now);
        var invoices = InvoiceProxy.Create();
        invoices.Invoice = OneLineInvoice();
        return (new(new CompanyContext(), new User(Approver), new Authority(), new Correlation(), store, invoices.Service,
            TimeProvider.System, acceptedReturns: port), store);
    }

    /// <summary>Accepts the given quantity of the fixture's product on its shipment; null is an unreadable source.</summary>
    private sealed class Accepted(decimal? quantity, Guid? product = null, Guid? unit = null) : ISalesAcceptedReturnReadPortV1
    {
        public Task<IReadOnlyList<SalesAcceptedReturnV1>?> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SalesAcceptedReturnV1>?>(
                quantity is { } value ? [new(ShipmentOf(1), product ?? Draft().Lines[0].ProductId, unit ?? Draft().Lines[0].UnitId, value)] : null);
    }
}
