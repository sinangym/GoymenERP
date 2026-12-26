using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item A over the real host and real SQL Server: POST /journal-reversal-proposals/{id}/rejection with the
/// development identities. The permission, the company boundary, maker/checker and idempotency are the host's own; every
/// account, grant and proposal is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manager_rejection_over_http_refuses_without_permission_another_company_and_the_proposer_and_replays_one_rejection()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var approver = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve);
        await run.GrantAsync(TestUsers.CompanyAViewer, CompanyB, AccountingJournalReversalPermissionNamesV1.Approve);
        var proposer = await run.GrantAsync(TestUsers.CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        await run.GrantAsync(TestUsers.SiteAuditReader, ErpPermissions.AccountingJournalsRead);
        var (journal, period, day) = await PostedSourceOnSql(run, 1);
        var proposal = Guid.NewGuid();
        await ProposeGeneralReversalByOnSql(run, proposal, journal, period, day, proposer);
        var path = $"/api/v1/accounting/journal-reversal-proposals/{proposal:D}/rejection";

        // No accounting.journal.reverse.approve in the company: 403, nothing recorded.
        using (var reader = run.Client(TestUsers.SiteAuditReader))
        using (var response = await reader.SendAsync(RejectionCommand(path, Key("reject-no-permission"))))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        // The permission in another company does not reach this company's proposal: 404.
        using (var other = run.Client(TestUsers.CompanyAViewer, CompanyB))
        using (var response = await other.SendAsync(RejectionCommand(path, Key("reject-other-company"))))
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        // Maker/checker: the proposer may not reject their own proposal, even with the permission.
        using (var own = run.Client(TestUsers.CompanyA))
        using (var response = await own.SendAsync(RejectionCommand(path, Key("reject-proposer"))))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1 AND Version=1 AND DecidedByUserId IS NULL",
            ("@c", CompanyA), ("@p", proposal)));

        using var client = run.Client(TestUsers.CompanyAViewer);
        var key = Key("reject-once");
        string first;
        using (var response = await client.SendAsync(RejectionCommand(path, key)))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            first = await response.Content.ReadAsStringAsync();
        }

        var view = JsonDocument.Parse(first).RootElement;
        Assert.Equal((proposal, "Rejected", 2, approver, "SENTETIK http muhasebe muduru reddi"),
            (view.GetProperty("proposalId").GetGuid(), view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32(),
                view.GetProperty("decidedBy").GetGuid(), view.GetProperty("decisionReason").GetString()));
        Assert.Equal(JsonValueKind.Null, view.GetProperty("reversalJournalId").ValueKind);

        // The same key again: the recorded answer is replayed; the proposal is not decided a second time.
        using (var replay = await client.SendAsync(RejectionCommand(path, key)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            var replayed = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal((proposal, "Rejected", 2, approver),
                (replayed.GetProperty("proposalId").GetGuid(), replayed.GetProperty("status").GetString(),
                    replayed.GetProperty("version").GetInt32(), replayed.GetProperty("decidedBy").GetGuid()));
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND Version=2 " +
            "AND DecidedByUserId=@m AND ReversalJournalId IS NULL", ("@c", CompanyA), ("@p", proposal), ("@m", approver)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EntityType=N'Accounting.JournalReversalProposal' " +
            "AND EntityId=@p AND EventType=N'accounting.journal-reversal.rejected.v1'", ("@c", CompanyA), ("@p", proposal.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyB)));
    }

    private static HttpRequestMessage RejectionCommand(string path, string key)
    {
        var request = Command(HttpMethod.Post, path, key);
        request.Content = JsonContent.Create(new { expectedVersion = 1, reason = "SENTETIK http muhasebe muduru reddi" });
        return request;
    }

    /// <summary>A general journal reversal proposal by the given proposer, through the store's proposal path.</summary>
    private static async Task ProposeGeneralReversalByOnSql(Run run, Guid proposalId, Guid journal, Guid period, DateOnly day, Guid proposer)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var store = ReversalPosting(scope.ServiceProvider);
        var proposal = AccountingJournalReversalPolicyV1.Propose(CompanyA, proposer,
            new(proposalId, journal, period, day, day, null, "SENTETIK http ters kayit teklifi"), DateTimeOffset.UtcNow);
        await store.CreateAsync(proposal, _ => Task.CompletedTask,
            VoucherMetadata(proposer) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
    }
}
