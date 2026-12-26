using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>ALS-D44/D59/D62/D64: consumer-owned offer after Purchasing has committed FinancePending.
/// Finance owns the single payable; this contract neither writes Finance tables nor shares a transaction.</summary>
public sealed record PurchaseInvoiceFinanceInstallmentV1(Guid OpenItemId, Guid InstallmentId, int Sequence,
    DateOnly DueOn, string Amount, string? FunctionalAmount);

public sealed record PurchaseInvoiceFinanceAdmissionRequestV1(Guid CompanyId, string ActorId, string CorrelationId,
    string? CausationId, string IdempotencyKey, Guid AdmissionId, Guid InvoiceId, string FinalizedVersion,
    Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId, string? OfficialRate,
    IReadOnlyList<PurchaseInvoiceFinanceInstallmentV1> Installments,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? EconomicDate = null,
    // AG-043 (FNS-D144): the purchase orders whose goods or services this invoice bills. Finance proposes offsetting the advances
    // linked to them. An additional-cost (freight, customs) share is not listed: its order's advance was paid for the goods.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? PurchaseOrderIds = null,
    // ALS-D99 (3): every line bills an order or a recorded acceptance, so Finance also admits it for a supplier made passive since.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ClosesEarlierDocument = false,
    // YOL-D259: the supplier's own invoice number and its date, so that Finance finds a debt the opening balances already hold.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceDocumentNo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? DocumentDate = null);

public enum PurchaseInvoiceFinanceAdmissionOutcomeV1 { Admitted = 1, Refused = 2, KeyConflict = 3, Retry = 4, Unavailable = 5 }
public sealed record PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1 Outcome, string Reason)
{
    public static PurchaseInvoiceFinanceAdmissionAnswerV1 Unavailable { get; } =
        new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, "finance_admission_unavailable");
}

public interface IPurchaseInvoiceFinanceAdmissionPortV1
{
    Task<PurchaseInvoiceFinanceAdmissionAnswerV1> AdmitAsync(PurchaseInvoiceFinanceAdmissionRequestV1 request,
        CancellationToken cancellationToken = default);
}

/// <summary>Names only. Grant, role assignment and production activation remain human gates.</summary>
public static class PurchaseIncomingInvoicePermissionNamesV1
{
    public const string Read = "purchasing.invoices.read";
    public const string Import = "purchasing.invoices.import";
    public const string Match = "purchasing.invoices.match";
    public const string ApproveVariance = "purchasing.invoices.approve-variance";
    public const string Finalize = "purchasing.invoices.finalize";
}
