using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_purchase_invoice_gives_a_label_its_account_class_and_material_that_left_before_it_is_announced_again()
    {
        await using var run = await Run.StartAsync();
        var input = await SeedInvoiceCostReceipt(run, 10m, documentsComplete: true);
        var resale = await SeedInvoiceCostReceipt(run, 10m, documentsComplete: true);
        var both = await SeedInvoiceCostReceipt(run, 10m, documentsComplete: true);
        Assert.Equal(InventoryAccountClassV1.Unknown, await ClassAsync(input.LabelId));

        // Split before the invoice, and part of it already taken into production.
        var (taken, kept) = (Guid.NewGuid(), Guid.NewGuid());
        await RepackAsync(InventoryLabelTransformationKindV1.Split, [input.LabelId], (taken, 3m), (kept, 1m));
        var issue = IssueRequest(Guid.NewGuid(), taken, await LabelVersionTextAsync(run, taken), "2");
        await CommitIssueAsync(run, issue, ManufacturingMetadata(run, "class-issue"));
        var before = Assert.Single(await MaterialEventsAsync(run, issue.MovementId));
        Assert.Equal(InventoryAccountClassV1.Unknown, before.AccountClass);

        var invoice = Bought(InvoiceCostEvent(input, 4m, 60m), "production-input");
        await ApplyInvoiceCost(run, invoice);
        await ApplyInvoiceCost(run, invoice);
        var events = await MaterialEventsAsync(run, issue.MovementId);
        Assert.Equal(2, events.Count);
        Assert.Equal(before with { Revision = 2, AccountClass = InventoryAccountClassV1.Production, CorrelationId = events[1].CorrelationId }, events[1]);
        Assert.Equal((InventoryAccountClassV1.Production, InventoryAccountClassV1.Production), (await ClassAsync(taken), await ClassAsync(kept)));

        // Goods bought for resale are another account: no merge, and nothing is written.
        await ApplyInvoiceCost(run, InvoiceCostEvent(resale, 4m, 40m));
        Assert.Equal(InventoryAccountClassV1.Trade, await ClassAsync(resale.LabelId));
        var refused = await Assert.ThrowsAsync<InventoryLabelGenealogyException>(() =>
            RepackAsync(InventoryLabelTransformationKindV1.Merge, [kept, resale.LabelId], (Guid.NewGuid(), 5m)));
        Assert.Equal((409, InventoryLabelGenealogyCodesV1.AccountClassConflict), (refused.Status, refused.Code));

        // One receipt, two purposes: nobody chooses for them.
        await ApplyInvoiceCost(run, InvoiceCostEvent(both, 2m, 20m));
        Assert.Equal(InventoryAccountClassV1.Trade, await ClassAsync(both.LabelId));
        await ApplyInvoiceCost(run, Bought(InvoiceCostEvent(both, 2m, 20m), "production-input"));
        Assert.Equal(InventoryAccountClassV1.Unknown, await ClassAsync(both.LabelId));

        // Pieces of the same goods join again and keep the class.
        var joined = Guid.NewGuid();
        await RepackAsync(InventoryLabelTransformationKindV1.Merge, [kept, taken], (joined, 2m));
        Assert.Equal(InventoryAccountClassV1.Production, await ClassAsync(joined));

        async Task<string> ClassAsync(Guid labelId)
        {
            await using var context = run.Context(CompanyA);
            return await InventoryLabelAccountClasses.OfAsync(context, labelId, CancellationToken.None);
        }

        async Task RepackAsync(InventoryLabelTransformationKindV1 kind, Guid[] sources, params (Guid Id, decimal Kilograms)[] outputs)
        {
            var inputs = new List<InventoryLabelTransformationSourceV1>();
            foreach (var id in sources) inputs.Add(new(id, await LabelVersionTextAsync(run, id)));
            await using var owner = run.Store(CompanyA);
            await owner.Store.TransformAsync(new(Guid.NewGuid(), kind, inputs,
                [.. outputs.Select(output => new InventoryLabelTransformationOutputV1(output.Id, $"SYN-{output.Id:N}"[..20], Kilograms.Of(output.Kilograms).ToString()))],
                At, "SENTETIK"), Metadata(run));
        }

        static WorkInboxEventV1 Bought(WorkInboxEventV1 invoice, string purpose)
        {
            var payload = JsonSerializer.Deserialize<PurchaseInvoiceFinalizedPayloadV1>(invoice.PayloadJson, PurchaseCostJson)!;
            return invoice with { PayloadJson = JsonSerializer.Serialize(payload with { Lines = [payload.Lines[0] with { LinePurpose = purpose }] }, PurchaseCostJson) };
        }
    }

    [SqlServerFact]
    public async Task An_output_without_a_class_gets_one_from_another_person_and_what_was_sent_goes_out_again_with_it()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOutputAccountClasses().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var location = await run.LocationOfAsync(CompanyA);
        var coil = await CostedLabelAsync(run, location, 100m, 10m, 1m);
        var order = Guid.NewGuid();
        var issued = await CommitIssueAsync(run, IssueRequest(order, coil.Id, "2", "100"), ManufacturingMetadata(run, "class-order"));

        // The output is recorded without a class: it enters the stock and may be used at once.
        var open = OutputRequest(order, coil.Id, issued.ParentLabelVersion, location, "60");
        var openKey = ManufacturingMetadata(run, "class-open");
        var made = await CommitOutputV2Async(run, CompanyA, WithAccountClass(open, null), openKey);
        // Sent again after the card got its mark: the same output, still without a class.
        Assert.True((await CommitOutputV2Async(run, CompanyA, WithAccountClass(open, new(InventoryAccountClassV1.FinishedProduced, FromProductCard: true)), openKey)).IsReplay);
        var changed = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() => CommitOutputV2Async(run, CompanyA,
            WithAccountClass(open, new(InventoryAccountClassV1.FinishedProduced, FromProductCard: false)), openKey));
        Assert.Equal(409, changed.Status);
        var chosen = OutputRequest(order, coil.Id, made.ParentLabelVersion, location, "40");
        await CommitOutputV2Async(run, CompanyA, WithAccountClass(chosen, new(InventoryAccountClassV1.SemiFinished, FromProductCard: false)), ManufacturingMetadata(run, "class-chosen"));
        Assert.Equal((InventoryAccountClassV1.Unknown, InventoryAccountClassV1.SemiFinished), (await OutputClassAsync(run, open.LabelId), await OutputClassAsync(run, chosen.LabelId)));

        var cost = Closing(order, open, 60m, 10m, 600m, new(1000m, 0m, []), ManufacturingAt.AddHours(4));
        cost = cost with { Outputs = [.. cost.Outputs, new(chosen.OutputId, chosen.MovementId, chosen.LabelId, 40m, 10m, null, 400m)] };
        await StageCostGenerationAsync(run, cost, ManufacturingMetadata(run, "class-cost"), commit: true);
        Assert.Equal([(open.LabelId, InventoryAccountClassV1.Unknown), (chosen.LabelId, InventoryAccountClassV1.SemiFinished)],
            Classes(Assert.Single(await OutputCostEventsAsync(run, cost.GenerationId)), open.LabelId));
        var used = IssueRequest(Guid.NewGuid(), open.LabelId, await LabelVersionTextAsync(run, open.LabelId), "10");
        await CommitIssueAsync(run, used, ManufacturingMetadata(run, "class-used"));

        var waiting = Assert.Single((await StoreAsync(store => store.ReadOutputsWithoutAccountClassAsync())).Items);
        Assert.Equal((open.LabelId, order, "60"), (waiting.LabelId, waiting.OrderId, waiting.QuantityKg));
        Assert.Empty((await StoreAsync(store => store.ReadOutputsWithoutAccountClassAsync(), CompanyB)).Items);

        var request = new SetInventoryOutputAccountClassV1(InventoryAccountClassV1.FinishedProduced, "SENTETIK rulo satılacak");
        var recorder = AllocationMetadata(run) with { ActorId = run.Actor.ToString("D").ToUpperInvariant() };
        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        Assert.Equal((409, InventoryOutputAccountClassCodesV1.SamePerson), await RefusalAsync(open.LabelId, request, recorder));
        Assert.Equal((409, InventoryOutputAccountClassCodesV1.NotAnOutput), await RefusalAsync(coil.Id, request, second));
        Assert.Equal((409, InventoryOutputAccountClassCodesV1.AlreadySet), await RefusalAsync(chosen.LabelId, request, second));
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed), await RefusalAsync(open.LabelId, request with { AccountClass = InventoryAccountClassV1.Trade }, second));
        Assert.Equal((404, InventoryLabelGenealogyCodesV1.LabelNotFound), await RefusalAsync(open.LabelId, request, second, CompanyB));
        Assert.Single(await OutputCostEventsAsync(run, cost.GenerationId));

        Assert.Equal((null, InventoryStockCostClassCommandV1.GiveOutput, "SemiFinished: FinishedProduced:"), await OfferedAsync(run, open.LabelId));
        Assert.False((await StoreAsync(store => store.SetOutputAccountClassAsync(open.LabelId, request, second, NoFence))).IsReplay);
        Assert.True((await StoreAsync(store => store.SetOutputAccountClassAsync(open.LabelId, request, second, NoFence))).IsReplay);
        Assert.Equal((409, InventoryOutputAccountClassCodesV1.AlreadySet), await RefusalAsync(open.LabelId, request, Fresh(second)));
        Assert.Empty((await StoreAsync(store => store.ReadOutputsWithoutAccountClassAsync())).Items);
        var material = await MaterialEventsAsync(run, used.MovementId);
        Assert.Equal([(1L, InventoryAccountClassV1.Unknown), (2L, InventoryAccountClassV1.FinishedProduced)], material.Select(item => (item.Revision, item.AccountClass)));
        Assert.Equal(material[0].TlAmount, material[1].TlAmount);
        var costs = await OutputCostEventsAsync(run, cost.GenerationId);
        Assert.Equal([(1L, ProductionOutputCostStateV1.Recognized), (2L, ProductionOutputCostStateV1.Recognized)], costs.Select(item => (item.Revision, item.State)));
        Assert.Equal([(open.LabelId, InventoryAccountClassV1.FinishedProduced), (chosen.LabelId, InventoryAccountClassV1.SemiFinished)], Classes(costs[1], open.LabelId));
        Assert.Equal((costs[0].InputTotalTl, costs[0].Outputs.Sum(row => decimal.Parse(row.TlAmount, System.Globalization.CultureInfo.InvariantCulture))),
            (costs[1].InputTotalTl, costs[1].Outputs.Sum(row => decimal.Parse(row.TlAmount, System.Globalization.CultureInfo.InvariantCulture))));

        // The class took a number of the closing's events; opening an order again comes after it and keeps the class.
        var again = Guid.NewGuid();
        var coilAgain = await CostedLabelAsync(run, location, 100m, 10m, 1m);
        issued = await CommitIssueAsync(run, IssueRequest(again, coilAgain.Id, "2", "100"), ManufacturingMetadata(run, "class-again"));
        var whole = OutputRequest(again, coilAgain.Id, issued.ParentLabelVersion, location, "100");
        await CommitOutputV2Async(run, CompanyA, WithAccountClass(whole, null), ManufacturingMetadata(run, "class-whole"));
        var wholeCost = Closing(again, whole, 100m, 10m, 1000m, new(1000m, 0m, []), ManufacturingAt.AddHours(4));
        var recognized = await StageCostGenerationAsync(run, wholeCost, ManufacturingMetadata(run, "class-whole-cost"), commit: true);
        await StoreAsync(store => store.SetOutputAccountClassAsync(whole.LabelId, request, Fresh(second), NoFence));
        await ReverseClosingAsync(run, again, wholeCost.GenerationId, recognized.GenerationVersion);
        Assert.Equal([(1L, ProductionOutputCostStateV1.Recognized, InventoryAccountClassV1.Unknown), (2L, ProductionOutputCostStateV1.Recognized, InventoryAccountClassV1.FinishedProduced),
            (3L, ProductionOutputCostStateV1.Reversed, InventoryAccountClassV1.FinishedProduced)],
            (await OutputCostEventsAsync(run, wholeCost.GenerationId)).Select(item => (item.Revision, item.State, Assert.Single(item.Outputs).AccountClass)));
        Assert.Equal(52736, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        static (Guid, string)[] Classes(InventoryProductionOutputCostRecordedV1 item, Guid first) =>
            [.. item.Outputs.OrderBy(row => row.LabelId == first ? 0 : 1).Select(row => (row.LabelId, row.AccountClass))];

        async Task<T> StoreAsync<T>(Func<InventoryStore, Task<T>> work, Guid? company = null)
        {
            await using var owner = run.Store(company ?? CompanyA);
            return await work(owner.Store);
        }

        async Task<(int, string)> RefusalAsync(Guid labelId, SetInventoryOutputAccountClassV1 asked, InventoryCommandMetadata metadata, Guid? company = null)
        {
            var refused = await Assert.ThrowsAsync<InventoryTransferException>(() =>
                StoreAsync(store => store.SetOutputAccountClassAsync(labelId, asked, metadata, NoFence), company));
            return (refused.Status, refused.Code);
        }
    }

    private static InventoryManufacturingOutputRequestV2 WithAccountClass(InventoryManufacturingOutputRequestV1 output, InventoryOutputAccountClassV1? accountClass) =>
        new(output.CompanyId, output.ManufacturingOrderId, output.OutputId, output.ManufacturingOrderVersionAfter, output.ParentLabelId,
            output.ExpectedParentLabelVersion, InventoryManufacturingOutputClassificationV2.GoodProduct, output.ProductId, output.ExpectedProductVersion,
            output.LotId, output.LabelId, output.LabelCode, output.HeatNumber, output.CoilNumber, output.RequiredDocuments, output.OwnerKind,
            output.OwnerId, output.CustodianKind, output.CustodianId, output.LocationId, output.InitialBlock, output.MovementId, output.QuantityKg,
            output.OccurredAtUtc, AccountClass: accountClass);

    private static async Task<string> OutputClassAsync(Run run, Guid labelId)
    {
        await using var context = run.Context(CompanyA);
        return await InventoryLabelAccountClasses.OfAsync(context, labelId, CancellationToken.None);
    }
}
