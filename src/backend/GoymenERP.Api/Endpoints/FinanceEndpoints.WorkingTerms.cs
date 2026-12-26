using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

public static partial class FinanceEndpoints
{
    public const string WorkingTermsPath = "/api/v1/finance/working-terms";

    /// <summary>
    /// Peşin müşteri kuralı, Adım 1: the account's working terms
    /// (NotSelected / Credit "Vadeli" / Cash "Peşin"). A holder of <c>finance.credit-limits.approve</c> sets it in one step
    /// (<c>POST /</c>); a holder of <c>finance.credit-limits.propose</c> proposes (<c>POST /proposals</c>) and an approver other
    /// than the proposer approves or rejects. Every write names the account's working terms revision (or the proposal's
    /// version): a stale one is a recorded 409. The read answers one (party, account) pair under
    /// <c>finance.credit-limits.read</c>. 401/403/404/503 are code-less.
    /// </summary>
    private static void MapWorkingTermsEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(WorkingTermsPath, async (
                HttpContext httpContext,
                IFinancePartyWorkingTermsMaster master,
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

                if (await ReadBodyAsync<PartyWorkingTermsSetRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.SetAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SetFinancePartyWorkingTermsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyWorkingTermsSetRequest>("application/json")
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(WorkingTermsPath + "/proposals", async (
                HttpContext httpContext,
                IFinancePartyWorkingTermsMaster master,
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

                if (await ReadBodyAsync<PartyWorkingTermsProposeRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinancePartyWorkingTermsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyWorkingTermsProposeRequest>("application/json")
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(WorkingTermsPath + "/proposals/{proposalId:guid}/approval", async (
                Guid proposalId,
                HttpContext httpContext,
                IFinancePartyWorkingTermsMaster master,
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

                if (await ReadBodyAsync<PartyCreditLimitApprovalBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyWorkingTermsApproveRequest(proposalId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinancePartyWorkingTermsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitApprovalBody>("application/json")
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(WorkingTermsPath + "/proposals/{proposalId:guid}/rejection", async (
                Guid proposalId,
                HttpContext httpContext,
                IFinancePartyWorkingTermsMaster master,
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

                if (await ReadBodyAsync<PartyCreditLimitRejectionBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyWorkingTermsRejectRequest(proposalId, body.ExpectedVersion, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinancePartyWorkingTermsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitRejectionBody>("application/json")
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyWorkingTermsCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(WorkingTermsPath + "/parties/{partyId:guid}/accounts/{companyAccountId:guid}", async (
                Guid partyId,
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyWorkingTermsMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.GetAccountAsync(Context(companyContext, currentUser, correlation), partyId,
                    companyAccountId, cancellationToken));
            })
            .WithName("GetFinancePartyWorkingTermsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyWorkingTermsAccountView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }
}
