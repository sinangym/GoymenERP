using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SalesRuntime;

/// <summary>
/// Peşin sevk ödeme kapısı: the host adapter from Sales' <see cref="ISalesCashCoverSourceV1"/> to Finance's
/// <see cref="IFinancePartyCashCoverReadV1"/> (Açılış lane). Finance's exact decimal texts are parsed exactly; a text that is not a
/// non-negative exact decimal, an answer for another company/account/currency, or a per-invoice list that does not match the
/// request is unreadable (an exception, so the gate holds). Finance's null (the account is not this customer's) stays null.
/// </summary>
public sealed class SalesCashCoverHostV1(IFinancePartyCashCoverReadV1 finance) : ISalesCashCoverSourceV1
{
    public async Task<SalesCashCoverV1?> ReadAsync(SalesCashCoverRequestV1 request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invoices = request.CashUseInvoices
            .Select(invoice => new FinanceCashUseInvoiceV1(invoice.SalesInvoiceId, invoice.UsedAmount.ToString(CultureInfo.InvariantCulture)))
            .ToArray();
        var answer = await finance.ReadAsync(new FinancePartyCashCoverRequestV1(request.CompanyId, request.PartyId,
            request.CompanyAccountId, request.CurrencyId, request.AsOf, invoices), cancellationToken);
        if (answer is null)
        {
            return null;
        }

        if (answer.CompanyId != request.CompanyId || answer.PartyId != request.PartyId || answer.CompanyAccountId != request.CompanyAccountId
            || answer.CurrencyId != request.CurrencyId || answer.AsOf != request.AsOf || answer.CashUseInvoices.Count != invoices.Length
            || answer.CashUseInvoices.Zip(invoices).Any(pair => pair.First.SalesInvoiceId != pair.Second.SalesInvoiceId))
        {
            throw new InvalidOperationException("Finans peşin kapsam cevabı bu isteğe ait değil.");
        }

        return new SalesCashCoverV1(Amount(answer.CollectedAvailableText), Amount(answer.PendingCashAmountText),
            Amount(answer.OverdueDebtText),
            [.. answer.CashUseInvoices.Select(cover => new SalesCashInvoiceCoverV1(cover.SalesInvoiceId, Amount(cover.AllocatedAmountText),
                cover.InvoiceKnown, Amount(cover.ReturnedAmountText), Amount(cover.OffsetAmountText)))],
            answer.HasFinanceActivity, Amount(answer.ReservedRefundsText));
    }

    private static decimal Amount(string text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value >= 0m
            ? value
            : throw new InvalidOperationException("Finans peşin kapsam tutarı okunamadı.");
}

/// <summary>
/// Peşin sevk ödeme kapısı: the host adapter from Sales' <see cref="ISalesCashTermsSourceV1"/> to Finance's
/// <see cref="IFinancePartyWorkingTermsReadV1"/> (Açılış lane). Finance's null (no Finance record of a real Cari account) and
/// NotSelected are NotSelected (the shipment stops with its own reason); an answer for another company or account is Unavailable.
/// The order-level credit -> cash choice joins here in its own commit.
/// </summary>
public sealed class SalesCashTermsHostV1(IFinancePartyWorkingTermsReadV1 finance) : ISalesCashTermsSourceV1
{
    public async Task<SalesPaymentTermsV1> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, IReadOnlyList<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        var answer = await finance.ReadAsync(companyId, companyAccountId, cancellationToken);
        if (answer is null)
        {
            // Finance knows no working-terms, limit, open item or collateral record of the account. The gate reaches here only for
            // an account on the company's own approved orders (a real Cari account), so its terms are simply not chosen yet: the
            // shipment stops with that reason.
            return SalesPaymentTermsV1.NotSelected;
        }

        if (answer.CompanyId != companyId || answer.CompanyAccountId != companyAccountId)
        {
            return SalesPaymentTermsV1.Unavailable;
        }

        return answer.Terms switch
        {
            FinancePartyWorkingTermsV1.Credit => SalesPaymentTermsV1.Credit,
            FinancePartyWorkingTermsV1.Cash => SalesPaymentTermsV1.Cash,
            FinancePartyWorkingTermsV1.NotSelected => SalesPaymentTermsV1.NotSelected,
            _ => SalesPaymentTermsV1.Unavailable,
        };
    }
}

