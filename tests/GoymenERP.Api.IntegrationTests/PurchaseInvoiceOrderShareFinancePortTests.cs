using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D277: the host's translation of Purchasing's order shares for Finance. SENTETIK values, no database.</summary>
public sealed class PurchaseInvoiceOrderShareFinancePortTests
{
    private static readonly Guid Company = Guid.Parse("7cd20000-0000-4000-8000-000000000011");
    private static readonly Guid Invoice = Guid.Parse("7cd20000-0000-4000-8000-000000000012");
    private static readonly Guid Currency = Guid.Parse("7cd20000-0000-4000-8000-000000000013");
    private static readonly Guid First = Guid.Parse("7cd20000-0000-4000-8000-000000000014");
    private static readonly Guid Second = Guid.Parse("7cd20000-0000-4000-8000-000000000015");
    private static readonly Guid Returned = Guid.Parse("7cd20000-0000-4000-8000-000000000016");

    private static PurchaseInvoiceOrderShareAnswerV1 Found => new(PurchaseInvoiceOrderShareOutcomeV1.Found, Invoice, 3, Guid.NewGuid(), Currency,
        100.00m, [new(First, 48.50m, 36m), new(Second, 41.5m)], 10m) { UnprovenReturnedAmount = 2.25m, ReturnInvoiceIds = [Returned] };

    [Fact]
    public async Task Proved_parts_and_returns_travel_as_canonical_text_and_the_unassigned_part_names_no_order()
    {
        var answer = await ReadAsync(() => Found);

        Assert.Equal((FinanceInvoiceOrderShareOutcomeV1.Found, Invoice, Currency, "100", "2.25"),
            (answer.Outcome, answer.InvoiceId, answer.CurrencyId, answer.Payable, answer.UnprovenReturnedAmount));
        // 48.5 + 41.5 = 90 of 100: the unassigned 10 is in no order and is not divided between them.
        Assert.Equal([new(First, "48.5", "36"), new FinanceInvoiceOrderShareV1(Second, "41.5", "0")], answer.Orders);
        Assert.Equal([Returned], answer.ReturnInvoiceIds);
    }

    [Theory]
    [InlineData(PurchaseInvoiceOrderShareOutcomeV1.NotFound, FinanceInvoiceOrderShareOutcomeV1.NotFound)]
    [InlineData(PurchaseInvoiceOrderShareOutcomeV1.NotFinal, FinanceInvoiceOrderShareOutcomeV1.NotFinal)]
    [InlineData(PurchaseInvoiceOrderShareOutcomeV1.Unavailable, FinanceInvoiceOrderShareOutcomeV1.Unavailable)]
    [InlineData((PurchaseInvoiceOrderShareOutcomeV1)99, FinanceInvoiceOrderShareOutcomeV1.Unavailable)]
    public async Task An_answer_without_shares_carries_no_amount(PurchaseInvoiceOrderShareOutcomeV1 purchasing, FinanceInvoiceOrderShareOutcomeV1 finance)
    {
        var answer = await ReadAsync(() => Found with { Outcome = purchasing });
        Assert.Equal((finance, (string?)null, (IReadOnlyList<FinanceInvoiceOrderShareV1>?)null), (answer.Outcome, answer.Payable, answer.Orders));
    }

    [Fact]
    public async Task A_failed_foreign_or_inconsistent_answer_is_unavailable_and_never_an_empty_or_zero_share()
    {
        PurchaseInvoiceOrderShareAnswerV1[] broken =
        [
            Found with { InvoiceId = Guid.NewGuid() }, Found with { CurrencyId = Guid.Empty }, Found with { Orders = null },
            Found with { Payable = 100.01m }, Found with { Unassigned = -10m, Payable = 80m }, Found with { UnprovenReturnedAmount = -1m },
            Found with { Orders = [new(First, 45m), new(First, 45m)] }, Found with { Orders = [new(Guid.Empty, 90m)] },
            Found with { Orders = [new(First, 90m, -1m)] }, Found with { Orders = [new(First, 100m), new(Second, -10m)] },
        ];
        foreach (var answer in broken)
            Assert.Equal(FinanceInvoiceOrderShareAnswerV1.Unavailable(Invoice), await ReadAsync(() => answer));
        Assert.Equal(FinanceInvoiceOrderShareAnswerV1.Unavailable(Invoice), await ReadAsync(() => throw new InvalidOperationException("SENTETIK")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ReadAsync(() => throw new OperationCanceledException()));
    }

    [Fact]
    public async Task The_running_host_answers_Finances_share_question_from_Purchasing()
    {
        await using var factory = new GoymenErpApiFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.IsType<PurchaseInvoiceOrderShareFinancePort>(scope.ServiceProvider.GetRequiredService<IFinanceInvoiceOrderSharePortV1>());
    }

    private static Task<FinanceInvoiceOrderShareAnswerV1> ReadAsync(Func<PurchaseInvoiceOrderShareAnswerV1> answer) =>
        new PurchaseInvoiceOrderShareFinancePort(new Shares(answer)).ReadAsync(Company, Invoice, CancellationToken.None);

    private sealed class Shares(Func<PurchaseInvoiceOrderShareAnswerV1> answer) : IPurchaseInvoiceOrderShareReadPortV1
    {
        public Task<PurchaseInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken = default)
        {
            Assert.Equal((Company, Invoice), (companyId, invoiceId));
            return Task.FromResult(answer());
        }
    }
}
