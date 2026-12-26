using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// kural + YOL-D152 (ASSUMPTION-GECDEVIR-1): the late opening transfer's last day. <c>GET …/finance-opening-late-transfer-last-day</c>
/// reads the day in force (the decided 15 January 2027 as version "0" while nothing is recorded) and the history;
/// <c>POST …/finance-opening-late-transfer-last-day/versions</c> records a new version (K3 path: Idempotency-Key, expected
/// version, reason, audit). Both on the existing <see cref="SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage"/>.
/// </summary>
public static partial class SettingsCompanyPolicyEndpoints
{
    private static void MapFinanceOpeningLateTransferLastDay(RouteGroupBuilder group)
    {
        group.MapGet("/finance-opening-late-transfer-last-day", async (HttpContext context,
            ISettingsFinanceOpeningLateTransferAdministrationV1 service, CancellationToken cancellationToken) =>
                await ReadAsync(context, () => service.GetFinanceOpeningLateTransferLastDayAsync(cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage)
            .WithName("GetSettingsFinanceOpeningLateTransferLastDayV1").Produces<FinanceOpeningLateTransferLastDayViewV1>()
            .ProducesErpBadRequest(CompanyPolicyProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
        group.MapPost("/finance-opening-late-transfer-last-day/versions", async (RecordFinanceOpeningLateTransferLastDayRequestV1 request,
            ISettingsFinanceOpeningLateTransferAdministrationV1 service, ICurrentUser currentUser, ICompanyContext companyContext,
            ICorrelationContext correlation, HttpContext context, CancellationToken cancellationToken) =>
                await CommandAsync(context, currentUser, companyContext, correlation,
                    metadata => service.RecordFinanceOpeningLateTransferLastDayAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage)
            .WithName("RecordSettingsFinanceOpeningLateTransferLastDayV1").WithIdempotencyContract(204, 409)
            .Accepts<RecordFinanceOpeningLateTransferLastDayRequestV1>("application/json").Produces(204)
            .ProducesErpBadRequest(CommandBadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CompanyPolicyProblemCodesV1.IdempotencyConflict, CompanyPolicyProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
    }
}
