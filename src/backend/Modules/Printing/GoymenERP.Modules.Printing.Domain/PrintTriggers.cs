using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GoymenERP.Modules.Printing.Domain;

/// <summary>
/// The automatic triggers. K-05: only the original bank receipt (dekont), only when its preparer successfully sent the
/// record to approval. No other document kind or command has a trigger; adding one is a user decision.
/// </summary>
public static class PrintTriggers
{
    /// <summary>The original dekont of a finance record that its preparer sent to approval.</summary>
    public const string ReceiptSubmittedForApproval = "finance.receipt.submitted-for-approval";

    /// <summary>R8 (5): a person's reasoned first print of an original verified after the submission (never automatic).</summary>
    public const string ManualFirstPrint = "printing.document.manual-first-print";

    public static bool IsKnown(string? trigger) => string.Equals(trigger, ReceiptSubmittedForApproval, StringComparison.Ordinal);
}

/// <summary>
/// The idempotency identity of an automatic job: company + trigger + document. The source record and its version are
/// deliberately NOT part of it, so the same document is never printed twice automatically — not on an event redelivery,
/// not on a re-saved draft, not when the same file is linked to a second record (K-05 "aynı belge kendiliğinden iki kez
/// basılmaz"). A reprint has no trigger key; it is a separate, authorized act with a reason.
/// </summary>
public static class PrintTriggerKey
{
    public const int Length = 64;

    public static string For(Guid companyId, string trigger, Guid documentId)
    {
        if (companyId == Guid.Empty || documentId == Guid.Empty || !PrintTriggers.IsKnown(trigger))
        {
            throw new ArgumentException("A print trigger key needs a company, a known trigger and a document.");
        }

        var text = string.Create(CultureInfo.InvariantCulture,
            $"printing.trigger-key.v1|{companyId:N}|{trigger}|{documentId:N}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

/// <summary>The reprint reason (DEC-LBL-004 pattern: a reprint names why). Trimmed, NFC, 3…500 characters.</summary>
public static class PrintReprintReason
{
    public const int MinimumLength = 3;
    public const int MaximumLength = 500;

    public static string? Normalize(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var text = value.Normalize(NormalizationForm.FormC).Trim();
        if (text.Length is < MinimumLength or > MaximumLength || text.Any(char.IsControl))
        {
            return null;
        }

        return text;
    }
}

/// <summary>Stable failure codes shown on a failed job. The screen turns each into Turkish text.</summary>
public static class PrintFailureCodes
{
    public const string PrinterTargetMissing = "printer_target_missing";
    public const string PrinterUnavailable = "printer_unavailable";
    public const string PrinterRejected = "printer_rejected";
    public const string DispatchError = "dispatch_error";
    public const string ReportedNotPrinted = "reported_not_printed";

    /// <summary>R8 (4): the submission the job belonged to is no longer current (draft or document changed).</summary>
    public const string SubmissionSuperseded = "submission_superseded";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        PrinterTargetMissing, PrinterUnavailable, PrinterRejected, DispatchError, ReportedNotPrinted, SubmissionSuperseded,
    };
}
