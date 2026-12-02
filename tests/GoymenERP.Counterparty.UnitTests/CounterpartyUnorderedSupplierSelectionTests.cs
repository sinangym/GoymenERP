using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyUnorderedSupplierSelectionTests
{
    private static readonly Guid Company = Guid.NewGuid();
    [Fact]
    public async Task Native_rows_release_only_current_company_active_supplier_identity_and_versions_without_generic_Cari_read()
    {
        var company = new Context(Company); var authority = new Authority(); var user = new User();
        await using var db = Database(company);
        var supplier = Seed(db, 1, Company, PartyRole.Supplier);
        Seed(db, 2, Company, PartyRole.Customer);
        await db.SaveChangesAsync();
        var otherCompany = Guid.NewGuid();
        company.Set(otherCompany);
        Seed(db, 3, otherCompany, PartyRole.Supplier);
        await db.SaveChangesAsync();
        company.Set(Company);
        db.ChangeTracker.Clear();
        var owner = new CounterpartyUnorderedSupplierSelectionV1(db, company, user, authority);
        var page = await owner.SearchAsync("Synthetic supplier", 25);
        var item = Assert.Single(page.Items); Assert.False(page.SearchWindowFull);
        Assert.Equal((supplier.PartyId, supplier.Id, Company, "1", "1"), (item.PartyId, item.CompanyAccountId, item.CompanyId, item.PartyVersion, item.AccountVersion));
        Assert.Equal(item, await owner.ReadAsync(supplier.PartyId, supplier.Id));
        Assert.Equal(item, Assert.Single((await owner.SearchAsync("CAR-000001", 25)).Items));
        Assert.All(authority.Permissions, permission => Assert.Equal(ErpPermissions.PurchasingGoodsReceiptsRecord, permission));
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(7, typeof(CounterpartyUnorderedSupplierV1).GetProperties().Length);
    }
    [Theory]
    [InlineData(false, true)] [InlineData(true, false)]
    public async Task Permission_denial_or_narrow_scope_prevents_any_database_read(bool granted, bool companyWide)
    {
        var owner = new CounterpartyUnorderedSupplierSelectionV1(null!, new Context(Company), new User(), new Authority { Granted=granted, CompanyWide=companyWide });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => owner.SearchAsync(null, 25));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => owner.ReadAsync(Guid.NewGuid(), Guid.NewGuid()));
    }
    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("permission")] [InlineData("membership")]
    public async Task Latest_authority_change_discards_rows(string change)
    {
        var context = new Context(Company); var user = new User(); var authority = new Authority();
        await using var db = Database(context); Seed(db, 1, Company, PartyRole.Supplier); await db.SaveChangesAsync();
        authority.During = calls => { if(calls != 2) return; if(change=="actor")user.Actor="other";
            else if(change=="company")context.Set(Guid.NewGuid()); else if(change=="membership")user.Member=false; else authority.Granted=false; };
        var owner = new CounterpartyUnorderedSupplierSelectionV1(db, context, user, authority);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => owner.SearchAsync(null, 25));
    }
    [Fact]
    public async Task Bounded_window_and_native_role_deactivation_remain_authoritative()
    {
        var context = new Context(Company); await using var db = Database(context);
        var first=Seed(db,1,Company,PartyRole.Supplier); Seed(db,2,Company,PartyRole.Supplier); await db.SaveChangesAsync();
        var owner=new CounterpartyUnorderedSupplierSelectionV1(db,context,new User(),new Authority());
        var page=await owner.SearchAsync(null,1); Assert.Single(page.Items); Assert.True(page.SearchWindowFull);
        first.SetRoles(PartyRole.Customer); await db.SaveChangesAsync();
        Assert.Null(await owner.ReadAsync(first.PartyId,first.Id));
    }
    [Theory]
    [InlineData(0)] [InlineData(101)]
    public async Task Out_of_range_query_does_not_reach_the_database(int limit)
    {
        var owner=new CounterpartyUnorderedSupplierSelectionV1(null!,new Context(Company),new User(),new Authority());
        await Assert.ThrowsAsync<ArgumentException>(()=>owner.SearchAsync(null,limit));
    }
    [Theory]
    [InlineData(null)] [InlineData("Synthetic supplier")] [InlineData("CAR-000001")]
    public void Native_SQL_Server_projection_translates_without_database_connection(string? query)
    {
        var context=new Context(Company);
        using var database=new CounterpartyDbContext(new DbContextOptionsBuilder<CounterpartyDbContext>()
            .UseSqlServer("Server=not-contacted;Database=translation-only;Integrated Security=True;TrustServerCertificate=True").Options,context);
        var owner=new CounterpartyUnorderedSupplierSelectionV1(database,context,new User(),new Authority());
        var sql=owner.Rows(Company,query).Take(26).ToQueryString();
        Assert.Contains("CompanyId",sql,StringComparison.Ordinal);Assert.Contains("ORDER BY",sql,StringComparison.Ordinal);
        Assert.DoesNotContain("ContactInformationJson",sql,StringComparison.Ordinal);Assert.DoesNotContain("TaxIdentityNumber",sql,StringComparison.Ordinal);
    }
    private static CounterpartyDbContext Database(Context company) => new(new DbContextOptionsBuilder<CounterpartyDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
    private static CompanyPartyAccount Seed(CounterpartyDbContext database,long sequence,Guid company,PartyRole roles)
    {
        var party=new Party(Guid.NewGuid(),PartyCode.FromSequence(sequence),PartyKind.LegalEntity,"Synthetic supplier "+sequence);
        var account=new CompanyPartyAccount(Guid.NewGuid(),company,party.Id,roles);
        database.Parties.Add(party);database.CompanyPartyAccounts.Add(account);return account;
    }
    private sealed class Context(Guid id):ICompanyContext
    { public bool IsResolved=>CompanyId!=Guid.Empty; public Guid CompanyId{get;private set;}=id;public void Set(Guid id)=>CompanyId=id; }
    private sealed class User:ICurrentUser
    { public string Actor="synthetic-nopo"; public bool Member=true;public bool IsAuthenticated=>true;public string? UserId=>Actor;
      public IReadOnlySet<Guid> AllowedCompanyIds=>Member?new HashSet<Guid>{Company}:new HashSet<Guid>();public bool CanAccessCompany(Guid id)=>Member&&id==Company; }
    private sealed class Authority:IErpAuthorityRevalidationService
    {
        public bool Granted=true,CompanyWide=true; public Action<int>? During;public List<string> Permissions=[];
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission,Guid company,CancellationToken cancellationToken=default)
        {Permissions.Add(permission);During?.Invoke(Permissions.Count);return Task.FromResult(Granted?new PermissionScope(true,CompanyWide,
            new HashSet<string>{"synthetic-role"},new HashSet<Guid>(),new HashSet<Guid>(),new HashSet<Guid>()):PermissionScope.Denied);}
    }
}
