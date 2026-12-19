namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// K-05 / AG-113 (Sinan, 19 December 2026): "only the original dekont, once, when its preparer successfully sent the record
/// to approval". Finance publishes this fact through its committed outbox in the SAME save as the submitting command, so
/// a refused, rolled-back or replayed command publishes nothing. It names the record and its original bank-receipt document
/// in the vault — never an amount, an IBAN or a party. It is not a money movement and not a print instruction; the print
/// module decides what to do with it. Published only while <see cref="FinanceReceiptAutoPrintOptionsV1.Enabled"/> is on.
/// </summary>
public static class FinanceReceiptDocumentEventsV1
{
    public const string SourceName = "finance.outbox.v1";
    public const string SubmittedForApproval = "finance.receipt-document.submitted-for-approval.v1";
    public const int SchemaVersion = 1;

    /// <summary>
    /// The record kinds whose submission carries a dekont today: the manual bank payment, whose draft (the preparer's own
    /// command; the approver must be another person) names its bank-slip document. OPEN-PRINT-03 / NEEDS-SINAN: whether
    /// other record kinds (expense payment, bank receipt) join, and at which of their commands.
    /// </summary>
    public const string ManualBankPaymentSourceKind = "finance.manual-bank-payment";
}

/// <summary>The event payload. <c>DocumentVersion</c> is the vault's opaque version that the record names.</summary>
public sealed record FinanceReceiptDocumentSubmittedV1(
    Guid EventId,
    Guid CompanyId,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    Guid DocumentId,
    string DocumentVersion,
    string SubmittedBy,
    DateTimeOffset SubmittedAtUtc);

/// <summary>
/// The switch (K-05 "bayrak/ayar arkasında gelir; kapatmak yeterli"). Off (or not registered) → nothing is published and
/// no print job can be created. Turning it off later stops new jobs; nothing already recorded is deleted.
/// </summary>
public sealed record FinanceReceiptAutoPrintOptionsV1(bool Enabled)
{
    public const string EnabledKey = "Finance:ReceiptAutoPrint:Enabled";
}
