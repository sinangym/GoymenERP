using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D17 on real SQL: 5.000 kg for a subcontractor stay until the dispatch names the order. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_for_a_subcontractor_stay_without_an_order_and_leave_with_the_order_kept_on_the_dispatch()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddTransferSubcontractOrder().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-SUBCONTRACT", 5000m);
        var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1), "5000")
            with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = Guid.NewGuid() };
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        // kural: only a label that holds the company's own goods and nothing else may go into storage outside.
        await using (var scope = run.Store(CompanyA))
        {
            IInventoryTransferOwnGoodsReadPortV1 goods = scope.Store;
            Assert.True(await goods.HoldOnlyOwnGoodsAsync([source.LabelId]));
            Assert.False(await goods.HoldOnlyOwnGoodsAsync([source.LabelId, Guid.NewGuid()]));
            Assert.False(await goods.HoldOnlyOwnGoodsAsync([]));
        }
        var request = TransferDispatch();

        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(request));
        Assert.Equal((422, InventoryTransferSubcontractCodesV1.OrderRequired), (refused.Status, refused.Code));
        Assert.Equal(5000m, await TransferLabelKgAsync(run, source.LabelId));

        var order = Guid.NewGuid();
        Assert.Equal("InTransit", (await DispatchAsync(request with { SubcontractOrderId = order })).Transfer.Status);
        Assert.Equal((0m, order), (await TransferLabelKgAsync(run, source.LabelId), await run.ScalarAsync<Guid>(
            "SELECT SubcontractOrderId FROM inventory.TransferDispatches WHERE TransferId = @id", ("@id", plan.TransferId))));
        // The same dispatch on another order is another request.
        var other = await Assert.ThrowsAsync<InventoryTransferException>(
            () => DispatchAsync(request with { SubcontractOrderId = Guid.NewGuid() }));
        Assert.Equal((409, InventoryTransferCodesV1.TransferStateConflict), (other.Status, other.Code));
        Assert.Equal(52681, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        // A dispatch from before kilograms were required: nothing is guessed, and the refusal names that dispatch.
        await run.ExecuteAsync("ALTER TABLE inventory.TransferDispatchLines NOCHECK CONSTRAINT ALL; "
            + "UPDATE inventory.TransferDispatchLines SET ActualKg = NULL WHERE TransferId = @id", ("@id", plan.TransferId));
        await using (var scope = run.Store(CompanyA))
        {
            var unknown = await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.ReadSubcontractRemainingAsync(order,
                [new(source.LabelId, source.ProductId, 5000m)], CancellationToken.None));
            Assert.Equal((409, InventoryTransferSubcontractCodesV1.SentWeightUnknown, plan.TransferId), (unknown.Status, unknown.Code, unknown.RelatedTransferId));
        }

        async Task<InventoryTransferResultV1> DispatchAsync(DispatchInventoryTransferV1 dispatch)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch),
                InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized, outside: new(InventoryTransferDestinationPurposeV1.Subcontractor,
                    [new(source.LabelId, source.ProductId, 5000m)]));
        }
    }

    /// <summary>kural on real SQL: 5.000 kg of our own goods go into a storage warehouse without an order; a customer's goods do not.</summary>
    [SqlServerFact]
    public async Task Own_goods_enter_an_outside_storage_warehouse_without_an_order_and_goods_of_another_owner_stay()
    {
        await using var run = await Run.StartAsync();
        var storage = new InventoryTransferOutsideDispatchV1(InventoryTransferDestinationPurposeV1.Storage);
        var own = await PlanAsync("SYN-STORE-OWN");
        var foreign = await PlanAsync("SYN-STORE-FOREIGN");
        // The balance belongs to a customer; only the owner differs from the first label.
        await run.ExecuteAsync("UPDATE inventory.Balances SET OwnerKind = 2, OwnerId = NEWID() WHERE LabelId = @id", ("@id", foreign.Lines[0].LabelId));

        var withOrder = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(own,
            TransferDispatch() with { SubcontractOrderId = Guid.NewGuid() }));
        Assert.Equal((422, InventoryTransferSubcontractCodesV1.OrderMismatch), (withOrder.Status, withOrder.Code));
        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(foreign, TransferDispatch()));
        Assert.Equal((422, InventoryTransferSubcontractCodesV1.StorageOwnGoodsOnly), (refused.Status, refused.Code));
        Assert.Equal("InTransit", (await DispatchAsync(own, TransferDispatch())).Transfer.Status);

        Assert.Equal((0m, 5000m), (await TransferLabelKgAsync(run, own.Lines[0].LabelId), await TransferLabelKgAsync(run, foreign.Lines[0].LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatches WHERE SubcontractOrderId IS NULL"));
        await using (var scope = run.Store(CompanyA))
            Assert.False(await ((IInventoryTransferOwnGoodsReadPortV1)scope.Store).HoldOnlyOwnGoodsAsync([foreign.Lines[0].LabelId]));

        async Task<PlanInventoryTransferV1> PlanAsync(string code)
        {
            var source = await SeedFreePhysicalSourceAsync(run, CompanyA, code, 5000m);
            var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1), "5000")
                with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = Guid.NewGuid() };
            await using var scope = run.Store(CompanyA);
            await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
            return plan;
        }

        async Task<InventoryTransferResultV1> DispatchAsync(PlanInventoryTransferV1 plan, DispatchInventoryTransferV1 dispatch)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch),
                InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized, outside: storage);
        }
    }

    /// <summary>kural on real SQL: nobody has said yet what the outside warehouse is, so 5.000 kg stay; as storage it takes them.</summary>
    [SqlServerFact]
    public async Task Goods_stay_while_the_kind_of_the_outside_warehouse_is_undecided()
    {
        await using var run = await Run.StartAsync();
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-UNDECIDED", 5000m);
        var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1), "5000")
            with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = Guid.NewGuid() };
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);

        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(InventoryTransferDestinationPurposeV1.Undecided));
        Assert.Equal((409, InventoryTransferSubcontractCodesV1.DestinationPurposeUndecided), (refused.Status, refused.Code));
        Assert.Equal((5000m, 0), (await TransferLabelKgAsync(run, source.LabelId),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatches")));

        Assert.Equal("InTransit", (await DispatchAsync(InventoryTransferDestinationPurposeV1.Storage)).Transfer.Status);
        Assert.Equal(0m, await TransferLabelKgAsync(run, source.LabelId));

        async Task<InventoryTransferResultV1> DispatchAsync(InventoryTransferDestinationPurposeV1 purpose)
        {
            await using var scope = run.Store(CompanyA);
            var company = new CompanyContext();
            company.Set(CompanyA);
            var service = new InventoryTransferCommandService(company, new PurchaseDocumentNumberSqlTestOwner.FixedActor(CompanyA, Metadata(run).ActorId),
                new PurchaseDocumentNumberSqlTestOwner.DirectStoreAuthority(), new CardOf(purpose), scope.Store, scope.Store, new CurrentDocument());
            return await service.DispatchAsync(plan.TransferId, TransferDispatch(), Metadata(run));
        }
    }

    private sealed class CardOf(InventoryTransferDestinationPurposeV1 purpose) : IInventoryTransferDestinationPortV1, IInventoryTransferDestinationPurposePortV1
    {
        public Task<InventoryTransferDestinationStatusV1> CheckAsync(Guid companyId, Guid locationId, string custodianKind, Guid custodianId,
            CancellationToken cancellationToken = default) => Task.FromResult(InventoryTransferDestinationStatusV1.Active);

        public Task<InventoryTransferDestinationPurposeV1?> ReadPurposeAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<InventoryTransferDestinationPurposeV1?>(purpose);
    }

    private sealed class CurrentDocument : IInventoryTransferOutgoingDocumentProofPortV1
    {
        public Task<InventoryTransferOutgoingDocumentProofV1> ReadAsync(InventoryTransferOutgoingDocumentProofQueryV1 query,
            CancellationToken cancellationToken = default) => Task.FromResult(InventoryTransferOutgoingDocumentProofV1.Match(query,
                new(query.CompanyId, query.TransferId, query.DocumentId, query.ExpectedDocumentVersion, query.OrderedTransferLineIds)));
    }

    /// <summary>
    /// kural on real SQL, one order of 10.000 kg: 5.200 kg leave, a second 5.200 kg coil leaves only with the user's statements and
    /// is kept with its number, weight and reason; the whole 10.400 kg is still ours outside. A third coil needs an order revision.
    /// </summary>
    [SqlServerFact]
    public async Task Only_the_real_weight_of_whole_coils_may_exceed_a_subcontract_order_and_it_is_kept_with_its_reason()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddTransferCoilExcesses().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var order = Guid.NewGuid();
        var party = Guid.NewGuid();
        var first = await PlanAsync("SYN-COIL-1", 5200m, "SYN-R1");
        var second = await PlanAsync("SYN-COIL-2", 5200m, "SYN-R2");
        var third = await PlanAsync("SYN-COIL-3", 400m, "SYN-R3");
        var sheet = await PlanAsync("SYN-SHEET", 5200m, null);
        InventorySubcontractOrderMaterialV1[] materials = [Material(first, 5000m), Material(second, 4998m), Material(third, 1m), Material(sheet, 1m)];

        Assert.Equal("InTransit", (await DispatchAsync(first, null)).Transfer.Status);
        Assert.Equal(("UnavoidableCoilDifference", "400", "10000", "5200", "4800", "5200"), await PreviewAsync(second));
        await RefusedAsync(second, null, 422, InventoryTransferSubcontractCodesV1.ExcessStatementRequired);
        var statement = new InventoryWholeCoilExcessV1("400", true, true, " SENTETIK rulo bölünemez ");
        await RefusedAsync(second, statement with { UnavoidableCoilDifference = false }, 422, InventoryTransferSubcontractCodesV1.ExcessStatementRequired);
        await RefusedAsync(second, statement with { ExcessCanBeKeptApart = false }, 422, InventoryTransferSubcontractCodesV1.ExcessStatementRequired);
        await RefusedAsync(second, statement with { Reason = " " }, 422, InventoryTransferSubcontractCodesV1.ExcessStatementRequired);
        await RefusedAsync(second, statement with { ExcessKg = "399" }, 409, InventoryTransferSubcontractCodesV1.ExcessChanged);
        Assert.Equal(("OrderRevisionRequired", "400", "10000", "5200", "4800", "5200"), await PreviewAsync(sheet));
        await RefusedAsync(sheet, statement, 422, InventoryTransferSubcontractCodesV1.ExcessNotAllowed);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferCoilExcesses"));

        Assert.Equal("InTransit", (await DispatchAsync(second, statement)).Transfer.Status);

        Assert.Equal(("OrderRevisionRequired", "800", "10000", "10400", "0", "400"), await PreviewAsync(third));
        await RefusedAsync(third, statement with { ExcessKg = "800" }, 422, InventoryTransferSubcontractCodesV1.ExcessNotAllowed);
        await using (var context = run.Context(CompanyA))
        {
            var kept = Assert.Single(await context.TransferCoilExcesses.AsNoTracking().ToListAsync());
            Assert.Equal((second.TransferId, second.Lines[0].LabelId, order, "SYN-R2", 5200m, 10000m, 5200m, 5200m, 400m, "SENTETIK rulo bölünemez"),
                (kept.TransferId, kept.LabelId, kept.SubcontractOrderId, kept.CoilNumber, kept.CoilKg, kept.OrderedKg, kept.PreviouslySentKg,
                    kept.SendingKg, kept.ExcessKg, kept.Reason));
        }

        // Purchasing reads the same coil inside its own transaction; another company reads nothing.
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await using var ours = await SubcontractCoilExcessReader.EnlistAsync(connection, transaction, CompanyA);
            var excess = await ours.ReadAsync(CompanyA, order);
            Assert.Equal((SubcontractCoilExcessOutcomeV1.Found, order), (excess.Outcome, excess.ServiceOrderId));
            var coil = Assert.Single(excess.Excesses);
            Assert.Equal((second.TransferId, second.Lines[0].LabelId, "5200", "400", 1L), (coil.TransferId, coil.LabelId, coil.SentKg, coil.ExcessKg, coil.RecordVersion));
            Assert.Equal(SubcontractCoilExcessOutcomeV1.None, (await ours.ReadAsync(CompanyA, Guid.NewGuid())).Outcome);
            Assert.Equal(SubcontractCoilExcessOutcomeV1.Unavailable, (await ours.ReadAsync(CompanyB, order)).Outcome);
            await using var theirs = await SubcontractCoilExcessReader.EnlistAsync(connection, transaction, CompanyB);
            Assert.Equal(SubcontractCoilExcessOutcomeV1.None, (await theirs.ReadAsync(CompanyB, order)).Outcome);
        }

        // Nothing was written off: both coils are on the way at their real weight and still ours.
        Assert.Equal(10400m, await run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.TransferBuckets WHERE OwnerKind = 1 AND OwnerId = @id", ("@id", CompanyA)));
        Assert.Equal(52718, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.TransferCoilExcesses SET ExcessKg = 300"))).Number);

        InventorySubcontractOrderMaterialV1 Material(PlanInventoryTransferV1 plan, decimal kilograms) => new(plan.Lines[0].LabelId, Product, kilograms);

        async Task<PlanInventoryTransferV1> PlanAsync(string code, decimal kilograms, string? coil)
        {
            var source = await SeedFreePhysicalSourceAsync(run, CompanyA, code, kilograms);
            if (coil is not null)
                await run.ExecuteAsync("UPDATE inventory.Labels SET CoilNumber = @coil WHERE Id = @id", ("@coil", coil), ("@id", source.LabelId));
            var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1),
                Kilograms.Of(kilograms).ToString()) with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = party };
            await using var scope = run.Store(CompanyA);
            await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
            return plan;
        }

        async Task<InventoryTransferResultV1> DispatchAsync(PlanInventoryTransferV1 plan, InventoryWholeCoilExcessV1? excess)
        {
            await using var scope = run.Store(CompanyA);
            var dispatch = TransferDispatch() with { SubcontractOrderId = order, WholeCoilExcess = excess };
            return await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch),
                InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized, outside: new(InventoryTransferDestinationPurposeV1.Subcontractor, materials));
        }

        async Task RefusedAsync(PlanInventoryTransferV1 plan, InventoryWholeCoilExcessV1? excess, int status, string code)
        {
            var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => DispatchAsync(plan, excess));
            Assert.Equal((status, code), (refused.Status, refused.Code));
        }

        async Task<(string, string, string, string, string, string)> PreviewAsync(PlanInventoryTransferV1 plan)
        {
            await using var scope = run.Store(CompanyA);
            var view = (await scope.Store.ReadSubcontractShipmentAsync(plan.TransferId, order, materials))!;
            var product = Assert.Single(view.Products);
            Assert.Equal(view.ExcessKg, product.ExcessKg);
            return (view.Outcome, view.ExcessKg, product.OrderedKg, product.PreviouslySentKg, product.RemainingKg, product.SendingKg);
        }
    }

    /// <summary>One order of 5.000 kg, two 5.000 kg shipments at once: one leaves. A cancelled dispatch gives its kilograms back.</summary>
    [SqlServerFact]
    public async Task Two_shipments_of_one_order_at_once_do_not_both_use_its_remaining_kilograms()
    {
        await using var run = await Run.StartAsync();
        var order = Guid.NewGuid();
        var one = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-RACE-1", 5000m);
        var two = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-RACE-2", 5000m);
        InventorySubcontractOrderMaterialV1[] materials = [new(one.LabelId, one.ProductId, 5000m), new(two.LabelId, two.ProductId, 0m)];
        var plans = new List<PlanInventoryTransferV1>();
        foreach (var source in new[] { one, two })
        {
            var plan = TransferPlan(source, await run.LocationOfAsync(CompanyA), await TransferLocationAsync(run, CompanyA, offset: 1), "5000")
                with { DestinationCustodianKind = "Counterparty", DestinationCustodianId = Guid.NewGuid() };
            await using var scope = run.Store(CompanyA);
            await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
            plans.Add(plan);
        }

        var outcomes = await Task.WhenAll(plans.Select(async plan =>
        {
            await using var scope = run.Store(CompanyA);
            var dispatch = TransferDispatch() with { SubcontractOrderId = order };
            try
            {
                return (await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off,
                    Metadata(run), Authorized, outside: new(InventoryTransferDestinationPurposeV1.Subcontractor, materials))).Transfer.Status;
            }
            catch (InventoryTransferException exception)
            {
                return exception.Code;
            }
        }));

        // The loser may also stop at the lock; whatever stopped it, one shipment left and the order is not exceeded.
        Assert.Single(outcomes, outcome => outcome == "InTransit");
        Assert.Contains(outcomes, outcome => outcome is InventoryTransferSubcontractCodesV1.ExcessNotAllowed or InventoryTransferCodesV1.ConcurrentChange);
        Assert.Equal(5000m, await run.ScalarAsync<decimal>("SELECT SUM(ActualKg) FROM inventory.TransferDispatchLines"));
        var left = plans[Array.IndexOf(outcomes, "InTransit")];
        await run.ExecuteAsync("""
            INSERT inventory.TransferDispatchCancellations (CompanyId, TransferId, MovementId, CancelledAtUtc, Reason, PayloadHash, RecordedAtUtc, RecordedBy, CorrelationId)
            SELECT CompanyId, TransferId, MovementId, SYSDATETIMEOFFSET(), 'SENTETIK', REPLICATE('a', 64), SYSDATETIMEOFFSET(), 'SENTETIK', 'SENTETIK'
            FROM inventory.TransferDispatches WHERE TransferId = @id
            """, ("@id", left.TransferId));
        await using (var scope = run.Store(CompanyA))
        {
            var view = (await scope.Store.ReadSubcontractShipmentAsync(plans.Single(plan => plan != left).TransferId, order, materials))!;
            Assert.Equal(("WithinOrder", "0", "0"), (view.Outcome, view.ExcessKg, view.Products[0].PreviouslySentKg));
        }
    }
}
