using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-08 / M3 (YOL-D64; #1189 7871442056, 7884088731): the per-group switches (Party, Bank, Cash, Stock) and the
/// automatic-stop setting under <see cref="SettingsTransitionPermissionsV1.StopManage"/> (registered, granted to no role).
/// The routes are under Settings, which the write guard never refuses, so a stopped group can always be restarted.
/// <list type="bullet">
/// <item><c>GET /transition-control</c> — every group's state and history (who, when, why) and the automatic-stop setting.</item>
/// <item><c>POST /transition-control/groups/{group}/versions</c> — stop (<c>active: false</c>) or restart (<c>active:
/// true</c>) one group; an unknown group is 400.</item>
/// <item><c>POST /transition-control/auto-stop/versions</c> — turn the automatic stop on or off (off until recorded).</item>
/// </list>
/// </summary>
public static partial class SettingsCompanyPolicyEndpoints
{
    private static void MapTransitionControl(RouteGroupBuilder group)
    {
        group.MapGet("/transition-control", async (HttpContext context, ISettingsTransitionControlAdministrationV1 service,
                CancellationToken cancellationToken) => await ReadAsync(context, () => service.GetTransitionControlAsync(cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsTransitionPermissionsV1.StopManage)
            .WithName("GetSettingsTransitionControlV1").Produces<TransitionControlViewV1>()
            .ProducesErpBadRequest(CompanyPolicyProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
        group.MapPost("/transition-control/groups/{transitionGroup}/versions", async (string transitionGroup,
                RecordTransitionGroupRequestV1 request, ISettingsTransitionControlAdministrationV1 service, ICurrentUser currentUser,
                ICompanyContext companyContext, ICorrelationContext correlation, HttpContext context,
                CancellationToken cancellationToken) =>
                await CommandAsync(context, currentUser, companyContext, correlation,
                    metadata => service.RecordTransitionGroupAsync(transitionGroup, request, metadata, cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsTransitionPermissionsV1.StopManage)
            .WithName("RecordSettingsTransitionGroupV1").WithIdempotencyContract(204, 409)
            .Accepts<RecordTransitionGroupRequestV1>("application/json").Produces(204)
            .ProducesErpBadRequest(CommandBadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CompanyPolicyProblemCodesV1.IdempotencyConflict, CompanyPolicyProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
        group.MapPost("/transition-control/auto-stop/versions", async (RecordTransitionAutoStopRequestV1 request,
                ISettingsTransitionControlAdministrationV1 service, ICurrentUser currentUser, ICompanyContext companyContext,
                ICorrelationContext correlation, HttpContext context, CancellationToken cancellationToken) =>
                await CommandAsync(context, currentUser, companyContext, correlation,
                    metadata => service.RecordTransitionAutoStopAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsTransitionPermissionsV1.StopManage)
            .WithName("RecordSettingsTransitionAutoStopV1").WithIdempotencyContract(204, 409)
            .Accepts<RecordTransitionAutoStopRequestV1>("application/json").Produces(204)
            .ProducesErpBadRequest(CommandBadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CompanyPolicyProblemCodesV1.IdempotencyConflict, CompanyPolicyProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
    }
}
