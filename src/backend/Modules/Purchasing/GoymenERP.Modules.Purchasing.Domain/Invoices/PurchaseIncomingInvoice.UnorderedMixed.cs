namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

public sealed partial class PurchaseIncomingInvoice
{
    /// <summary>One native transition: all actual material and service invoice lines are covered under their
    /// existing trusted source families. No sequential matching, invented PO, amount allocation or extra admission.</summary>
    public void MatchUnorderedMixed(long expectedVersion, IEnumerable<PurchaseInvoiceAcceptedUnorderedReceiptMatch> materialSources,
        IEnumerable<PurchaseInvoiceAcceptedUnorderedServiceMatch> serviceSources, string matchedBy)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.Recorded);
        var actor = Actor(matchedBy);
        var materials = ValidateUnorderedMaterialShares(expectedVersion, materialSources, requireAllLines: false);
        var services = ValidateUnorderedServiceShares(expectedVersion, serviceSources, requireAllLines: false);
        var covered = materials.Select(x => x.InvoiceLineId).Concat(services.Select(x => x.InvoiceLineId)).ToHashSet();
        if (covered.Count != Lines.Count || Lines.Any(line => !covered.Contains(line.Id)))
            throw new PurchasingRuleException(MatchRequired, "Karma siparişsiz faturanın bütün satırları gerçek kabul paylarıyla eşlenmelidir.");
        UnorderedMatches = Array.AsReadOnly(materials); UnorderedServiceMatches = Array.AsReadOnly(services);
        MatchedBy = actor; Status = PurchaseIncomingInvoiceStatus.Matched; Version = checked(Version + 1);
    }
}
