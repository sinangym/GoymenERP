using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>KIM-D152/D153: product account rules and account posting marks, on the mapping catalog's own permissions.</summary>
public static partial class AccountingEndpoints
{
    /// <summary>Why an account may not carry a product role or a posting; the mapping commands answer them too.</summary>
    private static string[] ProductAccountRuleCodes =>
    [
        AccountingProductAccountCodesV1.WrongClass, AccountingProductAccountCodesV1.HasSubAccounts, AccountingProductAccountCodesV1.AccountClosed,
    ];

    private static void MapProductAccounts(RouteGroupBuilder group)
    {
        group.MapGet("/product-accounts/{productId:guid}", async (Guid productId, DateOnly? day, Guid? familyId, Guid? locationId, Guid? branchId,
            AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ReadProductAsync(productId, day, familyId, locationId, branchId, token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("ReadAccountingProductAccountsV1").Produces<AccountingProductAccountsViewV1>().WithReadProblems(notFound: false);

        group.MapGet("/product-accounts/pending", async (AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListPendingRulesAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("ListAccountingPendingProductAccountsV1").Produces<AccountingProductAccountRulesResultV1>().WithReadProblems(notFound: false);

        group.MapGet("/account-posting-marks", async (AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListMarksAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("ListAccountingAccountPostingMarksV1").Produces<AccountingAccountPostingMarksResultV1>().WithReadProblems(notFound: false);

        ProposalProblems(group.MapPost("/product-accounts", async (ProposeAccountingProductAccountsRequestV1 request,
            AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ProposeRulesAsync(request, key, token), _ => "/api/v1/accounting/product-accounts/pending"))
            .WithName("ProposeAccountingProductAccountsV1").Accepts<ProposeAccountingProductAccountsRequestV1>("application/json")
            .Produces<AccountingProductAccountRulesResultV1>(StatusCodes.Status201Created));

        ProposalProblems(group.MapPost("/account-posting-marks", async (ProposeAccountingAccountPostingMarksRequestV1 request,
            AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ProposeMarksAsync(request, key, token), _ => "/api/v1/accounting/account-posting-marks"))
            .WithName("ProposeAccountingAccountPostingMarksV1").Accepts<ProposeAccountingAccountPostingMarksRequestV1>("application/json")
            .Produces<AccountingAccountPostingMarksResultV1>(StatusCodes.Status201Created));

        DecisionProblems(group.MapPost("/product-accounts/decision", async (DecideAccountingRulesRequestV1 request,
            AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.DecideRulesAsync(request, key, token)))
            .WithName("DecideAccountingProductAccountsV1").Accepts<DecideAccountingRulesRequestV1>("application/json")
            .Produces<AccountingProductAccountRulesResultV1>());

        DecisionProblems(group.MapPost("/account-posting-marks/decision", async (DecideAccountingRulesRequestV1 request,
            AccountingProductAccountServiceV1 service, HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.DecideMarksAsync(request, key, token)))
            .WithName("DecideAccountingAccountPostingMarksV1").Accepts<DecideAccountingRulesRequestV1>("application/json")
            .Produces<AccountingAccountPostingMarksResultV1>());
    }

    private static void ProposalProblems(RouteHandlerBuilder builder) => builder.RequireCompanyContext()
        .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Prepare)
        .WithIdempotencyContract(StatusCodes.Status201Created, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
        .WithPostingAccountMappingProblems(
            [AccountingApiCodes.IdempotencyConflict, AccountingStoreCodes.ConcurrentChange, AccountingProductAccountCodesV1.PlanUnavailable],
            [AccountingProductAccountCodesV1.AccountUnknown, AccountingProductAccountCodesV1.DuplicateLine, .. ProductAccountRuleCodes], notFound: false);

    private static void DecisionProblems(RouteHandlerBuilder builder) => builder.RequireCompanyContext()
        .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Activate)
        .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status403Forbidden, StatusCodes.Status404NotFound,
            StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
        .WithPostingAccountMappingProblems(
            [AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
                AccountingProductAccountCodesV1.PlanUnavailable, AccountingProductAccountCodesV1.NotPending],
            [AccountingProductAccountCodesV1.AccountUnknown, AccountingProductAccountCodesV1.DuplicateLine, .. ProductAccountRuleCodes], notFound: true);
}
