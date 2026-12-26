using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// FNS-D276: an endorsed cheque / note counts for the customer only when the endorsee's
// collection is VERIFIED WITH A DOCUMENT matched to that instrument; delivery, endorsement or the due date alone give no
// right. The SettleEndorsement step (single and bulk) therefore carries one evidence block, and the same document (company,
// kind and normalized reference) never verifies a second instrument. An EndorsementSettled instrument without evidence (an
// opening or one settled before this slice) counts as NOT verified — nothing is backfilled or guessed.
//
// RevokeEndorsementSettlement (EndorsementSettled → Bounced / Protested) is the confirmation's withdrawal: the endorsed
// instrument came back unpaid after all. It is the endorsed dishonour's PARTY step (the receivable and the endorsee's debt
// re-open, the endorsement's purpose and advance part ride it) but, unlike the dishonour of an Endorsed instrument, it
// reverses NOTHING already used: the unused right disappears and one Finance review row (used / unused, reason, actor) is
// written in the same save. There is no "Finance enters a manual collection" path for an endorsed instrument.

/// <summary>FNS-D276: the closed list of documents that verify an endorsee's collection.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerInstrumentSettlementEvidenceKind>))]
public enum CustomerInstrumentSettlementEvidenceKind
{
    /// <summary>The endorsee supplier's written confirmation that it collected the instrument.</summary>
    EndorseeWrittenConfirmation = 1,

    /// <summary>A bank statement line showing the instrument's collection.</summary>
    BankStatementLine = 2,

    /// <summary>Another document; its description is required.</summary>
    Other = 3,
}

