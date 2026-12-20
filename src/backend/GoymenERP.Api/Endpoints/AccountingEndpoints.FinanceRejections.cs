using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class AccountingEndpoints
{
    /// <summary>S9a / FNS-D235–D237: received Finance rejections and the accountant's open-period proposal. No role or grant.</summary>
    public static void MapAccountingFinanceRejectionsV1(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/accounting").RequireAuthorization();
        group.MapGet("/finance-rejections", async (AccountingFinanceRejectionServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.AccountingJournalsRead)
            .WithName("ListAccountingFinanceRejectionsV1").Produces<AccountingFinanceRejectionListV1>().WithReadProblems(notFound: false);
        group.MapPost("/finance-rejections/{eventId:guid}/reversal-proposals", async (Guid eventId,
            ProposeAccountingFinanceRejectionReversalV1 request, AccountingFinanceRejectionServiceV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ProposeAsync(eventId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.Propose)
            .WithName("ProposeAccountingFinanceRejectionReversalV1")
            .Accepts<ProposeAccountingFinanceRejectionReversalV1>("application/json")
            .Produces<AccountingFinanceRejectionViewV1>(StatusCodes.Status201Created).WithIdempotencyContract(201, 404, 409)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingStoreCodes.ConcurrentChange,
                AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, AccountingFinanceRejectionCodesV1.OriginalUnavailable,
                AccountingJournalReversalStoreCodesV1.ContentConflict)
            .ProducesErpUnprocessableEntity(AccountingFinanceRejectionCodesV1.PeriodNotOpen)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}
