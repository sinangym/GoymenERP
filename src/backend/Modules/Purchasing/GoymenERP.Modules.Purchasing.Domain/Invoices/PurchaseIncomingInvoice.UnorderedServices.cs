using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>Native service occurrence share and its immutable, independently recorded delivery control.
/// It never represents an order, a product, a stock receipt or an expected-price tolerance benchmark.</summary>
public sealed record PurchaseInvoiceAcceptedUnorderedServiceMatch(Guid CompanyId, Guid InvoiceId,
    long SourceInvoiceVersion, Guid InvoiceLineId, Guid AcceptanceId, Guid AcceptanceLineId,
    long AcceptanceVersion, string AcceptanceSha256, Guid ServiceTypeId, string ServiceTypeVersion,
    Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale,
    decimal AcceptedQuantity, decimal Quantity, Guid ControlId, string ControlSha256, string ControlledBy,
    string AcceptanceRecordedBy);

public sealed partial class PurchaseIncomingInvoice
{
    public IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch> UnorderedServiceMatches { get; private set; } = [];

    public void MatchUnorderedServices(long expectedVersion,
        IEnumerable<PurchaseInvoiceAcceptedUnorderedServiceMatch> sources, string matchedBy)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.Recorded);
        var actor = Actor(matchedBy);
        var frozen = ValidateUnorderedServiceShares(expectedVersion, sources, requireAllLines: true);
        UnorderedServiceMatches = Array.AsReadOnly(frozen);
        MatchedBy = actor; Status = PurchaseIncomingInvoiceStatus.Matched; Version = checked(Version + 1);
        // Actual invoice amounts remain on the invoice line. No share-price allocation or synthetic PO policy is created.
    }

    private PurchaseInvoiceAcceptedUnorderedServiceMatch[] ValidateUnorderedServiceShares(long expectedVersion,
        IEnumerable<PurchaseInvoiceAcceptedUnorderedServiceMatch> sources, bool requireAllLines)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var frozen = sources.ToArray();
        if (frozen.Length == 0 || frozen.Any(x => x is null)
            || frozen.Select(x => (x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId)).Distinct().Count() != frozen.Length
            || requireAllLines && Lines.Any(line => !frozen.Any(x => x.InvoiceLineId == line.Id)))
            throw new PurchasingRuleException(MatchRequired, "Her hizmet fatura satırı gerçek kabul paylarıyla eşlenmelidir.");
        foreach (var match in frozen)
        {
            var line = Lines.SingleOrDefault(x => x.Id == match.InvoiceLineId);
            if (line is null || line.ItemType != "Service" || line.LinePurpose != "service" || line.ProductId != Guid.Empty
                || line.ServiceTypeId != match.ServiceTypeId || line.ExpenseTypeId is not null
                || match.CompanyId != CompanyId || match.InvoiceId != Id || match.SourceInvoiceVersion != expectedVersion
                || match.AcceptanceId == Guid.Empty || match.AcceptanceLineId == Guid.Empty || match.AcceptanceVersion < 1
                || !Hash(match.AcceptanceSha256) || match.ServiceTypeId == Guid.Empty || string.IsNullOrWhiteSpace(match.ServiceTypeVersion)
                || match.UnitId != line.UnitId || match.UnitProfileId == Guid.Empty || match.UnitProfileVersion < 1
                || match.QuantityScale is < 0 or > MaximumStoredScale || match.AcceptedQuantity <= 0
                || match.Quantity <= 0 || match.Quantity > match.AcceptedQuantity || match.AcceptedQuantity > MaximumStoredQuantity
                || decimal.Round(match.Quantity, match.QuantityScale) != match.Quantity
                || decimal.Round(match.AcceptedQuantity, match.QuantityScale) != match.AcceptedQuantity
                || match.ControlId == Guid.Empty || !Hash(match.ControlSha256)
                || string.IsNullOrWhiteSpace(match.ControlledBy) || string.IsNullOrWhiteSpace(match.AcceptanceRecordedBy)
                || match.ControlledBy != match.ControlledBy.Trim() || match.AcceptanceRecordedBy != match.AcceptanceRecordedBy.Trim()
                || WorkInboxRulesV1.SameUser(match.ControlledBy, match.AcceptanceRecordedBy))
                throw new PurchasingRuleException(SourceMismatch, "Hizmet kabul payı ve bağımsız teslim kontrolü fatura kaynağıyla uyuşmuyor.");
        }
        foreach (var line in Lines.Where(line => frozen.Any(x => x.InvoiceLineId == line.Id)))
            if (frozen.Where(x => x.InvoiceLineId == line.Id).Sum(x => x.Quantity) != line.Quantity)
                throw new PurchasingRuleException(SourceMismatch, "Hizmet kabul payları fatura satırının gerçek miktarına eşit olmalıdır.");
        foreach (var group in frozen.GroupBy(x => (x.AcceptanceId, x.AcceptanceLineId)))
        {
            var source = group.First();
            if (group.Any(x => x.AcceptanceVersion != source.AcceptanceVersion || x.AcceptanceSha256 != source.AcceptanceSha256
                    || x.ServiceTypeId != source.ServiceTypeId || x.ServiceTypeVersion != source.ServiceTypeVersion
                    || x.UnitId != source.UnitId || x.UnitProfileId != source.UnitProfileId || x.UnitProfileVersion != source.UnitProfileVersion
                    || x.QuantityScale != source.QuantityScale || x.AcceptedQuantity != source.AcceptedQuantity)
                || group.Sum(x => x.Quantity) > source.AcceptedQuantity)
                throw new PurchasingRuleException(SourceMismatch, "Aynı hizmet kabulünün değişmez miktarı aşılmış veya kaynak kanıtı değiştirilmiş.");
        }
        return frozen;
    }

    private static bool Hash(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
}
