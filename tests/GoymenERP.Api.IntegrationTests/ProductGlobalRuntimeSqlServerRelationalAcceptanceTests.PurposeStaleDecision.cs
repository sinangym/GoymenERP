using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Z-01 review (B + D, 26 Dec): a proposal made before the card changed must never lock the card. Only an approval needs
/// the proposal's versions; a rejection passes on a stale proposal, records the card's CURRENT version, and the card can
/// be proposed again and still reads its history. A concurrent approval and rejection end in one decision.
/// Synthetic isolated database; no production grant.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task A_stale_proposal_is_refused_for_approval_but_can_be_rejected_and_the_card_is_proposed_again()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            using var checker=factory.CreateClientFor("company-a-user",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-stale-chain");
            await GrantAsync(factory,DeciderId,ProductMasterOperation.DecidePurposeProfile);
            var proposalId=Guid.NewGuid();
            using(var proposed=await ProposeAsync(maker,product,Proposal(proposalId,"1"),"stale-propose"))
                Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);
            using(var off=await LifecycleAsync(maker,product,"deactivation","1","stale-off"))Assert.Equal(HttpStatusCode.OK,off.StatusCode);
            using(var on=await LifecycleAsync(maker,product,"reactivation","2","stale-on"))Assert.Equal(HttpStatusCode.OK,on.StatusCode);
            using(var approve=await DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"stale-approve"))
            {
                Assert.Equal(HttpStatusCode.Conflict,approve.StatusCode);
                Assert.Equal(ProductPurposeProfileCodesV1.VersionConflict,(await approve.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
            using(var reject=await DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Reject,"stale-reject"))
            {
                Assert.Equal(HttpStatusCode.OK,reject.StatusCode);
                var view=(await reject.Content.ReadFromJsonAsync<ProductPurposeProfileMutationV1>())!.Profile;
                Assert.Equal(("3","0",null),(view.ProductVersion,view.ProfileVersion,view.Pending));
            }
            // The rejection's audit carries the card's current version unchanged (before == after == 3).
            Assert.Equal((3,3),await ScalarPairAsync(factory.DatabaseConnectionString,
                "SELECT TOP(1) [EntityVersionBefore],[EntityVersionAfter] FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36),@p) AND [EventType]=N'product.card.purpose-profile.rejected.v1'",product));
            using(var again=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"3"),"stale-propose-again"))
                Assert.Equal(HttpStatusCode.Created,again.StatusCode);
            using var history=await maker.GetAsync($"/api/v1/products/{product:D}/history");
            Assert.Equal(HttpStatusCode.OK,history.StatusCode);
        });

    [SqlServerFact]
    public Task A_concurrent_approval_and_rejection_of_one_proposal_end_in_one_decision()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            using var checker=factory.CreateClientFor("company-a-user",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-decision-race");
            await GrantAsync(factory,DeciderId,ProductMasterOperation.DecidePurposeProfile);
            var proposalId=Guid.NewGuid();
            using(var proposed=await ProposeAsync(maker,product,Proposal(proposalId,"1"),"race-propose"))
                Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);
            var both=await Task.WhenAll(DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"race-approve"),
                DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Reject,"race-reject"));
            try
            {
                Assert.Equal(new[]{HttpStatusCode.OK,HttpStatusCode.Conflict},both.Select(x=>x.StatusCode).OrderBy(x=>(int)x).ToArray());
            }
            finally { foreach(var response in both)response.Dispose(); }
            Assert.Equal((1,1),await ScalarPairAsync(factory.DatabaseConnectionString,
                "SELECT (SELECT COUNT(*) FROM product.PurposeProposals WHERE ProposalId=@p AND Status IN (2,3)),"
                +"(SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] IN (N'product.card.purpose-profile.approved.v1',N'product.card.purpose-profile.rejected.v1'))",proposalId));
        });

    private static Task<HttpResponseMessage> LifecycleAsync(HttpClient client,Guid product,string action,string version,string key)
    {
        var request=new HttpRequestMessage(HttpMethod.Post,$"/api/v1/products/{product:D}/{action}")
        {Content=JsonContent.Create(new ChangeProductLifecycleRequest(version,"SENTETIK yasam dongusu"))};
        request.Headers.Add("Idempotency-Key",key);return client.SendAsync(request);
    }
}
