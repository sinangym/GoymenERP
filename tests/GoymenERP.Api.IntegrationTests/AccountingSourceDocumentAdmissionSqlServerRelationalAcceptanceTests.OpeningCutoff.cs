using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 küçük paket (a) against a REAL SQL Server and the real host: the opening cutoff date is proposed by one person and
/// approved by another; the opening journal is approved only on that date; a change of the approved date is refused while an
/// opening journal is posted or Finance holds invoices that depend on it (a test double stands in for Finance's count, which
/// Finance owns). Finance's cutoff read is the real host adapter, registered per test. Every date, count and grant is
/// SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningCutoffPath = "/api/v1/accounting/opening-cutoff";

    [SqlServerFact]
    public async Task The_opening_cutoff_is_effective_only_after_another_persons_approval_and_finance_reads_it_before_any_journal()
    {
        var finance = new CutoffDependence();
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        Assert.Equal(FinanceOpeningCutoffDateStatusV1.NotConfigured, (await FinanceCutoffAsync(run)).Status);

        using (var proposed = await ProposeCutoffAsync(run, Preparer, OpeningDate, 0, Key("cutoff-propose")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        // A waiting proposal is not a date for anybody.
        Assert.Equal(FinanceOpeningCutoffDateStatusV1.NotConfigured, (await FinanceCutoffAsync(run)).Status);

        // The proposer cannot approve it (403, nothing recorded), whatever grants they hold.
        await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftApprove);
        using (var self = await ApproveCutoffAsync(run, Preparer, 1, Key("cutoff-self")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.opening-cutoff.approve.v1'",
            ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.OpeningCutoffDates WHERE CompanyId = @c AND CutoffDate IS NULL AND Status = N'Proposed'",
            ("@c", CompanyA)));

        // The check constraint holds maker ≠ checker even without the service.
        var direct = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.OpeningCutoffDates SET CutoffDate = ProposedCutoffDate, Status = N'Approved', ApprovedByUserId = "
            + $"ProposedByUserId, ApprovedAtUtc = SYSDATETIMEOFFSET(), ApprovedProposedByUserId = ProposedByUserId "
            + $"WHERE CompanyId = '{CompanyA:D}'"));
        Assert.Equal(547, direct.Number);

        var approveKey = Key("cutoff-approve");
        using (var approved = await ApproveCutoffAsync(run, Checker, 1, approveKey))
        {
            var body = await approved.Content.ReadAsStringAsync();
            Assert.True(approved.StatusCode == HttpStatusCode.OK, body);
            var view = JsonSerializer.Deserialize<AccountingOpeningCutoffViewV1>(body, ReconciliationJson)!;
            Assert.Equal((true, (DateOnly?)OpeningDate, AccountingOpeningCutoffStatusesV1.Approved, "2"),
                (view.Configured, view.CutoffDate, view.Status, view.Version));
        }

        using (var replay = await ApproveCutoffAsync(run, Checker, 1, approveKey))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        // Found with no opening journal at all; the approval asked Finance before the lock and again under it, the replay never.
        var found = await FinanceCutoffAsync(run);
        Assert.Equal((FinanceOpeningCutoffDateStatusV1.Found, (DateOnly?)OpeningDate, (string?)null),
            (found.Status, found.CutoffDate, found.UnavailableCode));
        Assert.Equal(2, finance.Calls);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(OpeningDate, (await OpeningStatusAsync(run, Checker)).OpeningCutoff.CutoffDate);

        // The Down guard refuses while a definition exists (forward fix): THROW 52751, the row stays.
        var guard = Assert.IsType<SqlOperation>(new AddOpeningCutoffDates().DownOperations[0]).Sql;
        var down = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52751, down.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.OpeningCutoffDates WHERE CompanyId = @c",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task A_change_of_the_approved_cutoff_is_refused_while_finance_depends_on_it_or_cannot_tell_and_the_down_guard_passes_empty()
    {
        // The Down guard passes while no definition exists (an empty table rolls back freely).
        var finance = new CutoffDependence();
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        var guard = Assert.IsType<SqlOperation>(new AddOpeningCutoffDates().DownOperations[0]).Sql;
        await run.ExecuteAsync("BEGIN TRANSACTION;\n" + guard + "\nROLLBACK TRANSACTION;");
        await ApproveCutoffDateAsync(run, OpeningDate);
        var changed = OpeningDate.AddDays(-1);

        // Finance cannot tell: 503, nothing written or recorded; the same key is judged again later.
        finance.Answer = new AccountingOpeningCutoffDependenceAnswerV1(false, 0, null, null);
        var key = Key("cutoff-change");
        using (var unknown = await ProposeCutoffAsync(run, Preparer, changed, 2, key))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        }

        // Finance holds 3 dependent invoices: 409 with their count and document date range, not recorded.
        finance.Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 3, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 29));
        using (var dependent = await ProposeCutoffAsync(run, Preparer, changed, 2, key))
        {
            var body = await dependent.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, dependent.StatusCode);
            var root = JsonDocument.Parse(body).RootElement;
            Assert.Equal(AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend, root.GetProperty("code").GetString());
            var detail = root.GetProperty("openingCutoffDependence");
            Assert.Equal((3, "2026-11-02", "2026-11-29"), (detail.GetProperty("count").GetInt32(),
                detail.GetProperty("earliestDocumentDate").GetString(), detail.GetProperty("latestDocumentDate").GetString()));
        }

        Assert.Equal((2L, 0), (await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c",
                ("@c", CompanyA)),
            await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.opening-cutoff.propose.v1' "
                + "AND ResultJson LIKE N'%finance_acceptances%'", ("@c", CompanyA))));

        // Finance clear: the change waits for approval; Finance says the dependence appeared meanwhile: the approval stops.
        finance.Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, changed, 2, key))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        finance.Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 1, changed, changed);
        using (var stopped = await ApproveCutoffAsync(run, Checker, 3, Key("cutoff-change-approve")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stopped.StatusCode);
        }

        Assert.Equal(OpeningDate, (await FinanceCutoffAsync(run)).CutoffDate);
    }

    [SqlServerFact]
    public async Task A_posted_opening_journal_freezes_the_cutoff_and_a_draft_on_another_date_is_refused_with_a_409_and_records_nothing()
    {
        var finance = new CutoffDependence { Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null) };
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        var other = OpeningDate.AddDays(-1);
        await ApproveCutoffDateAsync(run, other);

        // The draft is dated OpeningDate, the approved cutoff is the day before: 409, neither journal nor command.
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "cutoff-mismatch");
        Assert.Equal([AccountingOpeningJournalCodesV1.CutoffMismatch], (await CheckOpeningAsync(run, draft.DraftId)).Refusals);
        var mismatch = Assert.Single((await OpeningStatusAsync(run, Checker)).OpeningCutoff.Rows,
            row => row.Source == AccountingOpeningCutoffSourcesV1.OpeningDraft);
        Assert.Equal((draft.DraftId, (DateOnly?)OpeningDate, AccountingOpeningCutoffRowStatusesV1.Mismatch),
            (mismatch.SourceId!.Value, mismatch.Date, mismatch.Status));
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff-mismatch-approve")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(AccountingOpeningJournalCodesV1.CutoffMismatch, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));

        // The cutoff is changed to the draft's date (no journal yet, Finance clear); then the journal is approved.
        using (var proposed = await ProposeCutoffAsync(run, Preparer, OpeningDate, 2, Key("cutoff-to-opening")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        using (var approved = await ApproveCutoffAsync(run, Checker, 3, Key("cutoff-to-opening-approve")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        using (var posted = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff-journal-approve")))
        {
            Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync());
        }

        // With an approved opening journal the approved date no longer changes (409), even with Finance clear.
        using (var frozen = await ProposeCutoffAsync(run, Preparer, other, 4, Key("cutoff-frozen")))
        {
            var body = await frozen.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
            Assert.Equal(AccountingOpeningCutoffCodesV1.OpeningJournalPosted, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal((4L, OpeningDate), (await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c",
                ("@c", CompanyA)),
            DateOnly.FromDateTime(await run.ScalarAsync<DateTime>(
                "SELECT CutoffDate FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)))));
    }

    [SqlServerFact]
    public async Task Approving_a_waiting_cutoff_after_the_opening_journal_was_posted_on_the_approved_one_is_refused_and_the_approved_cutoff_stays_active()
    {
        // P2-2: A approved, B proposed, the opening journal posted on A; approving B is a 409.
        var finance = new CutoffDependence { Answer = new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null) };
        await using var run = await OpeningRunAsync(cutoff: false, services: finance.Register);
        await ApproveCutoffDateAsync(run, OpeningDate);
        var waiting = OpeningDate.AddDays(-1);
        using (var proposed = await ProposeCutoffAsync(run, Preparer, waiting, 2, Key("cutoff-b-propose")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        // The waiting proposal is not a date: the opening journal is approved on A.
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "cutoff-b-draft");
        using (var posted = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("cutoff-b-journal-approve")))
        {
            Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync());
        }

        var key = Key("cutoff-b-approve");
        using (var refused = await ApproveCutoffAsync(run, Checker, 3, key))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(AccountingOpeningCutoffCodesV1.OpeningJournalPosted,
                JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        // Nothing changes: A stays the active date, B stays proposed (there is no refused state), version 3; the refusal is
        // not recorded under the key; Finance still reads A.
        Assert.Equal(("Proposed", 3L, OpeningDate, waiting), (await run.ScalarAsync<string>(
                "SELECT Status FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<long>("SELECT Version FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)),
            DateOnly.FromDateTime(await run.ScalarAsync<DateTime>(
                "SELECT CutoffDate FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA))),
            DateOnly.FromDateTime(await run.ScalarAsync<DateTime>(
                "SELECT ProposedCutoffDate FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA)))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.opening-cutoff.approve.v1'",
            ("@c", CompanyA)));
        Assert.Equal(OpeningDate, (await FinanceCutoffAsync(run)).CutoffDate);
        Assert.NotEqual(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>The preparer proposes <paramref name="date"/>, the checker approves it (SENTETIK grants).</summary>
    private static async Task ApproveCutoffDateAsync(Run run, DateOnly date)
    {
        var version = await run.ScalarAsync<long>(
            "SELECT ISNULL(MAX(Version), 0) FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA));
        using (var proposed = await ProposeCutoffAsync(run, Preparer, date, version, Key("cutoff-setup")))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
        }

        using var approved = await ApproveCutoffAsync(run, Checker, version + 1, Key("cutoff-setup-approve"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> ProposeCutoffAsync(Run run, string user, DateOnly date, long version, string key)
    {
        await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftCreate);
        using var client = run.Client(user);
        var propose = Command(HttpMethod.Post, OpeningCutoffPath + "/proposals", key);
        propose.Content = JsonContent.Create(new ProposeAccountingOpeningCutoffRequestV1(date, version));
        return await client.SendAsync(propose);
    }

    private static async Task<HttpResponseMessage> ApproveCutoffAsync(Run run, string user, long version, string key)
    {
        using var client = run.Client(user);
        var approve = Command(HttpMethod.Post, OpeningCutoffPath + "/approval", key);
        approve.Content = JsonContent.Create(new ApproveAccountingOpeningCutoffRequestV1(version));
        return await client.SendAsync(approve);
    }

    /// <summary>Finance's view of the date through the REAL host adapter (registered per test by <see cref="CutoffDependence"/>).</summary>
    private static async Task<FinanceOpeningCutoffDateAnswerV1> FinanceCutoffAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IFinanceOpeningCutoffDateReadPortV1>();
        Assert.IsType<AccountingFinanceOpeningCutoffDatePortV1>(port);
        await Assert.ThrowsAsync<ArgumentException>(() => port.ReadAsync(CompanyB));
        return await port.ReadAsync(CompanyA);
    }

    /// <summary>
    /// Stands in for Finance's own count of cutoff-dependent accepted invoices (Finance owns it; its default answers
    /// "nothing in the way"). Also registers the real Finance cutoff read adapter, whatever the factory registered.
    /// </summary>
    private sealed class CutoffDependence : IAccountingOpeningCutoffDependencePortV1
    {
        public AccountingOpeningCutoffDependenceAnswerV1 Answer { get; set; } = new(true, 0, null, null);

        public int Calls { get; private set; }

        public void Register(IServiceCollection services)
        {
            services.RemoveAll<IAccountingOpeningCutoffDependencePortV1>();
            services.AddSingleton<IAccountingOpeningCutoffDependencePortV1>(this);
            services.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            services.AddScoped<IFinanceOpeningCutoffDateReadPortV1, AccountingFinanceOpeningCutoffDatePortV1>();
        }

        public Task<AccountingOpeningCutoffDependenceAnswerV1> ReadAsync(Guid companyId, DateOnly? inForce, DateOnly newCutoff,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Answer);
        }
    }
}
