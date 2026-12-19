using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SENTETIK. YOL-D143 / S-22 (H-8, E-31): the host adapter of the "Sevkiyat raporu" — Sales' open-order lines joined by order and
/// line with the allocation owner's active kilograms ("hazır") and Counterparty's customer names.
/// </summary>
public sealed class ReportingShipmentSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Party = Guid.Parse("57000000-0000-4000-8000-000000000101");
    private static readonly Guid Account = Guid.Parse("57000000-0000-4000-8000-000000000201");
    private static readonly Guid Product = Guid.Parse("57000000-0000-4000-8000-000000000301");
    private static readonly Guid Unit = Guid.Parse("57000000-0000-4000-8000-000000000401");
    private static readonly Guid OrderA = Guid.Parse("57000000-0000-4000-8000-000000000501");
    private static readonly Guid OrderB = Guid.Parse("57000000-0000-4000-8000-000000000502");
    private static readonly Guid LineA1 = Guid.Parse("57000000-0000-4000-8000-000000000601");
    private static readonly Guid LineA2 = Guid.Parse("57000000-0000-4000-8000-000000000602");
    private static readonly Guid LineB1 = Guid.Parse("57000000-0000-4000-8000-000000000603");
    private static readonly DateOnly Day = new(2026, 12, 1);

    [Fact]
    public async Task Open_lines_are_joined_with_their_active_allocation_kilograms_and_the_customer_name_for_the_context_company()
    {
        var sales = new FakeSales(Found());
        var allocations = new FakeAllocations(order => new(Company, order, order == OrderA ? [new(LineA1, 2, 4.500m)] : []));
        var parties = new FakeParties();
        var answer = await Source(sales, allocations, parties).ReadAsync(Company);

        Assert.Equal((ReportingSourceOutcomeV1.Found, Company, false, 3), (answer.Outcome, answer.CompanyId, answer.TooManyLines, answer.Lines.Count));
        Assert.Equal(new[] { Company }, sales.Asked.ToArray());
        Assert.Equal(new[] { OrderA, OrderB }, allocations.Asked.ToArray());
        Assert.Equal(new[] { (Company, "SENTETIK-user", Party) }, parties.Asked.ToArray());
        // The measured line with stock allocated: Sales' figures unchanged (order unit), the kilograms apart (never converted).
        Assert.Equal(new ReportingShipmentSourceLineV1(OrderA, "SS-1", Day, Day.AddDays(9), Party, Account, "CAR-SYN", "SENTETIK Cari A.Ş.", LineA1, 1,
            Product, "SYN-PRD", "SENTETIK ürün", "adet", "Measured", "40", "10", "30", "0", false, "Allocated", "4.5", 2), answer.Lines[0]);
        // A line of the same order with no active allocation: "0", never empty.
        Assert.Equal(("None", "0", (int?)0), (answer.Lines[1].ReadyState, answer.Lines[1].ReadyKg, answer.Lines[1].ReadyAllocationCount));
        // An unmeasured line: Sales' reason, no quantity and no order date.
        Assert.Equal((LineB1, "TolerancePolicyUnavailable", (string?)null, (DateOnly?)null, "None"), (answer.Lines[2].LineId,
            answer.Lines[2].MeasureState, answer.Lines[2].OrderedQuantity, answer.Lines[2].OrderDate, answer.Lines[2].ReadyState));
    }

    [Fact]
    public async Task An_order_the_allocation_owner_cannot_represent_is_unreadable_for_its_own_lines_only_never_zero()
    {
        var allocations = new FakeAllocations(order => order == OrderA
            ? throw new InvalidOperationException("SENTETIK active base-unit allocation")
            : new(Company, order, [new(LineB1, 1, 1m)]));
        var answer = await Source(new FakeSales(Found()), allocations, new FakeParties()).ReadAsync(Company);

        Assert.Equal(ReportingSourceOutcomeV1.Found, answer.Outcome);
        Assert.Equal(new[] { ("Unreadable", (string?)null, (int?)null), ("Unreadable", null, null), ("Allocated", "1", 1) },
            answer.Lines.Select(line => (line.ReadyState, line.ReadyKg, line.ReadyAllocationCount)).ToArray());
    }

    [Fact]
    public async Task A_context_change_during_any_owner_read_is_denied_and_another_company_is_never_asked()
    {
        var context = Context();
        var sales = new FakeSales(Found()) { During = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(sales, Empty(), new FakeParties(), context).ReadAsync(Company)).Outcome);

        context = Context();
        var parties = new FakeParties { During = () => context.CompanyId = Other };
        var allocations = Empty();
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeSales(Found()), allocations, parties, context).ReadAsync(Company)).Outcome);
        Assert.Empty(allocations.Asked);

        context = Context();
        allocations = new FakeAllocations(order =>
        {
            context.CompanyId = Other;
            return new(Company, order, []);
        });
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeSales(Found()), allocations, new FakeParties(), context).ReadAsync(Company)).Outcome);
        Assert.Single(allocations.Asked);

        var untouched = new FakeSales(Found());
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(untouched, Empty(), new FakeParties()).ReadAsync(Other)).Outcome);
        Assert.Empty(untouched.Asked);
    }

    [Fact]
    public async Task An_owner_answer_for_another_company_or_order_a_failure_or_no_port_is_never_a_list_and_too_many_lines_is_refused()
    {
        async Task<ReportingSourceOutcomeV1> Outcome(SalesShipmentReportAnswerV1 sales, FakeAllocations? allocations = null, FakeParties? parties = null) =>
            (await Source(new FakeSales(sales), allocations ?? Empty(), parties ?? new FakeParties()).ReadAsync(Company)).Outcome;

        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found() with { CompanyId = Other }));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(new(SalesShipmentReportOutcomeV1.Unavailable, Company, [])));
        Assert.Equal(ReportingSourceOutcomeV1.Denied, await Outcome(new(SalesShipmentReportOutcomeV1.Denied, Company, [])));
        // The allocation owner answering for another company or another order, or a held line without kilograms.
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found(), new FakeAllocations(order => new(Other, order, []))));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found(), new FakeAllocations(_ => new(Company, Guid.NewGuid(), []))));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found(), new FakeAllocations(order => new(Company, order, [new(LineA1, 1, 0m)]))));
        // Counterparty refusing, failing, or naming another party.
        Assert.Equal(ReportingSourceOutcomeV1.Denied, await Outcome(Found(), parties: new FakeParties { Outcome = CounterpartyPartyDisplayBatchReadOutcomeV1.Denied }));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found(), parties: new FakeParties { Outcome = CounterpartyPartyDisplayBatchReadOutcomeV1.Unavailable }));
        Assert.Equal(ReportingSourceOutcomeV1.Unavailable, await Outcome(Found(), parties: new FakeParties { Named = Guid.NewGuid() }));
        // More lines than Sales reads in one run (or a group too large to measure): refused as a whole.
        foreach (var refused in new[] { SalesShipmentReportOutcomeV1.TooManyLines, SalesShipmentReportOutcomeV1.TooManyOrders })
        {
            var tooMany = await Source(new FakeSales(new(refused, Company, [])), Empty(), new FakeParties()).ReadAsync(Company);
            Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (tooMany.Outcome, tooMany.TooManyLines, tooMany.Lines.Count));
        }

        var unwired = new ReportingSalesShipmentSourceV1(new ServiceCollection().BuildServiceProvider(), Context(), new User());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company)).Outcome);
    }

    private static SalesShipmentReportAnswerV1 Found() => new(SalesShipmentReportOutcomeV1.Found, Company,
    [
        new SalesShipmentReportGroupV1(Account, Party, Product, "SYN-PRD", "SENTETIK ürün", Unit, "adet",
            [
                new SalesOpenOrderLineView(OrderA, "SS-1", Day, Day.AddDays(9), "Rev.0", LineA1, 1, "40", "10", "30", false, "0", null, false),
                new SalesOpenOrderLineView(OrderA, "SS-1", Day, null, "Rev.0", LineA2, 2, "5", "0", "5", false, "0", null, false),
            ],
            [new SalesOpenOrderUnmeasuredLineView(OrderB, "SS-2", LineB1, 1, SalesOpenOrderUnmeasuredReasonView.TolerancePolicyUnavailable)]),
    ]);

    private static FakeAllocations Empty() => new(order => new(Company, order, []));

    private static MutableContext Context() => new() { CompanyId = Company };

    private static ReportingSalesShipmentSourceV1 Source(ISalesShipmentReportReadPortV1 sales, ISalesOrderAllocationReadPortV1 allocations,
        ICounterpartyPartyDisplayBatchReadServiceV1 parties, MutableContext? context = null) =>
        new(new ServiceCollection().AddSingleton(sales).AddSingleton(allocations).AddSingleton(parties).BuildServiceProvider(),
            context ?? Context(), new User());

    private sealed class MutableContext : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; set; }
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-user";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class FakeSales(SalesShipmentReportAnswerV1 answer) : ISalesShipmentReportReadPortV1
    {
        public List<Guid> Asked { get; } = [];
        public Action? During { get; init; }

        public Task<SalesShipmentReportAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Asked.Add(companyId);
            During?.Invoke();
            return Task.FromResult(answer);
        }
    }

    private sealed class FakeAllocations(Func<Guid, SalesOrderAllocationReadAnswerV1> answer) : ISalesOrderAllocationReadPortV1
    {
        public List<Guid> Asked { get; } = [];

        public Task<SalesOrderAllocationReadAnswerV1> ReadOrderAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Asked.Add(orderId);
            return Task.FromResult(answer(orderId));
        }
    }

    private sealed class FakeParties : ICounterpartyPartyDisplayBatchReadServiceV1
    {
        public List<(Guid Company, string Actor, Guid Party)> Asked { get; } = [];
        public CounterpartyPartyDisplayBatchReadOutcomeV1 Outcome { get; init; } = CounterpartyPartyDisplayBatchReadOutcomeV1.Found;
        public Guid? Named { get; init; }
        public Action? During { get; init; }

        public Task<CounterpartyPartyDisplayBatchReadAnswerV1> ReadAuthorizedAsync(CounterpartyPartyDisplayBatchReadRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Asked.AddRange(request.PartyIds.Select(party => (request.CompanyId, request.ActorId, party)));
            During?.Invoke();
            return Task.FromResult(new CounterpartyPartyDisplayBatchReadAnswerV1(Outcome, Outcome == CounterpartyPartyDisplayBatchReadOutcomeV1.Found
                ? request.PartyIds.Select(party => new CounterpartyPartyDisplayV1(Named ?? party, "CAR-SYN", "SENTETIK Cari A.Ş.", null)).ToArray()
                : []));
        }
    }
}
