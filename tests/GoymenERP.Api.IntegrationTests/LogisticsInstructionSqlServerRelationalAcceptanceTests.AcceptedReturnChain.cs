using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    // SAT-D554 and SAT-D546 end to end: real Logistics, Inventory and Sales on one database, no fake warehouse answer.
    [SqlServerFact]
    public async Task A_return_invoice_takes_only_what_the_warehouse_accepted_and_the_rejected_part_goes_back_once_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-RETURN-CHAIN", instructed: 1000m, loaded: 1000m, balance: 2000m,
            allocated: 1000m);
        var requester = await run.GrantAsync("SYN-CHAIN-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.DeliveriesRecord, LogisticsPermissionManifestV1.CustomerReturnsRequest,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        var decider = await run.GrantAsync("SYN-CHAIN-DECIDER", CompanyA,
            LogisticsPermissionManifestV1.CustomerReturnsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        var inspector = await run.GrantAsync("SYN-CHAIN-INSPECTOR", CompanyA, ErpPermissions.InventoryStockCountApprove,
            ErpPermissions.InventoryBalancesRead);
        var preparer = await run.GrantAsync("SYN-CHAIN-SALES", CompanyA, SalesPermissionManifestV1.ReturnsWrite,
            SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead);
        var approver = await run.GrantAsync("SYN-CHAIN-SALES-APPROVER", CompanyA, SalesPermissionManifestV1.ReturnsApprove,
            SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead);
        var users = new[] { decider, inspector, preparer, approver };
        // Product B travels in the same load; the warehouse takes all of it back.
        var other = await SeedHostedShipmentAsync(run, "SYN-RETURN-CHAIN-B", instructed: 1000m, loaded: 1000m, balance: 2000m,
            allocated: 1000m);
        WebApplicationFactory<Program> HostFor(HostedShipmentFixture of) =>
            HostedShipmentHost(run, of, new HostedAllocationReads(of), requester).WithWebHostBuilder(builder =>
            {
                for (var index = 0; index < users.Length; index++)
                {
                    builder.UseSetting($"BootstrapIdentity:Users:{8 + index}:UserId", users[index]);
                    builder.UseSetting($"BootstrapIdentity:Users:{8 + index}:DisplayName", "Synthetic chain user " + index);
                }
            });
        await using var host = HostFor(fixture);
        await using var otherHost = HostFor(other);
        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        using var salesClient = HostedClientFor(host, preparer, CompanyA);
        using var salesApproverClient = HostedClientFor(host, approver, CompanyA);

        // Shipped 1000 kg of each, all of it comes back; of A the warehouse accepts 700 and rejects 300.
        var (shipmentA, returnId) = await ShipAndReturnAsync(host, fixture, "A", "700", "300", requester, decider, inspector);
        var (shipmentB, _) = await ShipAndReturnAsync(otherHost, other, "B", "1000", "0", requester, decider, inspector);
        var (invoiceId, invoiceLines) = await SeedFinalizedInvoiceAsync(run, (shipmentA, fixture.ProductId),
            (shipmentB, other.ProductId));
        var (lineA, lineB) = (invoiceLines[0], invoiceLines[1]);

        // Sales: one return invoice per step, over the real host with the real warehouse read.
        async Task<(HttpStatusCode Status, string Body)> ReturnInvoice(string number, Guid shipmentId,
            params CreateSalesCustomerReturnLineRequest[] lines)
        {
            using var created = await SendCommandAsync(salesClient, SalesEndpoints.CustomerReturnsPath + "/", "chain-create-" + number,
                new CreateSalesCustomerReturnRequest(invoiceId, "IADE-SENTETIK-" + number, Day, lines, shipmentId));
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            var path = created.Headers.Location!.AbsolutePath;
            using (var submitted = await SendCommandAsync(salesClient, path + "/submission", "chain-submit-" + number,
                new SalesDraftStateCommandRequest("1")))
            {
                Assert.True(submitted.IsSuccessStatusCode, await submitted.Content.ReadAsStringAsync());
            }

            using var decided = await SendCommandAsync(salesApproverClient, path + "/approval", "chain-approve-" + number,
                new SalesDraftStateCommandRequest("2"));
            var body = await decided.Content.ReadAsStringAsync();
            if (!decided.IsSuccessStatusCode)
            {
                using var closed = await SendCommandAsync(salesApproverClient, path + "/rejection", "chain-reject-" + number,
                    new SalesDraftStateCommandRequest("2"));
                Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync());
            }

            return (decided.StatusCode, body);
        }

        const string Exceeded = SalesAcceptedReturnProblemCodesV1.Exceeded;
        static void Stopped((HttpStatusCode Status, string Body) answer) =>
            Assert.True(answer.Status == HttpStatusCode.Conflict && answer.Body.Contains(Exceeded, StringComparison.Ordinal), answer.Body);
        static void Passed((HttpStatusCode Status, string Body) answer) => Assert.True(answer.Status == HttpStatusCode.OK, answer.Body);

        // B's full acceptance never covers A's rejected 300 kg.
        Stopped(await ReturnInvoice("A-1000", shipmentA, new CreateSalesCustomerReturnLineRequest(lineA, "1000")));
        Passed(await ReturnInvoice("A-700", shipmentA, new CreateSalesCustomerReturnLineRequest(lineA, "700")));
        Stopped(await ReturnInvoice("A-1", shipmentA, new CreateSalesCustomerReturnLineRequest(lineA, "1")));
        Passed(await ReturnInvoice("B-1000", shipmentB, new CreateSalesCustomerReturnLineRequest(lineB, "1000")));
        Stopped(await ReturnInvoice("B-1", shipmentB, new CreateSalesCustomerReturnLineRequest(lineB, "1")));

        // The rejected 300 kg go back to the customer: blocked stock falls once and no money record appears.
        Task<decimal> Blocked() => run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @id AND Block = @block",
            ("@id", fixture.LabelId), ("@block", (int)BlockState.Blocked));
        Task<long> MoneyRows() => run.ScalarAsync<long>("""
            SELECT COALESCE(SUM(p.rows), 0) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id
            WHERE p.index_id IN (0, 1) AND SCHEMA_NAME(t.schema_id) IN (N'finance', N'sales')
            """);
        Assert.Equal(300m, await Blocked());
        var money = await MoneyRows();
        var sendBack = new RecordCustomerReturnSendBackV1(Guid.NewGuid(), "300", "Sentetik geri gonderme.", T0.AddMinutes(13));
        var sendBackPath = $"/api/v1/logistics/customer-returns/{returnId:D}/send-backs";
        using (var sent = await SendCommandAsync(decisionClient, sendBackPath, "SYN-CHAIN-SEND-BACK", sendBack))
        {
            Assert.True(sent.StatusCode == HttpStatusCode.Created, await sent.Content.ReadAsStringAsync());
        }

        const string movements = "SELECT COUNT(*) FROM inventory.Movements";
        var afterSend = await run.ScalarAsync<int>(movements);
        using (var replay = await SendCommandAsync(decisionClient, sendBackPath, "SYN-CHAIN-SEND-BACK", sendBack))
        {
            Assert.True(replay.IsSuccessStatusCode, await replay.Content.ReadAsStringAsync());
        }

        Assert.Equal((afterSend, 0m, money), (await run.ScalarAsync<int>(movements), await Blocked(), await MoneyRows()));
    }

    // The same chain for goods sold by the piece: 10 pieces of 200 kg return and 1 piece of 20 kg is accepted, so the
    // limit is 1 and never 20. Light goods, 10 pieces of 5 kg all accepted, are not stopped at 5.
    [SqlServerFact]
    public async Task A_return_invoice_of_goods_sold_by_the_piece_is_limited_by_accepted_pieces_not_kilograms_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-RETURN-PIECES", pieces: 10, loaded: 200m, balance: 400m, allocated: 200m,
            pieceLine: 10);
        var light = await SeedHostedShipmentAsync(run, "SYN-RETURN-LIGHT", pieces: 10, loaded: 5m, balance: 10m, allocated: 5m,
            pieceLine: 10);
        var users = await ChainUsersAsync(run, "SYN-PIECE-CHAIN");
        await using var host = ChainHost(run, fixture, users);
        await using var lightHost = ChainHost(run, light, users);
        var (heavyShipment, _) = await ShipAndReturnAsync(host, fixture, "HEAVY", "20", "180", users[0], users[1], users[2], (10, "200", 1, 9));
        var (lightShipment, _) = await ShipAndReturnAsync(lightHost, light, "LIGHT", "5", "0", users[0], users[1], users[2], (10, "5", 10, 0));
        var (invoiceId, lines) = await SeedFinalizedInvoiceAsync(run, PieceUnit, 10m, (heavyShipment, fixture.ProductId),
            (lightShipment, light.ProductId));

        // The nine rejected pieces are not credited, the accepted one is, and nothing is left afterwards.
        await DecideReturnInvoicesAsync(host, users, invoiceId,
            ("H10", lines[0], heavyShipment, "10", HttpStatusCode.Conflict), ("H1", lines[0], heavyShipment, "1", HttpStatusCode.OK),
            ("H1B", lines[0], heavyShipment, "1", HttpStatusCode.Conflict), ("L10", lines[1], lightShipment, "10", HttpStatusCode.OK));
    }

    // Open question (weighbridge difference): 1000 kg were delivered and invoiced as 1010 kg. The warehouse can accept at most the
    // delivered 1000, so the full 1010 kg return invoice and the last 10 kg both wait; no tolerance is applied here.
    [SqlServerFact]
    public async Task A_return_invoice_of_the_weighbridge_excess_over_the_delivered_quantity_waits_without_a_tolerance_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-RETURN-EXCESS", instructed: 1000m, loaded: 1000m, balance: 2000m,
            allocated: 1000m);
        var users = await ChainUsersAsync(run, "SYN-EXCESS-CHAIN");
        await using var host = ChainHost(run, fixture, users);
        var (shipment, _) = await ShipAndReturnAsync(host, fixture, "EXCESS", "1000", "0", users[0], users[1], users[2]);
        var (invoiceId, lines) = await SeedFinalizedInvoiceAsync(run, KgUnit, 1010m, (shipment, fixture.ProductId));

        await DecideReturnInvoicesAsync(host, users, invoiceId, ("X1010", lines[0], shipment, "1010", HttpStatusCode.Conflict),
            ("X1000", lines[0], shipment, "1000", HttpStatusCode.OK), ("X10", lines[0], shipment, "10", HttpStatusCode.Conflict));
    }

    // A plate sold by the kilogram: 792 weighed kg invoiced at 25 is 19.800; 157 kg of it come back and are accepted, 157 x 25 = 3.925.
    [SqlServerFact]
    public async Task A_return_of_157_kg_at_25_from_an_invoice_of_792_kg_is_3925_and_one_more_kilogram_waits_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-RETURN-PLATE", instructed: 792m, loaded: 792m, balance: 1000m,
            allocated: 792m);
        var users = await ChainUsersAsync(run, "SYN-PLATE-CHAIN");
        await using var host = ChainHost(run, fixture, users);
        var (shipment, _) = await ShipAndReturnAsync(host, fixture, "PLATE", "157", "0", users[0], users[1], users[2],
            kilograms: ("792", "157"));
        var (invoiceId, lines) = await SeedFinalizedInvoiceAsync(run, KgUnit, 792m, (shipment, fixture.ProductId));
        Assert.Equal(19_800m, await run.ScalarAsync<decimal>("SELECT NetAmount FROM sales.InvoiceLines WHERE InvoiceId = @id", ("@id", invoiceId)));

        await DecideReturnInvoicesAsync(host, users, invoiceId, ("P158", lines[0], shipment, "158", HttpStatusCode.Conflict),
            // A return has no amount to type: the smallest step over 3.925 is one gram, before and after the accepted 157 kg.
            ("P157G", lines[0], shipment, "157.001", HttpStatusCode.Conflict), ("P157", lines[0], shipment, "157", HttpStatusCode.OK),
            ("P1G", lines[0], shipment, "0.001", HttpStatusCode.Conflict), ("P1", lines[0], shipment, "1", HttpStatusCode.Conflict));
        Assert.Equal(3_925m, await run.ScalarAsync<decimal>(
            "SELECT NetAmount FROM sales.CustomerReturns WHERE OriginalInvoiceId = @id AND CustomerDocumentNo = N'IADE-SENTETIK-P157'",
            ("@id", invoiceId)));
    }

    /// <summary>Requester, decider, warehouse inspector, return invoice preparer and its approver.</summary>
    private static async Task<string[]> ChainUsersAsync(Run run, string prefix) =>
    [
        await run.GrantAsync(prefix + "-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.WeighingsRecord, LogisticsPermissionManifestV1.DeliveriesRecord,
            LogisticsPermissionManifestV1.CustomerReturnsRequest, ErpPermissions.InventoryPhysicalAllocationWrite),
        await run.GrantAsync(prefix + "-DECIDER", CompanyA, LogisticsPermissionManifestV1.CustomerReturnsDecision,
            ErpPermissions.InventoryPhysicalAllocationWrite),
        await run.GrantAsync(prefix + "-INSPECTOR", CompanyA, ErpPermissions.InventoryStockCountApprove, ErpPermissions.InventoryBalancesRead),
        await run.GrantAsync(prefix + "-SALES", CompanyA, SalesPermissionManifestV1.ReturnsWrite, SalesPermissionManifestV1.ReturnsRead,
            SalesPermissionManifestV1.OrdersPriceRead),
        await run.GrantAsync(prefix + "-SALES-APPROVER", CompanyA, SalesPermissionManifestV1.ReturnsApprove,
            SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead),
    ];

    private static WebApplicationFactory<Program> ChainHost(Run run, HostedShipmentFixture fixture, string[] users) =>
        HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), users[0]).WithWebHostBuilder(builder =>
        {
            for (var index = 1; index < users.Length; index++)
            {
                builder.UseSetting($"BootstrapIdentity:Users:{7 + index}:UserId", users[index]);
                builder.UseSetting($"BootstrapIdentity:Users:{7 + index}:DisplayName", "Synthetic chain user " + index);
            }
        });

    /// <summary>One return invoice per step over the real host; a stopped one is closed so that it holds nothing.</summary>
    private static async Task DecideReturnInvoicesAsync(WebApplicationFactory<Program> host, string[] users, Guid invoiceId,
        params (string Step, Guid LineId, Guid ShipmentId, string Quantity, HttpStatusCode Expected)[] steps)
    {
        using var salesClient = HostedClientFor(host, users[3], CompanyA);
        using var approverClient = HostedClientFor(host, users[4], CompanyA);
        foreach (var (step, line, shipmentId, quantity, expected) in steps)
        {
            using var created = await SendCommandAsync(salesClient, SalesEndpoints.CustomerReturnsPath + "/", "chain-create-" + step,
                new CreateSalesCustomerReturnRequest(invoiceId, "IADE-SENTETIK-" + step, Day,
                    [new CreateSalesCustomerReturnLineRequest(line, quantity)], shipmentId));
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            var path = created.Headers.Location!.AbsolutePath;
            using var submitted = await SendCommandAsync(salesClient, path + "/submission", "chain-submit-" + step,
                new SalesDraftStateCommandRequest("1"));
            Assert.True(submitted.IsSuccessStatusCode, await submitted.Content.ReadAsStringAsync());
            using var decided = await SendCommandAsync(approverClient, path + "/approval", "chain-approve-" + step,
                new SalesDraftStateCommandRequest("2"));
            var body = await decided.Content.ReadAsStringAsync();
            Assert.True(decided.StatusCode == expected, step + ": " + body);
            if (expected == HttpStatusCode.OK) continue;
            Assert.Contains(SalesAcceptedReturnProblemCodesV1.Exceeded, body, StringComparison.Ordinal);
            using var closed = await SendCommandAsync(approverClient, path + "/rejection", "chain-reject-" + step,
                new SalesDraftStateCommandRequest("2"));
            Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync());
        }
    }

    /// <summary>Ships 1000 kg, returns all of it and has the warehouse accept and reject the given parts, over the real host.</summary>
    private static async Task<(Guid ShipmentId, Guid ReturnId)> ShipAndReturnAsync(WebApplicationFactory<Program> host,
        HostedShipmentFixture fixture, string tag, string acceptedKg, string rejectedKg, string requester, string decider,
        string inspector, (int Count, string Kg, int Accepted, int Rejected)? pieces = null, (string Shipped, string Returned)? kilograms = null)
    {
        var amount = pieces is { } counted ? counted.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : kilograms?.Shipped ?? "1000";
        using var client = HostedClientFor(host, requester, CompanyA);
        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        using var inspectorClient = HostedClientFor(host, inspector, CompanyA);
        var shipment = CreateHostedShipmentRequest(fixture, "1", "chain-ship-" + tag, quantity: amount, quantityKg: pieces?.Kg);
        using var shippedResponse = await client.SendAsync(shipment.Message);
        Assert.True(shippedResponse.StatusCode == HttpStatusCode.OK, await shippedResponse.Content.ReadAsStringAsync());
        var shipped = (await shippedResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!;
        var deliveryId = Guid.NewGuid();
        using var deliveredResponse = await SendCommandAsync(client,
            $"{LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/deliveries",
            "SYN-CHAIN-DELIVERY-" + tag, new RecordDeliveryRequest(shipped.Detail.Instruction.Version.ToString(), deliveryId,
                shipment.ShipmentId, amount, T0.AddMinutes(11)));
        Assert.True(deliveredResponse.StatusCode == HttpStatusCode.OK, await deliveredResponse.Content.ReadAsStringAsync());
        var delivered = (await deliveredResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!;
        var returnId = Guid.NewGuid();
        using (var requested = await SendCommandAsync(client,
            $"/api/v1/logistics/instructions/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/customer-returns",
            "SYN-CHAIN-RETURN-" + tag, new RequestCustomerReturnV1(returnId, deliveryId,
                delivered.Detail.Instruction.Version.ToString(), kilograms?.Returned ?? amount, "Sentetik iade.", T0.AddMinutes(12))))
        {
            Assert.True(requested.StatusCode == HttpStatusCode.Created, await requested.Content.ReadAsStringAsync());
        }

        // Goods sold by the piece come in with the kilograms of their own weighing.
        if (pieces is { } weighedPieces)
        {
            var net = decimal.Parse(weighedPieces.Kg, System.Globalization.CultureInfo.InvariantCulture);
            using var weighed = await SendCommandAsync(client, $"/api/v1/logistics/customer-returns/{returnId:D}/weighings",
                "SYN-CHAIN-WEIGH-" + tag, new RecordCustomerReturnWeighingV1("1", Guid.NewGuid(), "GrossFirst",
                    (1000m + net).ToString(System.Globalization.CultureInfo.InvariantCulture), "1000"));
            Assert.True(weighed.IsSuccessStatusCode, await weighed.Content.ReadAsStringAsync());
        }

        using (var entered = await SendCommandAsync(decisionClient, $"/api/v1/logistics/customer-returns/{returnId:D}/approve",
            "SYN-CHAIN-ENTER-" + tag, new ApproveCustomerReturnV1(pieces is null ? "1" : "2", Guid.NewGuid())))
        {
            Assert.True(entered.StatusCode == HttpStatusCode.OK, await entered.Content.ReadAsStringAsync());
        }

        using (var inspected = await SendCommandAsync(inspectorClient,
            InventoryCustomerReturnStockApiV1.DecisionPath.Replace("{customerReturnId:guid}", returnId.ToString("D"), StringComparison.Ordinal),
            "SYN-CHAIN-INSPECT-" + tag, new DecideInventoryCustomerReturnStockV1(Guid.NewGuid(), "1", acceptedKg, rejectedKg,
                "Sentetik muayene.", pieces?.Accepted, pieces?.Rejected)))
        {
            Assert.True(inspected.StatusCode == HttpStatusCode.Created, await inspected.Content.ReadAsStringAsync());
        }

        return (shipment.ShipmentId, returnId);
    }

    /// <summary>A SENTETIK finalised sales invoice of 1000 kg per real shipment, written through the real Sales store.</summary>
    private static Task<(Guid InvoiceId, Guid[] LineIds)> SeedFinalizedInvoiceAsync(Run run,
        params (Guid ShipmentId, Guid ProductId)[] shipments) => SeedFinalizedInvoiceAsync(run, KgUnit, 1000m, shipments);

    private static async Task<(Guid InvoiceId, Guid[] LineIds)> SeedFinalizedInvoiceAsync(Run run, Guid unit, decimal quantity,
        params (Guid ShipmentId, Guid ProductId)[] shipments)
    {
        var (invoiceId, actor, currency, functional) = (Guid.NewGuid(), "SENTETIK-chain-invoicer", Guid.NewGuid(), Guid.NewGuid());
        var order = Guid.NewGuid();
        var shares = shipments.Select((item, index) =>
        {
            var tax = new SalesLineTaxSnapshot(item.ProductId, Day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1,
                "Resolved", 20m, "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false);
            return new SalesInvoiceShareInput(Guid.NewGuid(), item.ShipmentId, Guid.NewGuid(), "IRS-2026-000001", index + 1, Day, order,
                Guid.NewGuid(), 0, item.ProductId, unit, quantity, quantity.ToString(System.Globalization.CultureInfo.InvariantCulture),
                new CommercialDraftFields("25", unit, null), tax);
        }).ToArray();
        var terms = SalesDueTerms.Create([new SalesDueInstalment(1, SalesDueBasis.OrderDate, 30, "100")]);
        SalesInvoice Draft(string number) => SalesInvoice.Create(invoiceId, CompanyA, number,
            new SalesInvoiceHeader(Guid.NewGuid(), Guid.NewGuid(), currency, Guid.NewGuid(), "1", 2, Day,
                new SalesInvoiceRateSnapshot(34.5678m, Day, Day.AddDays(-1), functional, 2)),
            shares, SalesDueDateCalculator.Compute(terms, Day, Day).DueDates, terms, actor, DateTimeOffset.UtcNow);

        var company = new CompanyContext();
        company.Set(CompanyA);
        var collector = new AuditEventCollector();
        await using var db = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
        ISalesInvoiceStore invoices = new SalesStore(db, company, collector, TimeProvider.System);
        SalesDraftWriteEnvelope Envelope(string key, string by, string permission) =>
            new(by, permission, ["SENTETIK-SALES"], "SENTETIK-chain", null, key, "Web", "127.0.0.1", "SENTETIK-agent");
        SalesDraftStateAudit Audit(string step) => new($"sales.invoice.{step}.v1", step, "SENTETIK");
        const string checker = "SENTETIK-chain-checker";
        const string matcher = "SENTETIK-chain-matcher";

        await invoices.StoreInvoiceAsync(Envelope("chain-invoice", actor, SalesPermissionManifestV1.InvoicesWrite), Hash("1"), Draft);
        await invoices.DecideInvoiceAsync(Envelope("chain-invoice-submit", actor, SalesPermissionManifestV1.InvoicesWrite), Hash("2"),
            SalesInvoiceCommands.SubmitV1, invoiceId, (invoice, now) => invoice.Submit(1, actor, now), Audit("submitted"));
        var approved = (await invoices.DecideInvoiceAsync(Envelope("chain-invoice-approve", checker, SalesPermissionManifestV1.InvoicesApprove),
            Hash("3"), SalesInvoiceCommands.ApproveV1, invoiceId, (invoice, now) => invoice.Approve(2, checker, now), Audit("approved")))!.Invoice;
        var official = new SalesOfficialInvoiceFacts("GIB2026000000554", "4c5d6e7f-8a9b-4c0d-9e1f-2a3b4c5d6554", approved.Header.PartyId,
            approved.Header.CurrencyId, approved.PayableFunctionalAmount, approved.PayableFunctionalAmount, approved.VatFunctionalAmount,
            approved.WithholdingFunctionalAmount, new DateOnly(2026, 11, 14),
            new(approved.CompanyId, Guid.NewGuid(), "manual", "2", DateTimeOffset.UnixEpoch, Guid.NewGuid(), 1, new string('a', 64), null,
                null, false));
        await invoices.MatchInvoiceAsync(Envelope("chain-invoice-match", matcher, SalesPermissionManifestV1.InvoicesMatch), Hash("4"),
            invoiceId, (invoice, now) => invoice.RecordMatch(3, matcher, official, 0.05m, false, null, now), Audit("matched"));
        var finalized = await invoices.FinalizeInvoiceAsync(
            Envelope("chain-invoice-final", checker, SalesPermissionManifestV1.InvoicesFinalize), Hash("5"), invoiceId,
            (invoice, now) => invoice.Finalize(3, checker, Guid.NewGuid, now), Audit("finalized"));
        return (invoiceId, [.. finalized!.Invoice.Lines.OrderBy(line => line.LineNo).Select(line => line.Id)]);
    }
}
