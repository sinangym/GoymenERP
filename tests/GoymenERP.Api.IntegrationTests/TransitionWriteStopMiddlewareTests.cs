using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (#1189 7884088731): the single write guard on a minimal host whose endpoints carry real operation names —
/// a stopped group refuses only its own commands (423 naming the group); other groups, invoices and the ledger stay open; a
/// command of two groups is refused while either is stopped; another company is untouched; an unreadable switch refuses only
/// a mapped write (code-less 503); the same Idempotency-Key is refused while stopped without reaching the handler and
/// reaches it unchanged after the restart. A real-host fact checks the one table against the application's endpoints.
/// </summary>
public sealed class TransitionWriteStopMiddlewareTests
{
    private const string BankOnly = "DecideFinanceCreditMovementV1";
    private const string BankAndParty = "RecordFinanceManualBankPaymentV1";
    private const string CashAndParty = "ApproveFinanceCashReceiptV1";
    private const string PartyOnly = "ApproveFinancePartyOffsetV1";
    private const string StockReceipt = "RecordPurchaseGoodsReceiptV1";
    private const string SalesInvoice = "FinalizeSalesInvoiceV1";
    private const string LedgerVoucher = "ApproveAccountingNormalJournalDraftV1";
    private static readonly string[] Operations = [BankOnly, BankAndParty, CashAndParty, PartyOnly, StockReceipt, SalesInvoice, LedgerVoucher];
    private static readonly Guid CompanyA = Guid.Parse("7a000000-0000-4000-8000-0000000000a1");
    private static readonly Guid CompanyB = Guid.Parse("7a000000-0000-4000-8000-0000000000b2");
    private static readonly Guid Unavailable = Guid.Parse("7a000000-0000-4000-8000-0000000000d4");
    private static readonly Guid Invalid = Guid.Parse("7a000000-0000-4000-8000-0000000000e5");
    private static readonly Guid Denied = Guid.Parse("7a000000-0000-4000-8000-0000000000f6");

    [Fact]
    public async Task A_stopped_bank_refuses_only_bank_commands_and_keeps_stock_invoices_and_the_ledger_open()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Bank);

        await AssertStoppedAsync(await host.SendAsync(BankOnly, CompanyA), [TransitionGroupsV1.Bank]);
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Bank]);
        foreach (var open in new[] { CashAndParty, PartyOnly, StockReceipt, SalesInvoice, LedgerVoucher })
            await AssertWroteAsync(await host.SendAsync(open, CompanyA), open);
        foreach (var operation in Operations)
            await AssertReadAsync(await host.SendAsync(operation, CompanyA, HttpMethod.Get));
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyB), "company B");
        Assert.DoesNotContain(host.Handled, handled => handled.StartsWith(BankOnly + "|" + CompanyA, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stopped_stock_refuses_stock_receipts_and_keeps_bank_open_and_both_stopped_refuse_both()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA), [TransitionGroupsV1.Stock]);
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyA), "bank while stock stopped");
        await AssertWroteAsync(await host.SendAsync(SalesInvoice, CompanyA), "invoice while stock stopped");

        host.Switches.Stop(CompanyA, TransitionGroupsV1.Bank);
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Party);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA), [TransitionGroupsV1.Stock]);
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Party, TransitionGroupsV1.Bank]);
        await AssertWroteAsync(await host.SendAsync(LedgerVoucher, CompanyA), "ledger");

        host.Switches.Start(CompanyA, TransitionGroupsV1.Bank);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Stock);
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA), "stock after restart");
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyA), "bank after restart");
        // A command of two groups stays refused while either is stopped.
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Party]);
        await AssertStoppedAsync(await host.SendAsync(CashAndParty, CompanyA), [TransitionGroupsV1.Party]);
    }

    [Fact]
    public async Task The_same_key_is_refused_while_stopped_without_reaching_the_module_and_reaches_it_unchanged_after_restart()
    {
        await using var host = await StartAsync();
        const string key = "SENTETIK-transition-replay";
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), "first");
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), [TransitionGroupsV1.Stock]);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Stock);
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), "after restart");
        Assert.Equal(2, host.Handled.Count(handled => handled == $"{StockReceipt}|{CompanyA}|{key}"));
    }

    [Fact]
    public async Task An_unreadable_switch_refuses_only_mapped_writes_and_an_inaccessible_or_missing_company_passes()
    {
        await using var host = await StartAsync();
        foreach (var company in new[] { Unavailable, Invalid })
        {
            using var refused = await host.SendAsync(BankOnly, company);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            using (var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()))
                Assert.False(body.RootElement.TryGetProperty("code", out _));
            await AssertWroteAsync(await host.SendAsync(SalesInvoice, company), "unmapped");
            await AssertReadAsync(await host.SendAsync(BankOnly, company, HttpMethod.Get));
        }

        await AssertWroteAsync(await host.SendAsync(BankOnly, Denied), "denied company");
        await AssertWroteAsync(await host.SendAsync(BankOnly, null), "no company");
    }

    [Fact]
    public async Task The_one_table_names_real_write_endpoints_of_every_group_and_leaves_invoices_the_ledger_and_the_switch_open()
    {
        Assert.All(TransitionGroupWriteMapV1.Commands, entry =>
        {
            Assert.NotEmpty(entry.Value);
            Assert.All(entry.Value, group => Assert.Contains(group, TransitionGroupsV1.All));
            Assert.Equal(entry.Value.Count, entry.Value.Distinct(StringComparer.Ordinal).Count());
        });
        Assert.All(TransitionGroupsV1.All, group =>
            Assert.Contains(TransitionGroupWriteMapV1.Commands, entry => entry.Value.Contains(group)));
        Assert.Empty(TransitionGroupWriteMapV1.GroupsOf(null));

        await using var factory = new GoymenErpApiFactory();
        _ = factory.Server;
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>() is not null)
            .ToDictionary(endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName,
                endpoint => endpoint, StringComparer.Ordinal);
        foreach (var operation in TransitionGroupWriteMapV1.Commands.Keys)
        {
            Assert.True(endpoints.TryGetValue(operation, out var endpoint), operation);
            var methods = endpoint!.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods;
            Assert.True(methods.All(method => !HttpMethods.IsGet(method)), operation);
        }

        foreach (var open in new[]
                 {
                     "CreateSalesInvoiceV1", "FinalizeSalesInvoiceV1", "FinalizePurchaseIncomingInvoiceV1", "CreatePurchaseOrderV1",
                     "CreateSalesOrderDraftV1", "ApproveAccountingNormalJournalDraftV1", "ApproveAccountingSourceVoucherV1",
                     "CreateAccountingSubledgerControlAccountV1", "RecordSettingsTransitionGroupV1", "RecordSettingsTransitionAutoStopV1",
                 })
        {
            Assert.True(endpoints.ContainsKey(open), open);
            Assert.Empty(TransitionGroupWriteMapV1.GroupsOf(open));
        }
    }

    private static async Task AssertStoppedAsync(HttpResponseMessage response, string[] groups)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Locked, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(TransitionProblemCodesV1.GroupStopped, body.RootElement.GetProperty("code").GetString());
            Assert.Equal(groups, body.RootElement.GetProperty("groups").EnumerateArray().Select(group => group.GetString()).ToArray());
        }
    }

    private static async Task AssertWroteAsync(HttpResponseMessage response, string because)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, because);
            Assert.Equal("wrote", await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task AssertReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("read", await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task<Host> StartAsync()
    {
        var switches = new FakeSwitches();
        var handled = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddProblemDetails();
        builder.Services.AddScoped<CompanyContext>();
        builder.Services.AddScoped<ICompanyContext>(provider => provider.GetRequiredService<CompanyContext>());
        builder.Services.AddSingleton<ISettingsTransitionGroupProviderV1>(switches);
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.TryGetValue("X-Company-Id", out var company))
                context.RequestServices.GetRequiredService<CompanyContext>().Set(Guid.Parse(company.ToString()));
            await next(context);
        });
        app.UseRouting();
        app.UseMiddleware<TransitionWriteStopMiddleware>();
        foreach (var operation in Operations)
        {
            app.MapPost("/" + operation, (HttpContext context) =>
            {
                handled.Enqueue($"{operation}|{context.Request.Headers["X-Company-Id"]}|{context.Request.Headers["Idempotency-Key"]}");
                return Results.Text("wrote");
            }).WithName(operation);
            app.MapGet("/" + operation, () => Results.Text("read")).WithName(operation + "Read");
        }

        await app.StartAsync();
        return new Host(app, switches, handled);
    }

    private sealed class Host(WebApplication app, FakeSwitches switches, ConcurrentQueue<string> handled) : IAsyncDisposable
    {
        public FakeSwitches Switches => switches;
        public IReadOnlyCollection<string> Handled => handled;

        public Task<HttpResponseMessage> SendAsync(string operation, Guid? company, HttpMethod? method = null, string? key = null)
        {
            var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/" + operation);
            request.Headers.Add("Idempotency-Key", key ?? "SENTETIK-transition-" + Guid.NewGuid().ToString("N"));
            if (company is { } id) request.Headers.Add("X-Company-Id", id.ToString("D"));
            return app.GetTestClient().SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class FakeSwitches : ISettingsTransitionGroupProviderV1
    {
        private readonly ConcurrentDictionary<(Guid, string), bool> stopped = new();

        public void Stop(Guid company, string group) => stopped[(company, group)] = true;

        public void Start(Guid company, string group) => stopped[(company, group)] = false;

        public Task<SettingsTransitionGroupsV1> GetGroupsAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            if (companyId == Unavailable) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
            if (companyId == Invalid) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            if (companyId == Denied) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
            return Task.FromResult(new SettingsTransitionGroupsV1(companyId, TransitionGroupsV1.All.Select(group =>
                stopped.TryGetValue((companyId, group), out var value)
                    ? new SettingsTransitionGroupStateV1(group, value ? TransitionGroupStateV1.Stopped : TransitionGroupStateV1.Active, 1)
                    : new SettingsTransitionGroupStateV1(group, TransitionGroupStateV1.NotRecorded, 0)).ToArray()));
        }
    }
}
