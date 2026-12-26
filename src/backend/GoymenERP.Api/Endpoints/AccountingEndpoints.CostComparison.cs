using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>YOL-D258: the monthly comparison of the cost accounts with Mikro. It writes no voucher and sends nothing.</summary>
public static partial class AccountingEndpoints
{
    private static void MapCostComparison(RouteGroupBuilder group)
    {
        group.MapGet("/cost-comparison", async (DateOnly fromMonth, DateOnly toMonth, AccountingCostComparisonServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ReadAsync(fromMonth, toMonth, token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingCostComparisonServiceV1.Read)
            .WithName("ReadAccountingCostComparisonV1").Produces<AccountingCostComparisonViewV1>().WithReadProblems(notFound: false);

        group.MapPost("/cost-comparison/entry", async (EnterAccountingCostComparisonRequestV1 request, AccountingCostComparisonServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.EnterAsync(request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingCostComparisonServiceV1.Enter)
            .WithName("EnterAccountingCostComparisonV1").Accepts<EnterAccountingCostComparisonRequestV1>("application/json").Produces<AccountingCostComparisonViewV1>()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .WithPostingAccountMappingProblems([AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange], null, notFound: false);

        group.MapPost("/cost-comparison/control", async (ControlAccountingCostComparisonRequestV1 request, AccountingCostComparisonServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ControlAsync(request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingCostComparisonServiceV1.Control)
            .WithName("ControlAccountingCostComparisonV1").Accepts<ControlAccountingCostComparisonRequestV1>("application/json").Produces<AccountingCostComparisonViewV1>()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status403Forbidden, StatusCodes.Status409Conflict)
            .WithPostingAccountMappingProblems([AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
                AccountingCostComparisonCodesV1.NothingToControl, AccountingCostComparisonCodesV1.FiguresChanged], null, notFound: false);
    }
}
