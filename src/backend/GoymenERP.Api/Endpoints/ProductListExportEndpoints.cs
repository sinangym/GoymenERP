using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-039 (KLN-D152): the product list and the price list list as files. Neither list shows a price; the prices are in the detail.</summary>
internal static class ProductListExportEndpoints
{
    private const int ProductPageSize = 100;
    private const int PriceListPageSize = 100;

    /// <summary>The name the audit event carries: Product's read is a group-wide assignment, not a permission of the catalogue.</summary>
    private const string ProductReadRight = "product.master.read";

    private static readonly string[] ProductFilters = ["q", "lifecycle", "groupId", "classId", "familyId", "roles", "roleMatch", "sort", "direction", "completeness"];

    private static readonly IReadOnlyList<ListExportColumn<ProductDraftView>> ProductColumns =
    [
        new("code", "Kod", ReportingColumnKindV1.Text, item => item.Code),
        new("name", "Ad", ReportingColumnKindV1.Text, item => item.Name),
        new("group", "Grup", ReportingColumnKindV1.Text, item => item.Labels.Group ?? "ad okunamadı"),
        new("family", "Aile", ReportingColumnKindV1.Text, item => item.Labels.Family ?? (item.FamilyId is null ? null : "ad okunamadı")),
        new("stockUnit", "Birim", ReportingColumnKindV1.Text, item => item.Labels.PrimaryStockUnit),
        new("hasPieceUnit", "ADET birimi", ReportingColumnKindV1.Text, item => item.Labels.HasPieceUnit switch { true => "Var", false => "Yok", null => null }),
        new("lifecycle", "Durum", ReportingColumnKindV1.Text, item => item.Lifecycle switch { "Draft" => "Taslak", "Active" => "Aktif", "Inactive" => "Pasif", _ => item.Lifecycle }),
    ];

    private static readonly IReadOnlyList<ListExportColumn<PriceListSummaryV1>> PriceListColumns =
    [
        new("name", "Liste", ReportingColumnKindV1.Text, item => item.Name),
        new("currency", "Para birimi", ReportingColumnKindV1.Text, item => item.CurrencyCode),
        new("scope", "Kapsam", ReportingColumnKindV1.Text, item => item.Scope.Kind == "Customer" ? "Cari özel" : "Şirket geneli"),
        new("activeVersion", "Geçerli sürüm", ReportingColumnKindV1.Number, item => Text(item.ActiveVersionNo)),
        new("activeFrom", "Geçerlilik başlangıcı", ReportingColumnKindV1.Date, item => item.ActiveValidFrom),
        new("draftVersion", "Taslak sürüm", ReportingColumnKindV1.Number, item => Text(item.DraftVersionNo)),
        new("versionCount", "Sürüm sayısı", ReportingColumnKindV1.Number, item => Text(item.VersionCount)),
    ];

    public static void MapProductListExport(this RouteGroupBuilder products) => products.MapPost("/export", async (
            HttpContext http, [AsParameters] ProductListQuery query, IProductService service, [FromServices] IGroupSharedMasterAuthorizationService master,
            [FromServices] IListExportService export, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            string? revision = null;
            try
            {
                return await ListExportEndpoints.AnswerAsync(http, export, correlation, ProductFilters, (format, filters) =>
                    new ListExportRequest<ProductDraftView>("urunler", "Ürünler", format, ProductReadRight, filters, ProductColumns,
                        async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, async cursor =>
                        {
                            var page = await service.GetPageAsync(query with { PageSize = ProductPageSize, Cursor = cursor }, token);
                            return (page.Items, page.NextCursor);
                        }), HoldsAsync), cancellationToken);
            }
            catch (ProductValidationException)
            {
                return ReportingEndpoints.Problem(new ReportingException(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid), correlation);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }

            // Product's own measure, as its reader takes it: the right held and unchanged since the export began.
            async Task<bool> HoldsAsync(CancellationToken token)
            {
                var measured = await master.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read, token);
                revision ??= measured.AuthorityRevision;
                return measured.IsGranted && measured.AuthorityRevision == revision;
            }
        })
        .WithListExportContract("ExportProductsV1");

    public static void MapPriceListListExport(this IEndpointRouteBuilder endpoints) => endpoints.MapPost(ProductPriceListApiV1.ListPath + "/export", async (
            HttpContext http, IProductPriceListServiceV1 service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            try
            {
                return await ListExportEndpoints.AnswerAsync(http, export, correlation, [], (format, filters) =>
                    new ListExportRequest<PriceListSummaryV1>("fiyat-listeleri", "Fiyat Listeleri", format, ProductPriceListPermissionsV1.Read, filters, PriceListColumns,
                        async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, async cursor =>
                        {
                            var page = await service.ListAsync(PriceListPageSize, cursor, token);
                            return (page.Items, page.NextCursor);
                        })), cancellationToken);
            }
            catch (ProductPriceListException refusal) when (refusal.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
            {
                return Results.Problem(statusCode: refusal.Status);
            }
            catch (ProductPriceListException)
            {
                return ReportingEndpoints.Problem(new ReportingException(StatusCodes.Status503ServiceUnavailable, ReportingProblemCodesV1.SourceUnavailable), correlation);
            }
        })
        .RequireAuthorization(ProductPriceListPermissionsV1.Read)
        .WithTags("Product")
        .WithListExportContract("ExportPriceListsV1");

    private static string? Text(int? value) => value?.ToString(CultureInfo.InvariantCulture);
}
