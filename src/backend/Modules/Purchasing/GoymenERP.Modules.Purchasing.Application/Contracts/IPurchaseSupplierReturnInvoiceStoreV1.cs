using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>AG-080: the commands of the supplier return invoice.</summary>
public static class PurchaseSupplierReturnInvoiceCommandsV1
{
    public const string Create = "purchasing.supplier-return-invoice.create.v1";
    public const string Price = "purchasing.supplier-return-invoice.price.v1";
    public const string Approve = "purchasing.supplier-return-invoice.approve.v1";
    public const string RecordDifference = "purchasing.supplier-return-invoice.record-difference.v1";
    public const string Finalize = "purchasing.supplier-return-invoice.finalize.v1";
    public const string AcknowledgeFinance = "purchasing.supplier-return-invoice.acknowledge-finance.v1";
    public const string RefuseInstallments = "purchasing.supplier-return-invoice.refuse-installments.v1";
    public const string ChooseInstallments = "purchasing.supplier-return-invoice.choose-installments.v1";
    public const string Cancel = "purchasing.supplier-return-invoice.cancel.v1";

    public static bool IsKnown(string? command) => command is Create or Price or Approve or RecordDifference or Finalize or AcknowledgeFinance
        or RefuseInstallments or ChooseInstallments or Cancel;
}

/// <summary>The share of one recorded physical return to bill. Order, order line and stock movement are read from the return itself.
/// <see cref="QuantityReason"/> goes with a quantity the return did not record, and only with that.</summary>
public sealed record PurchaseSupplierReturnInvoiceShareRequestV1(Guid SupplierReturnId, Guid SupplierReturnLineId, decimal Quantity, decimal QuantityKg,
    string? QuantityReason = null);

public sealed record PurchaseSupplierReturnInvoiceLineRequestV1(Guid LineId, int LineNo, Guid OriginalInvoiceLineId,
    IReadOnlyList<PurchaseSupplierReturnInvoiceShareRequestV1> Shares);

/// <summary>Exactly one of <see cref="Invoice"/> and <see cref="Refusal"/> is set; a replay answers with the first result.</summary>
public sealed record PurchaseSupplierReturnInvoiceWriteResultV1(PurchaseSupplierReturnInvoiceSnapshot? Invoice, PurchasingTerminalRefusal? Refusal,
    bool IsReplay, string OriginalCorrelationId);

/// <summary>
/// The supplier return invoices of the server-resolved company. Every write owns its transaction: the document, its return shares,
/// the attempt, the audit event and (at finalisation) the one outbox event commit together or not at all.
/// </summary>
public interface IPurchaseSupplierReturnInvoiceStoreV1
{
    Task<PurchaseSupplierReturnInvoiceSnapshot?> FindAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default);

    /// <summary>One page, newest first, plus one more row when a next page exists.</summary>
    Task<IReadOnlyList<PurchaseSupplierReturnInvoiceSnapshot>> ListAsync(Guid? originalInvoiceId, PurchaseSupplierReturnInvoiceStatus? status,
        RecordVisibilityV1 visibility, int skip, int take, CancellationToken cancellationToken = default);

    /// <summary>The returned goods this invoice billed and no living document covers; null when the invoice does not exist.</summary>
    Task<IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1>?> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default);

    /// <summary>ALS-D157: the company's returned goods whose invoice is still to come, oldest first; a return is seen with its order.</summary>
    Task<IReadOnlyList<PurchaseSupplierReturnAwaitingInvoiceV1>> AwaitingAsync(RecordVisibilityV1 visibility, int skip, int take, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    Task<PurchaseSupplierReturnInvoiceWriteResultV1?> FindAttemptAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken = default);

    /// <summary>Opens and prices a draft; the shares are proven against the recorded returns and the original invoice under the order lines' locks.</summary>
    Task<PurchaseSupplierReturnInvoiceWriteResultV1> CreateAsync(Guid returnInvoiceId, Guid originalInvoiceId,
        IReadOnlyList<PurchaseSupplierReturnInvoiceLineRequestV1> lines, PurchasingWriteEnvelope envelope, string requestHash,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);

    /// <summary>Calculates a draft again against the documents approved meanwhile; null when it does not exist for this company.</summary>
    Task<PurchaseSupplierReturnInvoiceWriteResultV1?> RepriceAsync(Guid returnInvoiceId, long expectedVersion, PurchasingWriteEnvelope envelope,
        string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);

    /// <summary>One domain step on the stored document, except creating and pricing. Approval and finalisation first prove, under the
    /// order lines' locks, that the stored amounts are still the calculator's; null when it does not exist for this company.</summary>
    Task<PurchaseSupplierReturnInvoiceWriteResultV1?> MutateAsync(Guid returnInvoiceId, string command, PurchasingWriteEnvelope envelope,
        string requestHash, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> mutate, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default);

    Task<PurchaseSupplierReturnInvoiceWriteResultV1> RecordRefusalAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
        PurchasingTerminalRefusal refusal, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);
}
