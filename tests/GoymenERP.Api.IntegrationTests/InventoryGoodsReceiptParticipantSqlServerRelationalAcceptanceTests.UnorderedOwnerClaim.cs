using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data;
using Microsoft.Data.SqlClient;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Unordered_owner_claim_and_native_stock_commit_once_and_original_key_reads_both_immutable_receipts()
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var source = await RecordPhysicalOccurrence(run, db, company, audit, writer);
        var request = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(),
            "SYN-NOPO-CLAIM", null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), source.Source.AcceptedQuantity);
        var envelope = PhysicalEnvelope(run, "nopo-shared-claim", "nopo-original");
        var owner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            Assert.Null(await owner.ReadReplayAsync(CompanyA, source.Source.AcceptanceId, source.Source.AcceptanceLineId, request, envelope, default));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(source, request), ReceiptMetadata(run, envelope.IdempotencyKey, envelope.CorrelationId));
            var committed = await owner.StageAsync(source, request, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), envelope, _ => Task.CompletedTask, default);
            Assert.False(committed.IsReplay);
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        var occurrenceBefore = await run.ScalarAsync<string>("SELECT RecordJson FROM purchasing.UnorderedAcceptanceFacts WHERE AcceptanceId=@id", ("@id", source.Source.AcceptanceId));
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var replay = await owner.ReadReplayAsync(CompanyA, source.Source.AcceptanceId, source.Source.AcceptanceLineId,
                request, envelope with { CorrelationId = "nopo-retry" }, default);
            Assert.NotNull(replay); Assert.True(replay.IsReplay); Assert.Equal("nopo-original", replay.OriginalCorrelationId);
            var retained = await owner.ReadExistingAsync(CompanyA, source.Source.AcceptanceId, source.Source.AcceptanceLineId, default);
            Assert.NotNull(retained);
            Assert.Equal(request.ReceiptId, retained.Physical.ReceiptId);
            Assert.Equal("nopo-original", retained.Stock.OriginalCorrelationId);
            Assert.Null(await owner.ReadExistingAsync(CompanyA, source.Source.AcceptanceId, Guid.NewGuid(), default));
            Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => owner.ReadExistingAsync(Guid.NewGuid(),
                source.Source.AcceptanceId, source.Source.AcceptanceLineId, default))).Status);
            var stock = await inventory.ReadUnorderedReplayAsync(request.ReceiptId, ReceiptMetadata(run, envelope.IdempotencyKey, "nopo-retry"));
            Assert.NotNull(stock); Assert.Equal(replay.Record.Stock, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock.OriginalResult));
            var conflict = await Assert.ThrowsAsync<PurchasingServiceException>(() => owner.ReadReplayAsync(CompanyA,
                source.Source.AcceptanceId, source.Source.AcceptanceLineId, request with { MeasuredQuantityKg = "1" }, envelope, default));
            Assert.Equal(409, conflict.Status);
            await tx.CommitAsync();
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts WHERE ReceiptId=@id", ("@id", request.ReceiptId)));
        Assert.Equal(occurrenceBefore, await run.ScalarAsync<string>("SELECT RecordJson FROM purchasing.UnorderedAcceptanceFacts WHERE AcceptanceId=@id", ("@id", source.Source.AcceptanceId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoices"));
        // A retained success does not depend on today's supplier/product/profile/location eligibility.
        // These mutable readers are deliberately absent: any accidental re-read makes the host refuse.
        var authority = new UnorderedReloadAuthority();
        var host = new PurchaseUnorderedPhysicalReceiptHostV1(db, company, new FixedCurrentUser(run.Actor, CompanyA), authority,
            new CorrelationContext(), owner, null!, null!, null!, null!, writer, TimeProvider.System);
        var retainedOptions = await host.GetOptionsAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId);
        Assert.NotNull(retainedOptions.ExistingReceipt);
        Assert.Equal(request.ReceiptId, retainedOptions.ExistingReceipt.Physical.ReceiptId);
        Assert.Empty(retainedOptions.Locations);
        Assert.Null(retainedOptions.BaseUnit);
        authority.Granted = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            host.GetOptionsAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId))).Status);
        authority.Granted = true;
        // Another company's request is its own write-once request context (a2f7d7c5), never a mutated one.
        var foreignCompany = new CompanyContext(); foreignCompany.Set(CompanyB);
        var foreignHost = new PurchaseUnorderedPhysicalReceiptHostV1(db, foreignCompany, new FixedCurrentUser(run.Actor, CompanyA), authority,
            new CorrelationContext(), owner, null!, null!, null!, null!, writer, TimeProvider.System);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            foreignHost.GetOptionsAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId))).Status);
        authority.RevokeAt = authority.Calls + 2;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            host.GetOptionsAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId))).Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", request.MovementId)));

        // The real owner must withhold even an immutable success when commit/disposal loses current access.
        authority.RevokeAt = null; authority.Granted = true;
        var releaseBoundary = new ServiceControlReleaseBoundary(() => authority.Granted = false);
        var options = new DbContextOptionsBuilder<PurchasingDbContext>(
            (DbContextOptions<PurchasingDbContext>)db.GetService<IDbContextOptions>()).AddInterceptors(releaseBoundary);
        options.LogTo((eventId, _) => eventId == RelationalEventId.TransactionDisposed, _ => releaseBoundary.Disposed());
        // A recording host carries the request's correlation and source channel, as the HTTP middleware sets them.
        var releaseCorrelation = new CorrelationContext(); releaseCorrelation.Set("SENTETIK-nopo-release", null, "Integration", null, null);
        await using (var releaseDb = new PurchasingDbContext(options.Options, company))
        {
            var releaseOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(releaseDb, company, audit, writer, TimeProvider.System);
            var releaseHost = new PurchaseUnorderedPhysicalReceiptHostV1(releaseDb, company, new FixedCurrentUser(run.Actor, CompanyA), authority,
                releaseCorrelation, releaseOwner, null!, GoodsReceiptSettings(run), null!, null!, writer, TimeProvider.System);
            foreach (var phase in new[] { "commit", "dispose" })
            {
                authority.Granted = true; releaseBoundary.Arm(phase);
                Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => releaseHost.RecordAsync(
                    source.Source.AcceptanceId, source.Source.AcceptanceLineId, request,
                    new(envelope.IdempotencyKey, "unreleased-physical-replay", null, GoodsReceiptTime)))).Status);
                Assert.True(releaseBoundary.Fired); Assert.Null(releaseDb.Database.CurrentTransaction);
            }
            authority.Granted = true; releaseBoundary.Arm("dispose");
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                releaseHost.GetOptionsAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId))).Status);
            Assert.True(releaseBoundary.Fired);
            authority.Granted = true; releaseBoundary.Arm(null);
            var authorized = await releaseHost.RecordAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId, request,
                new(envelope.IdempotencyKey, "authorized-physical-replay", null, GoodsReceiptTime));
            Assert.True(authorized.IsReplay); Assert.Equal(envelope.CorrelationId, authorized.OriginalCorrelationId);
            Assert.Equal(request.ReceiptId, authorized.Record.Physical.ReceiptId);
            Assert.False(releaseDb.ChangeTracker.HasChanges()); Assert.False(writer.HasPendingDrafts);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts WHERE ReceiptId=@id", ("@id", request.ReceiptId)));

        var migration = new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddUnorderedPhysicalReceiptClaims();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        var blocked = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard.Sql));
        Assert.Equal(52371, blocked.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts WHERE ReceiptId=@id", ("@id", request.ReceiptId)));

    }

    [SqlServerFact]
    public async Task A_receipt_without_an_order_that_picks_a_cost_class_is_refused_whole_and_the_same_goods_without_one_are_received()
    {
        await using var run = await Run.StartAsync(); await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(); var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var source = await RecordPhysicalOccurrence(run, db, company, audit, writer);
        var request = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(),
            "SYN-NOPO-CLASS", null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), source.Source.AcceptedQuantity);
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-nopo-class", null, "Integration", null, null);
        var host = new PurchaseUnorderedPhysicalReceiptHostV1(db, company, new FixedCurrentUser(run.Actor, CompanyA), new UnorderedReloadAuthority(), correlation,
            new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System), new AcceptedOccurrence(), GoodsReceiptSettings(run),
            new OpenLocations(), null!, writer, TimeProvider.System);
        var before = await WrittenAsync();
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => RecordAsync(request with { CostClass = PurchaseReceiptCostClassV1.Trade }, "nopo-class"));
        Assert.Equal((422, PurchaseGoodsReceiptCodesV1.CostClassUnavailable), (refused.Status, refused.Code));
        Assert.Equal(before, await WrittenAsync()); Assert.Null(db.Database.CurrentTransaction); Assert.False(writer.HasPendingDrafts);

        // Nothing is kept under the key either: the same key without a class receives the goods.
        Assert.False((await RecordAsync(request, "nopo-class")).IsReplay);
        Assert.Equal((before.Movements + 1, before.Labels + 1, 1), await WrittenAsync());

        Task<PurchaseUnorderedPhysicalReceiptWriteV1> RecordAsync(RecordPurchaseUnorderedPhysicalReceiptV1 physical, string key) =>
            host.RecordAsync(source.Source.AcceptanceId, source.Source.AcceptanceLineId, physical, new(key, "SENTETIK-nopo-class", null, GoodsReceiptTime));
        async Task<(int Movements, int Labels, int Claims)> WrittenAsync() => (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels"), await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts"));
    }

    private sealed class AcceptedOccurrence : IPurchaseUnorderedAcceptancePrerequisitesV1
    {
        public Task ValidateAsync(Guid companyId, RecordPurchaseUnorderedAcceptanceV1 request, Func<CancellationToken, Task> requireStill, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public Task ValidateOccurrenceAsync(Guid companyId, RecordPurchaseUnorderedAcceptanceV2 request, Func<CancellationToken, Task> requireStill, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class OpenLocations : IOrganizationLocationStatusReaderV1
    {
        public Task<OrganizationLocationStatusV1?> ReadAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationLocationStatusV1?>(new(locationId, true, false));
    }

    [SqlServerFact]
    public async Task Unordered_native_physical_and_claim_rollback_together_after_the_actual_audit_append()
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var source = await RecordPhysicalOccurrence(run, db, company, audit, writer);
        var request = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(),
            "SYN-NOPO-ROLLBACK", null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), source.Source.AcceptedQuantity);
        var envelope = PhysicalEnvelope(run, "nopo-shared-rollback", "nopo-rollback");
        var owner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(source, request), ReceiptMetadata(run, envelope.IdempotencyKey, envelope.CorrelationId));
            await owner.StageAsync(source, request, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), envelope, _ => Task.CompletedTask, default);
            Assert.False(writer.HasPendingDrafts);
            await tx.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", request.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Id=@id", ("@id", request.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id", ("@id", request.ReceiptId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts WHERE ReceiptId=@id", ("@id", request.ReceiptId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceiptAttempts"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedPhysicalReceiptContractV1.Command)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedAcceptanceFacts WHERE AcceptanceId=@id", ("@id", source.Source.AcceptanceId)));
    }

    private static async Task<PurchaseUnorderedAcceptanceRecordV1> RecordPhysicalOccurrence(Run run, PurchasingDbContext db,
        ICompanyContext company, IAuditEventCollector audit, IAuditTransactionWriterV1 writer, Guid? unit = null, string quantity = "12.345", DateOnly? on = null)
    {
        var day = on ?? new DateOnly(2026, 9, 23);
        var time = on is null ? GoodsReceiptTime : new DateTimeOffset(day, new(9, 0), TimeSpan.Zero);
        var profile = await GoodsReceiptSettings(run).GetUnitProfileAsync(unit ?? SettingsUnitIdentitiesV1.Kilogram, day);
        var request = new RecordPurchaseUnorderedAcceptanceV1(Guid.NewGuid(), Guid.NewGuid(), "0", Guid.NewGuid(), Guid.NewGuid(), "1", "1",
            new PurchaseUnorderedGoodsSubjectV1(Product, "product-v1"), profile.UnitId, profile.Profile, quantity, time,
            new(Guid.NewGuid(), 1, new string('a', 64), "actual-source-line"), []);
        var occurrence = new RecordPurchaseUnorderedAcceptanceV2(request, day, null);
        var envelope = PhysicalEnvelope(run, "nopo-real-occurrence", "nopo-occurrence");
        var owner = new PurchaseUnorderedAcceptanceStoreV1(db, company, audit, writer);
        var write = await owner.RecordOccurrenceAsync(CompanyA, occurrence, envelope, PurchaseUnorderedAcceptanceOwnerContractV1.RequestHash(occurrence),
            _ => Task.FromResult(new PurchaseUnorderedAcceptanceRecordV1(new(CompanyA, request.AcceptanceId, request.AcceptanceLineId, 1,
                request.SupplierPartyId, request.CompanyAccountId, request.Subject, request.UnitId, request.AcceptedQuantity, request.AcceptedQuantity,
                request.OccurredAtUtc, request.Evidence, request.ControlEvidence) { Declaration = new(day, null) }, "1", "1", request.UnitProfile,
                envelope.ActorId, time)), _ => Task.CompletedTask, default);
        return write.Record;
    }
    private sealed class UnorderedReloadAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted { get; set; } = true;
        public int Calls { get; private set; }
        public int? RevokeAt { get; set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Calls++;
            Assert.Equal(PurchasingPermissionManifestV1.GoodsReceiptsRecord, permission);
            return Task.FromResult(Granted && (RevokeAt is null || Calls < RevokeAt) && companyId == CompanyA
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-NOPO" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
        }
    }
    private static PurchasingWriteEnvelope PhysicalEnvelope(Run run, string key, string correlation) => new(run.Actor.ToString("D"),
        PurchasingPermissionManifestV1.GoodsReceiptsRecord, ["SENTETIK-PURCHASING"], correlation, null, key, "Integration", null, null);
}
