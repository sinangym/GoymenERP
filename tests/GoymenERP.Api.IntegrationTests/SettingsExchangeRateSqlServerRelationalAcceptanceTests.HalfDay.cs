using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D283 on a REAL SQL Server through the REAL host: a manual full/half-day mark is only a proposal until the independent person of
/// the published duties approves it, and that person sees the rates and the amount it changes first. SENTETIK.
/// </summary>
public sealed partial class SettingsExchangeRateSqlServerRelationalAcceptanceTests
{
    private const string RateDay = "2026-10-20";
    private const string RateDayPath = Root + "/days/" + RateDay;

    [SqlServerFact]
    public async Task A_half_day_mark_stops_the_rate_until_the_independent_approval_and_shows_what_it_changes_on_real_sql()
    {
        // A full Tuesday takes Monday's 42.10, a half Tuesday Friday's 41.80; 100,000 USD shipped that day wait for their invoice.
        await using var run = await StartWithBulletinsAsync(TimeProvider.System, new Dictionary<DateOnly, ExchangeRateBulletinFetchV1>(Bulletins)
        {
            [Day("2026-10-16")] = Published("2026-10-16", ("USD", "41.8")),
            [Day("2026-10-19")] = Published("2026-10-19", ("USD", "42.1")),
        }, services =>
        {
            foreach (var (module, amount) in new (string, decimal?)[] { (ExchangeRateOpenAmountModulesV1.Finance, 0m),
                (ExchangeRateOpenAmountModulesV1.Purchasing, 40_000m), (ExchangeRateOpenAmountModulesV1.Sales, 60_000m), (ExchangeRateOpenAmountModulesV1.Inventory, null) })
            {
                services.AddSingleton<IExchangeRateOpenAmountSourceV1>(new SyntheticOpenAmounts(module, amount));
            }
        });
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        await run.GrantAsync(people.Finance.Subject, CompanyA, Read, Approve, MarkHalfDay);
        await run.GrantAsync(people.General.Subject, CompanyA, Read, Approve, DutiesManage, MarkHalfDay);
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, MarkHalfDay);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);
        using var general = run.Client(people.General.Subject, CompanyA);

        // The first mark: no rate before it, so no difference can be calculated, and nothing is shown as zero.
        await MarkAsync(run, editor, "0", "HalfDay", "h-1");
        Assert.Equal(RateDayCode("exchange_rate_half_day_undetermined", RateDay), Failure(await Resolve(editor, run, RateDay, "USD")));
        var effect = await run.JsonAsync(finance, RateDayPath + "/half-day-effect");
        var line = Assert.Single(effect.GetProperty("lines").EnumerateArray());
        Assert.Equal((null, "41.8", null, "100000", null), (Text(line, "previousRate"), Text(line, "proposedRate"), Text(line, "unitDifferenceTry"),
            Text(line, "openAmount"), Text(line, "differenceTry")));
        Assert.Equal(["Sales", "Purchasing", "Finance"], effect.GetProperty("countedModules").EnumerateArray().Select(item => item.GetString()));
        // A module that could not answer is named as not counted, like one that does not answer at all; neither is a zero.
        Assert.Equal(["Inventory", "Manufacturing"], effect.GetProperty("uncountedModules").EnumerateArray().Select(item => item.GetString()));
        using (var forbidden = await editor.GetAsync(RateDayPath + "/half-day-effect"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        await ApproveHalfDayAsync(run, people.Finance.Subject, RateDay, "h-1-ok");
        Assert.Equal(("Resolved", "2026-10-16", "41.8", "Official", true), Summary(await Resolve(editor, run, RateDay, "USD")));

        // The finance duty's person says it was a full day: 100,000 × (42.10 − 41.80) = 30,000 TRY. Until the decision there is no rate.
        await MarkAsync(run, finance, "2", "FullDay", "h-2");
        Assert.Equal(RateDayCode("exchange_rate_half_day_undetermined", RateDay), Failure(await Resolve(editor, run, RateDay, "USD")));
        effect = await run.JsonAsync(general, RateDayPath + "/half-day-effect");
        line = Assert.Single(effect.GetProperty("lines").EnumerateArray());
        Assert.Equal(("HalfDay", "FullDay"), (Text(effect, "previousState"), Text(effect, "proposedState")));
        Assert.Equal(("41.8", "2026-10-16", "42.1", "2026-10-19", "0.3", "100000", "30000"), (Text(line, "previousRate"), Text(line, "previousBulletinDate"),
            Text(line, "proposedRate"), Text(line, "proposedBulletinDate"), Text(line, "unitDifferenceTry"), Text(line, "openAmount"), Text(line, "differenceTry")));
        Assert.Equal([("Sales", "60000", "18000"), ("Purchasing", "40000", "12000"), ("Finance", "0", "0")], line.GetProperty("amounts").EnumerateArray()
            .Select(part => (Text(part, "module"), Text(part, "openAmount"), Text(part, "differenceTry"))));

        // Nobody approves their own mark; a stale screen and a reasonless rejection are refused; newer duties move the day.
        var decision = await HalfDayDecisionAsync(run, finance, RateDay, "Approved");
        await RefusedPathAsync(finance, RateDayPath + "/approvals", decision, "h-own", HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.ApproverNotEligible);
        await RefusedPathAsync(general, RateDayPath + "/approvals", decision with { ExpectedVersion = "2" }, "h-stale", HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.VersionConflict);
        await RefusedPathAsync(general, RateDayPath + "/approvals", decision with { Decision = "Rejected" }, "h-reason", HttpStatusCode.BadRequest, ExchangeRateProblemCodesV1.ReasonRequired);

        // Rejected: the approved half day is in force again. Proposed again and approved: a full day; the first decision stays as it was.
        await run.CommandAsync(general, HttpMethod.Post, RateDayPath + "/approvals", "h-reject", decision with { Decision = "Rejected", Reason = "SENTETIK takvim" }, HttpStatusCode.NoContent);
        Assert.Equal(("Resolved", "2026-10-16", "41.8", "Official", true), Summary(await Resolve(editor, run, RateDay, "USD")));
        await MarkAsync(run, editor, "4", "FullDay", "h-3");
        // The finance duty's person marked this day before, so the general duty decides whoever proposed last.
        await RefusedPathAsync(finance, RateDayPath + "/approvals", await HalfDayDecisionAsync(run, finance, RateDay, "Approved"), "h-changer",
            HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.ApproverNotEligible);
        await run.CommandAsync(general, HttpMethod.Post, Root + "/approval-duties/publish", "h-duties",
            Duties(people, "1") with { SecondManagerUserId = Guid.Parse(people.General.ActorId) }, HttpStatusCode.NoContent);
        Assert.Equal("6", Text(await DayAsync(run, editor, RateDay), "version"));
        await RefusedPathAsync(general, RateDayPath + "/approvals", await HalfDayDecisionAsync(run, general, RateDay, "Approved"), "h-publisher",
            HttpStatusCode.UnprocessableEntity, ExchangeRateProblemCodesV1.NoIndependentApprover);
        Assert.Equal(RateDayCode("exchange_rate_half_day_undetermined", RateDay), Failure(await Resolve(editor, run, RateDay, "USD")));

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateHalfDayApprovals] WHERE [Decision] = 'Approved' AND [Duty] = 'Finance' "
            + "AND [PreviousState] = 'Undetermined' AND [NewState] = 'HalfDay' AND [DutiesVersion] = 1"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.exchange-rate.half-day-rejected.v1' "
            + "AND JSON_VALUE([BeforeJson], '$.halfDayState') = N'HalfDay' AND JSON_VALUE([AfterJson], '$.halfDayState') = N'FullDay' AND JSON_VALUE([AfterJson], '$.reason') = N'SENTETIK takvim'"));
        Assert.Equal(["Approved", "Pending", "Rejected"], (await DayAsync(run, editor, RateDay)).GetProperty("records").EnumerateArray()
            .Select(record => Text(record, "approvalState")).Order(StringComparer.Ordinal));
        // The database refuses a self-approval even if the service were bypassed; another company reaches nothing.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[ExchangeRateHalfDayApprovals] SET [DecidedBy] = [ChangedBy]"))).Number);
        var (outsiderSubject, _) = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Read, Approve);
        using var outsider = run.Client(outsiderSubject, CompanyB);
        await RefusedPathAsync(outsider, RateDayPath + "/approvals", decision with { ExpectedVersion = "0" }, "h-b", HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.ApprovalNotPending);
        Assert.Equal(JsonValueKind.Null, (await DayAsync(run, outsider, RateDay)).GetProperty("pendingHalfDay").ValueKind);
    }

    /// <summary>
    /// The approved answer entered again after a rejected proposal keeps the day's rate; a currency without any rate is named with its
    /// amount; a mark the official source overtook is not waiting for anybody. SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task A_repeated_approved_mark_keeps_the_rate_and_a_mark_overtaken_by_the_official_answer_waits_for_nobody_on_real_sql()
    {
        var official = new Dictionary<DateOnly, string>
        {
            [Day("2026-10-16")] = ExchangeRateHalfDayStatesV1.FullDay, [Day("2026-10-19")] = ExchangeRateHalfDayStatesV1.FullDay,
        };
        await using var run = await StartWithBulletinsAsync(TimeProvider.System, new Dictionary<DateOnly, ExchangeRateBulletinFetchV1>(Bulletins)
        {
            [Day("2026-10-16")] = Published("2026-10-16", ("USD", "41.8")),
            [Day("2026-10-19")] = Published("2026-10-19", ("USD", "42.1")),
        }, services =>
        {
            services.AddSingleton<IExchangeRateOpenAmountSourceV1>(new SyntheticOpenAmounts(ExchangeRateOpenAmountModulesV1.Sales, 250m, "CHF"));
            services.RemoveAll<IExchangeRateHalfDaySourceV1>();
            services.AddSingleton<IExchangeRateHalfDaySourceV1>(new SyntheticHalfDaySource(official));
        });
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        var (editorSubject, _) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Read, MarkHalfDay, Import);
        using var editor = run.Client(editorSubject, CompanyA);
        using var finance = run.Client(people.Finance.Subject, CompanyA);

        await MarkAsync(run, editor, "0", "HalfDay", "r-1");
        var lines = (await run.JsonAsync(finance, RateDayPath + "/half-day-effect")).GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal([("CHF", null, null, "250", null), ("USD", null, "41.8", "0", null)], lines.Select(line => (Text(line, "currencyCode"),
            Text(line, "previousRate"), Text(line, "proposedRate"), Text(line, "openAmount"), Text(line, "differenceTry"))));
        await ApproveHalfDayAsync(run, people.Finance.Subject, RateDay, "r-1-ok");
        await MarkAsync(run, editor, "2", "FullDay", "r-2");
        Assert.Equal(RateDayCode("exchange_rate_half_day_undetermined", RateDay), Failure(await Resolve(editor, run, RateDay, "USD")));
        await run.CommandAsync(finance, HttpMethod.Post, RateDayPath + "/approvals", "r-2-no",
            await HalfDayDecisionAsync(run, finance, RateDay, "Rejected") with { Reason = "SENTETIK takvim" }, HttpStatusCode.NoContent);
        await MarkAsync(run, editor, "4", "HalfDay", "r-3");
        Assert.Equal(("Resolved", "2026-10-16", "41.8", "Official", true), Summary(await Resolve(editor, run, RateDay, "USD")));
        var day = await DayAsync(run, editor, RateDay);
        Assert.Equal(("HalfDay", "Manual"), (Text(day, "halfDayState"), Text(day, "halfDayProvenance")));
        Assert.Equal(JsonValueKind.Object, day.GetProperty("pendingHalfDay").ValueKind);

        // The official answer comes while the mark waits: it decides the day and the mark is nobody's work any more.
        var decision = await HalfDayDecisionAsync(run, finance, RateDay, "Approved");
        official[Day(RateDay)] = ExchangeRateHalfDayStatesV1.FullDay;
        await run.CommandJsonAsync(editor, $"{Root}/imports", "r-import", new ImportExchangeRatesRequestV1(Day(RateDay), Day(RateDay)), HttpStatusCode.OK);
        day = await DayAsync(run, editor, RateDay);
        Assert.Equal(("FullDay", "Official", JsonValueKind.Null), (Text(day, "halfDayState"), Text(day, "halfDayProvenance"), day.GetProperty("pendingHalfDay").ValueKind));
        Assert.DoesNotContain(day.GetProperty("records").EnumerateArray(), record => Text(record, "approvalState") == "Pending");
        await RefusedPathAsync(finance, RateDayPath + "/approvals", decision with { ExpectedVersion = Text(day, "version")! }, "r-late",
            HttpStatusCode.Conflict, ExchangeRateProblemCodesV1.ApprovalNotPending);
    }

    private static Task MarkAsync(HostRun run, HttpClient client, string version, string state, string key) => run.CommandAsync(client, HttpMethod.Post,
        RateDayPath + "/half-day-marks", key, new MarkExchangeRateHalfDayRequestV1(version, state, "SENTETIK takvim " + key), HttpStatusCode.NoContent);

    private static async Task<JsonElement> DayAsync(HostRun run, HttpClient client, string date) =>
        (await run.JsonAsync(client, $"{Root}?from={date}&to={date}")).GetProperty("days")[0];

    private static async Task<DecideExchangeRateRequestV1> HalfDayDecisionAsync(HostRun run, HttpClient client, string date, string decision)
    {
        var day = await DayAsync(run, client, date);
        return new DecideExchangeRateRequestV1(Text(day, "version"), day.GetProperty("pendingHalfDay").GetProperty("recordId").GetGuid(), decision, null);
    }

    private static async Task ApproveHalfDayAsync(HostRun run, string subject, string date, string key)
    {
        using var client = run.Client(subject, CompanyA);
        await run.CommandAsync(client, HttpMethod.Post, $"{Root}/days/{date}/approvals", key, await HalfDayDecisionAsync(run, client, date, "Approved"), HttpStatusCode.NoContent);
    }

    /// <summary>
    /// Two publications of the duties from the same version: exactly one is recorded, the other is told so (409) or to try again with
    /// its own key (503, a database deadlock); never a 500 and never two versions.
    /// </summary>
    [SqlServerFact]
    public async Task Two_simultaneous_duty_publications_record_one_version_and_never_answer_500_on_real_sql()
    {
        await using var run = await StartWithBulletinsAsync(TimeProvider.System, new Dictionary<DateOnly, ExchangeRateBulletinFetchV1>(Bulletins));
        var people = await ApproversAsync(run);
        await PublishDutiesAsync(run, people, "0");
        using var general = run.Client(people.General.Subject, CompanyA);
        // Waiting days are moved by every publication, which is what makes two of them meet on the same rows.
        await run.GrantAsync(people.General.Subject, CompanyA, Read, Approve, DutiesManage, MarkHalfDay);
        await MarkAsync(run, general, "0", "HalfDay", "race-mark");
        var statuses = new List<HttpStatusCode>();
        for (var round = 1; round <= 20; round++)
        {
            var version = round.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var second = Guid.Parse(round % 2 == 0 ? people.Second.ActorId : people.General.ActorId);
            var body = Duties(people, version) with { SecondManagerUserId = second };
            var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
            {
                using var response = await general.SendAsync(Json(HttpMethod.Post, Root + "/approval-duties/publish", $"race-{round}-{index}", body));
                return response.StatusCode;
            }));
            statuses.AddRange(answers);
            Assert.Single(answers, status => status == HttpStatusCode.NoContent);
            Assert.All(answers, status => Assert.Contains(status,
                new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict, HttpStatusCode.ServiceUnavailable }));
        }

        Assert.Equal(21, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [settings].[ExchangeRateApprovalDuties]"));
        Console.WriteLine("DUTY-RACE " + string.Join(", ", statuses.GroupBy(status => status).Select(group => $"{(int)group.Key}={group.Count()}")));
    }

    private sealed class SyntheticOpenAmounts(string module, decimal? amount, string currency = "USD") : IExchangeRateOpenAmountSourceV1
    {
        public string Module => module;

        public Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly rateDay, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExchangeRateOpenAmountV1>?>(amount is { } value ? [new(ExchangeRateCurrencyIdentitiesV1.ForIsoCode(currency), value)] : null);
    }
}
