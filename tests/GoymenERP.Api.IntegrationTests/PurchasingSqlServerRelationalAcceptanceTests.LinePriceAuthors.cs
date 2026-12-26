using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D164 and ALS-D165 on real SQL Server, through the real service, store and Identity permissions: who may complete an order, who a
/// line's price history keeps from approving it, and which approvals a new price renews. SENTETIK people, prices and limit.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_new_price_on_a_mixed_order_renews_its_own_line_alone_and_completing_the_order_never_replaces_that_approval()
    {
        await using Run run = await Run.StartAsync();
        Guid buyer = Guid.NewGuid(), responsible = Guid.NewGuid(), firstPricer = Guid.NewGuid(), lastPricer = Guid.NewGuid();
        await GrantLineApproversAsync(run, buyer, responsible, firstPricer, lastPricer);
        var draft = ServiceDraft(run);
        var f = await MixedLineSourcesAsync(run, draft with { Lines = [draft.Lines[0], draft.Lines[0] with { LineId = Guid.NewGuid() }] });
        var (order, goods, changed, kept) = (f.Parent.Order.Id, f.Parent.Order.Lines[0].Id, f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        var policy = new PurchaseOrderLineApprovalPolicyV1(CompanyA, 1, true, new(1000m, 5000m), null,
            new Dictionary<Guid, string> { [LineDepartment] = responsible.ToString("D") }, GeneralManagerIds: [Guid.NewGuid().ToString("D")]);
        await ClassifyAsync(run, "price-kind-1", order, changed);
        await ClassifyAsync(run, "price-kind-2", order, kept);
        await DecideOwnerAsync(goods, buyer, "Stock", 5);
        await DecideOwnerAsync(changed, responsible, "Department", 6);
        await RefusedAsync(buyer, 7, PurchasingProblemCodesV1.OrderLineApprovalRequired);
        await DecideOwnerAsync(kept, responsible, "Department", 7);
        // ALS-D164: somebody who approved a line completes the order.
        Assert.Equal(("Approved", "9"), await CompletedAsync(buyer, 8));

        await RepriceAsync(firstPricer, "9", "2", "7");
        Assert.Equal([("Approved", 1), ("Waiting", 0), ("Approved", 1)], await LinesAsync(ready: false));
        await RefusedAsync(buyer, 10, PurchasingProblemCodesV1.OrderLineApprovalRequired);
        await NotTheirsAsync("first", run.Actor, firstPricer.ToString("D"));
        await DecideOwnerAsync(changed, responsible, "Department", 10);
        Assert.Equal([("Approved", 1), ("Approved", 1), ("Approved", 1)], await LinesAsync(ready: true));
        // Every line is approved, and the person who changed the order still does not complete it.
        await RefusedAsync(firstPricer, 11, PurchasingProblemCodesV1.OrderSameActor);
        Assert.Equal(("Approved", "12"), await CompletedAsync(responsible, 11));

        // Another person's later price does not give the line back to the earlier one.
        await RepriceAsync(lastPricer, "12", "4", "8");
        await NotTheirsAsync("last", run.Actor, firstPricer.ToString("D"), lastPricer.ToString("D"));
        await DecideOwnerAsync(changed, responsible, "Department", 13);
        Assert.Equal(("Approved", "15"), await CompletedAsync(buyer, 14));

        // ASSUMPTION-ALSD165-1: the company turns the line approvals off while the order waits. Its one approval is then every line's.
        await RepriceAsync(lastPricer, "15", "6", "9");
        policy = PurchaseOrderLineApprovalPolicyV1.Disabled(CompanyA);
        await RefusedAsync(firstPricer, 16, PurchasingProblemCodesV1.OrderSameActor);
        await RefusedAsync(lastPricer, 16, PurchasingProblemCodesV1.OrderSameActor);
        await using (var approval = run.Factory.Services.CreateAsyncScope())
            Assert.Equal("Approved", (await Service(approval, buyer).ApproveOrderAsync(order,
                new("16") { MixedServices = [new(f.Service.OrderId, "7", [changed, kept])] }, Metadata())).Detail.Order.Status);

        Assert.Equal((3, 1, 1), (await DecisionsAsync("ServiceLineApproval", changed), await DecisionsAsync("ServiceLineApproval", kept), await DecisionsAsync("LineApproval", goods)));
        await using var restart = run.Store(CompanyA);
        var reloaded = (await restart.Store.FindOrderWithServiceLinesAsync(order))!.Order;
        Assert.Equal((PurchaseOrderStatus.Approved, 17L, 5), (reloaded.Status, reloaded.Version, reloaded.LineDecisionHistory.Count));

        async Task DecideOwnerAsync(Guid line, Guid actor, string kind, long version)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            await Service(scope, actor).DecideOrderLineAsync(order, line, new(Text(version), kind, "Owner", true, null), Metadata());
        }

        async Task<(string, string)> CompletedAsync(Guid actor, long version)
        {
            var metadata = Metadata();
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var answer = (await Service(scope, actor).ApproveOrderAsync(order, new(Text(version)), metadata)).Detail.Order;
            // The same command again names the same service order versions.
            await using var again = run.Factory.Services.CreateAsyncScope();
            Assert.True((await Service(again, actor).ApproveOrderAsync(order, new(Text(version)), metadata)).IsReplay);
            return (answer.Status, answer.Version);
        }

        async Task RefusedAsync(Guid actor, long version, string code)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var service = f.Service.OrderId;
            var current = await run.ScalarAsync<long>("SELECT Version FROM purchasing.ServiceOrders WHERE OrderId = @id", ("@id", service));
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => Service(scope, actor).ApproveOrderAsync(order,
                new(Text(version)) { MixedServices = [new(service, Text(current), [changed, kept])] }, Metadata()));
            Assert.Equal((409, code), (refused.Status, refused.Code));
            Assert.Equal(version, await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", order)));
        }

        async Task NotTheirsAsync(string key, params string[] people)
        {
            foreach (var person in people)
                Assert.Equal(PurchasingRuleCodes.OrderSameActor, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                    DecideAsync(run, $"price-{key}-{person}", order, changed, person, approved: true))).Code);
        }

        async Task RepriceAsync(Guid actor, string parent, string child, string price)
        {
            await using var scope = MixedApprovalScope(run);
            _ = await MixedPriceRevise(scope, f, PriceRequest(f, parent, child, price), AdmissionEnvelope(run, "price-" + price) with { ActorId = actor.ToString("D") });
        }

        async Task<(string, int)[]> LinesAsync(bool ready)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var view = await Service(scope, buyer).GetOrderLineApprovalsAsync(order);
            Assert.Equal(ready, view.ReadyToComplete);
            await using var stored = run.Store(CompanyA);
            var actual = (await stored.Store.FindOrderWithServiceLinesAsync(order))!.Order;
            return [.. view.Lines.Select(line => (line.Status, actual.DecisionsOn(actual.FindApprovalLine(line.LineId)!).Length))];
        }

        Task<int> DecisionsAsync(string table, Guid line) => run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM purchasing.PurchaseOrder{table}Events WHERE LineId = @id AND Decision = 1", ("@id", line));
        PurchasingService Service(AsyncServiceScope scope, Guid actor) => LineApprovalService(scope.ServiceProvider, actor, policy, new StoredServiceOrders(run, actor));
        PurchasingCommandMetadata Metadata() => new($"SENTETIK-price-{Guid.NewGuid():N}", run.Correlation, null, AcceptanceTime);
        static string Text(long version) => version.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>ALS-D165: A changes the supplier, B enters the service line's new price. B decides neither that line nor the order.</summary>
    [SqlServerFact]
    public async Task Who_prices_a_service_line_after_a_supplier_change_decides_neither_that_line_nor_the_order()
    {
        await using Run run = await Run.StartAsync();
        Guid pricer = Guid.NewGuid(), independent = Guid.NewGuid();
        await GrantLineApproversAsync(run, pricer, independent);
        var f = await SupplierRevisionSourcesAsync(run);
        var (order, goods, service) = (f.Parent.Order.Id, f.Parent.Order.Lines[0], f.Service.Lines[0].LineId);
        await using (var revision = MixedApprovalScope(run))
            _ = await MixedReviseSupplier(revision, f, SupplierRevisionRequest(f), AdmissionEnvelope(run, "supplier-price-revise"));
        await using (var child = ServiceScope(run, CompanyA))
        {
            _ = await SetLinkedSupplierPrice(child, f, AdmissionEnvelope(run, "supplier-price-service") with { ActorId = pricer.ToString("D") }, 3m);
            var versions = await child.Store.ReadVersionsAsync(f.Service.OrderId, default);
            // The service order's own approval asks the same question of the same stored versions.
            Assert.Contains(pricer.ToString("D"), PurchaseServiceOrder.AuthorsOf(versions));
            Assert.DoesNotContain(versions, version => version.PreparedBy == pricer.ToString("D"));
        }
        await using (var price = run.Store(CompanyA))
            _ = await ((IPurchasingSupplierRevisionStoreV1)price.Store).SetRevisionPriceAsync(order, goods.Id, 5, new(3m, goods.UnitId),
                AdmissionEnvelope(run, "supplier-price-goods"), new string('C', 64), _ => Task.CompletedTask);
        await ClassifyAsync(run, "supplier-price-kind", order, service);

        foreach (var approved in new[] { true, false })
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                DecideAsync(run, $"supplier-price-own-{approved}", order, service, pricer.ToString("D"), approved))).Code);
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => ApproveAsync(pricer));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderSameActor), (refused.Status, refused.Code));
        Assert.Equal((7L, (int)PurchaseOrderStatus.Draft), (await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", order)),
            await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", order))));
        Assert.Equal("Approved", await ApproveAsync(independent));

        async Task<string> ApproveAsync(Guid actor)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            return (await LineApprovalService(scope.ServiceProvider, actor, PurchaseOrderLineApprovalPolicyV1.Disabled(CompanyA), new StoredServiceOrders(run, actor))
                .ApproveOrderAsync(order, new("7") { MixedServices = [new(f.Service.OrderId, "4", [.. f.Service.Lines.Select(line => line.LineId)])] },
                    new($"SENTETIK-supplier-price-{Guid.NewGuid():N}", run.Correlation, null, AcceptanceTime))).Detail.Order.Status;
        }
    }

    [SqlServerFact]
    public async Task A_new_price_raises_the_orders_total_over_the_limit_and_a_line_priced_by_everyone_left_waits_with_its_reason()
    {
        await using Run run = await Run.StartAsync();
        Guid preparer = Guid.NewGuid(), manager = Guid.NewGuid(), otherManager = Guid.NewGuid(), responsible = Guid.NewGuid(), second = Guid.NewGuid();
        await GrantLineApproversAsync(run, preparer, manager, otherManager, responsible, second);
        var policy = new PurchaseOrderLineApprovalPolicyV1(CompanyA, 1, true, new(19.99m, 5000m), second.ToString("D"),
            new Dictionary<Guid, string> { [LineDepartment] = responsible.ToString("D") }, GeneralManagerIds: [manager.ToString("D"), otherManager.ToString("D")],
            InvestmentApproverIds: [manager.ToString("D"), otherManager.ToString("D"), second.ToString("D")]);

        // 8 + 4 needs one approval each. Then 8 + 16 is above the limit: the approved line keeps its approval and asks for the second one.
        var raised = await RevisedOrderAsync(run, "raised", preparer, responsible, policy);
        await PriceAsync(raised.Order, raised.First, 8, 2m, manager);
        await PriceAsync(raised.Order, raised.Second, 9, 1m, preparer);
        Assert.Equal("Draft", await ApproveAsync(raised.Order, raised.First, "Owner", 10, responsible));
        await PriceAsync(raised.Order, raised.Second, 11, 4m, otherManager);
        Assert.Equal([("Waiting", "GeneralManager", null), ("Waiting", "Owner", null)], await LinesAsync(raised.Order));
        // Each manager entered one line's price, so both second approvals are the second manager's.
        await RefusedAsync(raised.Order, raised.First, "GeneralManager", 12, manager, 403, "forbidden");
        Assert.Equal("Draft", await ApproveAsync(raised.Order, raised.First, "GeneralManager", 12, second));
        Assert.Equal("Draft", await ApproveAsync(raised.Order, raised.Second, "Owner", 13, responsible));
        await RefusedAsync(raised.Order, raised.Second, "GeneralManager", 14, otherManager, 403, "forbidden");
        Assert.Equal("Approved", await ApproveAsync(raised.Order, raised.Second, "GeneralManager", 14, second));

        // The second manager and a general manager both priced the line before the preparer did: nobody is left, and the line says so.
        var waiting = await RevisedOrderAsync(run, "waiting", preparer, responsible, policy);
        await PriceAsync(waiting.Order, waiting.First, 8, 2m, second);
        await PriceAsync(waiting.Order, waiting.First, 9, 3m, manager);
        await PriceAsync(waiting.Order, waiting.First, 10, 2m, preparer);
        await PriceAsync(waiting.Order, waiting.Second, 11, 4m, preparer);
        Assert.Equal("Draft", await ApproveAsync(waiting.Order, waiting.First, "Owner", 12, responsible));
        foreach (var person in new[] { manager, otherManager, responsible, second })
            await RefusedAsync(waiting.Order, waiting.First, "GeneralManager", 13, person, 409, PurchasingProblemCodesV1.OrderLineNoOtherApprover);
        Assert.Equal([("Waiting", "GeneralManager", PurchasingProblemCodesV1.OrderLineNoOtherApprover), ("Waiting", "Owner", null)], await LinesAsync(waiting.Order));
        // The other line's price is not theirs.
        Assert.Equal("Draft", await ApproveAsync(waiting.Order, waiting.Second, "Owner", 13, responsible));
        Assert.Equal("Draft", await ApproveAsync(waiting.Order, waiting.Second, "GeneralManager", 14, manager));
        Assert.Equal("Draft", await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", waiting.Order)) == 1 ? "Draft" : "other");

        Task PriceAsync(Guid order, Guid line, long version, decimal price, Guid actor) => EnterPriceAsync(run, order, line, version, price, actor);
        Task<string> ApproveAsync(Guid order, Guid line, string step, long version, Guid actor) => ApproveLineAsync(run, order, line, step, version, actor, policy);

        async Task RefusedAsync(Guid order, Guid line, string step, long version, Guid actor, int status, string code)
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => ApproveAsync(order, line, step, version, actor));
            Assert.Equal((status, code), (refused.Status, refused.Code));
        }

        async Task<(string, string?, string?)[]> LinesAsync(Guid order)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            return [.. (await LineApprovalService(scope.ServiceProvider, preparer, policy).GetOrderLineApprovalsAsync(order)).Lines
                .Select(line => (line.Status, line.NextStep, line.BlockedBy))];
        }
    }

    /// <summary>ASSUMPTION-ALSD165-1: 10 → X enters 12 → Y enters 13. Neither approves the order, whatever the setting is when they try.</summary>
    [SqlServerFact]
    public async Task With_one_approval_per_order_nobody_who_prepared_or_priced_a_line_gives_it_also_when_the_setting_changes_while_it_waits()
    {
        await using Run run = await Run.StartAsync();
        Guid preparer = Guid.NewGuid(), x = Guid.NewGuid(), y = Guid.NewGuid(), third = Guid.NewGuid();
        await GrantLineApproversAsync(run, preparer, x, y, third);
        var off = PurchaseOrderLineApprovalPolicyV1.Disabled(CompanyA);
        var on = new PurchaseOrderLineApprovalPolicyV1(CompanyA, 1, true, new(1000m, 5000m), null,
            new Dictionary<Guid, string> { [LineDepartment] = x.ToString("D") }, GeneralManagerIds: [Guid.NewGuid().ToString("D")]);
        var (order, first, second) = await RevisedOrderAsync(run, "one-approval", preparer, x, on);
        await EnterPriceAsync(run, order, first, 8, 12m, x);
        await EnterPriceAsync(run, order, first, 9, 13m, y);
        await EnterPriceAsync(run, order, second, 10, 1m, preparer);

        foreach (var author in new[] { preparer, x, y }) await RefusedAsync(author, 11, off, PurchasingProblemCodesV1.OrderSameActor);
        Assert.Equivalent(new[] { x.ToString("D"), y.ToString("D") }, (await WaitingAsync()).ExcludedDeciders, strict: true);
        // On: X may decide the line X did not price. Off again: X's decision on that line gives X no approval of the whole.
        Assert.Equal("Draft", await ApproveLineAsync(run, order, second, "Owner", 11, x, on));
        await RefusedAsync(third, 12, on, PurchasingProblemCodesV1.OrderLineApprovalRequired);
        await RefusedAsync(x, 12, off, PurchasingProblemCodesV1.OrderSameActor);
        Assert.DoesNotContain(await ViewAsync(off), line => line.BlockedBy is not null);

        // Everybody who may approve entered a price: the order waits and says why, to them and to its preparer.
        await EnterPriceAsync(run, order, second, 12, 2m, third);
        foreach (var person in new[] { x, third }) await RefusedAsync(person, 13, off, PurchasingProblemCodesV1.OrderLineNoOtherApprover);
        Assert.All(await ViewAsync(off), line => Assert.Equal(("Waiting", PurchasingProblemCodesV1.OrderLineNoOtherApprover), (line.Status, line.BlockedBy)));
        var independent = Guid.NewGuid();
        await GrantLineApproversAsync(run, independent);
        await RefusedAsync(third, 13, off, PurchasingProblemCodesV1.OrderSameActor);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var approved = await LineApprovalService(scope.ServiceProvider, independent, off).ApproveOrderAsync(order, new("13"), Metadata());
        Assert.Equal(("Approved", "14"), (approved.Detail.Order.Status, approved.Detail.Order.Version));

        async Task RefusedAsync(Guid actor, long version, PurchaseOrderLineApprovalPolicyV1 policy, string code)
        {
            await using var attempt = run.Factory.Services.CreateAsyncScope();
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => LineApprovalService(attempt.ServiceProvider, actor, policy)
                .ApproveOrderAsync(order, new(version.ToString(System.Globalization.CultureInfo.InvariantCulture)), Metadata()));
            Assert.Equal((409, code), (refused.Status, refused.Code));
            Assert.Equal((version, (int)PurchaseOrderStatus.Draft), (await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", order)),
                await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", order))));
        }

        async Task<IReadOnlyList<PurchaseOrderLineApprovalView>> ViewAsync(PurchaseOrderLineApprovalPolicyV1 policy)
        {
            await using var read = run.Factory.Services.CreateAsyncScope();
            return (await LineApprovalService(read.ServiceProvider, preparer, policy).GetOrderLineApprovalsAsync(order)).Lines;
        }

        async Task<GoymenERP.BuildingBlocks.Work.WorkInboxItemV1> WaitingAsync()
        {
            await using var read = run.Store(CompanyA);
            var company = new CompanyContext();
            company.Set(CompanyA);
            var source = new PurchaseOrderWorkInboxSourceV1(read.Context, new PurchasingWorkInboxFence(company, new Wp7User("SENTETIK-inbox"), new Wp7Authority()),
                store: read.Store);
            var found = await source.ListPendingAsync(new(CompanyA, "SENTETIK-inbox", "SENTETIK-corr", null), 10, default);
            var decision = await source.ReadDecisionAsync(new(CompanyA, "SENTETIK-inbox", "SENTETIK-corr", null), order, default);
            var item = Assert.Single(found.Items!, candidate => candidate.ItemId == order);
            Assert.Equal(item.ExcludedDeciders, decision!.Item.ExcludedDeciders);
            Assert.Equal(preparer.ToString("D"), item.PreparedBy);
            return item;
        }

        PurchasingCommandMetadata Metadata() => new($"SENTETIK-one-approval-{Guid.NewGuid():N}", run.Correlation, null, AcceptanceTime);
    }

    /// <summary>An order of 4 + 4 kg service lines approved by <paramref name="responsible"/> and then moved to another supplier: version 8, prices to be entered.</summary>
    private static async Task<(Guid Order, Guid First, Guid Second)> RevisedOrderAsync(Run run, string key, Guid preparer, Guid responsible,
        PurchaseOrderLineApprovalPolicyV1 policy)
    {
        Owners owners = Owners.For(CompanyA);
        var (now, actor) = (DateTimeOffset.UtcNow, preparer.ToString("D"));
        var order = PurchaseOrder.Create(Guid.NewGuid(), CompanyA, owners.Party,
            PurchaseOrderMoney.Of(SettingsCurrencyIdentitiesV1.TurkishLira, "TRY", Guid.NewGuid(), 1, 2), now, actor);
        var lines = new[] { 2m, 1m }.Select(price => order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), KgUnit,
            Quantity.Of(4m, QuantityUnit.Kilogram), null, new PurchaseOrderLinePrice(price, KgUnit), true, now).Id).ToArray();
        await using StoreScope a = run.Store(CompanyA);
        await a.Store.StoreOrderAsync(run.Envelope("priced-" + key, actor: actor), Hash("priced-" + key), owners.Account, Day, () => order, VersionsOf(order));
        foreach (var line in lines)
            await a.Store.MutateOrderAsync(run.Envelope($"priced-kind-{line}", actor: actor), Hash($"priced-kind-{line}"), PurchasingCommands.OrderLineClassifyV1, order.Id,
                (item, at) => item.ClassifyLine(item.Version, line, PurchaseOrderLineApprovalKind.Department, LineDepartment, actor, at), LineClassifiedAudit);
        Assert.Equal("Draft", await ApproveLineAsync(run, order.Id, lines[0], "Owner", 5, responsible, policy));
        Assert.Equal("Approved", await ApproveLineAsync(run, order.Id, lines[1], "Owner", 6, responsible, policy));
        await using StoreScope revision = run.Store(CompanyA);
        await ((IPurchasingSupplierRevisionStoreV1)revision.Store).ReviseSupplierAsync(order.Id, 7, Guid.NewGuid(), Guid.NewGuid(), "SENTETIK cari",
            run.Envelope("priced-revise-" + key, actor: actor), Hash("priced-revise-" + key), _ => Task.CompletedTask);
        return (order.Id, lines[0], lines[1]);
    }

    private static async Task EnterPriceAsync(Run run, Guid order, Guid line, long version, decimal price, Guid actor)
    {
        await using StoreScope a = run.Store(CompanyA);
        var key = $"priced-{order:N}-{version}";
        await ((IPurchasingSupplierRevisionStoreV1)a.Store).SetRevisionPriceAsync(order, line, version, new(price, KgUnit),
            run.Envelope(key, actor: actor.ToString("D")), Hash(key), _ => Task.CompletedTask);
    }

    private static async Task<string> ApproveLineAsync(Run run, Guid order, Guid line, string step, long version, Guid actor, PurchaseOrderLineApprovalPolicyV1 policy)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        return (await LineApprovalService(scope.ServiceProvider, actor, policy).DecideOrderLineAsync(order, line,
            new(version.ToString(System.Globalization.CultureInfo.InvariantCulture), "Department", step, true, null),
            new($"SENTETIK-priced-{Guid.NewGuid():N}", run.Correlation, null, AcceptanceTime))).Detail.Order.Status;
    }

    /// <summary>The service orders as they are stored; their own preparation only fills in taxes and prices.</summary>
    private sealed class StoredServiceOrders(Run run, Guid actor) : IPurchaseServiceOrderApprovalPreparationV1
    {
        public Task<PurchaseServiceOrderApprovalPreparationV1> ReadApprovalPreparationAsync(Guid serviceId, string expectedVersion,
            Func<CancellationToken, Task> freshOwnerFence, CancellationToken cancellationToken = default) => ReadAsync(serviceId);

        public Task<PurchaseServiceOrderApprovalPreparationV1> ReadRetainedApprovalPreparationAsync(Guid serviceId, string expectedVersion,
            Func<CancellationToken, Task> freshOwnerFence, CancellationToken cancellationToken = default) => ReadAsync(serviceId);

        private async Task<PurchaseServiceOrderApprovalPreparationV1> ReadAsync(Guid serviceId)
        {
            await using var child = ServiceScope(run, CompanyA);
            return new(CompanyA, actor.ToString("D"), (await child.Store.ReadAsync(serviceId, default))!);
        }
    }
}
