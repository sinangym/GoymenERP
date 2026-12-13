using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class FinanceEndpoints
{
    public const string GivenInstrumentsPath = "/api/v1/finance/given-instruments";

    /// <summary>
    /// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 item 3): the given (own) cheque / note register. Issue (the supplier's
    /// debt closes; no bank movement), the payment at maturity (the one bank outflow) and a return / cancellation (the
    /// debt reopens). Each command needs an <c>Idempotency-Key</c> and answers like every Finance command (200 / 422 /
    /// 409; 403 / 503 code-less); the route's instrument id and the body's must agree, else 400.
    /// </summary>
    private static void MapGivenInstrumentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(GivenInstrumentsPath, async (
                HttpContext httpContext,
                IGivenInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<GivenInstrumentIssueRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.IssueAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("IssueFinanceGivenInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<GivenInstrumentIssueRequest>("application/json")
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // The one bank outflow: the period follows paidOn (K1) and the bank balance must cover it (FNS-D87), both before
        // any write.
        endpoints.MapPost(GivenInstrumentsPath + "/{instrumentId:guid}/payment", async (
                Guid instrumentId,
                HttpContext httpContext,
                IGivenInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<GivenInstrumentPayRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.PayAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("PayFinanceGivenInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<GivenInstrumentPayRequest>("application/json")
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(GivenInstrumentsPath + "/{instrumentId:guid}/status-changes", async (
                Guid instrumentId,
                HttpContext httpContext,
                IGivenInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<GivenInstrumentStatusChangeRequest>(httpContext, cancellationToken)
                    is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.ChangeStatusAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ChangeFinanceGivenInstrumentStatusV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<GivenInstrumentStatusChangeRequest>("application/json")
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<GivenInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(GivenInstrumentsPath, async (
                [FromQuery] string? cursor,
                HttpContext httpContext,
                IGivenInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation), cursor,
                    cancellationToken);
                // The list has no "not found": the service answers NotFound only for a malformed or foreign cursor.
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceGivenInstrumentsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<GivenInstrumentPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(GivenInstrumentsPath + "/{instrumentId:guid}", async (
                Guid instrumentId,
                HttpContext httpContext,
                IGivenInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    instrumentId, cancellationToken));
            })
            .WithName("GetFinanceGivenInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<GivenInstrumentDetail>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }
}
