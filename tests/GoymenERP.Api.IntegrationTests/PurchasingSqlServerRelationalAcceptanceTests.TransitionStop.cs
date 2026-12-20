using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 review 3(A) on a REAL SQL Server and the real host: a goods receipt batch rejection writes no stock (labels
/// are posted only on approval), so while Stock is stopped the SAME user is refused the approval on both paths — the direct
/// endpoint and the "Onaylarım" decision — with nothing written, and is let through for the rejection on both paths, each
/// writing exactly its own decision (and freeing its own label-code reservations) and no inventory label or movement. An Onaylarım body whose direction is ambiguous takes
/// the approval's groups (fail closed) in the real host as well. Every grant and figure is SENTETIK.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_stopped_stock_refuses_the_batch_approval_and_lets_the_rejection_through_alike_on_its_own_endpoint_and_Onaylarim()
    {
        await using var run = await Run.StartAsync();
        var direct = await BatchRejectSeedAsync(run);
        var work = await BatchRejectSeedAsync(run);
        var ambiguous = await BatchRejectSeedAsync(run);
        var bom = await BatchRejectSeedAsync(run);
        await TransitionStopSqlSupport.GrantAsync(run.Factory, TestUsers.CompanyA, CompanyA,
            ErpPermissions.PurchasingGoodsReceiptsApproveVariance, SettingsTransitionPermissionsV1.StopManage);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        string DirectPath(PurchaseGoodsReceiptBatchDraft batch, string decision) =>
            $"{PurchasingApiV1.OrdersPath}/{batch.PurchaseOrderId:D}/goods-receipt-batches/{batch.BatchId:D}/{decision}";
        string WorkPath(PurchaseGoodsReceiptBatchDraft batch) =>
            $"/api/v1/work/decisions/purchasing.goods-receipt-batch.v1/{batch.BatchId:D}";
        var before = (await BatchRejectCountsAsync(run, direct.BatchId), await BatchRejectCountsAsync(run, work.BatchId),
            await BatchRejectCountsAsync(run, ambiguous.BatchId));
        var stockRows = await InventoryRowsAsync(run);

        await TransitionStopSqlSupport.SwitchAsync(client, "groups/Stock/versions",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK stok farkı"));

        // Approval: 423 on both paths for the same user, nothing written.
        using (var refused = await TransitionStopSqlSupport.PostAsync(client, DirectPath(direct, "approval"),
                   new { expectedVersion = "1", reason = (string?)null }))
            Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        using (var refused = await TransitionStopSqlSupport.PostAsync(client, WorkPath(work),
                   new { expectedVersion = "1", approve = true, reason = (string?)null }))
        {
            Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
            // K3 review P2: the real host's 423 body is exactly the documented schema (no type; traceId from the framework).
            using var body = System.Text.Json.JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            TransitionStopSqlSupport.AssertMatchesStoppedSchema(body.RootElement);
            Assert.False(body.RootElement.TryGetProperty("type", out _));
            Assert.Equal(System.Text.Json.JsonValueKind.String, body.RootElement.GetProperty("traceId").ValueKind);
        }
        // Ambiguous direction (two approve members): the approval's groups apply, refused before the owner.
        using (var refused = await SendRawAsync(client, WorkPath(ambiguous),
                   "{\"expectedVersion\":\"1\",\"approve\":false,\"Approve\":true,\"reason\":\"SENTETIK ret\"}"))
            Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        Assert.Equal(before, (await BatchRejectCountsAsync(run, direct.BatchId), await BatchRejectCountsAsync(run, work.BatchId),
            await BatchRejectCountsAsync(run, ambiguous.BatchId)));

        // Rejection: through on both paths; each writes its own decision (version 2, one attempt, one audit) and frees its
        // label-code reservations (Purchasing's own rows), and no inventory row (label or movement) appears.
        using (var rejected = await TransitionStopSqlSupport.PostAsync(client, DirectPath(direct, "rejection"),
                   new { expectedVersion = "1", reason = "SENTETIK doğrudan ret" }))
            Assert.True(rejected.StatusCode == HttpStatusCode.OK, $"{rejected.StatusCode} {await rejected.Content.ReadAsStringAsync()}");
        using (var rejected = await TransitionStopSqlSupport.PostAsync(client, WorkPath(work),
                   new { expectedVersion = "1", approve = false, reason = "SENTETIK Onaylarım reddi" }))
        {
            var text = await rejected.Content.ReadAsStringAsync();
            Assert.True(rejected.StatusCode == HttpStatusCode.OK, $"{rejected.StatusCode} {text}");
            Assert.Contains("\"Rejected\"", text, StringComparison.Ordinal);
        }

        Assert.Equal((2L, before.Item1.Attempts + 1, before.Item1.Audits + 1, direct.Labels.Count), await BatchRejectCountsAsync(run, direct.BatchId));
        Assert.Equal((2L, before.Item2.Attempts + 1, before.Item2.Audits + 1, work.Labels.Count), await BatchRejectCountsAsync(run, work.BatchId));

        // Review B P3-3: the decision endpoint accepts a UTF-8 BOM before the JSON, and the guard reads that reject alike.
        var bomBefore = await BatchRejectCountsAsync(run, bom.BatchId);
        using (var rejected = await SendRawAsync(client, WorkPath(bom),
                   "\uFEFF{\"expectedVersion\":\"1\",\"approve\":false,\"reason\":\"SENTETIK BOM ret\"}", withBom: true))
        {
            var text = await rejected.Content.ReadAsStringAsync();
            Assert.True(rejected.StatusCode == HttpStatusCode.OK, $"{rejected.StatusCode} {text}");
            Assert.Contains("\"Rejected\"", text, StringComparison.Ordinal);
        }

        Assert.Equal((2L, bomBefore.Attempts + 1, bomBefore.Audits + 1, bom.Labels.Count), await BatchRejectCountsAsync(run, bom.BatchId));
        Assert.Equal(before.Item3, await BatchRejectCountsAsync(run, ambiguous.BatchId));
        Assert.Equal(stockRows, await InventoryRowsAsync(run));

        static Task<long> InventoryRowsAsync(Run run) => run.ScalarAsync<long>(
            "SELECT (SELECT COUNT_BIG(*) FROM inventory.Movements) + (SELECT COUNT_BIG(*) FROM inventory.Labels)");

        static async Task<HttpResponseMessage> SendRawAsync(HttpClient client, string path, string json, bool withBom = false)
        {
            HttpContent content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            if (withBom)
            {
                // The JSON string starts with U+FEFF: its UTF-8 bytes are the BOM EF BB BF.
                Assert.StartsWith("\uFEFF", json, StringComparison.Ordinal);
                content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(json));
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            }

            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
            request.Headers.Add("Idempotency-Key", "SENTETIK-m3-" + Guid.NewGuid().ToString("N"));
            request.Headers.Add("X-Correlation-Id", "m3-" + Guid.NewGuid().ToString("N"));
            return await client.SendAsync(request);
        }
    }
}
