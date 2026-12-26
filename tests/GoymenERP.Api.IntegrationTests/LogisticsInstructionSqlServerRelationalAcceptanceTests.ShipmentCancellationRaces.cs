using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-081: the cancellation against an invoice of the same shipment and against a second approval.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_shipment_that_is_on_a_sales_invoice_is_not_cancelled_and_its_stock_stays_out()
    {
        await using var run = await Run.StartAsync();
        await using var cancel = await PendingCancellation.StartAsync(run, "SYN-CANCEL-INVOICED");
        await cancel.InvoiceAsync();
        var before = await cancel.StockAsync();

        // The label trace's last step: this shipment's product names the draft invoice; another product or company does not.
        var mine = Assert.Single(await cancel.InvoicesOfAsync(CompanyA, cancel.ProductId));
        Assert.Equal((cancel.ShipmentId, cancel.ProductId, false), (mine.ShipmentId, mine.ProductId, mine.IsFinal));
        Assert.NotEmpty(mine.DocumentNo);
        Assert.Empty(await cancel.InvoicesOfAsync(CompanyA, Guid.NewGuid()));
        Assert.Empty(await cancel.InvoicesOfAsync(CompanyB, cancel.ProductId));

        using var refused = await cancel.ApproveAsync("SYN-CANCEL-INVOICED-APPROVE");

        var text = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, text);
        Assert.Contains("logistics_shipment_cancel_invoiced", text);
        Assert.Equal(before, await cancel.StockAsync());
        Assert.Equal(0, await cancel.ReversalsAsync());
    }

    [SqlServerFact]
    public async Task An_invoiced_plan_excess_shipment_is_not_cancelled_either()
    {
        await using var run = await Run.StartAsync();
        await using var cancel = await PendingCancellation.StartAsync(run, "SYN-XC-INVOICED", planExcess: true);
        await cancel.InvoiceAsync();
        var before = await cancel.StockAsync();

        using var refused = await cancel.ApproveAsync("SYN-XC-INVOICED-APPROVE");

        var text = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, text);
        Assert.Contains("logistics_shipment_cancel_invoiced", text);
        Assert.Equal(before, await cancel.StockAsync());
        Assert.Equal(0, await cancel.ReversalsAsync());
    }

    [SqlServerFact]
    public async Task An_approval_and_an_invoice_of_the_same_shipment_at_the_same_moment_record_exactly_one_of_them()
    {
        await using var run = await Run.StartAsync();
        await using var cancel = await PendingCancellation.StartAsync(run, "SYN-CANCEL-RACE");

        var approval = Task.Run(() => cancel.ApproveAsync("SYN-CANCEL-RACE-APPROVE"));
        var invoice = Task.Run(async () =>
        {
            try
            {
                await cancel.InvoiceAsync();
                return true;
            }
            catch (SalesDraftStoreException)
            {
                return false;
            }
        });
        using var approved = await approval;
        var invoiced = await invoice;
        var cancelled = approved.StatusCode == HttpStatusCode.OK;

        Assert.True(cancelled != invoiced,
            $"approved={cancelled}, invoiced={invoiced}, {await approved.Content.ReadAsStringAsync()}");
        Assert.Equal(cancelled ? 1 : 0, await cancel.ReversalsAsync());
        Assert.Equal(invoiced ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.InvoiceLines WHERE ShipmentId = @id",
            ("@id", cancel.ShipmentId)));
    }

    [SqlServerFact]
    public async Task Two_approvals_of_one_cancellation_at_the_same_moment_return_the_stock_once_and_it_cannot_be_invoiced()
    {
        await using var run = await Run.StartAsync();
        await using var cancel = await PendingCancellation.StartAsync(run, "SYN-CANCEL-TWICE");
        var before = await cancel.StockAsync();

        var answers = await Task.WhenAll(
            Task.Run(() => cancel.ApproveAsync("SYN-CANCEL-TWICE-ONE")),
            Task.Run(() => cancel.ApproveAsync("SYN-CANCEL-TWICE-TWO")));

        var states = string.Join(" | ", await Task.WhenAll(answers.Select(async answer =>
            $"{(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}")));
        Assert.True(answers.Count(answer => answer.StatusCode == HttpStatusCode.OK) == 1, states);
        Assert.True(answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict) == 1, states);
        Assert.Equal(1, await cancel.ReversalsAsync());
        Assert.Equal((before.Balance + 2m, before.Allocation + 2m), await cancel.StockAsync());
        var late = await Assert.ThrowsAsync<SalesDraftStoreException>(cancel.InvoiceAsync);
        Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, late.Code);
        foreach (var answer in answers) answer.Dispose();
    }

    /// <summary>A 2 kg definite shipment whose cancellation is requested and waits for the decision.</summary>
    private sealed class PendingCancellation : IAsyncDisposable
    {
        private Run run = null!;
        private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host = null!;
        private HttpClient decider = null!;
        private HostedShipmentFixture fixture = null!;
        private readonly Guid cancellationId = Guid.NewGuid();
        private string invoicer = "SENTETIK-invoicer";

        public Guid ShipmentId { get; private set; }

        public static async Task<PendingCancellation> StartAsync(Run run, string code, Action<IServiceCollection>? configure = null,
            bool planExcess = false)
        {
            var self = new PendingCancellation
            {
                run = run,
                fixture = planExcess
                    ? await SeedHostedShipmentAsync(run, code, instructed: 10000m, loaded: 10000m, balance: 12000m, allocated: 10250m)
                    : await SeedHostedShipmentAsync(run, code),
            };
            var exceptionId = Guid.NewGuid();
            if (planExcess)
            {
                var loadedVersion = await ApproveHostedExcessAsync(run, self.fixture, exceptionId, code, loadIt: true);
                self.fixture = self.fixture with { InstructionVersion = loadedVersion };
            }

            var requester = await run.GrantAsync(code + "-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
                LogisticsPermissionManifestV1.ShipmentCancellationsRequest, ErpPermissions.InventoryPhysicalAllocationWrite);
            var deciding = await run.GrantAsync(code + "-DECIDER", CompanyA,
                LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
            self.host = HostedShipmentHost(run, self.fixture, new HostedAllocationReads(self.fixture), requester, configure: configure)
                .WithWebHostBuilder(builder =>
                {
                    builder.UseSetting("BootstrapIdentity:Users:8:UserId", deciding);
                    builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic cancellation decider");
                });
            using var client = HostedClientFor(self.host, requester, CompanyA);
            self.decider = HostedClientFor(self.host, deciding, CompanyA);
            var shipment = planExcess
                ? CreateHostedShipmentRequest(self.fixture, "1", code + "-ship", quantity: "10250", planExcess: [new(exceptionId, "2", "250")])
                : CreateHostedShipmentRequest(self.fixture, "1", code + "-ship");
            self.ShipmentId = shipment.ShipmentId;
            using var shipped = await client.SendAsync(shipment.Message);
            Assert.True(shipped.StatusCode == HttpStatusCode.OK, await shipped.Content.ReadAsStringAsync());
            var version = (await shipped.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!
                .Detail.Instruction.Version.ToString();
            using var requested = await SendCommandAsync(client,
                $"{LogisticsShipmentCancellationEndpoints.Path}/{self.fixture.InstructionId:D}", code + "-REQUEST",
                new RequestShipmentCancellationV1(self.cancellationId, self.ShipmentId, version, "Sentetik iptal."));
            Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
            return self;
        }

        public Task<HttpResponseMessage> ApproveAsync(string key) => SendCommandAsync(decider,
            $"{LogisticsShipmentCancellationEndpoints.Path}/{cancellationId:D}/approve", key,
            new ApproveShipmentCancellationV1("1", Guid.NewGuid(),
                new ShipmentReturnEvidenceV1(DateOnly.FromDateTime(DateTime.UtcNow), "SENTETIK-GIRIS")));

        public Guid ProductId => fixture.ProductId;

        public async Task<IReadOnlyList<SalesShipmentInvoiceV1>> InvoicesOfAsync(Guid companyId, Guid productId)
        {
            var company = new CompanyContext();
            company.Set(companyId);
            var collector = new AuditEventCollector();
            await using var sales = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema)).Options, company);
            return await new SalesStore(sales, company, collector, TimeProvider.System)
                .ReadShipmentInvoicesAsync([(ShipmentId, productId)]);
        }

        /// <summary>The Sales invoice create with the same commit-time shipment read the API host binds.</summary>
        public async Task InvoiceAsync()
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var collector = new AuditEventCollector();
            await using var sales = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
            var store = new SalesStore(sales, company, collector, TimeProvider.System,
                invoiceShipmentCommitRead: new SalesInvoiceShipmentCommitReadHost());
            var day = DateOnly.FromDateTime(DateTime.UtcNow);
            var tax = new SalesLineTaxSnapshot(fixture.ProductId, day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1,
                "Resolved", 20m, "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false);
            var unit = Guid.NewGuid();
            var share = new SalesInvoiceShareInput(Guid.NewGuid(), ShipmentId, Guid.NewGuid(), "IRS-2026-000001", 1, day,
                fixture.Owners.Order, fixture.OrderLineId, 0, fixture.ProductId, unit, 2m, "2",
                new CommercialDraftFields("10", unit, null), tax);
            var terms = SalesDueTerms.Create([new SalesDueInstalment(1, SalesDueBasis.OrderDate, 30, "100")]);
            var id = Guid.NewGuid();
            var envelope = new SalesDraftWriteEnvelope(invoicer, SalesPermissionManifestV1.InvoicesWrite, ["SENTETIK-SALES"],
                "SENTETIK-invoice", null, "invoice-" + id.ToString("N"), "Web", "127.0.0.1", "SENTETIK-agent");
            await store.StoreInvoiceAsync(envelope, new string('a', 64), number => SalesInvoice.Create(id, CompanyA, number,
                new SalesInvoiceHeader(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1", 2, day,
                    new SalesInvoiceRateSnapshot(34.5678m, day, day.AddDays(-1), Guid.NewGuid(), 2)),
                [share], SalesDueDateCalculator.Compute(terms, day, day).DueDates, terms, invoicer, DateTimeOffset.UtcNow));
        }

        public async Task<(decimal Balance, decimal Allocation)> StockAsync() => (
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)),
            await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId)));

        public Task<int> ReversalsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = @kind",
            ("@kind", (int)StockMovementKind.DefiniteShipmentReversal));

        public async ValueTask DisposeAsync()
        {
            decider?.Dispose();
            if (host is not null) await host.DisposeAsync();
        }
    }
}
