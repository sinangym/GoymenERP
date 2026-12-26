using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Soru 11 (SAT-D43) through the real host and real SQL: the composed SalesDraftService requires prices (no switch is reachable from
/// production), a priceless line's submission is a 422 naming the line and changes nothing, and once the price is entered the order
/// passes this rule — a hand-written price then meets SAT-D43's own gate (the discount exception approval), the next existing rule.
/// SENTETIK data only.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Soru11_a_priceless_order_is_refused_over_http_naming_the_line_and_passes_the_rule_once_priced_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        using (var composition = run.Factory.Services.CreateScope())
        {
            composition.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
            Assert.True(composition.ServiceProvider.GetRequiredService<GoymenERP.Modules.Sales.Application.SalesDraftService>()
                .RequiresLinePricesOnSubmission);
        }

        var draft = await run.PreparingDraftAsync("soru11-http", Guid.NewGuid(), Guid.NewGuid(), "12");
        await GrantAsync(run, TestUsers.CompanyA, Company, SalesPermissionManifestV1.DraftsCreate, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersPriceWrite, SalesPermissionManifestV1.OrdersPriceRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
        var path = $"/api/v1/sales/drafts/{draft.Id:D}";

        using (var refused = await client.SendAsync(Post($"{path}/submission", $"{{\"expectedVersion\":\"{draft.Version}\"}}", "soru11-submit-1")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var error = (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0];
            Assert.Equal(("lines[0].unitPrice", "sales_line_price_required"),
                (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT [ApprovalState] FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draft.Id)));
        var line = Assert.Single(draft.Lines);
        var revision = $"{{\"expectedVersion\":\"{draft.Version}\",\"lines\":[{{\"lineId\":\"{line.Id:D}\",\"unitPrice\":\"38.50\",\"priceUnitId\":\"{KgUnit:D}\"}}]}}";
        string version;
        using (var priced = await client.SendAsync(Post($"{path}/commercial-revision", revision, "soru11-price")))
        {
            Assert.Equal(HttpStatusCode.OK, priced.StatusCode);
            version = (await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draft.Id)))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        using (var next = await client.SendAsync(Post($"{path}/submission", $"{{\"expectedVersion\":\"{version}\"}}", "soru11-submit-2")))
        {
            var body = await next.Content.ReadAsStringAsync();
            Assert.DoesNotContain("sales_line_price_required", body, StringComparison.Ordinal);
            // SAT-D43: a hand-written price without a list goes to the discount exception approval — the next gate, not this rule.
            Assert.Contains("sales_discount_exception_pending", body, StringComparison.Ordinal);
        }
    }
}
