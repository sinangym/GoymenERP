namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>Retained file interpretation and actual owner profile provenance; carries no authority or mutable master copy.</summary>
public sealed record PurchaseInvoiceImportProof(Guid ImportId, string ParserVersion, string OptionsJson, string MappingJson,
    Guid MoneyProfileId, long MoneyProfileVersion, Guid FunctionalMoneyProfileId, long FunctionalMoneyProfileVersion,
    string UnitProfilesJson, string? OfficialRatePurpose,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ProductItemTypesJson = null,
    // Explicitly stamped only by new import admissions; absence preserves historical finalization event bytes.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? FiscalQuantityProofVersion = null);
