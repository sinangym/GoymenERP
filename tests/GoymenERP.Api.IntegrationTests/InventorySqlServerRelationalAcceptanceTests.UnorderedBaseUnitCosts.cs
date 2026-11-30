using System.Data;
using System.Data.Common;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    // The genuine approved piece profile starts on its decision date; kg-only September fixtures cannot open base-unit stock.
    private static readonly DateTimeOffset BaseReceiptTime = new(
        GoymenERP.Modules.Settings.Application.ApprovedUnitProfileCatalog.GdcPieceV1.EffectiveFrom.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
    [SqlServerFact]
    public async Task Whole_native_unordered_base_receipt_initial_cost_updates_current_pool_once_without_rewriting_physical_or_stamp_history()
    {
        await using var run = await Run.StartAsync();
        var receipt = await NativeBaseReceiptAsync(run, "FIRST", heatNumber: "SENTETIK-HEAT", coilNumber: "SENTETIK-COIL");
        Assert.Equal(receipt.Request.HeatNumber, await run.ScalarAsync<string>("SELECT HeatNumber FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(receipt.Request.CoilNumber, await run.ScalarAsync<string>("SELECT CoilNumber FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            var settings = GoodsReceiptSettings(run);
            var profile = await settings.GetUnitProfileAsync(receipt.Request.Source.UnitId, receipt.Request.Source.BusinessDate);
            await using var participant = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA,
                settings, baseUnitProducts: new SyntheticBaseReceiptProduct(profile));
            var replay = await participant.StageAsync(receipt.Request, ReceiptMetadata(run, "base-cost-FIRST", "SENTETIK-retry"));
            Assert.True(replay.IsReplay); Assert.Equal(receipt.Result.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(receipt.Result.LabelId, replay.LabelId); Assert.Equal(receipt.Result.LabelVersion, replay.LabelVersion);
            await transaction.CommitAsync();
        }
        var source = BaseReceiptCostEvent(receipt.Request, receipt.Result);
        var stamp = await run.ScalarAsync<string>("SELECT EvidenceJson FROM inventory.MovementCostStamps WHERE MovementId=@id AND CurrencyId=@currency", ("@id", receipt.Request.MovementId), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira));
        var hash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId));
        await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(33.3367m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines WHERE MovementId=@id AND QuantityKind=2 AND QuantityKg IS NULL", ("@id", receipt.Request.MovementId)));
        Assert.Equal(stamp, await run.ScalarAsync<string>("SELECT EvidenceJson FROM inventory.MovementCostStamps WHERE MovementId=@id AND CurrencyId=@currency", ("@id", receipt.Request.MovementId), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementCostStamps WHERE MovementId=@id AND CurrencyId=@currency AND Status=2 AND BaseAmount IS NULL AND Amount IS NULL", ("@id", receipt.Request.MovementId), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(hash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId)));
        var json = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceCostApplications");
        var recorded = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(json, PurchaseCostJson)!;
        var recognition = Assert.Single(recorded.UnorderedBaseUnitRecognitions!);
        Assert.Equal(source.EventId, recognition.SourceEventId); Assert.Equal(receipt.Request.ReceiptId, recognition.ReceiptId);
        Assert.Equal(0, recognition.InvoiceValue.Value().CompareTo(ExactCostRatio.Of(100.01m)));
        Assert.Equal(0, recognition.AverageRoundingResidue.Value().CompareTo(ExactCostRatio.Of(-0.0001m)));
        Assert.Empty(recorded.Receipts); Assert.Empty(recorded.Positions); Assert.Null(recorded.CostDifferenceEventId);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id<>@id", ("@id", receipt.Request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
    }

    [SqlServerFact]
    public async Task Whole_unordered_base_initial_cost_failure_rolls_back_application_claim_pool_label_and_audit_then_same_source_retries()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "ROLLBACK");
        var source = BaseReceiptCostEvent(receipt.Request, receipt.Result);
        var version = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        await Assert.ThrowsAsync<PurchaseInvoiceCostSaveFault>(() => ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites(), new RejectPurchaseInvoiceCostSave()));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(version, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
        await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
    }

    [SqlServerFact]
    public async Task Consumed_unordered_base_receipt_remains_pending_without_inventing_a_late_or_consumed_cost_allocation()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "CONSUMED");
        await using (var owner = run.Store(CompanyA))
        {
            var label = (await owner.Labels.FindLabelAsync(receipt.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new(StockPartyKind.Company, CompanyA), new(StockPartyKind.Company, CompanyA),
                receipt.Request.LocationId, label, BlockState.Free);
            await owner.Movements.RecordMovementAsync(new(Guid.NewGuid(), CompanyA, StockMovementKind.Issue, BaseReceiptTime.AddHours(1),
                new("synthetic.base-consumption", Guid.NewGuid()),
                [StockMovementLine.InBaseUnit(position, StockDirection.Out, label.BaseUnitBinding!, 1m)], CostResult.NotCalculated), Metadata(run));
        }
        var pending = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyInvoiceCostCore(run,
            BaseReceiptCostEvent(receipt.Request, receipt.Result), new FirstCostPrerequisites()));
        Assert.Equal("purchase_invoice_unordered_cost_pending", pending.Message);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }

    [SqlServerFact]
    public async Task Another_real_base_receipt_in_the_same_pool_keeps_first_cost_pending_instead_of_reconstructing_an_unknown_average()
    {
        await using var run = await Run.StartAsync(); var first = await NativeBaseReceiptAsync(run, "POOL-A");
        await NativeBaseReceiptAsync(run, "POOL-B");
        Assert.Equal("purchase_invoice_unordered_cost_pending", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ApplyInvoiceCostCore(run, BaseReceiptCostEvent(first.Request, first.Result), new FirstCostPrerequisites()))).Message);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(6m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances"));
    }

    [SqlServerFact]
    public async Task Foreign_company_cannot_admit_an_actual_unordered_base_receipt_invoice_source()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "FOREIGN");
        var source = BaseReceiptCostEvent(receipt.Request, receipt.Result);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyB);
        await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString).Options, company);
        var owner = new InventoryPurchaseInvoiceCostStoreV1(db, company, scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(),
            scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System, new FirstCostPrerequisites());
        Assert.Equal("purchase_invoice_cost_company_mismatch", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => owner.ApplyAsync(source))).Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
    }

    [SqlServerFact]
    public async Task Concurrent_delivery_of_one_unordered_base_invoice_keeps_one_claim_pool_effect_and_audit()
    {
        try
        {
            await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "CONCURRENT");
            var source = BaseReceiptCostEvent(receipt.Request, receipt.Result);
            async Task<bool> Deliver()
            {
                try { await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites()); return true; }
                catch (InvalidOperationException pending) when (pending.Message == "purchase_invoice_unordered_cost_pending") { return false; }
            }
            var answers = await Task.WhenAll(Deliver(), Deliver());
            Assert.Contains(true, answers);
            // The known deadlock victim retries its same immutable source; success must not reapply the existing value.
            await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites());
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.Equal(33.3367m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        }
        catch (Exception error)
        {
            NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, error);
            throw;
        }
    }

    private static async Task<(InventoryUnorderedGoodsReceiptRequestV2 Request, InventoryUnorderedGoodsReceiptResultV2 Result)> NativeBaseReceiptAsync(
        Run run, string suffix, decimal quantity = 3m, string? heatNumber = null, string? coilNumber = null, Guid? acceptanceId = null, Guid? locationId = null)
    {
        var settings = GoodsReceiptSettings(run); var day = DateOnly.FromDateTime(BaseReceiptTime.UtcDateTime);
        var profile = await settings.GetUnitProfileAsync(SettingsUnitIdentitiesV1.Piece, day);
        Assert.True(profile.IsActive && profile.EffectiveFrom <= day && (profile.EffectiveThrough is null || day <= profile.EffectiveThrough));
        var request = new InventoryUnorderedGoodsReceiptRequestV2(Guid.NewGuid(),
            new(CompanyA, acceptanceId ?? Guid.NewGuid(), Guid.NewGuid(), "1", Product, "1", profile.UnitId, profile.Profile.ProfileId,
                profile.Profile.Version, quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), BaseReceiptTime, day), Guid.NewGuid(), Guid.NewGuid(), "SYN-BASE-COST-" + suffix,
            heatNumber, coilNumber, [], StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA,
            locationId ?? await run.LocationOfAsync(CompanyA), BlockState.Free, Guid.NewGuid(), null, BaseQuantity: quantity);
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString); await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var participant = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, settings,
            baseUnitProducts: new SyntheticBaseReceiptProduct(profile));
        var result = await participant.StageAsync(request, ReceiptMetadata(run, "base-cost-" + suffix, "base-source-" + suffix));
        await transaction.CommitAsync(); return (request, result);
    }
    // Explicit synthetic invoice-publisher fixture. The Inventory receipt/hash/movement/balance/pool are actual native SQL records.
    private static WorkInboxEventV1 BaseReceiptCostEvent(InventoryUnorderedGoodsReceiptRequestV2 request, InventoryUnorderedGoodsReceiptResultV2 receipt, decimal netAmount = 100.01m)
    {
        var lineId = Guid.NewGuid(); var source = request.Source;
        var marker = new InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1(Guid.NewGuid(), new string('b', 64), 1,
            source.AcceptanceId, source.AcceptanceLineId, 1, request.ReceiptId, request.MovementId, request.LabelId,
            receipt.LabelVersion, source.ProductId, source.ExpectedProductVersion, source.UnitId, source.UnitProfileId,
            source.UnitProfileVersion, 0, request.BaseQuantity!.Value);
        var invoice = new InventoryPurchaseInvoiceCostSourceV1(CompanyA, Guid.NewGuid(), 3, Guid.NewGuid(),
            SettingsCurrencyIdentitiesV1.TurkishLira, netAmount, null, source.BusinessDate, "synthetic-finalizer",
            [new(lineId, 1, "material", "resale", netAmount, null, UnorderedGoodsCostSource: marker,
                QuantityProof: new(lineId, source.ProductId, source.UnitId, request.BaseQuantity.Value, source.UnitProfileId, source.UnitProfileVersion, 0))],
            new(Guid.NewGuid(), 1, new string('a', 64), Guid.NewGuid()));
        return new(InventoryPurchaseInvoiceCostInboxV1.SourceName, Guid.NewGuid(), CompanyA, InventoryPurchaseInvoiceCostInboxV1.EventType,
            1, JsonSerializer.Serialize(invoice, PurchaseCostJson), BaseReceiptTime.AddDays(7), "synthetic-base-invoice", null);
    }
    private sealed class SyntheticBaseReceiptProduct(UnitProfileV1 profile) : IInventoryBaseUnitProductSourceV1
    {
        public Task<InventoryBaseUnitProductSourceV1?> ReadAsync(Guid productId, string version, DateOnly day, CancellationToken token = default) =>
            Task.FromResult<InventoryBaseUnitProductSourceV1?>(new(CompanyA, productId, version, Guid.NewGuid(), "stockable-non-steel.v1", "synthetic-approved-family",
                Guid.NewGuid(), "1", profile.UnitId, profile.Profile.ProfileId, profile.Profile.Version, profile.Scale, false, day));
    }
}
