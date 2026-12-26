using System.Net;
using System.Security.Claims;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Idempotency.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Identity.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Z-01 real HTTP + SQL: two people (op 8 proposes, op 9 decides), the card's roles as the single source, refusals,
/// races, history and the forward-fix Down guards. Synthetic isolated database; no production grants. Written; run with the
/// isolated SQL Server fixture (SqlServerFact).
/// </summary>
public sealed partial class ProductGlobalRuntimeSqlServerRelationalAcceptanceTests
{
    // The bootstrap's second synthetic user (company-a-user); given ONLY op 9 here, so op 8 and op 9 stay distinct grants.
    private static readonly Guid DeciderId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly ProductPurposeRolesV1 TradeRoles = new(true, true, false, false);

    [SqlServerFact]
    public Task Purpose_profile_needs_two_people_changes_the_card_roles_once_and_reads_in_the_history()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            using var checker=factory.CreateClientFor("company-a-user",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-two-people");
            await GrantAsync(factory,DeciderId,ProductMasterOperation.DecidePurposeProfile);
            var proposalId=Guid.NewGuid();
            using(var proposed=await ProposeAsync(maker,product,Proposal(proposalId,"1"),"purpose-propose"))
                Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);
            // B mutation 1: the proposer can never decide (409, module precedent), with nothing written.
            using(var own=await DecideAsync(maker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"purpose-self"))
            {
                Assert.Equal(HttpStatusCode.Conflict,own.StatusCode);
                Assert.Equal(ProductPurposeProfileCodesV1.SelfDecision,(await own.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
            using var approved=await DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"purpose-approve");
            Assert.Equal(HttpStatusCode.OK,approved.StatusCode);
            var view=(await approved.Content.ReadFromJsonAsync<ProductPurposeProfileMutationV1>())!.Profile;
            Assert.Equal((TradeRoles,"2","1"),(view.Roles,view.ProductVersion,view.ProfileVersion));
            Assert.Equal(new[]{ProductPurchaseClassV1.Trade},view.AllowedClasses);
            using(var replay=await DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"purpose-approve"))
                Assert.Equal("true",Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal((1,1),await ScalarPairAsync(factory.DatabaseConnectionString,
                "SELECT (SELECT [PurchasableProvenance] FROM product.Products WHERE Id=@p),(SELECT [Version]-1 FROM product.Products WHERE Id=@p)",product));
            // D P1-1: the card history reads the proposal and the decision (no 500).
            using var history=await maker.GetAsync($"/api/v1/products/{product:D}/history");
            Assert.Equal(HttpStatusCode.OK,history.StatusCode);
            var operations=(await history.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries").EnumerateArray()
                .Select(x=>x.GetProperty("operation").GetString()).ToArray();
            Assert.Equal(new[]{"DecidePurposeProfile","ProposePurposeProfile"},operations.Take(2));
        });

    [SqlServerFact]
    public Task A_second_pending_proposal_and_a_concurrent_proposal_are_409_never_503()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-pending");
            using(var first=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"1"),"purpose-first"))
                Assert.Equal(HttpStatusCode.Created,first.StatusCode);
            // B mutation 2: a second pending proposal is refused.
            using(var second=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"1"),"purpose-second"))
            {
                Assert.Equal(HttpStatusCode.Conflict,second.StatusCode);
                Assert.Equal(ProductPurposeProfileCodesV1.PendingExists,(await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
            var racer=await ActiveCardAsync(factory,maker,"purpose-race");
            var both=await Task.WhenAll(ProposeAsync(maker,racer,Proposal(Guid.NewGuid(),"1"),"race-a"),ProposeAsync(maker,racer,Proposal(Guid.NewGuid(),"1"),"race-b"));
            Assert.Equal(new[]{HttpStatusCode.Conflict,HttpStatusCode.Created},both.Select(x=>x.StatusCode).OrderBy(x=>(int)x).Reverse().ToArray());
            foreach(var response in both)response.Dispose();
            Assert.Equal((1,0),await ScalarPairAsync(factory.DatabaseConnectionString,
                "SELECT (SELECT COUNT(*) FROM product.PurposeProposals WHERE ProductId=@p AND Status=1),0",racer));
        });

    [SqlServerFact]
    public Task The_decision_reads_only_its_own_grant_and_other_company_or_stale_or_draft_requests_are_refused()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            using var checker=factory.CreateClientFor("company-a-user",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-authority");
            // B mutation 3: op 8 alone never authorizes a decision.
            await GrantAsync(factory,DeciderId,ProductMasterOperation.ProposePurposeProfile);
            var proposalId=Guid.NewGuid();
            using(var proposed=await ProposeAsync(maker,product,Proposal(proposalId,"1"),"auth-propose"))Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);
            using(var denied=await DecideAsync(checker,product,proposalId,ProductPurposeDecisionKindV1.Approve,"auth-decide"))
                Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
            using(var otherCompany=factory.CreateClientFor("company-a-user",CompanyB))
            using(var foreign=await DecideAsync(otherCompany,product,proposalId,ProductPurposeDecisionKindV1.Approve,"auth-foreign"))
                Assert.Equal(HttpStatusCode.Forbidden,foreign.StatusCode);
            using(var stale=await ProposeAsync(maker,await ActiveCardAsync(factory,maker,"purpose-stale"),Proposal(Guid.NewGuid(),"7"),"auth-stale"))
                Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
            using var draftResponse=await CreateAsync(maker,"purpose-draft-card","SENTETIK draft purpose");
            var draft=(await draftResponse.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product.Id;
            using(var onDraft=await ProposeAsync(maker,draft,Proposal(Guid.NewGuid(),"1"),"auth-draft"))
            {
                Assert.Equal(HttpStatusCode.Conflict,onDraft.StatusCode);
                Assert.Equal(ProductPurposeProfileCodesV1.CardIsDraft,(await onDraft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
            using(var invented=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"1") with {WorkCenters=[new(CompanyA,Guid.NewGuid())],
                Roles=new(false,false,false,true),BoughtForResale=false,DefaultPurchasePurpose=ProductDefaultPurchasePurposeV1.DecideOnOrder},"auth-centers"))
                Assert.Equal(HttpStatusCode.Conflict,invented.StatusCode); // the pending proposal is checked first; a fresh card gives 422 below
            var fresh=await ActiveCardAsync(factory,maker,"purpose-centers");
            using(var centers=await ProposeAsync(maker,fresh,Proposal(Guid.NewGuid(),"1") with {WorkCenters=[new(CompanyA,Guid.NewGuid())],
                Roles=new(false,false,false,true),BoughtForResale=false,DefaultPurchasePurpose=ProductDefaultPurchasePurposeV1.DecideOnOrder},"auth-centers-fresh"))
                Assert.Equal(HttpStatusCode.UnprocessableEntity,centers.StatusCode);
        });

    [SqlServerFact]
    public Task The_bulk_purchase_port_derives_classes_from_the_card_roles_only()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-port");
            await using var scope=factory.Services.CreateAsyncScope();
            await using(var sql=new SqlConnection(factory.DatabaseConnectionString))
            {
                await sql.OpenAsync();await using var command=sql.CreateCommand();
                command.CommandText="UPDATE product.Products SET PurchasableValue=1,PurchasableProvenance=1,SellableValue=0,SellableProvenance=1,ProductionInputValue=1,ProductionInputProvenance=1 WHERE Id=@p";
                command.Parameters.AddWithValue("@p",product);await command.ExecuteNonQueryAsync();
            }
            var accessor=scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();var prior=accessor.HttpContext;
            ProductPurchasePurposeReadV1 read;
            try
            {
                accessor.HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(GoymenClaimTypes.UserId,ActorId.ToString("D")),new Claim(GoymenClaimTypes.CompanyAccess,CompanyA.ToString("D"))],"IsolatedSqlFixture"))};
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
                read=await scope.ServiceProvider.GetRequiredService<IProductPurchasePurposeReadPortV1>().ReadAsync(CompanyA,[product,Guid.NewGuid()]);
            }
            finally{accessor.HttpContext=prior;}
            var item=Assert.Single(read.Products);
            Assert.Equal((ProductPurchasePurposeReadOutcomeV1.Found,(ProductDefaultPurchasePurposeV1?)null),(read.Outcome,item.Purpose));
            Assert.Equal(new[]{ProductPurchaseClassV1.Production},item.AllowedClasses); // purchasable without sellable is not Trade
            Assert.Null(item.DefaultClass); // no approved profile: never a silent default, even with one allowed class
        });

    [SqlServerFact]
    public Task The_three_migrations_refuse_a_lossy_Down_once_purpose_evidence_exists()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-down");
            await GrantAsync(factory,DeciderId,ProductMasterOperation.DecidePurposeProfile);
            using(var proposed=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"1"),"down-propose"))Assert.Equal(HttpStatusCode.Created,proposed.StatusCode);
            await using var sql=new SqlConnection(factory.DatabaseConnectionString);await sql.OpenAsync();
            foreach(var (guard,number) in new[]{
                (Assert.IsType<SqlOperation>(new AddProductPurposeProfiles().DownOperations[0]).Sql,52749),
                (Assert.IsType<SqlOperation>(new AddProductPurposeProfileAuthority().DownOperations[0]).Sql,52796),
                (Assert.IsType<SqlOperation>(new AddProductPurposeProfileTerminals().DownOperations[0]).Sql,52797)})
            {
                await using var command=sql.CreateCommand();command.CommandText=guard;
                Assert.Equal(number,(await Assert.ThrowsAsync<SqlException>(()=>command.ExecuteNonQueryAsync())).Number);
            }
        });

    [SqlServerFact]
    public Task A_card_that_is_bought_and_sold_but_not_marked_for_resale_refuses_a_trade_default()=>
        WithDatabaseAsync(async(factory,_)=>
        {
            using var maker=factory.CreateClientFor("group-bootstrap-admin",CompanyA);
            var product=await ActiveCardAsync(factory,maker,"purpose-not-resale");
            using var refused=await ProposeAsync(maker,product,Proposal(Guid.NewGuid(),"1") with {Roles=new(true,true,true,true),BoughtForResale=false},
                "purpose-not-resale");
            Assert.Equal(HttpStatusCode.UnprocessableEntity,refused.StatusCode);
            Assert.Equal(ProductPurposeProfileCodesV1.PurchasePurposeMismatch,(await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        });

    private static ProposeProductPurposeProfileV1 Proposal(Guid id,string productVersion)=>
        new(id,productVersion,"0",TradeRoles,true,false,ProductDefaultPurchasePurposeV1.Trade,[],"SENTETIK purpose proposal");

    private static async Task<Guid> ActiveCardAsync(SqlServerRelationalApiFactory factory,HttpClient client,string key)
    {
        using var response=await CreateAsync(client,key,"SENTETIK purpose card "+key);Assert.Equal(HttpStatusCode.Created,response.StatusCode);
        var id=(await response.Content.ReadFromJsonAsync<ProductMutationResponse>())!.Card.Product.Id;
        // Isolated fixture only: the card's own activation path is covered elsewhere; here the active state is the precondition.
        await using var sql=new SqlConnection(factory.DatabaseConnectionString);await sql.OpenAsync();await using var command=sql.CreateCommand();
        command.CommandText="UPDATE product.Products SET Lifecycle=1 WHERE Id=@p";command.Parameters.AddWithValue("@p",id);
        Assert.Equal(1,await command.ExecuteNonQueryAsync());
        return id;
    }

    private static async Task GrantAsync(SqlServerRelationalApiFactory factory,Guid user,ProductMasterOperation operation)
    {
        await using var scope=factory.Services.CreateAsyncScope();var identity=scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        identity.Set<ProductMasterAssignment>().Add(new ProductMasterAssignment(Guid.NewGuid(),user,SystemRoleId,operation,ActorId,ActorExternalId,
            Guid.NewGuid(),"Synthetic isolated SQL fixture; not a Sinan or production grant",DateTimeOffset.UtcNow.AddMinutes(-1),null));
        await identity.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> ProposeAsync(HttpClient client,Guid product,ProposeProductPurposeProfileV1 body,string key)
    {
        var request=new HttpRequestMessage(HttpMethod.Post,$"/api/v1/product-purpose-profiles/{product:D}/proposals"){Content=JsonContent.Create(body)};
        request.Headers.Add("Idempotency-Key",key);return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> DecideAsync(HttpClient client,Guid product,Guid proposal,ProductPurposeDecisionKindV1 decision,string key)
    {
        var request=new HttpRequestMessage(HttpMethod.Post,$"/api/v1/product-purpose-profiles/{product:D}/proposals/{proposal:D}/decision")
        {Content=JsonContent.Create(new DecideProductPurposeProfileV1(decision,"SENTETIK purpose decision"))};
        request.Headers.Add("Idempotency-Key",key);return client.SendAsync(request);
    }

    private static async Task<(int,int)> ScalarPairAsync(string connectionString,string sqlText,Guid product)
    {
        await using var sql=new SqlConnection(connectionString);await sql.OpenAsync();await using var command=sql.CreateCommand();
        command.CommandText=sqlText;command.Parameters.AddWithValue("@p",product);
        await using var reader=await command.ExecuteReaderAsync();Assert.True(await reader.ReadAsync());
        return (Convert.ToInt32(reader.GetValue(0)),Convert.ToInt32(reader.GetValue(1)));
    }
}
