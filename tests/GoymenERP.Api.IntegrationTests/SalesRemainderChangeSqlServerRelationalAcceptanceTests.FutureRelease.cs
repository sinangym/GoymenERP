using System.Data.Common;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S15 (Sinan, 20 Dec 2026; AG-058-41) against a REAL SQL Server: the native remainder approval under its owned decision boundary
/// releases the future-supply allocation its reduction no longer needs through the REAL host participant and the REAL Inventory
/// writer, in the decision's own transaction. The order is 10 kg, 6 loaded / 4 shipped, with a 6 kg future allocation; the approved
/// revision to 8 kg leaves 8 − 4 = 4 kg open, so 2 kg are released. An owner refusal AFTER Inventory wrote is rolled back to the
/// release savepoint while the key's terminal answer is still recorded. Owner product/unit/supply/schedule answers are explicitly
/// synthetic. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesRemainderChangeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task S15_an_owned_remainder_approval_releases_the_future_supply_its_reduction_no_longer_needs_in_the_same_transaction_once()
    {
        await using var run = await Run.StartAsync();
        var id = await SeedOwnedRemainder(run);
        var allocation = await SeedFutureAllocationAsync(run, id, "6");
        var key = "s15-release-" + id.ToString("N");
        await using (var safe = RemainderScopeWith(run, SyntheticOwnerReleases()))
        {
            var first = await DecideOwnedRemainder(safe, id, key, approve: true);
            Assert.Equal("6", first.Detail.Draft.Version);
            var replay = await DecideOwnedRemainder(safe, id, key, approve: true);
            Assert.True(replay.IsReplay);
        }

        Assert.Equal("8", (await run.HeaderAsync(id)).QuantityText);
        Assert.Equal((4m, 2m), await FutureAllocationAsync(run, allocation));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages WHERE EventType=@event",
            ("@event", InventoryFutureAllocationReleasedOutboxV1.EventType)));
    }

    [SqlServerFact]
    public async Task S15_an_owner_refusal_after_inventory_wrote_rolls_back_to_the_release_savepoint_and_the_terminal_answer_is_recorded()
    {
        await using var run = await Run.StartAsync();
        var id = await SeedOwnedRemainder(run);
        var allocation = await SeedFutureAllocationAsync(run, id, "6");
        var key = "s15-refused-" + id.ToString("N");
        var before = await run.EffectsAsync(id);
        await using (var safe = RemainderScopeWith(run, new RefuseAfterWrite(SyntheticOwnerReleases())))
        {
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => DecideOwnedRemainder(safe, id, key, approve: true));
            Assert.Equal((409, InventoryFutureAllocationCodesV1.PhysicalReleaseUnavailable), (refused.Status, refused.Code));
            // The key's recorded answer: the same refusal again, Inventory not asked a second time.
            var again = await Assert.ThrowsAsync<SalesDraftServiceException>(() => DecideOwnedRemainder(safe, id, key, approve: true));
            Assert.Equal(refused.Code, again.Code);
        }

        // Inventory's release was written and then rolled back to the savepoint; the decision was not made.
        Assert.Equal((6m, 0m), await FutureAllocationAsync(run, allocation));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages WHERE EventType=@event",
            ("@event", InventoryFutureAllocationReleasedOutboxV1.EventType)));
        Assert.Equal("10", (await run.HeaderAsync(id)).QuantityText);
        Assert.Equal(before.DraftVersion, (await run.EffectsAsync(id)).DraftVersion);
        Assert.Equal(1, await run.AttemptsAsync(key));
    }

    private static Task<(decimal Remaining, decimal Released)> FutureAllocationAsync(Run run, Guid allocation) =>
        Task.WhenAll(
                run.ScalarAsync<decimal>("SELECT RemainingQuantity FROM inventory.FutureSupplyAllocations WHERE Id=@id", ("@id", allocation)),
                run.ScalarAsync<decimal>("SELECT ReleasedQuantity FROM inventory.FutureSupplyAllocations WHERE Id=@id", ("@id", allocation)))
            .ContinueWith(task => (task.Result[0], task.Result[1]), TaskScheduler.Default);

    /// <summary>A real future-supply allocation of the order's single line, written by the real Inventory writer (synthetic owners).</summary>
    private static async Task<Guid> SeedFutureAllocationAsync(Run run, Guid draftId, string quantity)
    {
        var company = FutureCompany();
        var audit = new AuditEventCollector();
        await using var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        await inventory.Database.MigrateAsync();
        var lineId = await run.ScalarAsync<Guid>("SELECT TOP (1) [LineId] FROM [sales].[DraftLines] WHERE [DraftId] = @id", ("@id", draftId));
        var allocation = Guid.NewGuid();
        var purchaseOrder = Guid.NewGuid();
        var purchaseLine = Guid.NewGuid();
        var writer = new InventoryFutureAllocationWriter(inventory, company, audit, new SalesOrderLineSerializationLockHostBinder(company),
            new PurchaseLineSerializationLockHostBinder(company), new SyntheticSupply(purchaseOrder, purchaseLine),
            new SyntheticDemand(draftId, lineId), new SyntheticKilograms(), TimeProvider.System);
        var created = await writer.CreateAsync(new(allocation, draftId, lineId, purchaseOrder, purchaseLine, quantity, KgUnit,
                "SENTETIK gelecek tedarik ayırması"),
            new(run.Actor, ErpPermissions.InventoryFutureAllocationWrite, ["SENTETIK-INVENTORY"], run.Correlation, null,
                "s15-seed-" + allocation.ToString("N"), "Web"), new AllowFence());
        Assert.Equal(quantity, created.Allocation.RemainingQuantity);
        return allocation;
    }

    private static CompanyContext FutureCompany()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return company;
    }

    /// <summary>The real Inventory release port with synthetic kilogram and schedule owners.</summary>
    private static IInventoryFutureAllocationReleasePortV1 SyntheticOwnerReleases()
    {
        var company = FutureCompany();
        return new InventoryFutureAllocationReleasePort(company, new PurchaseLineSerializationLockHostBinder(company), TimeProvider.System,
            new SyntheticKilograms(), new SyntheticSchedule());
    }

    /// <summary>Lets the real Inventory reduction WRITE, then answers a terminal owner refusal (the savepoint must undo the write).</summary>
    private sealed class RefuseAfterWrite(IInventoryFutureAllocationReleasePortV1 inner) : IInventoryFutureAllocationReleasePortV1
    {
        public async Task<IInventoryFutureAllocationReleaseSessionV1> EnlistAsync(DbConnection connection, DbTransaction transaction,
            CancellationToken cancellationToken = default) => new Session(await inner.EnlistAsync(connection, transaction, cancellationToken));

        private sealed class Session(IInventoryFutureAllocationReleaseSessionV1 inner) : IInventoryFutureAllocationReleaseSessionV1
        {
            public async Task<InventoryFutureDemandReductionResultV1> ReduceDemandAsync(InventoryFutureDemandReductionRequestV1 request,
                InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
            {
                await inner.ReduceDemandAsync(request, metadata, cancellationToken);
                throw new InventoryAllocationException(409, InventoryFutureAllocationCodesV1.PhysicalReleaseUnavailable);
            }

            public Task<IReadOnlyList<InventoryFutureAllocationViewV1>> ListActiveByPurchaseLineAsync(Guid purchaseOrderLineId,
                CancellationToken cancellationToken = default) => inner.ListActiveByPurchaseLineAsync(purchaseOrderLineId, cancellationToken);

            public Task<IReadOnlyList<InventoryFutureAllocationViewV1>> ListActiveByDemandLineAsync(Guid salesOrderLineId,
                CancellationToken cancellationToken = default) => inner.ListActiveByDemandLineAsync(salesOrderLineId, cancellationToken);

            public Task<InventoryFutureAllocationViewV1> ReleaseAsync(InventoryFutureAllocationReleaseRequestV1 request,
                InventoryCommandMetadata metadata, CancellationToken cancellationToken = default) =>
                inner.ReleaseAsync(request, metadata, cancellationToken);

            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    private sealed class SyntheticDemand(Guid orderId, Guid lineId) : IInventoryFutureDemandSourceV1
    {
        public Task<InventoryFutureDemandSourceAnswerV1> GetDemandLineAsync(Guid salesOrderId, Guid salesLineId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryFutureDemandSourceAnswerV1(InventoryFutureDemandSourceOutcomeV1.Open,
                new(orderId, lineId, Product, "7", KgUnit, "6")));
    }

    private sealed class SyntheticSupply(Guid purchaseOrder, Guid purchaseLine) : IInventoryFutureSupplySourceV1
    {
        public Task<InventoryFutureSupplySourceAnswerV1> GetAllocatableLineAsync(Guid orderId, Guid lineId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryFutureSupplySourceAnswerV1(InventoryFutureSupplySourceOutcomeV1.Allocatable,
                new(purchaseOrder, purchaseLine, Product, "7", KgUnit, "10", 1)));
    }

    private sealed class SyntheticKilograms : IInventoryFutureUnitConverterV1
    {
        public Task<InventoryFutureUnitConversionV1> ConvertAsync(Guid productId, string productVersion, decimal quantity, Guid fromUnitId,
            Guid toUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryFutureUnitConversionV1(InventoryFutureUnitConversionOutcomeV1.Converted, quantity));

        public Task<InventoryFutureUnitConversionV1> ConvertToKilogramsAsync(Guid productId, string productVersion, decimal quantity,
            Guid fromUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryFutureUnitConversionV1(InventoryFutureUnitConversionOutcomeV1.Converted, quantity));
    }

    private sealed class SyntheticSchedule : IInventoryFutureSupplyScheduleSourceV1
    {
        public Task<InventoryFutureSupplyScheduleV1> GetLineScheduleAsync(Guid orderId, Guid lineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryFutureSupplyScheduleV1(true, orderId, lineId, new DateOnly(2026, 12, 1)));
    }

    private sealed class AllowFence : IInventoryFutureAllocationAuthorityFenceV1
    {
        public Task RequireStillAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
