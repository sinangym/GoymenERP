using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private static readonly JsonSerializerOptions PurchaseCostJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task Purchase_invoice_cost_Down_allows_empty_storage_and_refuses_after_an_actual_invoice_application()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseInvoiceCostApplications().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        await ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 4m, 60m));
        var refusal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(51926, refusal.Number);
        await using var verify = run.Context(CompanyA);
        Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        Assert.Single(await verify.PurchaseInvoiceReceiptCostEffects.ToListAsync());
    }

    [SqlServerFact]
    public async Task The_database_refuses_rewriting_or_deleting_applied_invoice_cost_source_and_receipt_effects()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        await ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 4m, 60m));
        var sources = new[] { (Table: "PurchaseInvoiceCostApplications", Number: 51927),
            (Table: "PurchaseInvoiceReceiptCostEffects", Number: 51928) };
        foreach (var source in sources)
        {
            // Fixed test-owned identifiers, never client input. These commands exercise the SQL immutability guard.
            var update = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE [inventory].[{source.Table}] SET [ResultJson] = N'{{}}';"));
            Assert.Equal(source.Number, update.Number);
            var delete = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"DELETE FROM [inventory].[{source.Table}];"));
            // The parent delete is also blocked by the required receipt-effect FK before an AFTER trigger runs.
            Assert.Equal(source.Table == "PurchaseInvoiceCostApplications" ? 547 : source.Number, delete.Number);
        }
        await using var verify = run.Context(CompanyA);
        Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        Assert.Single(await verify.PurchaseInvoiceReceiptCostEffects.ToListAsync());
        Assert.Equal(15m, (await verify.AverageCostLedger.SingleAsync(row => row.ProductId == receipt.ProductId)).AverageCostPerKg);
    }

    [SqlServerFact]
    public async Task A_late_invoice_changes_the_current_average_once_without_rewriting_the_receipt_or_physical_facts()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var envelope = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCost(run, envelope);
        await ApplyInvoiceCost(run, envelope);
        await using var verify = run.Context(CompanyA);
        var current = await verify.AverageCostLedger.SingleAsync(row => row.ProductId == receipt.ProductId);
        Assert.Equal((4m, 15m), (current.QuantityKg, current.AverageCostPerKg));
        var stamp = await verify.MovementCostStamps.SingleAsync(row => row.MovementId == receipt.MovementId
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal(10m, stamp.UnitCostPerKg);
        Assert.Equal(4m, await verify.Balances.Where(row => row.LabelId == receipt.LabelId).SumAsync(row => row.QuantityKg));
        Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        Assert.Single(await verify.PurchaseInvoiceReceiptCostEffects.ToListAsync());
        Assert.False(await verify.OutboxMessages.AnyAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType));
        var changed = envelope with { PayloadJson = envelope.PayloadJson.Replace("\"net\":60", "\"net\":61", StringComparison.Ordinal) };
        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => ApplyInvoiceCost(run, changed));
    }

    [SqlServerFact]
    public async Task A_late_invoice_after_shipment_keeps_the_issue_and_emits_the_exact_unabsorbed_SMM_source_once()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel label;
        await using (var owner = run.Store(CompanyA)) label = (await owner.Labels.FindLabelAsync(receipt.LabelId))!;
        var issue = Movement(CompanyA, StockMovementKind.Issue,
            new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
            Out(Position(CompanyA, receipt.LocationId, label, BlockState.Free), 4m));
        await using (var owner = run.Store(CompanyA)) await owner.Store.RecordMovementAsync(issue, Metadata(run));
        var envelope = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCost(run, envelope);
        await ApplyInvoiceCost(run, envelope);
        await using var verify = run.Context(CompanyA);
        var message = await verify.OutboxMessages.SingleAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType);
        var result = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(message.PayloadJson, PurchaseCostJson)!;
        Assert.Equal(message.Id, result.CostDifferenceEventId);
        Assert.Equal(0, result.UnabsorbedTlDifference.Value().CompareTo(ExactCostRatio.Of(20m)));
        Assert.Equal(0, Assert.Single(result.Positions).RecordedPoolValueEffect.Value().Sign);
        var oldIssue = await verify.MovementCostStamps.SingleAsync(row => row.MovementId == issue.Id
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal(40m, oldIssue.Amount);
        Assert.Equal(2, await verify.Movements.CountAsync(row => row.Id == receipt.MovementId || row.Id == issue.Id));
    }

    [SqlServerFact]
    public async Task Partial_invoices_cannot_value_more_than_the_immutable_accepted_quantity()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        await ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 2m, 30m));
        var refused = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 3m, 45m)));
        Assert.Equal("purchase_invoice_cost_receipt_share_conflict", refused.Code);
        await using var verify = run.Context(CompanyA);
        Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        Assert.Equal(12.5m, (await verify.AverageCostLedger.SingleAsync(row => row.ProductId == receipt.ProductId)).AverageCostPerKg);
    }

    [SqlServerFact]
    public async Task Concurrent_partial_invoices_share_one_acceptance_cap_and_cannot_both_commit_an_excess()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var events = new[] { InvoiceCostEvent(receipt, 2.5m, 37.5m), InvoiceCostEvent(receipt, 2.5m, 37.5m) };
        var failures = await Task.WhenAll(events.Select(envelope => Record.ExceptionAsync(() => ApplyInvoiceCost(run, envelope))));
        Assert.Single(failures, failure => failure is null);
        var failedIndex = Array.FindIndex(failures, failure => failure is not null);
        // A SQL deadlock loser is retried by Work; after the other commit it must see the same acceptance cap.
        var refusal = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => ApplyInvoiceCost(run, events[failedIndex]));
        Assert.Equal("purchase_invoice_cost_receipt_share_conflict", refusal.Code);
        await using var verify = run.Context(CompanyA);
        Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        Assert.Equal(2.5m, (await verify.PurchaseInvoiceReceiptCostEffects.SingleAsync()).MatchedQuantity);
        Assert.Equal(13.125m, (await verify.AverageCostLedger.SingleAsync(row => row.ProductId == receipt.ProductId)).AverageCostPerKg);
    }

    [SqlServerFact]
    public async Task An_unknown_receipt_cost_does_not_become_a_zero_cost_late_difference()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, null);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 4m, 60m)));
        Assert.Equal("purchase_invoice_cost_first_recognition_pending", refused.Message);
        await using var verify = run.Context(CompanyA);
        Assert.False(await verify.PurchaseInvoiceCostApplications.AnyAsync());
        Assert.False(await verify.PurchaseInvoiceReceiptCostEffects.AnyAsync());
        Assert.False(await verify.OutboxMessages.AnyAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType));
        Assert.True(await verify.PendingMovementCosts.AnyAsync(row => row.MovementId == receipt.MovementId));
    }

    [SqlServerFact]
    public async Task A_failed_late_invoice_save_leaves_no_pool_change_no_cost_receipt_and_no_outbox_message()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        await Assert.ThrowsAsync<PurchaseInvoiceCostSaveFault>(() => ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 4m, 60m), new RejectPurchaseInvoiceCostSave()));
        await using var verify = run.Context(CompanyA);
        Assert.Equal(10m, (await verify.AverageCostLedger.SingleAsync(row => row.ProductId == receipt.ProductId)).AverageCostPerKg);
        Assert.False(await verify.PurchaseInvoiceCostApplications.AnyAsync());
        Assert.False(await verify.PurchaseInvoiceReceiptCostEffects.AnyAsync());
    }

    private static async Task<InventoryGoodsReceiptRequestV1> SeedInvoiceCostReceipt(Run run, decimal? tl, bool documentsComplete = false, string quantity = "4", string? costClass = null)
    {
        var seed = await SeedGoodsReceiptPurchaseOrderAsync(run, Math.Max(10m, decimal.Parse(quantity, CultureInfo.InvariantCulture)));
        var receipt = Receipt(seed, Guid.NewGuid(), quantity, await run.LocationOfAsync(CompanyA)) with { InitialBlock = BlockState.Free, CostClass = costClass };
        if (documentsComplete) receipt = receipt with { RequiredDocuments = [] };
        var receiptKey = $"SENTETIK-cost-receipt-{receipt.AcceptanceId:N}";
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString); await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var purchase = await PurchaseAcceptanceParticipant.EnlistAsync(connection, transaction, CompanyA);
        await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA,
            GoodsReceiptSettings(run), costSource: new SyntheticInvoiceReceiptCost(tl));
        var accepted = await purchase.StageAsync(GoodsReceiptPurchaseRequest(seed, receipt.AcceptanceId, quantity),
            GoodsReceiptPurchaseEnvelope(run, receiptKey, run.Correlation));
        receipt = receipt with { PurchaseOrderVersionAfter = accepted.PurchaseOrderVersion };
        await inventory.StageAsync(receipt, ReceiptMetadata(run, receiptKey, run.Correlation));
        await transaction.CommitAsync(); return receipt;
    }

    private static WorkInboxEventV1 InvoiceCostEvent(InventoryGoodsReceiptRequestV1 receipt, decimal matched, decimal net)
    {
        // Serialize the actual producer contract, not a separately constructed consumer-only DTO.
        var source = new PurchaseInvoiceFinalizedPayloadV1(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            SettingsCurrencyIdentitiesV1.TurkishLira, null, net, null, CompanyA, net, 0m, 0m, null, null, null,
            [new(Guid.NewGuid(), 1, "Steel", "resale", 0m, net, 0m, 0m, null, null, null,
                GoodsCostSource: new(receipt.ProductId, receipt.PurchaseUnitId, matched,
                [new(receipt.AcceptanceId, receipt.PurchaseOrderId, receipt.PurchaseOrderLineId,
                    long.Parse(receipt.PurchaseOrderVersionAfter, CultureInfo.InvariantCulture), matched,
                    decimal.Parse(receipt.QuantityKg, CultureInfo.InvariantCulture))]))],
            new(2026, 10, 1), "SENTETIK-finalizer", OfficialDocument: new(Guid.NewGuid(), 1, new string('a', 64), Guid.NewGuid()));
        return new(PurchaseInvoiceFinalizedEventV1.SourceName, Guid.NewGuid(), CompanyA, PurchaseInvoiceFinalizedEventV1.EventType,
            PurchaseInvoiceFinalizedEventV1.SchemaVersion, JsonSerializer.Serialize(source, PurchaseCostJson),
            GoodsReceiptTime.AddDays(7), "SENTETIK-invoice-cost", null);
    }

    private static async Task ApplyInvoiceCost(Run run, WorkInboxEventV1 envelope, params IInterceptor[] interceptors)
        => await ApplyInvoiceCostCore(run, envelope, null, interceptors);

    private static async Task ApplyInvoiceCostCore(Run run, WorkInboxEventV1 envelope,
        IInventoryFirstCostPrerequisitesV1? firstCost, params IInterceptor[] interceptors)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var options = new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString)
            .AddInterceptors(interceptors).Options;
        await using var db = new InventoryDbContext(options, company);
        var store = new InventoryPurchaseInvoiceCostStoreV1(db, company, scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(),
            scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System, firstCost);
        await store.ApplyAsync(envelope);
    }

    [SqlServerFact]
    public async Task A_first_partial_invoice_prices_only_its_receipt_fraction_without_rewriting_the_unavailable_original_stamp()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, null);
        var first = InvoiceCostEvent(receipt, 2m, 60m);
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await using var verify = run.Context(CompanyA);
        var recorded = Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        var result = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(recorded.ResultJson, PurchaseCostJson)!;
        var initial = Assert.Single(result.InitialRecognitions!);
        Assert.Equal(0m, initial.ConsumedTlAmount);
        Assert.Equal(0, initial.InvoicedPhysicalKg.Value().CompareTo(ExactCostRatio.Of(decimal.Parse(receipt.QuantityKg,
            CultureInfo.InvariantCulture)).Multiply(.5m)));
        Assert.Equal(0, Assert.Single(initial.Positions).TlValue.Value().CompareTo(ExactCostRatio.Of(60m)));
        var pool = await InventoryStore.ReadCostPoolAsync(verify, verifyCompany(), receipt.LocationId, receipt.ProductId,
            SettingsCurrencyIdentitiesV1.TurkishLira, 0, default);
        Assert.True(pool.IsConsistent);
        Assert.False(pool.IsComplete);
        Assert.Equal(0, pool.CostedKg.CompareTo(initial.InvoicedPhysicalKg.Value()));
        Assert.Equal((int)InventoryMovementCostStampStatusV1.Unavailable,
            (await verify.MovementCostStamps.SingleAsync(x => x.MovementId == receipt.MovementId
                && x.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira)).Status);
        Assert.True(await verify.PendingMovementCosts.AnyAsync(x => x.MovementId == receipt.MovementId));
        Assert.False(await verify.OutboxMessages.AnyAsync(x => x.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType));
        static ICompanyContext verifyCompany() { var company = new CompanyContext(); company.Set(CompanyA); return company; }
    }

    [SqlServerFact]
    public async Task Two_real_partial_first_invoice_applications_complete_the_pool_without_a_second_physical_receipt()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, null);
        await ApplyInvoiceCostCore(run, InvoiceCostEvent(receipt, 2m, 60m), new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, InvoiceCostEvent(receipt, 2m, 40m), new FirstCostPrerequisites());
        await using var verify = run.Context(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var pool = await InventoryStore.ReadCostPoolAsync(verify, company, receipt.LocationId, receipt.ProductId,
            SettingsCurrencyIdentitiesV1.TurkishLira, 0, default);
        Assert.True(pool.IsConsistent);
        Assert.True(pool.IsComplete);
        Assert.Equal(0, pool.ExactPosition!.QuantityKg.CompareTo(ExactCostRatio.Of(decimal.Parse(receipt.QuantityKg, CultureInfo.InvariantCulture))));
        Assert.Equal(0, pool.ExactPosition.Value.CompareTo(ExactCostRatio.Of(100m)));
        Assert.Equal(2, await verify.PurchaseInvoiceCostApplications.CountAsync());
        Assert.Single(await verify.Movements.Where(x => x.Id == receipt.MovementId).ToListAsync());
    }

    [SqlServerFact]
    public async Task One_first_invoice_line_spanning_two_shipped_receipts_records_one_cent_not_two()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedInvoiceCostReceipt(run, null);
        var second = await SeedInvoiceCostReceipt(run, null);
        foreach (var receipt in new[] { first, second })
        {
            GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel label;
            await using (var owner = run.Store(CompanyA)) label = (await owner.Labels.FindLabelAsync(receipt.LabelId))!;
            var issue = Movement(CompanyA, StockMovementKind.Issue,
                new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
                Out(Position(CompanyA, receipt.LocationId, label, BlockState.Free), 4m));
            await using var writer = run.Store(CompanyA);
            await writer.Store.RecordMovementAsync(issue, Metadata(run));
        }
        var envelope = InvoiceCostEvent(first, 4m, .01m);
        var payload = JsonSerializer.Deserialize<PurchaseInvoiceFinalizedPayloadV1>(envelope.PayloadJson, PurchaseCostJson)!;
        var line = payload.Lines[0]; var goods = line.GoodsCostSource!;
        payload = payload with { Lines = [line with { GoodsCostSource = goods with { InvoiceQuantity = 8m,
            Receipts = [goods.Receipts[0], new(second.AcceptanceId, second.PurchaseOrderId, second.PurchaseOrderLineId,
                long.Parse(second.PurchaseOrderVersionAfter, CultureInfo.InvariantCulture), 4m, 4m)] } }] };
        envelope = envelope with { PayloadJson = JsonSerializer.Serialize(payload, PurchaseCostJson) };
        await ApplyInvoiceCostCore(run, envelope, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, envelope, new FirstCostPrerequisites());
        await using var verify = run.Context(CompanyA);
        var application = Assert.Single(await verify.PurchaseInvoiceCostApplications.ToListAsync());
        var result = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(application.ResultJson, PurchaseCostJson)!;
        var component = Assert.Single(result.InitialRecognitions!);
        Assert.Equal(.01m, component.ConsumedTlAmount);
        Assert.Equal(2, component.Receipts.Count);
        Assert.Empty(component.Positions);
        Assert.Equal(2, await verify.PurchaseInvoiceReceiptCostEffects.CountAsync());
        var message = Assert.Single(await verify.OutboxMessages.Where(x => x.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType).ToListAsync());
        var accountingSource = GoymenERP.Api.AccountingRuntime.AccountingPurchaseInvoiceCostSourceV1.Read(new(
            GoymenERP.Modules.Accounting.Application.AccountingInventoryCostInboxV1.InventorySourceName, message.Id,
            CompanyA, message.EventType, 1, message.PayloadJson, message.OccurredAtUtc, message.CorrelationId, message.CausationId), CompanyA);
        Assert.Equal(new("1", "100"), Assert.Single(accountingSource.Components).SignedTlAmount);
    }

    private sealed class FirstCostPrerequisites : IInventoryFirstCostPrerequisitesV1
    {
        public Task<InventoryFirstCostPrerequisitesV1> ReadAsync(Guid companyId, DateOnly effectiveOn,
            IReadOnlyCollection<Guid> locationIds, CancellationToken cancellationToken = default) => Task.FromResult(
                new InventoryFirstCostPrerequisitesV1(new(companyId, SettingsCurrencyIdentitiesV1.TurkishLira, "TRY",
                    "accounting.journal-amount.v1", new(Guid.Parse("7f3b931d-2c92-4c78-803b-70aa7b7469a1"), 1), 2,
                    true, effectiveOn, null), locationIds.ToDictionary(x => x, x => "SENTETIK-" + x.ToString("N"))));
    }

    private sealed class SyntheticInvoiceReceiptCost(decimal? tl) : IInventoryPurchaseReceiptCostSourceV1
    {
        public Task<InventoryPurchaseReceiptCostV1> ReadAsync(InventoryPurchaseReceiptCostSelectionV1 selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventoryPurchaseReceiptCostV1(selection.CompanyId, selection.AcceptanceId, selection.PurchaseOrderId,
                selection.PurchaseOrderLineId, null, null, tl, null,
                new(InventoryIssueCostCurrencyStatusV1.FunctionalCurrency, null, null, null, "SENTETIK-known-entry", null),
                "SENTETIK-known-entry", "{}", tl is null ? "SENTETIK-unknown" : null, "SENTETIK-usd-unknown"));
    }
    private sealed class PurchaseInvoiceCostSaveFault : Exception;
    private sealed class RejectPurchaseInvoiceCostSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default) => throw new PurchaseInvoiceCostSaveFault();
    }
}
