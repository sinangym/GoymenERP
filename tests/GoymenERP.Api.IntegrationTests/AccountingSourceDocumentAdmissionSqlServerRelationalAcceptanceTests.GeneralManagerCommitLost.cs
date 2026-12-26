using System.Data.Common;
using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item F, commit side, on the real host and real SQL Server: the manager's approval (through Onaylarım) and the
/// General Manager's approval are committed, and then the answer is lost (an exception after the commit). The decision stays
/// recorded once; a retry with the same key replays the recorded outcome and never writes a second step or journal. Every
/// amount, grant and proposal is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manager_and_general_manager_approvals_whose_answer_is_lost_after_the_commit_replay_one_decision_on_retry()
    {
        var fault = new LostAnswerAfterCommit();
        await using var run = await Run.StartAsync(true, services =>
        {
            JournalCurrency("TRY")(services);
            services.AddScoped(provider => new AccountingDbContext(
                new DbContextOptionsBuilder<AccountingDbContext>(provider.GetRequiredService<DbContextOptions<AccountingDbContext>>())
                    .AddInterceptors(fault.Saving, fault.Committed).Options, provider.GetRequiredService<ICompanyContext>()));
        });
        await OpenVoucherPeriod(run);
        var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve,
            ErpPermissions.AccountingJournalsRead);
        var generalManager = await run.GrantAsync(TestUsers.GroupAdmin, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var client = run.Client(TestUsers.CompanyAViewer);
        using var gm = run.Client(TestUsers.GroupAdmin);
        var (journal, proposal) = await LinkedProposalOnSql(run, 1);

        // The manager approves through Onaylarım (no limit recorded: the General Manager is required); the approval is
        // committed and the answer is lost.
        var managerKey = Key("lost-manager");
        fault.Arm((int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager);
        Assert.NotEqual(HttpStatusCode.OK, await LostAnswerAsync(client, OnaylarimCommand(proposal, managerKey, true, null)));
        Assert.Equal(1, fault.Fired);
        await AssertCommittedOnSql(run, proposal, journal, 4, 2, 1, 0, managerKey);
        var replayed = await OnaylarimDecideAsync(client, proposal, managerKey, true, null);
        Assert.Equal(("AwaitingGeneralManager", true),
            (replayed.GetProperty("state").GetString(), replayed.GetProperty("replayed").GetBoolean()));
        await AssertCommittedOnSql(run, proposal, journal, 4, 2, 1, 0, managerKey);
        await AssertWaitingOnSql(run, proposal, journal, manager, null, 0, true);

        // The General Manager approves; the journal is committed and the answer is lost.
        var gmKey = Key("lost-general-manager");
        fault.Arm((int)AccountingJournalReversalProposalStatusV1.Approved);
        Assert.NotEqual(HttpStatusCode.OK, await LostAnswerAsync(gm, ApprovalRequest(proposal, "general-manager-approval", gmKey, 2)));
        Assert.Equal(2, fault.Fired);
        await AssertCommittedOnSql(run, proposal, journal, 2, 3, 1, 1, gmKey);
        using (var retried = await gm.SendAsync(ApprovalRequest(proposal, "general-manager-approval", gmKey, 2)))
        {
            var body = await retried.Content.ReadAsStringAsync();
            Assert.True(retried.StatusCode == HttpStatusCode.OK, $"{(int)retried.StatusCode} {body}");
            Assert.Equal("true", Assert.Single(retried.Headers.GetValues("Idempotency-Replayed")));
            var view = JsonDocument.Parse(body).RootElement;
            Assert.Equal(("Approved", 3, generalManager), (view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32(),
                view.GetProperty("decidedBy").GetGuid()));
        }
        await AssertCommittedOnSql(run, proposal, journal, 2, 3, 1, 1, gmKey);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=2 AND DecidedBy=@g",
            ("@c", CompanyA), ("@p", proposal), ("@g", generalManager)));
        Assert.Equal(2, fault.Fired);
    }

    /// <summary>The committed decision: proposal at status/version, its step count and reversal journals, one command for the key.</summary>
    private static async Task AssertCommittedOnSql(Run run, Guid proposal, Guid journal, int status, int version, int steps, int journals,
        string key)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=@s AND Version=@v",
            ("@c", CompanyA), ("@p", proposal), ("@s", status), ("@v", version)));
        Assert.Equal(steps, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(journals, await ReversalJournalCountOnSql(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND IdempotencyKeyHash=@h",
            ("@c", CompanyA), ("@h", AccountingJournalReversalServiceV1.JournalReversalApprovalKeyHash(key))));
    }

    private static async Task<HttpStatusCode?> LostAnswerAsync(HttpClient client, HttpRequestMessage request)
    {
        try { using var response = await client.SendAsync(request); return response.StatusCode; }
        catch (Exception error) when (error.ToString().Contains(LostAnswerAfterCommit.Message, StringComparison.Ordinal)) { return null; }
    }

    /// <summary>
    /// Once per arming: notes the save that stores a journal reversal proposal at the armed status, lets its transaction
    /// commit, then throws, so the decision is durable and the caller never sees the answer.
    /// </summary>
    private sealed class LostAnswerAfterCommit
    {
        public const string Message = "SENTETIK answer lost after commit";
        private int armedStatus; private int seen; public int Fired;
        public SavingObserver Saving { get; }
        public CommitObserver Committed { get; }

        public LostAnswerAfterCommit() { Saving = new(this); Committed = new(this); }

        public void Arm(int status) { Volatile.Write(ref seen, 0); Volatile.Write(ref armedStatus, status); }

        private void Observe(DbContext? context)
        {
            var status = Volatile.Read(ref armedStatus);
            if (status == 0 || context is null) return;
            if (context.ChangeTracker.Entries().Any(entry => entry.Entity.GetType().Name == "AccountingJournalReversalProposalRow"
                    && entry.State == EntityState.Modified && entry.Property("Status").CurrentValue is int current && current == status))
                Volatile.Write(ref seen, 1);
        }

        private void AfterCommit()
        {
            if (Interlocked.CompareExchange(ref seen, 0, 1) != 1) return;
            var status = Volatile.Read(ref armedStatus);
            if (status == 0 || Interlocked.CompareExchange(ref armedStatus, 0, status) != status) return;
            Interlocked.Increment(ref Fired);
            throw new InvalidOperationException(Message);
        }

        public sealed class SavingObserver(LostAnswerAfterCommit owner) : SaveChangesInterceptor
        {
            public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            { owner.Observe(eventData.Context); return result; }

            public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            { owner.Observe(eventData.Context); return ValueTask.FromResult(result); }
        }

        public sealed class CommitObserver(LostAnswerAfterCommit owner) : DbTransactionInterceptor
        {
            public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => owner.AfterCommit();

            public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            { owner.AfterCommit(); return Task.CompletedTask; }
        }
    }
}
