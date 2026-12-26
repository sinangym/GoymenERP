using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The independent second approval of a manual exchange rate (user decision of 23 December 2026) on a REAL SQL Server through the REAL
/// host: no reader gets an unapproved rate, every changer is excluded, the duties are read from Settings, a changed rate needs a new
/// approval, and of two parallel decisions exactly one is written. Every person, grant and rate is SENTETIK.
/// </summary>
public sealed partial class SettingsExchangeRateSqlServerRelationalAcceptanceTests
{
    private const string Approve = SettingsExchangeRatePermissionManifestV1.Approve;
    private const string DutiesManage = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage;
    private const string FridayPath = Root + "/days/2026-10-16";

    private sealed record Person(string Subject, string ActorId);

    private sealed record Approvers(Person Finance, Person General, Person Second);

    [SqlServerFact]
    public async Task A_manual_rate_is_read_only_after_the_independent_approval_and_every_changer_is_excluded_on_real_sql()
    {
        // A running clock: a rate entered after the publication must not carry the publication's own instant.
        await using var run = await StartWithBulletinsAsync(TimeProvider.System);
        var people = await ApproversAsync(run);
        using var finance = run.Client(people.Finance.Subject, CompanyA);
        using var general = run.Client(people.General.Subject, CompanyA);

        // The finance duty's person enters 41.65: unused, and before any duty is published nobody can approve it.
        await CorrectAsync(run, finance, "2", "USD", "41.65", "a-1");
        Assert.Equal("41.6", await PortRateAsync(run, CompanyA, "USD"));
        var pending = Assert.Single(await PendingAsync(run, finance));
        Assert.Equal(("DutiesNotDefined", "41.65", "41.6", false), (Text(pending, "situation"), Text(pending, "sellingRate"),
            Text(pending, "rateInForce"), pending.GetProperty("canDecide").GetBoolean()));
        await RefusedAsync(general, await DecisionAsync(run, general, "Approved"), "d-0", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.ApprovalDutiesNotDefined);

        // Two people who never touched the rate set the duties up, so the general duty's person may decide the rate that waited meanwhile.
        await PublishDutiesAsync(run, people, "0");
        Assert.Equal(("AwaitingApproval", "General"), (Text(Assert.Single(await PendingAsync(run, general)), "situation"),
            Text(Assert.Single(await PendingAsync(run, general)), "requiredDuty")));
        await CorrectAsync(run, finance, await VersionAsync(run, finance), "USD", "41.66", "a-1b");
        await CorrectAsync(run, finance, await VersionAsync(run, finance), "USD", "41.65", "a-1c");
        // The finance duty's person never approves their own entry; the general duty's person does.
        await RefusedAsync(finance, await DecisionAsync(run, finance, "Approved"), "d-1", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.ApproverNotEligible);
        Assert.True(Assert.Single(await PendingAsync(run, general)).GetProperty("canDecide").GetBoolean());
        var decision = await DecisionAsync(run, general, "Approved");
        await RefusedAsync(general, decision with { ExpectedVersion = "2" }, "d-stale", HttpStatusCode.Conflict,
            ExchangeRateProblemCodesV1.VersionConflict);
        await RefusedAsync(general, decision with { Decision = "Rejected", Reason = " " }, "d-reason", HttpStatusCode.BadRequest,
            ExchangeRateProblemCodesV1.ReasonRequired);
        await run.CommandAsync(general, HttpMethod.Post, FridayPath + "/approvals", "d-2", decision, HttpStatusCode.NoContent);
        await run.CommandAsync(general, HttpMethod.Post, FridayPath + "/approvals", "d-2", decision, HttpStatusCode.NoContent, replayed: true);
        await RefusedAsync(general, decision with { Decision = "Rejected", Reason = "SENTETIK" }, "d-2", HttpStatusCode.Conflict,
            ExchangeRateProblemCodesV1.IdempotencyConflict);
        Assert.Equal("41.65", await PortRateAsync(run, CompanyA, "USD"));

        // Changed again by the general duty's person: both are changers now, so nobody independent is left; the approved rate stays in use.
        await CorrectAsync(run, general, await VersionAsync(run, general), "USD", "42", "a-2");
        Assert.Equal("41.65", await PortRateAsync(run, CompanyA, "USD"));
        pending = Assert.Single(await PendingAsync(run, finance));
        Assert.Equal(("NoIndependentApprover", "42", "41.65"), (Text(pending, "situation"), Text(pending, "sellingRate"), Text(pending, "rateInForce")));
        await RefusedAsync(finance, await DecisionAsync(run, finance, "Approved"), "d-3", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.NoIndependentApprover);

        // The history keeps every number with its decision; the audit event carries old and new.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals] WHERE [Decision] = 'Approved' "
            + "AND [Duty] = 'General' AND [PreviousRate] = 41.6 AND [PreviousProvenance] = 'Official' AND [NewRate] = 41.65 AND [DutiesVersion] = 1"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.approved.v1' "
            + "AND JSON_VALUE([BeforeJson], '$.sellingRate') = N'41.6' AND JSON_VALUE([AfterJson], '$.sellingRate') = N'41.65' "
            + "AND [PermissionCode] = N'settings.exchange-rates.approve'"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateRecords] WHERE [Provenance] = 'Manual'"));
        // The database refuses a self-approval even if the service were bypassed.
        var self = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[ExchangeRateApprovals] SET [DecidedBy] = [ChangedBy]"));
        Assert.Equal(547, self.Number);
    }

    [SqlServerFact]
    public async Task A_rate_without_an_official_number_waits_a_rejection_keeps_it_unused_and_another_company_sees_nothing_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync();
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Correct);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);

        // TCMB's day has no GBP: "kur bekliyor" while the manual number is undecided, plainly missing after the rejection.
        await CorrectAsync(run, editor, "2", "GBP", "55", "g-1");
        Assert.Equal(RateDayCode(ExchangeRateProblemCodesV1.AwaitingApproval, "2026-10-16"), Failure(await Resolve(editor, run, "2026-10-19", "GBP")));
        await using (var context = run.SettingsContext(CompanyA, out var company))
        {
            var answer = await new SettingsExchangeRateResolverV1(context, company, new FixedActor("SENTETIK-sales", CompanyA)).ResolveAsync(
                Day("2026-10-19"), ExchangeRateCurrencyIdentitiesV1.ForIsoCode("GBP"), SettingsCurrencyIdentitiesV1.TurkishLira);
            Assert.Equal((ExchangeRateResolutionStatesV1.Unavailable, null, ExchangeRateProblemCodesV1.AwaitingApproval),
                (answer.State, answer.SellingRate, answer.Code));
        }

        // Without the name: 403. Another company: neither the record nor the duties are reachable.
        var decision = await DecisionAsync(run, finance, "Rejected", "SENTETIK yanlış sayı");
        using (var forbidden = await editor.SendAsync(Json(HttpMethod.Post, FridayPath + "/approvals", "g-403", decision)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var (outsiderSubject, _) = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Read, Approve, DutiesManage);
        using (var outsider = run.Client(outsiderSubject, CompanyB))
        {
            await RefusedAsync(outsider, decision, "g-b", HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.VersionConflict);
            await RefusedAsync(outsider, decision with { ExpectedVersion = "0" }, "g-b0", HttpStatusCode.Conflict,
                ExchangeRateProblemCodesV1.ApprovalNotPending);
            Assert.Equal("0", Text(await run.JsonAsync(outsider, Root + "/approval-duties"), "version"));
        }

        await run.CommandAsync(finance, HttpMethod.Post, FridayPath + "/approvals", "g-reject", decision, HttpStatusCode.NoContent);
        Assert.Equal(RateDayCode("exchange_rate_currency_missing", "2026-10-16"), Failure(await Resolve(editor, run, "2026-10-19", "GBP")));
        await RefusedAsync(finance, decision with { ExpectedVersion = "4", Decision = "Approved" }, "g-again", HttpStatusCode.Conflict,
            ExchangeRateProblemCodesV1.ApprovalNotPending);

        // The same number may be proposed again after a rejection, as a new record with its own approval.
        await CorrectAsync(run, editor, "4", "GBP", "55", "g-2");
        await ApproveLatestAsync(run, people.Finance.Subject, "2026-10-16", "GBP", "g-3");
        Assert.Equal("55", await PortRateAsync(run, CompanyA, "GBP"));
        var states = (await run.JsonAsync(editor, $"{Root}?from=2026-10-16&to=2026-10-16")).GetProperty("days")[0].GetProperty("records")
            .EnumerateArray().Select(record => Text(record, "approvalState")).Where(state => state is not null);
        Assert.Equal(["Approved", "Rejected"], states);
    }

    [SqlServerFact]
    public async Task Two_parallel_decisions_write_one_and_a_parallel_change_never_slips_under_an_approval_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync();
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Correct);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);

        await CorrectAsync(run, editor, "2", "USD", "41.7", "p-1");
        var approve = await DecisionAsync(run, finance, "Approved");
        var answers = await Task.WhenAll(
            StatusAsync(finance, FridayPath + "/approvals", "p-approve", approve),
            StatusAsync(finance, FridayPath + "/approvals", "p-reject", approve with { Decision = "Rejected", Reason = "SENTETIK" }));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], answers.Order());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals]"));

        // An approval of 41.8 against a parallel change to 41.9: one of them loses on the day's version; 41.9 is never read unapproved.
        await CorrectAsync(run, editor, "4", "USD", "41.8", "p-2");
        var second = await DecisionAsync(run, finance, "Approved");
        var race = await Task.WhenAll(
            StatusAsync(finance, FridayPath + "/approvals", "p-race-a", second),
            StatusAsync(editor, FridayPath + "/corrections", "p-race-c", new CorrectExchangeRateRequestV1("5", "USD", "41.9", "SENTETIK")));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], race.Order());
        Assert.NotEqual("41.9", await PortRateAsync(run, CompanyA, "USD"));
        Assert.Equal(race[0] == HttpStatusCode.NoContent ? 2 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals]"));

        // Two parallel duty publications: one version 2.
        var body = Duties(people, "1") with { SecondManagerUserId = Guid.Parse(people.General.ActorId) };
        using var manager = run.Client(people.General.Subject, CompanyA);
        var published = await Task.WhenAll(
            StatusAsync(manager, Root + "/approval-duties/publish", "p-d1", body),
            StatusAsync(manager, Root + "/approval-duties/publish", "p-d2", body with { SecondManagerUserId = Guid.Parse(people.Finance.ActorId) }));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], published.Order());
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovalDuties]"));

        // While a rate waits, the finance duty's person may not change the duties, and the general duty's person who does is no approver of it.
        await CorrectAsync(run, finance, await VersionAsync(run, finance), "USD", "42.5", "p-3");
        var (republisher, _) = await run.GrantAsync(TestUsers.NoAssignment, CompanyA, DutiesManage);
        using (var appointing = run.Client(republisher, CompanyA))
        {
            await RefusedPathAsync(appointing, Root + "/approval-duties/publish", Duties(people, "2"), "p-own", HttpStatusCode.UnprocessableEntity,
                ExchangeRateProblemCodesV1.DutiesPublisherNotEligible);
        }

        await run.CommandAsync(manager, HttpMethod.Post, Root + "/approval-duties/publish", "p-open", Duties(people, "2"), HttpStatusCode.NoContent);
        await RefusedAsync(manager, await DecisionAsync(run, manager, "Approved"), "p-open-approve", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.NoIndependentApprover);
        Assert.NotEqual("42.5", await PortRateAsync(run, CompanyA, "USD"));

        // A person who is not active in the company cannot hold a duty; the picker lists the active ones.
        await RefusedPathAsync(manager, Root + "/approval-duties/publish", Duties(people, "3") with { GeneralApproverUserId = Guid.NewGuid() },
            "p-d3", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.ApprovalPersonNotActive);
        var listed = (await run.JsonAsync(manager, Root + "/approval-duties/people?limit=25")).GetProperty("items").EnumerateArray()
            .Select(item => Text(item, "userId"));
        Assert.Contains(people.Finance.ActorId, listed);
    }

    [SqlServerFact]
    public async Task A_decision_taken_under_the_old_duties_is_never_written_after_the_new_ones_on_real_sql()
    {
        var clock = new DecisionGate();
        await using var run = await StartWithBulletinsAsync(clock);
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Correct);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);
        using var manager = run.Client(people.General.Subject, CompanyA);
        await CorrectAsync(run, editor, "2", "USD", "41.7", "r-1");
        var approve = await DecisionAsync(run, finance, "Approved");

        // The approval has read duties version 1 and stands just before its save; version 2 takes the finance duty from that person.
        clock.Arm();
        var deciding = Task.Run(() => StatusAsync(finance, FridayPath + "/approvals", "r-approve", approve));
        Assert.True(clock.Reached.Wait(TimeSpan.FromSeconds(60)));
        try
        {
            await run.CommandAsync(manager, HttpMethod.Post, Root + "/approval-duties/publish", "r-duties",
                Duties(people, "1") with { FinanceApproverUserId = Guid.Parse(people.Second.ActorId) }, HttpStatusCode.NoContent);
        }
        finally
        {
            clock.Release.Set();
        }

        Assert.Equal(HttpStatusCode.Conflict, await deciding);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals]"));
        Assert.NotEqual("41.7", await PortRateAsync(run, CompanyA, "USD"));

        // Read again, the same person is not the approver; the one named now is.
        await RefusedAsync(finance, await DecisionAsync(run, finance, "Approved"), "r-again", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.ApproverNotEligible);
        // A duty gives no permission: the page names the approver who does not hold it.
        var warned = await run.JsonAsync(manager, Root + "/approval-duties");
        Assert.Equal([people.Second.ActorId], warned.GetProperty("approversWithoutPermission").EnumerateArray().Select(item => item.GetString()));
        await run.GrantAsync(people.Second.Subject, CompanyA, Read, Approve);
        await ApproveLatestAsync(run, people.Second.Subject, "2026-10-16", "USD", "r-second");
        Assert.Equal("41.7", await PortRateAsync(run, CompanyA, "USD"));
        warned = await run.JsonAsync(manager, Root + "/approval-duties");
        Assert.Empty(warned.GetProperty("approversWithoutPermission").EnumerateArray());
    }

    [SqlServerFact]
    public async Task A_decision_loses_to_newer_duties_even_when_their_publication_did_not_see_its_day_on_real_sql()
    {
        var clock = new DecisionGate();
        await using var run = await StartWithBulletinsAsync(clock);
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Correct);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);
        await CorrectAsync(run, editor, "2", "USD", "41.7", "s-1");
        var approve = await DecisionAsync(run, finance, "Approved");

        // The rate was entered after the publication had listed the waiting days: version 2 is written and the day's version stays.
        clock.Arm();
        var deciding = Task.Run(() => StatusAsync(finance, FridayPath + "/approvals", "s-approve", approve));
        Assert.True(clock.Reached.Wait(TimeSpan.FromSeconds(60)));
        try
        {
            Assert.Equal(2, await run.ScalarAsync<int>("""
                INSERT INTO [settings].[ExchangeRateApprovalDuties] ([CompanyId],[Version],[FinanceApproverUserId],[GeneralApproverUserId],
                    [SecondManagerUserId],[PublishedBy],[PublishedAtUtc],[Reason])
                SELECT [CompanyId], 2, [GeneralApproverUserId], [GeneralApproverUserId], [SecondManagerUserId], [PublishedBy], [PublishedAtUtc], [Reason]
                FROM [settings].[ExchangeRateApprovalDuties] WHERE [Version] = 1;
                SELECT COUNT(*) FROM [settings].[ExchangeRateApprovalDuties];
                """));
        }
        finally
        {
            clock.Release.Set();
        }

        Assert.Equal(HttpStatusCode.Conflict, await deciding);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals]"));
        Assert.Equal(approve.ExpectedVersion, await VersionAsync(run, finance));
        await ApproveLatestAsync(run, people.General.Subject, "2026-10-16", "USD", "s-general");
        Assert.Equal("41.7", await PortRateAsync(run, CompanyA, "USD"));
    }

    [SqlServerFact]
    public async Task Only_the_general_duty_changes_the_duties_and_no_change_opens_ones_own_rate_or_a_waiting_approval_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync();
        var people = await ApproversAsync(run);
        var (general, second) = (Guid.Parse(people.General.ActorId), Guid.Parse(people.Second.ActorId));
        using var manager = run.Client(people.General.Subject, CompanyA);
        using var other = run.Client(people.Second.Subject, CompanyA);
        const string publish = Root + "/approval-duties/publish";
        var today = SettingsBusinessDate.Today(TimeProvider.System);

        // FNS-D298: before the first record nobody publishes, whoever takes the general duty with it.
        await RefusedPathAsync(other, publish, Duties(people, "0"), "g-0", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.DutiesPublisherNotEligible);
        await RefusedPathAsync(manager, publish, Duties(people, "0"), "g-1", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.DutiesPublisherNotEligible);
        await PublishDutiesAsync(run, people, "0");
        await RefusedPathAsync(manager, publish, Duties(people, "1") with { FinanceApproverUserId = general }, "g-3", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.DutiesSelfAppointment);
        await RefusedPathAsync(manager, publish, Duties(people, "1") with { TemporaryUntil = today.AddDays(-1) }, "g-4", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.DutiesTemporaryInvalid);

        // The first setup is closed for good: nobody else takes the general duty by publishing, only its person hands it over.
        await run.GrantAsync(people.Second.Subject, CompanyA, DutiesManage);
        await RefusedPathAsync(other, publish, Duties(people, "1") with { GeneralApproverUserId = second }, "g-5", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.DutiesPublisherNotEligible);

        // Their own rate waits: naming a finance person now opens it neither to them nor to the one they name.
        await CorrectAsync(run, manager, await VersionAsync(run, manager), "USD", "42", "g-own");
        var temporary = Duties(people, "1") with { FinanceApproverUserId = second, GeneralApproverUserId = second, TemporaryUntil = today };
        await run.CommandAsync(manager, HttpMethod.Post, publish, "g-temp", temporary, HttpStatusCode.NoContent);
        await run.GrantAsync(people.Second.Subject, CompanyA, Read, Approve, DutiesManage);
        Assert.Equal("NoIndependentApprover", Text(Assert.Single(await PendingAsync(run, manager)), "situation"));
        await RefusedAsync(other, await DecisionAsync(run, other, "Approved"), "g-other", HttpStatusCode.UnprocessableEntity,
            ExchangeRateProblemCodesV1.NoIndependentApprover);
        Assert.Equal("41.6", await PortRateAsync(run, CompanyA, "USD"));

        // The substitute never changes the duties, so never extends their own assignment.
        await RefusedPathAsync(other, publish, temporary with { ExpectedVersion = "2", TemporaryUntil = today.AddDays(30) }, "g-extend",
            HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.DutiesPublisherNotEligible);
        Assert.False((await run.JsonAsync(other, Root + "/approval-duties")).GetProperty("mayPublish").GetBoolean());

        // Before, after, reason, time and the end are kept: in the immutable versions and in the audit event.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.approval-duties-published.v1' "
            + $"AND JSON_VALUE([BeforeJson], '$.financeApproverUserId') = N'{people.Finance.ActorId}' AND JSON_VALUE([AfterJson], '$.financeApproverUserId') = N'{people.Second.ActorId}' "
            + $"AND JSON_VALUE([AfterJson], '$.temporaryUntil') = N'{today:yyyy-MM-dd}' AND JSON_VALUE([AfterJson], '$.reason') = N'SENTETIK görev kaydı'"));

        // Its last day passed: the permanent people are in force by themselves, and a decision is taken under that earlier version.
        await run.ExecuteAsync("UPDATE [settings].[ExchangeRateApprovalDuties] SET [TemporaryUntil] = DATEADD(day, -1, [TemporaryUntil]) WHERE [Version] = 2");
        var view = await run.JsonAsync(manager, Root + "/approval-duties");
        Assert.Equal(("2", "1", true), (Text(view, "version"), Text(view.GetProperty("current"), "version"), view.GetProperty("mayPublish").GetBoolean()));
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Correct);
        using var editor = run.Client(editorSubject, CompanyA);
        await CorrectAsync(run, editor, await VersionAsync(run, editor), "EUR", "48", "g-eur");
        await ApproveLatestAsync(run, people.Finance.Subject, "2026-10-16", "EUR", "g-eur-ok");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovals] WHERE [DutiesVersion] = 1"));

        // A first version can never be temporary, whatever the service does.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[ExchangeRateApprovalDuties] SET [TemporaryUntil] = '2026-12-31' WHERE [Version] = 1"))).Number);
    }

    /// <summary>The clock only the rate administration takes: holds the first caller after arming, a decision between its reads and its
    /// save (the only place it asks for the time).</summary>
    private sealed class DecisionGate : TimeProvider
    {
        private int armed;

        public ManualResetEventSlim Reached { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public void Arm() => Volatile.Write(ref armed, 1);

        public override DateTimeOffset GetUtcNow()
        {
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                Reached.Set();
                Release.Wait(TimeSpan.FromSeconds(60));
            }

            return base.GetUtcNow();
        }
    }

    private static async Task<HostRun> StartWithBulletinsAsync(TimeProvider? decisionClock = null,
        IReadOnlyDictionary<DateOnly, ExchangeRateBulletinFetchV1>? bulletins = null, Action<IServiceCollection>? more = null)
    {
        var run = await HostRun.StartAsync(services =>
        {
            services.RemoveAll<IExchangeRateBulletinSourceV1>();
            services.AddSingleton<IExchangeRateBulletinSourceV1>(new SyntheticBulletinSource(bulletins ?? Bulletins));
            services.RemoveAll<IExchangeRateHalfDaySourceV1>();
            services.AddSingleton<IExchangeRateHalfDaySourceV1>(new SyntheticHalfDaySource(new Dictionary<DateOnly, string>
            {
                [Day("2026-10-16")] = ExchangeRateHalfDayStatesV1.FullDay,
                [Day("2026-10-19")] = ExchangeRateHalfDayStatesV1.FullDay,
            }));
            more?.Invoke(services);
        }, decisionClock);
        var (subject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, Import);
        using var importer = run.Client(subject, CompanyA);
        var range = new ImportExchangeRatesRequestV1(Day("2026-10-16"), Day("2026-10-19"));
        await run.CommandJsonAsync(importer, $"{Root}/imports", "seed-1", range, HttpStatusCode.OK);
        await run.CommandJsonAsync(importer, $"{Root}/imports", "seed-2", range, HttpStatusCode.OK);
        return run;
    }

    private static async Task<Approvers> ApproversAsync(HostRun run)
    {
        async Task<Person> Grant(string subject, params string[] names)
        {
            var (granted, actor) = await run.GrantAsync(subject, CompanyA, names);
            return new Person(granted, actor);
        }

        return new Approvers(await Grant(TestUsers.NoAssignment, Read, Correct, Approve), await Grant(TestUsers.Unprovisioned, Read, Correct, Approve, DutiesManage),
            await Grant(TestUsers.SiteAuditReader, Read, DutiesManage));
    }

    private static PublishExchangeRateApprovalDutiesRequestV1 Duties(Approvers people, string version) => new(version,
        Guid.Parse(people.Finance.ActorId), Guid.Parse(people.General.ActorId), Guid.Parse(people.Second.ActorId), "SENTETIK görev kaydı");

    private static async Task PublishDutiesAsync(HostRun run, Approvers people, string version)
    {
        if (version == "0")
        {
            await SetUpDutiesAsync(run, people);
            return;
        }

        using var client = run.Client(people.General.Subject, CompanyA);
        await run.CommandAsync(client, HttpMethod.Post, Root + "/approval-duties/publish", "duties-" + version, Duties(people, version),
            HttpStatusCode.NoContent);
    }

    private static Task CorrectAsync(HostRun run, HttpClient client, string version, string currency, string rate, string key) =>
        run.CommandAsync(client, HttpMethod.Post, FridayPath + "/corrections", key,
            new CorrectExchangeRateRequestV1(version, currency, rate, "SENTETIK düzeltme " + key), HttpStatusCode.NoContent);

    private static async Task<string> VersionAsync(HostRun run, HttpClient client) =>
        Text((await run.JsonAsync(client, $"{Root}?from=2026-10-16&to=2026-10-16")).GetProperty("days")[0], "version")!;

    private static async Task<IReadOnlyList<JsonElement>> PendingAsync(HostRun run, HttpClient client) =>
        [.. (await run.JsonAsync(client, $"{Root}?from=2026-10-16&to=2026-10-16")).GetProperty("days")[0].GetProperty("pendingApprovals").EnumerateArray()];

    /// <summary>The decision on the day's one pending rate at the day's current version.</summary>
    private static async Task<DecideExchangeRateRequestV1> DecisionAsync(HostRun run, HttpClient client, string decision, string? reason = null)
    {
        var day = (await run.JsonAsync(client, $"{Root}?from=2026-10-16&to=2026-10-16")).GetProperty("days")[0];
        var pending = Assert.Single(day.GetProperty("pendingApprovals").EnumerateArray());
        return new DecideExchangeRateRequestV1(Text(day, "version"), pending.GetProperty("recordId").GetGuid(), decision, reason);
    }

    private static async Task ApproveLatestAsync(HostRun run, string subject, string date, string currency, string key)
    {
        using var client = run.Client(subject, CompanyA);
        var day = (await run.JsonAsync(client, $"{Root}?from={date}&to={date}")).GetProperty("days")[0];
        var pending = day.GetProperty("pendingApprovals").EnumerateArray().Single(item => Text(item, "currencyCode") == currency);
        await run.CommandAsync(client, HttpMethod.Post, $"{Root}/days/{date}/approvals", key,
            new DecideExchangeRateRequestV1(Text(day, "version"), pending.GetProperty("recordId").GetGuid(), "Approved", null), HttpStatusCode.NoContent);
    }

    /// <summary>The one read port every module uses, for the Monday that reads Friday's bulletin.</summary>
    private static async Task<string?> PortRateAsync(HostRun run, Guid companyId, string currency)
    {
        await using var context = run.SettingsContext(companyId, out var company);
        return (await new SettingsExchangeRateResolverV1(context, company, new FixedActor("SENTETIK-sales", companyId)).ResolveAsync(
            Day("2026-10-19"), ExchangeRateCurrencyIdentitiesV1.ForIsoCode(currency), SettingsCurrencyIdentitiesV1.TurkishLira)).SellingRate;
    }

    private static Task RefusedAsync(HttpClient client, DecideExchangeRateRequestV1 body, string key, HttpStatusCode status, string code) =>
        RefusedPathAsync(client, FridayPath + "/approvals", body, key, status, code);

    private static async Task RefusedPathAsync(HttpClient client, string path, object body, string key, HttpStatusCode status, string code)
    {
        using var response = await client.SendAsync(Json(HttpMethod.Post, path, key, body));
        await AssertProblemAsync(response, status, code);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path, string key, object body)
    {
        using var response = await client.SendAsync(Json(HttpMethod.Post, path, key, body));
        return response.StatusCode;
    }

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();
}
