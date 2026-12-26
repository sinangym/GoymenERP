using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje items E and F on the real host and real SQL Server. E: the company limit is recorded through the real Settings
/// command and the host-resolved manager approval (POST …/approval) reads it through the real Settings provider. F: the
/// manager's and the General Manager's approvals fail at their save, just before anything is written; nothing is left and
/// a retry with the same key decides once. Only the money currency candidates are synthetic (the voucher currency is not a
/// Settings catalog currency). Every amount, grant and proposal is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string JournalGmLimitPath = GoymenERP.Api.Endpoints.SettingsCompanyPolicyEndpoints.CompanyPolicyPath
        + "/accounting-journal-gm-approval-limit";

    [SqlServerFact]
    public async Task Manager_approval_on_the_host_reads_the_limit_recorded_through_settings_below_approves_and_above_waits()
    {
        await using var run = await Run.StartAsync(true, JournalCurrency("TRY")); await OpenVoucherPeriod(run);
        var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve);
        await run.GrantAsync(TestUsers.CompanyA, SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
        using var client = run.Client(TestUsers.CompanyAViewer);
        using var editor = run.Client(TestUsers.CompanyA);

        var (above, aboveProposal) = await LinkedProposalOnSql(run, 1);
        var debit = await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j",
            ("@c", CompanyA), ("@j", above));
        await RecordJournalGmLimitAsync(editor, "0", debit - 0.01m);
        var recorded = await ReadJournalGmLimitAsync(editor);
        Assert.Equal(debit - 0.01m, recorded.Limit); Assert.Equal(1L, recorded.Version);
        var waiting = await ManagerApprovalAsync(client, aboveProposal, Key("host-above"), 1);
        Assert.Equal(("AwaitingGeneralManager", 2), (waiting.GetProperty("status").GetString(), waiting.GetProperty("version").GetInt32()));
        await AssertWaitingOnSql(run, aboveProposal, above, manager, recorded.Limit, recorded.Version, true);

        // Below the limit (a new version equal to the journal total): the manager's approval posts one reversal journal.
        await RecordJournalGmLimitAsync(editor, "1", debit);
        var raised = await ReadJournalGmLimitAsync(editor);
        Assert.Equal((debit, 2L), (raised.Limit, raised.Version));
        var (below, belowProposal) = await LinkedProposalOnSql(run, 2);
        var approved = await ManagerApprovalAsync(client, belowProposal, Key("host-below"), 1);
        Assert.Equal(("Approved", 2), (approved.GetProperty("status").GetString(), approved.GetProperty("version").GetInt32()));
        Assert.Equal(1, await ReversalJournalCountOnSql(run, below));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", belowProposal)));
    }

    [SqlServerFact]
    public async Task Manager_and_general_manager_approvals_interrupted_at_their_save_leave_nothing_and_one_retry_decides_once()
    {
        var fault = new ProposalSaveFault();
        await using var run = await Run.StartAsync(true, services =>
        {
            JournalCurrency("TRY")(services);
            services.AddScoped(provider => new AccountingDbContext(
                new DbContextOptionsBuilder<AccountingDbContext>(provider.GetRequiredService<DbContextOptions<AccountingDbContext>>())
                    .AddInterceptors(fault).Options, provider.GetRequiredService<ICompanyContext>()));
        });
        await OpenVoucherPeriod(run);
        await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve);
        var generalManager = await run.GrantAsync(TestUsers.GroupAdmin, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var client = run.Client(TestUsers.CompanyAViewer);
        using var gm = run.Client(TestUsers.GroupAdmin);
        var (journal, proposal) = await LinkedProposalOnSql(run, 1);

        // The manager's approval (no limit recorded: the General Manager is required) fails at its save.
        var managerKey = Key("interrupted-manager");
        fault.Arm((int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager);
        Assert.NotEqual(HttpStatusCode.OK, await InterruptedAsync(client, ApprovalRequest(proposal, "approval", managerKey, 1)));
        Assert.Equal(1, fault.Fired);
        await AssertUntouchedOnSql(run, proposal, journal, 1, 1, 0, managerKey, AccountingJournalReversalCommandNamesV1.Approve);
        var saved = await ManagerApprovalAsync(client, proposal, managerKey, 1);
        Assert.Equal(("AwaitingGeneralManager", 2), (saved.GetProperty("status").GetString(), saved.GetProperty("version").GetInt32()));
        using (var replay = await client.SendAsync(ApprovalRequest(proposal, "approval", managerKey, 1)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal)));

        // The General Manager's approval fails at its save: still waiting, no journal, no recorded outcome.
        var gmKey = Key("interrupted-general-manager");
        fault.Arm((int)AccountingJournalReversalProposalStatusV1.Approved);
        Assert.NotEqual(HttpStatusCode.OK, await InterruptedAsync(gm, ApprovalRequest(proposal, "general-manager-approval", gmKey, 2)));
        Assert.Equal(2, fault.Fired);
        await AssertUntouchedOnSql(run, proposal, journal, 4, 2, 1, gmKey, null);
        using (var retried = await gm.SendAsync(ApprovalRequest(proposal, "general-manager-approval", gmKey, 2)))
        {
            var body = await retried.Content.ReadAsStringAsync();
            Assert.True(retried.StatusCode == HttpStatusCode.OK, $"{(int)retried.StatusCode} {body}");
            var view = JsonDocument.Parse(body).RootElement;
            Assert.Equal(("Approved", 3, generalManager), (view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32(),
                view.GetProperty("decidedBy").GetGuid()));
        }
        using (var replay = await gm.SendAsync(ApprovalRequest(proposal, "general-manager-approval", gmKey, 2)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }
        Assert.Equal(1, await ReversalJournalCountOnSql(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=2 AND DecidedBy=@g",
            ("@c", CompanyA), ("@p", proposal), ("@g", generalManager)));
        Assert.Equal(2, fault.Fired);
    }

    /// <summary>Proposal still at the given status/version, the given step count, no reversal journal, no command for the key.</summary>
    private static async Task AssertUntouchedOnSql(Run run, Guid proposal, Guid journal, int status, int version, int steps, string key,
        string? commandName)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=@s AND Version=@v AND ReversalJournalId IS NULL",
            ("@c", CompanyA), ("@p", proposal), ("@s", status), ("@v", version)));
        Assert.Equal(steps, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(0, await ReversalJournalCountOnSql(run, journal));
        // No recorded idempotency outcome for the interrupted key (any command name).
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND IdempotencyKeyHash=@h AND (@n IS NULL OR CommandName=@n)",
            ("@c", CompanyA), ("@h", AccountingJournalReversalServiceV1.JournalReversalApprovalKeyHash(key)), ("@n", (object?)commandName ?? DBNull.Value)));
    }

    private static async Task<HttpStatusCode?> InterruptedAsync(HttpClient client, HttpRequestMessage request)
    {
        try { using var response = await client.SendAsync(request); return response.StatusCode; }
        catch (Exception error) when (error.ToString().Contains(ProposalSaveFault.Message, StringComparison.Ordinal)) { return null; }
    }

    private static HttpRequestMessage ApprovalRequest(Guid proposal, string action, string key, int expectedVersion)
    {
        var request = Command(HttpMethod.Post, $"/api/v1/accounting/journal-reversal-proposals/{proposal:D}/{action}", key);
        request.Content = JsonContent.Create(new { expectedVersion });
        return request;
    }

    private static async Task<JsonElement> ManagerApprovalAsync(HttpClient client, Guid proposal, string key, int expectedVersion)
    {
        using var response = await client.SendAsync(ApprovalRequest(proposal, "approval", key, expectedVersion));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<(decimal? Limit, long Version)> ReadJournalGmLimitAsync(HttpClient client)
    {
        using var response = await client.GetAsync(JournalGmLimitPath);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        var view = JsonDocument.Parse(body).RootElement;
        var limit = view.GetProperty("limitTl");
        return (limit.ValueKind == JsonValueKind.Null ? null : decimal.Parse(limit.GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            long.Parse(view.GetProperty("version").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Fails the save that would store a journal reversal proposal at the armed status, once per arming.</summary>
    private sealed class ProposalSaveFault : SaveChangesInterceptor
    {
        public const string Message = "SENTETIK save interrupted before commit";
        private int armedStatus; public int Fired;
        public void Arm(int status) => Volatile.Write(ref armedStatus, status);

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        { Check(eventData.Context); return result; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        { Check(eventData.Context); return ValueTask.FromResult(result); }

        private void Check(DbContext? context)
        {
            var status = Volatile.Read(ref armedStatus);
            if (status == 0 || context is null) return;
            if (!context.ChangeTracker.Entries().Any(entry => entry.Entity.GetType().Name == "AccountingJournalReversalProposalRow"
                    && entry.State == EntityState.Modified && entry.Property("Status").CurrentValue is int current && current == status)) return;
            if (Interlocked.CompareExchange(ref armedStatus, 0, status) != status) return;
            Interlocked.Increment(ref Fired);
            throw new InvalidOperationException(Message);
        }
    }
}