/// <summary>
/// Peşin sevk ödeme kapısı: the host adapter from Sales' <see cref="ISalesCashWeighingCapSourceV1"/> to Settings'
/// <see cref="ISettingsSalesPolicyProviderV1.GetCashShipmentWeighingDifferenceCapAsync"/> (Açılış lane). Version 0 (never recorded),
/// a value that is not VAT inclusive, another company's answer or an amount that is not an exact non-negative decimal are
/// unreadable (null): a positive weighing difference then holds. The cap is in the company's TL; an order in another currency holds.
/// Settings reads the server-resolved company (Açılış 70c6091b); an answer for another company than the gate's is unreadable.
/// </summary>
public sealed class SalesCashWeighingCapHostV1(ISettingsSalesPolicyProviderV1 settings) : ISalesCashWeighingCapSourceV1
{
    public async Task<GoymenERP.Modules.Sales.Domain.Drafts.SalesRiskAmount?> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var cap = await settings.GetCashShipmentWeighingDifferenceCapAsync(cancellationToken);
        return cap.Version > 0 && cap.VatIncluded && cap.CompanyId == companyId && cap.CurrencyId != Guid.Empty
            && decimal.TryParse(cap.AmountText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount >= 0m
                ? new GoymenERP.Modules.Sales.Domain.Drafts.SalesRiskAmount(cap.CurrencyId, amount)
                : null;
    }
}

/// <summary>
/// S10: the host adapter from Finance's <see cref="IFinanceCustomerCashUsePortV1"/> to Sales'
/// <see cref="ISalesShipmentCashUseReadV1"/> — what cash shipments hold on a customer account, from Sales' persisted ledger — and
/// the gate's account lock name, so a customer refund takes the very lock the shipment payment gate takes first.
/// </summary>
public sealed class FinanceCustomerCashUseHostV1(ISalesShipmentCashUseReadV1 sales) : IFinanceCustomerCashUsePortV1
{
    public string LockResource(Guid companyId, Guid companyAccountId) =>
        SalesShipmentPaymentGateContractV1.AccountLockResource(companyId, companyAccountId);

    public async Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
        CancellationToken cancellationToken)
    {
        var answer = await sales.ReadAsync(companyId, partyId, companyAccountId, currencyId, cancellationToken);
        if (answer is null)
        {
            return null;
        }

        if (answer.CompanyId != companyId || answer.CompanyAccountId != companyAccountId || answer.CurrencyId != currencyId
            || answer.HeldAmount < 0m || answer.CashUseInvoices.Any(invoice => invoice.UsedAmount < 0m))
        {
            throw new InvalidOperationException("Satış peşin kullanım cevabı bu isteğe ait değil.");
        }

        return new FinanceCustomerCashUseV1(companyId, partyId, companyAccountId, currencyId,
            answer.HeldAmount.ToString(CultureInfo.InvariantCulture),
            [.. answer.CashUseInvoices.Select(invoice => new FinanceCashUseInvoiceV1(invoice.SalesInvoiceId,
                invoice.UsedAmount.ToString(CultureInfo.InvariantCulture)))]);
    }
}

/// <summary>The host composition of the payment gate's owners that live outside Sales.</summary>
public static class SalesCashShipmentGateHostExtensions
{
    /// <summary>
    /// Composes the gate: marks it composed (from here on an unreadable or missing owner HOLDS — never a silent pass), and
    /// registers the Finance cover and working-terms adapters and the Settings weighing difference cap adapter.
    /// </summary>
    public static IServiceCollection AddSalesCashShipmentGateHost(this IServiceCollection services)
    {
        services.AddSingleton<SalesCashShipmentGateCompositionV1>();
        services.AddScoped<ISalesCashCoverSourceV1, SalesCashCoverHostV1>();
        services.AddScoped<ISalesCashTermsSourceV1, SalesCashTermsHostV1>();
        services.AddScoped<ISalesCashWeighingCapSourceV1, SalesCashWeighingCapHostV1>();
        // S10: the same composition limits customer refunds by what cash shipments hold (Finance refund ← Sales ledger).
        services.AddScoped<IFinanceCustomerCashUsePortV1, FinanceCustomerCashUseHostV1>();
        return services;
    }
}
