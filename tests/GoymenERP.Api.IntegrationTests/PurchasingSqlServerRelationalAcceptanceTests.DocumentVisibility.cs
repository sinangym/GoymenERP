using System.Reflection;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Expenses;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using Microsoft.Extensions.DependencyInjection;
using Host = GoymenERP.Api.IntegrationTests.RecordVisibilityTestHost;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 (Q-14) on REAL SQL and the real host composition: an incoming invoice, a service order and an additional cost follow the order,
/// whoever recorded them. Two representatives, the accountant who recorded their invoices and the manager. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Incoming_invoices_service_orders_and_costs_are_seen_by_the_people_of_their_order_and_by_their_recorder()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var seed = await SeedDocumentsAsync(run);
        foreach (var (actor, orders, services, invoices) in new[]
                 {
                     // The accountant recorded these for the first representative's orders: the representative sees them.
                     (Host.FirstRep, new[] { seed.GoodsOrder }, new[] { seed.FirstService, seed.FirstDraft }, new[] { seed.GoodsInvoice, seed.ServiceInvoice }),
                     (Host.SecondRep, [], [seed.SecondDraft], [seed.UnmatchedInvoice]),
                     (Host.Manager, [seed.GoodsOrder], [seed.FirstService, seed.FirstDraft, seed.SecondDraft],
                         [seed.GoodsInvoice, seed.ServiceInvoice, seed.UnmatchedInvoice]),
                 })
        {
            await using var scope = Person(run, CompanyA, actor);
            var provider = scope.ServiceProvider;
            var workflow = Host.Bound(provider.GetRequiredService<IPurchaseIncomingInvoiceWorkflowV1>());
            var workspace = Host.Bound(provider.GetRequiredService<IPurchaseIncomingInvoiceWorkspaceV1>());
            var serviceOrders = Host.Bound(provider.GetRequiredService<IPurchaseServiceOrderServiceV1>());
            var costs = Host.Bound(provider.GetRequiredService<IPurchaseAdditionalCostServiceV1>());
            var page = await workspace.ListAsync(null, 0);
            Assert.False(page.HasNext);
            Assert.Equal(invoices.Order(), page.Items.Select(x => x.Id).Order());
            foreach (var invoice in new[] { seed.GoodsInvoice, seed.ServiceInvoice, seed.UnmatchedInvoice })
                await AssertReadAsync(() => workflow.ReadAsync(invoice), invoices.Contains(invoice));
            Assert.Equal(services.Order(), (await serviceOrders.ListAsync()).Select(x => x.OrderId).Order());
            foreach (var service in new[] { seed.FirstService, seed.FirstDraft, seed.SecondDraft })
            {
                await AssertReadAsync(() => serviceOrders.ReadAsync(service), services.Contains(service));
                await AssertReadAsync(() => costs.ListAsync(PurchaseAdditionalCostSourceKind.ServiceOrder, service), services.Contains(service));
            }
            await AssertReadAsync(() => costs.ListAsync(PurchaseAdditionalCostSourceKind.GoodsOrder, seed.GoodsOrder), orders.Contains(seed.GoodsOrder));

            // The receipts offered to an invoice are of visible orders only; the order whose receipt this would be stays unnamed.
            if (invoices.Contains(seed.UnmatchedInvoice))
            {
                var line = (await workflow.ReadAsync(seed.UnmatchedInvoice)).Lines.Single().Id;
                Assert.Equal(orders, (await workspace.CandidatesAsync(seed.UnmatchedInvoice, line, 0)).Items.Select(x => x.PurchaseOrderId));
                Assert.Empty((await workspace.AdditionalCostCandidatesAsync(seed.UnmatchedInvoice, line, 0)).Items);
            }

            _ = Host.Bound(provider.GetRequiredService<PurchasingWorkInboxFence>());
            var context = new WorkInboxSourceContextV1(CompanyA, actor, run.Correlation, null);
            foreach (var (kind, all, expected) in new[]
                     {
                         (PurchaseServiceOrderWorkInboxSourceV1.KindName, new[] { seed.FirstDraft, seed.SecondDraft }, services),
                         (PurchaseIncomingInvoiceVarianceWorkInboxSourceV1.KindName, [seed.GoodsInvoice], invoices),
                     })
            {
                var source = (IWorkApprovalDecisionSourceV1)provider.GetServices<IWorkInboxSourceV1>().Single(x => x.Kind == kind);
                var visible = all.Where(expected.Contains).Order().ToArray();
                var answer = await source.ListPendingAsync(context, Math.Max(1, visible.Length), default);
                Assert.Equal(visible, answer.Items!.Select(x => x.ItemId).Order());
                Assert.False(answer.HasMore);
                foreach (var item in all) Assert.Equal(visible.Contains(item), await source.ReadDecisionAsync(context, item, default) is not null);
            }
        }
    }

    [SqlServerFact]
    public async Task A_hidden_incoming_invoice_or_service_order_answers_every_operation_like_a_missing_one_and_writes_nothing()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var seed = await SeedDocumentsAsync(run);
        var before = await DocumentEffectsAsync(run);
        var wrong = new List<string>();
        var count = 0;
        foreach (var type in new[] { typeof(IPurchaseIncomingInvoiceWorkflowV1), typeof(IPurchaseIncomingInvoiceWorkspaceV1),
                     typeof(IPurchaseInvoiceDuplicateCheckV1), typeof(IPurchaseServiceOrderServiceV1) })
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(x => x.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(Guid)))
        {
            count++;
            var hidden = await OutcomeAsync(run, type, method, type == typeof(IPurchaseServiceOrderServiceV1) ? seed.FirstDraft : seed.GoodsInvoice);
            var missing = await OutcomeAsync(run, type, method, Guid.NewGuid());
            if (hidden != missing || hidden != "404 not_found") wrong.Add($"{type.Name}.{method.Name}: {hidden} / {missing}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(count >= 18, $"{count}");
        Assert.Equal(before, await DocumentEffectsAsync(run));

        // Matching their own invoice to an order they do not see is refused like an order that is not there (ROL-D60).
        var refused = new List<(int, string)>();
        foreach (var order in new[] { seed.GoodsOrder, Guid.NewGuid() })
        {
            await using var scope = Person(run, CompanyA, Host.SecondRep);
            var workflow = Host.Bound(scope.ServiceProvider.GetRequiredService<IPurchaseIncomingInvoiceWorkflowV1>());
            var line = (await workflow.ReadAsync(seed.UnmatchedInvoice)).Lines.Single().Id;
            var failure = await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchAsync(seed.UnmatchedInvoice,
                new("1", [new(line, order, seed.Acceptance, "1")]),
                new("SENTETIK-hidden-order-" + order.ToString("N"), run.Correlation, null, AcceptanceTime)));
            refused.Add((failure.Status, failure.Code));
        }

        Assert.Equal([(404, "not_found"), (404, "not_found")], refused);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", seed.UnmatchedInvoice)));
    }

    private sealed record DocumentSeed(Guid GoodsOrder, Guid Acceptance, Guid FirstService, Guid FirstDraft, Guid SecondDraft,
        Guid GoodsInvoice, Guid ServiceInvoice, Guid UnmatchedInvoice);

    /// <summary>
    /// The first representative's purchase order (4 kg accepted, 2 kg billed with a price difference), accepted service order and draft
    /// service order; the second one's draft service order and unmatched invoice. The run's own actor recorded the matched invoices.
    /// </summary>
    private static async Task<DocumentSeed> SeedDocumentsAsync(Run run)
    {
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit), preparedBy: Host.FirstRep);
        var goods = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        var unmatched = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true, recordedBy: Host.SecondRep);
        var (service, acceptance) = await ServiceInvoiceAcceptanceAsync(run, preparedBy: Host.FirstRep);
        var serviceInvoice = ServiceInvoice(run, service);
        await using (var scope = run.Store(CompanyA))
        {
            var store = (IPurchasingIncomingInvoiceStoreV1)scope.Store;
            await store.MutateIncomingInvoiceAsync(goods.Id, PurchaseIncomingInvoiceCommandsV1.Match, run.Envelope("vis-goods-match"),
                Hash("vis-goods-match"), [receipt.OrderId], (value, _) =>
                {
                    value.Match(1, [receipt with { InvoiceLineId = goods.Lines.Single().Id, Quantity = 2m, ExpectedNet = 19m, ControlRate = 35m }],
                        new(Guid.NewGuid(), 1, 0m, 0m), run.Actor);
                    return Task.CompletedTask;
                }, _ => Task.CompletedTask);
            await store.RecordIncomingInvoiceAsync(serviceInvoice, run.Envelope("vis-service-invoice"), Hash("vis-service-invoice"), _ => Task.CompletedTask);
            var matched = await InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new())).MatchAsync(serviceInvoice.Id,
                new("1", [new(serviceInvoice.Lines[0].Id, service.OrderId, acceptance, "4")]),
                new("SENTETIK-vis-service-match", run.Correlation, null, AcceptanceTime));
            Assert.Equal(PurchaseIncomingInvoiceStatus.Matched, matched.Invoice.Status);
        }

        return new(receipt.OrderId, receipt.AcceptanceId, service.OrderId, await DraftAsync(Host.FirstRep), await DraftAsync(Host.SecondRep),
            goods.Id, serviceInvoice.Id, unmatched.Id);

        async Task<Guid> DraftAsync(string actor)
        {
            await using var scope = ServiceScope(run, CompanyA);
            var draft = ServiceDraft(run) with { PreparedBy = actor };
            var key = "vis-service-" + actor;
            await scope.Store.WriteAsync(draft.OrderId, PurchaseServiceOrderCommandsV1.Create, run.Envelope(key), Hash(key), "SENTETIK hizmet",
                (_, _) => Task.FromResult(draft), _ => Task.CompletedTask, default);
            return draft.OrderId;
        }
    }

    private static async Task<(int Invoices, int InvoiceAttempts, int Services, int Audits)> DocumentEffectsAsync(Run run) =>
        (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.ServiceOrderRevisions"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType LIKE N'Purchasing.%'"));
}