/// <summary>
/// FNS-D276: the document that verifies the endorsee's collection of one instrument. <paramref name="Reference"/> is the
/// document's own reference (stored trimmed); <paramref name="DocumentOn"/> is on or after the endorsement date and on or
/// before the settlement date; <paramref name="Description"/> is required for <see cref="CustomerInstrumentSettlementEvidenceKind.Other"/>.
/// No attachment: Finance has no object-storage attachment pattern yet (README "Açık sorular").
/// </summary>
public sealed record CustomerInstrumentSettlementEvidence(
    CustomerInstrumentSettlementEvidenceKind Kind,
    string Reference,
    DateOnly DocumentOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

/// <summary>FNS-D276: the evidence rules (pure; no owner, clock or database).</summary>
public static class CustomerInstrumentSettlementEvidenceRules
{
    public const int ReferenceMaximumLength = 128;
    public const int DescriptionMaximumLength = 500;

    /// <summary>The normalized key (kind prefix + reference) the reuse index holds; kind "3:" plus 128 characters fits.</summary>
    public const int ReferenceKeyMaximumLength = 140;

    /// <summary>SettleEndorsement without its evidence block (single or bulk item).</summary>
    public const string Required = "instrument_settlement_evidence_required";

    /// <summary>Evidence on any other step than SettleEndorsement.</summary>
    public const string NotApplicable = "instrument_settlement_evidence_not_applicable";

    public const string KindInvalid = "instrument_settlement_evidence_kind_invalid";
    public const string ReferenceRequired = "instrument_settlement_evidence_reference_required";
    public const string ReferenceTooLong = "instrument_settlement_evidence_reference_too_long";
    public const string DescriptionRequired = "instrument_settlement_evidence_description_required";
    public const string DescriptionTooLong = "instrument_settlement_evidence_description_too_long";

    /// <summary>The document is dated after the settlement date.</summary>
    public const string DocumentAfterSettlement = "instrument_settlement_evidence_after_settlement";

    /// <summary>The document is dated before the endorsement date.</summary>
    public const string DocumentBeforeEndorsement = "instrument_settlement_evidence_before_endorsement";

    /// <summary>The same document already verifies another instrument's settlement (409).</summary>
    public const string Reused = "endorsement_evidence_reused";

    /// <summary>RevokeEndorsementSettlement without its reason (the note).</summary>
    public const string RevokeReasonRequired = "instrument_settlement_revoke_reason_required";

    /// <summary>
    /// The evidence's own shape and dates. <paramref name="endorsedOn"/> is the date the instrument became Endorsed and
    /// <paramref name="settledOn"/> the settlement's business date. A missing block is <see cref="Required"/>.
    /// </summary>
    public static IReadOnlyList<ValidationIssue> Validate(CustomerInstrumentSettlementEvidence? evidence,
        DateOnly endorsedOn, DateOnly settledOn)
    {
        if (evidence is null)
        {
            return [new ValidationIssue("evidence", Required)];
        }

        var issues = new List<ValidationIssue>();
        if (!Enum.IsDefined(evidence.Kind))
        {
            issues.Add(new ValidationIssue("evidence.kind", KindInvalid));
        }

        var reference = evidence.Reference?.Trim() ?? string.Empty;
        if (reference.Length == 0)
        {
            issues.Add(new ValidationIssue("evidence.reference", ReferenceRequired));
        }
        else if (reference.Length > ReferenceMaximumLength)
        {
            issues.Add(new ValidationIssue("evidence.reference", ReferenceTooLong));
        }

        var description = evidence.Description?.Trim();
        if (evidence.Kind == CustomerInstrumentSettlementEvidenceKind.Other && string.IsNullOrEmpty(description))
        {
            issues.Add(new ValidationIssue("evidence.description", DescriptionRequired));
        }
        else if (description is { Length: > DescriptionMaximumLength })
        {
            issues.Add(new ValidationIssue("evidence.description", DescriptionTooLong));
        }

        if (evidence.DocumentOn > settledOn)
        {
            issues.Add(new ValidationIssue("evidence.documentOn", DocumentAfterSettlement));
        }
        else if (evidence.DocumentOn < endorsedOn)
        {
            issues.Add(new ValidationIssue("evidence.documentOn", DocumentBeforeEndorsement));
        }

        return issues;
    }

    /// <summary>The reference as stored: trimmed.</summary>
    public static string StoredReference(string reference) => reference.Trim();

    /// <summary>The description as stored: trimmed, null when empty.</summary>
    public static string? StoredDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    /// <summary>
    /// The reuse key: the kind's number, a colon and the reference trimmed, every whitespace run as one space and
    /// upper-cased invariantly (ı and İ as I) — so "dk-12 / 2026" and "DK-12  /  2026" of the same kind are one document.
    /// </summary>
    public static string ReferenceKey(CustomerInstrumentSettlementEvidenceKind kind, string reference)
    {
        var builder = new StringBuilder(((int)kind).ToString(CultureInfo.InvariantCulture)).Append(':');
        var space = false;
        foreach (var character in reference.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                space = true;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            // Turkish dotless / dotted i fold to I as well, so "yazı" and "YAZI" are one document.
            builder.Append(character is 'ı' or 'İ' ? 'I' : char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}

/// <summary>FNS-D276: a Finance review opened by a revoked endorsement settlement. Only Open in this slice.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerInstrumentSettlementReviewStatus>))]
public enum CustomerInstrumentSettlementReviewStatus
{
    Open = 1,
}

/// <summary>
/// FNS-D276: one revoked endorsement settlement waiting for Finance. <see cref="UsedAmount"/> is what of the right was
/// already used (allocated to invoices; not reversed, not deleted), <see cref="UnusedAmount"/> the right that disappeared.
/// Both in the instrument's currency, shown only with <c>ReadCustomerInstrumentAmount</c>.
/// </summary>
public sealed record CustomerInstrumentSettlementReviewView(
    Guid Id,
    Guid CompanyId,
    Guid InstrumentId,
    CustomerInstrumentKind Kind,
    string SerialNumber,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    AmountView FaceAmount,
    AmountView UsedAmount,
    AmountView UnusedAmount,
    string Reason,
    DateOnly RevokedOn,
    CustomerInstrumentSettlementReviewStatus Status,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc);

/// <summary>The open reviews, newest first, in a bounded window (<paramref name="WindowFull"/>: more may exist).</summary>
public sealed record CustomerInstrumentSettlementReviewPage(
    Guid CompanyId,
    IReadOnlyList<CustomerInstrumentSettlementReviewView> Items,
    bool WindowFull);

/// <summary>FNS-D276: the revoked-settlement review list (read-only, <c>ReadCustomerInstruments</c>).</summary>
public interface ICustomerInstrumentSettlementReviewService
{
    /// <summary>The bounded window of the list.</summary>
    const int Window = 200;

    Task<ReadResult<CustomerInstrumentSettlementReviewPage>> ListAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken);
}
