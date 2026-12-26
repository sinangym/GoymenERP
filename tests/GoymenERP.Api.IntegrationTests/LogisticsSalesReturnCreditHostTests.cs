using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class LogisticsSalesReturnCreditHostTests
{
    private static readonly Guid Company = Guid.Parse("5e000000-0000-4000-8000-000000000011");
    private static readonly Guid Shipment = Guid.Parse("5e000000-0000-4000-8000-000000000012");
    private static readonly Guid Product = Guid.Parse("5e000000-0000-4000-8000-000000000013");
    private static readonly Guid Unit = Guid.Parse("5e000000-0000-4000-8000-000000000014");

    [Fact]
    public async Task The_question_and_the_answer_keep_shipment_product_unit_and_quantity()
    {
        var sales = new Sales((_, queries) => queries.ToDictionary(query => query.Key, _ => new SalesReturnCreditV1("Draft", false)));
        var answer = await Host(sales).ReadAsync(Company, [new(Shipment, Product, Unit, 157.250m)]);

        Assert.Equal((Company, new SalesReturnCreditQueryV1(Shipment, Product, Unit, 157.250m)), (sales.Company, Assert.Single(sales.Queries)));
        Assert.Equal((new LogisticsSalesReturnCreditKeyV1(Shipment, Product, Unit), new LogisticsSalesReturnCreditV1("Draft", false)),
            Assert.Single(answer!) is var item ? (item.Key, item.Value) : default);
    }

    [Fact]
    public async Task What_Sales_cannot_answer_is_null_and_a_cancelled_request_stays_cancelled()
    {
        Assert.Null(await Host(new Sales((_, _) => null)).ReadAsync(Company, [new(Shipment, Product, Unit, 1m)]));
        Assert.Null(await Host(new Sales((_, _) => throw new InvalidOperationException())).ReadAsync(Company, [new(Shipment, Product, Unit, 1m)]));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Host(new Sales((_, _) => throw new OperationCanceledException())).ReadAsync(Company, [new(Shipment, Product, Unit, 1m)]));
    }

    private static LogisticsSalesReturnCreditHost Host(Sales sales) => new(sales);

    private sealed class Sales(Func<Guid, IReadOnlyCollection<SalesReturnCreditQueryV1>,
        IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> answer) : ISalesCustomerReturnCreditReadPortV1
    {
        public Guid Company { get; private set; }
        public IReadOnlyCollection<SalesReturnCreditQueryV1> Queries { get; private set; } = [];

        public Task<IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> ReadAsync(Guid companyId,
            IReadOnlyCollection<SalesReturnCreditQueryV1> queries, CancellationToken cancellationToken = default)
        {
            (Company, Queries) = (companyId, queries);
            return Task.FromResult(answer(companyId, queries));
        }
    }
}
