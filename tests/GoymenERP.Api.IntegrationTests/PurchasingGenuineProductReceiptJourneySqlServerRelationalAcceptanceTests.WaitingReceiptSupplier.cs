using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingGenuineProductReceiptJourneySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The supplier's goods wait for an approval while another person moves the order to a second supplier. The change is refused with the waiting
    /// receipt's label; sent together with the approval it still loses, so the goods enter the stock once and for the supplier who brought them.
    /// </summary>
    private static async Task AWaitingReceiptIsNeverPostedForAnotherSupplierAsync(string database, HttpClient buyer, HttpClient approver,
        (Guid PartyId, Guid AccountId) supplier, Guid productId, string productVersion, DateOnly effectiveOn, RecordPurchaseGoodsReceiptV1 sample)
    {
        var second = await CreateSupplierAsync(buyer, " İki");
        var lineId = Guid.NewGuid();
        using var created = await SendCommandAsync(buyer, HttpMethod.Post, PurchasingApiV1.OrdersPath,
            new CreatePurchaseOrderRequest(supplier.PartyId, supplier.AccountId, null, effectiveOn,
                [new(lineId, productId, productVersion, SettingsUnitIdentitiesV1.Kilogram, "10", null, new PurchaseOrderLinePriceRequest("12.5"))],
                SettingsCurrencyIdentitiesV1.TurkishLira), "waiting-order-create");
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var order = (await created.Content.ReadFromJsonAsync<PurchaseOrderResponse>())!.Detail.Order;
        var orderPath = $"/api/v1/purchasing/orders/{order.Id:D}";
        using var approvedOrder = await SendCommandAsync(approver, HttpMethod.Post, orderPath + "/approval", new ApprovePurchaseOrderRequest(order.Version), "waiting-order-approve");
        Assert.True(approvedOrder.StatusCode == HttpStatusCode.OK, await approvedOrder.Content.ReadAsStringAsync());
        var version = (await approvedOrder.Content.ReadFromJsonAsync<PurchaseOrderResponse>())!.Detail.Order.Version;

        var goods = sample with { AcceptanceId = Guid.NewGuid(), LotId = Guid.NewGuid(), LabelId = Guid.NewGuid(), LabelCode = "SAC-WAITING-SUPPLIER-1", MovementId = Guid.NewGuid() };
        var batchId = Guid.NewGuid();
        using (var submitted = await SendCommandAsync(buyer, HttpMethod.Post, $"{orderPath}/lines/{lineId:D}/goods-receipt-batches",
                   new SubmitPurchaseGoodsReceiptBatchV1(version, productVersion, batchId, goods.LocationId, goods.OccurredAtUtc, false,
                       [new(goods.AcceptanceId, goods.LotId, goods.LabelId, goods.MovementId, null, goods.LabelCode, "9.5", null, null)]), "waiting-batch"))
        {
            Assert.True(submitted.StatusCode == HttpStatusCode.Created, await submitted.Content.ReadAsStringAsync());
            Assert.Equal(["Variance"], (await submitted.Content.ReadFromJsonAsync<PurchaseGoodsReceiptBatchResponseV1>())!.Batch.PendingDecisions);
        }

        using (var early = await ReviseAsync("waiting-supplier-early"))
        {
            var body = await early.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
            Assert.Contains("purchasing_supplier_revision_receipt_pending", body, StringComparison.Ordinal);
            Assert.Contains(goods.LabelCode, body, StringComparison.Ordinal);
        }

        // Neither may the order, or the line, end under the goods that wait: they could never be approved.
        foreach (var (path, body) in new (string, object)[] { ("/cancellation", new CancelPurchaseOrderRequest(version, "SENTETIK kalan gelmeyecek")),
                     ($"/lines/{lineId:D}/closure", new ClosePurchaseOrderLineRequest(version, "SENTETIK kalan gelmeyecek")) })
        {
            using var held = await SendCommandAsync(buyer, HttpMethod.Post, orderPath + path, body, "waiting-end" + path.Length);
            var problem = await held.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.Equal((HttpStatusCode.Conflict, "purchasing_order_receipt_pending"), (held.StatusCode, problem.GetProperty("code").GetString()));
            Assert.StartsWith("Bu siparişte onay bekleyen mal kabul var. Önce kabulü onaylayın ya da reddedin.", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
            Assert.Contains(goods.LabelCode, problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }

        var approval = SendCommandAsync(approver, HttpMethod.Post, $"{orderPath}/goods-receipt-batches/{batchId:D}/approval",
            new DecidePurchaseGoodsReceiptBatchV1("1", null), "waiting-batch-approve");
        var revision = ReviseAsync("waiting-supplier-race");
        using var posted = await approval;
        using var refused = await revision;
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(new StoredEffects(1, 1, 1, 1, 1), await StoredEffectsAsync(database, goods));
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SupplierPartyId FROM purchasing.PurchaseOrders WHERE Id=@id";
        command.Parameters.AddWithValue("@id", order.Id);
        Assert.Equal(supplier.PartyId, (Guid)(await command.ExecuteScalarAsync())!);

        Task<HttpResponseMessage> ReviseAsync(string key) => SendCommandAsync(buyer, HttpMethod.Post, orderPath + "/supplier-revisions",
            new RevisePurchaseOrderSupplierRequest(version, second.PartyId, second.AccountId, "SENTETIK tedarikçi değişti"), key);
    }
}
