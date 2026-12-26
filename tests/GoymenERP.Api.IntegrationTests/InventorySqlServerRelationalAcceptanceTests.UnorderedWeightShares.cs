using System.Data;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D162 for a receipt without an order, on real SQL Server. SENTETIK goods: four coils, 12,000 kg on one weighing.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Coils_received_without_an_order_wait_for_a_documented_weight_and_another_person()
    {
        await using var run = await Run.StartAsync(); await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(); var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var occurrence = await RecordPhysicalOccurrence(run, db, company, audit, writer, SettingsUnitIdentitiesV1.Piece, "4", new(2026, 11, 23));
        var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SYN-WEIGHT-SHARE",
            null, "SYN-COIL-1", await run.LocationOfAsync(CompanyA), Guid.NewGuid(), "12000", 4);
        var physicalOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        var envelope = PhysicalEnvelope(run, "weight-share-physical", "weight-share-physical-original");
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(occurrence, physical), ReceiptMetadata(run, envelope.IdempotencyKey, envelope.CorrelationId));
            await physicalOwner.StageAsync(occurrence, physical, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), envelope, _ => Task.CompletedTask, default);
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        var correlation = new CorrelationContext(); correlation.Set("weight-share", null, "Integration", null, null);
        var reviews = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(Guid.NewGuid(), CompanyA), new CommercialReviewAuthority(),
            correlation, physicalOwner, audit, writer, TimeProvider.System);
        var currency = Guid.NewGuid();
        var first = await AddMaterialInvoiceAsync(run, db, reviews, occurrence, currency, 1m, false, 0);
        var last = await AddMaterialInvoiceAsync(run, db, reviews, occurrence, currency, 3m, false, 0);
        var clerk = new FixedCurrentUser(Guid.NewGuid(), CompanyA); var approver = new FixedCurrentUser(Guid.NewGuid(), CompanyA);
        var store = new PurchasingStore(db, company, audit, TimeProvider.System, decisionAuditWriter: writer);
        var receipt = occurrence.Source;
        await FinalizeAsync(first); await FinalizeAsync(last);
        // Nobody answered: no piece ratio is given anywhere, and the last invoice waits for the first.
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await PortAsync(first.Invoice.Id));
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, null, 0), await PortAsync(last.Invoice.Id));

        var id = first.Invoice.Id; var line = first.Invoice.Lines[0].Id;
        var question = Assert.Single((await Workflow(clerk).ReadWeightSharesAsync(id)).Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.AnswerMissing), true, "12000", receipt.AcceptanceLineId),
            (question.State, question.SuggestDifferent, question.ReceiptKg, question.GoodsAcceptanceLineId!.Value));
        // The receipt without an order is found by its own line only.
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => Workflow(clerk).AnswerWeightAsync(id,
            new("0", line, receipt.AcceptanceId, true), Key("no-line")))).Status);
        await Workflow(clerk).AnswerWeightAsync(id, new("0", line, receipt.AcceptanceId, false, "3400", Source: nameof(PurchaseInvoiceWeightSource.Document),
            Reason: "SYN irsaliye", GoodsAcceptanceLineId: receipt.AcceptanceLineId), Key("answer"));
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await PortAsync(id));
        // The step of a receipt without an order alone stops the rollback: no event and no ordered step exists yet.
        Assert.Equal((1, 0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedWeightSteps"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@type", ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType))));
        var guard = Assert.IsType<SqlOperation>(new AddInvoiceWeightSteps().DownOperations[0]).Sql;
        Assert.Equal(52755, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        var waiting = Assert.Single((await Workflow(clerk).ReadPendingWeightsAsync()).Items);
        Assert.Equal((id, (Guid?)receipt.AcceptanceLineId, true, null), (waiting.InvoiceId, waiting.GoodsAcceptanceLineId, waiting.OwnEntry, waiting.BlockedCode));
        var own = await Assert.ThrowsAsync<PurchasingServiceException>(() => Workflow(clerk).DecideWeightAsync(id, Decision(), Key("own")));
        Assert.Equal((409, PurchaseIncomingInvoice.MakerChecker), (own.Status, own.Code));
        var approved = await Workflow(approver).DecideWeightAsync(id, Decision(), Key("approve"));
        Assert.Empty((await Workflow(clerk).ReadPendingWeightsAsync()).Items);
        Assert.Equal("3400", Assert.Single(approved.Weights.Shares).ShareKg);
        Assert.True((await Workflow(approver).DecideWeightAsync(id, Decision(), Key("approve"))).IsReplay);
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 3_400m, 1), await PortAsync(id));
        Assert.Equal("8600", Assert.Single((await Workflow(clerk).ReadWeightSharesAsync(last.Invoice.Id)).Shares).ShareKg);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id AND JSON_VALUE(PayloadJson,'$.shares[0].goodsAcceptanceLineId')=@line",
            ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", id), ("@line", receipt.AcceptanceLineId.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id AND JSON_VALUE(PayloadJson,'$.shares[0].shareKg') LIKE '8600%'",
            ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", last.Invoice.Id)));
        Assert.Equal((2, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedWeightSteps"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps")));

        PurchaseInvoiceWeightDecisionRequestV1 Decision() => new("1", line, receipt.AcceptanceId, true, GoodsAcceptanceLineId: receipt.AcceptanceLineId);
        PurchasingCommandMetadata Key(string key) => new("weight-" + key, "weight-share", null, GoodsReceiptTime);
        PurchaseIncomingInvoiceWorkflow Workflow(FixedCurrentUser actor) => new(company, actor, new UnorderedInvoiceAuthority(actor), correlation, store, TimeProvider.System,
            unorderedMatching: new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physicalOwner), weights: store);
        async Task FinalizeAsync((PurchaseIncomingInvoice Invoice, Guid ReviewId) item)
        {
            await Workflow(clerk).MatchUnorderedAsync(item.Invoice.Id, new("1", [item.ReviewId]), Key("match-" + item.Invoice.Id.ToString("N")));
            await Workflow(clerk).FinalizeAsync(item.Invoice.Id, new("2"), Key("final-" + item.Invoice.Id.ToString("N")));
            db.ChangeTracker.Clear();
        }
        async Task<(PurchaseInvoiceWeightBasis, decimal?, int)> PortAsync(Guid invoice)
        {
            var answer = await new PurchaseInvoiceWeightShareReadPort(db, company).ReadAsync(CompanyA, invoice);
            var share = Assert.Single(answer.Shares);
            Assert.Equal((PurchaseInvoiceWeightShareOutcomeV1.Found, (Guid?)occurrence.Source.AcceptanceLineId), (answer.Outcome, share.GoodsAcceptanceLineId));
            return (share.Basis, share.QuantityKg, share.DecisionNo);
        }
    }
}
