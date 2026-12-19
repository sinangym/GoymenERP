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
    /// The record kind whose candidate trigger point is written (the manual bank payment). OPEN-PRINT-03 / NEEDS-SINAN:
    /// which command of the bank payment, the expense payment and the bank receipt counts as "sent to approval".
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
/// The command that counts as "the preparer successfully sent the record to approval" (K-05). NOT DECIDED
/// (OPEN-PRINT-03, NEEDS-SINAN): for the bank payment, the expense payment and the bank receipt it is not yet chosen which
/// command is the submission. <see cref="None"/> is the default and publishes nothing.
/// <see cref="ManualBankPaymentDraftDocumentNamed"/> is a candidate that is written and tested but NOT SELECTED: the
/// coordinator noted (19 December 2026) that a draft save naming a dekont is not the decision's "sent to approval".
/// </summary>
public enum FinanceReceiptAutoPrintTriggerV1
{
    None = 0,

    /// <summary>Candidate, not selected: the bank payment draft save that names a new dekont.</summary>
    ManualBankPaymentDraftDocumentNamed = 1,
}

/// <summary>
/// The switch (K-05 "bayrak/ayar arkasında gelir; kapatmak yeterli"). Off, not registered, or no trigger point chosen →
/// nothing is published and no print job can be created. Turning it off later stops new jobs; nothing recorded is deleted.
/// </summary>
public sealed record FinanceReceiptAutoPrintOptionsV1(
    bool Enabled,
    FinanceReceiptAutoPrintTriggerV1 Trigger = FinanceReceiptAutoPrintTriggerV1.None)
{
    public const string EnabledKey = "Finance:ReceiptAutoPrint:Enabled";
    public const string TriggerKey = "Finance:ReceiptAutoPrint:Trigger";

    public bool Publishes(FinanceReceiptAutoPrintTriggerV1 point) =>
        Enabled && point != FinanceReceiptAutoPrintTriggerV1.None && Trigger == point;
}
