using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Host = GoymenERP.Api.IntegrationTests.RecordVisibilityTestHost;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ROL-D60 / Q-14: whose record an invoice, a return invoice and an approval in the inbox is. SENTETIK / NOT_ENV.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_invoice_that_accounting_recorded_is_seen_by_the_representative_of_a_billed_order_and_by_no_other()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var (mine, other) = (await SeedReturnInvoiceCostReceiptAsync(run, 5m), await SeedReturnInvoiceCostReceiptAsync(run, 5m));
        await HandOverAsync(run, mine.Match.OrderId, Host.FirstRep);
        await HandOverAsync(run, other.Match.OrderId, Host.SecondRep);
        var invoice = await StoreReturnCostInvoiceAsync(run, mine, 3m, 60m);
        var shared = await StoreReturnCostInvoiceAsync(run, mine, 1m, 80m, finalize: false, extraAcceptance: other);
        var unmatched = await RecordOnlyAsync(run);
        await AcknowledgeOriginalAsync(run, invoice.Id);
        var returned = await StoreRecordedReturnAsync(run, mine, 1m, 1.25m);
        var awaiting = await StoreRecordedReturnAsync(run, mine, 1m, 1.25m);
        var document = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), invoice.Id, new(Guid.NewGuid(), 1, invoice.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 1m, 1.25m)]), "q14-return-invoice")).Invoice!;

        // Who sees: the billed order's owner, whoever recorded it, and the holder of "all records". An invoice without an order: the last two.
        await AssertSeenAsync("invoices/{id:guid}", invoice.Id, Host.FirstRep, run.Actor, Host.Manager);
        await AssertSeenAsync("invoices/{id:guid}", shared.Id, Host.FirstRep, Host.SecondRep, run.Actor, Host.Manager);
        await AssertSeenAsync("invoices/{id:guid}", unmatched, run.Actor, Host.Manager);
        await AssertSeenAsync("supplier-return-invoices/{id:guid}", document.Id, Host.FirstRep, run.Actor, Host.Manager);
        await AssertListedAsync("invoices/", invoice.Id, Host.FirstRep, run.Actor, Host.Manager);
        await AssertListedAsync("invoices/", shared.Id, Host.FirstRep, Host.SecondRep, run.Actor, Host.Manager);
        await AssertListedAsync("invoices/", unmatched, run.Actor, Host.Manager);
        await AssertListedAsync("supplier-return-invoices/", document.Id, Host.FirstRep, run.Actor, Host.Manager);
        await AssertListedAsync("supplier-return-invoices/awaiting", awaiting.ReturnId, Host.FirstRep, run.Actor, Host.Manager);

        // Closed without a match: nothing binds it to an order but its own closure, and the owner of that order still sees it.
        var closed = await RecordOnlyAsync(run);
        await using (var scope = run.Store(CompanyA))
        {
            const string key = "q14-close";
            await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).MutateIncomingInvoiceAsync(closed, PurchaseIncomingInvoiceCommandsV1.Close, run.Envelope(key), Hash(key),
                [mine.Match.OrderId], (invoice, _) =>
                {
                    invoice.CloseForReturnedGoods(1, [new(awaiting.ReturnId, mine.Match.AcceptanceId, mine.Match.OrderId, mine.Match.OrderLineId, AcceptanceProduct, AcceptanceUnit, 4m)],
                        Host.Manager, "SENTETIK iade edilen mal", AcceptanceTime);
                    return Task.CompletedTask;
                }, _ => Task.CompletedTask);
        }

        await AssertSeenAsync("invoices/{id:guid}", closed, Host.FirstRep, run.Actor, Host.Manager);
        await AssertListedAsync("invoices/", closed, Host.FirstRep, run.Actor, Host.Manager);

        // A look-alike of a hidden invoice still warns, but nothing of that invoice is told; whoever sees it is told all of it.
        var alike = await RecordOnlyAsync(run, recorder: Stranger);
        const string lookAlikes = "invoices/{id:guid}/duplicates";
        foreach (var (person, sees) in new[] { (Stranger, false), (Host.Manager, true) })
        {
            var (status, text) = await AskAsync(lookAlikes, alike, person);
            using var answer = System.Text.Json.JsonDocument.Parse(text);
            var warnings = answer.RootElement.GetProperty("warnings").EnumerateArray().ToArray();
            Assert.Equal((200, true), (status, warnings.Length >= 2));
            Assert.All(warnings, warning => Assert.Equal(sees ? 0 : 4, warning.EnumerateObject().Count(member => member.Value.ValueKind == System.Text.Json.JsonValueKind.Null)));
            Assert.Equal((sees, sees), (text.Contains(unmatched.ToString(), StringComparison.Ordinal), text.Contains("SENTETIK-Q14-", StringComparison.Ordinal)));
        }

        // An invoice of two orders is one document: the second representative reads all of it.
        Assert.Equal(await AskAsync("invoices/{id:guid}", shared.Id, Host.Manager), await AskAsync("invoices/{id:guid}", shared.Id, Host.SecondRep));

        async Task AssertSeenAsync(string path, Guid id, params string[] people)
        {
            foreach (var person in new[] { Host.FirstRep, Host.SecondRep, run.Actor, Host.Manager, Stranger })
            {
                var (status, text) = await AskAsync(path, id, person);
                Assert.True(people.Contains(person) ? status == 200 && text.Contains(id.ToString(), StringComparison.Ordinal) : (status, text) == (404, ""),
                    $"{path} {id} {person}: {status} {text}");
            }
        }

        async Task AssertListedAsync(string path, Guid id, params string[] people)
        {
            foreach (var person in new[] { Host.FirstRep, Host.SecondRep, run.Actor, Host.Manager, Stranger })
            {
                var (status, text) = await AskAsync(path, id, person);
                Assert.True(status == 200 && text.Contains(id.ToString(), StringComparison.Ordinal) == people.Contains(person), $"{path} {id} {person}: {status} {text}");
            }
        }

        Task<(int Status, string Text)> AskAsync(string path, Guid id, string person)
        {
            var route = run.Factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
                .First(x => x.RoutePattern.RawText == "/api/v1/purchasing/" + path && NameOf(x).StartsWith("GET ", StringComparison.Ordinal));
            var parts = new Dictionary<string, object> { ["id"] = id, ["version"] = 0L };
            return SendAsync(run, route, new(new Dictionary<string, IReadOnlyDictionary<string, object>> { [path] = parts }), CompanyA, person, true);
        }
    }

    [SqlServerFact]
    public async Task An_invoice_is_offered_and_matched_only_with_sources_of_orders_its_reader_sees()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var cost = await InvoiceExpenseFactAsync(run);
        var (service, serviceAcceptance) = await ServiceInvoiceAcceptanceAsync(run);
        var goods = await RecordAsync(AcceptanceSupplier, AcceptanceAccount, SettingsCurrencyIdentitiesV1.TurkishLira, new(80m, 16m, 0m), amounts =>
            new(Guid.NewGuid(), 1, AcceptanceProduct, AcceptanceUnit, 4m, "material", "resale", 20m, amounts, null));
        var expense = await RecordAsync(cost.SupplierPartyId, cost.CompanyAccountId, cost.Money.CurrencyId, new(6000m, 1200m, 0m), amounts =>
            new(Guid.NewGuid(), 1, Guid.Empty, Guid.NewGuid(), 1m, "Expense", "expense", 20m, amounts, null));
        var work = await RecordAsync(service.SupplierPartyId, service.CompanyAccountId, service.Money.CurrencyId, new(8m, 0m, 0m), amounts =>
            new(Guid.NewGuid(), 1, Guid.Empty, service.Lines[0].UnitId, 4m, "Service", "service", 0m, amounts, null, service.Lines[0].ServiceTypeId));

        // The invoice is the representative's own, the orders are not: nothing of them is offered, counted or taken.
        Assert.Empty(await OfferedAsync(Host.FirstRep));
        Assert.Equal([receipt.Match.AcceptanceId, cost.CostId, serviceAcceptance], await OfferedAsync(Host.Manager));
        foreach (var (invoice, request) in new (Guid, PurchaseIncomingInvoiceMatchRequestV1)[]
        {
            (goods.Invoice, new("1", [new(goods.Line, receipt.Match.OrderId, receipt.Match.AcceptanceId, "4")])),
            (expense.Invoice, new("1", [], [new(expense.Line, cost.OrderId, cost.CostId, "6000")])),
            (work.Invoice, new("1", [new(work.Line, service.OrderId, serviceAcceptance, "4")])),
            (work.Invoice, new("1", [], null, [new(work.Line, service.OrderId, service.Lines[0].LineId, "4")])),
        })
        {
            Assert.Equal((404, "not_found"), await MatchAsync(Host.FirstRep, invoice, request));
            Assert.NotEqual(404, (await MatchAsync(Host.Manager, invoice, request)).Status);
        }

        await HandOverAsync(run, receipt.Match.OrderId, Host.FirstRep);
        await HandOverAsync(run, cost.OrderId, Host.FirstRep);
        Assert.Equal([receipt.Match.AcceptanceId, cost.CostId], (await OfferedAsync(Host.FirstRep)).Take(2));

        async Task<Guid[]> OfferedAsync(string person)
        {
            await using var scope = Person(run, CompanyA, person);
            var workspace = Host.Bound(scope.ServiceProvider.GetRequiredService<IPurchaseIncomingInvoiceWorkspaceV1>());
            _ = Host.Bound(scope.ServiceProvider.GetRequiredService<IPurchaseIncomingInvoiceWorkflowV1>());
            var receipts = await workspace.CandidatesAsync(goods.Invoice, goods.Line, 0);
            var costs = await workspace.AdditionalCostCandidatesAsync(expense.Invoice, expense.Line, 0);
            var services = await workspace.CandidatesAsync(work.Invoice, work.Line, 0);
            Assert.False(receipts.HasNext || costs.HasNext || services.HasNext);
            return [.. receipts.Items.Select(item => item.AcceptanceId), .. costs.Items.Select(item => item.CostId), .. services.Items.Select(item => item.AcceptanceId)];
        }

        async Task<(int Status, string Code)> MatchAsync(string person, Guid invoice, PurchaseIncomingInvoiceMatchRequestV1 request)
        {
            await using var scope = Person(run, CompanyA, person);
            var workflow = Host.Bound(scope.ServiceProvider.GetRequiredService<IPurchaseIncomingInvoiceWorkflowV1>());
            // The wrong version keeps the manager's request from changing the invoice; the hidden order is answered before it.
            var refused = await Assert.ThrowsAnyAsync<Exception>(() => workflow.MatchAsync(invoice, request with { ExpectedVersion = "9" },
                new("q14-match-" + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime)));
            return refused is PurchasingServiceException known ? (known.Status, known.Code) : (409, refused.GetType().Name);
        }

        async Task<(Guid Invoice, Guid Line)> RecordAsync(Guid supplier, Guid account, Guid currency, PurchaseInvoiceAmounts amounts,
            Func<PurchaseInvoiceAmounts, PurchaseInvoiceLine> line)
        {
            var one = line(amounts);
            var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), CompanyA, supplier, account, currency, currency, 2, 2, null,
                new(Guid.NewGuid(), 1, new string('c', 64), "SENTETIK-Q14-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), Day), amounts, null, [one],
                [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), amounts.Payable, null)], Host.FirstRep, AcceptanceTime);
            await using var scope = run.Store(CompanyA);
            var key = "q14-own-" + invoice.Id.ToString("N");
            await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key, actor: Host.FirstRep), Hash(key), _ => Task.CompletedTask);
            return (invoice.Id, one.Id);
        }
    }

    /// <summary>Three kinds of a line share the source of the stock line; only the kind they ask for differs.</summary>
    private static readonly string[] SameSourceAsTheStockLine =
        [.. new[] { PurchaseOrderLineWorkStepV1.Department, PurchaseOrderLineWorkStepV1.GeneralManager, PurchaseOrderLineWorkStepV1.SecondManager }.Select(step => step.WorkKind)];

    [SqlServerFact]
    public async Task Every_purchasing_approval_source_lists_and_opens_only_the_readers_own_records()
    {
        await using var run = await Run.StartAsync(configureHost: services =>
        {
            BindPerson(services);
            services.AddScoped<IPurchaseOrderLineApprovalPolicyPortV1>(_ => new RevisionLinePolicy(true));
        });
        _ = await SeedVisibilityAsync(run, CompanyA);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        await HandOverAsync(run, receipt.Match.OrderId, Host.FirstRep);
        await StoreVarianceAsync(run, receipt.Match);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            const string key = "inbox-return";
            scope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().SaveNewAsync(new(Guid.NewGuid(), Guid.NewGuid(), receipt.Match.OrderId,
                receipt.Match.OrderLineId, receipt.Match.AcceptanceId, Guid.NewGuid(), PurchaseSupplierReturnStatus.PendingCostException, "Free", 1m,
                PurchaseSupplierReturnCostBasis.ManualCostWithException, 2m, false, "SENTETIK iade", AcceptanceTime, null, null),
                run.Envelope(key), Hash(key), PurchaseSupplierReturnCommandsV1.CreateV1);
        }

        var service = ServiceDraft(run) with { PreparedBy = Host.FirstRep };
        await using (var scope = ServiceScope(run, CompanyA))
            _ = await scope.Store.WriteAsync(service.OrderId, PurchaseServiceOrderCommandsV1.Create, run.Envelope("inbox-service"),
                Hash("inbox-service"), "SENTETIK hizmet", (_, _) => Task.FromResult(service), _ => Task.CompletedTask, default);

        await using var all = Person(run, CompanyA, Host.Manager);
        await using var own = Person(run, CompanyA, Host.FirstRep);
        await using var none = Person(run, CompanyA, Stranger);
        var kinds = Sources(all).Keys.Order(StringComparer.Ordinal).ToArray();
        var empty = new List<string>();
        foreach (var kind in kinds)
        {
            var items = await ListAsync(all, Host.Manager, kind);
            if (items.Length == 0) empty.Add(kind);
            Assert.True((await ListAsync(none, Stranger, kind)).Length == 0, kind);
            var mine = await ListAsync(own, Host.FirstRep, kind);
            Assert.True(items.Length == 0 || mine.Length > 0, kind);
            foreach (var item in items)
            {
                Assert.NotNull(await Sources(all)[kind].ReadDecisionAsync(Context(Host.Manager), item, default));
                Assert.Null(await Sources(none)[kind].ReadDecisionAsync(Context(Stranger), item, default));
                Assert.Equal(mine.Contains(item), await Sources(own)[kind].ReadDecisionAsync(Context(Host.FirstRep), item, default) is not null);
            }
        }

        // While the lines are approved one by one the order itself waits for nobody; the first visibility fact lists it with the setting off.
        Assert.Equal(SameSourceAsTheStockLine.Append(PurchaseOrderWorkInboxSourceV1.KindName).Order(StringComparer.Ordinal), empty);

        WorkInboxSourceContextV1 Context(string actor) => new(CompanyA, actor, run.Correlation, null);

        static Dictionary<string, IWorkApprovalDecisionSourceV1> Sources(AsyncServiceScope scope)
        {
            _ = Host.Bound(scope.ServiceProvider.GetRequiredService<PurchasingWorkInboxFence>());
            return scope.ServiceProvider.GetServices<IWorkInboxSourceV1>().Where(source => source.Module == "purchasing").Cast<IWorkApprovalDecisionSourceV1>()
                .ToDictionary(source => source.Kind);
        }

        // One less than everything also says "more": a person without records is told neither.
        async Task<Guid[]> ListAsync(AsyncServiceScope scope, string actor, string kind)
        {
            var answer = await Sources(scope)[kind].ListPendingAsync(Context(actor), 50, default);
            Assert.True(answer.Items is not null && !answer.HasMore, $"{kind} {actor}: {answer.Outcome}");
            Assert.Equal(answer.Items!.Count > 1, (await Sources(scope)[kind].ListPendingAsync(Context(actor), 1, default)).HasMore);
            return [.. answer.Items.Select(item => item.ItemId)];
        }
    }

    /// <summary>The receipt helpers prepare every order as the run's own person; the order becomes a representative's.</summary>
    private static Task HandOverAsync(Run run, Guid orderId, string representative) =>
        run.ExecuteAsync("UPDATE purchasing.PurchaseOrders SET CreatedBy = @actor WHERE Id = @id", ("@actor", representative), ("@id", orderId));

    private static async Task<Guid> RecordOnlyAsync(Run run, Guid? id = null, Guid? lineId = null, string? recorder = null)
    {
        var amounts = new PurchaseInvoiceAmounts(80m, 0m, 0m);
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        var invoice = PurchaseIncomingInvoice.Record(id ?? Guid.NewGuid(), CompanyA, AcceptanceSupplier, AcceptanceAccount, lira, lira, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-Q14-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), Day), amounts, null,
            [new(lineId ?? Guid.NewGuid(), 1, AcceptanceProduct, AcceptanceUnit, 4m, "material", "resale", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), 80m, null)], recorder ?? run.Actor, AcceptanceTime);
        await using var scope = run.Store(CompanyA);
        var key = "q14-record-" + invoice.Id.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key, actor: recorder), Hash(key), _ => Task.CompletedTask);
        return invoice.Id;
    }

    /// <summary>A matched invoice whose price differs from its receipt's and waits for a decision.</summary>
    private static async Task StoreVarianceAsync(Run run, PurchaseInvoiceReceiptMatch match)
    {
        var line = Guid.NewGuid();
        var id = await RecordOnlyAsync(run, null, line);
        await using var scope = run.Store(CompanyA);
        const string key = "inbox-variance";
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).MutateIncomingInvoiceAsync(id, PurchaseIncomingInvoiceCommandsV1.Match, run.Envelope(key), Hash(key),
            [match.OrderId], (invoice, _) =>
            {
                invoice.Match(1, [match with { InvoiceLineId = line, Quantity = 4m, ExpectedNet = 70m }], new(Guid.NewGuid(), 1, 0m, 0m), run.Actor);
                return Task.CompletedTask;
            }, _ => Task.CompletedTask);
    }
}
