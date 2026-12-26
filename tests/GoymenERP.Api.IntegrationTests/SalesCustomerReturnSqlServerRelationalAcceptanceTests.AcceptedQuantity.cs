using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    // SAT-D554: the fixture's shipment line is 3 kg; each return is 1 kg of it.
    [SqlServerFact]
    public async Task Approvals_never_exceed_the_accepted_quantity_even_when_two_run_at_once_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var source = await run.FinalizedInvoiceAsync("accepted");
        var first = await SeedOwnedReturn(run, source);
        var second = await SeedOwnedReturn(run, source);
        var third = await SeedOwnedReturn(run, source);

        async Task<string> Approve(Guid id, decimal accepted, string key)
        {
            await using var safe = ReturnScope(run);
            var service = safe.Service;
            WarehouseAccepted.Current.Value = accepted;
            try
            {
                await service.ApproveCustomerReturnAsync(id, new("02"), Metadata(key));
                return "approved";
            }
            catch (SalesDraftServiceException refused)
            {
                return refused.Code;
            }
        }

        // Accepted exactly one invoice's quantity: of two approvals at once only one gets it.
        var race = await Task.WhenAll(Task.Run(() => Approve(first, 1m, "race-first")), Task.Run(() => Approve(second, 1m, "race-second")));
        Assert.Equal(1, race.Count(outcome => outcome == "approved"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [State] = 3"));
        var waiting = race[0] == "approved" ? second : first;
        Assert.Equal(SalesAcceptedReturnProblemCodesV1.Exceeded, await Approve(waiting, 1.999m, "short"));
        Assert.Equal("approved", await Approve(waiting, 2m, "exact"));
        Assert.Equal(SalesAcceptedReturnProblemCodesV1.Exceeded, await Approve(third, 2m, "third"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [State] = 3"));
    }

    /// <summary>The warehouse's answer for the fixture's kg shipments; a test may narrow it for its own flow.</summary>
    private sealed class WarehouseAccepted(decimal quantity) : ISalesAcceptedReturnReadPortV1
    {
        public static readonly AsyncLocal<decimal?> Current = new();

        /// <summary>The unit the warehouse accepted in; a fact whose invoice has another unit than the fixture's names it.</summary>
        public static readonly AsyncLocal<Guid?> Unit = new();

        public Task<IReadOnlyList<SalesAcceptedReturnV1>?> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SalesAcceptedReturnV1>?>(
                [.. shipmentIds.Select(shipment => new SalesAcceptedReturnV1(shipment, Product, Unit.Value ?? Kg, Current.Value ?? quantity)),
                // Another product accepted on the same vehicle never covers this one.
                .. shipmentIds.Select(shipment => new SalesAcceptedReturnV1(shipment, Guid.Empty, Unit.Value ?? Kg, 1_000m))]);
    }
}
