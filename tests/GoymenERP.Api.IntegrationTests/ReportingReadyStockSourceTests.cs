using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Reporting.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK. YOL-D144: the host adapter of the "Hazır stok" report over Inventory's own read.</summary>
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
    private static readonly Guid CustomerLabel = Guid.Parse("56000000-0000-4000-8000-000000000103");
    private static readonly Guid Customer = Guid.Parse("56000000-0000-4000-8000-000000000801");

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
        // AG-038: the owner and its mark are passed on; an own row has no Counterparty name.
        Assert.Equal(("Company", Company, "Own", (string?)null, (string?)null), (label.OwnerKind, label.OwnerId, label.Ownership, label.OwnerCode, label.OwnerName));
        Assert.Equal(("Company", Company, "Own"), (metre.OwnerKind, metre.OwnerId, metre.Ownership));
        Assert.Equal(new ReportingReadyStockTotalsV1("0", "0", "0", "0", 0, 0, 0, 0, 0, 0), answer.ThirdPartyTotals);
        Assert.Empty(answer.ThirdPartyBaseUnitTotals);
    }

    [Fact]
    public async Task A_customer_owner_is_named_by_counterparty_and_without_its_read_keeps_kind_and_id_only_never_a_guess()
    {
        // AG-038: Counterparty's authorized display read names the customer (asked once, for the Counterparty owners only).
        var parties = new FakeParties(new(CounterpartyPartyDisplayBatchReadOutcomeV1.Found,
            [new CounterpartyPartyDisplayV1(Customer, "SYN-C-001", "SENTETIK Müşteri A.Ş.", null)]));
        var named = await Source(new FakeOwner(WithCustomer()), parties: parties).ReadAsync(Company);
        Assert.Equal(ReportingSourceOutcomeV1.Found, named.Outcome);
        Assert.Equal(new[] { Customer }, Assert.Single(parties.Asked).PartyIds.ToArray());
        Assert.Equal((Company, "synthetic-reader"), (parties.Asked[0].CompanyId, parties.Asked[0].ActorId));
        Assert.Equal(("Counterparty", Customer, "ThirdParty", "SYN-C-001", "SENTETIK Müşteri A.Ş."), (named.Labels[0].OwnerKind, named.Labels[0].OwnerId,
            named.Labels[0].Ownership, named.Labels[0].OwnerCode, named.Labels[0].OwnerName));
        Assert.Equal(("Own", (string?)null), (named.Labels[1].Ownership, named.Labels[1].OwnerName));
        Assert.Equal((new ReportingReadyStockTotalsV1("1000", "0", "0", "1000", 0, 0, 0, 0, 0, 0), new ReportingReadyStockTotalsV1("400", "0", "0", "400", 0, 0, 0, 0, 0, 0)),
            (named.Totals, named.ThirdPartyTotals));

        // No party read for this actor, a party Counterparty does not present, or no display read at all: kind and id only.
        foreach (var unnamed in new[]
        {
            await Source(new FakeOwner(WithCustomer()), parties: new FakeParties(new(CounterpartyPartyDisplayBatchReadOutcomeV1.Denied, []))).ReadAsync(Company),
            await Source(new FakeOwner(WithCustomer()), parties: new FakeParties(new(CounterpartyPartyDisplayBatchReadOutcomeV1.Found, []))).ReadAsync(Company),
            await Source(new FakeOwner(WithCustomer())).ReadAsync(Company),
        })
        {
            Assert.Equal(ReportingSourceOutcomeV1.Found, unnamed.Outcome);
            Assert.Equal(("Counterparty", Customer, "ThirdParty", (string?)null, (string?)null), (unnamed.Labels[0].OwnerKind, unnamed.Labels[0].OwnerId,
                unnamed.Labels[0].Ownership, unnamed.Labels[0].OwnerCode, unnamed.Labels[0].OwnerName));
        }

        // A failing read or a name for a party not asked is never a list; a context change during the read is denied.
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeOwner(WithCustomer()),
            parties: new FakeParties(new(CounterpartyPartyDisplayBatchReadOutcomeV1.Unavailable, []))).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, (await Source(new FakeOwner(WithCustomer()), parties: new FakeParties(new(
            CounterpartyPartyDisplayBatchReadOutcomeV1.Found, [new CounterpartyPartyDisplayV1(Other, "X", "Y", null)]))).ReadAsync(Company)).Outcome);
        var context = Context();
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeOwner(WithCustomer()), context, new FakeParties(new(
            CounterpartyPartyDisplayBatchReadOutcomeV1.Found, [])) { During = () => context.CompanyId = Other }).ReadAsync(Company)).Outcome);

        // URT-D22: a sales order allocation on customer goods is passed on (the report centre marks the row) and logged once, with
        // ids only — never a closed report for everyone.
        var broken = WithCustomer();
        broken = broken with
        {
            Labels = [broken.Labels[0] with { Allocations = [new InventoryReadyStockAllocationV1(Allocation, "50", null,
                InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine)] }, broken.Labels[1]],
        };
        var log = new ListLogger();
        var passed = await new ReportingInventoryReadyStockSourceV1(new ServiceCollection().AddSingleton<IInventoryReadyStockReportReadPortV1>(
            new FakeOwner(broken)).BuildServiceProvider(), Context(), new User(), log).ReadAsync(Company);
        Assert.Equal(ReportingSourceOutcomeV1.Found, passed.Outcome);
        Assert.Equal(InventoryAllocationDemandKindsV1.SalesOrderLine, Assert.Single(passed.Labels[0].Allocations).DemandKind);
        var warning = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("URT-D22", warning.Message, StringComparison.Ordinal);
        Assert.Contains(CustomerLabel.ToString("D"), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-reader", warning.Message, StringComparison.Ordinal);

        // An owner answer without the third-party cards is not a whole answer.
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable,
            (await Source(new FakeOwner(WithCustomer() with { ThirdPartyTotals = null })).ReadAsync(Company)).Outcome);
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
            InventoryReadyStockReportOutcomeV1.Unavailable, Company, [], null, [], [], null, []))).ReadAsync(Company)).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeOwner(new InventoryReadyStockReportV1(
            InventoryReadyStockReportOutcomeV1.Denied, Company, [], null, [], [], null, []))).ReadAsync(Company)).Outcome);
        var tooMany = await Source(new FakeOwner(new InventoryReadyStockReportV1(InventoryReadyStockReportOutcomeV1.TooManyLabels, Company, [], null, [], [], null, [])))
            .ReadAsync(Company);
        Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (tooMany.Outcome, tooMany.TooManyLabels, tooMany.Labels.Count));
        var unwired = new ReportingInventoryReadyStockSourceV1(new ServiceCollection().BuildServiceProvider(), Context(), new User());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company)).Outcome);
    }

    private static InventoryStockPositionV1 Position(Guid company) => new(company, Label, "3", "SYN-RS-001", Product, null, null,
        new InventoryLotV1(Guid.Parse("56000000-0000-4000-8000-000000000701"), "HEAT-1", null), null, null, "Clear", "Company", company,
        "Company", company, Location, "12.125", "10.125", "2", "4.5", "5.625");

    private static InventoryReadyStockReportV1 Found(InventoryStockPositionV1 position) => new(InventoryReadyStockReportOutcomeV1.Found, Company,
        [new InventoryReadyStockLabelV1(position, InventoryReadyStockPieceStatesV1.Tracked, 10, 2, 3, 5,
            [new InventoryReadyStockAllocationV1(Allocation, "4.5", 3, InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine)],
            InventoryReadyStockOwnershipsV1.Own)],
        new InventoryReadyStockTotalsV1("12.125", "2", "4.5", "5.625", 1, 0, 10, 2, 3, 5),
        [new InventoryReadyStockBaseUnitLabelV1(Company, BaseLabel, "2", "SYN-RS-M-1", Product, Location, Metre, "m", "15", "2.5", "4", "8.5",
            [new InventoryReadyStockBaseUnitAllocationV1(BaseAllocation, "4", InventoryAllocationDemandKindsV1.SalesOrderLine, Order, OrderLine)],
            "Company", Company, InventoryReadyStockOwnershipsV1.Own)],
        [new InventoryReadyStockBaseUnitTotalsV1(Metre, "m", 1, "15", "2.5", "4", "8.5")],
        new InventoryReadyStockTotalsV1("0", "0", "0", "0", 0, 0, 0, 0, 0, 0), []);

    /// <summary>AG-038: our 1,000 kg and a customer's 400 kg (Counterparty owner), totalled apart by the owner.</summary>
    private static InventoryReadyStockReportV1 WithCustomer()
    {
        var own = Position(Company) with { PhysicalKg = "1000", FreePhysicalKg = "1000", BlockedPhysicalKg = "0", ActiveAllocationKg = "0", AvailableKg = "1000" };
        var customer = own with { LabelId = CustomerLabel, LabelCode = "SYN-RS-CUS", OwnerKind = "Counterparty", OwnerId = Customer, PhysicalKg = "400",
            FreePhysicalKg = "400", AvailableKg = "400" };
        return new(InventoryReadyStockReportOutcomeV1.Found, Company,
            [new(customer, InventoryReadyStockPieceStatesV1.NotTracked, null, null, null, null, [], InventoryReadyStockOwnershipsV1.ThirdParty),
                new(own, InventoryReadyStockPieceStatesV1.NotTracked, null, null, null, null, [], InventoryReadyStockOwnershipsV1.Own)],
            new InventoryReadyStockTotalsV1("1000", "0", "0", "1000", 0, 0, 0, 0, 0, 0), [], [],
            new InventoryReadyStockTotalsV1("400", "0", "0", "400", 0, 0, 0, 0, 0, 0), []);
    }

    private static MutableContext Context() => new() { CompanyId = Company };

    private static ReportingInventoryReadyStockSourceV1 Source(IInventoryReadyStockReportReadPortV1 owner, MutableContext? context = null,
        ICounterpartyPartyDisplayBatchReadServiceV1? parties = null)
    {
        var services = new ServiceCollection().AddSingleton(owner);
        if (parties is not null) services.AddSingleton(parties);
        return new(services.BuildServiceProvider(), context ?? Context(), new User());
    }

    private sealed class ListLogger : ILogger<ReportingInventoryReadyStockSourceV1>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "synthetic-reader";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class FakeParties(CounterpartyPartyDisplayBatchReadAnswerV1 answer) : ICounterpartyPartyDisplayBatchReadServiceV1
    {
        public List<CounterpartyPartyDisplayBatchReadRequestV1> Asked { get; } = [];
        public Action? During { get; init; }

        public Task<CounterpartyPartyDisplayBatchReadAnswerV1> ReadAuthorizedAsync(CounterpartyPartyDisplayBatchReadRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            During?.Invoke();
            return Task.FromResult(answer);
        }
    }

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
