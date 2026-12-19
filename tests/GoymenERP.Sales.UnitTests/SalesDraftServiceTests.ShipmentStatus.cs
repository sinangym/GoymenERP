using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// H-8 / YOL-D143 (Sinan, Issue #1189 7873662869) over SYNTHETIC owners: the order's "açık kalan" and "hazır" per line are the
/// Sevkiyat raporu's own figures — the API-41 remainder (the same lines and unmeasured lines the shipment report answers) and the
/// allocation owner's active kilograms (Unreadable for an order the owner cannot answer in kilograms, Unavailable for a missing,
/// failing, malformed or foreign answer, 0 for a line without allocation). Under the draft read, fenced, read-only. SENTETIK.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static (Guid LineId, int LineNo, string RemainingState, string? Remaining, string? Reason, string ReadyState, string? Kg, int? Count)
        LineStatus(SalesDraftLineShipmentStatusV1 line) =>
        (line.LineId, line.LineNo, line.RemainingState, line.Remaining, line.UnmeasuredReason, line.ReadyState, line.ReadyKg, line.ReadyCount);

    [Fact]
    public async Task Shipment_status_answers_the_shipment_reports_remainders_and_the_active_allocation_kilograms_per_line_and_writes_nothing()
    {
        var world = new World();
        var accepted = await AcceptedTwoLineAsync(world);
        var (first, second) = (accepted.Lines[0].LineId, accepted.Lines[1].LineId);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        // Line 2 shipped 1 of 2.25 kg (open 1.25); line 1 nothing (open 1.25). Line 1 holds two allocations of 3.5 kg; line 2 none.
        world.Deliveries = new FakeDeliveries(order => new(Company, order, order == accepted.Draft.Id ? [new(second, KgUnit, 1m, 0m)] : []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());
        var allocations = new FakeAllocations(order => new(Company, order, [new(first, 2, 3.5m)]));
        world.Allocations = allocations;
        var (attempts, envelopes, transitions) = (world.Store.Attempts, world.Store.Envelopes.Count, world.Store.Transitions.Count);
        var report = await ShipmentReport(world);
        world.Authority.Measured.Clear();

        var status = await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id);

        Assert.Equal(accepted.Draft.Version, status.DraftVersion);
        Assert.Equal(
            [
                (first, 1, "Measured", "1.25", null, "Allocated", "3.5", 2),
                (second, 2, "Measured", "1.25", null, "None", "0", 0),
            ],
            status.Lines.Select(LineStatus));
        Assert.Equal([KgUnit, KgUnit], status.Lines.Select(line => line.OrderUnitId));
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
    public async Task Shipment_status_shows_an_order_the_owner_cannot_answer_in_kilograms_as_unreadable_and_a_failing_or_foreign_owner_as_unavailable_never_zero()
    {
        var world = new World();
        var accepted = await AcceptedTwoLineAsync(world);
        var first = accepted.Lines[0].LineId;
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());

        async Task<IReadOnlyList<(string State, string? Kg, int? Count, string? Remaining)>> ReadyAsync() =>
            [.. (await world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id)).Lines
                .Select(line => (line.ReadyState, line.ReadyKg, line.ReadyCount, line.Remaining))];

        // An active base-unit allocation: the owner refuses in kilograms — every line of the order is Unreadable; the remainder stands.
        world.Allocations = new FakeAllocations(_ => throw new InvalidOperationException("SENTETIK base-unit allocation"));
        Assert.Equal([("Unreadable", null, null, "1.25"), ("Unreadable", null, null, "2.25")], await ReadyAsync());

        // No owner composed, an owner outage, another company's or another order's answer, a malformed line: Unavailable.
        var unavailable = new (string Case, ISalesOrderAllocationReadPortV1? Owner)[]
        {
            ("missing", null),
            ("outage", new FakeAllocations(_ => throw new TimeoutException("SENTETIK outage"))),
            ("foreign company", new FakeAllocations(order => new(OtherRiskCompany, order, [new(first, 1, 1m)]))),
            ("other order", new FakeAllocations(_ => new(Company, Guid.NewGuid(), [new(first, 1, 1m)]))),
            ("zero count", new FakeAllocations(order => new(Company, order, [new(first, 0, 0m)]))),
            ("twice", new FakeAllocations(order => new(Company, order, [new(first, 1, 1m), new(first, 1, 2m)]))),
            ("null lines", new FakeAllocations(order => new(Company, order, null!))),
        };
        foreach (var (name, owner) in unavailable)
        {
            world.Allocations = owner;
            (string, string?, int?, string?)[] expected = [("Unavailable", null, null, "1.25"), ("Unavailable", null, null, "2.25")];
            Assert.True(expected.SequenceEqual(await ReadyAsync()), name);
        }

        // An empty answer is a real "nothing allocated": 0 kg, 0 allocations on every line.
        world.Allocations = new FakeAllocations(order => new(Company, order, []));
        Assert.Equal([("None", "0", 0, "1.25"), ("None", "0", 0, "2.25")], await ReadyAsync());
    }

    [Fact]
    public async Task Shipment_status_of_an_order_outside_the_open_order_report_has_no_remainder_and_asks_no_delivery_owner()
    {
        var world = new World();
        var created = (await world.Service().CreateDraftAsync(Request(lines: 2), Metadata("k-1"))).Detail;
        var deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.Deliveries = deliveries;
        world.Allocations = new FakeAllocations(order => new(Company, order, []));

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
        var allocations = new FakeAllocations(order => new(Company, order, []));
        world.Allocations = allocations;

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
        world.Allocations = new FakeAllocations(order =>
        {
            switching.CompanyId = OtherRiskCompany;
            return new(Company, order, []);
        });
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id))).Status);

        // The draft read is lost while the owner answers an unreadable order: 403, never "Okunamadı" under a lost read.
        world.CompanyOverride = null;
        world.Allocations = new FakeAllocations(_ =>
        {
            world.Authority.Denied.Add(ReadPermission);
            throw new InvalidOperationException("SENTETIK base-unit allocation");
        });
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().GetDraftShipmentStatusAsync(accepted.Draft.Id))).Status);
    }

    [Fact]
    public void Shipment_status_ready_rules_are_the_ones_the_shipment_report_uses()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var lines = SalesOrderReadyAllocationV1.Lines(new(Company, order, [new(line, 3, 10.125m)]), Company, order);
        Assert.Equal(("Allocated", "10.125", 3), SalesOrderReadyAllocationV1.Line(lines, line));
        Assert.Equal(("None", "0", 0), SalesOrderReadyAllocationV1.Line(lines, Guid.NewGuid()));
        Assert.Equal(("Unreadable", (string?)null, (int?)null), SalesOrderReadyAllocationV1.Line(null, line));
        Assert.Null(SalesOrderReadyAllocationV1.Lines(new(Company, order, [new(line, 1, 0m)]), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Lines(new(Company, order, [new(Guid.Empty, 1, 1m)]), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Lines(new(OtherRiskCompany, order, []), Company, order));
        Assert.Null(SalesOrderReadyAllocationV1.Lines(null, Company, order));
    }
}
