using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D298 on a REAL SQL Server through the REAL host: the approval duties are first set up, and recovered once the general duty's
/// person has a closed account, by one person who starts it and another who approves it. SENTETIK.
/// </summary>
public sealed partial class SettingsExchangeRateSqlServerRelationalAcceptanceTests
{
    private const string SetupPath = Root + "/approval-duties/setup";
    private const string DecisionPath = SetupPath + "/decision";
    private const string SetupStart = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart;
    private const string SetupApprove = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove;

    [SqlServerFact]
    public async Task The_first_setup_takes_two_independent_people_and_closes_for_good_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync();
        var people = await ApproversAsync(run);
        var (starter, approver) = await SetupPeopleAsync(run);
        using var start = run.Client(starter.Subject, CompanyA);
        using var approve = run.Client(approver.Subject, CompanyA);
        using var general = run.Client(people.General.Subject, CompanyA);

        // A reader of the rates learns nothing about the setup; the starter names neither themselves nor a stranger.
        using (var hidden = await general.GetAsync(SetupPath))
        {
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        }

        Assert.Equal(("0", "Initial", true, false), Setup(await run.JsonAsync(start, SetupPath)));
        var body = SetupBody(people, "0");
        await RefusedPathAsync(start, SetupPath, body with { GeneralApproverUserId = Guid.Parse(starter.ActorId) }, "s-self", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.DutiesSelfAppointment);
        await RefusedPathAsync(start, SetupPath, body with { FinanceApproverUserId = Guid.NewGuid() }, "s-stranger", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.ApprovalPersonNotActive);
        await RefusedPathAsync(start, SetupPath, body with { ExpectedVersion = "1" }, "s-stale", HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.VersionConflict);
        await run.CommandAsync(start, HttpMethod.Post, SetupPath, "s-1", body, HttpStatusCode.NoContent);
        await RefusedPathAsync(start, SetupPath, body, "s-2", HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.DutiesSetupPending);

        // Started is not in force: no duties, so a manual rate has nobody.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovalDuties]"));
        var decision = await SetupDecisionAsync(run, approve, "Approved");

        // The approver reads by name whom the setup appoints and who started it, without searching the company's people.
        var named = (await run.JsonAsync(approve, SetupPath)).GetProperty("pendingPeople").EnumerateArray()
            .ToDictionary(person => person.GetProperty("userId").GetGuid(), person => Text(person, "displayName"));
        Assert.Equal(new[] { body.FinanceApproverUserId!.Value, body.GeneralApproverUserId!.Value, body.SecondManagerUserId!.Value, Guid.Parse(starter.ActorId) }.Order(),
            named.Keys.Order());
        Assert.All(named.Values, name => Assert.False(string.IsNullOrWhiteSpace(name)));

