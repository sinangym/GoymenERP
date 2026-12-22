using System.Reflection;
using GoymenERP.BuildingBlocks.Search;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Requests;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 / ROL-D60 on REAL SQL and the REAL host composition: two representatives and one manager in two companies over orders,
/// requests, contracts, the two reports with their totals, the global search and the approval inbox. The "all sales records" name is
/// not catalogued yet, so the services are bound to a catalogued one here. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesReportSqlServerRelationalAcceptanceTests
{
    private const string AllRecords = RecordVisibilityTestHost.AllRecords;
    private const string FirstRep = RecordVisibilityTestHost.FirstRep;
    private const string SecondRep = RecordVisibilityTestHost.SecondRep;
    private const string Manager = RecordVisibilityTestHost.Manager;

    [SqlServerFact]
    public async Task Two_representatives_and_a_manager_in_two_companies_see_only_their_orders_requests_contracts_reports_and_approvals()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seedA = await SeedAsync(run, CompanyA, "a");
        var seedB = await SeedAsync(run, CompanyB, "b");
        foreach (var (company, seed) in new[] { (CompanyA, seedA), (CompanyB, seedB) })
        {
            var all = seed.First.Concat(seed.Second).ToArray();
            await AssertSeesAsync(run, company, FirstRep, seed.First, all);
            // The third order of the second representative was prepared by the first and handed over: both are its owners.
            await AssertSeesAsync(run, company, SecondRep, [.. seed.Second, seed.First[1]], all);
            await AssertSeesAsync(run, company, Manager, all, all);
        }

        // A page is cut from the visible rows: the cursor ends with them.
        await using var scope = Person(run, CompanyA, SecondRep);
        var drafts = Service(scope);
        var page = await drafts.GetDraftListAsync(new SalesOrderDraftListQuery(2));
        Assert.NotNull(page.NextCursor);
        Assert.Null((await drafts.GetDraftListAsync(new SalesOrderDraftListQuery(2, page.NextCursor))).NextCursor);
    }

    [SqlServerFact]
    public async Task A_hidden_order_answers_every_order_operation_and_its_print_like_a_missing_one_and_writes_nothing()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seed = await SeedAsync(run, CompanyA, "h");
        var hidden = seed.First[0].Order;
        var before = await run.EffectsAsync();
        var unequal = new List<string>();
        var notRefused = new List<string>();
        var count = 0;
        foreach (var (type, method) in OrderOperations())
        {
            count++;
            var secret = await OutcomeAsync(run, SecondRep, type, method, hidden);
            var missing = await OutcomeAsync(run, SecondRep, type, method, Guid.NewGuid());
            var name = $"{type.Name}.{method.Name}";
            if (secret != missing) unequal.Add($"{name}: {secret} / {missing}");
            if (secret is not ("404 not_found" or "NotFound")) notRefused.Add($"{name}: {secret}");
        }

        Assert.Empty(unequal);
        // This host has no price list reader, so that read answers 503 for every id; its order gate is the line pricing read's.
        Assert.Equal(["SalesDraftService.GetLinePriceReferencesAsync: 503 price_list_provider_unavailable"], notRefused);
        Assert.True(count > 60, $"{count}");
        Assert.Equal(before, await run.EffectsAsync());

        // The printed order (one PDF): the owner and the manager get its content, the other representative a missing one's answer.
        foreach (var actor in new[] { FirstRep, Manager })
        {
            await using var scope = Person(run, CompanyA, actor);
            Assert.Equal(hidden, (await Service(scope).GetDraftDetailAsync(hidden)).Draft.Id);
            Assert.NotNull(await Service(scope).GetOrderPrintPricingAsync(hidden));
        }
    }

    private static async Task AssertSeesAsync(Run run, Guid company, string actor, Seed[] visible, Seed[] all)
    {
        await using var scope = Person(run, company, actor);
        var service = Service(scope);
        // Orders, their approval inbox and the global search ("more" included).
        Assert.Equal(visible.SelectMany(x => new[] { x.Order, x.Pending }).Order(),
            (await service.GetDraftListAsync(new SalesOrderDraftListQuery(50))).Items.Select(x => x.Id).Order());
        var context = new WorkInboxSourceContextV1(company, actor, run.Correlation, null);
        var orderInbox = Bound(scope.ServiceProvider.GetRequiredService<SalesOrderWorkDecisionReadV1>());
        Assert.Equal(visible.Select(x => x.Pending).Order(), (await orderInbox.ListPendingAsync(context, 50, default)).Items!.Select(x => x.ItemId).Order());
        var search = scope.ServiceProvider.GetServices<IGlobalSearchSourceV1>().Single(x => x.Kind == GlobalSearchKindsV1.SalesOrder);
        var found = await search.SearchAsync(new GlobalSearchRequestV1("SO-", visible.Length * 2));
        Assert.Equal((visible.Length * 2, false), (found.Hits.Count, found.HasMore));

        // Requests and contracts have one owner, so the handed-over order brings neither with it.
        var own = visible.Where(x => actor == Manager || x.Actor == actor).ToArray();
        Assert.Equal(own.Select(x => x.Request).Order(),
            (await service.GetRequestListAsync(new SalesRequestListQuery(50))).Items.Select(x => x.Id).Order());
        var contracts = Bound(scope.ServiceProvider.GetRequiredService<SalesContractService>());
        Assert.Equal(own.Select(x => x.Contract).Order(), (await contracts.GetContractsAsync()).Items.Select(x => x.Id).Order());
        foreach (var (kind, expected) in new[]
                 {
                     ("sales.request.v1", own.Select(x => x.Request)), ("sales.contract-discount.v1", own.Select(x => x.Contract)),
                 })
        {
            var inbox = Bound(scope.ServiceProvider.GetServices<IWorkInboxSourceV1>().Single(x => x.Kind == kind));
            var answer = await inbox.ListPendingAsync(context, 50, default);
            Assert.Equal(expected.Order(), answer.Items!.Select(x => x.ItemId).Order());
        }

        foreach (var seed in all)
        {
            var mine = own.Contains(seed);
            await AssertReadAsync(() => service.GetRequestDetailAsync(seed.Request), mine);
            await AssertReadAsync(() => contracts.GetContractAsync(seed.Contract), mine);
            await AssertReadAsync(() => service.GetDraftDetailAsync(seed.Order), visible.Contains(seed));
        }

        // Reports: the rows, the counts and the totals are taken over the visible records only.
        var open = await service.GetOpenOrderReportAsync(new SalesOpenOrderReportQuery(null, null, null, 50, null));
        Assert.Equal(visible.Select(x => x.Order).Order(), open.Groups.SelectMany(x => x.Lines).Select(x => x.OrderId).Order());
        Assert.Equal(visible.Length, open.Groups.Sum(x => x.OrderCount));
        Assert.Equal(visible.Sum(x => x.Kilograms), open.Groups.Sum(x => decimal.Parse(x.RemainingQuantity!, System.Globalization.CultureInfo.InvariantCulture)));
        var lost = await service.GetLostOpportunityReportAsync(new SalesLostOpportunityReportQuery(null, null, null, null, 50, null));
        Assert.Equal(own.Select(x => x.LostQuote).Order(), lost.Items.Select(x => x.QuoteId).Order());
    }

    private static async Task AssertReadAsync<T>(Func<Task<T>> read, bool visible)
    {
        if (visible)
        {
            Assert.NotNull(await read());
            return;
        }

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(read);
        Assert.Equal((404, "not_found", 0), (refused.Status, refused.Code, refused.Errors.Count));
    }

    // ---- data -------------------------------------------------------------------------------------------------------------------

    private sealed record Seed(string Actor, Guid Order, Guid Pending, Guid Request, Guid Contract, Guid LostQuote, decimal Kilograms);

    /// <summary>Two records of every kind for the first representative and one for the second; the first's second order is handed over.</summary>
    private static async Task<(Seed[] First, Seed[] Second)> SeedAsync(Run run, Guid company, string tag)
    {
        var customer = await run.CustomerAsync(company, $"SENTETIK Görünürlük {tag} A.Ş.");
        async Task<Seed> OneAsync(string actor, string key, decimal kilograms)
        {
            var order = await run.AcceptedDraftAsync(company, customer, $"{key}-o", kilograms.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var pending = await run.DraftAsync(company, customer, $"{key}-p", "1");
            var lost = await run.LostQuoteAsync(company, customer, $"{key}-q", "1.25", "12.50", null, "SENTETIK");
            await using var scope = run.SalesStore(company);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-ps"), Hash($"{key}-ps"), SalesDraftCommands.SubmitV1, pending.Id,
                (draft, now) => draft.Submit(pending.Version, run.Actor, now), Submitted);
            var request = (await scope.Requests.StoreRequestAsync(run.SalesEnvelope($"{key}-r", actor), Hash($"{key}-r"), number =>
                SalesRequest.Create(Guid.NewGuid(), company, number, new SalesRequestHeader(customer.PartyId, customer.AccountId, Day),
                    [new SalesRequestLineInput(Guid.NewGuid(), ProductOf(company), Unit(company), "2", 2m)], actor, T0))).Request;
            var contract = (await scope.Contracts.StoreContractAsync(run.SalesEnvelope($"{key}-c", actor), Hash($"{key}-c"), (number, now) =>
                SalesContract.Create(Guid.NewGuid(), company, number, customer.PartyId, customer.AccountId, Money(company), Day, null,
                    [new SalesContractInstallmentInput(Day.AddDays(30), 1500m)],
                    [new SalesContractDiscountRuleInput(SalesContractDiscountKind.Line, "SENTETIK hacim", 5m)], null, null, actor, now),
                new("sales.contract.created.v1", "CreateContract", "SENTETIK sözleşme"))).Contract;
            // The store helpers prepare everything as one synthetic person; the owners of this test are written over it.
            await run.ScalarAsync<int>("""
                UPDATE sales.Drafts SET CreatedBy = @actor WHERE Id IN (@order, @pending);
                UPDATE sales.Quotes SET CreatedBy = @actor WHERE Id = @quote;
                SELECT 1;
                """, ("@actor", actor), ("@order", order.Id), ("@pending", pending.Id), ("@quote", lost.Id));
            return new Seed(actor, order.Id, pending.Id, request.Id, contract.Id, lost.Id, kilograms);
        }

        Seed[] first = [await OneAsync(FirstRep, tag + "1", 2m), await OneAsync(FirstRep, tag + "2", 3m)];
        Seed[] second = [await OneAsync(SecondRep, tag + "3", 7m)];
        await run.ScalarAsync<int>("UPDATE sales.Drafts SET SalesOwnerUserId = @owner WHERE Id IN (@order, @pending); SELECT 1;",
            ("@owner", Guid.Parse(SecondRep)), ("@order", first[1].Order), ("@pending", first[1].Pending));
        return (first, second);
    }

    // ---- every operation that names an order ---------------------------------------------------------------------------------------

    private static IEnumerable<(Type Type, MethodInfo Method)> OrderOperations() =>
        from type in new[] { typeof(SalesDraftService), typeof(SalesRiskExceptionService), typeof(SalesOrderSignedApprovalService) }
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        let parameters = method.GetParameters()
        where parameters.Length > 0 && parameters[0].ParameterType == typeof(Guid)
            && (parameters[0].Name == "draftId" || (parameters[0].Name == "orderId" && type == typeof(SalesOrderSignedApprovalService)))
        orderby type.Name, method.Name
        select (type, method);

    private static async Task<string> OutcomeAsync(Run run, string actor, Type type, MethodInfo method, Guid order)
    {
        await using var scope = Person(run, CompanyA, actor);
        var target = type == typeof(SalesOrderSignedApprovalService)
            ? scope.ServiceProvider.GetRequiredService<ISalesOrderSignedApprovalServiceV1>()
            : scope.ServiceProvider.GetRequiredService(type);
        var arguments = method.GetParameters().Select((parameter, index) => index == 0
            ? order
            : WellFormed(method.Name, parameter.ParameterType) ?? Sample(parameter.ParameterType, run, 0)).ToArray();
        try
        {
            var task = (Task)method.Invoke(Bound(target), arguments)!;
            await task;
            var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
            return result.GetType().GetProperty("State")?.GetValue(result)?.ToString() ?? "answered";
        }
        catch (SalesDraftServiceException refused)
        {
            return $"{refused.Status} {refused.Code}";
        }
    }

    /// <summary>The requests whose own input check refuses the plain sample before any order is looked at.</summary>
    private static object? WellFormed(string method, Type type) => method switch
    {
        _ when type == typeof(SalesDraftRemainderDecisionRequest) && method == "ApproveRemainderChangeAsync" => new SalesDraftRemainderDecisionRequest("1"),
        _ when type == typeof(SalesDraftRemainderChangeRequest) =>
            new SalesDraftRemainderChangeRequest("1", Guid.NewGuid(), SalesRemainderChangeNamesV1.Cancel, null, "SENTETIK"),
        _ when type == typeof(SalesDraftHeaderRevisionRequest) =>
            new SalesDraftHeaderRevisionRequest("1", "SENTETIK", Guid.NewGuid(), Guid.NewGuid(), Currency, null, null, null, null),
        _ when type == typeof(RecordSalesOrderSignedApprovalRequest) => new RecordSalesOrderSignedApprovalRequest(Guid.NewGuid(), "1"),
        _ => null,
    };

    private static object? Sample(Type type, Run run, int depth) => RecordVisibilityTestHost.Sample(type, Day, known =>
        known == typeof(SalesCommandMetadata) ? new SalesCommandMetadata("vis-" + Guid.NewGuid().ToString("N"), run.Correlation, null, T0) : null, depth);

    // ---- the person of a scope ------------------------------------------------------------------------------------------------------

    private static void BindPerson(IServiceCollection services)
    {
        RecordVisibilityTestHost.BindPerson(services);
        services.AddSingleton(new SalesDraftServiceBindings(RecordsAllReadPermission: AllRecords));
    }

    private static AsyncServiceScope Person(Run run, Guid company, string actor) =>
        RecordVisibilityTestHost.Person(run.Factory.Services, company, actor, run.Correlation);

    private static SalesDraftService Service(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<SalesDraftService>();

    private static T Bound<T>(T service) where T : notnull => RecordVisibilityTestHost.Bound(service);
}
