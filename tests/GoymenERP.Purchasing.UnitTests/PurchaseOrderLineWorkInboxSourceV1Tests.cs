using System.Reflection;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using static GoymenERP.Purchasing.UnitTests.PurchasingWorkInboxTestWorld;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-031: each line approval step reaches its own people's inbox, and nothing does while the setting is off. SENTETIK.</summary>
public sealed class PurchaseOrderLineWorkInboxSourceV1Tests
{
    private static readonly DateTimeOffset At = new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid Unit = Guid.Parse("95000000-0000-4000-8000-000000000001");
    private static readonly Guid Workshop = Guid.Parse("a0310000-0000-4000-8000-000000000002");
    private static readonly Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms> NoKilograms = [];
    private const string Responsible = "SENTETIK-bolum-sorumlusu";
    private const string Manager = "SENTETIK-genel-mudur";
    private const string Second = "SENTETIK-ikinci-yonetici";

    [Fact]
    public async Task Stock_and_department_lines_reach_their_own_approver_and_the_whole_order_reaches_no_one()
    {
        var run = await Run.StartAsync();
        run.Order.ClassifyLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalKind.Department, Workshop, Maker, At.AddHours(1));

        var stock = Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.Stock, Approver));
        AssertContractShape("purchasing", stock);
        Assert.Equal((run.Goods, Maker, "purchasing.order-line-stock"), (stock.ItemId, stock.PreparedBy, stock.Rules[0].RuleCode));
        Assert.Equal(run.Order.Id, stock.References.Single(item => item.Role == "purchase-order").RecordId);
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Approver));
        var department = Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible));
        AssertContractShape("purchasing", department);
        Assert.Equal((run.Expense, At.AddHours(1)), (department.ItemId, department.WaitingSinceUtc));
        // The approver reads what the preparer said: kind, department, the kind's total against its limit and the line's own amount.
        Assert.Equal([new("purchasing.order-line-department", "0", "20", null, "TRY"), new("purchasing.order-line-amount", null, "20", null, "TRY")], department.Rules);
        Assert.Equal("SENTETIK atölye", department.References.Single(item => item.Role == "department").Label);
        Assert.Equal([new("purchasing.order-line-stock", null, null, null, null), new("purchasing.order-line-amount", null, "50", null, "TRY")], stock.Rules);
        Assert.DoesNotContain(stock.References, item => item.Role == "department");
        run.World.Withheld.Add(PurchasingPermissionManifestV1.OrdersPriceRead);
        Assert.Equal([new("purchasing.order-line-department", null, null, null, null)],
            Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible, lastAskedIsStep: false)).Rules);
        run.World.Withheld.Clear();
        Assert.Empty(await run.ListWholeAsync());

        run.Policy = run.Policy with { Enabled = false };
        foreach (var step in PurchaseOrderLineWorkStepV1.All) Assert.Empty(await run.ListAsync(step, Responsible));
        Assert.Single(await run.ListWholeAsync());
    }

    [Fact]
    public async Task Turned_off_midway_the_whole_order_says_how_many_rejected_lines_its_approval_drops()
    {
        var run = await Run.StartAsync();
        run.Order.ClassifyLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalKind.Department, Workshop, Maker, At);
        run.Order.DecideLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalStep.Owner, false, Responsible, "SENTETIK yatırım satırı", At.AddHours(1),
            run.Policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira, NoKilograms);
        await run.World.SeedAsync(CompanyA, db => db.LineApprovalEvents.Add(new PurchaseOrderLineApprovalEventRow
        {
            CompanyId = CompanyA, OrderId = run.Order.Id, LineId = run.Expense, Approved = false, RecordedBy = Responsible, PreparedBy = Maker, CorrelationId = "SENTETIK-correlation",
        }));
        run.Policy = run.Policy with { Enabled = false };

        var whole = Assert.Single(await run.ListWholeAsync());
        AssertContractShape("purchasing", whole);
        Assert.Equal(new WorkApprovalRuleResultV1(PurchaseOrderWorkInboxSourceV1.RejectedLinesRule, null, "1", null, null), whole.Rules[^1]);
        var decision = await run.Whole().ReadDecisionAsync(run.World.Caller(CompanyA), run.Order.Id, default);
        Assert.Equal("1", decision!.Item.Rules[^1].Actual);
    }

    [Fact]
    public async Task An_investment_line_goes_to_the_general_manager_and_then_only_to_the_second_manager()
    {
        var run = await Run.StartAsync();
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.GeneralManager, Manager));
        run.Order.ClassifyLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalKind.Investment, null, Maker, At);
        var first = Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.GeneralManager, Manager));
        Assert.Equal([Second], first.ExcludedDeciders);
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.SecondManager, Second));

        run.Order.DecideLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalStep.GeneralManager, true, Manager, null, At.AddHours(2),
            run.Policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira, NoKilograms);

        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.GeneralManager, Manager));
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.SecondManager, Manager));
        var second = Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.SecondManager, Second));
        AssertContractShape("purchasing", second);
        Assert.Equal(At.AddHours(2), second.WaitingSinceUtc);
        Assert.Equal([Manager], second.ExcludedDeciders);

        // The decided step stays readable for an authorized retry, and no longer waits.
        var retry = await run.Source(PurchaseOrderLineWorkStepV1.GeneralManager, Manager).ReadDecisionAsync(run.World.Caller(CompanyA), run.Expense, default);
        Assert.Equal((false, "purchasing.order-line-investment"), (retry!.Pending, retry.Item.Rules[0].RuleCode));
        Assert.Null(await run.Source(PurchaseOrderLineWorkStepV1.Stock, Manager).ReadDecisionAsync(run.World.Caller(CompanyA), run.Expense, default));
    }

    [Fact]
    public async Task A_department_line_of_a_responsible_general_manager_goes_on_to_the_second_manager_and_one_its_responsible_prepared_starts_with_the_general_manager()
    {
        var run = await Run.StartAsync();
        run.Policy = run.Policy with { DepartmentResponsibles = new Dictionary<Guid, string> { [Workshop] = Maker } };
        run.Order.ClassifyLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalKind.Department, Workshop, Maker, At);
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible));
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Second));
        Assert.Empty(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Maker));
        Assert.Equal(run.Expense, Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Manager)).ItemId); // ALS-D160
        run.Policy = run.Policy with { DepartmentResponsibles = new Dictionary<Guid, string> { [Workshop] = Manager } };
        Assert.Equal(run.Expense, Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Manager)).ItemId);

        run.Order.DecideLine(run.Order.Version, run.Expense, PurchaseOrderLineApprovalStep.Owner, true, Manager, null, At.AddHours(2),
            run.Policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira, NoKilograms);

        Assert.Equal([Manager], Assert.Single(await run.ListAsync(PurchaseOrderLineWorkStepV1.GeneralManager, Second)).ExcludedDeciders);
    }

    [Fact]
    public async Task An_unreadable_setting_makes_every_order_source_unavailable_and_a_missing_grant_denied()
    {
        var run = await Run.StartAsync();
        run.PolicyFails = true;
        var source = run.Source(PurchaseOrderLineWorkStepV1.Stock, Approver);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingAsync(run.World.Caller(CompanyA), 5, default)).Outcome);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await run.Whole().ListPendingAsync(run.World.Caller(CompanyA), 5, default)).Outcome);
        run.World.Granted = false;
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await source.ListPendingAsync(run.World.Caller(CompanyA), 5, default)).Outcome);
    }

    [Fact]
    public async Task A_bound_service_line_reaches_its_approver_and_the_decided_order_reaches_who_completes_it()
    {
        var run = await Run.StartAsync();
        var service = PurchaseServiceOrder.Create(new(CompanyA, Guid.NewGuid(), 1, PurchaseServiceOrderKind.OwnMaterialSubcontract, PurchaseServiceOrderStatus.Draft,
            run.Order.SupplierPartyId, run.Account, "1", "1", new(2026, 12, 23), ServiceMaker, null, At, At,
            new(run.Order.Money!.CurrencyId, "TRY", run.Order.Money.ProfileId, 1, 2, run.Order.Money.UnitPriceScale),
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, "SENTETIK fason", Unit, "kg", Guid.NewGuid(), 1, 3, 2m, 3m, 0m)],
            [new(Guid.NewGuid(), "1", Guid.NewGuid(), "1", 10m)], [new(Guid.NewGuid(), "1", 9m)], [], "SENTETIK-FASON"));
        var line = service.Lines[0].LineId;
        run.Order.BindServiceOrders(run.Order.Version, run.Account, [service], [new(service.OrderId, 1, [line])], At);
        run.Order.BindServiceOrderLines([service]);
        await run.World.SeedAsync(CompanyA, db =>
        {
            db.ServiceOrderRevisions.Add(new() { CompanyId = CompanyA, OrderId = service.OrderId, Version = 1, SnapshotJson = JsonSerializer.Serialize(service, PurchasingJson.Options) });
            var parent = db.Orders.Single(row => row.Id == run.Order.Id);
            (parent.Version, parent.UpdatedAtUtc) = (run.Order.Version, At);
            db.OrderServiceMemberships.AddRange(PurchasingStore.ServiceMembershipRows(run.Order));
        });
        foreach (var id in new[] { run.Expense, line })
            run.Order.ClassifyLine(run.Order.Version, id, PurchaseOrderLineApprovalKind.Department, Workshop, Maker, At);
        run.Policy = run.Policy with { Limits = new(1000m, 5000m) };

        var waiting = await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible);
        Assert.Equal([run.Expense, line], waiting.Select(item => item.ItemId).OrderBy(id => id == line));
        var subcontract = waiting.Single(item => item.ItemId == line);
        AssertContractShape("purchasing", subcontract);
        Assert.Equal([ServiceMaker], subcontract.ExcludedDeciders);
        // The approver is told before refusing that the whole document goes.
        Assert.Equal(PurchaseOrderLineWorkStepV1.WholeSubcontractRule, subcontract.Rules[^1].RuleCode);
        Assert.DoesNotContain(waiting.Single(item => item.ItemId == run.Expense).Rules, rule => rule.RuleCode == PurchaseOrderLineWorkStepV1.WholeSubcontractRule);
        var decision = await run.Source(PurchaseOrderLineWorkStepV1.Department, Responsible).ReadDecisionAsync(run.World.Caller(CompanyA), line, default);
        Assert.True(decision!.Pending);
        Assert.Empty(await run.ListWholeAsync());

        // A line added to the bound draft later is listed and can be opened; a decision on the earlier version excludes no one.
        Decide(line, Responsible, true);
        var added = service.Lines[0] with { LineId = Guid.NewGuid() };
        var edited = service with { Version = 2, Lines = [service.Lines[0], added] };
        await run.World.SeedAsync(CompanyA, db => db.ServiceOrderRevisions.Add(new()
            { CompanyId = CompanyA, OrderId = service.OrderId, Version = 2, SnapshotJson = JsonSerializer.Serialize(edited, PurchasingJson.Options) }));
        run.Order.BindServiceOrderLines([edited]);
        run.Order.ClassifyLine(run.Order.Version, added.LineId, PurchaseOrderLineApprovalKind.Department, Workshop, Maker, At);
        Assert.Contains(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible), item => item.ItemId == added.LineId);
        Assert.True((await run.Source(PurchaseOrderLineWorkStepV1.Department, Responsible).ReadDecisionAsync(run.World.Caller(CompanyA), added.LineId, default))!.Pending);
        Assert.All(await run.ListAsync(PurchaseOrderLineWorkStepV1.Department, Responsible), item => Assert.Equal(item.ItemId == run.Expense ? null : [ServiceMaker], item.ExcludedDeciders));
        run.Order.BindServiceOrderLines([service]);

        Decide(run.Goods, Approver, true); Decide(run.Expense, Responsible, true); Decide(line, Responsible, false);

        var whole = Assert.Single(await run.ListWholeAsync());
        AssertContractShape("purchasing", whole);
        Assert.Equal((run.Order.Id, Maker, PurchaseOrderWorkInboxSourceV1.LinesDecidedRule), (whole.ItemId, whole.PreparedBy, whole.Rules[0].RuleCode));
        Assert.True((await run.Whole().ReadDecisionAsync(run.World.Caller(CompanyA), run.Order.Id, default))!.Pending);

        void Decide(Guid id, string actor, bool approved) => run.Order.DecideLine(run.Order.Version, id, PurchaseOrderLineApprovalStep.Owner, approved, actor,
            approved ? null : "SENTETIK gerek yok", At, run.Policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira, NoKilograms);
    }

    private const string ServiceMaker = "SENTETIK-hizmet-hazirlayan";

    private sealed class Run : IPurchaseOrderLineApprovalPolicyPortV1
    {
        public PurchasingWorkInboxTestWorld World { get; } = new();
        public required PurchaseOrder Order { get; init; }
        public required Guid Goods { get; init; }
        public required Guid Expense { get; init; }
        public Guid Account { get; } = Guid.NewGuid();
        public bool PolicyFails { get; set; }
        public PurchaseOrderLineApprovalPolicyV1 Policy { get; set; } = new(CompanyA, 1, true, new(0m, 10m), Second,
            new Dictionary<Guid, string> { [Workshop] = Responsible }, new Dictionary<Guid, string> { [Workshop] = "SENTETIK atölye" }, GeneralManagerIds: [Manager]);

        public static async Task<Run> StartAsync()
        {
            var order = PurchaseOrder.Create(Guid.NewGuid(), CompanyA, Guid.NewGuid(),
                PurchaseOrderMoney.Of(SettingsCurrencyIdentitiesV1.TurkishLira, "TRY", Guid.NewGuid(), 1, 2), At, Maker);
            var price = new PurchaseOrderLinePrice(5m, Unit);
            var goods = order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(10m, QuantityUnit.Kilogram), null, price, At).Id;
            var expense = order.AddLine(2, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(4m, QuantityUnit.Kilogram), null, price, true, At).Id;
            var run = new Run { Order = order, Goods = goods, Expense = expense };
            await run.World.SeedAsync(CompanyA, db =>
            {
                db.Orders.Add(new PurchaseOrderRow
                {
                    Id = order.Id, CompanyId = CompanyA, SupplierPartyId = order.SupplierPartyId, CompanyAccountId = run.Account,
                    CurrencyId = order.Money!.CurrencyId,
                    Status = (int)PurchaseOrderStatus.Draft, Version = order.Version, EffectiveOn = new DateOnly(2026, 12, 23),
                    CreatedAtUtc = At, UpdatedAtUtc = At, CreatedBy = Maker, CorrelationId = "SENTETIK-correlation",
                });
                foreach (var (line, index) in order.Lines.Select((line, index) => (line, index)))
                    db.OrderLines.Add(new PurchaseOrderLineRow
                    {
                        CompanyId = CompanyA, OrderId = order.Id, LineNo = index + 1, LineId = line.Id, Kind = (int)line.Kind, ProductId = line.ProductId,
                        ProductVersion = "1", UnitId = Unit, UnitIsKilogram = true, Ordered = line.Quantity.Value,
                    });
            });
            return run;
        }

        public Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) => PolicyFails
            ? Task.FromException<PurchaseOrderLineApprovalPolicyV1>(new InvalidOperationException("synthetic outage")) : Task.FromResult(Policy);

        public IWorkApprovalDecisionSourceV1 Source(PurchaseOrderLineWorkStepV1 step, string user)
        {
            World.UserId = user;
            var store = Store();
            var (db, fence) = (World.Context(CompanyA), World.Fence(CompanyA));
            return step.WorkKind switch
            {
                "purchasing.order-line-stock.v1" => new PurchaseOrderStockLineWorkInboxSourceV1(db, store, fence, this),
                "purchasing.order-line-department.v1" => new PurchaseOrderDepartmentLineWorkInboxSourceV1(db, store, fence, this),
                "purchasing.order-line-general-manager.v1" => new PurchaseOrderGeneralManagerLineWorkInboxSourceV1(db, store, fence, this),
                _ => new PurchaseOrderSecondManagerLineWorkInboxSourceV1(db, store, fence, this),
            };
        }

        private IPurchasingStore Store()
        {
            var store = DispatchProxy.Create<IPurchasingStore, OneOrderStore>();
            ((OneOrderStore)(object)store).Stored = new(Order, Account, new DateOnly(2026, 12, 23), new Dictionary<Guid, string>());
            return store;
        }

        public PurchaseOrderWorkInboxSourceV1 Whole() => new(World.Context(CompanyA), World.Fence(CompanyA), this, Store());

        public async Task<IReadOnlyList<WorkInboxItemV1>> ListAsync(PurchaseOrderLineWorkStepV1 step, string user, bool lastAskedIsStep = true)
        {
            var source = Source(step, user);
            var result = await source.ListPendingAsync(World.Caller(CompanyA), 10, default);
            Assert.Equal(NativeApprovalQueueOutcomeV1.Found, result.Outcome);
            if (lastAskedIsStep) Assert.Equal(step.Permission, World.LastPermission);
            return result.Items!;
        }

        public async Task<IReadOnlyList<WorkInboxItemV1>> ListWholeAsync() => (await Whole().ListPendingAsync(World.Caller(CompanyA), 10, default)).Items!;
    }

    public class OneOrderStore : DispatchProxy
    {
        public StoredPurchaseOrder? Stored { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name
            is nameof(IPurchasingStore.FindOrderAsync) or nameof(IPurchasingStore.FindOrderWithServiceLinesAsync)
            ? Task.FromResult((Guid)args![0]! == Stored!.Order.Id ? Stored : null) : throw new NotSupportedException(targetMethod.Name);
    }
}