        // Neither who started it nor who is named in it approves it, even with the approve name.
        await run.GrantAsync(starter.Subject, CompanyA, Read, SetupApprove);
        await run.GrantAsync(people.General.Subject, CompanyA, Read, SetupApprove);
        await run.GrantAsync(people.Second.Subject, CompanyA, Read, SetupApprove);
        foreach (var subject in new[] { starter.Subject, people.General.Subject, people.Second.Subject })
        {
            using var appointed = run.Client(subject, CompanyA);
            await RefusedPathAsync(appointed, DecisionPath, decision, "s-own-" + subject, HttpStatusCode.UnprocessableEntity,
                ExchangeRateProblemCodesV1.DutiesSetupNotIndependent);
        }

        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE [settings].[ExchangeRateDutiesSetups] "
            + "SET [Decision] = 'Approved', [DecidedBy] = [StartedBy], [DecidedAtUtc] = [StartedAtUtc]"))).Number);

        // Rejected with a reason, started again, and approved by two parallel requests once.
        await RefusedPathAsync(approve, DecisionPath, decision with { Decision = "Rejected" }, "s-noreason", HttpStatusCode.BadRequest, ExchangeRateProblemCodesV1.ReasonRequired);
        await run.CommandAsync(approve, HttpMethod.Post, DecisionPath, "s-reject", decision with { Decision = "Rejected", Reason = "SENTETIK ret" }, HttpStatusCode.NoContent);
        await run.CommandAsync(start, HttpMethod.Post, SetupPath, "s-3", body, HttpStatusCode.NoContent);
        var second = await SetupDecisionAsync(run, approve, "Approved");
        var answers = await Task.WhenAll(StatusAsync(approve, DecisionPath, "s-p1", second), StatusAsync(approve, DecisionPath, "s-p2", second));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], answers.Order());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovalDuties] WHERE [Version] = 1 "
            + $"AND [PublishedBy] = N'{approver.ActorId}' AND [ProposedBy] = N'{starter.ActorId}'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.approval-duties-setup-approved.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.approval-duties-setup-rejected.v1'"));

        // Closed for good: with the general duty's person able to act there is neither a second setup nor a recovery.
        Assert.Equal(("1", (string?)null, false, false), Setup(await run.JsonAsync(start, SetupPath)));
        await RefusedPathAsync(start, SetupPath, body with { ExpectedVersion = "1" }, "s-closed", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.DutiesSetupNotOpen);
        Assert.True((await run.JsonAsync(general, Root + "/approval-duties")).GetProperty("mayPublish").GetBoolean());
    }

    [SqlServerFact]
    public async Task A_recovery_opens_only_while_the_general_dutys_account_is_closed_and_frees_nobodys_own_rate_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync();
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (starter, approver) = await SetupPeopleAsync(run);
        using var start = run.Client(starter.Subject, CompanyA);
        using var approve = run.Client(approver.Subject, CompanyA);
        var replacement = Guid.Parse(people.Second.ActorId);
        var body = SetupBody(people, "1") with { GeneralApproverUserId = replacement };

        // The role taken away is not a closed account.
        await run.ExecuteAsync($"UPDATE [identity].[RoleAssignments] SET [ValidUntilUtc] = DATEADD(minute, -1, SYSUTCDATETIME()), "
            + $"[ValidFromUtc] = DATEADD(day, -2, SYSUTCDATETIME()) WHERE [UserId] = '{people.General.ActorId}'");
        await RefusedPathAsync(start, SetupPath, body, "r-0", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.DutiesSetupNotOpen);

        await AccountAsync(active: false);
        Assert.Equal(("1", "Recovery", true, false), Setup(await run.JsonAsync(start, SetupPath)));
        await RefusedPathAsync(start, SetupPath, body with { Reason = " " }, "r-reason", HttpStatusCode.BadRequest, ExchangeRateProblemCodesV1.ReasonRequired);
        await RefusedPathAsync(start, SetupPath, SetupBody(people, "1"), "r-closed", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.ApprovalPersonNotActive);

        // The starter's own rate waits: neither the people they name nor their approver decide it.
        await run.GrantAsync(starter.Subject, CompanyA, Read, Correct);
        await CorrectAsync(run, start, await VersionAsync(run, start), "USD", "42", "r-own");
        await run.CommandAsync(start, HttpMethod.Post, SetupPath, "r-1", body with { FinanceApproverUserId = replacement }, HttpStatusCode.NoContent);

        // The account opened again before the decision: the recovery is not open any more.
        await AccountAsync(active: true);
        await RefusedPathAsync(approve, DecisionPath, await SetupDecisionAsync(run, approve, "Approved"), "r-open", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.DutiesSetupNotOpen);
        await AccountAsync(active: false);
        await run.CommandAsync(approve, HttpMethod.Post, DecisionPath, "r-ok", await SetupDecisionAsync(run, approve, "Approved"), HttpStatusCode.NoContent);
        Assert.Equal("NoIndependentApprover", Text(Assert.Single(await PendingAsync(run, start)), "situation"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.approval-duties-setup-approved.v1' "
            + $"AND JSON_VALUE([BeforeJson], '$.generalApproverUserId') = N'{people.General.ActorId}' AND JSON_VALUE([AfterJson], '$.duties.generalApproverUserId') = N'{people.Second.ActorId}' "
            + "AND JSON_VALUE([AfterJson], '$.setup.reason') = N'SENTETIK kurulum'"));

        // The new holder can act, so it is closed again; another company never saw it.
        Assert.Equal(("2", (string?)null, false, false), Setup(await run.JsonAsync(start, SetupPath)));
        var (foreignSubject, _) = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Read, SetupStart);
        using var foreign = run.Client(foreignSubject, CompanyB);
        Assert.Equal(("0", "Initial", true, false), Setup(await run.JsonAsync(foreign, SetupPath)));

        Task AccountAsync(bool active) => run.ExecuteAsync(
            $"UPDATE [identity].[Users] SET [IsActive] = {(active ? 1 : 0)} WHERE [Id] = '{people.General.ActorId}'");
    }

    private static (string?, string?, bool, bool) Setup(JsonElement view) => (Text(view, "version"), Text(view, "openKind"),
        view.GetProperty("mayStart").GetBoolean(), view.GetProperty("mayApprove").GetBoolean());

    private static StartExchangeRateDutiesSetupRequestV1 SetupBody(Approvers people, string version) => new(version,
        Guid.Parse(people.Finance.ActorId), Guid.Parse(people.General.ActorId), Guid.Parse(people.Second.ActorId), "SENTETIK kurulum");

    private static async Task<(Person Starter, Person Approver)> SetupPeopleAsync(HostRun run)
    {
        var (startSubject, startActor) = await run.GrantAsync(TestUsers.GroupAdmin, CompanyA, Read, SetupStart);
        var (approveSubject, approveActor) = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, Read, SetupApprove);
        return (new Person(startSubject, startActor), new Person(approveSubject, approveActor));
    }

    private static async Task<DecideExchangeRateDutiesSetupRequestV1> SetupDecisionAsync(HostRun run, HttpClient client, string decision)
    {
        var view = await run.JsonAsync(client, SetupPath);
        return new DecideExchangeRateDutiesSetupRequestV1(Text(view, "version"), view.GetProperty("pending").GetProperty("setupId").GetGuid(), decision, null);
    }

    private static async Task SetUpDutiesAsync(HostRun run, Approvers people)
    {
        var (starter, approver) = await SetupPeopleAsync(run);
        using var start = run.Client(starter.Subject, CompanyA);
        using var approve = run.Client(approver.Subject, CompanyA);
        await run.CommandAsync(start, HttpMethod.Post, SetupPath, "setup-start", SetupBody(people, "0"), HttpStatusCode.NoContent);
        await run.CommandAsync(approve, HttpMethod.Post, DecisionPath, "setup-approve", await SetupDecisionAsync(run, approve, "Approved"), HttpStatusCode.NoContent);
    }
}
