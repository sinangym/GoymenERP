namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>What a new opening cut-off day meets in Finance.</summary>
public enum FinanceOpeningCutoffChangeOutcomeV1
{
    Allowed = 1,

    /// <summary>409: other dated Finance records lie on or before the new day; they would fall inside the opening.</summary>
    DatedRecords = 2,

    /// <summary>409: openings were already approved as of the cut-off in force; another day would leave them on the old one.</summary>
    ApprovedOpenings = 3,

    /// <summary>Admitted invoices depend on the cut-off in force. The caller answers with its own existing code.</summary>
    AdmittedInvoices = 4,

    /// <summary>503: Finance could not be read. Never an approval.</summary>
    Unavailable = 5,
}

/// <summary>
/// <paramref name="Count"/> how many records, openings or invoices stand in the way; <paramref name="EarliestOn"/> /
/// <paramref name="LatestOn"/> their days when known (never for openings; null when no such record kept its date).
/// </summary>
public sealed record FinanceOpeningCutoffChangeDecisionV1(FinanceOpeningCutoffChangeOutcomeV1 Outcome, string? Code, int Count,
    DateOnly? EarliestOn, DateOnly? LatestOn);

/// <summary>
/// YOL-D259: whether the company's opening cut-off may be put on a day, on the first approval as on a later change. The
/// owner of the setting calls it AFTER taking the cut-off lock Exclusive (<see cref="FinanceOpeningCutoffLockV1"/>) and
/// BEFORE its save, with <see cref="IFinanceOpeningCutoffDependentAcceptanceReadPortV1"/> read for that same day in between.
/// </summary>
public static class FinanceOpeningCutoffChangeRulesV1
{
    public const string DatedRecordsCode = "finance_opening_cutoff_change_dated_records";
    public const string ApprovedOpeningsCode = "finance_opening_cutoff_change_approved_openings";

    /// <param name="inForce">The approved cut-off day in force; null on the first approval.</param>
    /// <param name="newCutoff">The day about to be put in force.</param>
    /// <param name="read">Finance's answer for <paramref name="newCutoff"/>; null counts as not read.</param>
    public static FinanceOpeningCutoffChangeDecisionV1 Judge(DateOnly? inForce, DateOnly newCutoff,
        FinanceCutoffDependentAcceptancesV1? read)
    {
        // The same day moves nothing, so another field of the setting can still be approved.
        if (inForce == newCutoff) return new(FinanceOpeningCutoffChangeOutcomeV1.Allowed, null, 0, null, null);
        if (read is not { Known: true })
            return new(FinanceOpeningCutoffChangeOutcomeV1.Unavailable, FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, 0, null, null);
        if (read.Count > 0)
            return new(FinanceOpeningCutoffChangeOutcomeV1.AdmittedInvoices, null, read.Count, read.EarliestDocumentDate, read.LatestDocumentDate);
        if (read.DatedRecords > 0)
            return new(FinanceOpeningCutoffChangeOutcomeV1.DatedRecords, DatedRecordsCode, read.DatedRecords, read.EarliestRecordOn, read.LatestRecordOn);
        if (read.ApprovedOpenings > 0)
            return new(FinanceOpeningCutoffChangeOutcomeV1.ApprovedOpenings, ApprovedOpeningsCode, read.ApprovedOpenings, null, null);
        return new(FinanceOpeningCutoffChangeOutcomeV1.Allowed, null, 0, null, null);
    }
}
