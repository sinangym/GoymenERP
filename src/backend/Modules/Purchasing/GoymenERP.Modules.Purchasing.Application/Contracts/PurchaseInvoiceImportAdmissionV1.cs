namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>An explicit source-line mapping, not a product/code guess. IDs and versions are re-read from their owners.</summary>
public sealed record PurchaseInvoiceImportLineMappingV1(string SourceLineId, Guid LineId, Guid ProductId,
    string ExpectedProductVersion, Guid UnitId, string ItemType, string LinePurpose, string VatTaxCode,
    Guid? ServiceTypeId = null, string? ExpectedServiceTypeVersion = null,
    Guid? ExpenseTypeId = null, string? ExpectedExpenseTypeVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ExpectedItemTypeVersion = null);
public sealed record PurchaseInvoiceImportInstallmentV1(Guid Id, Guid OpenItemId, int Sequence, DateOnly DueOn,
    string Amount, string? FunctionalAmount);
public sealed record PurchaseInvoiceImportAdmissionRequestV1(PurchaseInvoiceImportPreviewRequestV1 Source,
    string ExpectedInvoiceVersion, Guid SupplierPartyId, Guid CompanyAccountId,
    string ExpectedPartyVersion, string ExpectedAccountVersion, Guid CurrencyId,
    IReadOnlyList<PurchaseInvoiceImportLineMappingV1> Lines,
    IReadOnlyList<PurchaseInvoiceImportInstallmentV1> Installments,
    // ALS-D125 (WP15): the actor's reason to record despite a duplicate warning; required only when the rule matches.
    // Left out of the request hash while null so earlier attempts replay unchanged.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DuplicateReason = null,
    // B3: optional human-carried frozen draft; absent preserves every historical replay hash.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceImportDraftV1? Draft = null);

public sealed record PurchaseInvoiceImportDraftV1(Guid AnswerId, string DraftJson);

/// <summary>The host verifies the AI owner's immutable receipt against the already verified native document preview.
/// The Purchasing owner alone stores the returned evidence with its invoice snapshot.</summary>
public interface IPurchaseInvoiceImportDraftProofV1
{
    Task<GoymenERP.Modules.Purchasing.Domain.Invoices.PurchaseInvoiceDraftEvidence> ReadAsync(Guid companyId,
        string actorId, PurchaseInvoiceImportPreviewV1 source, PurchaseInvoiceImportDraftV1 draft,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken token = default);
    Task RequireStillAuthorizedAsync(Guid companyId, string actorId,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken token = default);
}

/// <summary>Records immutable, owner-validated source facts. Matching, variance approval, finalization and Finance remain separate commands.</summary>
public interface IPurchaseInvoiceImportAdmissionV1
{
    Task<PurchaseIncomingInvoiceOperationResultV1> RecordAsync(Guid importId,
        PurchaseInvoiceImportAdmissionRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken token = default);
}
