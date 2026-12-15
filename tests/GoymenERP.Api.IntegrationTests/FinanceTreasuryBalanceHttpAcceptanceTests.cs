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
/// H-2 (FNS-D204, treasury desk): <c>GET /api/v1/finance/treasury-balances/{kind}/{accountId}?throughDate=</c> over HTTP.
/// The owner (<see cref="IFinanceTreasuryBalanceReadV1"/>) is a capturing stand-in, so these facts hold the route's own
/// duties: authentication and company context, the exact <c>bank</c>/<c>cash</c> kind and ISO date gates, a
/// server-resolved context, and outcome → status (Denied 403, NotFound 404, Unavailable 503 — never a zero balance).
/// The owner's ledger rules are proven in <c>FinanceTreasuryBalanceReadServiceTests</c>.
/// </summary>
public sealed class FinanceTreasuryBalanceHttpAcceptanceTests(GoymenErpApiFactory factory)
    : IClassFixture<GoymenErpApiFactory>
{
    private const string Path = FinanceEndpoints.TreasuryBalancesPath;
    private const string GroupAdminUserId = "20000000-0000-0000-0000-000000000003";
    private static readonly Guid AccountId = Guid.Parse("30b00000-0000-4000-8000-000000000001");
    private static readonly Guid CurrencyId = Guid.Parse("30b00000-0000-4000-8000-000000000002");
    private static string BankPath => $"{Path}/bank/{AccountId:D}";
    private static string CashPath => $"{Path}/cash/{AccountId:D}";

    [Fact]
    public async Task Registration_grants_nothing_and_the_real_owner_refuses_the_route()
    {
        // The unmodified host: the real owner behind the real permission port. No role holds
        // finance.treasury-balance.read, so even the group administrator is refused before the ledger is read.
        using var client = Client(factory);
        using var bank = await client.GetAsync(BankPath + "?throughDate=2026-12-14");
        using var cash = await client.GetAsync(CashPath);

        foreach (var response in new[] { bank, cash })
        {
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
            PrivateNoStore(response);
        }
    }

    [Fact]
    public async Task An_anonymous_caller_a_request_without_a_company_and_a_foreign_company_never_reach_the_owner()
    {
        var owner = new CapturingBalances();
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
            using var bank = await client.GetAsync(BankPath);
            using var cash = await client.GetAsync(CashPath + "?throughDate=2026-12-14");
            Assert.Equal(expected, bank.StatusCode);
            Assert.Equal(expected, cash.StatusCode);
        }

        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task The_company_and_actor_are_the_servers_and_the_route_hands_kind_account_and_date_to_the_owner()
    {
        var owner = new CapturingBalances();
        using var host = Host(owner);
        using var client = Client(host);
        var correlation = client.DefaultRequestHeaders.GetValues("X-Correlation-Id").Single();

        using var bank = await client.GetAsync(BankPath + "?throughDate=2026-12-14");
        using var cash = await client.GetAsync(CashPath + "?throughDate=2026-01-31");
        using var allFacts = await client.GetAsync(CashPath);

        foreach (var response in new[] { bank, cash, allFacts })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            PrivateNoStore(response);
        }

        Assert.Equal(
            [
                (FinanceTreasuryAccountKindV1.Bank, AccountId, (DateOnly?)new DateOnly(2026, 12, 14)),
                (FinanceTreasuryAccountKindV1.Cash, AccountId, (DateOnly?)new DateOnly(2026, 1, 31)),
                (FinanceTreasuryAccountKindV1.Cash, AccountId, (DateOnly?)null),
            ],
            owner.Calls.Select(call => (call.Kind, call.AccountId, call.ThroughDate)));
        Assert.All(owner.Calls, call =>
        {
            // Bootstrap subjects are resolved to the Identity user id before the Finance owner is called.
            Assert.Equal(GroupAdminUserId, call.Context.ActorId);
            Assert.Equal(TestCompanyIds.CompanyA, call.Context.CompanyId);
            Assert.Equal(correlation, call.Context.CorrelationId);
        });
    }

    [Fact]
    public async Task The_answer_carries_the_owners_balance_text_and_currency_unchanged_in_the_versioned_shape()
    {
        var owner = new CapturingBalances { Balance = "-1234.5600" };
        using var host = Host(owner);
        using var client = Client(host);

        using var response = await client.GetAsync(BankPath + "?throughDate=2026-12-14");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        using (var document = JsonDocument.Parse(text))
        {
            Assert.Equal(
                ["accountId", "balance", "companyId", "currencyId", "kind", "throughDate"],
                document.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal("Bank", document.RootElement.GetProperty("kind").GetString());
            Assert.Equal("-1234.5600", document.RootElement.GetProperty("balance").GetString());
            Assert.Equal("2026-12-14", document.RootElement.GetProperty("throughDate").GetString());
        }

        Assert.Equal(
            new FinanceTreasuryBalanceResponseV1(TestCompanyIds.CompanyA, FinanceTreasuryAccountKindV1.Bank, AccountId,
                CurrencyId, new DateOnly(2026, 12, 14), "-1234.5600"),
            await response.Content.ReadFromJsonAsync<FinanceTreasuryBalanceResponseV1>(FinanceJson.CreateOptions()));

        using var allFacts = await client.GetAsync(CashPath);
        using var allFactsBody = JsonDocument.Parse(await allFacts.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, allFactsBody.RootElement.GetProperty("throughDate").ValueKind);
        Assert.Equal("Cash", allFactsBody.RootElement.GetProperty("kind").GetString());
    }

    [Theory]
    [InlineData(ReadOutcome.Denied, 403, "forbidden")]
    [InlineData(ReadOutcome.Unavailable, 503, "service_unavailable")]
    [InlineData(ReadOutcome.NotFound, 404, null)]
    public async Task A_read_failure_exposes_only_the_public_error_boundary_and_never_a_zero_balance(ReadOutcome outcome,
        int status, string? code)
    {
        var owner = new CapturingBalances { Outcome = outcome };
        using var host = Host(owner);
        using var client = Client(host);

        using var bank = await client.GetAsync(BankPath + "?throughDate=2026-12-14");
        using var cash = await client.GetAsync(CashPath);

        foreach (var response in new[] { bank, cash })
        {
            var body = await AssertProblemAsync(response, (HttpStatusCode)status, code);
            PrivateNoStore(response);
            Assert.DoesNotContain(AccountId.ToString("D"), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"balance\"", body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(2, owner.Calls.Count);
    }

    [Theory]
    [InlineData("throughDate=2026-9-3")]
    [InlineData("throughDate=01/02/2026")]
    [InlineData("throughDate=2026-12-14T00:00:00")]
    [InlineData("throughDate=%202026-12-14")]
    [InlineData("throughDate=2026-02-30")]
    [InlineData("throughDate=")]
    [InlineData("throughDate=2026-12-14&throughDate=2026-12-14")]
    public async Task A_through_date_that_is_not_one_exact_ISO_day_is_refused_before_the_owner(string query)
    {
        var owner = new CapturingBalances();
        using var host = Host(owner);
        using var client = Client(host);

        using var response = await client.GetAsync($"{BankPath}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task A_kind_other_than_bank_or_cash_or_an_id_that_is_not_a_guid_is_not_found_and_the_route_is_read_only()
    {
        var owner = new CapturingBalances();
        using var host = Host(owner);
        using var client = Client(host);

        using var upper = await client.GetAsync($"{Path}/Bank/{AccountId:D}");
        using var pos = await client.GetAsync($"{Path}/pos/{AccountId:D}");
        using var credit = await client.GetAsync($"{Path}/credit/{AccountId:D}");
        using var notGuid = await client.GetAsync($"{Path}/bank/not-a-guid");
        using var post = await client.PostAsJsonAsync(BankPath, new { balance = "0" });
        using var delete = await client.DeleteAsync(CashPath);

        foreach (var response in new[] { upper, pos, credit, notGuid })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        foreach (var response in new[] { post, delete })
        {
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }

        Assert.Empty(owner.Calls);
    }

    private WebApplicationFactory<Program> Host(CapturingBalances owner) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFinanceTreasuryBalanceReadV1>();
            services.AddSingleton<IFinanceTreasuryBalanceReadV1>(owner);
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

    private sealed record BalanceCall(FinanceContext Context, FinanceTreasuryAccountKindV1 Kind, Guid AccountId,
        DateOnly? ThroughDate);

    private sealed class CapturingBalances : IFinanceTreasuryBalanceReadV1
    {
        private readonly List<BalanceCall> calls = [];

        public ReadOutcome Outcome { get; init; } = ReadOutcome.Found;

        public string Balance { get; init; } = "100.00";

        public IReadOnlyList<BalanceCall> Calls
        {
            get
            {
                lock (calls)
                {
                    return [.. calls];
                }
            }
        }

        public Task<ReadResult<FinanceTreasuryBalanceViewV1>> ReadAuthorizedAsync(FinanceContext context,
            FinanceTreasuryAccountKindV1 kind, Guid accountId, DateOnly? throughDate, CancellationToken cancellationToken)
        {
            lock (calls)
            {
                calls.Add(new BalanceCall(context, kind, accountId, throughDate));
            }

            return Task.FromResult(new ReadResult<FinanceTreasuryBalanceViewV1>(Outcome, Outcome == ReadOutcome.Found
                ? new FinanceTreasuryBalanceViewV1(context.CompanyId, kind, accountId, CurrencyId, throughDate, Balance)
                : null));
        }
    }
}
