namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// YOL-D259: the two problem codes of Finance's opening cut-off guard. Every Finance save that writes
/// a dated money fact (an open item, an allocation, a money event, an instrument step, a card or FX step…) is judged
/// against the company's approved opening cut-off date inside its own transaction; a fact dated on or before it belongs to
/// Mikro's books and enters the ERP only through the two-person opening batches.
/// </summary>
public static class FinanceOpeningCutoffGuardCodesV1
{
    /// <summary>422: the row's date is on or before the opening cut-off (the problem's field names the date).</summary>
    public const string RecordBeforeOpeningCutoff = "finance_record_before_opening_cutoff";

    /// <summary>503: the cut-off or the opening release gate could not be read; a retry may pass.</summary>
    public const string OpeningCutoffUnavailable = "finance_opening_cutoff_unavailable";
}
