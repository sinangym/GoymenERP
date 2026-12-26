using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D167: what a joint closure may name and what it gives up. SENTETIK.</summary>
public sealed class PurchaseJointClosureTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.NewGuid(), Supplier = Guid.NewGuid(), Account = Guid.NewGuid(), Unit = Guid.NewGuid(), Currency = Guid.NewGuid(),
        Profile = Guid.NewGuid();
    private const string Reason = "SENTETIK kalan gelmeyecek";

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    private static string CodeOf(Action act) => Assert.Throws<PurchasingRuleException>(act).Code;

    private static PurchaseServiceOrderState Service(int lines = 1) => PurchaseServiceOrder.Create(new(Company, Guid.NewGuid(), 1,
        PurchaseServiceOrderKind.ServicePurchase, PurchaseServiceOrderStatus.Draft, Supplier, Account, "1", "1", new(2026, 12, 24), "SENTETIK-maker", null, T0, T0,
        new(Currency, "TRY", Profile, 1, 2, 4), [.. Enumerable.Range(0, lines).Select(_ =>
            new PurchaseServiceLine(Guid.NewGuid(), Guid.NewGuid(), 1, "SENTETIK dilme", Unit, "kg", Guid.NewGuid(), 1, 3, 10m, 2m, 0m))], [], [], []));

    /// <summary>10 of each sheet with 6 of the first received; one slitting document of 10 with 4 done.</summary>
    private static (PurchaseOrder Order, PurchaseServiceOrderState Service) Sources(int sheets = 1, int slits = 1)
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, PurchaseOrderMoney.Of(Currency, "TRY", Profile, 1, 2, 4), T0, "SENTETIK-maker");
        for (var i = 0; i < sheets; i++) order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(10m), T0);
        order.Approve(order.Version, "SENTETIK-checker", T0);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), order.Lines[0].Id, Kg(6m), T0);
        var service = PurchaseServiceOrder.Approve(Service(slits), 1, "SENTETIK-checker", T0);
        return (order, PurchaseServiceOrder.Accept(service, 2, Guid.NewGuid(), service.Lines[0].LineId, 4m, service.BusinessDate, "SENTETIK-alan", "SENTETIK", T0));
    }

    private static PurchaseJointClosurePlan Plan(PurchaseOrder order, PurchaseServiceOrderState service, bool noLink, Guid? goods, params Guid[] work) =>
        PurchaseJointClosure.Plan(order, [service], new(goods, work, noLink));

    [Fact]
    public void Each_side_gives_up_its_own_remainder_and_nothing_else()
    {
        var (order, service) = Sources(sheets: 2);
        var plan = Plan(order, service, false, order.Lines[0].Id, service.Lines[0].LineId);
        Assert.Equal((10m, 6m, 4m), (plan.Goods!.Ordered, plan.Goods.Accepted, plan.Goods.Closing));
        var work = Assert.Single(plan.Services);
        Assert.Equal((10m, 4m, 6m, service.OrderId), (work.Ordered, work.Accepted, work.Closing, work.ServiceOrderId));
        Assert.False(plan.NoLinkedLine);
        Assert.True(plan.SameAs(JsonSerializer.Deserialize<PurchaseJointClosurePlan>(JsonSerializer.Serialize(plan))!));

        var closed = PurchaseServiceOrder.CloseRemainder(service, 3, [work.LineId], "SENTETIK-checker", T0);
        Assert.Equal((4L, 4m, 6m, 0m, false, PurchaseServiceOrderStatus.Approved),
            (closed.Version, closed.Lines[0].AcceptedQuantity, closed.Lines[0].ClosedQuantity, closed.Lines[0].Remaining, closed.IsOpen, closed.Status));
        Assert.Equal(service.Acceptances, closed.Acceptances);
        Assert.Equal(PurchaseServiceOrder.AcceptanceExceeded, Assert.Throws<PurchaseServiceOrderException>(() => PurchaseServiceOrder.Accept(closed, 4,
            Guid.NewGuid(), work.LineId, 1m, closed.BusinessDate, "SENTETIK-alan", "SENTETIK", T0)).Code);
        Assert.Throws<PurchaseServiceOrderException>(() => PurchaseServiceOrder.CloseRemainder(closed, 4, [work.LineId], "SENTETIK-checker", T0));
    }

    [Fact]
    public void Nothing_is_picked_for_the_person_unless_there_is_one_line_on_each_side()
    {
        var (order, service) = Sources(); Assert.True(PurchaseJointClosure.IsSuggested(order, [service]));
        (order, service) = Sources(sheets: 2); Assert.False(PurchaseJointClosure.IsSuggested(order, [service]));
        (order, service) = Sources(slits: 2); Assert.False(PurchaseJointClosure.IsSuggested(order, [service]));
    }

    [Fact]
    public void One_side_alone_needs_the_statement_only_while_the_other_side_is_open()
    {
        var (order, service) = Sources(); var (goods, work) = (order.Lines[0].Id, service.Lines[0].LineId);
        Assert.Equal(PurchaseJointClosure.OtherSideOpen, CodeOf(() => Plan(order, service, false, goods)));
        Assert.Equal(PurchaseJointClosure.OtherSideOpen, CodeOf(() => Plan(order, service, false, null, work)));
        Assert.True(Plan(order, service, true, goods).NoLinkedLine);
        Assert.True(Plan(order, service, true, null, work).NoLinkedLine);
        Assert.Equal(PurchaseJointClosure.NothingSelected, CodeOf(() => Plan(order, service, true, null)));
        Assert.Equal(PurchaseJointClosure.LineNotOpen, CodeOf(() => Plan(order, service, true, Guid.NewGuid(), work)));
        Assert.Equal(PurchaseJointClosure.LineNotOpen, CodeOf(() => Plan(order, service, true, goods, Guid.NewGuid())));

        // With the slitting given up there is no other side left, so nothing has to be stated and nothing is recorded as stated.
        var done = PurchaseServiceOrder.CloseRemainder(service, 3, [work], "SENTETIK-checker", T0);
        Assert.False(Plan(order, done, true, goods).NoLinkedLine);
    }

    [Fact]
    public void A_service_document_that_waits_for_approval_is_seen_but_not_closed()
    {
        var (order, service) = Sources();
        var revised = PurchaseServiceOrder.RevisePrices(service, 3, new Dictionary<Guid, decimal> { [service.Lines[0].LineId] = 3m }, "SENTETIK-maker", Reason, T0);
        Assert.Equal(PurchaseJointClosure.OtherSideOpen, CodeOf(() => Plan(order, revised, false, order.Lines[0].Id)));
        Assert.Equal(PurchaseJointClosure.LineNotOpen, CodeOf(() => Plan(order, revised, false, order.Lines[0].Id, revised.Lines[0].LineId)));
        Assert.Throws<PurchaseServiceOrderException>(() => PurchaseServiceOrder.CloseRemainder(revised, 4, [revised.Lines[0].LineId], "SENTETIK-checker", T0));
    }

    [Fact]
    public void A_revision_of_the_order_makes_the_proposal_stale_at_the_same_balances()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, PurchaseOrderMoney.Of(Currency, "TRY", Profile, 1, 2, 4), T0, "SENTETIK-maker");
        order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(10m), null, new PurchaseOrderLinePrice(28m, Unit), T0);
        order.Approve(order.Version, "SENTETIK-checker", T0);
        var service = PurchaseServiceOrder.Approve(Service(), 1, "SENTETIK-checker", T0); var line = order.Lines[0].Id;
        var plan = Plan(order, service, false, line, service.Lines[0].LineId);
        Assert.True(PurchaseJointClosure.StillHolds(plan, order, [service]));
        // Asked because the first supplier would not deliver; the next one may. Nor does it come back with the first supplier.
        foreach (var supplier in new[] { Guid.NewGuid(), Supplier })
        {
            order.ReviseSupplier(order.Version, supplier, PurchaseOrderInvoiceHistory.None, "SENTETIK-maker", "SENTETIK", T0);
            order.SetSupplierRevisionPrice(order.Version, line, new PurchaseOrderLinePrice(28m, Unit), "SENTETIK-maker", T0);
            order.Approve(order.Version, "SENTETIK-checker", T0);
            Assert.Equal(plan.Goods, Plan(order, service, false, line, service.Lines[0].LineId).Goods);
            Assert.False(PurchaseJointClosure.StillHolds(plan, order, [service]));
        }
    }

    [Fact]
    public void A_delivery_on_either_side_makes_the_proposal_stale()
    {
        var (order, service) = Sources(); var plan = Plan(order, service, false, order.Lines[0].Id, service.Lines[0].LineId);
        Assert.True(PurchaseJointClosure.StillHolds(plan, order, [service]));
        var more = PurchaseServiceOrder.Accept(service, 3, Guid.NewGuid(), service.Lines[0].LineId, 1m, service.BusinessDate, "SENTETIK-alan", "SENTETIK", T0);
        Assert.False(PurchaseJointClosure.StillHolds(plan, order, [more]));
        // One delivery leaves the line open with another balance, the next one leaves nothing to close.
        foreach (var delivered in new[] { 1m, 3m })
        {
            order.RecordAcceptance(order.Version, Guid.NewGuid(), order.Lines[0].Id, Kg(delivered), T0);
            Assert.False(PurchaseJointClosure.StillHolds(plan, order, [service]));
        }
    }

    [Fact]
    public void A_document_without_a_closed_part_keeps_its_stored_text()
    {
        var (_, service) = Sources();
        Assert.DoesNotContain("closedQuantity", JsonSerializer.Serialize(service, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        var closed = PurchaseServiceOrder.CloseRemainder(service, 3, [service.Lines[0].LineId], "SENTETIK-checker", T0);
        Assert.Contains("closedQuantity", JsonSerializer.Serialize(closed, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        Assert.ThrowsAny<ArgumentException>(() => PurchaseServiceOrder.Validate(closed with { Lines = [closed.Lines[0] with { ClosedQuantity = 7m }] }));
        Assert.ThrowsAny<ArgumentException>(() => PurchaseServiceOrder.Validate(closed with { Lines = [closed.Lines[0] with { ClosedQuantity = -1m }] }));
        Assert.ThrowsAny<ArgumentException>(() => PurchaseServiceOrder.Create(Service() with { Lines = [Service().Lines[0] with { ClosedQuantity = 1m }] }));
    }

    [Theory]
    [InlineData("""{"expectedVersion":"5","goodsLineId":null,"serviceOrders":[],"serviceLineIds":[],"noLinkedLine":false,"reason":" "}""")]
    [InlineData("""{"expectedVersion":"05","goodsLineId":null,"serviceOrders":[],"serviceLineIds":[],"noLinkedLine":false,"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","goodsLineId":"00000000-0000-0000-0000-000000000000","serviceOrders":[],"serviceLineIds":[],"noLinkedLine":false,"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","goodsLineId":null,"serviceOrders":null,"serviceLineIds":[],"noLinkedLine":false,"reason":"SENTETIK"}""")]
    public void A_proposal_needs_a_version_a_reason_and_real_lines(string json) =>
        Assert.Throws<JsonException>(() => PurchaseJointClosureWireV1.ReadRequest(json));

    [Fact]
    public void A_refusal_needs_a_reason_and_an_approval_does_not()
    {
        Assert.True(PurchaseJointClosureWireV1.ReadDecision("""{"approved":true,"reason":null}""").Approved);
        Assert.Throws<JsonException>(() => PurchaseJointClosureWireV1.ReadDecision("""{"approved":false,"reason":null}"""));
        Assert.Equal("SENTETIK", PurchaseJointClosureWireV1.ReadDecision("""{"approved":false,"reason":"SENTETIK"}""").Reason);
    }

    [Fact]
    public void The_steps_table_refuses_the_proposer_as_approver_and_its_Down_refuses_first()
    {
        using var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=SENTETIK").Options,
            new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext());
        var steps = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderJointClosureStepRow))!;
        Assert.Equal("OrderJointClosureSteps", steps.GetTableName());
        Assert.Equal(PurchasingDbContext.JointClosureStepCheck, Assert.Single(steps.GetCheckConstraints(), check => check.Name == "CK_OrderJointClosureSteps_Step").Sql);
        Assert.Contains("[ActorId] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2", PurchasingDbContext.JointClosureStepCheck,
            StringComparison.Ordinal);
        var migration = new AddOrderJointClosures();
        Assert.Contains("THROW 52763", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>()); Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
    }

    /// <summary>
    /// Every constructor parameter of the service is asked of the container. An optional port that the factory forgets compiles and
    /// silently stays unwired: <c>IPurchaseOrderApproverListPortV1</c> was such a one.
    /// </summary>
    [Fact]
    public void The_module_hands_the_service_every_port_its_constructor_knows()
    {
        var services = new ServiceCollection();
        services.AddPurchasingModule(new NoConfiguration());
        var factory = Assert.Single(services, item => item.ServiceType == typeof(PurchasingService)).ImplementationFactory!;
        var asked = new AskedServices();
        _ = Assert.IsType<PurchasingService>(factory(asked));
        var known = Assert.Single(typeof(PurchasingService).GetConstructors()).GetParameters().Select(parameter => parameter.ParameterType);
        Assert.Empty(known.Where(type => !asked.Types.Contains(type)).Select(type => type.Name));
    }

    private sealed class NoConfiguration : IConfiguration
    {
        public string? this[string key] { get => key == "DB_CONNECTION_STRING" ? "Server=SENTETIK" : null; set => throw new NotSupportedException(); }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => throw new NotSupportedException();
        public IConfigurationSection GetSection(string key) => new Section(key);

        private sealed class Section(string key) : IConfigurationSection
        {
            public string? this[string name] { get => "Server=SENTETIK"; set => throw new NotSupportedException(); }
            public string Key => key;
            public string Path => key;
            public string? Value { get => null; set => throw new NotSupportedException(); }
            public IEnumerable<IConfigurationSection> GetChildren() => [];
            public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => throw new NotSupportedException();
            public IConfigurationSection GetSection(string name) => new Section(name);
        }
    }

    private sealed class AskedServices : IServiceProvider
    {
        public HashSet<Type> Types { get; } = [];

        public object? GetService(Type serviceType)
        {
            Types.Add(serviceType);
            return serviceType == typeof(TimeProvider) ? TimeProvider.System
                : serviceType.IsInterface ? typeof(DispatchProxy).GetMethods().Single(method => method is { Name: "Create", IsGenericMethodDefinition: true })
                    .MakeGenericMethod(serviceType, typeof(SilentPort)).Invoke(null, null)
                : RuntimeHelpers.GetUninitializedObject(serviceType);
        }
    }

    public class SilentPort : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException();
    }
}
