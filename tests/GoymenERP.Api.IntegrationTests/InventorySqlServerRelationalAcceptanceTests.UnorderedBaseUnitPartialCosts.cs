using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [CounterpartySqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_acceptance_two_physical_lines_keep_independent_invoice_capacity_cost_and_original_replay(bool sameInvoiceLine)
    {
        try
        {
            await using var run = await Run.StartAsync();
            var first = await NativeBaseReceiptAsync(run, "ACCEPTANCE-LINE-A", 10m);
            // Both are actual seeded company locations. Separate current pools preserve the existing virgin-pool prerequisite.
            var secondLocation = await run.ScalarAsync<Guid>(
                "SELECT TOP(1) Id FROM organization.Locations WHERE CompanyId=@company AND Id<>@first ORDER BY Id",
                ("@company", CompanyA), ("@first", first.Request.LocationId));
            var second = await NativeBaseReceiptAsync(run, "ACCEPTANCE-LINE-B", 10m,
                acceptanceId: first.Request.Source.AcceptanceId, locationId: secondLocation);
            Assert.Equal(first.Request.Source.AcceptanceId, second.Request.Source.AcceptanceId);
            Assert.NotEqual(first.Request.Source.AcceptanceLineId, second.Request.Source.AcceptanceLineId);
            Assert.NotEqual(first.Request.MovementId, second.Request.MovementId);
            var firstPhysicalHash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", first.Request.MovementId));
            var secondPhysicalHash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", second.Request.MovementId));
            var prior = PartialBaseCostEvent(BaseReceiptCostEvent(first.Request, first.Result), 4m, 40m);
            await ApplyInvoiceCostCore(run, prior, new FirstCostPrerequisites());
            var whole = BaseReceiptCostEvent(first.Request, first.Result);
            var invoice = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(whole.PayloadJson, PurchaseCostJson)!;
            var line = invoice.Lines![0];
            var a = line.UnorderedGoodsCostSource! with { MatchedQuantity = 6m, AcceptedQuantity = 10m };
            var other = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(BaseReceiptCostEvent(second.Request, second.Result).PayloadJson, PurchaseCostJson)!.Lines![0];
            var b = other.UnorderedGoodsCostSource! with { AcceptedQuantity = 10m };
            var firstLine = line with { Net = 120m, UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [a],
                QuantityProof = line.QuantityProof! with { Quantity = 6m } };
            var secondLine = other with { LineNo = 2, Net = 300m, UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [b] };
            invoice = invoice with { Net = 420m, Lines = sameInvoiceLine
                ? [firstLine with { Net = 420m, UnorderedGoodsCostShares = [a, b], QuantityProof = firstLine.QuantityProof! with { Quantity = 16m } }]
                : [firstLine, secondLine] };
            var combined = whole with { PayloadJson = JsonSerializer.Serialize(invoice, PurchaseCostJson) };
            // A different logical line cannot borrow another receipt's physical tuple, even in the same acceptance.
            var aliased = invoice with { Net = 120m, Lines = [firstLine with {
                UnorderedGoodsCostShares = [a with { AcceptanceLineId = b.AcceptanceLineId }] }] };
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyInvoiceCostCore(run,
                combined with { PayloadJson = JsonSerializer.Serialize(aliased, PurchaseCostJson) }, new FirstCostPrerequisites()));
            // The same native line remains capped across earlier and current invoice applications.
            var excessive = invoice with { Net = 421m, Lines = [firstLine with { Net = 421m,
                UnorderedGoodsCostShares = [a with { MatchedQuantity = 7m }], QuantityProof = firstLine.QuantityProof! with { Quantity = 7m } }] };
            await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => ApplyInvoiceCostCore(run,
                combined with { PayloadJson = JsonSerializer.Serialize(excessive, PurchaseCostJson) }, new FirstCostPrerequisites()));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            await ApplyInvoiceCostCore(run, combined, new FirstCostPrerequisites());
            var retained = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceCostApplications WHERE SourceEventId=@id", ("@id", combined.EventId));
            var applied = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(retained, PurchaseCostJson)!;
            Assert.Equal(2, applied.UnorderedBaseUnitInvoiceShares!.Count);
            Assert.All(applied.UnorderedBaseUnitInvoiceShares, share => Assert.True(share.PoolRecognized));
            Assert.Equal(sameInvoiceLine ? 1 : 2, applied.UnorderedBaseUnitInvoiceShares.Select(x => x.InvoiceLineId).Distinct().Count());
            // Same fiscal line distributes its exact net by quantity; distinct lines retain their own exact net.
            // Each location keeps one pool per currency; the TL invoice values the TL pool.
            var firstValue = sameInvoiceLine ? 197.5m : 160m;
            var secondValue = sameInvoiceLine ? 262.5m : 300m;
            Assert.Equal(firstValue / 10m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE LocationId=@id AND ProductId=@product AND CurrencyId=@currency",
                ("@id", first.Request.LocationId), ("@product", Product), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.Equal(secondValue / 10m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE LocationId=@id AND ProductId=@product AND CurrencyId=@currency",
                ("@id", second.Request.LocationId), ("@product", Product), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            await ApplyInvoiceCostCore(run, prior, new FirstCostPrerequisites());
            await ApplyInvoiceCostCore(run, combined, new FirstCostPrerequisites());
            Assert.Equal(retained, await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceCostApplications WHERE SourceEventId=@id", ("@id", combined.EventId)));
            // The native label reader must bind each retained invoice fraction to its own physical receipt.
            foreach (var receipt in new[] { first, second })
            {
                var isFirst = receipt.Request.LabelId == first.Request.LabelId;
                await using var context = run.Context(CompanyA);
                var reader = new SqlInventoryLabelDetailReader(context);
                var physical = Assert.IsType<GoymenERP.Modules.Inventory.Infrastructure.InventoryLabelPhysicalRecordV2>(
                    await reader.ReadPhysicalAsync(CompanyA, receipt.Request.LabelId, default));
                var cost = Assert.Single((await reader.ReadBaseUnitCostsAsync(physical, default))!);
                Assert.Equal(receipt.Request.LocationId, cost.LocationId);
                Assert.Equal(((isFirst ? firstValue : secondValue) / 10m).ToString("0.############################", CultureInfo.InvariantCulture), cost.AverageCostPerBaseUnit);
                Assert.Equal("10", cost.PoolQuantity);
                var shares = (await reader.ReadBaseUnitInvoiceSharesAsync(physical, default))!;
                Assert.Equal(isFirst ? 2 : 1, shares.Count);
                Assert.All(shares, share =>
                {
                    Assert.Equal(receipt.Request.ReceiptId, share.ReceiptId);
                    Assert.Equal(receipt.Request.LocationId, share.LocationId);
                    Assert.Equal(receipt.Request.Source.UnitId, share.UnitId);
                    Assert.Equal(receipt.Request.Source.UnitProfileId, share.UnitProfileId);
                    Assert.Equal(SettingsCurrencyIdentitiesV1.TurkishLira, share.CurrencyId);
                    Assert.Equal("10", share.AcceptedQuantity);
                });
                var combinedShare = Assert.Single(shares, share => share.SourceEventId == combined.EventId);
                Assert.Equal(invoice.InvoiceId, combinedShare.InvoiceId);
                Assert.Equal(isFirst || sameInvoiceLine ? firstLine.LineId : secondLine.LineId, combinedShare.InvoiceLineId);
                Assert.Equal(isFirst || sameInvoiceLine ? firstLine.LineNo : secondLine.LineNo, combinedShare.InvoiceLineNo);
                Assert.Equal(isFirst ? "6" : "10", combinedShare.MatchedQuantity);
                var invoiceValue = isFirst ? firstValue - 40m : secondValue;
                Assert.Equal(0, combinedShare.InvoiceValue.Value().CompareTo(ExactCostRatio.Of(invoiceValue)));
                Assert.Equal(invoiceValue.ToString("0.############################", CultureInfo.InvariantCulture), combinedShare.ExactInvoiceValue);
                if (isFirst)
                {
                    var priorShare = Assert.Single(shares, share => share.SourceEventId == prior.EventId);
                    Assert.Equal("4", priorShare.MatchedQuantity);
                    Assert.Equal("40", priorShare.ExactInvoiceValue);
                }
            }
            Assert.Equal("purchase_invoice_cost_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
                ApplyInvoiceCostCore(run, combined with { PayloadJson = JsonSerializer.Serialize(excessive, PurchaseCostJson) }, new FirstCostPrerequisites()))).Code);
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
            Assert.Equal(firstPhysicalHash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", first.Request.MovementId)));
            Assert.Equal(secondPhysicalHash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", second.Request.MovementId)));
            var guard = Assert.IsType<SqlOperation>(new BindUnorderedBaseCostSharesToReceiptLines().DownOperations[0]).Sql;
            if (sameInvoiceLine) Assert.Equal(52539, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
            else await run.ExecuteAsync(guard);
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyB);
            await using var foreignDb = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString).Options, company);
            var foreignOwner = new InventoryPurchaseInvoiceCostStoreV1(foreignDb, company, scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(),
                scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System, new FirstCostPrerequisites());
            Assert.Equal("purchase_invoice_cost_company_mismatch", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => foreignOwner.ApplyAsync(combined))).Code);
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        }
        catch (Exception error)
        {
            NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, error);
            throw;
        }
    }

    [SqlServerFact]
    public Task One_native_base_receipt_values_two_invoice_lines_once_with_distinct_source_evidence_and_original_replay()
        => SplitBaseInvoiceCostSql(false);

    [SqlServerFact]
    public Task Split_base_invoice_lines_remain_individually_replayable_when_a_later_invoice_completes_the_same_receipt()
        => SplitBaseInvoiceCostSql(true);

    private static async Task SplitBaseInvoiceCostSql(bool laterInvoice)
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new BindUnorderedBaseCostSharesToInvoiceLines().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var receipt = await NativeBaseReceiptAsync(run, "SPLIT-LINES", 10m);
        var whole = BaseReceiptCostEvent(receipt.Request, receipt.Result);
        var source = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(whole.PayloadJson, PurchaseCostJson)!;
        var line = source.Lines![0];
        var marker = line.UnorderedGoodsCostSource! with { MatchedQuantity = 4m, AcceptedQuantity = 10m };
        var first = line with { Net = 40m, UnorderedGoodsCostSource = null, UnorderedGoodsCostShares = [marker],
            QuantityProof = line.QuantityProof! with { Quantity = 4m } };
        var secondId = Guid.NewGuid();
        var secondQuantity = laterInvoice ? 2m : 6m;
        var second = first with { LineId = secondId, LineNo = 2, Net = laterInvoice ? 20m : 120m,
            UnorderedGoodsCostShares = [marker with { ReviewId = Guid.NewGuid(), MatchedQuantity = secondQuantity }],
            QuantityProof = first.QuantityProof! with { SourceLineId = secondId, Quantity = secondQuantity } };
        source = source with { Net = first.Net + second.Net, Lines = [first, second] };
        var split = whole with { PayloadJson = JsonSerializer.Serialize(source, PurchaseCostJson) };
        var originalLabelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        var physicalHash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId));
        await Assert.ThrowsAsync<PurchaseInvoiceCostSaveFault>(() => ApplyInvoiceCostCore(run, split, new FirstCostPrerequisites(), new RejectPurchaseInvoiceCostSave()));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        await ApplyInvoiceCostCore(run, split, new FirstCostPrerequisites());
        var retained = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceCostApplications WHERE SourceEventId=@event", ("@event", split.EventId));
        var application = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(retained, PurchaseCostJson)!;
        var shares = application.UnorderedBaseUnitInvoiceShares!;
        Assert.Equal(2, shares.Count); Assert.Equal(new[] { 4m, secondQuantity }, shares.Select(x => x.MatchedQuantity));
        Assert.Equal(new[] { first.LineId, second.LineId }, shares.Select(x => x.InvoiceLineId));
        Assert.Equal(0, shares[0].InvoiceValue.Value().CompareTo(ExactCostRatio.Of(40m)));
        Assert.Equal(0, shares[1].InvoiceValue.Value().CompareTo(ExactCostRatio.Of(second.Net!.Value)));
        Assert.Equal(laterInvoice ? 0 : 1, shares.Count(x => x.PoolRecognized));
        if (laterInvoice)
        {
            Assert.Equal(originalLabelVersion, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
            var tail = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 4m, 100m);
            await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
            await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
        }
        await ApplyInvoiceCostCore(run, split, new FirstCostPrerequisites());
        Assert.Equal(retained, await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceCostApplications WHERE SourceEventId=@event", ("@event", split.EventId)));
        var changed = source with { Net = source.Net + 1m, Lines = [first with { Net = first.Net + 1m }, second] };
        Assert.Equal("purchase_invoice_cost_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            ApplyInvoiceCostCore(run, split with { PayloadJson = JsonSerializer.Serialize(changed, PurchaseCostJson) }, new FirstCostPrerequisites()))).Code);
        var overclaim = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 1m, 1m);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyInvoiceCostCore(run, overclaim, new FirstCostPrerequisites()));
        Assert.Equal(laterInvoice ? 3 : 2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(laterInvoice ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(16m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(originalLabelVersion + 1, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(10m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(physicalHash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        Assert.Equal(52492, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(laterInvoice ? 3 : 2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
    }

    [SqlServerFact]
    public Task Partial_unordered_base_invoice_cost_is_retained_exactly_until_complete_pool_recognition_and_original_replay() => PartialBaseCostSql(false);

    [SqlServerFact]
    public Task Partial_unordered_base_final_share_failure_rolls_back_without_losing_prior_accepted_cost_and_same_event_retries() => PartialBaseCostSql(true);

    private static async Task PartialBaseCostSql(bool failFinalSave)
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL");
        var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 1m, 20.01m);
        var tail = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 80m);
        var physicalHash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId));
        var labelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(labelVersion, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CurrencyId=@currency AND Status=2 AND AverageCostPerBaseUnit IS NULL AND QuantityRatioJson IS NULL", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        var firstJson = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", first.EventId));
        var saved = JsonSerializer.Deserialize<InventoryUnorderedBaseUnitInvoiceShareV1>(firstJson, PurchaseCostJson)!;
        Assert.Equal(1m, saved.MatchedQuantity); Assert.Equal(3m, saved.AcceptedQuantity); Assert.False(saved.PoolRecognized); Assert.Null(saved.Recognition);
        Assert.Equal(0, saved.InvoiceValue.Value().CompareTo(ExactCostRatio.Of(20.01m)));
        if (failFinalSave)
        {
            await Assert.ThrowsAsync<PurchaseInvoiceCostSaveFault>(() => ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites(), new RejectPurchaseInvoiceCostSave()));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
            Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.Equal(labelVersion, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        }
        await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(firstJson, await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", first.EventId)));
        Assert.Equal(33.3367m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        var finalJson = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", tail.EventId));
        var final = JsonSerializer.Deserialize<InventoryUnorderedBaseUnitInvoiceShareV1>(finalJson, PurchaseCostJson)!;
        Assert.True(final.PoolRecognized); Assert.NotNull(final.Recognition);
        Assert.Equal(0, final.CumulativeQuantity.Value().CompareTo(ExactCostRatio.Of(3m)));
        Assert.Equal(0, final.CumulativeInvoiceValue.Value().CompareTo(ExactCostRatio.Of(100.01m)));
        Assert.Equal(0, final.Recognition!.AverageRoundingResidue.Value().CompareTo(ExactCostRatio.Of(-0.0001m)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(physicalHash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementCostStamps WHERE MovementId=@id AND CurrencyId=@currency AND Status=2 AND BaseAmount IS NULL AND Amount IS NULL", ("@id", receipt.Request.MovementId), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
    }

    [SqlServerFact]
    public async Task Concurrent_partial_base_invoices_cannot_value_more_than_the_actual_receipt_quantity()
    {
        try
        {
            await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL-RACE");
            var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 50m);
            var second = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 60m);
            async Task<bool> Deliver(WorkInboxEventV1 source)
            {
                try { await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites()); return true; }
                catch (InvalidOperationException error) when (error.Message == "purchase_invoice_unordered_cost_pending") { return false; }
                catch (OutboxPermanentFailureException error) when (error.Code == "purchase_invoice_cost_receipt_share_conflict") { return false; }
            }
            var results = await Task.WhenAll(Deliver(first), Deliver(second));
            Assert.Single(results, x => x);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.False(await Deliver(results[0] ? second : first));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        }
        catch (Exception error)
        {
            NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, error);
            throw;
        }
    }

    [SqlServerFact]
    public async Task Consumed_base_receipt_keeps_later_invoice_share_pending_without_rewriting_the_previously_retained_cost()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL-CONSUMED");
        var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 1m, 20m);
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await using (var owner = run.Store(CompanyA))
        {
            var label = (await owner.Labels.FindLabelAsync(receipt.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new(StockPartyKind.Company, CompanyA), new(StockPartyKind.Company, CompanyA), receipt.Request.LocationId, label, BlockState.Free);
            await owner.Movements.RecordMovementAsync(new(Guid.NewGuid(), CompanyA, StockMovementKind.Issue, BaseReceiptTime.AddHours(1),
                new("synthetic.partial-base-consumption", Guid.NewGuid()), [StockMovementLine.InBaseUnit(position, StockDirection.Out, label.BaseUnitBinding!, 1m)], CostResult.NotCalculated), Metadata(run));
        }
        Assert.Equal("purchase_invoice_unordered_cost_pending", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ApplyInvoiceCostCore(run, PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 80m), new FirstCostPrerequisites()))).Message);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }

    private static WorkInboxEventV1 PartialBaseCostEvent(WorkInboxEventV1 whole, decimal quantity, decimal net)
    {
        var invoice = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(whole.PayloadJson, PurchaseCostJson)!;
        var line = invoice.Lines![0]; var receipt = line.UnorderedGoodsCostSource!;
        invoice = invoice with { Net = net, Lines = [line with { Net = net, UnorderedGoodsCostSource = null,
            UnorderedGoodsCostShares = [receipt with { MatchedQuantity = quantity, AcceptedQuantity = receipt.MatchedQuantity }],
            QuantityProof = line.QuantityProof! with { Quantity = quantity } }] };
        return whole with { PayloadJson = JsonSerializer.Serialize(invoice, PurchaseCostJson) };
    }
}
