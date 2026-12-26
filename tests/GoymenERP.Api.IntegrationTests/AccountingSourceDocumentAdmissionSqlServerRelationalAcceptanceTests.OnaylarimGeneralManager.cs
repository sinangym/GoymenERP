using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// WRK-03 slice 3 over the real host and real SQL Server: the General Manager decides a Finance payment rejection's reversal
/// directly from its Onaylarım row (GET/POST /api/v1/work/decisions/accounting.journal-reversal-general-manager.v1/{id}), which
/// calls the owner's existing General Manager commands. Every amount, grant and proposal is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string GeneralManagerOnaylarimKind = "accounting.journal-reversal-general-manager.v1";

    [SqlServerFact]
    public async Task Onaylarim_general_manager_approves_a_finance_rejection_reversal_above_the_limit_once_and_a_replay_writes_no_second_journal()
    {
        var (run, manager, generalManager, journal, proposal) = await WaitingGeneralManagerReversalOnSql("gm-approve");
        await using var owned = run;
        using var managerClient = run.Client(TestUsers.CompanyAViewer);
        using var gm = run.Client(TestUsers.GroupAdmin);

        // The preview: the step's stored amount, the reversed journal and the first approver with the time, from the owner.
        var total = await run.ScalarAsync<decimal>(
            "SELECT TotalDebit FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal));
        var approvedAt = await run.ScalarAsync<DateTimeOffset>(
            "SELECT ManagerApprovedAtUtc FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal));
        var preview = await GeneralManagerPreviewAsync(gm, proposal);
        Assert.Equal(("2", true, true), (preview.GetProperty("sourceVersion").GetString(), preview.GetProperty("pending").GetBoolean(),
            preview.GetProperty("rejectionSupported").GetBoolean()));
        var human = preview.GetProperty("generalManagerJournal");
        Assert.Equal(total, decimal.Parse(human.GetProperty("totalDebit").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(("FinanceRejectionReversal", journal, manager, true), (human.GetProperty("recordKind").GetString(),
            human.GetProperty("sourceDocumentId").GetGuid(), human.GetProperty("firstApprovedBy").GetGuid(), human.GetProperty("canDecide").GetBoolean()));
        Assert.Equal(approvedAt.ToUniversalTime(), human.GetProperty("firstApprovedAtUtc").GetDateTimeOffset().ToUniversalTime());
        Assert.Equal(JsonValueKind.String, human.GetProperty("financeRejectionEventId").ValueKind);

        // The Accounting Manager who approved first holds the General Manager permission too: CanDecide false with the code,
        // and the owner's coded refusal if they decide anyway. Nothing changes.
        var own = (await GeneralManagerPreviewAsync(managerClient, proposal)).GetProperty("generalManagerJournal");
        Assert.Equal((false, "excluded_actor:first_approver"),
            (own.GetProperty("canDecide").GetBoolean(), own.GetProperty("cannotDecideReason").GetString()));
        using (var refused = await managerClient.SendAsync(GeneralManagerCommand(proposal, Key("gm-own"), true, null)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal("work_decision_rejected", JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        }
        await AssertWaitingOnSql(run, proposal, journal, manager, 0.01m, 1, true);

        var key = Key("gm-onaylarim-approve");
        var first = await GeneralManagerDecideAsync(gm, proposal, key, true, null);
        Assert.Equal(("Approved", false), (first.Body.GetProperty("state").GetString(), first.Body.GetProperty("replayed").GetBoolean()));
        var replay = await GeneralManagerDecideAsync(gm, proposal, key, true, null);
        Assert.Equal(("Approved", true, first.Body.GetProperty("originalCorrelationId").GetString()), (replay.Body.GetProperty("state").GetString(),
            replay.Body.GetProperty("replayed").GetBoolean(), replay.Body.GetProperty("originalCorrelationId").GetString()));
        Assert.Equal("true", replay.Replayed);

        // Exactly one reversal journal; the original and its reversal net to zero on every account.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=2 AND Version=3 " +
            "AND DecidedByUserId=@g AND ReversalJournalId IS NOT NULL", ("@c", CompanyA), ("@p", proposal), ("@g", generalManager)));
        Assert.Equal(1, await ReversalJournalCountOnSql(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=2 AND DecidedBy=@g",
            ("@c", CompanyA), ("@p", proposal), ("@g", generalManager)));
        const string bothJournals = "FROM accounting.JournalLines WHERE CompanyId=@c AND (JournalId=@j OR JournalId=" +
            "(SELECT ReversalJournalId FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p))";
        Assert.True(await run.ScalarAsync<int>("SELECT COUNT(*) " + bothJournals, ("@c", CompanyA), ("@j", journal), ("@p", proposal)) >= 4);
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId, SUM(Debit - Credit) AS Net " + bothJournals + " GROUP BY AccountId) x WHERE x.Net <> 0",
            ("@c", CompanyA), ("@j", journal), ("@p", proposal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND IdempotencyKeyHash=@h",
            ("@c", CompanyA), ("@h", AccountingJournalReversalServiceV1.JournalReversalApprovalKeyHash(key))));

        // The decided row is no longer decidable.
        var terminal = await GeneralManagerPreviewAsync(gm, proposal);
        Assert.Equal(("3", false, false), (terminal.GetProperty("sourceVersion").GetString(), terminal.GetProperty("pending").GetBoolean(),
            terminal.GetProperty("rejectionSupported").GetBoolean()));
        Assert.False(terminal.TryGetProperty("generalManagerJournal", out _));
    }

    [SqlServerFact]
    public async Task Onaylarim_general_manager_rejection_of_a_finance_rejection_reversal_keeps_the_reason_writes_no_journal_and_replays()
    {
        var (run, _, generalManager, journal, proposal) = await WaitingGeneralManagerReversalOnSql("gm-reject");
        await using var owned = run;
        using var gm = run.Client(TestUsers.GroupAdmin);
        using (var invalid = await gm.SendAsync(GeneralManagerCommand(proposal, Key("gm-no-reason"), false, null)))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var key = Key("gm-onaylarim-reject");
        const string reason = "SENTETIK onaylarim genel mudur reddi";
        var first = await GeneralManagerDecideAsync(gm, proposal, key, false, reason);
        Assert.Equal(("Rejected", false), (first.Body.GetProperty("state").GetString(), first.Body.GetProperty("replayed").GetBoolean()));
        var replay = await GeneralManagerDecideAsync(gm, proposal, key, false, reason);
        Assert.Equal(("Rejected", true), (replay.Body.GetProperty("state").GetString(), replay.Body.GetProperty("replayed").GetBoolean()));
        using (var changed = await gm.SendAsync(GeneralManagerCommand(proposal, key, false, "SENTETIK baska gerekce")))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND Version=3 " +
            "AND DecidedByUserId=@g AND DecisionReason=@r AND ReversalJournalId IS NULL",
            ("@c", CompanyA), ("@p", proposal), ("@g", generalManager), ("@r", reason)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=3 " +
            "AND DecidedBy=@g AND DecisionReason=@r", ("@c", CompanyA), ("@p", proposal), ("@g", generalManager), ("@r", reason)));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.ReversalRejected, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(0, await ReversalJournalCountOnSql(run, journal));
    }

    /// <summary>
    /// A Finance payment rejection's reversal proposal that the Accounting Manager approved through Onaylarım above a recorded
    /// company limit (0.01 TL), so it waits for the General Manager with one step and no journal.
    /// </summary>
    private static async Task<(Run Run, Guid Manager, Guid GeneralManager, Guid Journal, Guid Proposal)> WaitingGeneralManagerReversalOnSql(
        string purpose)
    {
        var run = await Run.StartAsync(true, JournalCurrency("TRY"));
        try
        {
            // The Finance admission switch is opened explicitly, as the other Finance facts do.
            run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
            await OpenVoucherPeriod(run);
            var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve,
                ErpPermissions.AccountingJournalsRead, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
            await run.GrantAsync(TestUsers.CompanyA, SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
            var generalManager = await run.GrantAsync(TestUsers.GroupAdmin, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
            using var editor = run.Client(TestUsers.CompanyA);
            using var client = run.Client(TestUsers.CompanyAViewer);
            await RecordJournalGmLimitAsync(editor, "0", 0.01m);
            var (journal, proposal) = await LinkedProposalOnSql(run, 1);
            var waiting = await OnaylarimDecideAsync(client, proposal, Key(purpose + "-manager"), true, null);
            Assert.Equal("AwaitingGeneralManager", waiting.GetProperty("state").GetString());
            await AssertWaitingOnSql(run, proposal, journal, manager, 0.01m, 1, true);
            return (run, manager, generalManager, journal, proposal);
        }
        catch
        {
            await run.DisposeAsync();
            throw;
        }
    }

    private static string GeneralManagerOnaylarimPath(Guid proposal) => $"/api/v1/work/decisions/{GeneralManagerOnaylarimKind}/{proposal:D}";

    private static async Task<JsonElement> GeneralManagerPreviewAsync(HttpClient client, Guid proposal)
    {
        using var response = await client.GetAsync(GeneralManagerOnaylarimPath(proposal));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<(JsonElement Body, string? Replayed)> GeneralManagerDecideAsync(HttpClient client, Guid proposal, string key,
        bool approve, string? reason)
    {
        using var response = await client.SendAsync(GeneralManagerCommand(proposal, key, approve, reason));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return (JsonDocument.Parse(body).RootElement.Clone(),
            response.Headers.TryGetValues("Idempotency-Replayed", out var values) ? values.Single() : null);
    }

    private static HttpRequestMessage GeneralManagerCommand(Guid proposal, string key, bool approve, string? reason)
    {
        var request = Command(HttpMethod.Post, GeneralManagerOnaylarimPath(proposal), key);
        request.Content = JsonContent.Create(new { expectedVersion = "2", approve, reason });
        return request;
    }
}
