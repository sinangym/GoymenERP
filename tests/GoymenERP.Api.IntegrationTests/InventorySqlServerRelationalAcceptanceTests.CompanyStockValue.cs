using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1b against a REAL SQL Server: stock enters, moves and leaves through the real Inventory store (receipt with its
/// synthetic purchase cost proof, a transfer to a subcontractor's custody: plan, dispatch, acceptance, issue), and the
/// current company stock value is read back: on hand from the pools, in transit and held elsewhere from the dispatch cost
/// stamp. Every label, party, price and quantity is SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private static readonly DateTimeOffset StockValueCompanyBAt = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Company_stock_value_is_on_hand_pool_value_plus_held_elsewhere_and_in_transit_at_their_dispatch_cost()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var label = await CostedLabelAsync(run, location, 100m, 15m, 2m);
        var locationB = await run.LocationOfAsync(CompanyB);
        await StockValueReceiptBAsync(run, locationB, 40m, 9.5m, 1m);

        var answer = await StockValueAsync(run, CompanyA);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Found, CompanyA, "current"),
            (answer.Outcome, answer.CompanyId, answer.ValuationBasis));
        Assert.NotNull(answer.ReadAtUtc);
        var lira = Assert.Single(answer.Valuations, valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((SettingsCurrencyIdentitiesV1.TurkishLira, InventoryCompanyStockValuationStatusV1.Value, (decimal?)1500m),
            (lira.CurrencyId, lira.Status, lira.Amount));
        Assert.Equal([1500m, 0m, 0m], lira.Components.Select(component => component.Amount!.Value));
        var dollar = Assert.Single(answer.Valuations, valuation => !valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, (decimal?)200m), (dollar.Status, dollar.Amount));

        // 10 kg more at the same cost leave for a subcontractor's custody: dispatched, they are "in transit" at the cost the
        // dispatch stamped (10 × 15), the source keeps 1500.
        var sent = await CostedLabelAsync(run, location, 10m, 15m, 2m);
        var subcontractor = Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5ab1");
        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), location, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Counterparty", subcontractor, At.AddMinutes(30),
            [new(Guid.NewGuid(), sent.Id, await CostOutputVersionAsync(run, sent.Id), "10")]);
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        // URT-D17: goods leave for a subcontractor only with the order the service checked (SENTETIK).
        var dispatch = TransferDispatch() with { SubcontractOrderId = Guid.NewGuid() };
        await using (var scope = run.Store(CompanyA)) await scope.Store.DispatchAsync(plan.TransferId, dispatch,
            EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized,
            outside: new(InventoryTransferDestinationPurposeV1.Subcontractor, [new(sent.Id, sent.ProductId, 10m)]));
        var transit = (await StockValueAsync(run, CompanyA)).Valuations;
        Assert.Equal((1650m, 1500m, 0m, 150m), Parts(transit.Single(valuation => valuation.IsCompanyBaseCurrency)));
        Assert.Equal((220m, 200m, 0m, 20m), Parts(transit.Single(valuation => !valuation.IsCompanyBaseCurrency)));

        // Accepted into the subcontractor's custody they are "held elsewhere" at the same recorded dispatch cost.
        var accept = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, At.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptLineAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        Assert.Equal((1650m, 1500m, 150m, 0m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // A real issue of 40 kg keeps the recorded average: 60 × 15.
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                Out(Position(CompanyA, location, label, BlockState.Free), 40m)), Metadata(run));
        }

        Assert.Equal((1050m, 900m, 150m, 0m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // Company B sees only its own receipt.
        Assert.Equal(380m, (await StockValueAsync(run, CompanyB)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency).Amount);

        // Stock received without a cost proof is on hand without a known pool: the base valuation is unavailable, never 900.
        var uncosted = NewLabel(CompanyA, $"SYN-UNCOSTED-{Guid.NewGuid():N}");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(uncosted, Metadata(run));
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
                In(Position(CompanyA, location, uncosted, BlockState.Free), 5m)), Metadata(run));
        }

        var unavailable = (await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Unavailable, (decimal?)null, (Guid?)location, (Guid?)Product),
            (unavailable.Status, unavailable.Amount, unavailable.UnavailableLocationId, unavailable.UnavailableProductId));
        Assert.Contains(unavailable.UnavailableCode!, InventoryCompanyStockValueUnavailableCodesV1.All);

        // Without the company-wide cost-disclosure grant nothing is read.
        var denied = await StockValueAsync(run, CompanyA, grant: false);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Denied, 0), (denied.Outcome, denied.Valuations.Count));
    }

    [SqlServerFact]
    public async Task Company_stock_value_follows_partial_acceptance_and_transit_loss_and_ignores_another_company_s_transfers()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var target = await TransferLocationAsync(run, CompanyA, 1);
        await CostedLabelAsync(run, location, 100m, 15m, 2m);

        // Company B: one transfer in transit and one accepted into a subcontractor's custody; A's value never moves.
        var locationB = await run.LocationOfAsync(CompanyB);
        var targetB = await TransferLocationAsync(run, CompanyB, 1);
        var transitB = await StockValueReceiptBAsync(run, locationB, 3m, 9.5m, 1m);
        var heldB = await StockValueReceiptBAsync(run, locationB, 4m, 9.5m, 1m);
        await StockValueTransferBAsync(run, locationB, targetB, transitB, "3", "Company", CompanyB, accept: false);
        await StockValueTransferBAsync(run, locationB, targetB, heldB, "4", "Counterparty",
            Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5ab2"), accept: true);
        var b = (await StockValueAsync(run, CompanyB)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((66.5m, 0m, 38m, 28.5m), Parts(b));
        Assert.Equal((1500m, 1500m, 0m, 0m), Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // A: two labels (6 kg + 4 kg at 15) leave in one transfer; the first is accepted, the second stays in transit.
        var first = await CostedLabelAsync(run, location, 6m, 15m, 2m);
        var second = await CostedLabelAsync(run, location, 4m, 15m, 2m);
        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), location, "Company", CompanyA, target, "Company", CompanyA,
            At.AddMinutes(30),
            [
                new(Guid.NewGuid(), first.Id, await CostOutputVersionAsync(run, first.Id), "6"),
                new(Guid.NewGuid(), second.Id, await CostOutputVersionAsync(run, second.Id), "4"),
            ]);
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        var dispatch = TransferDispatch();
        await using (var scope = run.Store(CompanyA)) await scope.Store.DispatchAsync(plan.TransferId, dispatch,
            EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        Assert.Equal((1650m, 1500m, 0m, 150m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        var accept = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, At.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptLineAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        Assert.Equal((int)InventoryTransferStatus.PartiallyAccepted,
            await run.ScalarAsync<int>("SELECT Status FROM inventory.Transfers WHERE Id = @id", ("@id", plan.TransferId)));
        // The accepted 6 kg are on hand at the target (own custody, 6 × 15 = 90); the 4 kg are still in transit (60).
        Assert.Equal((1650m, 1590m, 0m, 60m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // The pending 4 kg are written off as an approved transit loss: they leave the value, nothing stays in transit.
        await LossRequestAsync(run, plan.TransferId, plan.Lines[1].LineId,
            new RequestInventoryTransferLossV1(await StockValueTransferVersionAsync(run, plan.TransferId), At.AddHours(3),
                LossRenewalExplanation), Metadata(run));
        await LossDecisionAsync(run, plan.TransferId, plan.Lines[1].LineId,
            new DecideInventoryTransferLossV1(await StockValueTransferVersionAsync(run, plan.TransferId),
                InventoryTransferDecisionKindV1.Approve, At.AddHours(4), LossRenewalReason), LossChecker(run));
        Assert.NotEqual((int)InventoryTransferStatus.PartiallyAccepted,
            await run.ScalarAsync<int>("SELECT Status FROM inventory.Transfers WHERE Id = @id", ("@id", plan.TransferId)));
        Assert.Equal((1590m, 1590m, 0m, 0m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));
        Assert.Equal(b.Amount, (await StockValueAsync(run, CompanyB)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency).Amount);
    }

    [SqlServerFact]
    public async Task Company_stock_value_read_repeats_once_and_refuses_a_figure_when_a_movement_commits_during_it()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        await CostedLabelAsync(run, location, 10m, 15m, 2m);

        // The mark moves with a movement and with a transfer state change, and with nothing else read here.
        StockStateMark Mark()
        {
            using var context = run.Context(CompanyA);
            return StockStateMark.ReadAsync(context, CompanyA, CancellationToken.None).GetAwaiter().GetResult();
        }

        var start = Mark();
        Assert.Equal(start, Mark());
        await CostedLabelAsync(run, location, 1m, 15m, 2m);
        var afterReceipt = Mark();
        Assert.NotEqual(start, afterReceipt);
        Assert.Equal(start.Movements + 1, afterReceipt.Movements);

        // One receipt commits on another connection while the first attempt reads: the read repeats and answers the new state.
        var once = new StockValueCommitDuringRead(() => CostedLabelAsync(run, location, 2m, 15m, 2m), commits: 1);
        var repeated = await StockValueAsync(run, CompanyA, interceptor: once);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Found, 1, (decimal?)195m),
            (repeated.Outcome, once.Committed, repeated.Valuations.Single(valuation => valuation.IsCompanyBaseCurrency).Amount));

        // A commit during both attempts: no figure, never a total mixed from two moments.
        var twice = new StockValueCommitDuringRead(() => CostedLabelAsync(run, location, 2m, 15m, 2m), commits: 2);
        var changed = await StockValueAsync(run, CompanyA, interceptor: twice);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.ConcurrentChange, 2, 0), (changed.Outcome, twice.Committed,
            changed.Valuations.Count));
        Assert.Equal(CompanyA, changed.CompanyId);
    }

    /// <summary>
    /// Q-19 inceleme: a base-currency kilogram pool written BEFORE the approved opening cost of its position is superseded
    /// by it and is not counted (the opening ledger row is the value, once); the first costed movement after the decision
    /// writes the pool again, which then governs. The stale pool is a SENTETIK row with a different cost (99 TL/kg) so a
    /// read that counts it as well (or instead) cannot answer the opening value.
    /// </summary>
    [SqlServerFact]
    public async Task Company_stock_value_skips_a_pool_older_than_the_approved_opening_cost_until_a_costed_movement_writes_it()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var label = NewLabel(CompanyA, $"SYN-OPENING-POOL-{Guid.NewGuid():N}");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(label, Metadata(run));
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
                In(Position(CompanyA, location, label, BlockState.Free), 100m)), Metadata(run));
        }

        var opening = new SubmitInventoryOpeningCostV1(Guid.NewGuid(), location, Product, "12.5", "SENTETIK acilis");
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.SubmitOpeningCostAsync(opening, Metadata(run), OpeningCostFence);
            await scope.Store.DecideOpeningCostAsync(opening.OpeningCostId,
                new DecideInventoryOpeningCostV1(InventoryOpeningCostDecisionKindV1.Approve, "SENTETIK onay"),
                Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") }, OpeningCostFence);
        }

        var decidedAt = await run.ScalarAsync<DateTimeOffset>(
            "SELECT DecidedAtUtc FROM inventory.OpeningCostDecisions WHERE CompanyId = @c AND OpeningCostId = @id",
            ("@c", CompanyA), ("@id", opening.OpeningCostId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CompanyId = @c",
            ("@c", CompanyA)));
        await using (var context = run.Context(CompanyA))
        {
            context.ExactCostPools.Add(new ExactCostPoolRow
            {
                CompanyId = CompanyA, LocationId = location, ProductId = Product,
                CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, Status = (int)AverageCostStatus.Known,
                QuantityRatioJson = System.Text.Json.JsonSerializer.Serialize(InventoryExactCostRatioV1.From(ExactCostRatio.Of(100m)),
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
                AverageCostPerKg = 99m, Version = 1, UpdatedAtUtc = decidedAt.AddHours(-1),
            });
            await context.SaveChangesAsync();
        }

        // (a) The pool is older than the approved opening cost: the value is the ledger's 100 × 12,5 = 1250, the pool's
        // 100 × 99 is not counted, alone or added to it.
        var superseded = (await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, 1250m, 1250m, 0m, 0m),
            (superseded.Status, Parts(superseded).Total, Parts(superseded).OnHand, Parts(superseded).HeldElsewhere,
                Parts(superseded).InTransit));

        // (b) The first costed movement (an issue of 40 kg at the opening cost) writes the pool again, newer than the decision:
        // the pool is the source and the value follows it, 60 × 12,5 = 750.
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                Out(Position(CompanyA, location, label, BlockState.Free), 40m)), Metadata(run));
        }

        await using (var context = run.Context(CompanyA))
        {
            var pool = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                context.ExactCostPools.Where(row => row.CompanyId == CompanyA && row.LocationId == location
                    && row.ProductId == Product && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira));
            Assert.True(pool.UpdatedAtUtc >= decidedAt, $"{pool.UpdatedAtUtc:O} < {decidedAt:O}");
            Assert.Equal(((int)AverageCostStatus.Known, (decimal?)12.5m), (pool.Status, pool.AverageCostPerKg));
            Assert.Equal(60m, System.Text.Json.JsonSerializer.Deserialize<InventoryExactCostRatioV1>(pool.QuantityRatioJson!,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Value().TryToDecimal(out var kg) ? kg : -1m);
        }

        var followed = (await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, (750m, 750m, 0m, 0m)), (followed.Status, Parts(followed)));
    }

    private static (decimal? Total, decimal? OnHand, decimal? HeldElsewhere, decimal? InTransit) Parts(
        InventoryCompanyStockValuationV1 valuation) =>
        (valuation.Amount, valuation.Part(InventoryCompanyStockValuePartV1.OnHand).Amount,
            valuation.Part(InventoryCompanyStockValuePartV1.HeldElsewhere).Amount,
            valuation.Part(InventoryCompanyStockValuePartV1.InTransit).Amount);

    private static async Task<GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel> StockValueReceiptBAsync(Run run,
        Guid location, decimal quantity, decimal tl, decimal usd)
    {
        var company = CompanyB;
        var label = NewLabel(company, $"SYN-VALUE-{Guid.NewGuid():N}");
        await using var owner = run.Store(company);
        await owner.Labels.SaveLabelAsync(label, Metadata(run));
        var acceptance = Guid.NewGuid();
        // Company B's approved kilogram profile starts later than company A's (the exact-lineage suite's date).
        var movement = new StockMovement(Guid.NewGuid(), company, StockMovementKind.Receipt, StockValueCompanyBAt,
            new StockSourceReference(InventoryGoodsReceiptContractV1.SourceKind, acceptance),
            [In(Position(company, location, label, BlockState.Free), quantity)]);
        owner.Store.UseReceiptCost(movement.Id, new(company, acceptance, Guid.NewGuid(), Guid.NewGuid(), null, null, tl, usd,
            new(InventoryIssueCostCurrencyStatusV1.FunctionalCurrency, null, null, null, "SENTETIK-entry-v1", null),
            "SENTETIK-cost-v1", "{}", null, null));
        await owner.Store.RecordMovementAsync(movement, Metadata(run));
        return label;
    }

    /// <summary>
    /// Company B's own transfer of one whole label: plan and dispatch, and (accept) its acceptance through B's own finalized
    /// incoming document into the destination custody, after B's approved kilogram profile starts.
    /// </summary>
    private static async Task StockValueTransferBAsync(Run run, Guid source, Guid target,
        GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel label, string kilograms, string custodianKind, Guid custodian,
        bool accept)
    {
        string version;
        await using (var context = run.Context(CompanyB))
        {
            version = (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(context.Labels.Where(row => row.Id == label.Id).Select(row => row.Version)))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), source, "Company", CompanyB, target, custodianKind, custodian,
            StockValueCompanyBAt.AddMinutes(30), [new(Guid.NewGuid(), label.Id, version, kilograms)]);
        await using (var scope = run.Store(CompanyB)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        var dispatch = new DispatchInventoryTransferV1("1", StockValueCompanyBAt.AddHours(1), Guid.NewGuid(), "1")
        {
            SubcontractOrderId = custodianKind == "Counterparty" ? Guid.NewGuid() : null,
        };
        await using (var scope = run.Store(CompanyB)) await scope.Store.DispatchAsync(plan.TransferId, dispatch,
            new InventoryTransferOutgoingDocumentOwnerSnapshotV1(CompanyB, plan.TransferId, dispatch.OutgoingDocumentId, 1,
                [.. plan.Lines.Select(line => line.LineId)]),
            InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized,
            outside: custodianKind == "Counterparty"
                ? new(InventoryTransferDestinationPurposeV1.Subcontractor, [new(label.Id, label.ProductId,
                    decimal.Parse(kilograms, System.Globalization.CultureInfo.InvariantCulture))])
                : null);
        if (!accept)
        {
            return;
        }

        var lineId = plan.Lines[0].LineId;
        var receivedAt = StockValueCompanyBAt.AddHours(2);
        InventoryTransferReceiptDocumentResultV1 effective;
        string transferVersion;
        await using (var docs = ReceiptDocumentScope(run, CompanyB))
        {
            var transfer = await docs.Transfers.ReadAsync(plan.TransferId) ?? throw new InvalidOperationException("SENTETIK transfer missing");
            transferVersion = transfer.Version;
            var input = new CreateInventoryTransferReceiptDocumentV1(Guid.NewGuid(), plan.TransferId, transfer.Version, receivedAt,
                [new(Guid.NewGuid(), lineId, transfer.Lines.Single(line => line.LineId == lineId).ActualShippedKg!, null)]);
            var created = await docs.Owner.CreateAsync(input, ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
            effective = await docs.Owner.FinalizeAsync(input.DocumentId, new(created.Document.Version, transfer.Version,
                "SENTETIK kontrol edildi"), ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
        }

        var request = new AcceptInventoryTransferLineV1(transferVersion, receivedAt,
            new(InventoryTransferReceiptDocumentV1.Kind, effective.Document.DocumentId,
                Assert.Single(effective.Document.Lines).DocumentLineId), effective.Document.Version);
        await using (var scope = run.Store(CompanyB))
            await scope.Store.AcceptLineAsync(plan.TransferId, lineId, request, Metadata(run), Authorized);
    }

    private static async Task<string> StockValueTransferVersionAsync(Run run, Guid transferId)
    {
        await using var scope = run.Store(CompanyA);
        return (await scope.Transfers.ReadAsync(transferId) ?? throw new InvalidOperationException("SENTETIK transfer missing")).Version;
    }

    /// <summary>
    /// Commits a real movement on another connection the moment the read's balance statement starts, <c>commits</c> times
    /// (once per attempt), so the read's start and end marks differ.
    /// </summary>
    private sealed class StockValueCommitDuringRead(Func<Task> commit, int commits)
        : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public int Committed { get; private set; }

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>>
            ReaderExecutingAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            if (Committed < commits && command.CommandText.Contains("[Balances]", StringComparison.Ordinal))
            {
                Committed++;
                await commit();
            }

            return result;
        }
    }

    private static async Task<InventoryCompanyStockValueAnswerV1> StockValueAsync(Run run, Guid company, bool grant = true,
        Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor = null)
    {
        await using var database = interceptor is null ? run.Context(company) : run.Context(company, interceptor);
        var context = new CompanyContext();
        context.Set(company);
        return await new InventoryCompanyStockValueReadPort(database, context, new FixedCurrentUser(run.Actor, company),
            new StockValueAuthority(grant), TimeProvider.System).ReadCurrentAsync();
    }

    private sealed class StockValueAuthority(bool grant) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(ErpPermissions.InventoryAverageCostRead, permission);
            return Task.FromResult(grant
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-ROLE" }, new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }
}
