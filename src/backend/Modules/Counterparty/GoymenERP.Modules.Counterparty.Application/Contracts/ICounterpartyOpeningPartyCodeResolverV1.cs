namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER (YOL-D54, YOL-D76): resolves the Cari codes an opening-data template of another module carries to
/// the Cari card and this company's account. A code is either the ERP Cari code (<c>CAR-…</c>, KIM-D60) or the Mikro
/// sales code kept on this company's account (KIM-D92: <c>ExternalIntegrationCode</c>); each answer names which one
/// matched. Authority is <c>counterparty.parties.read</c> for the resolved company, measured before the read and again after
/// it; the consuming module still requires its own permission and owns whether the facts are eligible. A code that names
/// no card, or a card with no account in this company, is absent from the answer. Owner facts only: the role flags,
/// activity and versions are returned as stored, never interpreted.
/// </summary>
public interface ICounterpartyOpeningPartyCodeResolverV1
{
    /// <summary>At most <see cref="CounterpartyOpeningPartyCodeV1.MaximumCodes"/> distinct, trimmed codes per call.</summary>
    Task<IReadOnlyList<CounterpartyOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// One resolved code: the code as asked, whether it matched the ERP Cari code or the Mikro sales code, the card and this
/// company's account with their activity, the account's roles as the owner's names (Customer, Supplier, Tolling, …) and
/// the card's ERP code and legal name for display.
/// </summary>
public sealed record CounterpartyOpeningPartyCodeV1(string Code, string MatchedBy, Guid PartyId, string PartyCode,
    string LegalName, bool PartyIsActive, Guid CompanyAccountId, bool AccountIsActive, IReadOnlyList<string> Roles)
{
    public const int MaximumCodes = 5000;

    /// <summary>The code is the card's ERP Cari code.</summary>
    public const string MatchedByPartyCode = "PartyCode";

    /// <summary>The code is the Mikro sales code on this company's account.</summary>
    public const string MatchedBySalesIntegrationCode = "SalesIntegrationCode";

    /// <summary>The code is the Mikro purchase code on this company's account (P2-e payables, KIM-D92).</summary>
    public const string MatchedByPurchaseIntegrationCode = "PurchaseIntegrationCode";

    /// <summary>The owner's name of the customer role.</summary>
    public const string CustomerRole = "Customer";

    /// <summary>The owner's name of the supplier role.</summary>
    public const string SupplierRole = "Supplier";
}
