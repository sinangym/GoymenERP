using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Z-01 bulk mapping / capacity list (V6 2.3) on real SQL: only producible draft/active cards, ordinal code pages, the
/// unmapped fields and the pending proposal made by the ordinary op 8 path. Synthetic isolated database only.
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task The_mapping_list_pages_only_producible_draft_and_active_cards_with_their_gaps_and_pending_proposal()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            var active=await ActiveCardAsync(factory,maker,"mapping-active");
            var draft=await DraftCardAsync(maker,"mapping-draft");
            var inactive=await ActiveCardAsync(factory,maker,"mapping-inactive");
            var notProducible=await ActiveCardAsync(factory,maker,"mapping-bought");
            await SetAsync(factory,"UPDATE product.Products SET ProductionOutputValue=1,ProductionOutputProvenance=1 WHERE Id IN (@a,@b,@c)",active,draft,inactive);
            await SetAsync(factory,"UPDATE product.Products SET Lifecycle=2 WHERE Id=@a",inactive,inactive,inactive);
            var versions=await ListAsync(maker,"?limit=100");
            var activeVersion=versions.Items.Single(x=>x.ProductId==active).ProductVersion;
            var proposal=Guid.NewGuid();
            using(var proposed=await ProposeAsync(maker,active,new(proposal,activeVersion,"0",new(true,true,false,true),true,false,
                ProductDefaultPurchasePurposeV1.Trade,[],"SENTETIK mapping proposal"),"mapping-propose"))
                Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);

            var seen=new List<ProductPurposeMappingRowV1>();string? after=null;
            do
            {
                var page=await ListAsync(maker,after is null?"?limit=1":$"?after={Uri.EscapeDataString(after)}&limit=1");
                Assert.True(page.Items.Count<=1);Assert.Equal(ProductPurposeMappingContractsV1.SourceVersion,page.SourceVersion);
                seen.AddRange(page.Items);after=page.NextAfter;
            } while(after is not null);
            Assert.Equal(seen.Select(x=>x.Code).Order(StringComparer.Ordinal),seen.Select(x=>x.Code));
            Assert.Contains(seen,x=>x.ProductId==active);Assert.Contains(seen,x=>x.ProductId==draft);
            Assert.DoesNotContain(seen,x=>x.ProductId==inactive||x.ProductId==notProducible);
            var row=seen.Single(x=>x.ProductId==active);
            Assert.Equal((proposal,false),(row.Pending?.ProposalId,row.IsDraft));
            // D P2: the row carries what is proposed, so a bulk approver sees it (purpose, roles, resale flag, reason, proposer).
            Assert.Equal((ProductDefaultPurchasePurposeV1.Trade,true,"SENTETIK mapping proposal"),
                (row.Pending!.Profile.DefaultPurchasePurpose,row.Pending.Profile.BoughtForResale,row.Pending.Reason));
            Assert.Equal(new ProductPurposeRolesV1(true,true,false,true),row.Pending.Profile.Roles);
            // The proposal is not decided: the stored profile is still unset, so both gaps stay (never a silent default).
            Assert.Equal(new[]{ProductPurposeMappingFieldsV1.DefaultPurchasePurpose,ProductPurposeMappingFieldsV1.WorkCenters},row.Missing);
            Assert.True(seen.Single(x=>x.ProductId==draft).IsDraft);

            // A proposal shown and then overtaken (the card changed) is never approved: 409, the reject still passes.
            await GrantAsync(factory,DeciderId,GoymenERP.Modules.Identity.Domain.Assignments.ProductMasterOperation.DecidePurposeProfile);
            using(var off=await LifecycleAsync(maker,active,"deactivation",activeVersion,"mapping-off"))Assert.Equal(HttpStatusCode.OK,off.StatusCode);
            using(var checker=factory.CreateClientFor("company-a-user",CompanyA))
            using(var stale=await DecideAsync(checker,active,proposal,ProductPurposeDecisionKindV1.Approve,"mapping-stale-approve"))
                Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
            foreach(var bad in new[]{"?limit=0","?limit=101","?limit=x","?other=1","?after=&limit=5","?limit=1&limit=2"})
            {
                using var refused=await maker.GetAsync("/api/v1/product-purpose-profiles"+bad);
                Assert.Equal(HttpStatusCode.BadRequest,refused.StatusCode);
            }
        });

    private static async Task<ProductPurposeMappingPageV1> ListAsync(HttpClient client,string query)
    {
        using var response=await client.GetAsync("/api/v1/product-purpose-profiles"+query);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductPurposeMappingPageV1>())!;
    }

    private static async Task<Guid> DraftCardAsync(HttpClient client,string key)
    {
        using var response=await CreateAsync(client,key,"SENTETIK purpose card "+key);Assert.Equal(HttpStatusCode.Created,response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product.Id;
    }

    private static async Task SetAsync(SqlServerRelationalApiFactory factory,string sqlText,Guid a,Guid b,Guid c)
    {
        // Isolated fixture only: the producible role and the inactive state are the preconditions of this read.
        await using var sql=new SqlConnection(factory.DatabaseConnectionString);await sql.OpenAsync();await using var command=sql.CreateCommand();
        command.CommandText=sqlText;command.Parameters.AddWithValue("@a",a);command.Parameters.AddWithValue("@b",b);command.Parameters.AddWithValue("@c",c);
        Assert.True(await command.ExecuteNonQueryAsync()>0);
    }
}
