using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Host = GoymenERP.Api.IntegrationTests.RecordVisibilityTestHost;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ROL-D60 for every purchasing route that names a record, the printed order included. The routes come from the running host, so a new
/// one is tried without anybody adding it here. The same request, with the real ids of one record's parts, is sent by a representative
/// who does not see it (once with its version, once with a wrong one) and then by the manager. The representative gets the answer of a
/// missing record and nothing is written; the manager gets any other answer, or the request proved nothing. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    /// <summary>Routes that name no existing purchasing record of one person, each with its reason. A stale line here fails too.</summary>
    private static readonly IReadOnlyDictionary<string, string> RoutesWithoutAHiddenRecord = new Dictionary<string, string>
    {
        ["GET additional-costs/references"] = "reference list",
        ["GET references/currencies"] = "reference list",
        ["GET references/products"] = "reference list",
        ["GET service-orders/references"] = "reference list",
        ["GET unordered-acceptances/form-services"] = "reference list",
        ["GET unordered-acceptances/form-suppliers"] = "reference list",
        ["GET unordered-acceptances/form-units"] = "reference list",
        ["GET unordered-acceptances/product-candidates"] = "reference list",
        ["GET goods-receipt-label-codes/availability"] = "says whether a label code is free in the company; names no record",
        ["GET invoices/duplicate-check"] = "asks with a supplier and a document number before a record exists",
        ["POST invoice-imports/reservations"] = "creates; names no earlier record",
        ["POST orders/export"] = "the file of the order list, read by the list's own service page by page",
        ["POST requests/export"] = "the file of the request list, read by the list's own service page by page",
        ["POST orders/"] = "creates; a request the person does not see is refused as an unknown reference (409), pinned below",
        ["POST requests/"] = "creates; names no earlier record",
        ["POST service-orders/"] = "creates; names no earlier record",
        ["POST unordered-acceptances/"] = "creates; names no earlier record",
    };

    /// <summary>The lists, with a query that finds the hidden records.</summary>
    private static readonly IReadOnlyDictionary<string, string> RecordLists = new Dictionary<string, string>
    {
        ["GET goods-receipt-labels"] = "?text=SENTETIK-",
        ["GET invoice-imports/"] = "",
        ["GET invoices/"] = "",
        ["GET invoices/pending-weights"] = "",
        ["GET orders/"] = "",
        ["GET requests/"] = "",
        ["GET service-orders/"] = "",
        ["GET supplier-return-invoices/"] = "",
        ["GET supplier-return-invoices/awaiting"] = "",
    };

    /// <summary>Requests that name an invoice and, beside it, an order, a receipt, a decision on a receipt or a second invoice.</summary>
    private static readonly string[] RoutesOfAnInvoiceAndAnotherRecord =
    [
        "POST invoices/{id:guid}/matching", "POST invoices/{id:guid}/closure", "POST invoices/{id:guid}/correction-link", "POST invoices/{id:guid}/correction-settlement",
        "POST invoices/{id:guid}/unordered-matching", "POST invoices/{id:guid}/unordered-service-matching", "POST invoices/{id:guid}/unordered-mixed-matching",
        "POST unordered-commercial-reviews/", "POST unordered-commercial-reviews/preview",
    ];

    /// <summary>Holds every purchasing name except "all records" and recorded nothing.</summary>
    private const string Stranger = "0a1b2c3d-0000-4000-8000-000000000004";

    [SqlServerFact]
    public async Task Every_purchasing_route_that_names_a_record_answers_a_person_who_does_not_see_it_like_a_missing_one()
    {
        await using var run = await Run.StartAsync(configureHost: BindPerson);
        var records = await SeedHiddenRecordsAsync(run);
        var routes = run.Factory.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().Distinct()
            .Where(route => route.RoutePattern.RawText!.StartsWith("/api/v1/purchasing/", StringComparison.Ordinal))
            .OrderBy(NameOf, StringComparer.Ordinal).ToArray();
        Assert.Empty(RoutesWithoutAHiddenRecord.Keys.Concat(RecordLists.Keys).Except(routes.Select(NameOf)));
        var probed = routes.Where(route => !RoutesWithoutAHiddenRecord.ContainsKey(NameOf(route)) && !RecordLists.ContainsKey(NameOf(route))).ToArray();
        var before = await RowsAsync(run);
        var wrong = new List<string>();
        foreach (var route in probed)
        {
            foreach (var version in new[] { true, false })
            {
                var (status, text) = await SendAsync(run, route, records, CompanyA, Stranger, version);
                if ((status, text) != (404, "")) wrong.Add($"{NameOf(route)} ({(version ? "its" : "a wrong")} version): {status} {text}");
            }
        }

        // A list says the same as in a company without records: no item, no total, no further page.
        foreach (var route in routes.Where(route => RecordLists.ContainsKey(NameOf(route))))
        {
            var hidden = await SendAsync(run, route, records, CompanyA, Stranger, true);
            var none = await SendAsync(run, route, records, CompanyB, Stranger, true);
            var all = await SendAsync(run, route, records, CompanyA, Host.Manager, true);
            if (hidden.Status != 200 || hidden.Text != none.Text.Replace(CompanyB.ToString(), CompanyA.ToString(), StringComparison.Ordinal))
                wrong.Add($"{NameOf(route)}: {hidden.Status} {hidden.Text}");
            if (all.Text == hidden.Text) wrong.Add($"{NameOf(route)}: the manager finds no record either: {all.Status} {all.Text}");
        }

        Assert.Equal(before, await RowsAsync(run));
        foreach (var route in probed)
        {
            // Proof that the request reaches the record: the manager is told something else at least once (a part of it may be missing here).
            var answers = new List<(int Status, string Text)>();
            foreach (var version in new[] { false, true }) answers.Add(await SendAsync(run, route, records, CompanyA, Host.Manager, version));
            if (answers.All(answer => answer.Status == 404)) wrong.Add($"{NameOf(route)}: the request proves nothing, the manager got {string.Join(", ", answers)}");
        }

        // A visible invoice is no way into a hidden record: the same requests on the representative's own invoice still name somebody else's parts.
        var own = await RecordOnlyAsync(run, recorder: Stranger);
        var crossed = new HiddenRecords(records.ByRoute.ToDictionary(pair => pair.Key, pair => pair.Key is not ("invoices" or "unordered-commercial-reviews") ? pair.Value
            : new Dictionary<string, object>(pair.Value) { [pair.Key == "invoices" ? "id" : "invoiceId"] = own, ["version"] = pair.Key == "invoices" ? 1L : pair.Value["version"] }));
        var routesOfTwoRecords = probed.Where(route => RoutesOfAnInvoiceAndAnotherRecord.Contains(NameOf(route))).ToArray();
        Assert.Equal(RoutesOfAnInvoiceAndAnotherRecord.Order(StringComparer.Ordinal), routesOfTwoRecords.Select(NameOf).Order(StringComparer.Ordinal));
        before = await RowsAsync(run);
        foreach (var route in routesOfTwoRecords)
        {
            foreach (var version in new[] { true, false })
            {
                var (status, text) = await SendAsync(run, route, crossed, CompanyA, Stranger, version);
                if ((status, text) != (404, "")) wrong.Add($"{NameOf(route)} (own invoice, {(version ? "its" : "a wrong")} version): {status} {text}");
            }
        }

        Assert.Equal(before, await RowsAsync(run));
        foreach (var route in routesOfTwoRecords)
        {
            var answers = new List<(int Status, string Text)>();
            foreach (var version in new[] { false, true }) answers.Add(await SendAsync(run, route, crossed, CompanyA, Host.Manager, version));
            if (answers.All(answer => answer.Status == 404)) wrong.Add($"{NameOf(route)}: the crossed request proves nothing, the manager got {string.Join(", ", answers)}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(probed.Length > 100, $"{probed.Length}");
    }

    private static string NameOf(RouteEndpoint route) =>
        $"{route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]} {route.RoutePattern.RawText!["/api/v1/purchasing/".Length..]}";

    /// <summary>One record of each kind with its parts, by the names the contracts use.</summary>
    private sealed record HiddenRecords(IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> ByRoute);

    private static async Task<HiddenRecords> SeedHiddenRecordsAsync(Run run)
    {
        var seed = await SeedVisibilityAsync(run, CompanyA);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 80m);
        await AcknowledgeOriginalAsync(run, invoice.Id);
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m);
        var document = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), invoice.Id, new(Guid.NewGuid(), 1, invoice.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 1m, 1.25m)]), "hidden-return-invoice")).Invoice!;
        var service = ServiceDraft(run);
        await using (var scope = ServiceScope(run, CompanyA))
            _ = await scope.Store.WriteAsync(service.OrderId, PurchaseServiceOrderCommandsV1.Create, run.Envelope("hidden-service"), Hash("hidden-service"),
                "SENTETIK hizmet", (_, _) => Task.FromResult(service), _ => Task.CompletedTask, default);
        Guid import;
        await using (var scope = run.Store(CompanyA))
            import = (await ((IPurchaseInvoiceImportReservationStoreV1)scope.Store).ReserveAsync(run.Envelope("hidden-import") with
                { PermissionCode = PurchaseIncomingInvoicePermissionNamesV1.Import }, _ => Task.CompletedTask)).Reservation.Id;
        var unordered = UnorderedSqlRequest(false);
        var unorderedService = UnorderedSqlRequest(true);
        foreach (var request in new[] { unordered, unorderedService })
        {
            await using var scope = UnorderedSqlScope(run, CompanyA);
            await RecordUnordered(scope, request, UnorderedEnvelope(run, "hidden-unordered-" + request.AcceptanceId));
        }

        // A decision on each of the two: only which receipt it names matters here, so the goods need no stock of their own.
        var (control, review) = (Guid.NewGuid(), Guid.NewGuid());
        await run.ExecuteAsync("""
            ALTER TABLE purchasing.UnorderedCommercialReviews NOCHECK CONSTRAINT ALL;
            INSERT purchasing.UnorderedServiceControls (CompanyId, ControlId, AcceptanceId, AcceptanceLineId, AcceptanceVersion, KeyHash, RequestHash, RecordJson, RecordHash, ActorId, CorrelationId)
            VALUES (@company, @control, @service, @serviceLine, 1, REPLICATE('a', 64), REPLICATE('a', 64), N'{}', REPLICATE('a', 64), N'SENTETIK', N'SENTETIK');
            INSERT purchasing.UnorderedCommercialReviews (CompanyId, ReviewId, InvoiceId, InvoiceLineId, InvoiceVersion, AcceptanceId, AcceptanceLineId, AcceptanceVersion,
                KeyHash, RequestHash, RecordJson, RecordHash, ActorId, CorrelationId)
            VALUES (@company, @review, @invoice, @invoiceLine, 1, @goods, @goodsLine, 1, REPLICATE('a', 64), REPLICATE('a', 64), N'{}', REPLICATE('a', 64), N'SENTETIK', N'SENTETIK');
            """, ("@company", CompanyA), ("@control", control), ("@service", unorderedService.AcceptanceId), ("@serviceLine", unorderedService.AcceptanceLineId),
            ("@review", review), ("@invoice", invoice.Id), ("@invoiceLine", invoice.Lines[0].Id), ("@goods", unordered.AcceptanceId), ("@goodsLine", unordered.AcceptanceLineId));

        // A coil weight, a price, a joint closure and a future allocation that wait for somebody's decision.
        var coils = await WeighedPiecesAsync(run, 12_000m, "4");
        var weighed = await PartialAsync(run, coils, 1m, 150_000m, hour: 1, sameWeight: false);
        await AnswerWeightAsync(run, weighed, coils.Match.AcceptanceId, "0", new(true, 5_000m, Reason: "SENTETIK irsaliye"));
        // That set-up prices pieces by the kilogram directly in the table; the order itself must stay readable for the lists.
        await run.ExecuteAsync("UPDATE l SET UnitIsKilogram = o.UnitIsKilogram, UnitPrice = o.UnitPrice, PriceUnitId = o.PriceUnitId "
            + "FROM purchasing.PurchaseOrderLines l CROSS JOIN purchasing.PurchaseOrderLines o WHERE l.LineId = @line AND o.LineId = @other",
            ("@line", coils.Match.OrderLineId), ("@other", receipt.Match.OrderLineId));
        var unpriced = await InvoiceRateReceiptAsync(run, ordered: 20m, accepted: "20");
        var price = await AskPriceAsync(run, unpriced.OrderId, (await RevisionsAsync(run, PriceAsker, unpriced.OrderId)).OrderVersion, "hidden-price", unpriced.OrderLineId);
        var (joint, _, _) = await SixReceivedFourSlitAsync(run, otherSheet: 5m);
        var materials = new UnreturnedMaterials();
        var closure = await RequestAsync(run, joint, await JointAsync(run, run.Actor, materials, x => x.GetJointClosureAsync(joint.Parent.Order.Id)), "hidden-closure",
            joint.Parent.Order.Lines[0].Id, materials);
        var allocation = await SeedRevisionAllocationAsync(run, unpriced.OrderId, unpriced.OrderLineId, await OrderVersionAsync(unpriced.OrderId));

        var draftLine = await run.ScalarAsync<Guid>("SELECT LineId FROM purchasing.PurchaseOrderLines WHERE OrderId=@id", ("@id", seed.First.Order));
        return new(new Dictionary<string, IReadOnlyDictionary<string, object>>
        {
            ["orders"] = new Dictionary<string, object>
            {
                ["id"] = receipt.Match.OrderId, ["lineId"] = receipt.Match.OrderLineId, ["acceptanceId"] = receipt.Match.AcceptanceId,
                ["returnId"] = returned.ReturnId, ["serviceOrderId"] = service.OrderId, ["unitPrice"] = "1", ["goodsAcceptanceId"] = receipt.Match.AcceptanceId, ["sourceBlock"] = "Free", ["kind"] = "Investment",
                ["step"] = "GeneralManager", ["approved"] = true, ["version"] = await OrderVersionAsync(receipt.Match.OrderId),
            },
            ["orders/{id:guid}/future-allocations/{"] = new Dictionary<string, object> { ["id"] = unpriced.OrderId, ["allocationId"] = allocation, ["version"] = 1L },
            ["orders/{id:guid}/joint-closures/{"] = new Dictionary<string, object> { ["id"] = joint.Parent.Order.Id, ["closureId"] = closure.ClosureId, ["version"] = 1L },
            ["orders/{id:guid}/revisions/{"] = new Dictionary<string, object> { ["id"] = unpriced.OrderId, ["revisionId"] = price.RevisionId, ["version"] = 1L },
            ["invoices/{id:guid}/weight-shares"] = new Dictionary<string, object> { ["id"] = weighed.Id, ["invoiceLineId"] = weighed.Lines[0].Id,
                ["goodsAcceptanceId"] = coils.Match.AcceptanceId, ["version"] = 1L, ["sameWeight"] = true },
            ["orders/{id:guid}/goods-receipt-batches"] = new Dictionary<string, object> { ["id"] = seed.First.Order, ["lineId"] = draftLine, ["batchId"] = seed.First.Batch, ["version"] = 1L },
            ["requests"] = new Dictionary<string, object> { ["id"] = seed.First.Request, ["version"] = 3L },
            ["invoices"] = new Dictionary<string, object> { ["id"] = invoice.Id, ["lineId"] = invoice.Lines[0].Id, ["version"] = 3L,
                ["orderId"] = receipt.Match.OrderId, ["orderLineId"] = receipt.Match.OrderLineId, ["acceptanceId"] = receipt.Match.AcceptanceId,
                ["purchaseOrderId"] = receipt.Match.OrderId, ["goodsAcceptanceId"] = receipt.Match.AcceptanceId, ["supplierReturnId"] = returned.ReturnId,
                ["correctedInvoiceId"] = invoice.Id, ["controlId"] = control, ["reviewId"] = review },
            ["supplier-return-invoices"] = new Dictionary<string, object> { ["id"] = document.Id, ["version"] = document.Version, ["originalInvoiceId"] = invoice.Id },
            ["service-orders"] = new Dictionary<string, object> { ["id"] = service.OrderId, ["lineId"] = service.Lines[0].LineId, ["version"] = 1L },
            ["additional-costs"] = new Dictionary<string, object> { ["orderId"] = receipt.Match.OrderId, ["acceptanceId"] = receipt.Match.AcceptanceId, ["version"] = 0L, ["kind"] = 1 },
            ["invoice-imports"] = new Dictionary<string, object> { ["id"] = import, ["version"] = 1L, ["expectedInvoiceVersion"] = "0" },
            ["unordered-acceptances"] = new Dictionary<string, object> { ["acceptanceId"] = unordered.AcceptanceId, ["acceptanceLineId"] = unordered.AcceptanceLineId, ["version"] = 1L },
            ["unordered-service-controls"] = new Dictionary<string, object> { ["acceptanceId"] = unorderedService.AcceptanceId, ["lineId"] = unorderedService.AcceptanceLineId,
                ["expectedAcceptanceVersion"] = "1", ["acceptanceLineId"] = unorderedService.AcceptanceLineId, ["version"] = 0L },
            ["unordered-commercial-reviews"] = new Dictionary<string, object> { ["acceptanceId"] = unordered.AcceptanceId, ["acceptanceLineId"] = unordered.AcceptanceLineId,
                ["invoiceId"] = invoice.Id, ["invoiceLineId"] = invoice.Lines[0].Id, ["version"] = 0L, ["expectedAcceptanceVersion"] = "1", ["expectedInvoiceVersion"] = "1" },
        });

        Task<long> OrderVersionAsync(Guid id) => run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", id));
    }

    /// <summary>Every row of the modules' own tables; an attempt, an audit entry or an event that was left behind is one more.</summary>
    private static Task<long> RowsAsync(Run run) => run.ScalarAsync<long>("""
        SELECT SUM(p.rows) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id JOIN sys.schemas s ON s.schema_id = t.schema_id
        WHERE p.index_id IN (0, 1) AND s.name IN (N'purchasing', N'inventory', N'audit', N'work', N'finance', N'documents')
        """);

    /// <summary>Runs the route's own delegate: binding, filters, handler and error mapping, without the sign-in in front of them.</summary>
    private static async Task<(int Status, string Text)> SendAsync(Run run, RouteEndpoint route, HiddenRecords records, Guid company, string actor, bool itsVersion)
    {
        var path = route.RoutePattern.RawText!["/api/v1/purchasing/".Length..];
        if (!records.ByRoute.TryGetValue(records.ByRoute.Keys.Where(key => path.StartsWith(key, StringComparison.Ordinal)).MaxBy(key => key.Length) ?? "", out var parts))
            parts = new Dictionary<string, object> { ["version"] = 0L };
        var version = itsVersion || Equals(parts["version"], 0L) ? parts["version"].ToString()! : "999"; // 0: the request creates.
        await using var scope = Person(run, company, actor);
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor)], "SENTETIK"));
        http.Request.Method = route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0];
        http.Request.Path = "/api/v1/purchasing/" + path;
        http.Request.Headers["Idempotency-Key"] = "hidden-" + Guid.NewGuid().ToString("N");
        http.Response.Body = new MemoryStream();
        http.SetEndpoint(route);
        foreach (var name in route.RoutePattern.Parameters.Select(parameter => parameter.Name))
            http.Request.RouteValues[name] = parts.GetValueOrDefault(name)?.ToString() ?? Guid.NewGuid().ToString();
        foreach (var parameter in route.Metadata.GetMetadata<MethodInfo>()!.GetParameters().Where(parameter => !parameter.ParameterType.IsValueType
            && scope.ServiceProvider.GetRequiredService<IServiceProviderIsService>().IsService(parameter.ParameterType)))
            _ = Host.Bound(scope.ServiceProvider.GetRequiredService(parameter.ParameterType));
        http.Request.QueryString = new(RecordLists.GetValueOrDefault(NameOf(route)) ?? NameOf(route)[(NameOf(route).LastIndexOf('/') + 1)..] switch
        {
            "candidates" when http.Request.Method == "GET" => $"?originalInvoiceId={parts.GetValueOrDefault("originalInvoiceId")}",
            "unordered-match-options" or "unordered-service-match-options" or "mixed-approval-preview" or "service-price-revision-preview" => $"?expectedVersion={version}",
            "supplier-return-lineage-preview" => $"?sourceLabelId={Guid.NewGuid()}&quantityKg=1",
            _ => "",
        });
        if (route.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType is { } type && type != typeof(void))
        {
            var options = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
            var body = JsonSerializer.SerializeToUtf8Bytes(Named(type, "", parts, version, 0), type, options);
            http.Request.ContentType = "application/json";
            http.Request.ContentLength = body.Length;
            http.Request.Body = new MemoryStream(body);
        }

        try
        {
            await route.RequestDelegate!(http);
        }
        catch (PurchasingServiceException refused)
        {
            return (refused.Status, refused.Code);
        }

        // A missing record's answer says nothing else: any further member of the problem is part of what is compared.
        http.Response.Body.Position = 0;
        var text = await new StreamReader(http.Response.Body, Encoding.UTF8).ReadToEndAsync();
        if (http.Response.StatusCode < 400 || text.Length == 0) return (http.Response.StatusCode, text.Length == 0 ? "no body" : text);
        using var problem = JsonDocument.Parse(text);
        return (http.Response.StatusCode, string.Join(' ', problem.RootElement.EnumerateObject()
            .Where(member => member.Name is not ("type" or "title" or "status" or "traceId")).Select(member => $"{member.Name}={member.Value}")));
    }

    /// <summary>A well-formed value for one named part of a request: the record's own id or version where the name asks for one.</summary>
    private static object? Named(Type type, string name, IReadOnlyDictionary<string, object> parts, string version, int depth)
    {
        var key = name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
        if (parts.TryGetValue(key, out var given) && type.IsInstanceOfType(given)) return given;
        if (type == typeof(DateTimeOffset)) return T0;
        if (type == typeof(string) && key.Contains("sha256", StringComparison.OrdinalIgnoreCase)) return new string('a', 64);
        if (type == typeof(string) && key.EndsWith("version", StringComparison.OrdinalIgnoreCase)) return version;
        if (type == typeof(Guid)) return Part(key) ?? Guid.NewGuid();
        if (type == typeof(Guid?)) return Part(key);
        if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var element = type.GetGenericArguments()[0];
            var items = Array.CreateInstance(element, 1);
            items.SetValue(Named(element, element == typeof(Guid) && key.EndsWith("Ids", StringComparison.Ordinal) ? key[..^1] : "", parts, version, depth + 1), 0);
            return items;
        }

        if (type.IsClass && type != typeof(string) && !type.IsAbstract && depth < 5 && type.Namespace!.StartsWith("GoymenERP", StringComparison.Ordinal))
        {
            var constructor = type.GetConstructors().OrderByDescending(x => x.GetParameters().Length).First();
            return constructor.Invoke([.. constructor.GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : Named(x.ParameterType, x.Name!, parts, version, depth + 1))]);
        }

        return Host.Sample(type, Day, _ => null, depth);

        Guid? Part(string wanted) => parts.TryGetValue(wanted, out var own) && own is Guid id ? id : null;
    }
}
