using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.FinanceRuntime;

/// <summary>
/// AG-080 bridge, host side: composes Finance's supplier return cap from Purchasing's frozen pending read
/// (<see cref="IPurchaseSupplierReturnPendingReadPortV1"/>). The host only maps the contract; Finance takes off its own
/// acceptances (<c>FinanceSupplierReturnPendingBridgeV1</c>) and no module reads another module's tables.
/// </summary>
public static class FinanceSupplierReturnSourceHostV1
{
    public static IServiceCollection AddFinanceSupplierReturnSourceHostV1(this IServiceCollection services)
    {
        services.AddScoped<IFinanceSupplierReturnSourcePortV1, PurchasingFinanceSupplierReturnSourceV1>();
        services.AddFinanceSupplierReturnPendingBridgeV1();
        // AG-080: a finalised supplier return invoice is offered to Finance's acceptance (kind SupplierReturn); without this
        // binding the document waits as FinancePending for ever.
        services.AddScoped<IPurchaseSupplierReturnFinancePortV1, PurchasingSupplierReturnFinanceAdapterV1>();
        return services;
    }
}

/// <summary>One-to-one mapping of Purchasing's answer; the distinct return documents are kept, nothing is computed here.</summary>
internal sealed class PurchasingFinanceSupplierReturnSourceV1(IPurchaseSupplierReturnPendingReadPortV1 purchasing)
    : IFinanceSupplierReturnSourcePortV1
{
    public async Task<IReadOnlyList<FinanceSupplierReturnSourceAnswerV1>> ReadAsync(Guid companyId,
        IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken)
    {
        var answers = await purchasing.ReadAsync(companyId, invoiceIds, cancellationToken);
        return answers.Select(Map).ToArray();
    }

    internal static FinanceSupplierReturnSourceAnswerV1 Map(PurchaseSupplierReturnPendingV1 answer) => new(answer.InvoiceId,
        answer.State, answer.PendingPayable?.ToString(CultureInfo.InvariantCulture), answer.CurrencyId, answer.InvoiceVersion,
        (answer.Returns ?? []).Where(x => x.ReturnInvoiceId is not null).Select(x => x.ReturnInvoiceId!.Value).Distinct().ToArray());
}
