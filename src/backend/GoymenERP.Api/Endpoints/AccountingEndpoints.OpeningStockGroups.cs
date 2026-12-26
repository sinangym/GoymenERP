using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// YOL-D151 / kural: the opening stock purpose screen (one purpose per Mikro stock code; nobody picks an account) and the
/// company's account-root table (root code → Stock / Customer / Supplier, prepared and approved by two people). No new
/// permission name: purposes use the opening draft's preparing name (the read also the approving one), the root table the
/// control-account table's three names. Writes need an <c>Idempotency-Key</c> and replay with <c>Idempotency-Replayed</c>.
/// </summary>
public static partial class AccountingEndpoints
{
    private const string OpeningStockPurposesPath = "/api/v1/accounting/opening-stock-purposes";
    private const string AccountRootsPath = "/api/v1/accounting/account-roots";

    private static readonly string[] OpeningStockPurposeSetConflictCodes = [.. AccountingOpeningStockPurposeCodesV1.SetConflict];
    private static readonly string[] AccountRootCreateConflictCodes = [.. AccountingAccountRootCodesV1.CreateConflict];
    private static readonly string[] AccountRootSetStateConflictCodes = [.. AccountingAccountRootCodesV1.SetStateConflict];
    private static readonly string[] AccountRootApproveConflictCodes = [.. AccountingAccountRootCodesV1.ApproveConflict];

    public static IEndpointRouteBuilder MapAccountingOpeningStockGroupsV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(OpeningStockPurposesPath, async (
                AccountingOpeningStockPurposeServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
                }

                return ToHttpResult(httpContext, await service.ListAsync(cancellationToken), null);
            })
            .RequireCompanyContext()
            // Authenticated only: the service measures the create-or-approve names itself (no single policy name).
            .RequireAuthorization()
            .WithName("ListAccountingOpeningStockPurposesV1")
            .Produces<AccountingOpeningStockPurposeListV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        endpoints.MapPost(OpeningStockPurposesPath, async (
                SetAccountingOpeningStockPurposesRequestV1 request,
                AccountingOpeningStockPurposeServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.SetAsync(request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftCreate)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .WithName("SetAccountingOpeningStockPurposesV1")
            .Accepts<SetAccountingOpeningStockPurposesRequestV1>("application/json")
            .Produces<AccountingOpeningStockPurposeSetResultV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(OpeningStockPurposeSetConflictCodes, null, notFound: false);

        endpoints.MapGet(AccountRootsPath, async (
                AccountingAccountRootServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
                }

                return ToHttpResult(httpContext, await service.ListAsync(cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            .WithName("ListAccountingAccountRootsV1")
            .Produces<AccountingAccountRootListV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        endpoints.MapPost(AccountRootsPath, async (
                CreateAccountingAccountRootRequestV1 request,
                AccountingAccountRootServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.CreateAsync(request, key, cancellationToken),
                row => $"{AccountRootsPath}/{row.Id:D}"))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Manage)
            .WithIdempotencyContract(StatusCodes.Status201Created, StatusCodes.Status409Conflict)
            .WithName("CreateAccountingAccountRootV1")
            .Accepts<CreateAccountingAccountRootRequestV1>("application/json")
            .Produces<AccountingAccountRootViewV1>(StatusCodes.Status201Created)
            .WithPostingAccountMappingProblems(AccountRootCreateConflictCodes, null, notFound: false);

        endpoints.MapPost(AccountRootsPath + "/{id:guid}/state", async (
                Guid id,
                SetAccountingAccountRootStateRequestV1 request,
                AccountingAccountRootServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.SetStateAsync(id, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Manage)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("SetAccountingAccountRootStateV1")
            .Accepts<SetAccountingAccountRootStateRequestV1>("application/json")
            .Produces<AccountingAccountRootViewV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(AccountRootSetStateConflictCodes, null, notFound: true);

        // FNS-D140: only another person's approval makes a prepared root change effective; the preparer gets 403.
        endpoints.MapPost(AccountRootsPath + "/{id:guid}/approval", async (
                Guid id,
                ApproveAccountingAccountRootRequestV1 request,
                AccountingAccountRootServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ApproveAsync(id, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Approve)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingAccountRootV1")
            .Accepts<ApproveAccountingAccountRootRequestV1>("application/json")
            .Produces<AccountingAccountRootViewV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(AccountRootApproveConflictCodes, null, notFound: true);

        return endpoints;
    }
}
