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

    /// <summary>
    /// Several purchase invoice lines billed the goods of a quantity return at different prices (SAT-D536): none is guessed. One item
    /// per candidate; its component says which.
    /// </summary>
    public const string QuantityReturnPriceUndecided = "QuantityReturnPriceUndecided";

    /// <summary>The line is priced by weight, but the invoice's own kilograms are not recorded (SAT-D536): kilograms are never estimated.</summary>
    public const string BilledWeightUnknown = "BilledWeightUnknown";
}

/// <summary>The candidates of a quantity return whose purchase invoice line is not certain.</summary>
public static class PurchaseSupplierReturnQuantityPriceCandidates
{
    public const string ByInvoiceLine = "NetByOriginalInvoiceLine";
    public const string ByOtherInvoiceLine = "NetByOtherInvoiceLine";
}

/// <summary>Another invoice line billed the same goods at another price. <see cref="UnitPrice"/> is per unit of the original line; null when it cannot be compared.</summary>
public sealed record PurchaseSupplierReturnOtherInvoicePrice(ExactRatio? UnitPrice);

/// <summary>
/// A returned share of one line. <see cref="AmountQuantity"/> is the quantity that sets the amount: the same as <see cref="Quantity"/>,
/// or for a quantity return of a line priced by weight the returned kilograms as a part of the billed ones (SAT-D536); null when the
/// billed kilograms are unknown. <see cref="OtherPrice"/> is set only while the purchase invoice line is not certain.
/// </summary>
public sealed record PurchaseSupplierReturnPricedShare(decimal Quantity, ExactRatio? AmountQuantity, PurchaseSupplierReturnOtherInvoicePrice? OtherPrice = null)
{
    public PurchaseSupplierReturnPricedShare(decimal quantity) : this(quantity, quantity) { }

    /// <summary>The same goods, fewer of them.</summary>
    public PurchaseSupplierReturnPricedShare Take(decimal quantity) => quantity == Quantity ? this
        : this with { Quantity = quantity, AmountQuantity = AmountQuantity * quantity / Quantity };
}

/// <summary>
/// <see cref="HoldPayable"/> is what the supplier's payment holds back until the document is accepted: the amount itself, or the
/// largest candidate while the amount is open. Null only when a candidate cannot be computed.
/// </summary>
public sealed record PurchaseSupplierReturnPricedLine(PurchaseSupplierReturnInvoicePriceBasis Basis,
    PurchaseSupplierReturnInvoiceCalculatedLine Calculated, decimal? HoldPayable);

/// <summary>Usable amounts only when <see cref="Review"/> is empty.</summary>
public sealed record PurchaseSupplierReturnInvoiceCalculatedLine(bool IsLastReturn, PurchaseInvoiceAmounts Amounts,
    PurchaseInvoiceAmounts? FunctionalAmounts, IReadOnlyList<PurchaseSupplierReturnInvoiceReviewItem> Review);

