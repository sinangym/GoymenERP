using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-110 R6 on real SQL through the real host: the bağlantı increase decision name is registered (no longer the 503
/// permission_unregistered) and granted to no role, so a user without it is a code-less 403; the proposer cannot decide their own
/// increase even when holding the name (409 sales_contract_self_decision); a second person holding it approves (100 t → 120 t,
/// only the difference applied) and rejects a later proposal (the quantity stays). Grants here are SENTETIK test roles only.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task R6_a_baglanti_increase_is_decided_only_by_a_second_person_holding_the_registered_name_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var contractId = await ActiveContractAsync(run, party, account, "r6-decision");
        await GrantAsync(run, TestUsers.CompanyA, Company, SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead);
        await GrantAsync(run, TestUsers.CompanyAViewer, Company, SalesPermissionManifestV1.ContractsRead);
        using var proposer = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
        using var decider = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, Company);
        var path = $"/api/v1/sales/contracts/{contractId:D}/commitment";

        using (var recorded = await proposer.SendAsync(Post(path, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "r6-record")))
            Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        var proposal = await ProposeAsync(proposer, path, "120", "r6-propose-1");

        // Registered, not granted: the second person without the name is a code-less 403, never the old 503.
        using (var noGrant = await decider.SendAsync(Post($"{path}/increases/{proposal.Id:D}/approval",
                   $"{{\"expectedVersion\":\"{proposal.Version}\"}}", "r6-approve-no-grant")))
            Assert.Equal(HttpStatusCode.Forbidden, noGrant.StatusCode);

        // The proposer holding the name is still refused: the domain's four-eyes rule.
        await GrantAsync(run, TestUsers.CompanyA, Company, SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove);
        using (var self = await proposer.SendAsync(Post($"{path}/increases/{proposal.Id:D}/approval",
                   $"{{\"expectedVersion\":\"{proposal.Version}\"}}", "r6-approve-self")))
        {
            Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
            Assert.Equal("sales_contract_self_decision",
                (await self.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        await GrantAsync(run, TestUsers.CompanyAViewer, Company, SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove);
        using (var approved = await decider.SendAsync(Post($"{path}/increases/{proposal.Id:D}/approval",
                   $"{{\"expectedVersion\":\"{proposal.Version}\"}}", "r6-approve")))
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var afterApproval = await proposer.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("120", afterApproval.GetProperty("committedQuantity").GetString());

        var second = await ProposeAsync(proposer, path, "150", "r6-propose-2");
        using (var rejected = await decider.SendAsync(Post($"{path}/increases/{second.Id:D}/rejection",
                   $"{{\"expectedVersion\":\"{second.Version}\",\"reason\":\"SENTETIK ret\"}}", "r6-reject")))
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var afterRejection = await proposer.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("120", afterRejection.GetProperty("committedQuantity").GetString());
        var proposals = afterRejection.GetProperty("increaseProposals").EnumerateArray().ToArray();
        Assert.Equal(2, proposals.Length);
        var first = Assert.Single(proposals, item => item.GetProperty("proposalId").GetGuid() == proposal.Id);
        var later = Assert.Single(proposals, item => item.GetProperty("proposalId").GetGuid() == second.Id);
        // P3-2: the states, the decider (a second person, the same one for both decisions) and the rejection reason.
        Assert.Equal(("Approved", "100", "120"), (first.GetProperty("state").GetString(),
            first.GetProperty("fromQuantity").GetString(), first.GetProperty("toQuantity").GetString()));
        Assert.Equal(("Rejected", "120", "150", "SENTETIK ret"), (later.GetProperty("state").GetString(),
            later.GetProperty("fromQuantity").GetString(), later.GetProperty("toQuantity").GetString(),
            later.GetProperty("decisionReason").GetString()));
        var decidedBy = first.GetProperty("decidedBy").GetString();
        Assert.False(string.IsNullOrWhiteSpace(decidedBy));
        Assert.Equal(decidedBy, later.GetProperty("decidedBy").GetString());
        Assert.NotEqual(first.GetProperty("proposedBy").GetString(), decidedBy);
        Assert.Equal(first.GetProperty("proposedBy").GetString(), later.GetProperty("proposedBy").GetString());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("decidedAtUtc").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, later.GetProperty("decidedAtUtc").ValueKind);
        // Only the difference was applied and nothing was bound: committed 120, allocated 0, all 120 still undetermined.
        Assert.Equal(("120", "0", "120"), (afterRejection.GetProperty("committedQuantity").GetString(),
            afterRejection.GetProperty("allocatedQuantity").GetString(),
            afterRejection.GetProperty("productUndeterminedQuantity").GetString()));
        // One audit event per decision, written by the decider; the refused attempts (403, self-decision) wrote none.
        foreach (var eventType in new[] { "sales.contract.commitment-increase-approved.v1", "sales.contract.commitment-increase-rejected.v1" })
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = @t AND [EntityId] = @c",
                ("@t", eventType), ("@c", contractId.ToString("D"))));
            Assert.Equal(decidedBy, await run.ScalarAsync<string>("SELECT TOP(1) [ActorId] FROM [audit].[AuditEvents] "
                + "WHERE [EventType] = @t AND [EntityId] = @c", ("@t", eventType), ("@c", contractId.ToString("D"))));
        }
    }

    private static async Task<(Guid Id, string Version)> ProposeAsync(HttpClient client, string path, string quantity, string key)
    {
        var before = await client.GetFromJsonAsync<JsonElement>(path);
        var version = before.GetProperty("version").GetString()!;
        using (var proposed = await client.SendAsync(Post($"{path}/increases",
                   $"{{\"expectedVersion\":\"{version}\",\"quantity\":\"{quantity}\",\"reason\":\"SENTETIK artış\"}}", key)))
            Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
        var after = await client.GetFromJsonAsync<JsonElement>(path);
        var pending = after.GetProperty("increaseProposals").EnumerateArray()
            .Single(item => item.GetProperty("toQuantity").GetString() == quantity);
        return (pending.GetProperty("proposalId").GetGuid(), after.GetProperty("version").GetString()!);
    }
}
