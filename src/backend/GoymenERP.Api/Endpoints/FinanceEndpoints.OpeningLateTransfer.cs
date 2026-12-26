using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// kural + YOL-D152 + YOL-D264: what the opening batch screens show before a file is prepared or approved — whether a new
/// batch is a late ("ek") one (the opening journal is posted), the Settings last day and whether the opening journal's period
/// is open. The preparer's route names <see cref="ErpPermissions.FinanceOpeningBalancesPropose"/>, the approver's
/// <see cref="ErpPermissions.FinanceOpeningBalancesApprove"/>. A read; 401/403 code-less, 503 with its code.
/// </summary>
public static partial class FinanceEndpoints
{
    public static IEndpointRouteBuilder MapFinanceOpeningLateTransferEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapOpeningLateTransferRead(endpoints, FinanceOpeningLateTransferHttpV1.Path, "GetFinanceOpeningLateTransferV1",
            ErpPermissions.FinanceOpeningBalancesPropose, forDecision: false);
        MapOpeningLateTransferRead(endpoints, FinanceOpeningLateTransferHttpV1.Path + "/review", "ReviewFinanceOpeningLateTransferV1",
            ErpPermissions.FinanceOpeningBalancesApprove, forDecision: true);
        return endpoints;
    }

    private static void MapOpeningLateTransferRead(IEndpointRouteBuilder endpoints, string route, string name, string permission,
        bool forDecision)
    {
        endpoints.MapGet(route, async (
                HttpContext httpContext,
                IFinanceOpeningLateTransferServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                try
                {
                    return Results.Json(await service.ReadAsync(forDecision, cancellationToken), ContractJson);
                }
                catch (FinanceOpeningLateTransferException exception)
                {
                    return exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
                        ? Results.Problem(statusCode: exception.Status)
                        : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, extensions: new Dictionary<string, object?>
                        {
                            ["code"] = FinanceOpeningLateTransferHttpV1.Unavailable, ["correlationId"] = correlation.CorrelationId,
                        });
                }
            })
            .WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<FinanceOpeningLateTransferViewV1>(StatusCodes.Status200OK)
            .ProducesErpServiceUnavailable([FinanceOpeningLateTransferHttpV1.Unavailable])
            .ProducesErpAuthenticatedProblems();
    }
}
