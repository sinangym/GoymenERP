using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// H-8 / YOL-D143 (Sinan, Issue #1189 7873662869) over SYNTHETIC owners: the order's "açık kalan" and "hazır" per line are the
/// Sevkiyat raporu's own figures — the API-41 remainder (the same lines and unmeasured lines the shipment report answers) and the
/// allocation owner's active physical allocations in their own units (Unreadable for an order the owner refuses or whose unit
/// Settings does not know, Unavailable for a missing, failing, malformed or foreign answer, an empty list for a line without
/// allocation). Under the draft read, fenced, read-only. S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @
/// 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." SENTETIK.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static (Guid LineId, int LineNo, string RemainingState, string? Remaining, string? Reason, string ReadyState, string? Ready)
        LineStatus(SalesDraftLineShipmentStatusV1 line) =>
        (line.LineId, line.LineNo, line.RemainingState, line.Remaining, line.UnmeasuredReason, line.ReadyState, ReadyText(line.Ready));

    /// <summary>A line's "hazır" list as one comparable text: "code quantity xcount" per unit, in the answered order; null stays null.</summary>
    private static string? ReadyText(IReadOnlyList<SalesDraftLineReadyQuantityV1>? ready) =>
        ready is null ? null : string.Join(" | ", ready.Select(quantity => $"{quantity.UnitCode} {quantity.Quantity} x{quantity.Count}"));

    /// <summary>A SYNTHETIC per-unit allocation owner (Inventory's V3 role): answers what the case gives it, records the orders asked.</summary>
    private sealed class FakeReadyAllocations(Func<Guid, SalesOrderAllocationReadAnswerV3> answer) : ISalesOrderAllocationReadPortV3
    {
        public List<Guid> Asked { get; } = [];

        public Task<SalesOrderAllocationReadAnswerV3> ReadOrderAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Asked.Add(orderId);
            return Task.FromResult(answer(orderId));
        }
    }

    /// <summary>A SYNTHETIC unit catalogue that knows nothing, or fails.</summary>
    private sealed class FakeUnitIdentities(bool fail) : ISettingsUnitIdentityCatalogV1
    {
        public Task<UnitIdentityV1?> ReadAsync(Guid unitId, CancellationToken cancellationToken = default) =>
            fail ? throw new SettingsPrerequisiteException("settings_profile_invalid") : Task.FromResult<UnitIdentityV1?>(null);

        public Task<IReadOnlyList<UnitIdentityV1>> ListAsync(CancellationToken cancellationToken = default) =>
            fail ? throw new SettingsPrerequisiteException("settings_profile_invalid") : Task.FromResult<IReadOnlyList<UnitIdentityV1>>([]);
    }

    [Fact]
    public async Task Shipment_status_answers_the_shipment_reports_remainders_and_the_active_allocations_per_unit_per_line_and_writes_nothing()
    {
        var world = new World();
        var accepted = await AcceptedTwoLineAsync(world);
        var (first, second) = (accepted.Lines[0].LineId, accepted.Lines[1].LineId);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        // Line 2 shipped 1 of 2.25 kg (open 1.25); line 1 nothing (open 1.25). Line 1 holds two allocations of 3.5 kg, one of 12
        // pieces and one of 7.25 metres — three units, each in its own unit, never converted or summed; line 2 none.
        world.Deliveries = new FakeDeliveries(order => new(Company, order, order == accepted.Draft.Id ? [new(second, KgUnit, 1m, 0m)] : []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());
        var allocations = new FakeReadyAllocations(order => new(Company, order,
        [
            new(first, SettingsUnitIdentitiesV1.Metre, 1, 7.25m), new(first, SettingsUnitIdentitiesV1.Piece, 1, 12m),
            new(first, SettingsUnitIdentitiesV1.Kilogram, 2, 3.50m),
        ]));
        world.ReadyAllocations = allocations;
        var (attempts, envelopes, transitions) = (world.Store.Attempts, world.Store.Envelopes.Count, world.Store.Transitions.Count);
        var report = await ShipmentReport(world);
        world.Authority.Measured.Clear();

        var status = await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id);

        Assert.Equal(accepted.Draft.Version, status.DraftVersion);
        Assert.Equal(
            [
                (first, 1, "Measured", "1.25", null, "Allocated", "kg 3.5 x2 | adet 12 x1 | m 7.25 x1"),
                (second, 2, "Measured", "1.25", null, "None", ""),
            ],
            status.Lines.Select(LineStatus));
        Assert.Equal([KgUnit, KgUnit], status.Lines.Select(line => line.OrderUnitId));
        Assert.Equal([SettingsUnitIdentitiesV1.Kilogram, SettingsUnitIdentitiesV1.Piece, SettingsUnitIdentitiesV1.Metre],
            status.Lines[0].Ready!.Select(quantity => quantity.UnitId));
        // The same remainders as the shipment report's lines of this order (one computation).
        var reported = report.Groups.SelectMany(group => group.Lines).Where(line => line.OrderId == accepted.Draft.Id)
            .ToDictionary(line => line.LineId, line => line.RemainingQuantity);
        Assert.Equal(reported.OrderBy(entry => entry.Key).Select(entry => (entry.Key, (string?)entry.Value)),
            status.Lines.OrderBy(line => line.LineId).Select(line => (line.LineId, line.Remaining)));
        // The allocation owner is asked once for this order; the draft read is measured before, after the draft and after each owner.
        Assert.Equal([accepted.Draft.Id], allocations.Asked);
        Assert.All(world.Authority.Measured, permission => Assert.Equal(ReadPermission, permission));
        Assert.True(world.Authority.Measured.Count >= 4);
        // Read-only: nothing is written anywhere in Sales.
        Assert.Equal((attempts, envelopes, transitions), (world.Store.Attempts, world.Store.Envelopes.Count, world.Store.Transitions.Count));
        Assert.Empty(world.Store.Refusals);

        // A short-shipped line whose tolerance cannot be read is unmeasured exactly as in the report (no number, never zero).
        world.SalesPolicies = null;
        var unmeasuredReport = await ShipmentReport(world);
        var unmeasured = await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id);
        Assert.Equal((second, "Unmeasured", (string?)null, "TolerancePolicyUnavailable"),
            (unmeasured.Lines[1].LineId, unmeasured.Lines[1].RemainingState, unmeasured.Lines[1].Remaining, unmeasured.Lines[1].UnmeasuredReason));
        Assert.Equal([(second, SalesOpenOrderUnmeasuredReasonView.TolerancePolicyUnavailable)],
            unmeasuredReport.Groups.SelectMany(group => group.Unmeasured).Select(line => (line.LineId, line.Reason)));
        Assert.Equal(("Measured", "1.25"), (unmeasured.Lines[0].RemainingState, unmeasured.Lines[0].Remaining));

        // Shipped in full: API-41 leaves the line out of the report — nothing open, "0" (not unmeasured, not missing).
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());
        world.Deliveries = new FakeDeliveries(order => new(Company, order, [new(second, KgUnit, 2.25m, 0m)]));
        var full = await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id);
        Assert.Equal(("Measured", "0"), (full.Lines[1].RemainingState, full.Lines[1].Remaining));
        Assert.DoesNotContain((await ShipmentReport(world)).Groups.SelectMany(group => group.Lines), line => line.LineId == second);
    }

    [Fact]
    public async Task Shipment_status_shows_an_order_the_owner_refuses_or_with_an_unknown_unit_as_unreadable_and_a_failing_or_foreign_owner_as_unavailable_never_zero()
    {
        var world = new World();
        var accepted = await AcceptedTwoLineAsync(world);
        var first = accepted.Lines[0].LineId;
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());

        async Task<IReadOnlyList<(string State, string? Ready, string? Remaining)>> ReadyAsync() =>
            [.. (await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id)).Lines
                .Select(line => (line.ReadyState, ReadyText(line.Ready), line.Remaining))];

        // The owner refuses the order (an allocation it cannot state per line and unit): every line is Unreadable; the remainder stands.
        world.ReadyAllocations = new FakeReadyAllocations(_ => throw new InvalidOperationException("SENTETIK unstated allocation"));
        Assert.Equal([("Unreadable", null, "1.25"), ("Unreadable", null, "2.25")], await ReadyAsync());

        // A unit Settings does not know: never a guessed code — Unreadable.
        world.ReadyAllocations = new FakeReadyAllocations(order => new(Company, order, [new(first, Guid.NewGuid(), 1, 1m)]));
        Assert.Equal([("Unreadable", null, "1.25"), ("Unreadable", null, "2.25")], await ReadyAsync());
        world.UnitIdentities = new FakeUnitIdentities(fail: false);
        world.ReadyAllocations = new FakeReadyAllocations(order => new(Company, order, [new(first, SettingsUnitIdentitiesV1.Piece, 1, 1m)]));
        Assert.Equal([("Unreadable", null, "1.25"), ("Unreadable", null, "2.25")], await ReadyAsync());

        // No owner or no unit catalogue composed, a failing catalogue, an owner outage, another company's or another order's answer,
        // a malformed line: Unavailable.
        var pieces = new FakeReadyAllocations(order => new(Company, order, [new(first, SettingsUnitIdentitiesV1.Piece, 1, 1m)]));
        var unavailable = new (string Case, ISalesOrderAllocationReadPortV3? Owner, ISettingsUnitIdentityCatalogV1? Units)[]
        {
            ("missing owner", null, null),
            ("missing units", pieces, null),
            ("failing units", pieces, new FakeUnitIdentities(fail: true)),
            ("outage", new FakeReadyAllocations(_ => throw new TimeoutException("SENTETIK outage")), null),
            ("foreign company", new FakeReadyAllocations(order => new(OtherRiskCompany, order, [new(first, SettingsUnitIdentitiesV1.Kilogram, 1, 1m)])), null),
            ("other order", new FakeReadyAllocations(_ => new(Company, Guid.NewGuid(), [new(first, SettingsUnitIdentitiesV1.Kilogram, 1, 1m)])), null),
            ("zero count", new FakeReadyAllocations(order => new(Company, order, [new(first, SettingsUnitIdentitiesV1.Kilogram, 0, 0m)])), null),
            ("no unit", new FakeReadyAllocations(order => new(Company, order, [new(first, Guid.Empty, 1, 1m)])), null),
            ("twice", new FakeReadyAllocations(order => new(Company, order,
                [new(first, SettingsUnitIdentitiesV1.Metre, 1, 1m), new(first, SettingsUnitIdentitiesV1.Metre, 1, 2m)])), null),
            ("null lines", new FakeReadyAllocations(order => new(Company, order, null!)), null),
        };
        foreach (var (name, owner, units) in unavailable)
        {
            world.ReadyAllocations = owner;
            world.UnitIdentities = units ?? (name == "missing units" ? null : new GoymenERP.Modules.Settings.Application.ApprovedSettingsUnitIdentityCatalog());
            (string, string?, string?)[] expected = [("Unavailable", null, "1.25"), ("Unavailable", null, "2.25")];
            Assert.True(expected.SequenceEqual(await ReadyAsync()), name);
        }

        // An empty answer is a real "nothing allocated": an empty list on every line.
        world.UnitIdentities = new GoymenERP.Modules.Settings.Application.ApprovedSettingsUnitIdentityCatalog();
        world.ReadyAllocations = new FakeReadyAllocations(order => new(Company, order, []));
        Assert.Equal([("None", "", "1.25"), ("None", "", "2.25")], await ReadyAsync());
    }

    [Fact]
    public async Task Shipment_status_of_an_order_outside_the_open_order_report_has_no_remainder_and_asks_no_delivery_owner()
    {
        var world = new World();
        var created = (await world.Service().CreateDraftAsync(Request(lines: 2), Metadata("k-1"))).Detail;
        var deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.Deliveries = deliveries;
        world.ReadyAllocations = new FakeReadyAllocations(order => new(Company, order, []));

        var status = await world.Service().GetDraftShipmentStatusAsync(created.Draft.Id);

        Assert.Equal([("NotOpen", (string?)null, (string?)null), ("NotOpen", null, null)],
            status.Lines.Select(line => (line.RemainingState, line.Remaining, line.UnmeasuredReason)));
        Assert.Equal(["None", "None"], status.Lines.Select(line => line.ReadyState));
        Assert.Empty(deliveries.Asked);
    }

    [Fact]
    public async Task Shipment_status_is_404_for_an_unknown_or_other_companys_order_403_without_the_draft_read_and_fenced_on_the_company_and_the_read()
    {
        var world = new World();
        var accepted = await AcceptedAsync(world);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());
        var allocations = new FakeReadyAllocations(order => new(Company, order, []));
        world.ReadyAllocations = allocations;

        // Another company's order is null under the tenant filter, exactly like an unknown one: 404, no owner asked.
        Assert.Equal((404, "not_found"), Status(await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(Guid.NewGuid()))));
        Assert.Equal(404, (await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(Guid.Empty))).Status);
        Assert.Empty(allocations.Asked);

        // Without the draft read: 403 before anything is read.
        world.Authority.Denied.Add(ReadPermission);
        Assert.Equal((403, "forbidden"), Status(await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id))));
        Assert.Empty(allocations.Asked);
        world.Authority.Denied.Clear();

        // The server company changes while the allocation owner answers: the fence after it refuses — no figure is released.
        var switching = new SwitchingCompany(Company);
        world.CompanyOverride = switching;
        world.ReadyAllocations = new FakeReadyAllocations(order =>
        {
            switching.CompanyId = OtherRiskCompany;
            return new(Company, order, []);
        });
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id))).Status);

        // The draft read is lost while the owner answers an unreadable order: 403, never "Okunamadı" under a lost read.
        world.CompanyOverride = null;
        world.ReadyAllocations = new FakeReadyAllocations(_ =>
        {
            world.Authority.Denied.Add(ReadPermission);
            throw new InvalidOperationException("SENTETIK unstated allocation");
        });
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id))).Status);
    }

    [Fact]
    public async Task Shipment_status_ready_rules_are_the_ones_the_shipment_report_uses()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var units = new GoymenERP.Modules.Settings.Application.ApprovedSettingsUnitIdentityCatalog();
        var held = SalesOrderReadyAllocationV1.Validate(new(Company, order,
            [new(line, SettingsUnitIdentitiesV1.Piece, 1, 12m), new(line, SettingsUnitIdentitiesV1.Kilogram, 3, 10.125m)]), Company, order);
        var lines = await SalesOrderReadyAllocationV1.NameAsync(held!, units, CancellationToken.None);
        var (state, ready) = SalesOrderReadyAllocationV1.Line(lines, line);
        // Kilograms first, then the other units by code; each in its own unit, exact text, never summed or converted.
        Assert.Equal("Allocated", state);
        Assert.Equal([new SalesOrderReadyQuantityV1(SettingsUnitIdentitiesV1.Kilogram, "kg", true, "10.125", 3),
            new SalesOrderReadyQuantityV1(SettingsUnitIdentitiesV1.Piece, "adet", false, "12", 1)], ready!);
        Assert.Equal(("None", 0), (SalesOrderReadyAllocationV1.Line(lines, Guid.NewGuid()).State, SalesOrderReadyAllocationV1.Line(lines, Guid.NewGuid()).Ready!.Count));
        Assert.Equal(("Unreadable", (IReadOnlyList<SalesOrderReadyQuantityV1>?)null), SalesOrderReadyAllocationV1.Line(null, line));
        Assert.Null(await SalesOrderReadyAllocationV1.NameAsync([new(line, Guid.NewGuid(), 1, 1m)], units, CancellationToken.None));
        Assert.Null(SalesOrderReadyAllocationV1.Validate(new(Company, order, [new(line, SettingsUnitIdentitiesV1.Kilogram, 1, 0m)]), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Validate(new(Company, order, [new(Guid.Empty, SettingsUnitIdentitiesV1.Kilogram, 1, 1m)]), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Validate(new(Company, order, [new(line, Guid.Empty, 1, 1m)]), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Validate(new(OtherRiskCompany, order, []), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Validate(null, Company, order));
    }
}
