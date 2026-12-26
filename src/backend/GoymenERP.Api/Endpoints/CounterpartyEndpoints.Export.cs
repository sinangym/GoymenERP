using GoymenERP.Api.Contracts;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-039 (KLN-D152): <c>POST …/counterparties/export?format=xlsx&amp;…</c> — the Cari list as a file, with the list's own filters, sort,
/// authorized read and columns. KLN-D158: the file needs <c>counterparty.parties.export</c> in addition to the list's read permission.
/// The list has no price and no masked field.
/// </summary>
public static partial class CounterpartyEndpoints
{
    private const int ExportPageSize = 200;
    private static readonly string[] ExportRefusedParameters = ["pageSize", "cursor", "includeCount"];

    private static readonly IReadOnlyList<ListExportColumn<CounterpartyListItem>> ExportColumns =
    [
        new("code", "Kod", ReportingColumnKindV1.Text, item => item.Code),
        new("legalName", "Unvan", ReportingColumnKindV1.Text, item => item.LegalName),
        new("tradeName", "Ticari unvan", ReportingColumnKindV1.Text, item => item.TradeName),
        new("kind", "Tür", ReportingColumnKindV1.Text, item => item.Kind == PartyKind.LegalEntity ? "Tüzel kişi" : "Gerçek kişi"),
        new("roles", "Geçmiş ticari sınıflandırma", ReportingColumnKindV1.Text, item => ExportRoles(item.CompanyAccounts[0].Roles)),
        new("partyState", "Taraf durumu", ReportingColumnKindV1.Text, item => item.IsActive ? "Aktif" : "Pasif"),
        new("accountState", "Şirket hesabı durumu", ReportingColumnKindV1.Text, item => item.CompanyAccounts[0].IsActive ? "Aktif" : "Pasif"),
    ];

    private static void MapListExportEndpoint(RouteGroupBuilder group) => group.MapPost("/export", async (
            HttpContext context, ICounterpartyReadService service, [FromServices] IListExportService export, ICurrentUser user,
            IActorSessionBindingResolver sessionBindingResolver, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            var asked = context.Request.Query;
            var filters = new QueryCollection(asked.Where(item => item.Key != "format").ToDictionary());
            var error = "Dışa aktarma isteğinde sayfa parametresi kabul edilmez; biçim bir kez yazılır.";
            if (asked["format"].Count != 1 || ExportRefusedParameters.Any(filters.ContainsKey)
                || CounterpartyPageQueryParser.Parse(filters, out var query, out error) != CounterpartyPageQueryParseResult.Succeeded)
            {
                return ValidationProblem("Cari dışa aktarma isteği geçersiz.", error);
            }

            var sessionBinding = await sessionBindingResolver.ResolveAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(user.UserId) || string.IsNullOrWhiteSpace(sessionBinding))
            {
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            try
            {
                return ReportingEndpoints.File(context, await export.ExportAsync(new ListExportRequest<CounterpartyListItem>(
                    "cariler", "Cari Kartlar", asked["format"], ErpPermissions.CounterpartyPartiesRead,
                    filters.ToDictionary(item => item.Key, item => string.Join(',', item.Value.ToArray())), ExportColumns,
                    (limit, token) => ReadForExportAsync(service, query with { PageSize = ExportPageSize }, user.UserId, sessionBinding, limit, token),
                    ExportPermission: ErpPermissions.CounterpartyPartiesExport),
                    cancellationToken));
            }
            catch (ReportingException refusal)
            {
                return ReportingEndpoints.Problem(refusal, correlation);
            }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesExport)
            .WithName("ExportCounterpartiesV1")
            .Produces<Stream>(StatusCodes.Status200OK, "text/csv", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed, ReportingProblemCodesV1.FormatInvalid, ReportingProblemCodesV1.ParameterInvalid)
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpUnprocessableEntity(ListExportLimits.TooLargeCode)
            .ProducesErpServiceUnavailable(ReportingProblemCodesV1.SourceUnavailable, ReportingProblemCodesV1.PermissionUnregistered)
            .ProducesErpAuthenticatedProblems();

    /// <summary>The screen's own read, page after page, up to <paramref name="limit"/> rows; a page that does not answer gives no file.</summary>
    private static async Task<IReadOnlyList<CounterpartyListItem>?> ReadForExportAsync(ICounterpartyReadService service, CounterpartyPageQuery query,
        string actorId, string sessionBinding, int limit, CancellationToken cancellationToken)
    {
        var rows = new List<CounterpartyListItem>();
        while (true)
        {
            var execution = await service.GetAuthorizedPageAsync(new CounterpartyReadRequest(query, actorId, sessionBinding), cancellationToken);
            if (execution.Result == CounterpartyPageResult.Forbidden)
            {
                throw new ReportingException(StatusCodes.Status403Forbidden, "forbidden");
            }

            if (execution is not { Result: CounterpartyPageResult.Succeeded, Page: { } page })
            {
                return null;
            }

            rows.AddRange(page.Items);
            if (!page.HasMore || rows.Count >= limit)
            {
                return rows;
            }

            query = query with { Cursor = page.NextCursor };
        }
    }

    private static string ExportRoles(PartyRole roles)
    {
        string[] names =
        [
            .. new[] { (PartyRole.Customer, "Müşteri"), (PartyRole.Supplier, "Tedarikçi"), (PartyRole.Tolling, "Fason") }
                .Where(item => roles.HasFlag(item.Item1)).Select(item => item.Item2),
        ];
        return names.Length == 0 ? "Ticari rol yok" : string.Join(", ", names);
    }
}
