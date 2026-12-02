using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>Only a native accepted commercial-review owner can produce this source. This is a whole immutable
/// NOPO receipt, not an order/price variance benchmark and not permission to change a stock valuation.</summary>
public sealed record PurchaseInvoiceAcceptedUnorderedReceiptMatch(Guid CompanyId, Guid InvoiceId, long SourceInvoiceVersion,
    Guid InvoiceLineId, Guid ReviewId, string ReviewSha256, string ReviewedBy, Guid AcceptanceId, Guid AcceptanceLineId,
    long AcceptanceVersion, Guid ReceiptId, Guid MovementId, Guid LabelId, string LabelVersion,
    Guid ProductId, string ProductVersion, Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale,
    decimal Quantity, Guid CurrencyId, Guid FunctionalCurrencyId, PurchaseInvoiceAmounts Amounts,
    PurchaseInvoiceAmounts? FunctionalAmounts, Guid DocumentId, long DocumentVersion, string DocumentSha256, Guid Ettn,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    decimal? AcceptedQuantity = null);

public sealed partial class PurchaseIncomingInvoice
{
    public IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch> UnorderedMatches { get; private set; } = [];

    public void MatchUnordered(long expectedVersion, IEnumerable<PurchaseInvoiceAcceptedUnorderedReceiptMatch> sources, string matchedBy)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.Recorded);
        ArgumentNullException.ThrowIfNull(sources);
        var frozen = sources.ToArray(); var actor = Actor(matchedBy);
        if (frozen.Length != Lines.Count || frozen.Any(x => x is null)
            || frozen.Select(x => x.InvoiceLineId).Distinct().Count() != frozen.Length
            || frozen.Select(x => (x.AcceptanceId, x.AcceptanceLineId)).Distinct().Count() != frozen.Length
            || frozen.Select(x => x.ReviewId).Distinct().Count() != frozen.Length)
            throw new PurchasingRuleException(MatchRequired, "Siparişsiz eşleme her malzeme satırı için tek ve tam kabul kanıtı gerektirir.");
        foreach (var match in frozen) ValidateUnorderedMaterialProof(match, expectedVersion, whole: true);
        UnorderedMatches = Array.AsReadOnly(frozen);
        MatchedBy = actor; Status = PurchaseIncomingInvoiceStatus.Matched; Version = checked(Version + 1);
        // No Policy/ExpectedNet/variance is manufactured: actual invoice price was explicitly reviewed.
    }
    public void MatchUnorderedReceiptShares(long expectedVersion, IEnumerable<PurchaseInvoiceAcceptedUnorderedReceiptMatch> sources, string matchedBy)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.Recorded);
        var actor = Actor(matchedBy);
        var frozen = ValidateUnorderedMaterialShares(expectedVersion, sources, requireAllLines: true);
        UnorderedMatches = Array.AsReadOnly(frozen);
        MatchedBy = actor; Status = PurchaseIncomingInvoiceStatus.Matched; Version = checked(Version + 1);
    }

    private PurchaseInvoiceAcceptedUnorderedReceiptMatch[] ValidateUnorderedMaterialShares(long expectedVersion,
        IEnumerable<PurchaseInvoiceAcceptedUnorderedReceiptMatch> sources, bool requireAllLines)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var frozen = sources.ToArray();
        if (frozen.Length == 0 || frozen.Any(x => x is null || x.AcceptedQuantity is null)
            || frozen.Select(x => (x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId)).Distinct().Count() != frozen.Length
            || frozen.Select(x => x.ReviewId).Distinct().Count() != frozen.Length
            || requireAllLines && Lines.Any(line => !frozen.Any(x => x.InvoiceLineId == line.Id)))
            throw new PurchasingRuleException(MatchRequired, "Her malzeme fatura satırı gerçek ve kontrol edilmiş kabul paylarıyla eşlenmelidir.");
        foreach (var match in frozen) ValidateUnorderedMaterialProof(match, expectedVersion, whole: false);
        foreach (var line in Lines.Where(line => frozen.Any(x => x.InvoiceLineId == line.Id)))
            if (frozen.Where(x => x.InvoiceLineId == line.Id).Sum(x => x.Quantity) != line.Quantity)
                throw new PurchasingRuleException(SourceMismatch, "Kabul payları fatura satırının gerçek miktarına eşit olmalıdır.");
        foreach (var group in frozen.GroupBy(x => (x.AcceptanceId, x.AcceptanceLineId)))
        {
            var first = group.First();
            if (group.Any(x => x.AcceptanceVersion != first.AcceptanceVersion || x.ReceiptId != first.ReceiptId
                    || x.AcceptedQuantity != first.AcceptedQuantity || x.ProductId != first.ProductId || x.ProductVersion != first.ProductVersion
                    || x.UnitId != first.UnitId || x.UnitProfileId != first.UnitProfileId || x.UnitProfileVersion != first.UnitProfileVersion)
                || group.Sum(x => x.Quantity) > first.AcceptedQuantity!.Value)
                throw new PurchasingRuleException(SourceMismatch, "Aynı gerçek mal kabulünün miktarı veya kaynak kimliği uyuşmuyor.");
        }
        return frozen;
    }

    private void ValidateUnorderedMaterialProof(PurchaseInvoiceAcceptedUnorderedReceiptMatch match, long expectedVersion, bool whole)
    {
        var line = Lines.SingleOrDefault(x => x.Id == match.InvoiceLineId);
        if (line is null || line.LinePurpose is not ("production-input" or "resale") || line.ServiceTypeId is not null || line.ExpenseTypeId is not null
            || match.CompanyId != CompanyId || match.InvoiceId != Id || match.SourceInvoiceVersion != expectedVersion
            || match.ReviewId == Guid.Empty || match.AcceptanceId == Guid.Empty || match.AcceptanceLineId == Guid.Empty || match.AcceptanceVersion < 1
            || match.ReceiptId == Guid.Empty || match.MovementId == Guid.Empty || match.LabelId == Guid.Empty || string.IsNullOrWhiteSpace(match.LabelVersion)
            || match.ProductId != line.ProductId || string.IsNullOrWhiteSpace(match.ProductVersion) || match.UnitId != line.UnitId
            || match.UnitProfileId == Guid.Empty || match.UnitProfileVersion < 1 || match.QuantityScale is < 0 or > 28
            || (whole ? match.AcceptedQuantity is not null || match.Quantity != line.Quantity
                : match.AcceptedQuantity is not > 0 || match.Quantity <= 0 || match.Quantity > match.AcceptedQuantity
                    || match.AcceptedQuantity > MaximumStoredQuantity || decimal.Round(match.AcceptedQuantity.Value, match.QuantityScale) != match.AcceptedQuantity.Value) || decimal.Round(match.Quantity, match.QuantityScale) != match.Quantity
            || match.CurrencyId != CurrencyId || match.FunctionalCurrencyId != FunctionalCurrencyId
            || match.Amounts != line.Amounts || match.FunctionalAmounts != line.FunctionalAmounts
            || match.DocumentId != Source.DocumentId || match.DocumentVersion != Source.DocumentVersion
            || match.DocumentSha256 != Source.Sha256 || match.Ettn != Source.Ettn
            || match.ReviewSha256 is not { Length: 64 } || !match.ReviewSha256.All(char.IsAsciiHexDigit)
            || string.IsNullOrWhiteSpace(match.ReviewedBy) || WorkInboxRulesV1.SameUser(match.ReviewedBy, RecordedBy))
            throw new PurchasingRuleException(SourceMismatch, "Ticari kontrol, gerçek siparişsiz kabul ve güncel fatura satırı uyuşmuyor.");
    }

}
