using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Domain.Returns;

/// <summary>Another return document of the same original line whose amounts are already approved or final. A draft never counts.</summary>
public sealed record PurchaseSupplierReturnInvoicePrior(decimal Quantity, PurchaseInvoiceAmounts Amounts, PurchaseInvoiceAmounts? FunctionalAmounts);

/// <summary>Why a calculated line stops before finalisation. The figures are shown, never corrected by hand or by the calculator.</summary>
public sealed record PurchaseSupplierReturnInvoiceReviewItem(Guid LineId, string Reason, string Component, decimal Original, decimal Prior,
    decimal Calculated);

public static class PurchaseSupplierReturnInvoiceReviewReasons
{
    /// <summary>With this document the returned total of one amount would pass the original amount (Q-20261222-06, rule 4).</summary>
    public const string ComponentExceedsOriginal = "ComponentExceedsOriginal";
    public const string WithholdingExceedsVat = "WithholdingExceedsVat";
    public const string NetNotPositive = "NetNotPositive";
    public const string QuantityExceedsLine = "QuantityExceedsLine";

    /// <summary>A quantity return (SAT-D441) is priced by SAT-D451, not by the original line; how the two meet is not decided.</summary>
    public const string QuantityReturnPriceUndecided = "QuantityReturnPriceUndecided";
}

/// <summary>Usable amounts only when <see cref="Review"/> is empty.</summary>
public sealed record PurchaseSupplierReturnInvoiceCalculatedLine(bool IsLastReturn, PurchaseInvoiceAmounts Amounts,
    PurchaseInvoiceAmounts? FunctionalAmounts, IReadOnlyList<PurchaseSupplierReturnInvoiceReviewItem> Review);

/// <summary>
/// AG-080 (Q-20261222-06): the one calculator of a supplier return invoice line. The base is the stored amounts of the original
/// invoice line, so its price, discount, VAT, withholding, currency and recorded rate are kept and no rate is chosen here. Net, VAT
/// and withholding (and each functional amount) are proportioned on their own by quantity and rounded once by
/// <see cref="Money.Round(decimal, Guid, int)"/>; the return that uses the line up takes what the approved returns left.
/// </summary>
public static class PurchaseSupplierReturnInvoiceCalculator
{
    public static PurchaseSupplierReturnInvoiceCalculatedLine Calculate(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, decimal quantity)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(priors);
        if (quantity <= 0m || original.Quantity <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), "İade miktarı pozitif olmalıdır.");
        if ((original.FunctionalAmounts is null) != (invoice.OfficialRate is null)
            || priors.Any(prior => (prior.FunctionalAmounts is null) != (original.FunctionalAmounts is null)))
            throw new InvalidOperationException("Asıl faturanın kayıtlı kuru ile satır tutarları uyuşmuyor.");
        var used = priors.Sum(prior => prior.Quantity);
        var remaining = original.Quantity - used;
        var review = new List<PurchaseSupplierReturnInvoiceReviewItem>();
        if (quantity > remaining)
            review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityExceedsLine, "Quantity", original.Quantity, used, quantity));
        var last = quantity == remaining;
        var amounts = Part(original, original.Amounts, priors.Select(prior => prior.Amounts).ToArray(), quantity, last, invoice.CurrencyId,
            invoice.MoneyScale, string.Empty, review);
        var functional = original.FunctionalAmounts is { } tl
            ? Part(original, tl, priors.Select(prior => prior.FunctionalAmounts!).ToArray(), quantity, last, invoice.FunctionalCurrencyId,
                invoice.FunctionalScale, "Functional", review)
            : null;
        return new(last, amounts, functional, review);
    }

    private static PurchaseInvoiceAmounts Part(PurchaseInvoiceLine line, PurchaseInvoiceAmounts original, PurchaseInvoiceAmounts[] priors,
        decimal quantity, bool last, Guid currency, int scale, string prefix, List<PurchaseSupplierReturnInvoiceReviewItem> review)
    {
        var result = new PurchaseInvoiceAmounts(One("Net", amounts => amounts.Net), One("Vat", amounts => amounts.Vat),
            One("Withholding", amounts => amounts.Withholding));
        if (result.Net <= 0m)
            review.Add(new(line.Id, PurchaseSupplierReturnInvoiceReviewReasons.NetNotPositive, prefix + "Net", original.Net,
                priors.Sum(prior => prior.Net), result.Net));
        if (result.Withholding > result.Vat)
            review.Add(new(line.Id, PurchaseSupplierReturnInvoiceReviewReasons.WithholdingExceedsVat, prefix + "Withholding", original.Withholding,
                priors.Sum(prior => prior.Withholding), result.Withholding));
        return result;

        decimal One(string component, Func<PurchaseInvoiceAmounts, decimal> pick)
        {
            var source = pick(original);
            var prior = priors.Sum(pick);
            var value = last ? source - prior : Money.Round(checked(source * quantity / line.Quantity), currency, scale).Amount;
            if (value < 0m || prior + value > source)
                review.Add(new(line.Id, PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, prefix + component, source, prior, value));
            return value;
        }
    }
}
