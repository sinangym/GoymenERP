namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// KIM-D63 (SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI) / YOL-D178: what a cari must carry before a document or payment.
/// A draft cari may be used on an order; an official document (invoice, dispatch note) needs the legal name, the tax
/// identity (domestic VKN/TCKN, or a foreign country; KIM-D77 narrows KIM-D63: the number is optional) and an address; a supplier payment additionally needs a
/// valid (format and check digits verified) IBAN. Read-only and company-bound; the document owner decides in its own
/// transaction and refuses with 422 and the missing list.
/// </summary>
public enum CounterpartyCompletenessPurposeV1 { Order = 1, OfficialDocument = 2, SupplierPayment = 3 }

public enum CounterpartyCompletenessOutcomeV1 { Complete = 1, Incomplete = 2, NotFound = 3, Unavailable = 4 }

public enum CounterpartyLifecycleV1 { Draft = 1, Active = 2, Inactive = 3 }

public static class CounterpartyCompletenessFieldsV1
{
    public const string LegalName = "legalName";
    public const string TaxIdentity = "taxIdentity";
    public const string Address = "address";
    public const string Iban = "iban";
    public const string AccountActive = "accountActive";
    /// <summary>A complete draft still needs its activation (MUHM/GM permission) before a document or a payment.</summary>
    public const string Activation = "activation";
    /// <summary>Suggested refusal code for the document owners: counterparty_incomplete_for_order | _official_document | _supplier_payment.</summary>
    public static string RefusalCode(CounterpartyCompletenessPurposeV1 purpose) => purpose switch
    {
        CounterpartyCompletenessPurposeV1.Order => "counterparty_incomplete_for_order",
        CounterpartyCompletenessPurposeV1.OfficialDocument => "counterparty_incomplete_for_official_document",
        CounterpartyCompletenessPurposeV1.SupplierPayment => "counterparty_incomplete_for_supplier_payment",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };
}

public sealed record CounterpartyCompletenessV1(CounterpartyCompletenessOutcomeV1 Outcome, CounterpartyLifecycleV1? State,
    string? PartyVersion, IReadOnlyList<string> Missing);

/// <summary>The facts the rule reads; the owner fills them from its own rows.</summary>
public sealed record CounterpartyCompletenessFactsV1(bool AccountActive, string? LegalName, string? TaxIdentityNumber,
    string? ForeignTaxCountryCode, string? ForeignTaxNumber, bool HasActiveAddress, bool HasValidActiveIban);

public static class CounterpartyCompletenessRulesV1
{
    /// <summary>The missing fields for the purpose, in a stable order; empty means complete.</summary>
    public static IReadOnlyList<string> Missing(CounterpartyCompletenessPurposeV1 purpose, CounterpartyCompletenessFactsV1 facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Enum.IsDefined(purpose)) throw new ArgumentOutOfRangeException(nameof(purpose));
        var missing = new List<string>(5);
        if (!facts.AccountActive) missing.Add(CounterpartyCompletenessFieldsV1.AccountActive);
        if (purpose == CounterpartyCompletenessPurposeV1.Order) return missing;
        if (string.IsNullOrWhiteSpace(facts.LegalName)) missing.Add(CounterpartyCompletenessFieldsV1.LegalName);
        var domestic = !string.IsNullOrWhiteSpace(facts.TaxIdentityNumber);
        // KIM-D77 (narrows KIM-D63): the foreign country alone is an identity; the number is optional and a placeholder
        // number is already refused when it is entered (Party.TaxIdentityPlaceholders).
        var foreign = !string.IsNullOrWhiteSpace(facts.ForeignTaxCountryCode);
        if (!domestic && !foreign) missing.Add(CounterpartyCompletenessFieldsV1.TaxIdentity);
        if (!facts.HasActiveAddress) missing.Add(CounterpartyCompletenessFieldsV1.Address);
        if (purpose == CounterpartyCompletenessPurposeV1.SupplierPayment && !facts.HasValidActiveIban)
            missing.Add(CounterpartyCompletenessFieldsV1.Iban);
        return missing;
    }
}

public interface ICounterpartyCompletenessReadPortV1
{
    /// <summary>Unavailable is never "complete"; the caller answers 503.</summary>
    Task<CounterpartyCompletenessV1> ReadAsync(Guid companyId, Guid partyId, CounterpartyCompletenessPurposeV1 purpose,
        CancellationToken cancellationToken = default);
}

/// <summary>KIM-D63: activating a draft cari (MUHM/GM, counterparty.parties.activate). The card must be complete for an official document.</summary>
/// inceleme (d): the body carries nothing else; any other field (a name, an address) is refused as 400, so an activation never
/// changes the card.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ActivateCounterpartyDraftV1(long ExpectedVersion, string Reason);

public enum CounterpartyDraftActivationOutcomeV1 { Activated = 1, NotADraft = 2, NotFound = 3, VersionConflict = 4, Incomplete = 5, IdempotencyConflict = 6 }

public sealed record CounterpartyDraftActivationResultV1(CounterpartyDraftActivationOutcomeV1 Outcome, string? PartyVersion,
    IReadOnlyList<string> Missing, bool IsReplay, string OriginalCorrelationId);

public static class CounterpartyDraftActivationCodesV1
{
    public const string CommandName = "counterparty.party.draft.activate.v1";
    public const string NotADraft = "counterparty_party_not_draft";
    public const string Incomplete = "counterparty_incomplete_for_activation";
    public const string NotFound = "counterparty_party_not_found";
    public const string VersionConflict = "counterparty_version_conflict";
    public const string IdempotencyConflict = "counterparty_idempotency_conflict";
    /// <summary>The completeness read could not answer (503); never read as complete.</summary>
    public const string CompletenessUnavailable = "counterparty_completeness_unavailable";
}

public interface ICounterpartyDraftActivationServiceV1
{
    Task<CounterpartyDraftActivationResultV1> ActivateDraftAsync(Guid partyId, ActivateCounterpartyDraftV1 command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken = default);
}
