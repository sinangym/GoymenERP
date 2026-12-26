using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item F, rejection side, on the real host and real SQL Server: the Accounting Manager rejects a Finance-linked
/// reversal proposal over POST /journal-reversal-proposals/{id}/rejection and, for a second proposal, through Onaylarım
/// (approve = false with a reason). Each rejection is committed and then its answer is lost (an exception right after the
/// commit, <see cref="LostAnswerAfterCommit"/>). The rejection stays recorded once; a retry with the same key replays it
/// (Rejected, version 2, the reason kept), no reversal journal and no General Manager step is written, and the Finance
/// rejection returns to the accountant (FNS-D238, status 5). Every grant, proposal and amount is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manager_rejections_whose_answer_is_lost_after_the_commit_replay_one_rejection_on_retry_and_write_no_journal()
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
        using var client = run.Client(TestUsers.CompanyAViewer);
        var (httpJournal, httpProposal) = await LinkedProposalOnSql(run, 1);
        var (onaylarimJournal, onaylarimProposal) = await LinkedProposalOnSql(run, 2);
        const int rejected = (int)AccountingJournalReversalProposalStatusV1.Rejected;

        // The rejection command: committed, answer lost; the same key replays the recorded rejection.
        const string httpReason = "SENTETIK http muhasebe muduru reddi";
        var path = $"/api/v1/accounting/journal-reversal-proposals/{httpProposal:D}/rejection";
        var httpKey = Key("lost-rejection");
        fault.Arm(rejected);
        Assert.NotEqual(HttpStatusCode.OK, await LostAnswerAsync(client, RejectionCommand(path, httpKey)));
        Assert.Equal(1, fault.Fired);
        await AssertRejectedOnSql(run, httpProposal, httpJournal, manager, httpReason);
        using (var retried = await client.SendAsync(RejectionCommand(path, httpKey)))
        {
            var body = await retried.Content.ReadAsStringAsync();
            Assert.True(retried.StatusCode == HttpStatusCode.OK, $"{(int)retried.StatusCode} {body}");
            Assert.Equal("true", Assert.Single(retried.Headers.GetValues("Idempotency-Replayed")));
            var view = JsonDocument.Parse(body).RootElement;
            Assert.Equal((httpProposal, "Rejected", 2, manager, httpReason), (view.GetProperty("proposalId").GetGuid(),
                view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32(), view.GetProperty("decidedBy").GetGuid(),
                view.GetProperty("decisionReason").GetString()));
            Assert.Equal(JsonValueKind.Null, view.GetProperty("reversalJournalId").ValueKind);
        }
        await AssertRejectedOnSql(run, httpProposal, httpJournal, manager, httpReason);

        // Onaylarım: the manager's rejection with a reason; committed, answer lost; the same key replays it.
        const string onaylarimReason = "SENTETIK onaylarim reddi cevabi kayboldu";
        var onaylarimKey = Key("lost-onaylarim-rejection");
        fault.Arm(rejected);
        Assert.NotEqual(HttpStatusCode.OK, await LostAnswerAsync(client, OnaylarimCommand(onaylarimProposal, onaylarimKey, false, onaylarimReason)));
        Assert.Equal(2, fault.Fired);
        await AssertRejectedOnSql(run, onaylarimProposal, onaylarimJournal, manager, onaylarimReason);
        var replayed = await OnaylarimDecideAsync(client, onaylarimProposal, onaylarimKey, false, onaylarimReason);
        Assert.Equal(("Rejected", true), (replayed.GetProperty("state").GetString(), replayed.GetProperty("replayed").GetBoolean()));
        await AssertRejectedOnSql(run, onaylarimProposal, onaylarimJournal, manager, onaylarimReason);
        await AssertRejectedOnSql(run, httpProposal, httpJournal, manager, httpReason);
        Assert.Equal(2, fault.Fired);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
    }

    /// <summary>
    /// The committed rejection: the proposal rejected once at version 2 by the manager with the reason and no reversal journal,
    /// one rejection audit, no General Manager step, and its Finance rejection returned to the accountant (status 5).
    /// </summary>
    private static async Task AssertRejectedOnSql(Run run, Guid proposal, Guid journal, Guid manager, string reason)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND Version=2 " +
            "AND DecidedByUserId=@m AND DecisionReason=@r AND ReversalJournalId IS NULL",
            ("@c", CompanyA), ("@p", proposal), ("@m", manager), ("@r", reason)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EntityType=N'Accounting.JournalReversalProposal' " +
            "AND EntityId=@p AND EventType=N'accounting.journal-reversal.rejected.v1'", ("@c", CompanyA), ("@p", proposal.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(0, await ReversalJournalCountOnSql(run, journal));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ProposalId=@p AND Status=5",
            ("@c", CompanyA), ("@p", proposal)));
    }
}
