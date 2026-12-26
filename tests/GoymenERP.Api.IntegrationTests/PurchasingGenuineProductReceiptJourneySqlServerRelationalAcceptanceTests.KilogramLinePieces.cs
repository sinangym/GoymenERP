using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingGenuineProductReceiptJourneySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-020 / KIM-D128 (KLN-D119): 100 pieces weighing 1,200 kg on a kilogram-priced line. The stock keeps both quantities from the
    /// receipt through a 40-piece reservation, a 100 → 98 count correction, an undo and a two-label bulk receipt; the purchase quantity
    /// stays kilograms. A card without the ADET unit and a label older than the count behave as before.
    /// </summary>
    [SqlServerFact]
    public async Task A_kilogram_line_of_a_card_with_pieces_keeps_both_quantities_through_receipt_reservation_correction_and_undo()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var databaseName = "goymen_erp_ci_" + Guid.NewGuid().ToString("N");
        var databaseConnection = new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = databaseName }.ConnectionString;
        var salesLine = new ApprovedPieceSalesLine();
        var factory = new SqlServerRelationalApiFactory(baseConnection, services =>
        {
            services.RemoveAll<ProductRuntimeOptions>();
            services.AddSingleton(new ProductRuntimeOptions(databaseConnection, new ProductPilotIssuerBinding(ActorId, ActorExternalId),
                Enumerable.Range(1, 32).Select(value => (byte)value).ToArray()));
            // The Sales demand is a boundary of this journey; Purchasing, Inventory and Product are the real owners.
            services.RemoveAll<ISalesOrderLineReferencePortV1>();
            services.AddSingleton<ISalesOrderLineReferencePortV1>(salesLine);
            services.RemoveAll<ISalesOrderDeliveryReadPortV1>();
            services.AddSingleton<ISalesOrderDeliveryReadPortV1>(new NoSalesDeliveries());
        }, databaseName: databaseName);

        try
        {
            using (var startup = factory.CreateClient())
            using (var health = await startup.GetAsync("/health/live"))
                Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            await GrantDisposableJourneyAuthorityAsync(factory);
            await GrantDisposableReservationAuthorityAsync(factory);
            await PublishOverdeliveryThresholdsAsync(databaseConnection);

            using var client = factory.CreateClientFor(TestUsers.GroupAdmin, CompanyA);
            using var approver = factory.CreateClientFor(TestUsers.CompanyA, CompanyA);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            approver.DefaultRequestHeaders.Remove("Idempotency-Key");
            using (var numberFormat = await SendCommandAsync(client, HttpMethod.Post, "/api/v1/settings/company-policies/document-number-series/versions",
                       new RecordSettingsDocumentNumberFormatV1(SettingsDocumentSeriesV1.PurchaseOrder, "0", "ALI", 6, "SENTETIK"), "pieces-number-format"))
                Assert.Equal(HttpStatusCode.NoContent, numberFormat.StatusCode);
            var supplier = await CreateSupplierAsync(client);

            var draft = GenuineSacDraft();
            var counted = await ActiveProductAsync(client, draft with
            {
                Name = "SENTETIK adet de sayılan ürün",
                References = draft.References! with { Units = draft.References.Units! with { Sales = SettingsUnitIdentitiesV1.Piece } },
            }, "counted");
            var order = await ApprovedKilogramOrderAsync(client, approver, supplier, counted, "2400", "counted");
            var linePath = $"/api/v1/purchasing/orders/{order.OrderId:D}/lines/{order.LineId:D}";
            var options = (await client.GetFromJsonAsync<PurchaseGoodsReceiptOptionsV1>($"{linePath}/goods-receipt-options"))!;
            Assert.True(options.PieceCountRequired);
            var locationId = options.Locations[0].LocationId;

            // The user counts: without a count nothing is stored, and the count is never derived from the kilograms.
            var receipt = Receipt(order.Version, counted.Version, locationId, "1200", "SENTETIK-BORU-1", 100);
            using (var uncounted = await SendCommandAsync(client, HttpMethod.Post, $"{linePath}/goods-receipts", receipt with { PieceCount = null }, "pieces-none"))
                await AssertRefusedAsync(uncounted, HttpStatusCode.BadRequest, PurchaseGoodsReceiptCodesV1.PieceCountRequired);
            // URT-D128: while the stock contract does not carry the class, a receipt with one is refused whole, never taken without it.
            foreach (var (path, body) in new (string, object)[] { ("goods-receipts", receipt with { CostClass = "Trade" }), ("goods-receipt-batches",
                new SubmitPurchaseGoodsReceiptBatchV1(order.Version, counted.Version, Guid.NewGuid(), locationId, receipt.OccurredAtUtc, false,
                    [new(receipt.AcceptanceId, receipt.LotId, receipt.LabelId, receipt.MovementId, null, receipt.LabelCode, "2400", null, null, PieceCount: 200, CostClass: "Trade")])) })
            {
                using var classed = await SendCommandAsync(client, HttpMethod.Post, $"{linePath}/{path}", body, $"class-{path}");
                await AssertRefusedAsync(classed, HttpStatusCode.UnprocessableEntity, PurchaseGoodsReceiptCodesV1.CostClassUnavailable);
            }
            Assert.Equal(new StoredEffects(0, 0, 0, 0, 0), await StoredEffectsAsync(databaseConnection, receipt));

            PurchaseGoodsReceiptResponseV1 recorded = null!;
            foreach (var replay in new[] { false, true })
            {
                using var response = await SendCommandAsync(client, HttpMethod.Post, $"{linePath}/goods-receipts", receipt, "pieces-receipt");
                Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
                recorded = (await response.Content.ReadFromJsonAsync<PurchaseGoodsReceiptResponseV1>())!;
                Assert.Equal((replay, "1200", "1200", (int?)100),
                    (recorded.IsReplay, recorded.Receipt.AcceptedQuantity, recorded.Receipt.MeasuredQuantityKg, recorded.Receipt.PieceCount));
                Assert.Equal(new StoredEffects(1, 1, 1, 1, 1), await StoredEffectsAsync(databaseConnection, receipt));
                Assert.Equal((1200m, 100), await StockAsync(databaseConnection, receipt.LabelId));
            }

            // 40 pieces are reserved and 60 stay free; releasing them gives the whole label back.
            salesLine.Answer = new(SalesOrderLineReferenceOutcomeV1.Approved, new SalesOrderLineReferenceV1(CompanyA, Guid.NewGuid(), Guid.NewGuid(), 1,
                Guid.NewGuid(), Guid.NewGuid(), counted.Id, counted.Version, SettingsUnitIdentitiesV1.Kilogram, "480", 0, 4), null);
            var demand = salesLine.Answer.Line!;
            var allocationId = Guid.NewGuid();
            using (var allocated = await SendCommandAsync(client, HttpMethod.Post, "/api/v1/inventory/physical-allocations",
                       new CreateInventoryPhysicalAllocationRequestV1(allocationId, demand.OrderId, demand.LineId, receipt.LabelId,
                           recorded.Receipt.LabelVersion, "480", "SENTETIK", null, PieceCount: 40), "pieces-allocate"))
            {
                Assert.True(allocated.StatusCode == HttpStatusCode.Created, await allocated.Content.ReadAsStringAsync());
                Assert.Equal((int?)40, (await allocated.Content.ReadFromJsonAsync<InventoryPhysicalAllocationViewV1>())!.RemainingPieces);
            }
            Assert.Equal((1200m, 100), await StockAsync(databaseConnection, receipt.LabelId));
            Assert.Equal(60, 100 - await ScalarAsync<int>(databaseConnection,
                "SELECT SUM([RemainingPieces]) FROM [inventory].[Allocations] WHERE [LabelId] = @id", receipt.LabelId));
            using (var released = await SendCommandAsync(client, HttpMethod.Post, $"/api/v1/inventory/physical-allocations/{allocationId:D}/release",
                       new ReleasePhysicalAllocationV1("1", "SENTETIK"), "pieces-release"))
                Assert.Equal(HttpStatusCode.OK, released.StatusCode);

            // The recount: 100 leave the wrong label and 98 enter the new one with the same weighed kilograms, once.
            var undoPath = $"/api/v1/purchasing/orders/{order.OrderId:D}/goods-receipts/{receipt.AcceptanceId:D}/reversal";
            var orderVersion = recorded.Receipt.PurchaseOrderVersion;
            var corrected = Receipt(orderVersion, counted.Version, locationId, "1200", "SENTETIK-BORU-2", 98);
            var correction = Undo(orderVersion, "1200", 100) with { ReplacementReceipt = corrected };
            using (var missing = await SendCommandAsync(client, HttpMethod.Post, undoPath, correction with { PieceCount = null }, "pieces-correct-none"))
                await AssertRefusedAsync(missing, HttpStatusCode.UnprocessableEntity, PurchaseReceiptAdjustmentCodesV1.PieceCountRequired);
            using (var mismatch = await SendCommandAsync(client, HttpMethod.Post, undoPath, correction with { PieceCount = 98 }, "pieces-correct-mismatch"))
                await AssertRefusedAsync(mismatch, HttpStatusCode.UnprocessableEntity, PurchaseReceiptAdjustmentCodesV1.PieceCountMismatch);
            Assert.Equal((1200m, 100), await StockAsync(databaseConnection, receipt.LabelId));
            foreach (var replay in new[] { false, true })
            {
                var answer = await UndoAsync(client, undoPath, correction, "pieces-correct");
                Assert.Equal((replay, replay), (answer.Purchase.IsReplay, answer.Stock.IsReplay));
                orderVersion = answer.Purchase.OrderVersion;
                Assert.Equal((0m, 0), await StockAsync(databaseConnection, receipt.LabelId));
                Assert.Equal((1200m, 98), await StockAsync(databaseConnection, corrected.LabelId));
                Assert.Equal(new StoredEffects(1, 1, 1, 1, 1), await StoredEffectsAsync(databaseConnection, corrected));
            }

            // The full undo leaves nothing on the label; its same-key replay adds no movement.
            var secondUndoPath = $"/api/v1/purchasing/orders/{order.OrderId:D}/goods-receipts/{corrected.AcceptanceId:D}/reversal";
            var undo = Undo(orderVersion, "1200", 98);
            foreach (var replay in new[] { false, true })
            {
                var answer = await UndoAsync(client, secondUndoPath, undo, "pieces-undo");
                Assert.Equal((replay, replay), (answer.Purchase.IsReplay, answer.Stock.IsReplay));
                orderVersion = answer.Purchase.OrderVersion;
                Assert.Equal((0m, 0), await StockAsync(databaseConnection, corrected.LabelId));
                Assert.Equal(1, await ScalarAsync<int>(databaseConnection, "SELECT COUNT(*) FROM [inventory].[Movements] WHERE [Id] = @id", undo.InventoryMovementId));
            }

            // A bulk receipt counts every label or is refused naming the one without a count.
            var batch = new SubmitPurchaseGoodsReceiptBatchV1(orderVersion, counted.Version, Guid.NewGuid(), locationId, receipt.OccurredAtUtc, false,
                [Label("SENTETIK-BORU-3", "1300", 55), Label("SENTETIK-BORU-4", "1100", 45)]);
            using (var refused = await SendCommandAsync(client, HttpMethod.Post, $"{linePath}/goods-receipt-batches",
                       batch with { Labels = [batch.Labels[0], batch.Labels[1] with { PieceCount = null }] }, "pieces-batch-none"))
            {
                Assert.Contains("labels[1].pieceCount", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, PurchaseGoodsReceiptCodesV1.PieceCountRequired);
            }
            foreach (var replay in new[] { false, true })
            {
                using var response = await SendCommandAsync(client, HttpMethod.Post, $"{linePath}/goods-receipt-batches", batch, "pieces-batch");
                Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
                var posted = (await response.Content.ReadFromJsonAsync<PurchaseGoodsReceiptBatchResponseV1>())!;
                Assert.Equal((replay, "Posted", "2400"), (posted.IsReplay, posted.Batch.Status, posted.Batch.ReceivedQuantityKg));
                Assert.Equal([55, 45], posted.Batch.Labels.Select(label => label.PieceCount));
            }
            Assert.Equal((1300m, 55), await StockAsync(databaseConnection, batch.Labels[0].LabelId));
            Assert.Equal((1100m, 45), await StockAsync(databaseConnection, batch.Labels[1].LabelId));
            // What an invoice is matched against stays the kilograms of the line; the pieces are no second quantity of it.
            Assert.Equal(2400m, await ScalarAsync<decimal>(databaseConnection,
                "SELECT SUM([Quantity]) FROM [purchasing].[PurchaseAcceptanceShares] WHERE [AcceptanceId] IN (@id, @other)",
                batch.Labels[0].AcceptanceId, batch.Labels[1].AcceptanceId));

            await AssertInvoiceIsPricedByKilogramsAsync(factory, client, approver, supplier, counted, locationId);

            // A label older than the count (its stock row has none) is undone in kilograms alone, although the card now has the unit.
            await ExecuteAsync(databaseConnection, "UPDATE [inventory].[Balances] SET [PieceCount] = NULL WHERE [LabelId] = @id; "
                + "UPDATE [inventory].[MovementLines] SET [PieceCount] = NULL WHERE [LabelId] = @id;", batch.Labels[0].LabelId);
            var afterBatch = (await client.GetFromJsonAsync<PurchaseOrderDetailView>($"/api/v1/purchasing/orders/{order.OrderId:D}"))!.Order.Version;
            var olderPath = $"/api/v1/purchasing/orders/{order.OrderId:D}/goods-receipts/{batch.Labels[0].AcceptanceId:D}/reversal";
            await UndoAsync(client, olderPath, Undo(afterBatch, "1300", null), "pieces-older-undo");
            Assert.Equal(0m, await ScalarAsync<decimal>(databaseConnection,
                "SELECT SUM([QuantityKg]) FROM [inventory].[Balances] WHERE [LabelId] = @id", batch.Labels[0].LabelId));

            // A card without the ADET unit keeps today's kilogram receipt and refuses a count nobody asked for.
            var plain = await ActiveProductAsync(client, draft with
            {
                Name = "SENTETIK yalnız kg ürün",
                References = draft.References with { Attributes = new Dictionary<string, System.Text.Json.JsonElement>(draft.References.Attributes!, StringComparer.Ordinal)
                    { ["width-mm"] = System.Text.Json.JsonSerializer.SerializeToElement(250m) } },
            }, "plain");
            var plainOrder = await ApprovedKilogramOrderAsync(client, approver, supplier, plain, "10", "plain");
            await AssertAPriceSaidToComeLaterIsInvoicedOnceAsync(factory, client, approver, supplier, plain, locationId);
            var plainPath = $"/api/v1/purchasing/orders/{plainOrder.OrderId:D}/lines/{plainOrder.LineId:D}";
            Assert.NotEqual(true, (await client.GetFromJsonAsync<PurchaseGoodsReceiptOptionsV1>($"{plainPath}/goods-receipt-options"))!.PieceCountRequired);
            var plainReceipt = Receipt(plainOrder.Version, plain.Version, locationId, "10", "SENTETIK-KG-1", null);
            using (var unexpected = await SendCommandAsync(client, HttpMethod.Post, $"{plainPath}/goods-receipts", plainReceipt with { PieceCount = 1 }, "plain-unexpected"))
                await AssertRefusedAsync(unexpected, HttpStatusCode.BadRequest, PurchaseGoodsReceiptCodesV1.PieceCountNotExpected);
            using (var plainRecorded = await SendCommandAsync(client, HttpMethod.Post, $"{plainPath}/goods-receipts", plainReceipt, "plain-receipt"))
            {
                Assert.True(plainRecorded.StatusCode == HttpStatusCode.Created, await plainRecorded.Content.ReadAsStringAsync());
                Assert.Null((await plainRecorded.Content.ReadFromJsonAsync<PurchaseGoodsReceiptResponseV1>())!.Receipt.PieceCount);
            }
            Assert.Equal(1, await ScalarAsync<int>(databaseConnection,
                "SELECT COUNT(*) FROM [inventory].[Balances] WHERE [LabelId] = @id AND [QuantityKg] = 10 AND [PieceCount] IS NULL", plainReceipt.LabelId));
        }
        finally
        {
            await factory.DisposeAsync();
            await DropDatabaseAsync(baseConnection, databaseName);
        }
    }

    private static RecordPurchaseGoodsReceiptV1 Receipt(string orderVersion, string productVersion, Guid locationId, string kg, string code, int? pieces) =>
        new(orderVersion, productVersion, Guid.NewGuid(), kg, kg, locationId, Guid.NewGuid(), Guid.NewGuid(), code, null, null, Guid.NewGuid(),
            new DateTimeOffset(2026, 10, 7, 9, 0, 0, TimeSpan.Zero), PieceCount: pieces);

    private static PurchaseGoodsReceiptBatchLabelInputV1 Label(string code, string kg, int pieces) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, code, kg, null, null, PieceCount: pieces);

    private static ReversePurchaseReceiptV1 Undo(string orderVersion, string kg, int? pieces) => new(orderVersion, Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), kg, kg, "Free", "SENTETIK sayım", new DateTimeOffset(2026, 10, 7, 10, 0, 0, TimeSpan.Zero), PieceCount: pieces);

    private static async Task<PurchaseReceiptReversalResponseV1> UndoAsync(HttpClient client, string path, ReversePurchaseReceiptV1 request, string key)
    {
        using var response = await SendCommandAsync(client, HttpMethod.Post, path, request, key);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PurchaseReceiptReversalResponseV1>())!;
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, body);
        Assert.Contains(code, body, StringComparison.Ordinal);
    }

    private static async Task<(Guid Id, string Version)> ActiveProductAsync(HttpClient client, CreateProductDraftRequest draft, string key)
    {
        using var created = await SendCommandAsync(client, HttpMethod.Post, ProductApiV1.BasePath, draft, $"{key}-product-create");
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var card = (await created.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product;
        using var activated = await SendCommandAsync(client, HttpMethod.Post, $"/api/v1/products/{card.Id:D}/activation",
            new ActivateProductRequest(card.Version), $"{key}-product-activate");
        Assert.True(activated.StatusCode == HttpStatusCode.OK, await activated.Content.ReadAsStringAsync());
        return (card.Id, (await activated.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product.Version);
    }

    private static async Task<(Guid OrderId, Guid LineId, string Version)> ApprovedKilogramOrderAsync(HttpClient client, HttpClient approver,
        (Guid PartyId, Guid AccountId) supplier, (Guid Id, string Version) product, string quantity, string key, string? kilogramPrice = null)
    {
        var effectiveOn = new DateOnly(2026, 10, 7);
        var requestLineId = Guid.NewGuid();
        var request = await DetailAsync<PurchaseRequestResponse>(client, PurchasingApiV1.RequestsPath, new CreatePurchaseRequestRequest(effectiveOn,
            [new(requestLineId, product.Id, product.Version, SettingsUnitIdentitiesV1.Kilogram, quantity)]), $"{key}-request-create");
        var requestPath = $"{PurchasingApiV1.RequestsPath}/{request.Detail.Request.Id:D}";
        request = await DetailAsync<PurchaseRequestResponse>(client, $"{requestPath}/submission",
            new SubmitPurchaseRequestRequest(request.Detail.Request.Version), $"{key}-request-submit");
        await DetailAsync<PurchaseRequestResponse>(approver, $"{requestPath}/approval",
            new ApprovePurchaseRequestRequest(request.Detail.Request.Version), $"{key}-request-approve");
        var lineId = Guid.NewGuid();
        var order = await DetailAsync<PurchaseOrderResponse>(client, PurchasingApiV1.OrdersPath, new CreatePurchaseOrderRequest(supplier.PartyId,
            supplier.AccountId, request.Detail.Request.Id, effectiveOn,
            [new(lineId, product.Id, product.Version, SettingsUnitIdentitiesV1.Kilogram, quantity, requestLineId,
                kilogramPrice is null ? null : new(kilogramPrice), PriceLater: kilogramPrice is null ? true : null)], kilogramPrice is null ? null : SettingsCurrencyIdentitiesV1.TurkishLira), $"{key}-order-create");
        order = await DetailAsync<PurchaseOrderResponse>(approver, $"{PurchasingApiV1.OrdersPath}/{order.Detail.Order.Id:D}/approval",
            new ApprovePurchaseOrderRequest(order.Detail.Order.Version), $"{key}-order-approve");
        return (order.Detail.Order.Id, lineId, order.Detail.Order.Version);
    }

    private static async Task<T> DetailAsync<T>(HttpClient client, string path, object body, string key)
    {
        using var response = await SendCommandAsync(client, HttpMethod.Post, path, body, key);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// The real supplier invoice of a counted receipt: 100 pieces, 2,400 kg at 42.50 TL. It is matched over HTTP by the real owner with a
    /// zero tolerance, so any use of the pieces in the expected amount would leave a variance.
    /// </summary>
    private static async Task AssertInvoiceIsPricedByKilogramsAsync(SqlServerRelationalApiFactory factory, HttpClient client, HttpClient approver,
        (Guid PartyId, Guid AccountId) supplier, (Guid Id, string Version) product, Guid locationId)
    {
        await ExecuteAsync(factory.DatabaseConnectionString, "INSERT INTO [settings].[PurchaseInvoiceVariancePolicies] ([CompanyId],[Version],[PolicyId],[AmountTolerance],[RateTolerance],[PublishedBy],[PublishedAtUtc],[Reason]) "
            + "VALUES (@id, 1, NEWID(), 0, 0, N'SENTETIK', SYSUTCDATETIME(), N'SENTETIK');", CompanyA);
        var order = await ApprovedKilogramOrderAsync(client, approver, supplier, product, "2400", "invoiced", "42.5");
        var receipt = Receipt(order.Version, product.Version, locationId, "2400", "SENTETIK-BORU-FATURA", 100);
        using (var received = await SendCommandAsync(client, HttpMethod.Post,
                   $"/api/v1/purchasing/orders/{order.OrderId:D}/lines/{order.LineId:D}/goods-receipts", receipt, "invoiced-receipt"))
            Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync());
        Assert.Equal((2400m, 100), await StockAsync(factory.DatabaseConnectionString, receipt.LabelId));

        var (invoiceId, lineId) = await RecordJourneyInvoiceAsync(factory, supplier, product, 2400m, "SENTETIK-PIECES-1");

        var path = $"{PurchaseIncomingInvoiceWireV1.Path}/{invoiceId:D}";
        var matched = await DetailAsync<PurchaseIncomingInvoiceCommandResponseV1>(client, $"{path}/matching",
            new PurchaseIncomingInvoiceMatchRequestV1("1", [new(lineId, order.OrderId, receipt.AcceptanceId, "2400")]), "invoiced-match");
        foreach (var view in new[] { matched.Invoice, (await client.GetFromJsonAsync<PurchaseIncomingInvoiceViewV1>(path))! })
        {
            Assert.Equal((nameof(PurchaseIncomingInvoiceStatus.Matched), "102000.00", "20400.00", "122400.00"),
                (view.Status, view.Amounts.Net, view.Amounts.Vat, view.Amounts.Payable));
            Assert.Equal((SettingsUnitIdentitiesV1.Kilogram, "2400"), (Assert.Single(view.Lines).UnitId, view.Lines[0].Quantity));
            Assert.Empty(view.Variances);
        }
        Assert.Equal((2400m, 100), await StockAsync(factory.DatabaseConnectionString, receipt.LabelId));
    }

    /// <summary>
    /// ALS-D172 from end to end over HTTP: 2,400 kg ordered with "the price comes later", 1,000 kg received and invoiced. The invoice waits
    /// for the price; 42.50 is entered as a revision, approved by another person, and the invoice matches with no second receipt.
    /// </summary>
    private static async Task AssertAPriceSaidToComeLaterIsInvoicedOnceAsync(SqlServerRelationalApiFactory factory, HttpClient client, HttpClient approver,
        (Guid PartyId, Guid AccountId) supplier, (Guid Id, string Version) product, Guid locationId)
    {
        var database = factory.DatabaseConnectionString;
        using (var silent = await SendCommandAsync(client, HttpMethod.Post, PurchasingApiV1.OrdersPath, new CreatePurchaseOrderRequest(supplier.PartyId, supplier.AccountId,
                   null, new DateOnly(2026, 10, 7), [new(Guid.NewGuid(), product.Id, product.Version, SettingsUnitIdentitiesV1.Kilogram, "2400", null)]), "later-silent"))
            await AssertRefusedAsync(silent, HttpStatusCode.UnprocessableEntity, PurchasingRuleCodes.PriceRequired);
        var order = await ApprovedKilogramOrderAsync(client, approver, supplier, product, "2400", "later");
        var path = $"{PurchasingApiV1.OrdersPath}/{order.OrderId:D}"; var receiptsPath = $"{path}/lines/{order.LineId:D}/goods-receipts";
        var receipt = Receipt(order.Version, product.Version, locationId, "1000", "SENTETIK-FIYAT-1", null);
        using (var received = await SendCommandAsync(client, HttpMethod.Post, receiptsPath, receipt, "later-receipt"))
            Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync());
        var (invoiceId, lineId) = await RecordJourneyInvoiceAsync(factory, supplier, product, 1000m, "SENTETIK-LATER-1");
        var matching = $"{PurchaseIncomingInvoiceWireV1.Path}/{invoiceId:D}/matching";
        var match = new PurchaseIncomingInvoiceMatchRequestV1("1", [new(lineId, order.OrderId, receipt.AcceptanceId, "1000")]);
        using (var waiting = await SendCommandAsync(client, HttpMethod.Post, matching, match, "later-match-early"))
            await AssertRefusedAsync(waiting, HttpStatusCode.Conflict, PurchaseIncomingInvoice.OrderPricePending);

        var current = (await client.GetFromJsonAsync<PurchaseOrderRevisionsViewV1>($"{path}/revisions"))!;
        var asked = await DetailAsync<PurchaseOrderRevisionResponseV1>(client, $"{path}/revisions", new RequestPurchaseOrderRevisionV1(current.OrderVersion,
            [new(order.LineId, new("42.5"))], "SENTETIK fiyat belli oldu", SettingsCurrencyIdentitiesV1.TurkishLira), "later-price");
        var decision = $"{path}/revisions/{asked.RevisionId:D}/decision";
        using (var own = await SendCommandAsync(client, HttpMethod.Post, decision, new DecidePurchaseOrderRevisionV1(true, null), "later-own"))
            await AssertRefusedAsync(own, HttpStatusCode.Conflict, PurchaseOrder.RevisionSamePerson);
        var approved = await DetailAsync<PurchaseOrderRevisionResponseV1>(approver, decision, new DecidePurchaseOrderRevisionV1(true, null), "later-yes");
        Assert.Equal((2, "42.5", "102000", "1000"), (approved.Order.RevisionNo, approved.Order.Lines[0].Price!.UnitPrice, approved.Order.Lines[0].Price!.LineAmount, approved.Order.Lines[0].Accepted));

        var matched = await DetailAsync<PurchaseIncomingInvoiceCommandResponseV1>(client, matching, match, "later-match");
        Assert.Equal((nameof(PurchaseIncomingInvoiceStatus.Matched), "51000.00", 0), (matched.Invoice.Status, matched.Invoice.Amounts.Payable, matched.Invoice.Variances.Count));
        var rest = Receipt(approved.Order.OrderVersion, product.Version, locationId, "1400", "SENTETIK-FIYAT-2", null);
        using (var received = await SendCommandAsync(client, HttpMethod.Post, receiptsPath, rest, "later-rest"))
            Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync());
        // The price made neither goods nor a second bond: two deliveries, 1,000 and 1,400 kg in stock, one matched share.
        Assert.Equal((2, 1), (await ScalarAsync<int>(database, "SELECT COUNT(*) FROM [purchasing].[PurchaseAcceptanceShares] WHERE [OrderId] = @id", order.OrderId),
            await ScalarAsync<int>(database, "SELECT COUNT(*) FROM [purchasing].[InvoiceReceiptBindings] WHERE [OrderId] = @id", order.OrderId)));
        foreach (var (label, kg) in new[] { (receipt.LabelId, 1000m), (rest.LabelId, 1400m) })
            Assert.Equal(kg, await ScalarAsync<decimal>(database, "SELECT SUM([QuantityKg]) FROM [inventory].[Balances] WHERE [LabelId] = @id", label));
    }

    /// <summary>The e-invoice file is a boundary of this journey; its recorded facts are what the import writes. 42.50 TL a kilogram, 20 % VAT.</summary>
    private static async Task<(Guid InvoiceId, Guid LineId)> RecordJourneyInvoiceAsync(SqlServerRelationalApiFactory factory, (Guid PartyId, Guid AccountId) supplier,
        (Guid Id, string Version) product, decimal kilograms, string number)
    {
        Guid invoiceId = Guid.NewGuid(), lineId = Guid.NewGuid();
        var amounts = new PurchaseInvoiceAmounts(kilograms * 42.5m, kilograms * 8.5m, 0m);
        var day = new DateOnly(2026, 10, 8);
        var invoice = PurchaseIncomingInvoice.Record(invoiceId, CompanyA, supplier.PartyId, supplier.AccountId, SettingsCurrencyIdentitiesV1.TurkishLira,
            SettingsCurrencyIdentitiesV1.TurkishLira, 2, 2, null, new(Guid.NewGuid(), 1, new string('a', 64), number, Guid.NewGuid(), day), amounts, null,
            [new(lineId, 1, product.Id, SettingsUnitIdentitiesV1.Kilogram, kilograms, "material", "resale", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, day.AddDays(30), amounts.Payable, null)], ActorId.ToString("D"), DateTimeOffset.UtcNow);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<IPurchasingIncomingInvoiceStoreV1>().RecordIncomingInvoiceAsync(invoice,
                new(ActorId.ToString("D"), PurchaseIncomingInvoicePermissionNamesV1.Import, ["SENTETIK"], "SENTETIK-pieces-invoice", null, number, SourceChannels.Import),
                new string('b', 64), _ => Task.CompletedTask);
        }

        return (invoiceId, lineId);
    }

    private static async Task GrantDisposableReservationAuthorityAsync(SqlServerRelationalApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"PURCHASE-PIECES-{roleId:N}", "Disposable reservation actor; not a production grant", true);
        foreach (var permission in new[] { ErpPermissions.InventoryPhysicalAllocationWrite, PurchasingPermissionManifestV1.OrdersPriceRead, PurchasingPermissionManifestV1.OrdersRevise,
                     PurchaseIncomingInvoicePermissionNamesV1.Read, PurchaseIncomingInvoicePermissionNamesV1.Match })
            role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), ActorId, roleId, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, CompanyA);
        identity.Roles.Add(role);
        identity.RoleAssignments.Add(assignment);
        // The person who approves the price sees it too.
        var priceRoleId = Guid.NewGuid();
        var priceRole = new RoleDefinition(priceRoleId, $"PURCHASE-PRICE-{priceRoleId:N}", "Disposable price reader; not a production grant", true);
        priceRole.AddPermission(PurchasingPermissionManifestV1.OrdersPriceRead);
        var priceAssignment = new RoleAssignment(Guid.NewGuid(), RequestApproverId, priceRoleId, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        priceAssignment.AddScope(AccessScopeType.Company, CompanyA);
        identity.Roles.Add(priceRole);
        identity.RoleAssignments.Add(priceAssignment);
        await identity.SaveChangesAsync();
    }

    private static async Task<(decimal Kg, int Pieces)> StockAsync(string connectionString, Guid labelId) => (
        await ScalarAsync<decimal>(connectionString, "SELECT SUM([QuantityKg]) FROM [inventory].[Balances] WHERE [LabelId] = @id", labelId),
        await ScalarAsync<int>(connectionString, "SELECT SUM([PieceCount]) FROM [inventory].[Balances] WHERE [LabelId] = @id", labelId));

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql, Guid id, Guid? other = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        if (other is not null) command.Parameters.AddWithValue("@other", other);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string connectionString, string sql, Guid id)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class ApprovedPieceSalesLine : ISalesOrderLineReferencePortV1
    {
        public SalesOrderLineReferenceAnswerV1 Answer { get; set; } = null!;

        public Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineAsync(Guid orderId, Guid lineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Answer);

        public Task<SalesApprovedLinePageV1> ListApprovedLinesAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class NoSalesDeliveries : ISalesOrderDeliveryReadPortV1
    {
        public Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesOrderDeliveryReadAnswerV1(CompanyA, orderId, Array.Empty<SalesOrderLineDeliveryV1>()));
    }
}
