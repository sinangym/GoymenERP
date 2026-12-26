using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// Q-19 Şekil B: the opening journal's state per currency and one opening draft's difference report.
/// Both are reads and write nothing. The opening draft itself is created and approved by the existing normal-journal draft
/// routes (source kind <c>accounting.opening-journal.v1</c>); there is no free journal route. No new permission name: the
/// state needs the normal draft create or approve name, the report also <c>accounting.subledger-reconciliation.read</c>.
/// </summary>
public static partial class AccountingEndpoints
{
    public static IEndpointRouteBuilder MapAccountingOpeningJournalV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/accounting/opening-journal", async (
                AccountingOpeningJournalServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
                }

                return ToHttpResult(httpContext, await service.ReadStatusAsync(cancellationToken), null);
            })
            .RequireAuthorization()
            .RequireCompanyContext()
            // Authenticated only: the service measures the create-or-approve names itself (no single policy name).
            .RequireAuthorization()
            .WithName("GetAccountingOpeningJournalV1")
            .Produces<AccountingOpeningJournalStatusV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        endpoints.MapGet("/api/v1/accounting/opening-journal/drafts/{draftId:guid}/check", async (
                Guid draftId,
                AccountingOpeningJournalServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
                }

                return ToHttpResult(httpContext, await service.CheckAsync(draftId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            .WithName("CheckAccountingOpeningJournalDraftV1")
            .Produces<AccountingOpeningJournalCheckV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        // Q-19 küçük paket (a): the opening cutoff date. Reading needs the normal draft create or approve name (measured by
        // the service), proposing the create name, approving the approve name (never the proposer). No new name, no grant.
        endpoints.MapGet(OpeningCutoffPath, async (
                AccountingOpeningCutoffServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
                }

                return ToHttpResult(httpContext, await service.ReadAsync(cancellationToken), null);
            })
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("GetAccountingOpeningCutoffV1")
            .Produces<AccountingOpeningCutoffViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        endpoints.MapPost(OpeningCutoffPath + "/proposals", async (
                ProposeAccountingOpeningCutoffRequestV1 request,
                AccountingOpeningCutoffServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ProposeAsync(request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftCreate)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .WithName("ProposeAccountingOpeningCutoffV1")
            .Accepts<ProposeAccountingOpeningCutoffRequestV1>("application/json")
            .Produces<AccountingOpeningCutoffViewV1>(StatusCodes.Status200OK)
            .WithOpeningCutoffProblems(OpeningCutoffProposeConflictCodes);

        endpoints.MapPost(OpeningCutoffPath + "/approval", async (
                ApproveAccountingOpeningCutoffRequestV1 request,
                AccountingOpeningCutoffServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ApproveAsync(request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingOpeningCutoffV1")
            .Accepts<ApproveAccountingOpeningCutoffRequestV1>("application/json")
            .Produces<AccountingOpeningCutoffViewV1>(StatusCodes.Status200OK)
            .WithOpeningCutoffProblems(OpeningCutoffApproveConflictCodes);

        return endpoints;
    }

    private const string OpeningCutoffPath = "/api/v1/accounting/opening-cutoff";

    private static readonly string[] OpeningCutoffProposeConflictCodes = [.. AccountingOpeningCutoffCodesV1.ProposeConflict];

    private static readonly string[] OpeningCutoffApproveConflictCodes = [.. AccountingOpeningCutoffCodesV1.ApproveConflict];

    private static RouteHandlerBuilder WithOpeningCutoffProblems(this RouteHandlerBuilder builder, string[] conflictCodes) =>
        builder
            .ProducesErpBadRequest(BadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesAccountingOpeningCutoffConflict(conflictCodes)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
}
