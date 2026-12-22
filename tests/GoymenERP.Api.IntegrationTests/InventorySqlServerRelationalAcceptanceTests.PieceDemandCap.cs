using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KLN-D119 / KIM-D128 / KLN-D65 on real SQL: an order line in pieces is served from labels that count kilograms AND pieces (100
/// pieces / 1.250 kg) and its cap is compared in pieces, without any weight conversion. SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_piece_order_line_is_allocated_from_counted_labels_up_to_its_open_pieces_and_not_one_piece_more()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedPieceSourceAsync(run, "SYN-PCAP-FIRST", 1250m, 100);
        var second = await SeedPieceSourceAsync(run, "SYN-PCAP-SECOND", 1250m, 100);
        var kilogramOnly = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-PCAP-KG", 1250m);

        // One label: 41 of 40 is refused without effect, exactly 40 fits.
        var (whole, wholeDemand) = PieceLine(first, "40");
        await RefusedAsync(run, wholeDemand, whole(first, "512.5", 41), 409, InventoryAllocationCodesV1.ExceedsDemandOpenQuantity);
        Assert.Equal(40, (await CreatedAsync(run, wholeDemand, whole(first, "500", 40))).RemainingPieces);

        // Two labels of one line: 25 + 16 is refused, 25 + 15 fits.
        var (split, splitDemand) = PieceLine(first, "40");
        await CreatedAsync(run, splitDemand, split(await CurrentAsync(run, first), "312.5", 25));
        await RefusedAsync(run, splitDemand, split(second, "200", 16), 409, InventoryAllocationCodesV1.ExceedsDemandOpenQuantity);
        await CreatedAsync(run, splitDemand, split(second, "187.5", 15));

        // A label that counts no pieces cannot be compared with the ordered pieces: the refusal stays (KLN-D66 (3)).
        var (plain, plainDemand) = PieceLine(kilogramOnly, "40");
        await RefusedAsync(run, plainDemand, plain(kilogramOnly, "500", null), 422, InventoryAllocationCodesV1.UnitConversionUnavailable);
    }

    [SqlServerFact]
    public async Task A_piece_order_line_counts_future_pieces_and_a_resize_or_move_replaces_only_its_own_pieces()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedPieceSourceAsync(run, "SYN-PCAP-CHANGE", 1250m, 100);
        var second = await SeedPieceSourceAsync(run, "SYN-PCAP-TARGET", 1250m, 100);
        var (line, demand) = PieceLine(first, "40");
        var create = line(first, "312.5", 25);
        var future = FutureSupplyIds.New() with
        {
            Unit = SettingsUnitIdentitiesV1.Piece, Product = first.ProductId, DemandOrder = create.SalesOrderId,
            DemandLine = create.SalesOrderLineId,
        };
        await run.ExecuteAsync(InsertFutureSupplyLine, future.Line(CompanyA, snapshot: 100m, active: 10m));
        await run.ExecuteAsync(InsertFutureSupplyAllocation,
            future.Allocation(CompanyA, Guid.NewGuid(), allocated: 10m, remaining: 10m, status: 1));
        await CreatedAsync(run, demand, create);

        // 10 future + 31 asked = 41 of 40, although the kilograms do not grow; 10 + 30 fits.
        ChangePhysicalSalesAllocationV1 Change(PhysicalSource target, string version, string kilograms, int pieces, Guid? moved) => new(
            version, create.SalesOrderId, create.SalesOrderLineId, create.ProductId, create.ProductVersion, target.LabelId,
            target.LabelVersion.ToString(), kilograms, "SENTETIK adet değişikliği", moved, pieces);

        var over = Change(await CurrentAsync(run, first), "1", "312.5", 31, null);
        await using (var scope = run.Store(CompanyA))
        {
            var refused = await Assert.ThrowsAsync<InventoryAllocationException>(() =>
                CappedPhysical(scope, demand).ChangeAsync(create.AllocationId, over, AllocationMetadata(run)));
            Assert.Equal((409, InventoryAllocationCodesV1.ExceedsDemandOpenQuantity), (refused.Status, refused.Code));
        }

        await using (var scope = run.Store(CompanyA))
        {
            var resized = await CappedPhysical(scope, demand).ChangeAsync(create.AllocationId,
                Change(await CurrentAsync(run, first), "1", "375", 30, null), AllocationMetadata(run));
            Assert.Equal(30, resized.Change.Allocation.RemainingPieces);
        }

        var moved = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            // Moving 30 pieces with more kilograms replaces the source's 30: the line still holds 40.
            await CappedPhysical(scope, demand).ChangeAsync(create.AllocationId,
                Change(await CurrentAsync(run, second), "2", "380", 30, moved), AllocationMetadata(run));
        }

        Assert.Equal(30, await run.ScalarAsync<int>(
            "SELECT SUM(RemainingPieces) FROM inventory.Allocations WHERE DemandLineId = @line AND Status = 1",
            ("@line", create.SalesOrderLineId)));
    }

    [SqlServerFact]
    public async Task Two_concurrent_piece_allocations_of_one_order_line_never_hold_more_than_its_open_pieces_together()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedPieceSourceAsync(run, "SYN-PCAP-RACE-1", 1250m, 100);
        var second = await SeedPieceSourceAsync(run, "SYN-PCAP-RACE-2", 1250m, 100);
        var orderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var demand = new FixedDemandSource(new InventoryFutureDemandLineV1(orderId, lineId, first.ProductId, "7",
            SettingsUnitIdentitiesV1.Piece, "40"), holdFirstRead: true);
        CreatePhysicalSalesAllocationV1 Request(PhysicalSource label) => AllocationRequest(label, "312.5") with
        {
            SalesOrderId = orderId, SalesOrderLineId = lineId, PieceCount = 25,
        };

        await using var winnerScope = run.Store(CompanyA);
        var winner = CappedPhysical(winnerScope, demand).CreateAsync(Request(first), AllocationMetadata(run));
        await demand.FirstReadEntered.WaitAsync(GateTimeout);
        await using var loserScope = run.Store(CompanyA);
        var loser = CappedPhysical(loserScope, demand).CreateAsync(Request(second), AllocationMetadata(run));
        await Task.Delay(LockWaitObservation);
        Assert.False(loser.IsCompleted);
        demand.ReleaseFirstRead();

        await winner;
        var refused = await Assert.ThrowsAsync<InventoryAllocationException>(() => loser);
        Assert.Equal((409, InventoryAllocationCodesV1.ExceedsDemandOpenQuantity), (refused.Status, refused.Code));
        Assert.Equal(25, await run.ScalarAsync<int>(
            "SELECT SUM(RemainingPieces) FROM inventory.Allocations WHERE DemandLineId = @line AND Status = 1", ("@line", lineId)));
    }

    /// <summary>A new open Sales line ordered in pieces, and the create requests that serve it.</summary>
    private static (Func<PhysicalSource, string, int?, CreatePhysicalSalesAllocationV1> Request, FixedDemandSource Demand) PieceLine(
        PhysicalSource product, string openPieces)
    {
        var orderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        return ((label, kilograms, pieces) => AllocationRequest(label, kilograms) with
            {
                SalesOrderId = orderId, SalesOrderLineId = lineId, PieceCount = pieces,
            },
            new FixedDemandSource(new InventoryFutureDemandLineV1(orderId, lineId, product.ProductId, "7",
                SettingsUnitIdentitiesV1.Piece, openPieces)));
    }

    private static async Task<InventoryPhysicalAllocationViewV1> CreatedAsync(Run run, FixedDemandSource demand,
        CreatePhysicalSalesAllocationV1 request)
    {
        await using var scope = run.Store(CompanyA);
        return (await CappedPhysical(scope, demand).CreateAsync(request, AllocationMetadata(run))).Allocation;
    }

    private static async Task RefusedAsync(Run run, FixedDemandSource demand, CreatePhysicalSalesAllocationV1 request, int status,
        string code)
    {
        await using var scope = run.Store(CompanyA);
        var refused = await Assert.ThrowsAsync<InventoryAllocationException>(() =>
            CappedPhysical(scope, demand).CreateAsync(request, AllocationMetadata(run)));
        Assert.Equal((status, code), (refused.Status, refused.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id",
            ("@id", request.AllocationId)));
    }

    /// <summary>The same label at its current version (an allocation moves it).</summary>
    private static async Task<PhysicalSource> CurrentAsync(Run run, PhysicalSource label) => label with
    {
        LabelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", label.LabelId)),
    };
}
