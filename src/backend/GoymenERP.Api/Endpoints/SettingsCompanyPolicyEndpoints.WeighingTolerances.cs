using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

public static partial class SettingsCompanyPolicyEndpoints
{
    /// <summary>SAT-D344, SAT-D531, DEC-STK-009: the scale-weight percents of a sales shipment.</summary>
    private static void MapWeighingTolerances(RouteGroupBuilder group)
    {
        group.MapGet("/weighing-tolerances", async (HttpContext context, ISettingsWeighingToleranceAdministrationV1 service,
            CancellationToken cancellationToken) => await ReadAsync(context, () => service.GetWeighingTolerancesAsync(cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage)
            .WithName("GetSettingsWeighingTolerancesV1").Produces<WeighingTolerancesViewV1>()
            .ProducesErpBadRequest(CompanyPolicyProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
        group.MapPost("/weighing-tolerances/{name}/versions", async (string name, RecordWeighingToleranceRequestV1 request,
            ISettingsWeighingToleranceAdministrationV1 service, ICurrentUser currentUser, ICompanyContext companyContext,
            ICorrelationContext correlation, HttpContext context, CancellationToken cancellationToken) =>
                await CommandAsync(context, currentUser, companyContext, correlation,
                    metadata => service.RecordWeighingToleranceAsync(name, request, metadata, cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage)
            .WithName("RecordSettingsWeighingToleranceV1").WithIdempotencyContract(204, 409, 422)
            .Accepts<RecordWeighingToleranceRequestV1>("application/json").Produces(204)
            .ProducesErpBadRequest(CommandBadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CompanyPolicyProblemCodesV1.IdempotencyConflict, CompanyPolicyProblemCodesV1.VersionConflict)
            .ProducesErpUnprocessableEntity(CompanyPolicyProblemCodesV1.WeighingBandsNotRising)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
    }
}
