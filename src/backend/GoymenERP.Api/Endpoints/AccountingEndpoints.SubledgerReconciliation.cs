using System.Globalization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-08 / M1 (P33-10, P20-10; YOL-D64, FNS-D139/D140): the ledger ↔ sub-ledger reconciliation read and the
/// control-account rows it compares. Reads, prepared changes and their approval each need their own narrow company-wide
/// name (registered, granted to nobody; FNS-D140 maker-checker); a write needs an <c>Idempotency-Key</c> (the Accounting reader: trimmed) and replays with
/// <c>Idempotency-Replayed</c>. M2 adds the screen and the CSV/XLSX file of the same read; nothing here posts or stops a
/// write path (M3).
/// </summary>
public static partial class AccountingEndpoints
{
    private const string SubledgerControlAccountsPath = "/api/v1/accounting/subledger-control-accounts";

    private static readonly string[] SubledgerControlAccountCreateConflictCodes =
        [.. AccountingSubledgerControlAccountCodesV1.CreateConflict];

    private static readonly string[] SubledgerControlAccountCreateUnprocessableCodes =
        [.. AccountingSubledgerControlAccountCodesV1.CreateUnprocessable];

    private static readonly string[] SubledgerControlAccountSetStateConflictCodes =
        [.. AccountingSubledgerControlAccountCodesV1.SetStateConflict];

    private static readonly string[] SubledgerControlAccountSetStateUnprocessableCodes =
        [.. AccountingSubledgerControlAccountCodesV1.SetStateUnprocessable];

    private static readonly string[] SubledgerControlAccountApproveConflictCodes =
        [.. AccountingSubledgerControlAccountCodesV1.ApproveConflict];

    private static readonly string[] SubledgerControlAccountApproveUnprocessableCodes =
        [.. AccountingSubledgerControlAccountCodesV1.ApproveUnprocessable];

    public static IEndpointRouteBuilder MapAccountingSubledgerReconciliationV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/accounting/reconciliation", async (
                AccountingSubledgerReconciliationServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                var query = httpContext.Request.Query;
                if (query.Any(pair => pair.Key != "asOf" || pair.Value.Count != 1)
                    || !query.TryGetValue("asOf", out var values)
                    || !DateOnly.TryParseExact(values[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                        out var asOf))
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "asOf");
                }

                return ToHttpResult(httpContext, await service.ReadAsync(asOf, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            .WithName("GetAccountingSubledgerReconciliationV1")
            .Produces<AccountingSubledgerReconciliationReportV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        // İP-08 / M2: the same answer as one CSV or XLSX file.
        MapAccountingSubledgerReconciliationExportV1(endpoints);

        endpoints.MapGet(SubledgerControlAccountsPath, async (
                AccountingSubledgerControlAccountServiceV1 service,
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
            .WithName("ListAccountingSubledgerControlAccountsV1")
            .Produces<AccountingSubledgerControlAccountListV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        endpoints.MapPost(SubledgerControlAccountsPath, async (
                CreateAccountingSubledgerControlAccountRequestV1 request,
                AccountingSubledgerControlAccountServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.CreateAsync(request, key, cancellationToken),
                row => $"{SubledgerControlAccountsPath}/{row.Id:D}"))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Manage)
            .WithIdempotencyContract(StatusCodes.Status201Created, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .WithName("CreateAccountingSubledgerControlAccountV1")
            .Accepts<CreateAccountingSubledgerControlAccountRequestV1>("application/json")
            .Produces<AccountingSubledgerControlAccountViewV1>(StatusCodes.Status201Created)
            .WithPostingAccountMappingProblems(SubledgerControlAccountCreateConflictCodes,
                SubledgerControlAccountCreateUnprocessableCodes, notFound: false);

        endpoints.MapPost(SubledgerControlAccountsPath + "/{id:guid}/state", async (
                Guid id,
                SetAccountingSubledgerControlAccountStateRequestV1 request,
                AccountingSubledgerControlAccountServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.SetStateAsync(id, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Manage)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
            .WithName("SetAccountingSubledgerControlAccountStateV1")
            .Accepts<SetAccountingSubledgerControlAccountStateRequestV1>("application/json")
            .Produces<AccountingSubledgerControlAccountViewV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(SubledgerControlAccountSetStateConflictCodes,
                SubledgerControlAccountSetStateUnprocessableCodes, notFound: true);

        // FNS-D140 (SINAN-CEVAP #1189 7873792060 item 2): the prepared change becomes effective only through another
        // person's approval; the preparer is refused with 403 whatever grants they hold.
        endpoints.MapPost(SubledgerControlAccountsPath + "/{id:guid}/approval", async (
                Guid id,
                ApproveAccountingSubledgerControlAccountRequestV1 request,
                AccountingSubledgerControlAccountServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ApproveAsync(id, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Approve)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
            .WithName("ApproveAccountingSubledgerControlAccountV1")
            .Accepts<ApproveAccountingSubledgerControlAccountRequestV1>("application/json")
            .Produces<AccountingSubledgerControlAccountViewV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(SubledgerControlAccountApproveConflictCodes,
                SubledgerControlAccountApproveUnprocessableCodes, notFound: true);

        return endpoints;
    }
}
