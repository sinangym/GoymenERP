namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>Retained file interpretation and actual owner profile provenance; carries no authority or mutable master copy.</summary>
public sealed record PurchaseInvoiceImportProof(Guid ImportId, string ParserVersion, string OptionsJson, string MappingJson,
    Guid MoneyProfileId, long MoneyProfileVersion, Guid FunctionalMoneyProfileId, long FunctionalMoneyProfileVersion,
    string UnitProfilesJson, string? OfficialRatePurpose,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ProductItemTypesJson = null,
    // Explicitly stamped only by new import admissions; absence preserves historical finalization event bytes.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? FiscalQuantityProofVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceDraftEvidence? DraftEvidence = null);

/// <summary>Immutable B3 provenance, retained in the existing native revision snapshot. It grants no authority.</summary>
public sealed record PurchaseInvoiceDraftEvidence(Guid CompanyId, string ActorId, Guid AnswerId, string AnswerSha256,
    Guid DocumentId, long DocumentVersion, string SourceSha256)
{
    public bool Matches(Guid companyId, string actorId, PurchaseInvoiceSource source) => CompanyId == companyId
        && !string.IsNullOrWhiteSpace(ActorId) && ActorId == actorId && ActorId == ActorId.Trim() && !ActorId.Any(char.IsControl)
        && AnswerId != Guid.Empty && Hash(AnswerSha256) && Hash(SourceSha256)
        && DocumentId == source.DocumentId && DocumentVersion == source.DocumentVersion
        && string.Equals(SourceSha256, source.Sha256, StringComparison.OrdinalIgnoreCase);
    private static bool Hash(string? value) => value is { Length: 64 }
        && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
