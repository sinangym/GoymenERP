namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// FNS-D264 C ("Gerekçe zorunludur"): the preparer's reason on a normal journal draft. Optional on the request; required when
/// the draft has no supporting document or will need the General Manager step (an always-General-Manager reason, or the amount
/// above the limit, known only at the manager's approval). A supporting document never replaces it. It is part of the draft's
/// immutable content (content hash), its audit and the views the manager and the General Manager read.
/// </summary>
public static class NormalJournalDraftReasonRulesV1
{
    /// <summary>Maximum length of the trimmed reason (column size; a technical size, not a business policy).</summary>
    public const int MaximumLength = 500;

    /// <summary>The problem field of a missing or malformed reason.</summary>
    public const string Field = "reason";

    /// <summary>The 400 code of a missing required reason.</summary>
    public const string Code = "reason_required";

    /// <summary>Trims the reason; blank is no reason (null). False = longer than <see cref="MaximumLength"/>.</summary>
    public static bool TryNormalize(string? raw, out string? reason)
    {
        reason = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        return reason is null || reason.Length <= MaximumLength;
    }
}
