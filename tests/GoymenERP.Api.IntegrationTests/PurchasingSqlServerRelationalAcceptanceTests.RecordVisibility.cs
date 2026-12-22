using System.Reflection;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using Microsoft.Extensions.DependencyInjection;
using Host = GoymenERP.Api.IntegrationTests.RecordVisibilityTestHost;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 / ROL-D60 on REAL SQL and the REAL host composition: two representatives and one manager in two companies over purchase
/// requests, orders, a request's orders, goods receipt batches with their labels, supplier confirmations and the approval inbox.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Two_representatives_and_a_manager_in_two_companies_see_only_their_purchase_requests_orders_receipts_and_approvals()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        foreach (var company in new[] { CompanyA, CompanyB })
        {
            var seed = await SeedVisibilityAsync(run, company);
            await AssertSeesAsync(run, company, Host.FirstRep, seed, [seed.First, seed.HandedOver], [seed.First]);
            // The second representative revised the supplier of the first one's order: both are its owners.
            await AssertSeesAsync(run, company, Host.SecondRep, seed, [seed.Second, seed.HandedOver], [seed.Second]);
            await AssertSeesAsync(run, company, Host.Manager, seed, [seed.First, seed.Second, seed.HandedOver], [seed.First, seed.Second]);
        }

        // A page is cut from the visible rows: the cursor ends with them.
        await using var scope = Person(run, CompanyA, Host.SecondRep);
        var service = scope.ServiceProvider.GetRequiredService<IPurchasingService>();
        var page = await service.GetOrderListAsync(new PurchaseOrderListQuery(1, null, null, null));
        Assert.NotNull(page.NextCursor);
        Assert.Null((await service.GetOrderListAsync(new PurchaseOrderListQuery(1, page.NextCursor, null, null))).NextCursor);
    }

    [SqlServerFact]
    public async Task A_hidden_purchase_order_or_request_answers_every_operation_like_a_missing_one_and_writes_nothing()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var seed = await SeedVisibilityAsync(run, CompanyA);
        var before = await EffectsAsync(run);
        var unequal = new List<string>();
        var notRefused = new List<string>();
        var count = 0;
        foreach (var (type, method) in RecordOperations())
        {
            count++;
            var hidden = method.GetParameters()[0].Name == "requestId" ? seed.First.Request : seed.First.Order;
            var secret = await OutcomeAsync(run, type, method, hidden);
            var missing = await OutcomeAsync(run, type, method, Guid.NewGuid());
            var name = $"{type.Name}.{method.Name}";
            if (secret != missing) unequal.Add($"{name}: {secret} / {missing}");
            if (secret != "404 not_found") notRefused.Add($"{name}: {secret}");
        }

        Assert.True(unequal.Count == 0, string.Join('\n', unequal));
        Assert.True(notRefused.Count == 0, string.Join('\n', notRefused));
        Assert.True(count > 40, $"{count}");
        Assert.Equal(before, await EffectsAsync(run));

        // The printed order is made of these two owner reads: its owner and the manager get them.
        foreach (var actor in new[] { Host.FirstRep, Host.Manager })
        {
            await using var scope = Person(run, CompanyA, actor);
            var service = scope.ServiceProvider.GetRequiredService<IPurchasingService>();
            Assert.Equal(seed.First.Order, (await service.GetOrderDetailAsync(seed.First.Order)).Order.Id);
            Assert.Equal(seed.First.Order, (await service.GetOrderTotalsAsync(seed.First.Order)).OrderId);
        }
    }

    private static async Task AssertSeesAsync(Run run, Guid company, string actor, VisibilitySeed seed, VisibilityRecord[] orders,
        VisibilityRecord[] own)
    {
        await using var scope = Person(run, company, actor);
        var services = scope.ServiceProvider;
        var service = services.GetRequiredService<IPurchasingService>();
        var visibleOrders = orders.Select(x => x.Order).Order().ToArray();
        // The request both representatives ordered from was prepared by the first.
        var visibleRequests = own.Select(x => x.Request).Concat(actor == Host.SecondRep ? [] : [seed.SharedRequest]).Order().ToArray();

        Assert.Equal(visibleOrders, (await service.GetOrderListAsync(new PurchaseOrderListQuery(50, null, null, null))).Items.Select(x => x.Id).Order());
        Assert.Equal(visibleRequests, (await service.GetRequestListAsync(new PurchaseRequestListQuery(50, null, null))).Items.Select(x => x.Id).Order());
        foreach (var record in new[] { seed.First, seed.Second, seed.HandedOver })
        {
            await AssertReadAsync(() => service.GetOrderDetailAsync(record.Order), visibleOrders.Contains(record.Order));
            await AssertReadAsync(() => service.GetOrderTotalsAsync(record.Order), visibleOrders.Contains(record.Order));
            await AssertReadAsync(() => service.GetRequestDetailAsync(record.Request), visibleRequests.Contains(record.Request));
        }

        // The request's orders: the ordered quantity stays the company's, only the reader's own orders are named.
        if (visibleRequests.Contains(seed.SharedRequest))
        {
            var line = Assert.Single((await services.GetRequiredService<IPurchaseRequestSourcingServiceV1>().GetRequestSourcingAsync(seed.SharedRequest)).Lines);
            Assert.Equal("30", line.DraftQuantity);
            Assert.Equal(orders.Where(x => x != seed.HandedOver).Select(x => x.Order).Order(), line.Orders.Select(x => x.OrderId).Order());
        }

        // Goods receipts are seen with their order, the label search included.
        var batches = services.GetRequiredService<IPurchaseGoodsReceiptBatchServiceV1>();
        var labels = await batches.SearchGoodsReceiptLabelsAsync("SENTETIK-", own.Length);
        Assert.Equal(own.Select(x => x.Batch).Order(), labels.Items.Select(x => x.BatchId).Order());
        Assert.False(labels.SearchWindowFull);
        foreach (var record in new[] { seed.First, seed.Second })
        {
            await AssertReadAsync(() => batches.GetGoodsReceiptBatchAsync(record.Order, record.Batch), own.Contains(record));
            await AssertReadAsync(() => batches.GetGoodsReceiptBatchesAsync(record.Order), own.Contains(record));
        }

        // The approval inbox: its rows, its "more" and the decision read.
        _ = Host.Bound(services.GetRequiredService<PurchasingWorkInboxFence>());
        var context = new WorkInboxSourceContextV1(company, actor, run.Correlation, null);
        foreach (var (kind, expected, all) in new[]
                 {
                     (PurchaseOrderWorkInboxSourceV1.KindName, visibleOrders, new[] { seed.First.Order, seed.Second.Order, seed.HandedOver.Order }),
                     (PurchaseRequestWorkInboxSourceV1.KindName, own.Select(x => x.Request).Order().ToArray(), [seed.First.Request, seed.Second.Request]),
                     (PurchaseGoodsReceiptBatchWorkInboxSourceV1.KindName, own.Select(x => x.Batch).Order().ToArray(), [seed.First.Batch, seed.Second.Batch]),
                 })
        {
            var source = (IWorkApprovalDecisionSourceV1)services.GetServices<IWorkInboxSourceV1>().Single(x => x.Kind == kind);
            var answer = await source.ListPendingAsync(context, expected.Length, default);
            Assert.Equal(expected, answer.Items!.Select(x => x.ItemId).Order());
            Assert.False(answer.HasMore);
            foreach (var item in all)
            {
                Assert.Equal(expected.Contains(item), await source.ReadDecisionAsync(context, item, default) is not null);
            }
        }
    }

    private static async Task AssertReadAsync<T>(Func<Task<T>> read, bool visible)
    {
        if (visible)
        {
            Assert.NotNull(await read());
            return;
        }

        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(read);
        Assert.Equal((404, "not_found", 0), (refused.Status, refused.Code, refused.Errors.Count));
    }

    // ---- data -------------------------------------------------------------------------------------------------------------------

    private sealed record VisibilityRecord(Guid Order, Guid Request, Guid Batch);

    private sealed record VisibilitySeed(VisibilityRecord First, VisibilityRecord Second, VisibilityRecord HandedOver, Guid SharedRequest);

    /// <summary>
    /// Each representative: a submitted request, a draft order from the first one's approved request and a waiting receipt batch of it.
    /// The first also prepared an order whose supplier the second revised.
    /// </summary>
    private static async Task<VisibilitySeed> SeedVisibilityAsync(Run run, Guid company)
    {
        var owners = Owners.For(company);
        await using var scope = run.Store(company);
        var (shared, line) = await RequestAsync(Host.FirstRep, "shared", 100m);
        await ApproveRequestAsync(run, scope, shared, 3, "vis-approve-request");
        var first = await RecordAsync(Host.FirstRep, "first", 10m);
        var second = await RecordAsync(Host.SecondRep, "second", 20m);

        var handed = await OrderAsync(Host.FirstRep, "handed", null, null, 5m);
        await ApproveOrderAsync(run, scope, handed, "vis-handed-approve");
        var revised = await ((IPurchasingSupplierRevisionStoreV1)scope.Store).ReviseSupplierAsync(handed, 3, Guid.NewGuid(), Guid.NewGuid(), "SENTETIK devir",
            run.Envelope("vis-handed-revise", actor: Host.SecondRep), Hash("vis-handed-revise"), _ => Task.CompletedTask, default,
            (_, _, _) => Task.CompletedTask);
        Assert.Equal(Host.SecondRep, revised!.Order.Order.PreparedBy);
        return new(first, second, new(handed, shared, Guid.Empty), shared);

        async Task<VisibilityRecord> RecordAsync(string actor, string key, decimal quantity)
        {
            var (request, _) = await RequestAsync(actor, key, quantity);
            var order = await OrderAsync(actor, key, shared, line, quantity);
            return new(order, request, await BatchAsync(actor, key, order, quantity));
        }

        async Task<(Guid Id, Guid Line)> RequestAsync(string actor, string key, decimal quantity)
        {
            var built = Request(owners, quantity, actor);
            await scope.Store.StoreRequestAsync(run.Envelope($"vis-{key}-r", actor: actor), Hash($"{key}-r"), Day, () => built, VersionsOf(built));
            await scope.Store.MutateRequestAsync(run.Envelope($"vis-{key}-s", actor: actor), Hash($"{key}-s"), PurchasingCommands.RequestSubmitV1, built.Id,
                (request, _, now) => request.Submit(2, actor, now), Submitted);
            return (built.Id, built.Lines[0].Id);
        }

        async Task<Guid> OrderAsync(string actor, string key, Guid? request, Guid? requestLine, decimal quantity)
        {
            var built = request is null ? Handed(quantity) : Order(owners, request, requestLine, quantity);
            return (await scope.Store.StoreOrderAsync(run.Envelope($"vis-{key}-o", actor: actor), Hash($"{key}-o"), owners.Account, Day, () => built,
                VersionsOf(built))).Order.Order.Id;
        }

        // A supplier revision needs the order's currency.
        PurchaseOrder Handed(decimal quantity)
        {
            var built = PurchaseOrder.Create(Guid.NewGuid(), company, owners.Party, PurchaseOrderMoney.Of(PriceCurrency, "TRY", PriceProfile, 1, 2), T0);
            built.AddLine(built.Version, Guid.NewGuid(), Product, KgUnit, Kg(quantity), null, T0);
            return built;
        }

        async Task<Guid> BatchAsync(string actor, string key, Guid order, decimal quantity)
        {
            var stored = (await scope.Store.FindOrderAsync(order))!;
            var draft = new PurchaseGoodsReceiptBatchDraft(Guid.NewGuid(), order, stored.Order.Lines[0].Id, Product, "7", KgUnit, Guid.NewGuid(), T0,
                PurchaseGoodsReceiptBatchStatus.PendingApproval, quantity, quantity + 1m, GoodsReceiptKgVarianceOutcome.ToleranceNotSet, null, false,
                [new(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), $"SENTETIK-{Guid.NewGuid():N}", GoodsReceiptLabelCodeSource.Entered,
                    null, null, quantity + 1m, null, null)]);
            await using var batch = BatchRejectScopeFor(run, company, attachAuditInterceptor: true);
            await batch.Store.SaveNewAsync(draft, run.Envelope($"vis-{key}-b", actor: actor), Hash($"{key}-b"), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);
            return draft.BatchId;
        }
    }

    private static async Task<(int Attempts, int BatchAttempts, int Audits)> EffectsAsync(Run run) =>
        (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAttempts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseGoodsReceiptBatchAttempts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType LIKE N'Purchasing.%'"));

    // ---- every operation that names an order or a request --------------------------------------------------------------------------

    private static IEnumerable<(Type Type, MethodInfo Method)> RecordOperations() =>
        from type in new[] { typeof(PurchasingService), typeof(PurchasingOrderReadServiceV1), typeof(IPurchaseSupplierConfirmationServiceV1) }
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        let parameters = method.GetParameters()
        where parameters.Length > 0 && parameters[0].ParameterType == typeof(Guid) && parameters[0].Name is "orderId" or "id" or "requestId"
        // The supplier return is another change's file at the moment (AG-080); it is bound last.
        where !method.Name.Contains("SupplierReturn", StringComparison.Ordinal)
        orderby type.Name, method.Name
        select (type, method);

    private static async Task<string> OutcomeAsync(Run run, Type type, MethodInfo method, Guid id)
    {
        await using var scope = Person(run, CompanyA, Host.SecondRep);
        var target = Host.Bound(scope.ServiceProvider.GetRequiredService(type == typeof(PurchasingOrderReadServiceV1) ? typeof(IPurchasingOrderReadServiceV1) : type));
        var arguments = method.GetParameters().Select((parameter, index) => index == 0 ? id : WellFormed(Host.Sample(parameter.ParameterType, Day, Known))).ToArray();
        try
        {
            await (Task)method.Invoke(target, arguments)!;
            return "answered";
        }
        catch (PurchasingServiceException refused)
        {
            return $"{refused.Status} {refused.Code}";
        }

        // The one request whose own input check wants its parts to name the same service order.
        static object? WellFormed(object? argument) => argument is RevisePurchaseMixedServicePricesRequest prices
            ? prices with { Changes = [prices.Changes[0] with { ServiceOrderId = prices.Services[0].ServiceOrderId,
                Lines = [new(Guid.NewGuid(), "1")] }] }
            : argument;

        object? Known(Type wanted) => wanted == typeof(PurchasingCommandMetadata)
            ? new PurchasingCommandMetadata("vis-" + Guid.NewGuid().ToString("N"), run.Correlation, null, T0)
            : wanted == typeof(PurchaseSupplierConfirmationDocumentV1) ? new PurchaseSupplierConfirmationDocumentV1(Guid.NewGuid(), 1, new string('a', 64)) : null;
    }

    private static void BindPerson(IServiceCollection services)
    {
        Host.BindPerson(services);
        services.AddSingleton(new PurchasingServiceBindings(RecordsAllReadPermission: Host.AllRecords));
    }

    private static AsyncServiceScope Person(Run run, Guid company, string actor) =>
        Host.Person(run.Factory.Services, company, actor, run.Correlation);
}
