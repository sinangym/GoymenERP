using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SENTETIK. YOL-D143 / S-22 (E-31): the host adapter of "İrsaliye satış/alış/fark" — Logistics' issued dispatch-note lines and
/// Purchasing's goods receipts and corrections of the Europe/Istanbul business period, with the units Settings names; #1189
/// 7874171352: Logistics' approved customer returns and Purchasing's recorded supplier returns of the same period, as their own facts.
/// </summary>
public sealed class ReportingDispatchDifferenceSourceTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Product = Guid.Parse("58000000-0000-4000-8000-000000000301");
    private static readonly Guid NoteA = Guid.Parse("58000000-0000-4000-8000-000000000501");
    private static readonly Guid Receipt = Guid.Parse("58000000-0000-4000-8000-000000000601");
    private static readonly Guid Correction = Guid.Parse("58000000-0000-4000-8000-000000000602");
    private static readonly Guid Order = Guid.Parse("58000000-0000-4000-8000-000000000701");
    private static readonly Guid OrderLine = Guid.Parse("58000000-0000-4000-8000-000000000702");
    private static readonly Guid CustomerReturn = Guid.Parse("58000000-0000-4000-8000-000000000801");
    private static readonly Guid SupplierReturn = Guid.Parse("58000000-0000-4000-8000-000000000802");
    private static readonly Guid UnmeasuredReturn = Guid.Parse("58000000-0000-4000-8000-000000000803");
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    // Europe/Istanbul is UTC+3 all year: the period's instants are [30 Nov 21:00Z, 31 Dec 21:00Z).
    private static readonly DateTimeOffset FromUtc = new(2026, 11, 30, 21, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ToUtc = new(2026, 12, 31, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_period_is_asked_as_business_day_instants_and_each_fact_carries_its_own_business_day_and_settings_unit()
    {
        var logistics = new FakeDispatches(Found());
        var purchasing = new FakeReceipts(Receipts());
        var answer = await Source(logistics, purchasing).ReadAsync(Company, From, To);

        Assert.Equal((ReportingSourceOutcomeV1.Found, Company, false), (answer.Outcome, answer.CompanyId, answer.TooManyLines));
        Assert.Equal(new[] { (Company, FromUtc, ToUtc) }, logistics.Asked.ToArray());
        Assert.Equal(new[] { (Company, FromUtc, ToUtc) }, purchasing.Asked.ToArray());
        Assert.Equal(new[] { (Company, FromUtc, ToUtc) }, logistics.AskedReturns.ToArray());
        Assert.Equal(new[] { (Company, FromUtc, ToUtc) }, purchasing.AskedReturns.ToArray());
        // The first instant of the period is the first business day; the last instant before the end is the last business day.
        Assert.Equal(new[]
        {
            new ReportingDispatchDifferenceFactV1("Sales", NoteA, 1, From, SettingsUnitIdentitiesV1.Kilogram, "1250.5", null),
            new ReportingDispatchDifferenceFactV1("Sales", NoteA, 2, To, SettingsUnitIdentitiesV1.Piece, "40", "812.25"),
            new ReportingDispatchDifferenceFactV1("PurchaseAccepted", Receipt, 1, new DateOnly(2026, 12, 10), SettingsUnitIdentitiesV1.Tonne, "2", null),
            new ReportingDispatchDifferenceFactV1("PurchaseCorrected", Correction, 1, new DateOnly(2026, 12, 11), SettingsUnitIdentitiesV1.Tonne, "0.5", null),
            // Returns: their own facts by their own business day, in their own unit, without kilograms; a supplier return without a
            // quantity in its line's unit stays without one and carries its recorded kilograms instead (#1189 7875190992: never converted).
            new ReportingDispatchDifferenceFactV1("CustomerReturn", CustomerReturn, 1, From, SettingsUnitIdentitiesV1.Piece, "4", null),
            new ReportingDispatchDifferenceFactV1("SupplierReturn", SupplierReturn, 1, To, SettingsUnitIdentitiesV1.Tonne, "0.25", null),
            new ReportingDispatchDifferenceFactV1("SupplierReturn", UnmeasuredReturn, 1, new DateOnly(2026, 12, 12), SettingsUnitIdentitiesV1.Metre, null, "250"),
        }, answer.Facts.ToArray());
        // KG, Adet and Metre always (Settings' codes), then every other unit a fact was recorded in.
        Assert.Equal(new[]
        {
            new ReportingDispatchDifferenceUnitV1(SettingsUnitIdentitiesV1.Kilogram, "kg", "Kilogram"),
            new ReportingDispatchDifferenceUnitV1(SettingsUnitIdentitiesV1.Piece, "adet", "Piece"),
            new ReportingDispatchDifferenceUnitV1(SettingsUnitIdentitiesV1.Metre, "m", "Metre"),
            new ReportingDispatchDifferenceUnitV1(SettingsUnitIdentitiesV1.Tonne, "t", "Other"),
        }, answer.Units.ToArray());

        // Nothing in the period: the three named units, no fact.
        var empty = await Source(new FakeDispatches(Found([])) { CustomerReturns = CustomerReturns([]) },
            new FakeReceipts(Receipts([])) { SupplierReturns = SupplierReturns([]) }).ReadAsync(Company, From, To);
        Assert.Equal((ReportingSourceOutcomeV1.Found, 3, 0), (empty.Outcome, empty.Units.Count, empty.Facts.Count));
    }

    [Fact]
    public async Task A_context_change_during_any_owner_read_is_denied_and_another_company_is_never_asked()
    {
        var context = Context();
        var purchasing = new FakeReceipts(Receipts());
        var logistics = new FakeDispatches(Found()) { During = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(logistics, purchasing, context).ReadAsync(Company, From, To)).Outcome);
        Assert.Empty(purchasing.Asked);

        context = Context();
        purchasing = new FakeReceipts(Receipts()) { During = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied,
            (await Source(new FakeDispatches(Found()), purchasing, context).ReadAsync(Company, From, To)).Outcome);

        var untouched = new FakeDispatches(Found());
        var untouchedReceipts = new FakeReceipts(Receipts());
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(untouched, untouchedReceipts).ReadAsync(Other, From, To)).Outcome);
        Assert.Empty(untouched.Asked);
        Assert.Empty(untouchedReceipts.Asked);
    }

    [Fact]
    public async Task An_owner_answer_for_another_company_outside_the_window_or_in_an_unknown_unit_is_never_a_matrix_and_too_many_is_refused()
    {
        async Task<ReportingSourceOutcomeV1> Outcome(LogisticsDispatchPeriodQuantityAnswerV1 sales, PurchaseGoodsReceiptPeriodQuantityAnswerV1? receipts = null) =>
            (await Source(new FakeDispatches(sales), new FakeReceipts(receipts ?? Receipts())).ReadAsync(Company, From, To)).Outcome;

        var unavailable = ReportingSourceOutcomeV1.Unavailable;
        Assert.Equal(unavailable, await Outcome(Found() with { CompanyId = Other }));
        Assert.Equal(unavailable, await Outcome(new(LogisticsDispatchPeriodQuantityOutcomeV1.Unavailable, Company, [])));
        Assert.Equal(ReportingSourceOutcomeV1.Denied, await Outcome(new(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, Company, [])));
        Assert.Equal(unavailable, await Outcome(Found([Line(1, FromUtc.AddTicks(-1), SettingsUnitIdentitiesV1.Kilogram, 1m, null)])));
        Assert.Equal(unavailable, await Outcome(Found([Line(1, ToUtc, SettingsUnitIdentitiesV1.Kilogram, 1m, null)])));
        Assert.Equal(unavailable, await Outcome(Found(), Receipts() with { CompanyId = Other }));
        Assert.Equal(unavailable, await Outcome(Found(), new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, Company, [])));
        Assert.Equal(ReportingSourceOutcomeV1.Denied, await Outcome(Found(), new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, Company, [])));
        Assert.Equal(unavailable, await Outcome(Found(), Receipts([Fact((PurchaseGoodsReceiptPeriodQuantityKindV1)9, Receipt, ToUtc.AddTicks(-1),
            SettingsUnitIdentitiesV1.Kilogram)])));
        // A unit Settings does not know is never shown under a guessed name.
        Assert.Equal(unavailable, await Outcome(Found([Line(1, FromUtc, Guid.NewGuid(), 1m, null)])));
        // More lines than an owner reads in one run: refused as a whole.
        foreach (var tooMany in new[]
        {
            await Source(new FakeDispatches(new(LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines, Company, [])), new FakeReceipts(Receipts()))
                .ReadAsync(Company, From, To),
            await Source(new FakeDispatches(Found()), new FakeReceipts(new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines, Company, [])))
                .ReadAsync(Company, From, To),
        })
        {
            Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (tooMany.Outcome, tooMany.TooManyLines, tooMany.Facts.Count));
        }

        var unwired = new ReportingLogisticsPurchasingDispatchSourceV1(new ServiceCollection().BuildServiceProvider(), Context());
        Assert.Equal(ReportingSourceOutcomeV1.NotConnected, (await unwired.ReadAsync(Company, From, To)).Outcome);
    }

    [Fact]
    public async Task Returns_are_read_under_the_same_company_fence_window_and_bounds_and_a_bad_return_answer_is_never_a_matrix()
    {
        async Task<ReportingDispatchDifferenceSourceV1> Read(LogisticsCustomerReturnPeriodQuantityAnswerV1? customer = null,
            PurchaseSupplierReturnPeriodQuantityAnswerV1? supplier = null, MutableContext? context = null) =>
            await Source(new FakeDispatches(Found()) { CustomerReturns = customer ?? CustomerReturns() },
                new FakeReceipts(Receipts()) { SupplierReturns = supplier ?? SupplierReturns() }, context).ReadAsync(Company, From, To);

        var unavailable = ReportingSourceOutcomeV1.Unavailable;
        // Another company's answer, an owner failure, a return outside the window (either end), a unit Settings does not know.
        Assert.Equal(unavailable, (await Read(CustomerReturns() with { CompanyId = Other })).Outcome);
        Assert.Equal(unavailable, (await Read(new(LogisticsDispatchPeriodQuantityOutcomeV1.Unavailable, Company, []))).Outcome);
        Assert.Equal(unavailable, (await Read(CustomerReturns([CustomerLine(FromUtc.AddTicks(-1))]))).Outcome);
        Assert.Equal(unavailable, (await Read(CustomerReturns([CustomerLine(ToUtc)]))).Outcome);
        Assert.Equal(unavailable, (await Read(CustomerReturns([CustomerLine(FromUtc) with { UnitId = Guid.NewGuid() }]))).Outcome);
        Assert.Equal(unavailable, (await Read(supplier: SupplierReturns() with { CompanyId = Other })).Outcome);
        Assert.Equal(unavailable, (await Read(supplier: new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, Company, []))).Outcome);
        Assert.Equal(unavailable, (await Read(supplier: SupplierReturns([SupplierLine(SupplierReturn, FromUtc.AddTicks(-1), 1m)]))).Outcome);
        Assert.Equal(unavailable, (await Read(supplier: SupplierReturns([SupplierLine(SupplierReturn, ToUtc, 1m)]))).Outcome);
        // The owner refused the company: Denied, never an empty column.
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Read(new(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, Company, []))).Outcome);
        Assert.Equal(ReportingSourceOutcomeV1.Denied,
            (await Read(supplier: new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, Company, []))).Outcome);
        // More returns than an owner reads in one run: refused as a whole.
        foreach (var tooMany in new[]
        {
            await Read(new(LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines, Company, [])),
            await Read(supplier: new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines, Company, [])),
        })
        {
            Assert.Equal((ReportingSourceOutcomeV1.Found, true, 0), (tooMany.Outcome, tooMany.TooManyLines, tooMany.Facts.Count));
        }

        // The company changes while a return owner reads: Denied, and the next owner is never asked.
        var context = Context();
        var receipts = new FakeReceipts(Receipts());
        var dispatches = new FakeDispatches(Found()) { DuringReturns = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(dispatches, receipts, context).ReadAsync(Company, From, To)).Outcome);
        Assert.Empty(receipts.AskedReturns);
        context = Context();
        receipts = new FakeReceipts(Receipts()) { DuringReturns = () => context.CompanyId = Other };
        Assert.Equal(ReportingSourceOutcomeV1.Denied, (await Source(new FakeDispatches(Found()), receipts, context).ReadAsync(Company, From, To)).Outcome);
        Assert.Single(receipts.AskedReturns);
    }

    private static LogisticsCustomerReturnPeriodQuantityLineV1 CustomerLine(DateTimeOffset approvedAt) =>
        new(CustomerReturn, approvedAt, Order, OrderLine, SettingsUnitIdentitiesV1.Piece, 4m);

    private static LogisticsCustomerReturnPeriodQuantityAnswerV1 CustomerReturns(IReadOnlyList<LogisticsCustomerReturnPeriodQuantityLineV1>? lines = null) =>
        new(LogisticsDispatchPeriodQuantityOutcomeV1.Found, Company, lines ?? [CustomerLine(FromUtc)]);

    private static PurchaseSupplierReturnPeriodQuantityLineV1 SupplierLine(Guid id, DateTimeOffset at, decimal? quantity, Guid? unit = null) =>
        new(id, Receipt, Order, OrderLine, at, Product, unit ?? SettingsUnitIdentitiesV1.Tonne, quantity, 250m);

    private static PurchaseSupplierReturnPeriodQuantityAnswerV1 SupplierReturns(IReadOnlyList<PurchaseSupplierReturnPeriodQuantityLineV1>? lines = null) =>
        new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, Company, lines ??
        [
            SupplierLine(SupplierReturn, ToUtc.AddTicks(-1), 0.250m),
            SupplierLine(UnmeasuredReturn, new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero), null, SettingsUnitIdentitiesV1.Metre),
        ]);

    private static LogisticsDispatchPeriodQuantityLineV1 Line(int lineNo, DateTimeOffset approvedAt, Guid unit, decimal quantity, decimal? kg) =>
        new(NoteA, "IRS-000001", approvedAt, lineNo, Product, unit, quantity, kg);

    private static LogisticsDispatchPeriodQuantityAnswerV1 Found(IReadOnlyList<LogisticsDispatchPeriodQuantityLineV1>? lines = null) =>
        new(LogisticsDispatchPeriodQuantityOutcomeV1.Found, Company, lines ??
        [
            Line(1, FromUtc, SettingsUnitIdentitiesV1.Kilogram, 1250.50m, null),
            Line(2, ToUtc.AddTicks(-1), SettingsUnitIdentitiesV1.Piece, 40m, 812.250m),
        ]);

    private static PurchaseGoodsReceiptPeriodQuantityLineV1 Fact(PurchaseGoodsReceiptPeriodQuantityKindV1 kind, Guid id, DateTimeOffset at, Guid unit,
        decimal quantity = 1m) => new(kind, id, Receipt, Order, OrderLine, at, Product, unit, quantity, null);

    private static PurchaseGoodsReceiptPeriodQuantityAnswerV1 Receipts(IReadOnlyList<PurchaseGoodsReceiptPeriodQuantityLineV1>? lines = null) =>
        new(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, Company, lines ??
        [
            Fact(PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, Receipt, new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero),
                SettingsUnitIdentitiesV1.Tonne, 2m),
            Fact(PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, Correction, new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero),
                SettingsUnitIdentitiesV1.Tonne, 0.5m),
        ]);

    private static MutableContext Context() => new() { CompanyId = Company };

    private static ReportingLogisticsPurchasingDispatchSourceV1 Source(ILogisticsDispatchPeriodQuantityReadPortV1 logistics,
        IPurchaseGoodsReceiptPeriodQuantityReadPortV1 purchasing, MutableContext? context = null) =>
        new(new ServiceCollection().AddSingleton(logistics).AddSingleton(purchasing)
            .AddSingleton<ISettingsUnitIdentityCatalogV1>(new ApprovedSettingsUnitIdentityCatalog()).BuildServiceProvider(), context ?? Context());

    private sealed class MutableContext : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; set; }
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    private sealed class FakeDispatches(LogisticsDispatchPeriodQuantityAnswerV1 answer) : ILogisticsDispatchPeriodQuantityReadPortV1
    {
        public List<(Guid Company, DateTimeOffset From, DateTimeOffset To)> Asked { get; } = [];
        public List<(Guid Company, DateTimeOffset From, DateTimeOffset To)> AskedReturns { get; } = [];
        public Action? During { get; init; }
        public Action? DuringReturns { get; init; }
        public LogisticsCustomerReturnPeriodQuantityAnswerV1 CustomerReturns { get; init; } = ReportingDispatchDifferenceSourceTests.CustomerReturns();

        public Task<LogisticsCustomerReturnPeriodQuantityAnswerV1> ReadApprovedCustomerReturnsAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
            DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
        {
            AskedReturns.Add((companyId, fromInclusiveUtc, toExclusiveUtc));
            DuringReturns?.Invoke();
            return Task.FromResult(CustomerReturns);
        }

        public Task<LogisticsDispatchPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc, DateTimeOffset toExclusiveUtc,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((companyId, fromInclusiveUtc, toExclusiveUtc));
            During?.Invoke();
            return Task.FromResult(answer);
        }
    }

    private sealed class FakeReceipts(PurchaseGoodsReceiptPeriodQuantityAnswerV1 answer) : IPurchaseGoodsReceiptPeriodQuantityReadPortV1
    {
        public List<(Guid Company, DateTimeOffset From, DateTimeOffset To)> Asked { get; } = [];
        public List<(Guid Company, DateTimeOffset From, DateTimeOffset To)> AskedReturns { get; } = [];
        public Action? During { get; init; }
        public Action? DuringReturns { get; init; }
        public PurchaseSupplierReturnPeriodQuantityAnswerV1 SupplierReturns { get; init; } = ReportingDispatchDifferenceSourceTests.SupplierReturns();

        public Task<PurchaseSupplierReturnPeriodQuantityAnswerV1> ReadRecordedSupplierReturnsAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
            DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
        {
            AskedReturns.Add((companyId, fromInclusiveUtc, toExclusiveUtc));
            DuringReturns?.Invoke();
            return Task.FromResult(SupplierReturns);
        }

        public Task<PurchaseGoodsReceiptPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
            DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
        {
            Asked.Add((companyId, fromInclusiveUtc, toExclusiveUtc));
            During?.Invoke();
            return Task.FromResult(answer);
        }
    }
}
