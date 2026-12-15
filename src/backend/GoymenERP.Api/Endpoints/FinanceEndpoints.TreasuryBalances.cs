using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// H-2 (FNS-D204, treasury desk): one treasury account's ledger balance as of a business date over HTTP. The route wraps
/// the authorized read the AI tool already uses (<see cref="IFinanceTreasuryBalanceReadV1"/>), which measures the existing
/// <c>finance.treasury-balance.read</c> before and after the ledger read; no new name, no grant. <c>kind</c> is exactly
/// <c>bank</c> or <c>cash</c>; any other kind, an unknown or another company's account is a code-less 404. The optional
/// <c>throughDate</c> is the exact ISO <c>yyyy-MM-dd</c> text, once; absent, the balance covers every recorded fact.
/// Denied is 403, and a ledger the owner cannot tell (Unavailable) is 503 — never a zero balance.
/// </summary>
public static partial class FinanceEndpoints
{
    public const string TreasuryBalancesPath = "/api/v1/finance/treasury-balances";

    private static void MapTreasuryBalanceEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(TreasuryBalancesPath + "/{kind}/{accountId:guid}", async (
                string kind,
                Guid accountId,
                [FromQuery] DateOnly? throughDate,
                HttpContext httpContext,
                IFinanceTreasuryBalanceReadV1 balances,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                // The binder accepts lenient date forms; only the exact ISO text, given once, reaches the reader.
                if (httpContext.Request.Query.TryGetValue("throughDate", out var rawThroughDate)
                    && (rawThroughDate.Count != 1 || !FinanceIsoDate.TryParse(rawThroughDate[0], out var isoThroughDate)
                        || isoThroughDate != throughDate))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (!TryReadTreasuryAccountKind(kind, out var accountKind))
                {
                    return Results.Problem(statusCode: StatusCodes.Status404NotFound);
                }

                var result = await balances.ReadAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    accountKind, accountId, throughDate, cancellationToken);
                return Read(new ReadResult<FinanceTreasuryBalanceResponseV1>(result.Outcome,
                    result.Resource is null ? null : FinanceTreasuryBalanceResponseV1.From(result.Resource)));
            })
            .WithName("GetFinanceTreasuryBalanceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceTreasuryBalanceResponseV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    private static bool TryReadTreasuryAccountKind(string kind, out FinanceTreasuryAccountKindV1 accountKind)
    {
        switch (kind)
        {
            case "bank":
                accountKind = FinanceTreasuryAccountKindV1.Bank;
                return true;
            case "cash":
                accountKind = FinanceTreasuryAccountKindV1.Cash;
                return true;
            default:
                accountKind = default;
                return false;
        }
    }
}
