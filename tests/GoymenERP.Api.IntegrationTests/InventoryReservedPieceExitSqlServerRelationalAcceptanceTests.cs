using System.Data.Common;
using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// MRK-181 (KLN-D119): 100 kg / 10 pieces with 60 kg / 8 pieces reserved for a sales order leave 40 kg / 2 pieces. A
/// Manufacturing input issue, with or without its plan allocation, and an approved stock count keep both numbers.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Input_issue_without_an_allocation_keeps_the_pieces_another_demand_reserved() =>
        InputIssueKeepsReservedPiecesAsync(allocated: false);

    [SqlServerFact]
    public Task Input_issue_consuming_its_own_allocation_keeps_the_pieces_another_demand_reserved() =>
        InputIssueKeepsReservedPiecesAsync(allocated: true);

    private static async Task InputIssueKeepsReservedPiecesAsync(bool allocated)
    {
        await using var run = await Run.StartAsync();
        var (parent, reservationId) = await SeedReservedPiecesAsync(run, "SYN-PIECE-ISSUE");
        var order = Guid.NewGuid();
        var plan = Guid.NewGuid();
        Guid? own = null;
        if (allocated)
        {
            own = (await CommitPlanAllocationAsync(run, PlanRequest(plan, CompanyLine(parent.Label.Id, "3", "40")),
                ManufacturingMetadata(run, "piece-plan"))).Allocations.Single().AllocationId;
        }

        InventoryManufacturingInputIssueRequestV1 Issue(string kg, int? pieces, long version) =>
            IssueRequest(order, parent.Label.Id, version.ToString(CultureInfo.InvariantCulture), kg) with
            {
                PieceCount = pieces, AllocationId = own, PlanId = own is null ? null : plan,
            };

        var version = await LabelVersionAsync(run, parent.Label.Id);
        var before = await PieceEffectsAsync(run, parent.Label.Id);
        async Task Refused(InventoryManufacturingInputIssueRequestV1 request, int status, string code)
        {
            await AssertIssueRefusalAsync(run, request, ManufacturingMetadata(run, "piece-refused"), status, code,
                ManufacturingSettings(run));
            Assert.Equal(before, await PieceEffectsAsync(run, parent.Label.Id));
        }

        await Refused(Issue("30", 3, version), 409, InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient);
        await Refused(Issue("41", 1, version), 409, allocated
            ? InventoryManufacturingRealizationCodesV1.AllocationExceeded
            : InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient);
        await Refused(Issue("30", null, version), 400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        await Refused(Issue("30", 11, version), 400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        await Refused(Issue("30", 2, version - 1), 409, InventoryManufacturingRealizationCodesV1.LabelVersionConflict);

        var fits = Issue("30", 2, version);
        var metadata = ManufacturingMetadata(run, "piece-fits");
        Assert.False((await CommitIssueAsync(run, fits, metadata)).IsReplay);
        var after = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((70m, 8, before.Movements + 1), (after.Kg, after.Pieces, after.Movements));
        Assert.True((await CommitIssueAsync(run, fits, metadata with { CorrelationId = "piece-fits-retry" })).IsReplay);
        Assert.Equal(after, await PieceEffectsAsync(run, parent.Label.Id));

        // 10 kg are still unreserved, but no piece is.
        before = after;
        await Refused(Issue("5", 1, version + 1), 409,
            InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient);

        // Released, the eight pieces are free: the same kind of issue passes.
        await ReleaseSalesPiecesAsync(run, reservationId);
        await CommitIssueAsync(run, Issue("5", 1, version + 2), ManufacturingMetadata(run, "piece-released"));
        after = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((65m, 7), (after.Kg, after.Pieces));
    }

    /// <summary>
    /// The label version, not the piece rule, decides this race: when the release commits first, the issue is stale. The piece
    /// rule has its own tests below.
    /// </summary>
    [SqlServerFact]
    public async Task Input_issue_racing_a_release_is_decided_by_the_label_version_it_saw()
    {
        await using var run = await Run.StartAsync();
        var (parent, reservationId) = await SeedReservedPiecesAsync(run, "SYN-PIECE-RACE");
        var version = await LabelVersionAsync(run, parent.Label.Id);
        var request = IssueRequest(Guid.NewGuid(), parent.Label.Id, version.ToString(CultureInfo.InvariantCulture), "30")
            with { PieceCount = 3 };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var issue = Task.Run(async () =>
        {
            await start.Task;
            return await Record.ExceptionAsync(() => CommitIssueAsync(run, request, ManufacturingMetadata(run, "race")));
        });
        var release = Task.Run(async () =>
        {
            await start.Task;
            await ReleaseSalesPiecesAsync(run, reservationId);
        });
        start.SetResult();
        await release;
        var refused = Assert.IsType<InventoryManufacturingRealizationException>(await issue);
        Assert.Equal(409, refused.Status);
        Assert.Contains(refused.Code, new[]
        {
            InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient,
            InventoryManufacturingRealizationCodesV1.LabelVersionConflict,
            InventoryManufacturingRealizationCodesV1.ConcurrentChange,
        });
        var effects = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((100m, 10), (effects.Kg, effects.Pieces));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId = @order",
            ("@order", request.ManufacturingOrderId)));

        await CommitIssueAsync(run, request with
        {
            ExpectedParentLabelVersion = (version + 1).ToString(CultureInfo.InvariantCulture),
        }, ManufacturingMetadata(run, "race-after"));
        effects = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((70m, 7), (effects.Kg, effects.Pieces));
    }

    /// <summary>
    /// Both orders of an issue of 30 kg / 3 pieces and the release of the 8 reserved pieces, forced one after the other. Issue
    /// first: its version is current and 40 kg are free, so only the piece rule refuses it. Release first: the version it saw is
    /// stale, and at the current one the pieces are free.
    /// </summary>
    [SqlServerFact]
    public async Task Input_issue_before_the_release_is_refused_by_the_pieces_and_after_it_by_the_stale_version()
    {
        await using var run = await Run.StartAsync();
        foreach (var issueFirst in new[] { true, false })
        {
            var (parent, reservationId) = await SeedReservedPiecesAsync(run, issueFirst ? "SYN-ORDER-ISSUE" : "SYN-ORDER-RELEASE");
            var version = await LabelVersionAsync(run, parent.Label.Id);
            var request = IssueRequest(Guid.NewGuid(), parent.Label.Id, version.ToString(CultureInfo.InvariantCulture), "30")
                with { PieceCount = 3 };
            if (!issueFirst)
            {
                await ReleaseSalesPiecesAsync(run, reservationId);
            }

            await AssertIssueRefusalAsync(run, request, ManufacturingMetadata(run, $"order-{issueFirst}"), 409, issueFirst
                ? InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient
                : InventoryManufacturingRealizationCodesV1.LabelVersionConflict, ManufacturingSettings(run));
            if (issueFirst)
            {
                await ReleaseSalesPiecesAsync(run, reservationId);
            }

            await CommitIssueAsync(run, request with
            {
                ExpectedParentLabelVersion = (await LabelVersionAsync(run, parent.Label.Id)).ToString(CultureInfo.InvariantCulture),
            }, ManufacturingMetadata(run, $"order-after-{issueFirst}"));
            var effects = await PieceEffectsAsync(run, parent.Label.Id);
            Assert.Equal((70m, 7), (effects.Kg, effects.Pieces));
        }
    }

    /// <summary>
    /// The piece rule under a race: 40 kg / 2 pieces are free and two issues of 10 kg / 2 pieces start together, each asking
    /// again with the current version while its own is stale. The kilograms would allow both; the pieces allow one.
    /// </summary>
    [SqlServerFact]
    public async Task Two_racing_input_issues_take_the_free_pieces_only_once_though_the_kilograms_allow_both()
    {
        await using var run = await Run.StartAsync();
        var (parent, _) = await SeedReservedPiecesAsync(run, "SYN-PIECE-TWO");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> IssueAsync(string key)
        {
            var order = Guid.NewGuid();
            await start.Task;
            for (var attempt = 0; attempt < 20; attempt++)
            {
                var version = (await LabelVersionAsync(run, parent.Label.Id)).ToString(CultureInfo.InvariantCulture);
                try
                {
                    await CommitIssueAsync(run, IssueRequest(order, parent.Label.Id, version, "10") with { PieceCount = 2 },
                        ManufacturingMetadata(run, $"{key}-{attempt}"));
                    return "issued";
                }
                catch (InventoryManufacturingRealizationException exception) when (exception.Code
                    is not (InventoryManufacturingRealizationCodesV1.LabelVersionConflict
                        or InventoryManufacturingRealizationCodesV1.ConcurrentChange))
                {
                    return exception.Code;
                }
                catch (InventoryManufacturingRealizationException)
                {
                    // The other issue committed in between: ask again with the version it left.
                }
            }

            return "undecided";
        }

        var racers = new[] { Task.Run(() => IssueAsync("racer-a")), Task.Run(() => IssueAsync("racer-b")) };
        start.SetResult();
        var results = await Task.WhenAll(racers);

        Assert.Equal([InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient, "issued"],
            results.Order(StringComparer.Ordinal));
        var effects = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((90m, 8), (effects.Kg, effects.Pieces));
    }

    [SqlServerFact]
    public async Task Stock_count_approval_keeps_the_pieces_a_sales_order_reserved()
    {
        await using var run = await Run.StartAsync();
        var (parent, reservationId) = await SeedReservedPiecesAsync(run, "SYN-PIECE-COUNT");
        await ApproveCountOpeningCostAsync(run, parent.Label.ProductId, "12.5");
        var version = await LabelVersionAsync(run, parent.Label.Id);
        var approver = Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") };
        InventoryCommandMetadata Approver() => approver with { IdempotencyKey = Guid.NewGuid().ToString("N") };
        var approve = new DecideInventoryStockCountV1(InventoryStockCountDecisionKindV1.Approve, "Onay");
        var sevenPieces = Count(parent.Label.Id, version, "70") with { CountedPieceCount = 7 };
        var eightPieces = Count(parent.Label.Id, version, "70") with { CountedPieceCount = 8 };
        var before = await PieceEffectsAsync(run, parent.Label.Id);

        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(sevenPieces, Metadata(run), static _ => Task.CompletedTask);
        }

        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(eightPieces, Metadata(run), static _ => Task.CompletedTask);
        }

        await using (var scope = run.Store(CompanyA))
        {
            await AssertCountRefused(scope.Store.DecideStockCountAsync(sevenPieces.CountId, approve, Approver(),
                static _ => Task.CompletedTask), 409, InventoryStockCountCodesV1.AllocationConflict);
        }

        Assert.Equal(before, await PieceEffectsAsync(run, parent.Label.Id));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCountDecisions"));

        var metadata = Approver();
        await using (var scope = run.Store(CompanyA))
        {
            Assert.False((await scope.Store.DecideStockCountAsync(eightPieces.CountId, approve, metadata,
                static _ => Task.CompletedTask)).IsReplay);
        }

        var after = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((70m, 8, before.Movements + 1), (after.Kg, after.Pieces, after.Movements));
        await using (var scope = run.Store(CompanyA))
        {
            Assert.True((await scope.Store.DecideStockCountAsync(eightPieces.CountId, approve, metadata,
                static _ => Task.CompletedTask)).IsReplay);
        }

        Assert.Equal(after, await PieceEffectsAsync(run, parent.Label.Id));

        // The refused count saw an older label: it stays refused after the release, and only a new count passes.
        await ReleaseSalesPiecesAsync(run, reservationId);
        await using (var scope = run.Store(CompanyA))
        {
            await AssertCountRefused(scope.Store.DecideStockCountAsync(sevenPieces.CountId, approve, Approver(),
                static _ => Task.CompletedTask), 409, InventoryStockCountCodesV1.Stale);
        }

        var recount = Count(parent.Label.Id, await LabelVersionAsync(run, parent.Label.Id), "65") with { CountedPieceCount = 7 };
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(recount, Metadata(run), static _ => Task.CompletedTask);
        }

        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.DecideStockCountAsync(recount.CountId, approve, Approver(), static _ => Task.CompletedTask);
        }

        after = await PieceEffectsAsync(run, parent.Label.Id);
        Assert.Equal((65m, 7), (after.Kg, after.Pieces));
    }

    private static async Task<(ManufacturingParentSeed Parent, Guid ReservationId)> SeedReservedPiecesAsync(Run run,
        string code)
    {
        var location = await run.LocationOfAsync(CompanyA);
        var label = NewLabel(CompanyA, code);
        await using (var store = run.Store(CompanyA))
        {
            await store.Labels.SaveLabelAsync(label, Metadata(run));
            await store.Movements.RecordMovementAsync(new StockMovement(Guid.NewGuid(), CompanyA,
                StockMovementKind.Receipt, ManufacturingAt,
                new StockSourceReference("synthetic.piece-parent", Guid.NewGuid()),
                [new StockMovementLine(new StockPosition(CompanyA, new StockOwner(StockPartyKind.Company, CompanyA),
                        new StockCustodian(StockPartyKind.Company, CompanyA), location, label, BlockState.Free),
                    StockDirection.In, Kilograms.Positive(100m), PieceCount.Of(10))]), Metadata(run));
        }

        await using var scope = run.Store(CompanyA);
        var reservation = await scope.Store.CreateAsync(AllocationRequest(
            new PhysicalSource(label.Id, label.ProductId, await LabelVersionAsync(run, label.Id)), "60")
            with { PieceCount = 8 }, Metadata(run));
        return (new(label, location, StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA),
            reservation.Allocation.AllocationId);
    }

    private static async Task ReleaseSalesPiecesAsync(Run run, Guid allocationId)
    {
        await using var scope = run.Store(CompanyA);
        await scope.Store.ReleaseAsync(allocationId, new ReleasePhysicalAllocationV1("1", "Sentetik bırakma"), Metadata(run));
    }

    private static async Task<PieceEffects> PieceEffectsAsync(Run run, Guid labelId) => new(
        await LabelKgAsync(run, labelId),
        await run.ScalarAsync<int>("SELECT COALESCE(SUM(PieceCount), 0) FROM inventory.Balances WHERE LabelId = @id", ("@id", labelId)),
        await LabelVersionAsync(run, labelId),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE CommandName LIKE '%manufacturing%'"),
        await run.ScalarAsync<string>(
            "SELECT COALESCE((SELECT Id, RemainingKg, RemainingPieces, Status, Version FROM inventory.Allocations "
            + "WHERE LabelId = @id ORDER BY Id FOR JSON PATH), N'[]')", ("@id", labelId)));

    private sealed record PieceEffects(decimal Kg, int Pieces, long Version, int Movements, int ManufacturingCommands,
        string Allocations);
}