/// <summary>
/// AG-080 (Q-20261222-06): the one calculator of a supplier return invoice line. The base is the stored amounts of the original
/// invoice line, so its price, discount, VAT, withholding, currency and recorded rate are kept and no rate is chosen here. Net, VAT
/// and withholding (and each functional amount) are proportioned on their own by quantity (SAT-D536: also a quantity return bills
/// this invoice line's price, never the order's) and rounded once by
/// <see cref="ExactRatio.Round"/>; the return that uses the line up takes what the approved returns left.
/// </summary>
public static class PurchaseSupplierReturnInvoiceCalculator
{
    public static PurchaseSupplierReturnInvoiceCalculatedLine Calculate(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, decimal quantity, ExactRatio? amountQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(priors);
        if (quantity <= 0m || amountQuantity <= 0m || original.Quantity <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), "İade miktarı pozitif olmalıdır.");
        if ((original.FunctionalAmounts is null) != (invoice.OfficialRate is null)
            || priors.Any(prior => (prior.FunctionalAmounts is null) != (original.FunctionalAmounts is null)))
            throw new InvalidOperationException("Asıl faturanın kayıtlı kuru ile satır tutarları uyuşmuyor.");
        var used = priors.Sum(prior => prior.Quantity);
        var remaining = original.Quantity - used;
        var review = new List<PurchaseSupplierReturnInvoiceReviewItem>();
        if (quantity > remaining)
            review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityExceedsLine, "Quantity", original.Quantity, used, quantity));
        var last = quantity == remaining;
        var measure = amountQuantity ?? quantity;
        var amounts = Part(original, original.Amounts, priors.Select(prior => prior.Amounts).ToArray(), measure, last, invoice.CurrencyId,
            invoice.MoneyScale, string.Empty, review);
        var functional = original.FunctionalAmounts is { } tl
            ? Part(original, tl, priors.Select(prior => prior.FunctionalAmounts!).ToArray(), measure, last, invoice.FunctionalCurrencyId,
                invoice.FunctionalScale, "Functional", review)
            : null;
        return new(last, amounts, functional, review);
    }

    /// <summary>The line with the price rule of its shares; the document and the held back amount both come from here.</summary>
    public static PurchaseSupplierReturnPricedLine Price(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, IReadOnlyCollection<PurchaseSupplierReturnPricedShare> shares)
    {
        ArgumentNullException.ThrowIfNull(shares);
        var quantity = shares.Sum(share => share.Quantity);
        var weightUnknown = shares.Any(share => share.AmountQuantity is null);
        var byLine = Calculate(original, invoice, priors, quantity, ExactRatio.Sum(shares.Select(share => share.AmountQuantity ?? share.Quantity)));
        var remaining = Math.Max(0m, original.Quantity - priors.Sum(prior => prior.Quantity));
        var hold = remaining == 0m ? 0m // Never more goods than the line still has; an unknown weight holds all that is left.
            : quantity <= remaining && !weightUnknown ? Held(byLine.Amounts) : Held(Calculate(original, invoice, priors, remaining).Amounts);
        var prior = priors.Sum(item => item.Amounts.Net);
        if (weightUnknown)
            byLine = byLine with { Review = [.. byLine.Review, new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.BilledWeightUnknown, "Net",
                original.Amounts.Net, prior, byLine.Amounts.Net)] };
        var uncertain = shares.Where(share => share.OtherPrice is not null).ToArray();
        if (uncertain.Length == 0) return new(PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, byLine, hold);

        // The other line's price only bounds what is held back and is shown to the reviewer; it never bills this document.
        var byOther = weightUnknown || original.Amounts.Net <= 0m || uncertain.Any(share => share.OtherPrice!.UnitPrice is null) ? null
            : ByOther(original, invoice, priors, shares, uncertain);
        var review = byLine.Review.Append(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided,
            PurchaseSupplierReturnQuantityPriceCandidates.ByInvoiceLine, original.Amounts.Net, prior, byLine.Amounts.Net)).ToList();
        if (byOther is not null)
            review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided,
                PurchaseSupplierReturnQuantityPriceCandidates.ByOtherInvoiceLine, original.Amounts.Net, prior, byOther.Net));
        return new(PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, byLine with { Review = review },
            byOther is null ? null : Math.Max(hold, Held(byOther)));

        static decimal Held(PurchaseInvoiceAmounts amounts) => Math.Max(0m, amounts.Payable);
    }

    // The other line gives the net; tax and withholding keep the original line's recorded proportions.
    private static PurchaseInvoiceAmounts ByOther(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, IReadOnlyCollection<PurchaseSupplierReturnPricedShare> shares,
        PurchaseSupplierReturnPricedShare[] uncertain)
    {
        var certain = shares.Where(share => share.OtherPrice is null).ToArray();
        var own = certain.Length == 0 ? null
            : Calculate(original, invoice, priors, certain.Sum(share => share.Quantity), ExactRatio.Sum(certain.Select(share => share.AmountQuantity!.Value))).Amounts;
        var net = uncertain.Sum(share => Rounded(share.AmountQuantity!.Value * share.OtherPrice!.UnitPrice!.Value));
        return new(net + (own?.Net ?? 0m), Rounded((ExactRatio)original.Amounts.Vat * net / original.Amounts.Net) + (own?.Vat ?? 0m),
            Rounded((ExactRatio)original.Amounts.Withholding * net / original.Amounts.Net) + (own?.Withholding ?? 0m));

        decimal Rounded(ExactRatio value) => value.Round(invoice.CurrencyId, invoice.MoneyScale);
    }

    private static PurchaseInvoiceAmounts Part(PurchaseInvoiceLine line, PurchaseInvoiceAmounts original, PurchaseInvoiceAmounts[] priors,
        ExactRatio quantity, bool last, Guid currency, int scale, string prefix, List<PurchaseSupplierReturnInvoiceReviewItem> review)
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
            var value = last ? source - prior : (source * quantity / line.Quantity).Round(currency, scale);
            if (value < 0m || prior + value > source)
                review.Add(new(line.Id, PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, prefix + component, source, prior, value));
            return value;
        }
    }
}
