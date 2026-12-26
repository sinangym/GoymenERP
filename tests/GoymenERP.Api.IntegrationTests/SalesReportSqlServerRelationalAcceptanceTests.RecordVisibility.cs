using System.Net;
using System.Reflection;
using GoymenERP.BuildingBlocks.Search;
using GoymenERP.BuildingBlocks.Security;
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

    // AG-006: the report centre's shipment read shows people data, so the asking user's record
    // visibility applies to its lines and totals. The first representative (SENTETIK "Ali") never sees the second's ("Veli") order
    // or its kilograms; the manager sees every order. The internal shipment status read stays a whole-company read (not asserted here).
    [SqlServerFact]
    public async Task The_report_centre_shipment_read_shows_each_representative_only_their_orders_and_totals_and_the_manager_all()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seed = await SeedAsync(run, CompanyA, "rc");
        var all = seed.First.Concat(seed.Second).ToArray();
        foreach (var (actor, visible) in new[]
                 {
                     (FirstRep, seed.First), (SecondRep, [.. seed.Second, seed.First[1]]), (Manager, all),
                 })
        {
            await using var scope = Person(run, CompanyA, actor);
            var port = Bound(scope.ServiceProvider.GetRequiredService<ISalesShipmentReportReadPortV1>());
            var answer = await port.ReadAsync(CompanyA);
            Assert.Equal(SalesShipmentReportOutcomeV1.Found, answer.Outcome);
            var lines = answer.Groups.SelectMany(group => group.Lines).ToArray();
            Assert.Equal(visible.Select(x => x.Order).Order(), lines.Select(line => line.OrderId).Distinct().Order());
            Assert.Equal(visible.Sum(x => x.Kilograms),
                lines.Sum(line => decimal.Parse(line.RemainingQuantity, System.Globalization.CultureInfo.InvariantCulture)));
            var hidden = all.Select(x => x.Order).Except(visible.Select(x => x.Order)).ToHashSet();
            Assert.DoesNotContain(lines, line => hidden.Contains(line.OrderId));
        }
    }

    [SqlServerFact]
    public async Task A_hidden_order_answers_every_order_operation_and_its_print_like_a_missing_one_and_writes_nothing()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seed = await SeedAsync(run, CompanyA, "h");
        var hidden = seed.First[0];
        var (version, lineId) = await FactsAsync(run, hidden);
        // A real shipment request of the hidden order, so its revision and withdrawal are asked with the real child id and version.
        Guid requestId;
        await using (var owner = Person(run, CompanyA, FirstRep))
        {
            var opened = await Resolve<SalesShipmentRequestService>(owner).RequestAsync(hidden.Order, lineId,
                new CreateSalesShipmentRequestRequest("0", "1", Day.AddDays(5)), Command(run));
            requestId = Assert.Single(opened.Line.Requests).RequestId;
        }

        var facts = new Facts(version, lineId, requestId);
        var before = (await run.EffectsAsync(), await RowsAsync(run));
        await AssertLikeMissingAsync(run, Operations("draftId", "orderId", "salesOrderId"), hidden.Order, facts, 65,
            // This host has no price list reader, so that read answers 503 for every id; its order gate is the line pricing read's.
            ["SalesDraftService.GetLinePriceReferencesAsync: 503 price_list_provider_unavailable"]);
        Assert.Equal(before, (await run.EffectsAsync(), await RowsAsync(run)));

        // The same calls with the same ids and version are the owner's to make: the refusals above are the separation's doing.
        await using (var owner = Person(run, CompanyA, FirstRep))
        {
            var requests = Resolve<SalesShipmentRequestService>(owner);
            Assert.NotEmpty((await Service(owner).GetDraftShipmentStatusAsync(hidden.Order)).Lines);
            var line = Assert.Single((await requests.GetOrderRequestsAsync(hidden.Order)).Lines);
            var revised = await requests.ReviseAsync(hidden.Order, lineId, requestId,
                new ReviseSalesShipmentRequestRequest(line.Version, "2", Day.AddDays(6), null, "SENTETIK"), Command(run));
            await requests.WithdrawRemainderAsync(hidden.Order, lineId, requestId,
                new WithdrawSalesShipmentRequestRemainderRequest(revised.Line.Version, "SENTETIK"), Command(run));
        }

        // The printed order (one PDF): the owner and the manager get its content, the other representative a missing one's answer.
        foreach (var actor in new[] { FirstRep, Manager })
        {
            await using var scope = Person(run, CompanyA, actor);
            Assert.Equal(hidden.Order, (await Service(scope).GetDraftDetailAsync(hidden.Order)).Draft.Id);
            Assert.NotNull(await Service(scope).GetOrderPrintPricingAsync(hidden.Order));
        }
    }

    [SqlServerFact]
    public async Task A_hidden_contract_answers_every_operation_like_a_missing_one_and_a_hidden_order_is_never_bound()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seed = await SeedAsync(run, CompanyA, "c");
        var hidden = seed.First[0];
        // Two contracts in force (no discount to decide), one of each representative, for the hidden order's own customer.
        var (theirs, own) = (await ActiveContractAsync(run, hidden, FirstRep), await ActiveContractAsync(run, hidden, SecondRep));
        foreach (var (actor, contract) in new[] { (FirstRep, theirs), (SecondRep, own) })
        {
            await using var scope = Person(run, CompanyA, actor);
            await Resolve<SalesContractCommitmentService>(scope).RecordCommitmentAsync(contract,
                new RecordSalesContractCommitmentRequest(KgUnit, "100"), Command(run));
        }

        var (_, lineId) = await FactsAsync(run, hidden);
        var before = (await run.EffectsAsync(), await RowsAsync(run));
        await AssertLikeMissingAsync(run, Operations("contractId"), theirs, new Facts("1", lineId, Guid.NewGuid()), 10, []);

        // Every request that names an order in its body: a new one must be asked here too.
        Assert.Equal(["SalesContractCommitmentService.BindAllocationAsync", "SalesInvoiceService.CreateInvoiceAsync",
            "SalesInvoiceService.CreateSubcontractServiceInvoiceAsync"], OperationsNamingAnOrderInTheBody());
        await using (var scope = Person(run, CompanyA, SecondRep))
        {
            var commitments = Resolve<SalesContractCommitmentService>(scope);
            var version = (await commitments.GetCommitmentAsync(own)).Version;
            Assert.Equal("404 not_found", await RefusalAsync(() => commitments.BindAllocationAsync(own,
                new BindSalesContractAllocationRequest(version, hidden.Order, lineId, "1"), Command(run))));
            Assert.Equal("404 not_found", await RefusalAsync(() => commitments.BindAllocationAsync(own,
                new BindSalesContractAllocationRequest(version, Guid.NewGuid(), Guid.NewGuid(), "1"), Command(run))));
            Assert.Equal("404 not_found", await RefusalAsync(() => Resolve<SalesInvoiceService>(scope).CreateSubcontractServiceInvoiceAsync(
                new CreateSalesSubcontractServiceInvoiceRequest(hidden.Order, Guid.NewGuid(), Guid.NewGuid()), Command(run))));
        }

        Assert.Equal(before, (await run.EffectsAsync(), await RowsAsync(run)));

        // Its owner binds the same line with the same call.
        await using var first = Person(run, CompanyA, FirstRep);
        var mine = Resolve<SalesContractCommitmentService>(first);
        var bound = await mine.BindAllocationAsync(theirs, new BindSalesContractAllocationRequest(
            (await mine.GetCommitmentAsync(theirs)).Version, hidden.Order, lineId, "1"), Command(run));
        Assert.Equal(hidden.Order, Assert.Single(bound.Commitment.Allocations).OrderId);
    }

    [SqlServerFact]
    public async Task The_order_and_quote_pdf_of_a_hidden_record_answer_like_a_missing_one_over_http()
    {
        // Over HTTP the host's own person asks: "all records" is bound to a catalogued name no synthetic role of this host holds.
        await using var run = await Run.StartAsync(services =>
            services.AddSingleton(new SalesDraftServiceBindings(RecordsAllReadPermission: ErpPermissions.FinancePartyOffsetsPropose)));
        var seed = await SeedAsync(run, CompanyA, "p");
        var hidden = seed.First[0];
        var reader = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.OrdersPriceRead);
        using var client = run.Client(reader, CompanyA);
        var prints = new (string Path, Guid Id)[]
        {
            ("/api/v1/sales/drafts/{0}/pdf", hidden.Order), ("/api/v1/sales/drafts/{0}/contract-pdf", hidden.Order),
            ("/api/v1/sales/quotes/{0}/pdf", hidden.LostQuote),
        };
        foreach (var (path, id) in prints)
        {
            foreach (var asked in new[] { id, Guid.NewGuid() })
            {
                using var response = await client.GetAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, path, asked));
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path} {response.StatusCode} {response.Content.Headers.ContentType}");
                Assert.DoesNotContain("pdf", response.Content.Headers.ContentType?.MediaType ?? "", StringComparison.Ordinal);
            }
        }

        // The same person as the preparer is no longer answered like a missing one.
        var userId = await run.ScalarAsync<Guid>("SELECT TOP (1) UserId FROM [identity].[ExternalIdentities] WHERE Subject = @subject",
            ("@subject", reader));
        await run.ScalarAsync<int>("""
            UPDATE sales.Drafts SET CreatedBy = @actor WHERE Id = @order;
            UPDATE sales.Quotes SET CreatedBy = @actor WHERE Id = @quote;
            SELECT 1;
            """, ("@actor", userId.ToString("D")), ("@order", hidden.Order), ("@quote", hidden.LostQuote));
        foreach (var (path, id) in prints)
        {
            using var response = await client.GetAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, path, id));
            Assert.NotEqual((path, HttpStatusCode.NotFound), (path, response.StatusCode));
        }
    }

    /// <summary>
    /// proje kuralı: nobody changes a record they may not see — every bağlantı commitment command of a contract
    /// hidden from the caller answers exactly like a missing contract (before its version, state or key) and writes nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_hidden_contracts_commitment_commands_answer_like_a_missing_contract_and_write_nothing()
    {
        await using var run = await Run.StartAsync(BindPerson);
        var seed = await SeedAsync(run, CompanyA, "c");
        var hidden = seed.First[0].Contract;
        var facts = new Facts("1", Guid.NewGuid(), Guid.NewGuid());
        var before = await run.EffectsAsync();
        var unequal = new List<string>();
        var notRefused = new List<string>();
        var operations = (from method in typeof(SalesContractCommitmentService).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                          let parameters = method.GetParameters()
                          where parameters.Length > 0 && parameters[0].ParameterType == typeof(Guid) && parameters[0].Name == "contractId"
                              && method.Name != nameof(SalesContractCommitmentService.GetCommitmentAsync)
                          orderby method.Name
                          select method).ToArray();
        foreach (var method in operations)
        {
            var secret = await OutcomeAsync(run, method, hidden, facts);
            var missing = await OutcomeAsync(run, method, Guid.NewGuid(), facts);
            if (secret != missing) unequal.Add($"{method.Name}: {secret} / {missing}");
            if (secret is not "404 not_found") notRefused.Add($"{method.Name}: {secret}");
        }

        Assert.Empty(unequal);
        Assert.Empty(notRefused);
        Assert.Equal(7, operations.Length);
        Assert.Equal(before, await run.EffectsAsync());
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

    // ---- every operation that names an order or a contract -------------------------------------------------------------------------

    /// <summary>
    /// The operations that answer another module or the host, never the asking person (their caller owns the visibility): a name here
    /// needs its reason. Everything else in the assembly that takes such an id is asked by the tests above, a new one included.
    /// </summary>
    private static readonly HashSet<string> SystemPorts =
    [
        // Logistics' shipment gate asks for the order it is loading; the shipping person is not the order's representative.
        "SalesDraftService.EvaluateShipmentRiskGateAsync",
        // The shipped quantity's unit conversion for the Sales services themselves; it answers a number, no record.
        "SalesProductShippedQuantityConversion.ConvertAsync",
    ];

    private sealed record Facts(string Version, Guid LineId, Guid RequestId);

    private static MethodInfo[] PublicOperations() =>
    [
        .. from type in typeof(SalesDraftService).Assembly.GetExportedTypes()
           where type is { IsClass: true, IsAbstract: false }
           from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
           where typeof(Task).IsAssignableFrom(method.ReturnType) && !SystemPorts.Contains($"{type.Name}.{method.Name}")
           orderby type.Name, method.Name
           select method,
    ];

    private static MethodInfo[] Operations(params string[] idNames) =>
        [.. PublicOperations().Where(method => IdParameter(method, idNames) is not null)];

    private static ParameterInfo? IdParameter(MethodInfo method, string[] idNames) =>
        method.GetParameters().FirstOrDefault(parameter => parameter.ParameterType == typeof(Guid) && idNames.Contains(parameter.Name));

    private static string[] OperationsNamingAnOrderInTheBody()
    {
        return [.. PublicOperations().Where(method => method.GetParameters().Any(parameter => parameter.ParameterType.Name.EndsWith("Request",
                StringComparison.Ordinal) && Names(parameter.ParameterType)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}").Distinct().Order(StringComparer.Ordinal)];

        static bool Names(Type type) => type.GetProperties().Any(property =>
            (property.PropertyType == typeof(Guid) && property.Name is "OrderId" or "SalesOrderId" or "DraftId")
            || (property.PropertyType.IsGenericType && property.PropertyType.GetGenericArguments() is [var item]
                && item.Namespace == typeof(SalesInvoiceServiceLineRequest).Namespace && Names(item)));
    }

    private static async Task AssertLikeMissingAsync(Run run, MethodInfo[] operations, Guid hidden, Facts facts, int atLeast,
        string[] otherwiseRefused)
    {
        var unequal = new List<string>();
        var notRefused = new List<string>();
        foreach (var method in operations)
        {
            var secret = await OutcomeAsync(run, method, hidden, facts);
            var missing = await OutcomeAsync(run, method, Guid.NewGuid(), facts);
            var name = $"{method.DeclaringType!.Name}.{method.Name}";
            if (secret != missing) unequal.Add($"{name}: {secret} / {missing}");
            if (secret is not ("404 not_found" or "NotFound")) notRefused.Add($"{name}: {secret}");
        }

        Assert.True(unequal.Count == 0, "Not like a missing one:\n" + string.Join('\n', unequal));
        Assert.True(otherwiseRefused.SequenceEqual(notRefused), "Not refused:\n" + string.Join('\n', notRefused));
        Assert.True(operations.Length >= atLeast, $"{operations.Length}");
    }

    private static async Task<string> OutcomeAsync(Run run, MethodInfo method, Guid record, Facts facts)
    {
        await using var scope = Person(run, CompanyA, SecondRep);
        var id = IdParameter(method, ["draftId", "orderId", "salesOrderId", "contractId"]);
        var arguments = method.GetParameters().Select(parameter => parameter switch
        {
            _ when parameter.Position == id!.Position => record,
            _ when parameter.ParameterType == typeof(Guid) && parameter.Name == "companyId" => CompanyA,
            _ when parameter.ParameterType == typeof(Guid) && parameter.Name is "lineId" or "orderLineId" => facts.LineId,
            _ when parameter.ParameterType == typeof(Guid) && parameter.Name == "requestId" => facts.RequestId,
            _ => WithFacts(WellFormed(method.Name, parameter.ParameterType) ?? Sample(parameter.ParameterType, run, 0), facts),
        }).ToArray();
        try
        {
            var task = (Task)method.Invoke(Resolve(scope, method.DeclaringType!), arguments)!;
            await task;
            var result = task.GetType().GetProperty("Result")!.GetValue(task);
            return result is null ? "NotFound"
                : (result.GetType().GetProperty("State") ?? result.GetType().GetProperty("Outcome"))?.GetValue(result)?.ToString() ?? "answered";
        }
        catch (SalesDraftServiceException refused)
        {
            return $"{refused.Status} {refused.Code}";
        }
    }

    /// <summary>The record's own version and line in a request body, so only the visibility can refuse it.</summary>
    private static object? WithFacts(object? body, Facts facts)
    {
        if (body is null || body.GetType().Namespace != typeof(SalesInvoiceServiceLineRequest).Namespace) return body;
        foreach (var property in body.GetType().GetProperties().Where(property => property.CanWrite))
        {
            if (property.PropertyType == typeof(string) && property.Name == "ExpectedVersion") property.SetValue(body, facts.Version);
            else if (property.Name == "CertificateRequest") property.SetValue(body, null);
            else if (property.PropertyType == typeof(Guid) && property.Name == "CompanyId") property.SetValue(body, CompanyA);
            else if (property.PropertyType == typeof(string) && property.Name == "ActorId") property.SetValue(body, SecondRep);
            else if (property.PropertyType == typeof(Guid) && property.Name is "LineId" or "OrderLineId") property.SetValue(body, facts.LineId);
            else if (property.GetValue(body) is Array items) foreach (var item in items) WithFacts(item, facts);
        }

        return body;
    }

    private static async Task<Guid> ActiveContractAsync(Run run, Seed seed, string actor)
    {
        await using var scope = run.SalesStore(CompanyA);
        var header = (await scope.Store.FindDraftAsync(seed.Order, default))!.Header;
        var key = "vis-contract-" + actor;
        return (await scope.Contracts.StoreContractAsync(run.SalesEnvelope(key, actor), Hash(key), (number, now) =>
            SalesContract.Create(Guid.NewGuid(), CompanyA, number, header.PartyId, header.CompanyAccountId, Money(CompanyA), Day, null,
                [new SalesContractInstallmentInput(Day.AddDays(30), 1500m)], null, null, null, actor, now),
            new("sales.contract.created.v1", "CreateContract", "SENTETIK sözleşme"))).Contract.Id;
    }

    private static async Task<string> RefusalAsync<T>(Func<Task<T>> operation)
    {
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(operation);
        return $"{refused.Status} {refused.Code}";
    }

    private static SalesCommandMetadata Command(Run run) => new("vis-" + Guid.NewGuid().ToString("N"), run.Correlation, null, T0);

    private static async Task<(string Version, Guid LineId)> FactsAsync(Run run, Seed seed)
    {
        await using var scope = Person(run, CompanyA, seed.Actor);
        var detail = await Service(scope).GetDraftDetailAsync(seed.Order);
        return (detail.Draft.Version, Assert.Single(detail.Lines).LineId);
    }

    /// <summary>Every row of the modules' tables: a refusal recorded in any attempt table counts too.</summary>
    private static Task<long> RowsAsync(Run run) => run.ScalarAsync<long>("""
        SELECT SUM(p.rows) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id
        WHERE p.index_id IN (0, 1) AND SCHEMA_NAME(t.schema_id) IN (N'sales', N'logistics', N'inventory', N'audit')
        """);

    private static T Resolve<T>(AsyncServiceScope scope) where T : class => (T)Resolve(scope, typeof(T));

    /// <summary>The host's own instance of the service, by its type or by the contract it is registered under.</summary>
    private static object Resolve(AsyncServiceScope scope, Type type) => Bound(scope.ServiceProvider.GetService(type)
        ?? type.GetInterfaces().Select(contract => scope.ServiceProvider.GetService(contract)).FirstOrDefault(service => service?.GetType() == type)
        ?? throw new InvalidOperationException($"{type.Name} is not composed in the host: say why in SystemPorts or register it."));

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
