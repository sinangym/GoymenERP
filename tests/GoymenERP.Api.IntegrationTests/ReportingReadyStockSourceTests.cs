using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Reporting.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK. YOL-D144 (Sinan, S-18 / E-23): the host adapter of the "Hazır stok" report over Inventory's own read.</summary>
public sealed class ReportingReadyStockSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Label = Guid.Parse("56000000-0000-4000-8000-000000000101");
    private static readonly Guid Product = Guid.Parse("56000000-0000-4000-8000-000000000201");
    private static readonly Guid Location = Guid.Parse("56000000-0000-4000-8000-000000000301");
    private static readonly Guid Allocation = Guid.Parse("56000000-0000-4000-8000-000000000401");
    private static readonly Guid Order = Guid.Parse("56000000-0000-4000-8000-000000000501");
    private static readonly Guid OrderLine = Guid.Parse("56000000-0000-4000-8000-000000000601");
    private static readonly Guid BaseLabel = Guid.Parse("56000000-0000-4000-8000-000000000102");
    private static readonly Guid BaseAllocation = Guid.Parse("56000000-0000-4000-8000-000000000402");
    private static readonly Guid Metre = Guid.Parse("564b68b4-02a8-5e72-af2a-4f5cb9b91702");

    [Fact]
    public async Task The_owner_rows_allocations_and_cards_are_passed_on_unchanged_for_the_context_company()
    {
        var owner = new FakeOwner(Found(Position(Company)));
        var answer = await Source(owner).ReadAsync(Company);

        Assert.Equal(new[] { Company }, owner.Asked.ToArray());
        Assert.Equal((ReportingSourceOutcomeV1.Found, Company, false), (answer.Outcome, answer.CompanyId, answer.TooManyLabels));
        var label = Assert.Single(answer.Labels);
        Assert.Equal((Label, "SYN-RS-001", Product, Location, "12.125", "2", "4.5", "5.625", "Tracked", 10, 2, 3, 5),
            (label.LabelId, label.LabelCode, label.ProductId, label.LocationId, label.PhysicalKg, label.BlockedKg, label.AllocatedKg,
                label.AvailableKg, label.PieceState, label.PhysicalPieces, label.BlockedPieces, label.AllocatedPieces, label.AvailablePieces));
        Assert.Equal(new ReportingReadyStockSourceAllocationV1(Allocation, "4.5", 3, InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine),
            Assert.Single(label.Allocations));
        Assert.Equal(new ReportingReadyStockTotalsV1("12.125", "2", "4.5", "5.625", 1, 0, 10, 2, 3, 5), answer.Totals);
        // The base-unit label in its own unit, its allocation and its unit's cards: passed on unchanged, never converted.
        var metre = Assert.Single(answer.BaseUnitLabels);
        Assert.Equal((BaseLabel, "SYN-RS-M-1", Product, Location, Metre, "m", "15", "2.5", "4", "8.5"), (metre.LabelId, metre.LabelCode, metre.ProductId,
            metre.LocationId, metre.UnitId, metre.UnitCode, metre.Physical, metre.Blocked, metre.Allocated, metre.Available));
        Assert.Equal(new ReportingReadyStockSourceBaseUnitAllocationV1(BaseAllocation, "4", InventoryAllocationDemandKindsV1.SalesOrderLine, Order,
            OrderLine), Assert.Single(metre.Allocations));
        Assert.Equal(new ReportingReadyStockBaseUnitTotalsV1(Metre, "m", 1, "15", "2.5", "4", "8.5"), Assert.Single(answer.BaseUnitTotals));
    }

    [Fact]
    public async Task A_context_change_during_the_owner_read_is_denied_and_another_company_is_never_asked()
    {
        var context = Context();
        var owner = new FakeOwner(Found(Position(Company))) { During = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(owner, context).ReadAsync(Company)).Outcome);
        Assert.Single(owner.Asked);

        var untouched = new FakeOwner(Found(Position(Company)));
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(untouched).ReadAsync(Other)).Outcome);
        Assert.Empty(untouched.Asked);
    }

    [Fact]
    public async Task An_owner_answer_for_another_company_a_failure_or_no_port_is_never_a_list_and_too_many_labels_is_refused()
    {
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeOwner(Found(Position(Company)) with { CompanyId = Other })).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeOwner(Found(Position(Other)))).ReadAsync(Company)).Outcome);
        // A base-unit label of another company is never passed on.
        var foreignBase = Found(Position(Company));
        foreignBase = foreignBase with { BaseUnitLabels = [foreignBase.BaseUnitLabels[0] with { CompanyId = Other }] };
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeOwner(foreignBase)).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeOwner(new InventoryReadyStockReportV1(
            InventoryReadyStockReportOutcomeV1.Unavailable, Company, [], null, [], []))).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeOwner(new InventoryReadyStockReportV1(
            InventoryReadyStockReportOutcomeV1.Denied, Company, [], null, [], []))).ReadAsync(Company)).Outcome);
        var tooMany = await Source(new FakeOwner(new InventoryReadyStockReportV1(InventoryReadyStockReportOutcomeV1.TooManyLabels, Company, [], null, [], [])))
            .ReadAsync(Company);
        Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (tooMany.Outcome, tooMany.TooManyLabels, tooMany.Labels.Count));
        var unwired = new ReportingInventoryReadyStockSourceV1(new ServiceCollection().BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company)).Outcome);
    }

    private static InventoryStockPositionV1 Position(Guid company) => new(company, Label, "3", "SYN-RS-001", Product, null, null,
        new InventoryLotV1(Guid.Parse("56000000-0000-4000-8000-000000000701"), "HEAT-1", null), null, null, "Clear", "Company", company,
        "Company", company, Location, "12.125", "10.125", "2", "4.5", "5.625");

    private static InventoryReadyStockReportV1 Found(InventoryStockPositionV1 position) => new(InventoryReadyStockReportOutcomeV1.Found, Company,
        [new InventoryReadyStockLabelV1(position, InventoryReadyStockPieceStatesV1.Tracked, 10, 2, 3, 5,
            [new InventoryReadyStockAllocationV1(Allocation, "4.5", 3, InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine)])],
        new InventoryReadyStockTotalsV1("12.125", "2", "4.5", "5.625", 1, 0, 10, 2, 3, 5),
        [new InventoryReadyStockBaseUnitLabelV1(Company, BaseLabel, "2", "SYN-RS-M-1", Product, Location, Metre, "m", "15", "2.5", "4", "8.5",
            [new InventoryReadyStockBaseUnitAllocationV1(BaseAllocation, "4", InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine)])],
        [new InventoryReadyStockBaseUnitTotalsV1(Metre, "m", 1, "15", "2.5", "4", "8.5")]);

    private static MutableContext Context() => new() { CompanyId = Company };

    private static ReportingInventoryReadyStockSourceV1 Source(IInventoryReadyStockReportReadPortV1 owner, MutableContext? context = null) =>
        new(new ServiceCollection().AddSingleton(owner).BuildServiceProvider(), context ?? Context());

    private sealed class MutableContext : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; set; }
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    private sealed class FakeOwner(InventoryReadyStockReportV1 answer) : IInventoryReadyStockReportReadPortV1
    {
        public List<Guid> Asked { get; } = [];
        public Action? During { get; init; }

        public Task<InventoryReadyStockReportV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Asked.Add(companyId);
            During?.Invoke();
            return Task.FromResult(answer);
        }
    }
}
