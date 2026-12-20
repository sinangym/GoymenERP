using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (YOL-D64; #1189 7871442056, 7884088731) on a REAL SQL Server and the real host: the per-group switches and the
/// automatic-stop setting on the K3 record path; a stopped Bank refuses a bank command only (stock, party and invoices stay
/// open), a stopped Stock refuses a stock command only — also from the "Onaylarım" decision of its kind — both stopped refuse
/// both, a caller without any module right gets 403 first, restart reopens, another company is untouched, and the
/// forward-fix Down. Every grant is SENTETIK.
/// </summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    private const string TransitionRoot = "/api/v1/settings/company-policies/transition-control";
    private static readonly string BankCommand = $"/api/v1/finance/credit-movements/{Guid.NewGuid():D}/decision";
    private static readonly string PartyCommand = $"/api/v1/finance/party-offsets/{Guid.NewGuid():D}/approval";
    private static readonly string StockCommand = $"/api/v1/inventory/stock-counts/{Guid.NewGuid():D}/decision";
    private const string InvoiceCommand = "/api/v1/sales/invoices";

    [SqlServerFact]
    public async Task Transition_groups_stop_and_restart_only_their_own_writes_per_company_with_K3_records_and_forward_fix()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsTransitionPermissionsV1.StopManage);
        await run.GrantAsync(TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryStockCountApprove);
        // Any finance right lets the guard reveal a stopped finance group (403 first otherwise); SENTETIK.
        await run.GrantAsync(TestUsers.CompanyA, CompanyA, ErpPermissions.FinancePartyLedgerRead);
        await run.GrantAsync(TestUsers.CompanyA, CompanyB, ErpPermissions.InventoryStockCountApprove);
        var viewerSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        using var manager = run.Client(subject, CompanyA);
        using var foreign = run.Client(subject, CompanyB);
        using var viewer = run.Client(viewerSubject, CompanyA);
        var guard = Assert.IsType<SqlOperation>(new AddTransitionGroupSwitches().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        // Nothing recorded: every group open, automatic stop off; another person without the name sees and records nothing.
        var initial = (await manager.GetFromJsonAsync<TransitionControlViewV1>(TransitionRoot))!;
        Assert.Equal(CompanyA, initial.CompanyId);
        Assert.Equal(TransitionGroupsV1.All, initial.Groups.Select(group => group.Group));
        Assert.All(initial.Groups, group => Assert.Equal((TransitionGroupStateV1.NotRecorded, true, "0", 0),
            (group.State, group.Open, group.Version, group.Versions.Count)));
        Assert.Equal((false, "0"), (initial.AutoStopEnabled, initial.AutoStopVersion));
        using (var denied = await viewer.GetAsync(TransitionRoot)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var stopBank = new RecordTransitionGroupRequestV1("0", false, "SENTETIK banka mutabakatında açıklanamayan fark");
        using (var denied = await viewer.SendAsync(Json(Group("Bank"), "t-denied", stopBank)))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var noReason = await manager.SendAsync(Json(Group("Bank"), "t-reason", stopBank with { Reason = " " })))
            await ProblemAsync(noReason, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.ReasonRequired);
        using (var noValue = await manager.SendAsync(Json(Group("Bank"), "t-value", stopBank with { Active = null })))
            await ProblemAsync(noValue, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        using (var unknown = await manager.SendAsync(Json(Group("bank"), "t-unknown", stopBank)))
            await ProblemAsync(unknown, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        // Starting an unrecorded (open) group is the value in force: a no-op, nothing recorded.
        await run.CommandAsync(manager, Group("Stock"), "t-start-noop", new RecordTransitionGroupRequestV1("0", true, "SENTETIK zaten açık"));
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions]"));
        foreach (var path in new[] { BankCommand, PartyCommand, StockCommand, InvoiceCommand })
            await AssertReachesModuleAsync(manager, path);

        // Bank stopped (K3: recorded once, replayed with the same key, a stale version refused): only the bank command stops.
        await run.CommandAsync(manager, Group("Bank"), "t-stop-bank", stopBank);
        await run.CommandAsync(manager, Group("Bank"), "t-stop-bank", stopBank, replay: true);
        using (var stale = await manager.SendAsync(Json(Group("Bank"), "t-stale", stopBank)))
            await ProblemAsync(stale, HttpStatusCode.Conflict, CompanyPolicyProblemCodesV1.VersionConflict);
        await AssertStoppedAsync(manager, BankCommand, "Bank");
        foreach (var path in new[] { PartyCommand, StockCommand, InvoiceCommand })
            await AssertReachesModuleAsync(manager, path);
        await AssertReachesModuleAsync(foreign, BankCommand);
        var bankStopped = (await manager.GetFromJsonAsync<TransitionControlViewV1>(TransitionRoot))!;
        var bank = bankStopped.Groups.Single(group => group.Group == "Bank");
        Assert.Equal((TransitionGroupStateV1.Stopped, false, "1"), (bank.State, bank.Open, bank.Version));
        Assert.Equal(("1", false, "SENTETIK banka mutabakatında açıklanamayan fark"),
            (bank.Versions[0].Version, bank.Versions[0].Value, bank.Versions[0].Reason));
        Assert.All(bankStopped.Groups.Where(group => group.Group != "Bank"), group => Assert.True(group.Open));
        await using (var port = run.Port(CompanyA))
        {
            var answer = await ((ISettingsTransitionGroupProviderV1)port.Value).GetGroupsAsync(CompanyA);
            Assert.Equal(["Bank"], answer.StoppedAmong(TransitionGroupsV1.All));
        }
        await using (var port = run.Port(CompanyB))
            Assert.Empty((await ((ISettingsTransitionGroupProviderV1)port.Value).GetGroupsAsync(CompanyB)).StoppedAmong(TransitionGroupsV1.All));

        // Stock stopped as well: both commands stop, the others stay open; restarting Bank reopens only the bank command.
        await run.CommandAsync(manager, Group("Stock"), "t-stop-stock",
            new RecordTransitionGroupRequestV1("0", false, "SENTETIK stok sayım farkı"));
        await AssertStoppedAsync(manager, StockCommand, "Stock");
        await AssertStoppedAsync(manager, BankCommand, "Bank");
        await AssertReachesModuleAsync(manager, PartyCommand);
        await AssertReachesModuleAsync(manager, InvoiceCommand);
        await AssertReachesModuleAsync(foreign, StockCommand);
        await run.CommandAsync(manager, Group("Bank"), "t-restart-bank",
            new RecordTransitionGroupRequestV1("1", true, "SENTETIK fark açıklandı; GM kararıyla devam"));
        await AssertReachesModuleAsync(manager, BankCommand);
        await AssertStoppedAsync(manager, StockCommand, "Stock");
        // The "Onaylarım" decision follows its kind: a stock count decision stops with Stock, a credit movement (Bank) does
        // not; a caller without any inventory right gets 403 before learning that Stock is stopped.
        await AssertStoppedAsync(manager, $"/api/v1/work/decisions/inventory.stock-count.v1/{Guid.NewGuid():D}", "Stock");
        await AssertReachesModuleAsync(manager, $"/api/v1/work/decisions/finance.credit-movement.v1/{Guid.NewGuid():D}");
        using (var hidden = await viewer.SendAsync(Json(StockCommand, $"g-{Guid.NewGuid():N}", new { expectedVersion = "1" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
            Assert.DoesNotContain(TransitionProblemCodesV1.GroupStopped, await hidden.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        await run.CommandAsync(manager, Group("Stock"), "t-restart-stock",
            new RecordTransitionGroupRequestV1("1", true, "SENTETIK sayım düzeltildi"));
        await AssertReachesModuleAsync(manager, StockCommand);

        // The automatic stop starts off and is recorded on as its own key.
        await run.CommandAsync(manager, TransitionRoot + "/auto-stop/versions", "t-auto",
            new RecordTransitionAutoStopRequestV1("0", true, "SENTETIK otomatik durdurma denemesi"));
        var current = (await manager.GetFromJsonAsync<TransitionControlViewV1>(TransitionRoot))!;
        Assert.Equal((true, "1"), (current.AutoStopEnabled, current.AutoStopVersion));
        Assert.Equal(["0", "2", "0", "2"], current.Groups.Select(group => group.Version));
        Assert.All(current.Groups, group => Assert.True(group.Open));
        Assert.Equal(5, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.TransitionControl'"));
        Assert.Equal(0, await run.CountAsync($"SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [CompanyId] = '{CompanyB:D}'"));

        var invalid = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"INSERT INTO [settings].[CompanyPolicyVersions] ([CompanyId],[PolicyKey],[Version],[BooleanValue],[WholeNumberValue],[RecordedAtUtc],[RecordedBy],[Reason]) VALUES ('{CompanyA:D}','transition.group-active.bank',3,NULL,1,SYSUTCDATETIME(),N'SENTETIK',N'SENTETIK')"));
        Assert.Equal(547, invalid.Number);
        var refusedDown = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52680, refusedDown.Number);
        Assert.Equal(5, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] LIKE 'transition.%'"));

        static string Group(string group) => $"{TransitionRoot}/groups/{group}/versions";
    }

    private static async Task AssertStoppedAsync(HttpClient client, string path, string group)
    {
        using var response = await client.SendAsync(Json(path, $"g-{Guid.NewGuid():N}", new { expectedVersion = "1" }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Locked, $"{path}: {response.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(TransitionProblemCodesV1.GroupStopped, problem.RootElement.GetProperty("code").GetString());
        Assert.Contains(group, problem.RootElement.GetProperty("groups").EnumerateArray().Select(item => item.GetString()));
    }

    /// <summary>The module itself answers (whatever its refusal), which proves the guard let the write through.</summary>
    private static async Task AssertReachesModuleAsync(HttpClient client, string path)
    {
        using var response = await client.SendAsync(Json(path, $"g-{Guid.NewGuid():N}", new { expectedVersion = "1" }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode is not HttpStatusCode.Locked and not HttpStatusCode.ServiceUnavailable,
            $"{path}: {response.StatusCode} {body}");
        Assert.DoesNotContain(TransitionProblemCodesV1.GroupStopped, body, StringComparison.Ordinal);
    }
}
