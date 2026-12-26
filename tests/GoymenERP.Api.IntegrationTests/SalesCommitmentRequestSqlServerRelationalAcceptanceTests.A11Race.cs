using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A11 / P1: an order line with a 20 t bağlantı share and 8 t definitely shipped, closed while a
/// 1 t shipment comes, against a REAL SQL Server. Every shipment goes through the REAL Logistics shipment endpoint, service,
/// realization transaction (with E's sales order line lock), Inventory participant and stock rows; the closure is the REAL Sales
/// store's force-closure with its same-transaction share release, which takes the same line lock and re-reads shipped from the
/// REAL Logistics loading read port. Only the customer risk gate and the over-delivery gate are SYNTHETIC passing owners (they are
/// not under test here; their real behaviour is proven by their own facts). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    private static readonly string A11RaceShipper = TestUsers.CompanyA;
    private static DateTimeOffset A11RaceT0 => T0.ToUniversalTime();

    /// <summary>The shipment commits first: the closure keeps 9 t and gives 11 t back; a later 1 t shipment is refused.</summary>
    [SqlServerFact]
    public async Task A11_P1_a_shipment_before_the_closure_keeps_9_t_and_returns_11_t_through_the_real_locked_shipment_path_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "p1-ship-first", shareOf: 20m, requested: null);
        var stock = await A11RaceStockAsync(run, draft, line, "P1-SHIP-FIRST");
        await using var host = A11RaceHost(run);
        await GrantAsync(run, A11RaceShipper, Company, ErpPermissions.LogisticsShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite);
        using var client = A11RaceClient(host);

        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 8m, "p1-sf-8"));
        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 1m, "p1-sf-1"));

        await using (var scope = run.Scope())
        {
            await A11RaceCloseAsync(run, scope.Store, draft, line, planShipped: 9m, duringLockedRead: null);
        }

        await A11RaceAssertAsync(run, draft, line, contractId, stock, shipped: 9m, share: 9m, released: -11m, movements: 2);
        var late = await A11RaceShipAsync(run, client, stock, 1m, "p1-sf-late");
        Assert.NotEqual(HttpStatusCode.OK, late.StatusCode);
        await A11RaceAssertAsync(run, draft, line, contractId, stock, shipped: 9m, share: 9m, released: -11m, movements: 2);
    }

    /// <summary>
    /// The closure holds the line lock first and a 1 t shipment arrives meanwhile: the shipment waits on (or is refused by) the
    /// line lock, never interleaves; the closure keeps 8 t and gives 12 t back, and the shipment and the next one are refused.
    /// </summary>
    [SqlServerFact]
    public async Task A11_P1_a_shipment_during_the_closure_waits_on_the_line_lock_the_closure_keeps_8_t_and_the_shipment_is_refused_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "p1-close-first", shareOf: 20m, requested: null);
        var stock = await A11RaceStockAsync(run, draft, line, "P1-CLOSE-FIRST");
        await using var host = A11RaceHost(run);
        await GrantAsync(run, A11RaceShipper, Company, ErpPermissions.LogisticsShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite);
        using var client = A11RaceClient(host);
        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 8m, "p1-cf-8"));

        Task<HttpResponseMessage>? racing = null;
        var finishedWhileLocked = false;
        await using (var scope = run.Scope())
        {
            await A11RaceCloseAsync(run, scope.Store, draft, line, planShipped: 8m, duringLockedRead: async () =>
            {
                // The closure holds the line lock and has read 8 t: a real 1 t shipment starts now and must not get through.
                racing = A11RaceShipAsync(run, client, stock, 1m, "p1-cf-race");
                finishedWhileLocked = await Task.WhenAny(racing, Task.Delay(TimeSpan.FromSeconds(4))) == racing
                    && (await racing).StatusCode == HttpStatusCode.OK;
            });
        }

        Assert.False(finishedWhileLocked, "P1: a shipment was recorded while the closure held the line lock.");
        var raced = await racing!;
        Assert.NotEqual(HttpStatusCode.OK, raced.StatusCode);
        await A11RaceAssertAsync(run, draft, line, contractId, stock, shipped: 8m, share: 8m, released: -12m, movements: 1);

        var next = await A11RaceShipAsync(run, client, stock, 1m, "p1-cf-next");
        Assert.NotEqual(HttpStatusCode.OK, next.StatusCode);
        await A11RaceAssertAsync(run, draft, line, contractId, stock, shipped: 8m, share: 8m, released: -12m, movements: 1);
    }

    private static async Task<decimal> A11LoadingShippedAsync(Run run, Guid orderId, Guid line)
    {
        using var scope = run.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
        var answer = await scope.ServiceProvider.GetRequiredService<ISalesOrderLoadingReadPortV1>().ReadOrderLoadingAsync(orderId);
        return answer.Lines.Where(item => item.OrderLineId == line).Sum(item => item.Shipped);
    }

    private static async Task A11RaceOkAsync(HttpResponseMessage response) =>
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

    private sealed record A11RaceStock(Guid InstructionId, Guid InstructionLineId, Guid AllocationId, Guid LabelId);

    private static async Task A11RaceAssertAsync(Run run, SalesOrderDraft draft, Guid line, Guid contractId, A11RaceStock stock,
        decimal shipped, decimal share, decimal released, int movements)
    {
        // Order, bağlantı share, contract, Logistics shipments, Inventory allocation and movements, read together.
        Assert.Equal(shipped, await A11LoadingShippedAsync(run, draft.Id, line));
        Assert.Equal((share, released), (await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)),
            await run.ScalarAsync<decimal>(LastRevision("[Delta]"), ("@l", line))));
        Assert.Equal(share, await AllocatedAsync(run, contractId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftForceClosures] WHERE [DraftId] = @d", ("@d", draft.Id)));
        Assert.Equal(20m - shipped, await run.ScalarAsync<decimal>("SELECT [RemainingKg] FROM [inventory].[Allocations] WHERE [Id] = @a",
            ("@a", stock.AllocationId)));
        Assert.Equal(movements, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [inventory].[Movements] WHERE [CompanyId] = @c",
            ("@c", Company)));
    }

    private static Task<SalesDraftStateResult?> A11RaceCloseAsync(Run run, SalesStore store, SalesOrderDraft draft, Guid line,
        decimal planShipped, Func<Task>? duringLockedRead)
    {
        var envelope = run.Envelope($"p1-close-{draft.Id:N}", Approver, SalesPermissionManifestV1.OrdersApprove);
        return store.ForceCloseDraftAsync(envelope, Hash(envelope.IdempotencyKey), SalesDraftCommands.ForceCloseV1, draft.Id,
            (d, plan, now) => d.ForceClose(draft.Version, Approver, "SENTETIK kapanış", plan.Impact, plan.Lines, now), A11ForceClosedAudit,
            (_, _) => Task.FromResult(new SalesForceClosurePlan(new ForceClosureImpactSnapshot(new string('e', 64),
                [new(SalesCancellationImpactSourcesV1.ActiveAllocations, SalesCancellationImpactStatusesV1.None, false)]),
                [new ForceClosureLineInput(line, planShipped)])),
            default,
            (_, token) => store.ReleaseSharesOnOrderEndAsync(envelope, new SalesOrderEndShareRelease(draft.Id, SalesOrderEndKind.Closed,
                [new SalesOrderEndLineShare(line, planShipped)],
                async _ =>
                {
                    var shipped = await A11LoadingShippedAsync(run, draft.Id, line);
                    if (duringLockedRead is not null) await duringLockedRead();
                    return new Dictionary<Guid, decimal?> { [line] = shipped };
                }), token));
    }

    private static async Task<A11RaceStock> A11RaceStockAsync(Run run, SalesOrderDraft draft, Guid line, string label, decimal kg = 20m)
    {
        var orderLine = draft.Lines.Single(item => item.Id == line);
        var (allocationId, labelId, lotId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var location = await run.ScalarAsync<Guid>("SELECT TOP (1) [Id] FROM [organization].[Locations] WHERE [CompanyId] = @c ORDER BY [Id]",
            ("@c", Company));
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        company.Set(Company);
        // The shipment payment gate needs the customer's working terms; this SENTETIK customer is on credit.
        await using (var finance = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).Options, company))
        {
            await FinanceWorkingTermsTestSeed.CreditAsync(finance, Company, draft.Header.PartyId, draft.Header.CompanyAccountId);
        }

        await using (var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema)).Options, company))
        {
            inventory.Lots.Add(new LotRow { Id = lotId, CompanyId = Company, ProductId = orderLine.Product.ProductId, Version = 1,
                CreatedAtUtc = A11RaceT0, CreatedBy = "SENTETIK" });
            inventory.Labels.Add(new LabelRow { Id = labelId, CompanyId = Company, Code = label, ProductId = orderLine.Product.ProductId,
                ProductVersion = orderLine.Product.ProductVersion, LotId = lotId, RequiredDocumentsJson = "[]", Version = 1,
                CreatedAtUtc = A11RaceT0, UpdatedAtUtc = A11RaceT0 });
            inventory.Balances.Add(new BalanceRow { Id = Guid.NewGuid(), CompanyId = Company, OwnerKind = (int)StockPartyKind.Company,
                OwnerId = Company, CustodianKind = (int)StockPartyKind.Company, CustodianId = Company, LocationId = location,
                LabelId = labelId, ProductId = orderLine.Product.ProductId, Block = (int)BlockState.Free, QuantityKg = kg });
            inventory.Allocations.Add(new AllocationRow { Id = allocationId, CompanyId = Company, OwnerKind = (int)StockPartyKind.Company,
                OwnerId = Company, CustodianKind = (int)StockPartyKind.Company, CustodianId = Company, LocationId = location,
                LabelId = labelId, Block = (int)BlockState.Free, DemandKind = InventoryAllocationDemandKindsV1.SalesOrderLine,
                DemandId = draft.Id, DemandLineId = line, DemandProductId = orderLine.Product.ProductId,
                DemandProductVersion = orderLine.Product.ProductVersion, Reason = "SENTETIK P1 race allocation",
                AllocatedKg = kg, RemainingKg = kg, Status = (int)StockAllocationStatus.Active, Version = 1,
                CreatedAtUtc = A11RaceT0, UpdatedAtUtc = A11RaceT0 });
            await inventory.SaveChangesAsync();
        }

        using var scope = run.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
        var store = scope.ServiceProvider.GetRequiredService<ILogisticsInstructionStore>();
        var stored = (await store.StoreInstructionAsync(LogisticsEnvelope($"{label}-create"), Hash($"{label}-create"), Day, () =>
        {
            var instruction = LoadingInstruction.Create(Guid.NewGuid(), Company, draft.Header.PartyId, draft.Header.CompanyAccountId, T0);
            instruction.AddLine(instruction.Version, Guid.NewGuid(), new SourceOrderLineRef(draft.Id, line, draft.Revision),
                orderLine.Product.ProductId, KgUnit, allocationId, Kg(kg), T0);
            return instruction;
        })).Instruction.Instruction;
        var lineId = Assert.Single(stored.Lines).Id;
        var issued = (await store.MutateInstructionAsync(LogisticsEnvelope($"{label}-issue"), Hash($"{label}-issue"), LogisticsCommands.IssueV1,
            stored.Id, (instruction, now) => instruction.Issue(stored.Version, now), A11RaceIssued))!.Instruction.Instruction;
        await store.MutateInstructionAsync(LogisticsEnvelope($"{label}-load"), Hash($"{label}-load"), LogisticsCommands.RecordLoadV1,
            stored.Id, (instruction, now) => instruction.RecordLoad(issued.Version, Guid.NewGuid(), lineId, Kg(kg), MeasurementKind.Measured, now),
            A11RaceLoaded);
        return new(stored.Id, lineId, allocationId, labelId);
    }

    private static async Task<HttpResponseMessage> A11RaceShipAsync(Run run, HttpClient client, A11RaceStock stock, decimal quantity, string key)
    {
        var instructionVersion = await run.ScalarAsync<long>("SELECT [Version] FROM [logistics].[LoadingInstructions] WHERE [Id] = @i",
            ("@i", stock.InstructionId));
        var allocationVersion = await run.ScalarAsync<long>("SELECT [Version] FROM [inventory].[Allocations] WHERE [Id] = @a",
            ("@a", stock.AllocationId));
        var labelVersion = await run.ScalarAsync<long>("SELECT [Version] FROM [inventory].[Labels] WHERE [Id] = @l", ("@l", stock.LabelId));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{LogisticsEndpoints.InstructionsPath}/{stock.InstructionId:D}/lines/{stock.InstructionLineId:D}/shipments");
        request.Content = JsonContent.Create(new RecordShipmentRequest(instructionVersion.ToString(CultureInfo.InvariantCulture), Guid.NewGuid(),
            stock.AllocationId, allocationVersion.ToString(CultureInfo.InvariantCulture), labelVersion.ToString(CultureInfo.InvariantCulture),
            Guid.NewGuid(), quantity.ToString(CultureInfo.InvariantCulture), A11RaceT0.AddMinutes(10)));
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"SENTETIK-{key}");
        var response = await client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> A11RaceHost(Run run) =>
        run.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISalesShipmentRiskGateReadPortV1>();
            services.AddSingleton<ISalesShipmentRiskGateReadPortV1, A11PassingRiskGate>();
            services.RemoveAll<ISalesOverDeliveryGatePortV1>();
            services.AddSingleton<ISalesOverDeliveryGatePortV1, A11PassingOverDeliveryGate>();
        }));

    private static HttpClient A11RaceClient(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", A11RaceShipper);
        client.DefaultRequestHeaders.Add("X-Company-Id", Company.ToString("D"));
        return client;
    }

    private sealed class A11PassingRiskGate : ISalesShipmentRiskGateReadPortV1
    {
        public Task<SalesShipmentRiskGateReadV1> GetAsync(Guid orderId, Guid loadingInstructionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesShipmentRiskGateReadV1(orderId, loadingInstructionId, SalesShipmentRiskResultV1.Within, null,
                new SalesShipmentRiskExceptionReadV1(orderId, loadingInstructionId, SalesShipmentRiskExceptionStatusV1.None, null, null),
                SalesShipmentRiskGateContractV1.Version));
    }

    private sealed class A11PassingOverDeliveryGate : ISalesOverDeliveryGatePortV1
    {
        public Task<SalesOverDeliveryGateReadV1> EvaluateAsync(SalesOverDeliveryGateRequestV1 request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOverDeliveryGateReadV1(request.OrderId, request.LineId, SalesOverDeliveryGateResultV1.Pass, null,
                SalesOverDeliveryGateContractV1.Version));
    }
}
