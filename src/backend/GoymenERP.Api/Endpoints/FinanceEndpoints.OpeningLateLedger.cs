using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// FNS-D310: the late ledger day of an approved opening batch's waiting lines. The proposal and the preparer's list name
/// <see cref="ErpPermissions.FinanceOpeningBalancesPropose"/>; the decision and the approver's list name
/// <see cref="ErpPermissions.FinanceOpeningBalancesApprove"/>. Commands take one canonical <c>Idempotency-Key</c>; 401/403
/// are code-less; every other refusal carries the owner's closed code and the correlation id.
/// </summary>
public static partial class FinanceEndpoints
{
    public static IEndpointRouteBuilder MapFinanceOpeningLateLedgerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        const string path = FinanceOpeningLateLedgerHttpCodesV1.Path;

        MapOpeningLateLedgerCommand<ProposeFinanceOpeningLateLedgerV1>(endpoints, path, "ProposeFinanceOpeningLateLedgerDayV1",
            ErpPermissions.FinanceOpeningBalancesPropose,
            (service, _, request, context, metadata, token) => service.ProposeAsync(request, context, metadata, token));
        MapOpeningLateLedgerCommand<DecideFinanceOpeningLateLedgerV1>(endpoints, path + "/{decisionId:guid}/decision",
            "DecideFinanceOpeningLateLedgerDayV1", ErpPermissions.FinanceOpeningBalancesApprove,
            (service, id, request, context, metadata, token) => service.DecideAsync(id, request, context, metadata, token));
        MapOpeningLateLedgerRead(endpoints, path + "/{batchKind}/{batchId:guid}", "ListFinanceOpeningLateLedgerDaysV1",
            ErpPermissions.FinanceOpeningBalancesPropose, forDecision: false);
        MapOpeningLateLedgerRead(endpoints, path + "/{batchKind}/{batchId:guid}/review", "ReviewFinanceOpeningLateLedgerDaysV1",
            ErpPermissions.FinanceOpeningBalancesApprove, forDecision: true);
        OpeningLateLedgerReadContract<FinanceOpeningLateLedgerQueueV1>(endpoints.MapGet(path + "/waiting-batches", async (
                HttpContext httpContext, IFinanceOpeningLateLedgerServiceV1 service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpeningLateLedgerAsync(correlation,
                    async () => Results.Json(await service.ListWaitingBatchesAsync(cancellationToken), ContractJson));
            }), "ListFinanceOpeningLateLedgerWaitingBatchesV1", ErpPermissions.FinanceOpeningBalancesPropose);
        return endpoints;
    }

    private delegate Task<FinanceOpeningLateLedgerResultV1> OpeningLateLedgerCommand<in T>(IFinanceOpeningLateLedgerServiceV1 service,
        Guid id, T request, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    private static void MapOpeningLateLedgerCommand<T>(IEndpointRouteBuilder endpoints, string route, string name, string permission,
        OpeningLateLedgerCommand<T> run) where T : class
    {
        async Task<IResult> Handle(Guid id, HttpContext httpContext, IFinanceOpeningLateLedgerServiceV1 service,
            ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken cancellationToken)
        {
            SetPrivateNoStore(httpContext);
            if (!httpContext.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            if (httpContext.Request.Query.Count != 0 || !TryReadIdempotencyKey(httpContext.Request.Headers, out var key)
                || await ReadBodyAsync<T>(httpContext, cancellationToken) is not { } request)
                return OpeningLateLedgerProblem(StatusCodes.Status400BadRequest, FinanceOpeningLateLedgerCodesV1.ValidationFailed, correlation);
            return await OpeningLateLedgerAsync(correlation, async () =>
            {
                var result = await run(service, id, request, Context(companyContext, currentUser, correlation), new CommandMetadata(key),
                    cancellationToken);
                if (result.Replayed) ApplyInstrumentOpeningBatchReplay(httpContext, result.OriginalCorrelationId);
                return Results.Json(result.Decision, ContractJson);
            });
        }

        var builder = route.Contains("{decisionId", StringComparison.Ordinal)
            ? endpoints.MapPost(route, (Guid decisionId, HttpContext httpContext, IFinanceOpeningLateLedgerServiceV1 service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken token) =>
                Handle(decisionId, httpContext, service, companyContext, currentUser, correlation, token))
            : endpoints.MapPost(route, (HttpContext httpContext, IFinanceOpeningLateLedgerServiceV1 service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation, CancellationToken token) =>
                Handle(Guid.Empty, httpContext, service, companyContext, currentUser, correlation, token));
        builder.WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<T>("application/json")
            .Produces<FinanceOpeningLateLedgerDecisionV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status404Codes))
            .ProducesErpConflict(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status409Codes))
            .ProducesErpUnprocessableEntity(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status422Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapOpeningLateLedgerRead(IEndpointRouteBuilder endpoints, string route, string name, string permission,
        bool forDecision) =>
        OpeningLateLedgerReadContract<FinanceOpeningLateLedgerDecisionsV1>(endpoints.MapGet(route, async (
                string batchKind,
                Guid batchId,
                HttpContext httpContext,
                IFinanceOpeningLateLedgerServiceV1 service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return await OpeningLateLedgerAsync(correlation,
                    async () => Results.Json(await service.ListAsync(batchKind, batchId, forDecision, cancellationToken), ContractJson));
            }), name, permission);

    private static void OpeningLateLedgerReadContract<T>(RouteHandlerBuilder builder, string name, string permission) =>
        builder.WithName(name)
            .WithTags("Finance")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(permission)
            .Produces<T>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status400Codes))
            .ProducesErpNotFound(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status404Codes))
            .ProducesErpServiceUnavailable(Sorted(FinanceOpeningLateLedgerHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

    private static async Task<IResult> OpeningLateLedgerAsync(ICorrelationContext correlation, Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (FinanceOpeningLateLedgerException exception)
        {
            if (exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
                return Results.Problem(statusCode: exception.Status);
            var accepted = exception.Status switch
            {
                StatusCodes.Status400BadRequest => FinanceOpeningLateLedgerHttpCodesV1.Status400Codes,
                StatusCodes.Status404NotFound => FinanceOpeningLateLedgerHttpCodesV1.Status404Codes,
                StatusCodes.Status409Conflict => FinanceOpeningLateLedgerHttpCodesV1.Status409Codes,
                StatusCodes.Status422UnprocessableEntity => FinanceOpeningLateLedgerHttpCodesV1.Status422Codes,
                StatusCodes.Status503ServiceUnavailable => FinanceOpeningLateLedgerHttpCodesV1.Status503Codes,
                _ => [],
            };
            return accepted.Contains(exception.Code)
                ? OpeningLateLedgerProblem(exception.Status, exception.Code, correlation)
                : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static IResult OpeningLateLedgerProblem(int status, string code, ICorrelationContext correlation) =>
        Results.Problem(statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["code"] = code, ["correlationId"] = correlation.CorrelationId,
        });
}
