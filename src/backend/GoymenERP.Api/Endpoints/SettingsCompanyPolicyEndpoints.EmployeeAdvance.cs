using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

/// <summary>İP-15 3b-1 (S28.2): the employee advance policy (currency, amount limit, open days), insert-only versions.</summary>
public static partial class SettingsCompanyPolicyEndpoints
{
    private static void MapEmployeeAdvancePolicy(RouteGroupBuilder group)
    {
        group.MapGet("/employee-advance", async (HttpContext context, ISettingsEmployeeAdvancePolicyAdministrationV1 service,
            CancellationToken cancellationToken) => await ReadAsync(context, () => service.GetEmployeeAdvancePolicyAsync(cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsEmployeeAdvancePolicyPermissionsV1.Manage)
            .WithName("GetSettingsEmployeeAdvancePolicyV1").Produces<EmployeeAdvancePolicyViewV1>()
            .ProducesErpBadRequest(CompanyPolicyProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
        group.MapPost("/employee-advance/versions", async (RecordEmployeeAdvancePolicyRequestV1 request,
            ISettingsEmployeeAdvancePolicyAdministrationV1 service, ICurrentUser currentUser, ICompanyContext companyContext,
            ICorrelationContext correlation, HttpContext context, CancellationToken cancellationToken) =>
                await CommandAsync(context, currentUser, companyContext, correlation,
                    metadata => service.RecordEmployeeAdvancePolicyAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext().RequireAuthorization(SettingsEmployeeAdvancePolicyPermissionsV1.Manage)
            .WithName("RecordSettingsEmployeeAdvancePolicyV1").WithIdempotencyContract(204, 409)
            .Accepts<RecordEmployeeAdvancePolicyRequestV1>("application/json").Produces(204)
            .ProducesErpBadRequest(CommandBadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CompanyPolicyProblemCodesV1.IdempotencyConflict, CompanyPolicyProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable(CompanyPolicyProblemCodesV1.ProviderUnavailable).ProducesErpAuthenticatedProblems();
    }
}
