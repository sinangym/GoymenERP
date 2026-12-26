using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: a Finance save the opening cut-off guard refused. Thrown from the save itself, before any row is written, so
/// the transaction rolls back whole; the API host turns it into a 422 (<see cref="FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff"/>,
/// the date's field) or a 503 (<see cref="FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable"/>). Nothing is recorded:
/// the same key is judged again on a retry.
/// </summary>
public sealed class FinanceOpeningCutoffViolationException : Exception
{
    private FinanceOpeningCutoffViolationException(bool unavailable, string code, string? field, string? row, string reason,
        bool cutoffNotConfigured = false)
        : base(reason)
    {
        IsUnavailable = unavailable;
        IsCutoffNotConfigured = cutoffNotConfigured;
        Code = code;
        Field = field;
        Row = row;
    }

    /// <summary>True for the 503 (retry may pass), false for the 422 (the date is on or before the cut-off).</summary>
    public bool IsUnavailable { get; }

    /// <summary>
    /// True for the 503 of a company whose cut-off is not set yet (K-117: fail-closed); the API says so to the user
    /// ("Kesim tarihi henüz onaylanmadı.") instead of the bare service-unavailable text.
    /// </summary>
    public bool IsCutoffNotConfigured { get; }

    public string Code { get; }

    /// <summary>The refused row's date field in camel case (<c>economicDate</c>, <c>occurredOn</c>…); null for a 503.</summary>
    public string? Field { get; }

    /// <summary>The refused row type, for the log only (never shown to the user).</summary>
    public string? Row { get; }

    internal static FinanceOpeningCutoffViolationException Before(string row, string property) =>
        new(false, FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, CamelCase(property), row,
            $"{row}.{property} is on or before the opening cut-off.");

    internal static FinanceOpeningCutoffViolationException Unavailable(string reason, string? row = null) =>
        new(true, FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, null, row, reason);

    internal static FinanceOpeningCutoffViolationException NotConfigured(string row) =>
        new(true, FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, null, row, "The opening cut-off is not configured.", true);

    private static string CamelCase(string property) =>
        property.Length == 0 ? property : char.ToLowerInvariant(property[0]) + property[1..];
}
