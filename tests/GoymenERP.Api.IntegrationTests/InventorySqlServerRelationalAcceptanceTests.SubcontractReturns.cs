using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using ReviewCodes = GoymenERP.Modules.Inventory.Application.InventorySubcontractReturnCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>LOJ-D33 on real SQL: 10.000 kg ordered and sent, 2.000 kg come back. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_unprocessed_return_gives_its_kilograms_back_once_after_somebody_confirms_it()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSubcontractReturnReviews().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var way = await SubcontractWay.StartAsync(run);
        var sent = await way.SeedAsync("SYN-D33-SENT", 10000m);
        var other = await way.SeedAsync("SYN-D33-OTHER", 1m);
        await way.MoveAsync(sent, 10000m, back: false);
        var child = Guid.NewGuid();
        await way.SplitAsync(sent, (Guid.NewGuid(), 8000m), (child, 2000m));
        var back = await way.MoveAsync(child, 2000m, back: true);

        // Nobody confirmed it: the return still counts as sent.
        Assert.Equal(("10000", "10000", "0", "0"), await way.RemainingAsync());
        await way.RefusedAsync(child, 2000m);
        var open = Assert.Single(await way.OpenAsync());
        Assert.Equal((back.TransferId, child, "2000", "Waiting", way.OrderId, "10000", "0"), (open.TransferId, open.LabelId, open.ReturnedKg, open.Status,
            open.SubcontractOrderId!.Value, open.SentKg, open.ConfirmedKg));

        var metadata = Metadata(run);
        Assert.Equal((409, ReviewCodes.Changed), await way.ReviewRefusalAsync(back, "1999"));
        Assert.Equal((404, ReviewCodes.NotFound), await way.ReviewRefusalAsync(back with { LineId = Guid.NewGuid() }, "2000"));
        var confirmed = await way.ReviewAsync(back, "2000", metadata: metadata);
        Assert.Equal((false, "Unprocessed"), (confirmed.IsReplay, confirmed.Return.Status));
        Assert.True((await way.ReviewAsync(back, "2000", metadata: metadata)).IsReplay);
        Assert.Equal((409, ReviewCodes.AlreadyReviewed), await way.ReviewRefusalAsync(back, "2000"));
        Assert.Empty(await way.OpenAsync());
        Assert.Equal(("10000", "10000", "2000", "2000"), await way.RemainingAsync());

        // 2.000 leave again and the right is used up; the same goods may come back once more.
        await way.MoveAsync(child, 2000m, back: false);
        Assert.Equal(("10000", "12000", "2000", "0"), await way.RemainingAsync());
        await way.RefusedAsync(other, 1m);
        var again = await way.MoveAsync(child, 2000m, back: true);
        Assert.Equal("2000", Assert.Single(await way.OpenAsync()).SentKg);
        await way.ReviewAsync(again, "2000");
        Assert.Equal(("10000", "12000", "4000", "2000"), await way.RemainingAsync());

        Assert.Equal(52743, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.SubcontractReturnReviews SET ReturnedKg = SentKg + 1"))).Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'inventory.subcontract-return.reviewed.v1'"));
    }

    [SqlServerFact]
    public async Task Processed_goods_unknown_sources_and_more_than_was_sent_give_no_right_to_send_again()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var processed = await way.SeedAsync("SYN-D33-PROCESSED", 2000m);
        var one = await way.SeedAsync("SYN-D33-ONE", 4000m);
        var two = await way.SeedAsync("SYN-D33-TWO", 4000m);
        foreach (var (label, kilograms) in new[] { (processed, 2000m), (one, 4000m), (two, 4000m) }) await way.MoveAsync(label, kilograms, back: false);
        var made = await way.MoveAsync(processed, 2000m, back: true);
        Assert.Equal("Processed", (await way.ReviewAsync(made, "2000", unprocessed: false)).Return.Status);
        Assert.Equal(("10000", "10000", "0", "0"), await way.RemainingAsync());

        // Two dispatches in one label: nobody can say which one came back.
        var merged = Guid.NewGuid();
        await way.MergeAsync(merged, 8000m, one, two);
        var mixed = await way.MoveAsync(merged, 8000m, back: true);
        Assert.Equal("SourceUnknown", Assert.Single(await way.OpenAsync()).Status);
        Assert.Equal((409, ReviewCodes.SourceUnknown), await way.ReviewRefusalAsync(mixed, "8000"));
        Assert.Equal(("10000", "10000", "0", "0"), await way.RemainingAsync());
        await way.ReviewAsync(mixed, "8000", unprocessed: false);
        Assert.Empty(await way.OpenAsync());

        // More than the dispatch line sent, however it got there: the second part waits for review.
        var full = await way.SeedAsync("SYN-D33-FULL", 3000m);
        way.OrderedKg = 13000m;
        var left = await way.MoveAsync(full, 3000m, back: false);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(full, (first, 1000m), (second, 2000m));
        await way.ReviewAsync(await way.MoveAsync(first, 1000m, back: true), "1000");
        await run.ExecuteAsync("UPDATE inventory.TransferDispatchLines SET ActualKg = 2500 WHERE TransferId = @id", ("@id", left.TransferId));
        var beyond = await way.MoveAsync(second, 2000m, back: true);
        Assert.Equal(("ExceedsSent", "2500", "1000"), Assert.Single((await way.OpenAsync()).Select(row => (row.Status, row.SentKg, row.ConfirmedKg))));
        Assert.Equal((409, ReviewCodes.ExceedsSent), await way.ReviewRefusalAsync(beyond, "2000"));

        await using var foreign = run.Store(CompanyB);
        Assert.Empty((await foreign.Store.ReadOpenSubcontractReturnsAsync()).Items);
    }

    /// <summary>The returned 2.000 kg may leave again once: of two shipments at the same moment one leaves.</summary>
    [SqlServerFact]
    public async Task Two_shipments_at_once_do_not_both_use_the_same_returned_kilograms()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var sent = await way.SeedAsync("SYN-D33-RACE", 10000m);
        var other = await way.SeedAsync("SYN-D33-RACE-2", 2000m);
        await way.MoveAsync(sent, 10000m, back: false);
        var child = Guid.NewGuid();
        await way.SplitAsync(sent, (Guid.NewGuid(), 8000m), (child, 2000m));
        await way.ReviewAsync(await way.MoveAsync(child, 2000m, back: true), "2000");
        var plans = new[] { await way.PlanAsync(child, 2000m, back: false), await way.PlanAsync(other, 2000m, back: false) };

        var outcomes = await Task.WhenAll(plans.Select(async plan =>
        {
            try { await way.DispatchAsync(plan, back: false); return "Sent"; }
            catch (InventoryTransferException exception) { return exception.Code; }
        }));

        Assert.Single(outcomes, outcome => outcome == "Sent");
        Assert.Contains(outcomes, outcome => outcome is InventoryTransferSubcontractCodesV1.ExcessNotAllowed or InventoryTransferCodesV1.ConcurrentChange);
        Assert.Equal(("10000", "12000", "2000", "0"), await way.RemainingAsync());
    }

    /// <summary>ALS-D167: the order may be closed only when nothing of it is outside; what is outside is named with its transfer.</summary>
    [SqlServerFact]
    public async Task What_is_still_with_the_subcontractor_is_named_until_the_last_label_is_accepted_back()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        Assert.Equal(UnreturnedSubcontractMaterialOutcomeV1.None, (await way.UnreturnedAsync()).Outcome);
        var sent = await way.SeedAsync("SYN-D167-SENT", 6000m);
        var own = await way.SeedAsync("SYN-D167-OWN", 500m);

        // On the way out, then there.
        var plan = await way.PlanAsync(sent, 6000m, back: false);
        await way.DispatchAsync(plan, back: false);
        Assert.Equal((plan.TransferId, UnreturnedSubcontractMaterialPlaceV1.OnTheWayOut, sent, "6000", way.Party, false),
            Item(Assert.Single((await way.UnreturnedAsync()).Items!)));
        await way.AcceptAsync(plan);
        var (part, rest) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(sent, (part, 2000m), (rest, 4000m));
        Assert.Equal([(plan.TransferId, UnreturnedSubcontractMaterialPlaceV1.AtSubcontractor, part, "2000", way.Party, false),
            (plan.TransferId, UnreturnedSubcontractMaterialPlaceV1.AtSubcontractor, rest, "4000", way.Party, false)],
            (await way.UnreturnedAsync()).Items!.Select(Item).OrderBy(item => item.Item4));

        // On the way back it is still open, with the return transfer to accept; accepted here it is gone from the list.
        var back = await way.PlanAsync(part, 2000m, back: true);
        await way.DispatchAsync(back, back: true);
        Assert.Contains((back.TransferId, UnreturnedSubcontractMaterialPlaceV1.OnTheWayBack, part, "2000", way.Party, false),
            (await way.UnreturnedAsync()).Items!.Select(Item));
        await way.AcceptAsync(back);
        Assert.Equal([rest], (await way.UnreturnedAsync()).Items!.Select(item => item.LabelId));

        // Sent there again on another order: it belongs to that one. Merged there with the rest of this order, the label is shared.
        var first = way.OrderId;
        way.OrderId = Guid.NewGuid();
        await way.MoveAsync(part, 2000m, back: false);
        await way.MoveAsync(own, 500m, back: false);
        Assert.Equal([rest], (await way.UnreturnedAsync(first)).Items!.Select(item => item.LabelId));
        Assert.Equal(new[] { part, own }.Order(), (await way.UnreturnedAsync()).Items!.Select(item => item.LabelId).Order());
        var merged = Guid.NewGuid();
        await way.MergeAsync(merged, 4500m, rest, own);
        Assert.Equal((plan.TransferId, UnreturnedSubcontractMaterialPlaceV1.AtSubcontractor, merged, "4500", way.Party, true),
            Item(Assert.Single((await way.UnreturnedAsync(first)).Items!)));
        var owner = Assert.Single((await way.UnreturnedAsync(first)).Items!);
        Assert.Equal(("Company", CompanyA), (owner.OwnerKind, owner.OwnerId));

        await way.MoveAsync(merged, 4500m, back: true);
        var none = await way.UnreturnedAsync(first);
        Assert.Equal((UnreturnedSubcontractMaterialOutcomeV1.None, 0), (none.Outcome, none.Items!.Count));

        // Another company's question is not answered with "nothing".
        var foreign = await way.UnreturnedAsync(first, CompanyB);
        Assert.Equal((UnreturnedSubcontractMaterialOutcomeV1.Unavailable, true), (foreign.Outcome, foreign.Items is null));

        static (Guid, UnreturnedSubcontractMaterialPlaceV1, Guid, string?, Guid, bool) Item(UnreturnedSubcontractMaterialV1 item) =>
            (item.TransferId, item.Place, item.LabelId, item.QuantityKg, item.SubcontractorPartyId, item.SharedWithOtherSource);
    }

    /// <summary>One subcontractor, one order, and the way there and back.</summary>
    private sealed class SubcontractWay(Run run, Guid own, Guid there)
    {
        private readonly Guid party = Guid.NewGuid();
        private readonly List<InventorySubcontractOrderMaterialV1> labels = [];

        public Guid OrderId { get; set; } = Guid.NewGuid();
        public Guid Party => party;
        public decimal OrderedKg { get; set; } = 10000m;

        public static async Task<SubcontractWay> StartAsync(Run run) =>
            new(run, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1));

        private InventorySubcontractOrderMaterialV1[] Materials => [labels[0] with { QuantityKg = OrderedKg }, .. labels.Skip(1)];

        public async Task<Guid> SeedAsync(string code, decimal kilograms, Guid? customer = null)
        {
            var source = await SeedFreePhysicalSourceAsync(run, CompanyA, code, kilograms, customer);
            labels.Add(new(source.LabelId, source.ProductId, 0m));
            return source.LabelId;
        }

        /// <summary>A label that was already here joins what the order may send.</summary>
        public void Add(Guid labelId, Guid productId) => labels.Add(new(labelId, productId, 0m));

        public Task SplitAsync(Guid labelId, params (Guid Id, decimal Kilograms)[] parts) =>
            TransformAsync(InventoryLabelTransformationKindV1.Split, [labelId], parts);

        public Task MergeAsync(Guid labelId, decimal kilograms, params Guid[] sources) =>
            TransformAsync(InventoryLabelTransformationKindV1.Merge, sources, (labelId, kilograms));

        private async Task TransformAsync(InventoryLabelTransformationKindV1 kind, Guid[] sources, params (Guid Id, decimal Kilograms)[] outputs)
        {
            var inputs = new List<InventoryLabelTransformationSourceV1>();
            foreach (var id in sources) inputs.Add(new(id, await VersionAsync(id)));
            await using var scope = run.Store(CompanyA);
            await scope.Store.TransformAsync(new(Guid.NewGuid(), kind, inputs,
                [.. outputs.Select(part => new InventoryLabelTransformationOutputV1(part.Id, $"SYN-{part.Id:N}"[..20], Kilograms.Of(part.Kilograms).ToString()))],
                At, "SENTETIK"), Metadata(run));
        }

        private async Task<string> VersionAsync(Guid labelId) =>
            (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", labelId))).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public async Task<PlanInventoryTransferV1> PlanAsync(Guid labelId, decimal kilograms, bool back)
        {
            var (company, outside) = (("Company", CompanyA), ("Counterparty", party));
            var (from, to) = back ? (outside, company) : (company, outside);
            var plan = new PlanInventoryTransferV1(Guid.NewGuid(), back ? there : own, from.Item1, from.Item2, back ? own : there, to.Item1, to.Item2, At,
                [new(Guid.NewGuid(), labelId, await VersionAsync(labelId), Kilograms.Of(kilograms).ToString())]);
            await using var scope = run.Store(CompanyA);
            await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
            return plan;
        }

        public async Task DispatchAsync(PlanInventoryTransferV1 plan, bool back)
        {
            await using var scope = run.Store(CompanyA);
            var dispatch = back ? TransferDispatch() : TransferDispatch() with { SubcontractOrderId = OrderId };
            await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off,
                Metadata(run), Authorized, outside: back ? null : new(InventoryTransferDestinationPurposeV1.Subcontractor, Materials));
        }

        public async Task<(Guid TransferId, Guid LineId)> MoveAsync(Guid labelId, decimal kilograms, bool back)
        {
            var plan = await PlanAsync(labelId, kilograms, back);
            await DispatchAsync(plan, back);
            return await AcceptAsync(plan);
        }

        public async Task<UnreturnedSubcontractMaterialAnswerV1> UnreturnedAsync(Guid? orderId = null, Guid? asked = null)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (System.Data.Common.DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await using var reader = await GoymenERP.Modules.Inventory.Infrastructure.Persistence.SubcontractCoilExcessReader.EnlistAsync(connection, transaction, CompanyA);
            return await reader.ReadUnreturnedAsync(asked ?? CompanyA, orderId ?? OrderId);
        }

        public async Task<(Guid TransferId, Guid LineId)> AcceptAsync(PlanInventoryTransferV1 plan)
        {
            var line = plan.Lines[0].LineId;
            var incoming = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, line, At.AddHours(2));
            await using var scope = run.Store(CompanyA);
            await scope.Store.AcceptLineAsync(plan.TransferId, line, incoming, Metadata(run), Authorized);
            return (plan.TransferId, line);
        }

        /// <summary>What the order's shipment would show before the transfer leaves.</summary>
        public async Task<InventorySubcontractShipmentV1> ShownAsync(PlanInventoryTransferV1 plan)
        {
            await using var scope = run.Store(CompanyA);
            return (await scope.Store.ReadSubcontractShipmentAsync(plan.TransferId, OrderId, Materials))!;
        }

        public async Task RefusedAsync(Guid labelId, decimal kilograms)
        {
            var plan = await PlanAsync(labelId, kilograms, back: false);
            var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(plan, back: false));
            Assert.Equal((422, InventoryTransferSubcontractCodesV1.ExcessNotAllowed), (refused.Status, refused.Code));
        }

        public async Task<IReadOnlyList<InventorySubcontractReturnV1>> OpenAsync()
        {
            await using var scope = run.Store(CompanyA);
            return (await scope.Store.ReadOpenSubcontractReturnsAsync()).Items;
        }

        public async Task<InventorySubcontractReturnResultV1> ReviewAsync((Guid TransferId, Guid LineId) line, string kilograms, bool unprocessed = true,
            InventoryCommandMetadata? metadata = null)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.ReviewSubcontractReturnAsync(line.TransferId, line.LineId, new(unprocessed, kilograms, "SENTETIK kontrol edildi"),
                metadata ?? Metadata(run), Authorized);
        }

        public async Task<(int, string)> ReviewRefusalAsync((Guid TransferId, Guid LineId) line, string kilograms)
        {
            var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => ReviewAsync(line, kilograms));
            return (refused.Status, refused.Code);
        }

        /// <summary>Ordered, sent, returned unprocessed and still to be sent, as another module reads them.</summary>
        public async Task<(string, string, string, string)> RemainingAsync()
        {
            await using var scope = run.Store(CompanyA);
            var company = new CompanyContext();
            company.Set(CompanyA);
            var port = new InventorySubcontractOrderRemainingReadPort(scope.Store, company, new SubcontractWayOrder(new(OrderId, party, true, true, Materials)));
            var answer = (await port.ReadAsync(CompanyA, OrderId))!;
            Assert.Null(await port.ReadAsync(CompanyA, Guid.NewGuid()));
            var product = Assert.Single(answer.Products);
            return (product.OrderedKg, product.SentKg, product.ReturnedUnprocessedKg, product.RemainingKg);
        }
    }

    private sealed class SubcontractWayOrder(InventorySubcontractOrderV1 order) : IInventorySubcontractOrderReadPortV1
    {
        public Task<InventorySubcontractOrderV1?> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(orderId == order.OrderId ? order : null);
    }
}
