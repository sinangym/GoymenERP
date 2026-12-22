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
    /// The invoice line and the selected order (SAT-D441/D444/D451) price a quantity return differently and the choice is open
    /// (Q-16). One item per candidate; its component says which.
    /// </summary>
    public const string QuantityReturnPriceUndecided = "QuantityReturnPriceUndecided";
}

/// <summary>Which net price bills a quantity return (SAT-D441) when the original invoice line and the selected order differ.</summary>
public enum PurchaseSupplierReturnQuantityPriceChoice { AwaitDecision = 1, OriginalInvoiceLine = 2, SelectedOrderNetPrice = 3 }

public static class PurchaseSupplierReturnQuantityPriceChoices
{
    /// <summary>OPEN (Q-16): the one place where the answer is set. Equal prices never wait for it.</summary>
    public const PurchaseSupplierReturnQuantityPriceChoice Current = PurchaseSupplierReturnQuantityPriceChoice.AwaitDecision;

    public const string ByInvoiceLine = "NetByOriginalInvoiceLine";
    public const string BySelectedOrder = "NetBySelectedOrder";
}

/// <summary>A returned share of one line. <see cref="OrderNetUnitPrice"/> is the selected order's price of a quantity return (SAT-D451/D453).</summary>
public sealed record PurchaseSupplierReturnPricedShare(decimal Quantity, bool IsQuantityReturn = false, decimal? OrderNetUnitPrice = null);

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

    /// <summary>The line with the price rule of its shares; the document and the held back amount both come from here.</summary>
    public static PurchaseSupplierReturnPricedLine Price(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, IReadOnlyCollection<PurchaseSupplierReturnPricedShare> shares,
        PurchaseSupplierReturnQuantityPriceChoice choice = PurchaseSupplierReturnQuantityPriceChoices.Current)
    {
        ArgumentNullException.ThrowIfNull(shares);
        var quantity = shares.Sum(share => share.Quantity);
        var byLine = Calculate(original, invoice, priors, quantity);
        var remaining = Math.Max(0m, original.Quantity - priors.Sum(prior => prior.Quantity));
        var hold = quantity <= remaining ? Held(byLine.Amounts) // Never more goods than the line still has.
            : remaining == 0m ? 0m : Held(Calculate(original, invoice, priors, remaining).Amounts);
        var fromOrder = shares.Where(share => share.IsQuantityReturn).ToArray();
        // The invoice line's own unit price at the order price's four decimals (SAT-D453).
        var linePrice = decimal.Round(original.Amounts.Net / original.Quantity, 4, MidpointRounding.AwayFromZero);
        if (choice == PurchaseSupplierReturnQuantityPriceChoice.OriginalInvoiceLine || fromOrder.All(share => share.OrderNetUnitPrice == linePrice))
            return new(PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, byLine, hold);

        var byOrder = original.Amounts.Net <= 0m || fromOrder.Any(share => share.OrderNetUnitPrice is not > 0m) ? null
            : ByOrder(original, invoice, priors, quantity, fromOrder);
        if (choice == PurchaseSupplierReturnQuantityPriceChoice.SelectedOrderNetPrice && byOrder is not null)
            return new(PurchaseSupplierReturnInvoicePriceBasis.SelectedOrderNetPrice, byOrder, Held(byOrder.Amounts));

        var prior = priors.Sum(item => item.Amounts.Net);
        var review = byLine.Review.Append(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided,
            PurchaseSupplierReturnQuantityPriceChoices.ByInvoiceLine, original.Amounts.Net, prior, byLine.Amounts.Net)).ToList();
        if (byOrder is not null)
            review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided,
                PurchaseSupplierReturnQuantityPriceChoices.BySelectedOrder, original.Amounts.Net, prior, byOrder.Amounts.Net));
        return new(PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, byLine with { Review = review },
            byOrder is null ? null : Math.Max(hold, Held(byOrder.Amounts)));

        static decimal Held(PurchaseInvoiceAmounts amounts) => Math.Max(0m, amounts.Payable);
    }

    // The order gives the net; tax, withholding and the functional amounts keep the original line's recorded proportions.
    private static PurchaseSupplierReturnInvoiceCalculatedLine ByOrder(PurchaseInvoiceLine original, PurchaseSupplierReturnInvoiceOriginal invoice,
        IReadOnlyCollection<PurchaseSupplierReturnInvoicePrior> priors, decimal quantity, PurchaseSupplierReturnPricedShare[] fromOrder)
    {
        var rest = quantity - fromOrder.Sum(share => share.Quantity);
        var ordinary = rest > 0m ? Calculate(original, invoice, priors, rest) : null;
        var net = fromOrder.Sum(share => Money.Round(checked(share.Quantity * share.OrderNetUnitPrice!.Value), invoice.CurrencyId, invoice.MoneyScale).Amount);
        var review = new List<PurchaseSupplierReturnInvoiceReviewItem>(ordinary?.Review ?? []);
        if (quantity > original.Quantity - priors.Sum(prior => prior.Quantity))
            review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.QuantityExceedsLine, "Quantity", original.Quantity,
                priors.Sum(prior => prior.Quantity), quantity));
        var amounts = Build(original.Amounts, ordinary?.Amounts, net, priors.Select(prior => prior.Amounts).ToArray(), invoice.CurrencyId, invoice.MoneyScale, string.Empty);
        var functional = original.FunctionalAmounts is { } tl
            ? Build(tl, ordinary?.FunctionalAmounts, Share(tl.Net, invoice.FunctionalCurrencyId, invoice.FunctionalScale),
                priors.Select(prior => prior.FunctionalAmounts!).ToArray(), invoice.FunctionalCurrencyId, invoice.FunctionalScale, "Functional")
            : null;
        return new(false, amounts, functional, review);

        decimal Share(decimal value, Guid currency, int scale) => Money.Round(checked(value * net / original.Amounts.Net), currency, scale).Amount;

        PurchaseInvoiceAmounts Build(PurchaseInvoiceAmounts source, PurchaseInvoiceAmounts? own, decimal orderNet, PurchaseInvoiceAmounts[] prior,
            Guid currency, int scale, string prefix)
        {
            var result = new PurchaseInvoiceAmounts(orderNet + (own?.Net ?? 0m), Share(source.Vat, currency, scale) + (own?.Vat ?? 0m),
                Share(source.Withholding, currency, scale) + (own?.Withholding ?? 0m));
            foreach (var (component, pick) in new (string, Func<PurchaseInvoiceAmounts, decimal>)[]
                { ("Net", item => item.Net), ("Vat", item => item.Vat), ("Withholding", item => item.Withholding) })
                if (prior.Sum(pick) + pick(result) > pick(source))
                    review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, prefix + component,
                        pick(source), prior.Sum(pick), pick(result)));
            if (result.Withholding > result.Vat)
                review.Add(new(original.Id, PurchaseSupplierReturnInvoiceReviewReasons.WithholdingExceedsVat, prefix + "Withholding",
                    source.Withholding, prior.Sum(item => item.Withholding), result.Withholding));
            return result;
        }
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
