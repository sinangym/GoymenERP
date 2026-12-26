using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// The modules whose lists show the reader only their own records. It says nothing about hidden records: neither that one exists nor how many,
/// and the answer is the same for a full and an empty list.
/// </summary>
public sealed record RecordVisibilityResponseV1(Guid CompanyId, IReadOnlyList<string> NarrowedModules);

/// <summary>AG-006 visibility text: the lists themselves are narrowed in their modules (ROL-D60); this read only lets a screen say so.</summary>
public static class RecordVisibilityEndpoints
{
    private static readonly (string Module, string Permission)[] Modules =
    [
        ("sales", SalesDraftServiceBindings.ProposedRecordsAllRead),
        ("purchasing", PurchasingServiceBindings.ProposedRecordsAllRead),
        ("logistics", LogisticsRecordVisibilityV1.ProposedRecordsAllRead),
    ];

    public static IEndpointRouteBuilder MapRecordVisibilityV1(this IEndpointRouteBuilder endpoints) => Map(endpoints, Modules);

    internal static IEndpointRouteBuilder Map(IEndpointRouteBuilder endpoints, IReadOnlyList<(string Module, string Permission)> modules)
    {
        endpoints.MapGet("/api/v1/record-visibility", async (HttpContext http, ICompanyContext company, ICurrentUser user,
                [FromServices] IErpAuthorityRevalidationService authority, CancellationToken token) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                if (user.UserId is not { } actor || string.IsNullOrWhiteSpace(actor)) return Results.StatusCode(StatusCodes.Status403Forbidden);
                var companyId = company.CompanyId;
                var narrowed = new List<string>(modules.Count);
                try
                {
                    foreach (var (module, permission) in modules)
                    {
                        // The same measurement the lists use, so the text cannot say something else than they do.
                        if ((await RecordVisibilityV1.MeasureAsync(authority, permission, companyId, actor, token)).Kind != RecordVisibilityKindV1.All)
                            narrowed.Add(module);
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(new RecordVisibilityResponseV1(companyId, narrowed));
            })
            .WithTags("Identity").WithName("GetMyRecordVisibilityV1").RequireAuthorization().RequireCompanyContext()
            .Produces<RecordVisibilityResponseV1>().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        return endpoints;
    }
}
