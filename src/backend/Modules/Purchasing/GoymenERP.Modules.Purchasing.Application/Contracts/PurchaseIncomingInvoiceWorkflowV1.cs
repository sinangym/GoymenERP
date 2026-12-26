using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public sealed record PurchaseIncomingInvoiceVersionRequestV1(string ExpectedVersion);
public sealed record PurchaseIncomingInvoiceVarianceApprovalRequestV1(string ExpectedVersion, string Reason);

/// <summary><see cref="GoodsAcceptanceId"/>: the receipt the invoice bills, as the closing person reads it from the document. The return must be of that receipt.</summary>
public sealed record PurchaseInvoiceReturnSelectionV1(Guid PurchaseOrderId, Guid GoodsAcceptanceId, Guid SupplierReturnId);
/// <summary>ALS-D157: the recorded returns that explain why nothing (or only a part) of this invoice is owed. <see cref="PreviousInvoiceId"/>:
/// the invoice that waits for a corrected one, when this one is its correction and is wrong again.</summary>
public sealed record PurchaseIncomingInvoiceCloseRequestV1(string ExpectedVersion, string Reason, IReadOnlyList<PurchaseInvoiceReturnSelectionV1> Returns,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? PreviousInvoiceId = null);

/// <summary>
/// Owner result, projected to exact string money/quantity fields by the HTTP boundary. <see cref="FinanceReason"/>: Finance's own code
/// for a refusal or for why it cannot decide yet, only while <see cref="FinanceOutcome"/> is refused or unavailable; it is not stored,
/// a retry asks again.
/// </summary>
public sealed record PurchaseIncomingInvoiceOperationResultV1(PurchaseIncomingInvoiceSnapshot Invoice,
    bool IsReplay, string OriginalCorrelationId, string? FinanceOutcome = null, string? FinanceReason = null);

public interface IPurchaseIncomingInvoiceWorkflowV1
{
    Task<PurchaseIncomingInvoiceSnapshot> ReadAsync(Guid invoiceId, CancellationToken cancellationToken = default);
    Task<PurchaseIncomingInvoiceOperationResultV1> MatchAsync(Guid invoiceId,
        PurchaseIncomingInvoiceMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadUnorderedMatchOptionsAsync(Guid invoiceId, string expectedVersion,
        int pageIndex = 0, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseUnorderedServiceInvoiceMatchOptionsV1> ReadUnorderedServiceMatchOptionsAsync(Guid invoiceId, string expectedVersion,
        int pageIndex = 0, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedServicesAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedMixedAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> ApproveVarianceAsync(Guid invoiceId,
        PurchaseIncomingInvoiceVarianceApprovalRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    /// <summary>ALS-D157, ALS-D168: an unmatched invoice that bills returned goods makes no debt. It closes when all of them went back, and
    /// waits for a corrected one when a part stayed.</summary>
    Task<PurchaseIncomingInvoiceOperationResultV1> CloseAsync(Guid invoiceId,
        PurchaseIncomingInvoiceCloseRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    /// <summary>ALS-D168: what a waiting invoice waits for, the link of the corrected document, and the check that ends the old one.</summary>
    Task<PurchaseInvoiceCorrectionViewV1> ReadCorrectionAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> LinkCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionLinkRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> SettleCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionSettlementRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    /// <summary>ALS-D162: which piece shares of the invoice still wait for a weight, with their history.</summary>
    Task<PurchaseInvoicePendingWeightsV1> ReadPendingWeightsAsync(CancellationToken cancellationToken = default);
    Task<PurchaseInvoiceWeightSharesViewV1> ReadWeightSharesAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseInvoiceWeightShareCommandResponseV1> AnswerWeightAsync(Guid invoiceId, PurchaseInvoiceWeightAnswerRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideWeightAsync(Guid invoiceId, PurchaseInvoiceWeightDecisionRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseIncomingInvoiceOperationResultV1> FinalizeAsync(Guid invoiceId,
        PurchaseIncomingInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<PurchaseIncomingInvoiceOperationResultV1> RetryFinanceAsync(Guid invoiceId,
        PurchaseIncomingInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public interface IPurchaseIncomingInvoiceDiagnosticsV1
{
    void FinanceHandoffFailed(Guid companyId, Guid invoiceId, string phase, Exception exception);
}
