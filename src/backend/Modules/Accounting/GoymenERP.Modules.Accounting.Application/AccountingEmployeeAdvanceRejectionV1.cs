using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-078: Finance records an advance movement or the cash payment of a claim as version 1 and rejects it once as version 2. A rejected movement never reaches the
/// ledger from an open draft: the rejection closes that draft, and an original offered after its rejection makes none.
/// The reversal of an already posted voucher is not made here.
/// </summary>
public static class AccountingEmployeeAdvanceRejectionV1
{
    public const string ClosedReason = "Avans hareketi Finans'ta reddedildi; açık fiş taslağı kapatıldı.";
    public const string ClosedPaymentReason = "Masraf ödemesi Finans'ta reddedildi; açık fiş taslağı kapatıldı.";
    private const string RecordedVersion = "1";
    private const string RejectedVersion = "2";

    public static bool IsRejectable(string documentKind) =>
        documentKind is AccountingSourceDocumentKindsV1.EmployeeAdvance or AccountingSourceDocumentKindsV1.ExpenseClaimPayment;

    public static string ClosedReasonOf(string documentKind) =>
        documentKind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment ? ClosedPaymentReason : ClosedReason;

    /// <summary>The document of the movement this offer takes back; null when the offer is not such a rejection.</summary>
    public static Guid? OriginalOf(AccountingSourceDocumentAdmissionRequestV1 request) =>
        IsRejectable(request.DocumentKind) && request.Finance?.ReversesSourceId is { } movement
            ? AccountingFinanceMovementVoucherPlanV1.DocumentId(request.DocumentKind, movement, RecordedVersion) : null;

    /// <summary>The document a rejection of this recorded movement would have; null for every other offer.</summary>
    public static Guid? RejectionOf(AccountingSourceDocumentAdmissionRequestV1 request) =>
        IsRejectable(request.DocumentKind) && request.Finance is { ReversesSourceId: null }
            ? AccountingFinanceMovementVoucherPlanV1.DocumentId(request.DocumentKind, request.InvoiceId, RejectedVersion) : null;
}
