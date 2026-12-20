using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (#1189 7871442056 item 2, 7884088731) on a REAL SQL Server and the real host: an M1 reconciliation difference
/// in the party (cari) group stops nothing while the automatic stop is off (the decided start); with it recorded on, the next
/// report dated the business day and read by a holder of the stop name stops ONLY the party group, as the system and once
/// (a reader without the name, and a past or future report showing the same difference, record nothing) — a party command is refused while a bank command, a stock
/// command and the ledger (control-account rows) stay open. Every account, amount, party and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string TransitionControlPath = "/api/v1/settings/company-policies/transition-control";

    [SqlServerFact]
    public async Task A_party_difference_stops_nothing_while_the_automatic_stop_is_off_and_only_the_party_group_when_it_is_on()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        await MigrateFinanceAsync(run, lira);
        // A collection of 30 without a voucher: the party ledger holds it, the ledger does not — one party Difference line.
        await RecordReceiptAsync(run, lira, "30.00");
        // The company's business day (Settings' business date: Europe/Istanbul).
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        const string stopManager = TestUsers.GroupAdmin;
        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage, ErpPermissions.InventoryStockCountApprove,
            ErpPermissions.FinancePartyLedgerRead);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve, ErpPermissions.FinancePartyLedgerRead,
            ErpPermissions.FinancePartyLedgerAmountRead, ErpPermissions.FinanceTreasuryBalanceRead);
        await run.GrantAsync(stopManager, SettingsTransitionPermissionsV1.StopManage);
        var party = await CreateControlAccountAsync(run, "transition-party",
            new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
        await ApproveControlAccountAsync(run, party, "transition-party");

        // Automatic stop not recorded (off): the difference is reported and nothing is stopped or recorded.
        var off = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today);
        Assert.Equal([AccountingSubledgerKindsV1.Party], off.Lines.Where(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Difference)
            .Select(line => line.SubledgerKind).Distinct().ToArray());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM settings.CompanyPolicyVersions"));
        using var manager = run.Client(Preparer);
        await AssertWriteAsync(manager, PartyWrite(), locked: false);

        // Automatic stop on: the next report stops the party group only, as the system, with the owner's evidence.
        using var stopper = run.Client(stopManager);
        using (var enable = await stopper.SendAsync(WithBody(Command(HttpMethod.Post, TransitionControlPath + "/auto-stop/versions", Key("auto")),
                   new RecordTransitionAutoStopRequestV1("0", true, "SENTETIK otomatik durdurma açık"))))
            Assert.Equal(HttpStatusCode.NoContent, enable.StatusCode);
        // A reader without the stop name, or a report not dated today, triggers nothing (review B (1) option (a), A P2-4).
        Assert.Equal(1, (await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today)).Summary.DifferenceCount);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM settings.CompanyPolicyVersions"));
        await run.GrantAsync(ReconciliationReader, SettingsTransitionPermissionsV1.StopManage);
        // Review B P3-5: the past and the future report SHOW the same party difference (the collection is dated 2026-11-20),
        // read by a holder of the stop name with the automatic stop on, and still record nothing: only the date protects.
        foreach (var other in new[] { today.AddDays(-1), today.AddDays(1) })
        {
            var dated = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, other);
            Assert.Equal(1, dated.Summary.DifferenceCount);
            Assert.Equal([AccountingSubledgerKindsV1.Party], dated.Lines
                .Where(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Difference)
                .Select(line => line.SubledgerKind).Distinct().ToArray());
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM settings.CompanyPolicyVersions WHERE PolicyKey LIKE N'transition.group-active.%'"));
        }
        var on = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today);
        var view = (await stopper.GetFromJsonAsync<TransitionControlViewV1>(TransitionControlPath))!;
        var partyGroup = view.Groups.Single(group => group.Group == TransitionGroupsV1.Party);
        Assert.Equal((TransitionGroupStateV1.Stopped, "1"), (partyGroup.State, partyGroup.Version));
        Assert.Equal(ISettingsTransitionAutoStopV1.AutomaticActorId, partyGroup.Versions[0].RecordedBy);
        Assert.Contains(on.Receipt.SourceVersion, partyGroup.Versions[0].Reason, StringComparison.Ordinal);
        Assert.All(view.Groups.Where(group => group.Group != TransitionGroupsV1.Party),
            group => Assert.Equal(TransitionGroupStateV1.NotRecorded, group.State));

        await AssertWriteAsync(manager, PartyWrite(), locked: true);
        await AssertWriteAsync(manager, $"/api/v1/finance/credit-movements/{Guid.NewGuid():D}/decision", locked: false);
        await AssertWriteAsync(manager, $"/api/v1/inventory/stock-counts/{Guid.NewGuid():D}/decision", locked: false);
        // The ledger side stays open: a control-account row is still prepared (201).
        using (var ledger = await manager.SendAsync(WithBody(Command(HttpMethod.Post, ControlAccountsPath, Key("transition-ledger")),
                   new { accountId = Bank102, subledgerKind = AccountingSubledgerKindsV1.Bank, scopeId = FinanceBank })))
            Assert.True(ledger.StatusCode != HttpStatusCode.Locked, await ledger.Content.ReadAsStringAsync());

        // A further report with the same difference records nothing new; one System audit event exists.
        await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM settings.CompanyPolicyVersions WHERE PolicyKey LIKE N'transition.group-active.%'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Settings.TransitionControl' AND Operation = N'AutoStop' "
            + "AND ActorType = N'System' AND ActorId = @a", ("@a", ISettingsTransitionAutoStopV1.AutomaticActorId)));

        static string PartyWrite() => $"/api/v1/finance/party-offsets/{Guid.NewGuid():D}/approval";

        static HttpRequestMessage WithBody(HttpRequestMessage request, object content)
        {
            request.Content = JsonContent.Create(content);
            return request;
        }

        static async Task AssertWriteAsync(HttpClient client, string path, bool locked)
        {
            using var response = await client.SendAsync(WithBody(Command(HttpMethod.Post, path, Key("transition-write")), new { expectedVersion = "1" }));
            var body = await response.Content.ReadAsStringAsync();
            Assert.True((response.StatusCode == HttpStatusCode.Locked) == locked, $"{path}: {response.StatusCode} {body}");
            Assert.NotEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            if (locked) Assert.Contains(TransitionProblemCodesV1.GroupStopped, body, StringComparison.Ordinal);
        }
    }
}
