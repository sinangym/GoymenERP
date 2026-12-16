using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// H-3 (FNS-D204: "günlük kasa raporu"): the daily cash and bank report of the context company for one business date. It
/// wraps the authorized report read (<see cref="IFinanceDailyTreasuryReportReadV1"/>), which measures the existing
/// <c>finance.treasury-balance.read</c> (the H-2 name; no new name, no grant) and reads the same internal treasury ledger.
/// The optional <c>businessDate</c> is the exact ISO <c>yyyy-MM-dd</c> text, once; absent, the server's Europe/Istanbul
/// business day is reported and named in the answer. A malformed date is a code-less 400; a day with more movements than
/// one answer carries is a coded 422; denied is 403; a ledger any account cannot tell is 503 — never a zero. Cari's
/// current presentation of each movement's party is added by the central <see cref="FinancePartyDisplayHost"/>.
/// </summary>
public static partial class FinanceEndpoints
{
    public const string DailyTreasuryReportPath = "/api/v1/finance/daily-treasury-report";

    private static void MapDailyTreasuryReportEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(DailyTreasuryReportPath, async (
                [FromQuery] DateOnly? businessDate,
                HttpContext httpContext,
                IFinanceDailyTreasuryReportReadV1 reports,
                FinancePartyDisplayHost partyDisplays,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                // The binder accepts lenient date forms; only the exact ISO text, given once, reaches the reader.
                if (httpContext.Request.Query.TryGetValue("businessDate", out var rawBusinessDate)
                    && (rawBusinessDate.Count != 1 || !FinanceIsoDate.TryParse(rawBusinessDate[0], out var isoBusinessDate)
                        || isoBusinessDate != businessDate))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var context = Context(companyContext, currentUser, correlation);
                var result = await reports.ReadAuthorizedAsync(context, businessDate, cancellationToken);
                switch (result.Outcome)
                {
                    case FinanceDailyTreasuryReportOutcomeV1.Found when result.Report is { } report:
                        // UX-04: Cari's presentation of each movement's party; null where Cari does not answer it.
                        var displays = await partyDisplays.ReadAsync(context.CompanyId, context.ActorId,
                            report.Accounts.SelectMany(account => account.Movements)
                                .Where(movement => movement.PartyId is not null)
                                .Select(movement => movement.PartyId!.Value),
                            cancellationToken);
                        return Results.Json(report with
                        {
                            Accounts = [.. report.Accounts.Select(account => account with
                            {
                                Movements = [.. account.Movements.Select(movement => movement with
                                {
                                    PartyDisplay = movement.PartyId is { } partyId ? displays.GetValueOrDefault(partyId) : null,
                                })],
                            })],
                        }, ContractJson);
                    case FinanceDailyTreasuryReportOutcomeV1.Invalid:
                        return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                    case FinanceDailyTreasuryReportOutcomeV1.TooManyMovements:
                        return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                            extensions: new Dictionary<string, object?>
                            {
                                ["code"] = FinanceDailyTreasuryReportRules.TooManyMovementsCode,
                            });
                    case FinanceDailyTreasuryReportOutcomeV1.Denied:
                        return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
                    case FinanceDailyTreasuryReportOutcomeV1.Unavailable:
                        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                    default:
                        throw new InvalidOperationException("Daily treasury report read returned an invalid outcome/report combination.");
                }
            })
            .WithName("GetFinanceDailyTreasuryReportV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceDailyTreasuryReportV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(FinanceDailyTreasuryReportRules.TooManyMovementsCode)
            .ProducesErpServiceUnavailable();
    }
}
