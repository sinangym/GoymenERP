using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// YOL-D143 / S-22 (H-8, E-31): the report centre's shipment report read over SYNTHETIC owners. It is API-41's own open-order
/// computation (the same lines, the same unmeasured lines, the same groups) run over the whole company as a company-scoped system
/// read: no Sales permission is measured, the server-resolved company is the only company it reads, and a group too large to
/// measure or any owner failure refuses the whole answer. Nothing is written. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static Task<SalesShipmentReportAnswerV1> ShipmentReport(World world, Guid? company = null) =>
        ((ISalesShipmentReportReadPortV1)world.Service()).ReadAsync(company ?? Company);

    [Fact]
    public async Task Shipment_report_answers_exactly_the_open_order_reports_lines_and_unmeasured_lines_for_the_same_data_and_measures_no_permission()
    {
        var world = new World();
        var accepted = await AcceptedTwoLineAsync(world);
        var (first, second) = (accepted.Lines[0].LineId, accepted.Lines[1].LineId);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        var many = await ManyAcceptedAsync(world, 3);
        // Line 2 of the two-line order shipped 1 of 2.25 kg (open 1.25); the others nothing.
        world.Deliveries = new FakeDeliveries(order => new(Company, order, order == accepted.Draft.Id ? [new(second, KgUnit, 1m, 0m)] : []));
        world.SalesPolicies = new FakeSalesPolicies(Ladder123());
        var (attempts, envelopes, transitions) = (world.Store.Attempts, world.Store.Envelopes.Count, world.Store.Transitions.Count);

        var http = await world.Service().GetOpenOrderReportAsync(new SalesOpenOrderReportQuery(null, null, null, SalesReportApiV1.MaximumPageSize, null));
        world.Authority.Measured.Clear();
        var port = await ShipmentReport(world);

        Assert.Equal((SalesShipmentReportOutcomeV1.Found, Company), (port.Outcome, port.CompanyId));
        Assert.Equal(http.Groups.Count, port.Groups.Count);
        Assert.Equal(4, port.Groups.Count);
        foreach (var (view, group) in http.Groups.Zip(port.Groups))
        {
            Assert.Equal((view.Customer.CompanyAccountId, view.Customer.PartyId, view.ProductId, view.ProductCode, view.ProductName, view.UnitId,
                view.UnitCode), (group.CompanyAccountId, group.PartyId, group.ProductId, group.ProductCode, group.ProductName, group.UnitId,
                group.UnitCode));
            Assert.Equal(view.Lines, group.Lines);
            Assert.Equal(view.Unmeasured, group.Unmeasured);
        }

        var two = Assert.Single(port.Groups, group => group.Lines.Any(line => line.OrderId == accepted.Draft.Id));
        Assert.Equal([(first, "1.25", "0", "1.25"), (second, "2.25", "1", "1.25")],
            two.Lines.Select(line => (line.LineId, line.ApprovedQuantity, line.ShippedQuantity, line.RemainingQuantity)));
        Assert.Equal(many.Select(order => order.Line).Order(), port.Groups.Where(group => group != two)
            .Select(group => Assert.Single(group.Lines).LineId).Order());

        // A system read: no Sales permission measured, nothing written anywhere in Sales.
        Assert.Empty(world.Authority.Measured);
        Assert.Equal((attempts, envelopes, transitions), (world.Store.Attempts, world.Store.Envelopes.Count, world.Store.Transitions.Count));

        // Unmeasured lines are the open-order report's unmeasured lines too (no tolerance readable for a short-shipped line).
        world.SalesPolicies = null;
        var unmeasuredHttp = await world.Service().GetOpenOrderReportAsync(new SalesOpenOrderReportQuery(null, null, null, SalesReportApiV1.MaximumPageSize, null));
        var unmeasuredPort = await ShipmentReport(world);
        var group2 = Assert.Single(unmeasuredPort.Groups, group => group.Unmeasured.Count > 0);
        Assert.Equal([(second, SalesOpenOrderUnmeasuredReasonView.TolerancePolicyUnavailable)], group2.Unmeasured.Select(line => (line.LineId, line.Reason)));
        Assert.Equal(unmeasuredHttp.Groups.SelectMany(view => view.Unmeasured), unmeasuredPort.Groups.SelectMany(group => group.Unmeasured));
        Assert.Equal(unmeasuredHttp.Groups.SelectMany(view => view.Lines), unmeasuredPort.Groups.SelectMany(group => group.Lines));
    }

    [Fact]
    public async Task Shipment_report_reads_only_the_server_resolved_company_and_refuses_a_foreign_or_changing_company()
    {
        var world = new World();
        var accepted = await AcceptedAsync(world);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));

        // Another company asked than the server-resolved one: Denied before any store read.
        var foreign = await ShipmentReport(world, OtherRiskCompany);
        Assert.Equal((SalesShipmentReportOutcomeV1.Denied, 0), (foreign.Outcome, foreign.Groups.Count));
        Assert.Empty(world.Reports.GroupCalls);

        // No resolved company: Denied, nothing read.
        world.CompanyOverride = new CompanyContext();
        Assert.Equal(SalesShipmentReportOutcomeV1.Denied, (await ShipmentReport(world)).Outcome);
        Assert.Empty(world.Reports.GroupCalls);

        // The server company is another one than the store's restored order (the tenant filter broken): the defence check refuses.
        var other = new CompanyContext();
        other.Set(OtherRiskCompany);
        world.CompanyOverride = other;
        var mixed = await ShipmentReport(world, OtherRiskCompany);
        Assert.Equal((SalesShipmentReportOutcomeV1.Unavailable, 0), (mixed.Outcome, mixed.Groups.Count));

        // The server company changes while Logistics answers: the next fence refuses — Denied, never a partial answer.
        var switching = new SwitchingCompany(Company);
        world.CompanyOverride = switching;
        world.Deliveries = new FakeDeliveries(order =>
        {
            switching.CompanyId = OtherRiskCompany;
            return new(Company, order, []);
        });
        var lost = await ShipmentReport(world);
        Assert.Equal((SalesShipmentReportOutcomeV1.Denied, 0), (lost.Outcome, lost.Groups.Count));
    }

    [Fact]
    public async Task Shipment_report_refuses_a_group_too_large_to_measure_and_any_owner_failure_and_never_answers_a_partial_list()
    {
        var world = new World();
        var accepted = await AcceptedAsync(world);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        Assert.Equal(SalesShipmentReportOutcomeV1.Found, (await ShipmentReport(world)).Outcome);

        // A group API-41 answers "too many orders" (never measured): the whole read is refused, never a list without it.
        world.Reports.CountOverride[new SalesOpenOrderGroupKey(Account, Party, Product, KgUnit)] = SalesReportApiV1.MaximumOrdersPerGroup + 1;
        var tooMany = await ShipmentReport(world);
        Assert.Equal((SalesShipmentReportOutcomeV1.TooManyOrders, 0), (tooMany.Outcome, tooMany.Groups.Count));
        world.Reports.CountOverride.Clear();

        // The delivery owner fails or is not composed: Unavailable (never "nothing shipped").
        world.Deliveries = new FakeDeliveries(_ => throw new InvalidOperationException("SENTETIK outage"));
        Assert.Equal(SalesShipmentReportOutcomeV1.Unavailable, (await ShipmentReport(world)).Outcome);
        world.Deliveries = null;
        Assert.Equal(SalesShipmentReportOutcomeV1.Unavailable, (await ShipmentReport(world)).Outcome);

        // The report store is not composed: Unavailable.
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.Reports = null;
        Assert.Equal(SalesShipmentReportOutcomeV1.Unavailable, (await ShipmentReport(world)).Outcome);
    }

    [Fact]
    public async Task Shipment_report_continues_from_the_last_scanned_key_when_an_open_order_page_ends_on_its_work_budget()
    {
        // The open-order report's own budget case: a group of 600 orders (sorted first, nothing of it readable) and the real group
        // counted 600 do not fit one request's 1000 orders, so API-41's first page ends empty with a position. The shipment read
        // continues from that key (a fresh request budget) and answers the real group — never a cut list.
        var world = new World();
        var accepted = await AcceptedAsync(world);
        world.Reports!.Orders.Add((await world.Store.FindDraftAsync(accepted.Draft.Id))!);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        var real = new SalesOpenOrderGroupKey(Account, Party, Product, KgUnit);
        var synthetic = new SalesOpenOrderGroupKey(Guid.Parse("00000000-0000-4000-8000-000000000001"), Party, Product, KgUnit);
        world.Reports.ExtraKeys.Add((synthetic, 600));
        world.Reports.CountOverride[real] = 600;

        var answer = await ShipmentReport(world);

        Assert.Equal(SalesShipmentReportOutcomeV1.Found, answer.Outcome);
        var group = Assert.Single(answer.Groups);
        Assert.Equal((real.CompanyAccountId, accepted.Draft.Id, "1.25"), (group.CompanyAccountId, Assert.Single(group.Lines).OrderId,
            group.Lines[0].RemainingQuantity));
        Assert.Equal([null, synthetic], world.Reports.GroupCalls.Select(call => call.After).Distinct());
    }
}
