using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-08 / M3 (#1189 7871442056 item 2, 7884088731): the host seam between the M1 reconciliation report and the Settings
/// automatic stop. A report without a Difference line does nothing. A report with one hands the DIFFERENT groups (the lines'
/// sub-ledger kinds) and the owner's evidence to Settings, which records nothing while the automatic-stop setting is off
/// (the decided start), for a report not dated the company's business day, or for a reader without the stop name; otherwise
/// one "stopped" version as the system for each different group only. The report itself is unchanged; a Settings failure on a report with a difference answers a code-less 503 (the stop
/// cannot be ruled out, so the difference is not shown as if nothing followed from it).
/// </summary>
public static class TransitionReconciliationAutoStop
{
    public static async Task<IResult?> ObserveAsync(HttpContext httpContext,
        AccountingSubledgerReconciliationReportV1? report, CancellationToken cancellationToken)
    {
        if (report is null || report.Summary.DifferenceCount <= 0) return null;
        var different = report.Lines.Where(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Difference)
            .Select(line => line.SubledgerKind).Distinct(StringComparer.Ordinal).ToArray();
        var services = httpContext.RequestServices;
        var autoStop = services.GetService<ISettingsTransitionAutoStopV1>();
        var company = services.GetRequiredService<ICompanyContext>();
        var correlation = services.GetRequiredService<ICorrelationContext>();
        var user = services.GetRequiredService<ICurrentUser>();
        if (autoStop is null || !company.IsResolved || company.CompanyId != report.Receipt.CompanyId)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        try
        {
            await autoStop.OnReconciliationDifferenceAsync(
                new TransitionReconciliationDifferenceV1(report.Receipt.CompanyId, report.AsOf, different,
                    report.Receipt.SourceId, report.Receipt.SourceVersion),
                correlation.CorrelationId, user.UserId, cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is SettingsPrerequisiteException or ArgumentException)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
