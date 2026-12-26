using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

public static partial class AccountingEndpoints
{
    public const string ExpenseDimensionsPath = "/api/v1/accounting/posting-account-mappings/expense-dimensions";

    /// <summary>
    /// <c>GET /api/v1/accounting/posting-account-mappings/expense-dimensions</c> (see <see cref="AccountingExpenseDimensionsViewV1"/>):
    /// read-only, private/no-store, in the server-resolved company. Settings answers through its own readers (no table is read
    /// here); when either cannot answer, or answers malformed data, the whole read is 503 — never half a list.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountingExpenseDimensionsV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(ExpenseDimensionsPath, async (ISettingsCostCenterReaderV1 costCenters,
            ISettingsReferenceListReaderV1 references, ICompanyContext company, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await ReadExpenseDimensionsAsync(company.CompanyId, costCenters, references, token) is { } view
                ? Results.Ok(view)
                : Problem(StatusCodes.Status503ServiceUnavailable, ErpProblemCodes.ServiceUnavailable, null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("GetAccountingExpenseDimensionsV1")
            .Produces<AccountingExpenseDimensionsViewV1>().WithReadProblems(notFound: false);
        return endpoints;
    }

    internal static async Task<AccountingExpenseDimensionsViewV1?> ReadExpenseDimensionsAsync(Guid companyId,
        ISettingsCostCenterReaderV1 costCenters, ISettingsReferenceListReaderV1 references, CancellationToken token)
    {
        IReadOnlyList<SettingsCostCenterV1>? departments;
        SettingsReferenceListV1 items;
        try
        {
            departments = await costCenters.ListDepartmentsAsync(companyId, token);
            items = await references.ListAsync(companyId, SettingsReferenceListKindV1.ExpenseType, token);
        }
        catch (SettingsPrerequisiteException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }

        var entries = items.Entries?.ToArray();
        if (departments is null || items.CompanyId != companyId || items.Kind != SettingsReferenceListKindV1.ExpenseType || entries is null
            || departments.Any(x => x is null || x.Level != SettingsCostCenterLevelV1.Department || x.Id == Guid.Empty)
            || entries.Any(x => x is null || x.Id == Guid.Empty)
            || departments.Select(x => x.Id).Distinct().Count() != departments.Count
            || entries.Select(x => x.Id).Distinct().Count() != entries.Length)
        {
            return null;
        }

        // A list that is not opened has no items to map (its entries are empty by the Settings contract).
        return new AccountingExpenseDimensionsViewV1(companyId,
            [.. departments.OrderBy(x => x.Code, StringComparer.Ordinal).Select(x => new AccountingExpenseDimensionV1(x.Id, x.Code, x.Name, x.Active))],
            [.. entries.OrderBy(x => x.Code, StringComparer.Ordinal).Select(x => new AccountingExpenseDimensionV1(x.Id, x.Code, x.Name, x.Active))]);
    }
}
