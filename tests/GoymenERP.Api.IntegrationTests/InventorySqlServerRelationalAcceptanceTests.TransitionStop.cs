using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (#1189 7884088731; review #1502 A P2-1 / B P1-1) on a REAL SQL Server and the real host: a stock count
/// decision is refused while Stock is stopped on BOTH paths — its own endpoint and the "Onaylarım" decision — with zero new
/// stock movements (count adjustments) and no decision row; a cash receipt rejection through Onaylarım stays open while only
/// Stock is stopped and is refused once Cash is stopped; after the restart the own endpoint writes exactly one movement and
/// the Onaylarım path is let through to the owner.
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
        var work = Count(second.LabelId, second.LabelVersion, "99");
        await using (var seed = run.Store(CompanyA))
        {
            await seed.Store.RecordStockCountAsync(own, Metadata(run), static _ => Task.CompletedTask);
            await seed.Store.RecordStockCountAsync(work, Metadata(run), static _ => Task.CompletedTask);
        }

        await GrantTransitionAsync(run, TestUsers.CompanyA, ErpPermissions.InventoryStockCountApprove,
            SettingsTransitionPermissionsV1.StopManage, ErpPermissions.FinancePartyLedgerRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        var ownPath = $"/api/v1/inventory/stock-counts/{own.CountId:D}/decision";
        var workPath = $"/api/v1/work/decisions/inventory.stock-count.v1/{work.CountId:D}";
        object ownBody = new { decision = "Approve", reason = "SENTETIK sayım onayı" };
        object workBody = new { expectedVersion = "1", approve = true, reason = "SENTETIK iş kutusundan sayım onayı" };
        Assert.Equal((0, 0), (await MovementsAsync(run), await DecisionsAsync(run)));

        // Stock stopped: both paths 423, zero new movements, zero decisions.
        await SwitchAsync(client, "groups/Stock/versions", new RecordTransitionGroupRequestV1("0", false, "SENTETIK stok farkı"));
        using (var refused = await PostAsync(client, ownPath, ownBody)) Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        using (var refused = await PostAsync(client, workPath, workBody)) Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);
        Assert.Equal((0, 0), (await MovementsAsync(run), await DecisionsAsync(run)));

        // Another group stays open: a cash receipt rejection (it writes the reversal on the decision day) reaches its owner.
        var cashPath = $"/api/v1/work/decisions/finance.cash-receipt.v1/{Guid.NewGuid():D}";
        object cashReject = new { expectedVersion = "1", approve = false, reason = "SENTETIK kasa tahsilatı reddi" };
        using (var open = await PostAsync(client, cashPath, cashReject))
            Assert.True(open.StatusCode is not HttpStatusCode.Locked and not HttpStatusCode.ServiceUnavailable, open.StatusCode.ToString());
        await SwitchAsync(client, "groups/Cash/versions", new RecordTransitionGroupRequestV1("0", false, "SENTETIK kasa farkı"));
        using (var refused = await PostAsync(client, cashPath, cashReject)) Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);

        // Restart Stock (Cash stays stopped): the own endpoint writes exactly one count adjustment and one decision.
        await SwitchAsync(client, "groups/Stock/versions", new RecordTransitionGroupRequestV1("1", true, "SENTETIK sayım açıklandı"));
        using (var approved = await PostAsync(client, ownPath, ownBody))
            Assert.True(approved.StatusCode == HttpStatusCode.Created, $"{approved.StatusCode} {await approved.Content.ReadAsStringAsync()}");
        Assert.Equal((1, 1), (await MovementsAsync(run), await DecisionsAsync(run)));
        // The Onaylarım path is no longer refused by the guard: it reaches the owner. In this host the owner's stock-count
        // decision through Work answers 503 even before any stop (pre-existing, unrelated to M3; the Work host facts drive it
        // directly), so it writes nothing here: the open-path count for Work is the guard's pass-through, not a movement.
        using (var reached = await PostAsync(client, workPath, workBody))
            Assert.True(reached.StatusCode is not HttpStatusCode.Locked, reached.StatusCode.ToString());
        Assert.Equal((1, 1), (await MovementsAsync(run), await DecisionsAsync(run)));

        static Task<int> MovementsAsync(Run run) =>
            run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = 6");

        static Task<int> DecisionsAsync(Run run) => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCountDecisions");
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", "SENTETIK-m3-" + Guid.NewGuid().ToString("N"));
        request.Headers.Add("X-Correlation-Id", "m3-" + Guid.NewGuid().ToString("N"));
        return await client.SendAsync(request);
    }

    private static async Task SwitchAsync(HttpClient client, string path, object body)
    {
        using var response = await PostAsync(client, "/api/v1/settings/company-policies/transition-control/" + path, body);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task GrantTransitionAsync(Run run, string developmentUser, params string[] permissions)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var link = await database.ExternalIdentities.SingleOrDefaultAsync(row =>
            row.Issuer == GoymenERP.Api.Security.BootstrapIdentityOptions.Issuer && row.Subject == developmentUser);
        var actor = link?.UserId ?? Guid.NewGuid();
        if (link is null)
        {
            database.Users.Add(new UserAccount(actor, "SENTETIK M3 kullanıcısı", null));
            database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor,
                GoymenERP.Api.Security.BootstrapIdentityOptions.Issuer, developmentUser));
        }

        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"M3-{roleId:N}", "SENTETIK M3 rolü", true);
        foreach (var permission in permissions) role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null,
            approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, CompanyA);
        database.Roles.Add(role);
        database.RoleAssignments.Add(assignment);
        await database.SaveChangesAsync();
    }
}
