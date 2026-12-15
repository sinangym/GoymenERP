using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// H-3 (FNS-D204, günlük kasa/banka raporu): <c>GET /api/v1/finance/daily-treasury-report?businessDate=</c> over HTTP. The
/// owner (<see cref="IFinanceDailyTreasuryReportReadV1"/>) is a capturing stand-in, so these facts hold the route's own
/// duties: authentication and company context, the exact ISO date gate, a server-resolved context, the versioned shape and
/// outcome → status (Denied 403, Invalid 400, TooManyMovements 422 with its code, Unavailable 503 — never a zero report).
/// The owner's ledger rules are proven in <c>FinanceDailyTreasuryReportServiceTests</c>.
/// </summary>
public sealed class FinanceDailyTreasuryReportHttpAcceptanceTests(GoymenErpApiFactory factory)
    : IClassFixture<GoymenErpApiFactory>
{
    private const string Path = FinanceEndpoints.DailyTreasuryReportPath;
    private const string GroupAdminUserId = "20000000-0000-0000-0000-000000000003";
    private static readonly Guid AccountId = Guid.Parse("30c00000-0000-4000-8000-000000000001");
    private static readonly Guid CurrencyId = Guid.Parse("30c00000-0000-4000-8000-000000000002");
    private static readonly Guid SourceId = Guid.Parse("30c00000-0000-4000-8000-000000000003");
    private static readonly Guid PartyId = Guid.Parse("30c00000-0000-4000-8000-000000000004");
    private static readonly DateOnly ServerDay = new(2026, 12, 15);

    [Fact]
    public async Task Registration_grants_nothing_and_the_real_owner_refuses_the_route()
    {
        // The unmodified host: the real owner behind the real permission port. No role holds
        // finance.treasury-balance.read, so even the group administrator is refused before the ledger is read.
        using var client = Client(factory);
        using var dated = await client.GetAsync(Path + "?businessDate=2026-12-14");
        using var today = await client.GetAsync(Path);

        foreach (var response in new[] { dated, today })
        {
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
            PrivateNoStore(response);
        }
    }

    [Fact]
    public async Task An_anonymous_caller_a_request_without_a_company_and_a_foreign_company_never_reach_the_owner()
    {
        var owner = new CapturingReports();
        using var host = Host(owner);
        using var anonymous = host.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        using var withoutCompany = Client(host, includeCompany: false);
        using var foreign = Client(host, TestUsers.CompanyA, TestCompanyIds.CompanyB);

        foreach (var (client, expected) in new[]
                 {
                     (anonymous, HttpStatusCode.Unauthorized),
                     (withoutCompany, HttpStatusCode.BadRequest),
                     (foreign, HttpStatusCode.Forbidden),
                 })
        {
            using var response = await client.GetAsync(Path + "?businessDate=2026-12-14");
            Assert.Equal(expected, response.StatusCode);
        }

        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task The_company_and_actor_are_the_servers_and_the_route_hands_the_day_or_none_to_the_owner()
    {
        var owner = new CapturingReports();
        using var host = Host(owner);
        using var client = Client(host);
        var correlation = client.DefaultRequestHeaders.GetValues("X-Correlation-Id").Single();

        using var dated = await client.GetAsync(Path + "?businessDate=2026-12-14");
        using var today = await client.GetAsync(Path);

        foreach (var response in new[] { dated, today })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            PrivateNoStore(response);
        }

        Assert.Equal([(DateOnly?)new DateOnly(2026, 12, 14), null], owner.Calls.Select(call => call.BusinessDate));
        Assert.All(owner.Calls, call =>
        {
            Assert.Equal(GroupAdminUserId, call.Context.ActorId);
            Assert.Equal(TestCompanyIds.CompanyA, call.Context.CompanyId);
            Assert.Equal(correlation, call.Context.CorrelationId);
        });
        using var body = JsonDocument.Parse(await today.Content.ReadAsStringAsync());
        Assert.Equal("2026-12-15", body.RootElement.GetProperty("businessDate").GetString());
    }

    [Fact]
    public async Task The_answer_carries_the_owners_figures_unchanged_in_the_versioned_shape()
    {
        var owner = new CapturingReports();
        using var host = Host(owner);
        using var client = Client(host);

        using var response = await client.GetAsync(Path + "?businessDate=2026-12-14");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal(["accounts", "businessDate", "companyId", "companyTotals", "kindTotals"],
            root.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        var account = Assert.Single(root.GetProperty("accounts").EnumerateArray());
        Assert.Equal(["accountId", "closingBalance", "currencyId", "displayName", "incomingTotal", "kind", "movements",
                "openingBalance", "outgoingTotal"],
            account.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(("Cash", "-1.50", "0", "10.25", "-11.75"), (account.GetProperty("kind").GetString(),
            account.GetProperty("openingBalance").GetString(), account.GetProperty("incomingTotal").GetString(),
            account.GetProperty("outgoingTotal").GetString(), account.GetProperty("closingBalance").GetString()));
        var movement = Assert.Single(account.GetProperty("movements").EnumerateArray());
        Assert.Equal(["amount", "description", "direction", "documentNumber", "partyDisplay", "partyId", "source", "sourceId"],
            movement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(("Payment", "Outgoing", "10.25", "SENTETIK-KTE-1"), (movement.GetProperty("source").GetString(),
            movement.GetProperty("direction").GetString(), movement.GetProperty("amount").GetString(),
            movement.GetProperty("documentNumber").GetString()));
        // Cari does not present the party to this caller here: the display is null, never a guessed name.
        Assert.Equal(JsonValueKind.Null, movement.GetProperty("partyDisplay").ValueKind);
        Assert.Equal(PartyId, movement.GetProperty("partyId").GetGuid());
        var kindTotal = Assert.Single(root.GetProperty("kindTotals").EnumerateArray());
        Assert.Equal("Cash", kindTotal.GetProperty("kind").GetString());
        var companyTotal = Assert.Single(root.GetProperty("companyTotals").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, companyTotal.GetProperty("kind").ValueKind);
        Assert.Equal(1, companyTotal.GetProperty("accountCount").GetInt32());
    }

    [Theory]
    [InlineData(FinanceDailyTreasuryReportOutcomeV1.Denied, 403, "forbidden")]
    [InlineData(FinanceDailyTreasuryReportOutcomeV1.Unavailable, 503, "service_unavailable")]
    [InlineData(FinanceDailyTreasuryReportOutcomeV1.TooManyMovements, 422, FinanceDailyTreasuryReportRules.TooManyMovementsCode)]
    [InlineData(FinanceDailyTreasuryReportOutcomeV1.Invalid, 400, null)]
    public async Task A_read_failure_exposes_only_the_public_error_boundary_and_never_a_zero_report(
        FinanceDailyTreasuryReportOutcomeV1 outcome, int status, string? code)
    {
        var owner = new CapturingReports { Outcome = outcome };
        using var host = Host(owner);
        using var client = Client(host);

        using var response = await client.GetAsync(Path + "?businessDate=2026-12-14");

        var body = await AssertProblemAsync(response, (HttpStatusCode)status, code);
        PrivateNoStore(response);
        Assert.DoesNotContain("Balance", body, StringComparison.OrdinalIgnoreCase);
        Assert.Single(owner.Calls);
    }

    [Theory]
    [InlineData("businessDate=2026-9-3")]
    [InlineData("businessDate=01/02/2026")]
    [InlineData("businessDate=2026-12-14T00:00:00")]
    [InlineData("businessDate=%202026-12-14")]
    [InlineData("businessDate=2026-02-30")]
    [InlineData("businessDate=")]
    [InlineData("businessDate=2026-12-14&businessDate=2026-12-14")]
    public async Task A_business_date_that_is_not_one_exact_ISO_day_is_refused_before_the_owner(string query)
    {
        var owner = new CapturingReports();
        using var host = Host(owner);
        using var client = Client(host);

        using var response = await client.GetAsync($"{Path}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task The_route_is_read_only()
    {
        var owner = new CapturingReports();
        using var host = Host(owner);
        using var client = Client(host);

        using var post = await client.PostAsJsonAsync(Path, new { businessDate = "2026-12-14" });
        using var delete = await client.DeleteAsync(Path);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        Assert.Empty(owner.Calls);
    }

    private WebApplicationFactory<Program> Host(CapturingReports owner) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFinanceDailyTreasuryReportReadV1>();
            services.AddSingleton<IFinanceDailyTreasuryReportReadV1>(owner);
        }));

    private static HttpClient Client(WebApplicationFactory<Program> host, string user = TestUsers.GroupAdmin,
        Guid? company = null, bool includeCompany = true)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", user);
        client.DefaultRequestHeaders.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        if (includeCompany)
        {
            client.DefaultRequestHeaders.Add("X-Company-Id", (company ?? TestCompanyIds.CompanyA).ToString("D"));
        }

        return client;
    }

    private static async Task<string> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code)
    {
        Assert.Equal(status, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(text);
        if (code is null)
        {
            Assert.False(body.RootElement.TryGetProperty("code", out _));
        }
        else
        {
            Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        }

        return text;
    }

    private static void PrivateNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("no-cache", response.Headers.Pragma.ToString(), StringComparison.Ordinal);
    }

    private sealed record ReportCall(FinanceContext Context, DateOnly? BusinessDate);

    private sealed class CapturingReports : IFinanceDailyTreasuryReportReadV1
    {
        private readonly List<ReportCall> calls = [];

        public FinanceDailyTreasuryReportOutcomeV1 Outcome { get; init; } = FinanceDailyTreasuryReportOutcomeV1.Found;

        public IReadOnlyList<ReportCall> Calls
        {
            get
            {
                lock (calls)
                {
                    return [.. calls];
                }
            }
        }

        public Task<FinanceDailyTreasuryReportResultV1> ReadAuthorizedAsync(FinanceContext context, DateOnly? businessDate,
            CancellationToken cancellationToken)
        {
            lock (calls)
            {
                calls.Add(new ReportCall(context, businessDate));
            }

            if (Outcome != FinanceDailyTreasuryReportOutcomeV1.Found)
            {
                return Task.FromResult(new FinanceDailyTreasuryReportResultV1(Outcome, null));
            }

            var account = new FinanceDailyTreasuryAccountV1(FinanceTreasuryAccountKindV1.Cash, AccountId, "SENTETIK kasa",
                CurrencyId, "-1.50", "0", "10.25", "-11.75",
                [
                    new FinanceDailyTreasuryMovementV1(FinanceDailyTreasuryMovementSourceV1.Payment, SourceId,
                        FinanceDailyTreasuryMovementDirectionV1.Outgoing, "10.25", "SENTETIK-KTE-1", PartyId, null,
                        "SENTETIK odeme"),
                ]);
            return Task.FromResult(new FinanceDailyTreasuryReportResultV1(Outcome, new FinanceDailyTreasuryReportV1(
                context.CompanyId, businessDate ?? ServerDay, [account],
                [new FinanceDailyTreasuryTotalV1(FinanceTreasuryAccountKindV1.Cash, CurrencyId, 1, "-1.50", "0", "10.25", "-11.75")],
                [new FinanceDailyTreasuryTotalV1(null, CurrencyId, 1, "-1.50", "0", "10.25", "-11.75")])));
        }
    }
}
