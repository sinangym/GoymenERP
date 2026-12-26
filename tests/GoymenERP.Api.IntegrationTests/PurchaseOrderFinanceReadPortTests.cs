using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-043: the host's translation of Purchasing's order answer for Finance. SENTETIK values, no database.</summary>
public sealed class PurchaseOrderFinanceReadPortTests
{
    private static readonly Guid Company = Guid.Parse("7cd20000-0000-4000-8000-000000000001");
    private static readonly PurchaseOrderAdvanceFactsV1 Order = new(Company, Guid.Parse("7cd20000-0000-4000-8000-000000000002"), 4, "SENTETIK-SAS-1",
        Guid.Parse("7cd20000-0000-4000-8000-000000000003"), Guid.Parse("7cd20000-0000-4000-8000-000000000004"),
        Guid.Parse("7cd20000-0000-4000-8000-000000000005"), PurchaseOrderAdvanceStateV1.Open);

    [Theory]
    [InlineData(PurchaseOrderAdvanceStateV1.Open, FinancePurchaseOrderStateV1.Open)]
    [InlineData(PurchaseOrderAdvanceStateV1.FullyInvoiced, FinancePurchaseOrderStateV1.FullyInvoiced)]
    [InlineData(PurchaseOrderAdvanceStateV1.NotApproved, FinancePurchaseOrderStateV1.NotApproved)]
    [InlineData(PurchaseOrderAdvanceStateV1.NothingToInvoice, FinancePurchaseOrderStateV1.Closed)]
    [InlineData(PurchaseOrderAdvanceStateV1.Cancelled, FinancePurchaseOrderStateV1.Cancelled)]
    public async Task Only_an_open_order_is_open_for_Finance(PurchaseOrderAdvanceStateV1 state, FinancePurchaseOrderStateV1 expected)
    {
        var answer = await ReadAsync(() => new(PurchaseOrderAdvanceOutcomeV1.Found, Order with { State = state }));
        Assert.Equal(new(FinancePurchaseOrderReadOutcomeV1.Found, new(Company, Order.OrderId, "4", "SENTETIK-SAS-1",
            Order.SupplierPartyId, Order.CompanyAccountId, Order.CurrencyId, expected)), answer);
    }

    /// <summary>FNS-D253: what is still to be invoiced travels as canonical text of an open order; an unknown amount stays null.</summary>
    [Fact]
    public async Task The_uninvoiced_amount_is_given_only_for_an_open_order_and_unknown_is_never_zero()
    {
        async Task<string?> Amount(decimal? amount, PurchaseOrderAdvanceStateV1 state) => (await ReadAsync(() =>
            new(PurchaseOrderAdvanceOutcomeV1.Found, Order with { State = state, UninvoicedAmount = amount }))).Order!.UninvoicedAmountText;
        Assert.Equal("1234.5", await Amount(1234.50m, PurchaseOrderAdvanceStateV1.Open));
        Assert.Equal("0", await Amount(0.00m, PurchaseOrderAdvanceStateV1.Open));
        Assert.Null(await Amount(null, PurchaseOrderAdvanceStateV1.Open));
        Assert.Null(await Amount(5m, PurchaseOrderAdvanceStateV1.NotApproved));
    }

    [Fact]
    public async Task A_failed_or_foreign_answer_is_unavailable_and_only_an_unknown_order_is_not_found()
    {
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.NotFound, (await ReadAsync(() => PurchaseOrderAdvanceAnswerV1.NotFound)).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable, (await ReadAsync(() => PurchaseOrderAdvanceAnswerV1.Unavailable)).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable, (await ReadAsync(() => throw new InvalidOperationException("SENTETIK"))).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable,
            (await ReadAsync(() => new(PurchaseOrderAdvanceOutcomeV1.Found, Order with { CompanyId = Guid.NewGuid() }))).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable,
            (await ReadAsync(() => new(PurchaseOrderAdvanceOutcomeV1.Found, Order with { OrderId = Guid.NewGuid() }))).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable,
            (await ReadAsync(() => new(PurchaseOrderAdvanceOutcomeV1.Found, Order with { State = 0 }))).Outcome);
        await Assert.ThrowsAsync<OperationCanceledException>(() => ReadAsync(() => throw new OperationCanceledException()));
    }

    [Fact]
    public void The_purchasing_host_registers_the_order_port_Finance_asks_for()
    {
        var services = new ServiceCollection();
        services.AddPurchaseInvoiceFinanceAdmissionHost();
        Assert.Equal(typeof(PurchaseOrderFinanceReadPort),
            Assert.Single(services, item => item.ServiceType == typeof(IFinancePurchaseOrderReadPortV1)).ImplementationType);
    }

    private static Task<FinancePurchaseOrderReadResultV1> ReadAsync(Func<PurchaseOrderAdvanceAnswerV1> answer) =>
        new PurchaseOrderFinanceReadPort(new Orders(answer)).ReadAsync(Company, Order.OrderId, default);

    private sealed class Orders(Func<PurchaseOrderAdvanceAnswerV1> answer) : IPurchaseOrderAdvanceReadPortV1
    {
        public Task<PurchaseOrderAdvanceAnswerV1> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer());
        public Task<IReadOnlyList<Guid>> WithParentOrdersAsync(Guid companyId, IReadOnlyCollection<Guid> orderIds,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
