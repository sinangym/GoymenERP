using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (#1189 7884088731; review #1502 A P2-1 / B P1-1) on a REAL SQL Server and the real host: a stock count
/// decision is refused while Stock is stopped on BOTH paths — its own endpoint and the "Onaylarım" decision — with zero new
/// stock movements (count adjustments) and no decision row; a cash receipt rejection through Onaylarım reaches its owner
/// while only Stock is stopped (the Work host's own code-less 404 for an unknown item, an answer the guard never gives) and
/// is refused once Cash is stopped; after the restart each path writes exactly one decision and one movement for its own
/// count (difference +1, a surplus: its cost is the label's, so the decision is not refused for a missing average cost) and
/// the same Idempotency-Key replays without a second record.
/// Every grant and figure is SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_stopped_stock_group_refuses_the_count_decision_on_both_paths_with_no_new_movement_and_the_restart_writes_one()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-M3-COUNT-1-" + Guid.NewGuid().ToString("N")[..8], 100m);
        var second = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-M3-COUNT-2-" + Guid.NewGuid().ToString("N")[..8], 100m);
        var own = Count(first.LabelId, first.LabelVersion, "101");
        var work = Count(second.LabelId, second.LabelVersion, "101");
        await using (var seed = run.Store(CompanyA))
        {
            await seed.Store.RecordStockCountAsync(own, Metadata(run), static _ => Task.CompletedTask);
            await seed.Store.RecordStockCountAsync(work, Metadata(run), static _ => Task.CompletedTask);
        }

        await TransitionStopSqlSupport.GrantAsync(run.Factory, TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryStockCountApprove,
            SettingsTransitionPermissionsV1.StopManage, ErpPermissions.FinancePartyLedgerRead, ErpPermissions.FinanceManualReceiptApprove);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        var ownPath = $"/api/v1/inventory/stock-counts/{own.CountId:D}/decision";
        var workPath = $"/api/v1/work/decisions/inventory.stock-count.v1/{work.CountId:D}";
        object ownBody = new { decision = "Approve", reason = "SENTETIK sayım onayı" };
        object workBody = new { expectedVersion = "1", approve = true, reason = "SENTETIK iş kutusundan sayım onayı" };
        Assert.Equal((0, 0), (await MovementsAsync(run), await DecisionsAsync(run)));

        // Stock stopped: both paths 423, zero new movements, zero decisions.
        await TransitionStopSqlSupport.SwitchAsync(client, "groups/Stock/versions",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK stok farkı"));
        using (var refused = await TransitionStopSqlSupport.PostAsync(client, ownPath, ownBody)) Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        using (var refused = await TransitionStopSqlSupport.PostAsync(client, workPath, workBody)) Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        Assert.Equal((0, 0), (await MovementsAsync(run), await DecisionsAsync(run)));

        // Another group stays open: the cash receipt rejection (it writes the reversal on the decision day) passes the guard and
        // reaches the Work host, which answers its own code-less 404 for an unknown item; the guard answers only 423/403/503.
        var cashPath = $"/api/v1/work/decisions/finance.cash-receipt.v1/{Guid.NewGuid():D}";
        object cashReject = new { expectedVersion = "1", approve = false, reason = "SENTETIK kasa tahsilatı reddi" };
        using (var open = await TransitionStopSqlSupport.PostAsync(client, cashPath, cashReject))
        {
            var text = await open.Content.ReadAsStringAsync();
            Assert.True(open.StatusCode == HttpStatusCode.NotFound, $"{open.StatusCode} {text}");
            using var problem = JsonDocument.Parse(text);
            Assert.False(problem.RootElement.TryGetProperty("code", out _), text);
            Assert.False(problem.RootElement.TryGetProperty("groups", out _), text);
        }

        await TransitionStopSqlSupport.SwitchAsync(client, "groups/Cash/versions",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK kasa farkı"));
        using (var refused = await TransitionStopSqlSupport.PostAsync(client, cashPath, cashReject))
            Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);

        // Restart Stock (Cash stays stopped): each path writes exactly one count adjustment and one decision for its count, and
        // the same key replays without a second one.
        await TransitionStopSqlSupport.SwitchAsync(client, "groups/Stock/versions",
            new RecordTransitionGroupRequestV1("1", true, "SENTETIK sayım açıklandı"));
        var ownKey = "SENTETIK-m3-own-" + Guid.NewGuid().ToString("N");
        using (var approved = await TransitionStopSqlSupport.PostAsync(client, ownPath, ownBody, ownKey))
            Assert.True(approved.StatusCode == HttpStatusCode.Created, $"{approved.StatusCode} {await approved.Content.ReadAsStringAsync()}");
        Assert.Equal((1, 1), (await MovementsForAsync(run, own.CountId), await DecisionsForAsync(run, own.CountId)));
        var workKey = "SENTETIK-m3-work-" + Guid.NewGuid().ToString("N");
        using (var approved = await TransitionStopSqlSupport.PostAsync(client, workPath, workBody, workKey))
            Assert.True(approved.StatusCode == HttpStatusCode.OK, $"{approved.StatusCode} {await approved.Content.ReadAsStringAsync()}");
        Assert.Equal((1, 1), (await MovementsForAsync(run, work.CountId), await DecisionsForAsync(run, work.CountId)));
        Assert.Equal((2, 2), (await MovementsAsync(run), await DecisionsAsync(run)));

        using (var replay = await TransitionStopSqlSupport.PostAsync(client, workPath, workBody, workKey))
        {
            Assert.True(replay.StatusCode == HttpStatusCode.OK, $"{replay.StatusCode} {await replay.Content.ReadAsStringAsync()}");
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }

        using (var replay = await TransitionStopSqlSupport.PostAsync(client, ownPath, ownBody, ownKey))
            Assert.True(replay.StatusCode == HttpStatusCode.OK, $"{replay.StatusCode} {await replay.Content.ReadAsStringAsync()}");
        Assert.Equal((1, 1), (await MovementsForAsync(run, work.CountId), await DecisionsForAsync(run, work.CountId)));
        Assert.Equal((2, 2), (await MovementsAsync(run), await DecisionsAsync(run)));

        static Task<int> MovementsAsync(Run run) =>
            run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = 6");

        static Task<int> DecisionsAsync(Run run) => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCountDecisions");

        static Task<int> DecisionsForAsync(Run run, Guid countId) =>
            run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCountDecisions WHERE CountId = @id", ("@id", countId));

        static Task<int> MovementsForAsync(Run run, Guid countId) => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Kind = 6 AND Id IN "
            + "(SELECT MovementId FROM inventory.StockCountDecisions WHERE CountId = @id)", ("@id", countId));
    }
}
