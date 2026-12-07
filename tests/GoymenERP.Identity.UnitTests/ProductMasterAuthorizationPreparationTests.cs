using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Identity.UnitTests;

// Explicitly controlled model/projection tests. Not actual SQL/IdP/issuer assignment evidence.
// Production Identity model/DI remains unchanged until the exact runtime admission.
public sealed class ProductMasterAuthorizationPreparationTests
{
    [Fact]
    public async Task MissingVerifiedIssuerDeniesBeforeAnUnregisteredModelCanBeQueried()
    {
        await using var database = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var company = new MutableCompany();
        company.Set(Guid.NewGuid());
        var authority = new SqlProductMasterAuthorizationService(database, new Actor(Guid.NewGuid(), company.CompanyId), company, null);
        Assert.False((await authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read)).IsGranted);
        Assert.False((await authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.DraftCreate)).IsGranted);
        Assert.False((await authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.SetCogsClassification)).IsGranted);
    }

    [Theory]
    [InlineData(ProductMasterOperation.DraftCreate)]
    [InlineData(ProductMasterOperation.SetCogsClassification)]
    public async Task SameScopedAdapterSeesRevocationInsteadOfCachingItsFirstGrant(ProductMasterOperation operation)
    {
        await using var setup = await Fixture.CreateAsync(operation);
        var before = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, ToShared(operation));
        var unchanged = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, ToShared(operation));
        Assert.True(before.IsGranted);
        Assert.Equal(before.AuthorityRevision, unchanged.AuthorityRevision);
        Assert.False((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read)).IsGranted);
        setup.Grant.Revoke(Guid.NewGuid(), "explicit-test-revocation", DateTimeOffset.UtcNow);
        await setup.Seed.SaveChangesAsync();
        var after = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, ToShared(operation));
        Assert.False(after.IsGranted);
    }

    // Sinan 2026-12-06: the product master-data holders are the System Administrator and its backup role. Only those two
    // exact codes on an active system role are accepted; any other code, a case variant or a non-system role is denied.
    [Theory]
    [InlineData(ProductMasterAssignment.RequiredRoleCode, true, true)]
    [InlineData(ProductMasterAssignment.BackupRoleCode, true, true)]
    [InlineData(ProductMasterAssignment.BackupRoleCode, false, false)]
    [InlineData("system_administrator_backup", true, false)]
    [InlineData("GM", true, false)]
    [InlineData("SENTETIK_OTHER_SYSTEM_ROLE", true, false)]
    public async Task Only_the_administrator_and_its_backup_system_roles_hold_the_product_master_grant(string roleCode,
        bool isSystem, bool granted)
    {
        await using var setup = await Fixture.CreateAsync(ProductMasterOperation.SetCogsClassification, roleCode, isSystem);
        Assert.Equal(granted, (await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product,
            GroupSharedMasterOperation.SetCogsClassification)).IsGranted);
        Assert.Equal([ProductMasterAssignment.RequiredRoleCode, ProductMasterAssignment.BackupRoleCode],
            ProductMasterAssignment.AcceptedRoleCodes);
        Assert.Equal(granted, ProductMasterAssignment.IsAcceptedRoleCode(roleCode) && isSystem);
    }

    [Fact]
    public async Task CompanySystemAdministratorWithoutAnExplicitGlobalAssignmentStillDenies()
    {
        await using var setup = await Fixture.CreateAsync();
        var other = new UserAccount(Guid.NewGuid(), "Company-only synthetic actor", null);
        var membership = new RoleAssignment(Guid.NewGuid(), other.Id, setup.SystemRole.Id, setup.Company.CompanyId,
            DateTimeOffset.UtcNow.AddHours(-1), null, null);
        membership.AddScope(AccessScopeType.Company, setup.Company.CompanyId);
        setup.Seed.AddRange(other, membership);
        await setup.Seed.SaveChangesAsync();
        setup.Current.ActorId = other.Id;
        Assert.False((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.DraftCreate)).IsGranted);
        Assert.False((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.SetCogsClassification)).IsGranted);
    }

    [Fact]
    public async Task LosingOriginMembershipDeniesEvenWhileGlobalAssignmentRemainsActive()
    {
        await using var setup = await Fixture.CreateAsync();
        Assert.True((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.DraftCreate)).IsGranted);
        setup.Seed.RemoveRange(await setup.Seed.Set<RoleAssignmentScope>().ToListAsync());
        await setup.Seed.SaveChangesAsync();
        Assert.True(setup.Grant.IsActive);
        Assert.False((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.DraftCreate)).IsGranted);
    }

    // #329 (security): every admitted operation reads only its own grant. Before the explicit mapping, a
    // default arm read any operation beyond Read/DraftCreate as DraftBasicEdit; with Activate admitted, a
    // DraftBasicEdit grant would have approved cards. Each other operation's grant must leave Activate denied.
    [Theory]
    [InlineData(ProductMasterOperation.Read)]
    [InlineData(ProductMasterOperation.DraftCreate)]
    [InlineData(ProductMasterOperation.DraftBasicEdit)]
    public async Task An_activate_check_never_reads_another_operations_grant(ProductMasterOperation granted)
    {
        await using var setup = await Fixture.CreateAsync(granted);
        Assert.True((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, ToShared(granted))).IsGranted);
        Assert.False((await setup.Authority.GetSnapshotAsync(
            GroupSharedMasterKind.Product, GroupSharedMasterOperation.Activate)).IsGranted);
    }

    [Fact]
    public async Task An_activate_grant_opens_activate_and_nothing_else()
    {
        await using var setup = await Fixture.CreateAsync(ProductMasterOperation.Activate);
        var activate = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.Activate);
        Assert.True(activate.IsGranted);
        Assert.Equal(GroupSharedMasterOperation.Activate, activate.Operation);
        foreach (var other in new[]
                 {
                     GroupSharedMasterOperation.Read, GroupSharedMasterOperation.DraftCreate,
                     GroupSharedMasterOperation.DraftBasicEdit,
                 })
        {
            Assert.False((await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, other)).IsGranted);
        }
    }

    // DEC-CAR-003 / PRD-PERM-001 (#99): deactivation and reactivation are each their own grant. No other
    // operation's grant (not even the approval's) opens them, and neither opens the other.
    [Theory]
    [InlineData(ProductMasterOperation.Read)]
    [InlineData(ProductMasterOperation.DraftCreate)]
    [InlineData(ProductMasterOperation.DraftBasicEdit)]
    [InlineData(ProductMasterOperation.Activate)]
    [InlineData(ProductMasterOperation.Deactivate)]
    [InlineData(ProductMasterOperation.Reactivate)]
    [InlineData(ProductMasterOperation.SetCogsClassification)]
    public async Task A_lifecycle_grant_opens_only_its_own_operation(ProductMasterOperation granted)
    {
        await using var setup = await Fixture.CreateAsync(granted);
        foreach (var operation in new[]
                 {
                     GroupSharedMasterOperation.Read, GroupSharedMasterOperation.DraftCreate,
                     GroupSharedMasterOperation.DraftBasicEdit, GroupSharedMasterOperation.Activate,
                     GroupSharedMasterOperation.Deactivate, GroupSharedMasterOperation.Reactivate,
                     GroupSharedMasterOperation.SetCogsClassification,
                 })
        {
            var snapshot = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, operation);
            Assert.Equal(operation == ToShared(granted), snapshot.IsGranted);
            Assert.Equal(operation, snapshot.Operation);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(99)]
    public async Task An_unknown_operation_is_denied_not_mapped(int unknown)
    {
        await using var setup = await Fixture.CreateAsync(ProductMasterOperation.DraftBasicEdit);
        var snapshot = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product, (GroupSharedMasterOperation)unknown);
        Assert.False(snapshot.IsGranted);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("origin")]
    public async Task A_cogs_assignment_is_not_released_after_the_captured_request_identity_moves(string changed)
    {
        await using var setup = await Fixture.CreateAsync(ProductMasterOperation.SetCogsClassification);
        setup.Current.AfterNextAccess = () =>
        {
            if (changed == "actor") setup.Current.ActorId = Guid.NewGuid();
            else setup.Company.Set(Guid.NewGuid());
        };
        var snapshot = await setup.Authority.GetSnapshotAsync(GroupSharedMasterKind.Product,
            GroupSharedMasterOperation.SetCogsClassification);
        Assert.False(snapshot.IsGranted);
        Assert.Equal(Guid.Empty, snapshot.LocalActorId);
        Assert.Equal(Guid.Empty, snapshot.OriginCompanyId);
        Assert.Equal(string.Empty, snapshot.AuthorityRevision);
    }

    private static GroupSharedMasterOperation ToShared(ProductMasterOperation operation) => operation switch
    {
        ProductMasterOperation.Read => GroupSharedMasterOperation.Read,
        ProductMasterOperation.DraftCreate => GroupSharedMasterOperation.DraftCreate,
        ProductMasterOperation.DraftBasicEdit => GroupSharedMasterOperation.DraftBasicEdit,
        ProductMasterOperation.Activate => GroupSharedMasterOperation.Activate,
        ProductMasterOperation.Deactivate => GroupSharedMasterOperation.Deactivate,
        ProductMasterOperation.Reactivate => GroupSharedMasterOperation.Reactivate,
        ProductMasterOperation.SetCogsClassification => GroupSharedMasterOperation.SetCogsClassification,
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    // Adversarial scope drift reaches the service fence; production CompanyContext remains immutable.
    private sealed class MutableCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; private set; }
        public void Set(Guid value) => CompanyId = value;
    }

    private sealed class Actor(Guid actorId, Guid origin) : ICurrentUser
    {
        public Guid ActorId { get; set; } = actorId;
        public Action? AfterNextAccess { get; set; }
        public bool IsAuthenticated => true;
        public string UserId => ActorId.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { origin };
        public bool CanAccessCompany(Guid companyId)
        {
            var allowed = AllowedCompanyIds.Contains(companyId);
            var callback = AfterNextAccess;
            AfterNextAccess = null;
            callback?.Invoke();
            return allowed;
        }
    }

    private sealed class AuthorityModel(DbContextOptions<AuthorityModel> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<UserAccount>().HasKey(x => x.Id);
            model.Entity<ExternalIdentityLink>().HasKey(x => x.Id);
            model.Entity<RoleDefinition>().HasKey(x => x.Id);
            model.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionCode });
            model.Entity<RoleDefinition>().HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId);
            model.Entity<RoleAssignment>().HasKey(x => x.Id);
            model.Entity<RoleAssignmentScope>().HasKey(x => new { x.RoleAssignmentId, x.ScopeType, x.ScopeId });
            model.Entity<RoleAssignment>().HasMany(x => x.Scopes).WithOne()
                .HasForeignKey(x => new { x.CompanyId, x.RoleAssignmentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id });
            model.ConfigureProductMasterAssignment();
        }
    }

    private sealed class Fixture(AuthorityModel seed, IdentityDbContext reader, MutableCompany company,
        Actor current, ProductMasterAssignment grant, RoleDefinition systemRole, SqlProductMasterAuthorizationService authority) : IAsyncDisposable
    {
        public AuthorityModel Seed => seed;
        public MutableCompany Company => company;
        public Actor Current => current;
        public ProductMasterAssignment Grant => grant;
        public RoleDefinition SystemRole => systemRole;
        public SqlProductMasterAuthorizationService Authority => authority;

        public static async Task<Fixture> CreateAsync(ProductMasterOperation granted = ProductMasterOperation.DraftCreate,
            string granteeRoleCode = ProductMasterAssignment.RequiredRoleCode, bool granteeIsSystem = true)
        {
            var name = Guid.NewGuid().ToString();
            var root = new InMemoryDatabaseRoot();
            var seed = new AuthorityModel(new DbContextOptionsBuilder<AuthorityModel>().UseInMemoryDatabase(name, root).Options);
            var company = new MutableCompany();
            company.Set(Guid.NewGuid());
            var user = new UserAccount(Guid.NewGuid(), "Synthetic global actor", null);
            var issuer = new UserAccount(Guid.NewGuid(), "Synthetic decision identity, not Sinan", null);
            var external = new ExternalIdentityLink(Guid.NewGuid(), issuer.Id, "controlled-test-issuer", "controlled-decision-subject");
            var systemRole = new RoleDefinition(Guid.NewGuid(), granteeRoleCode, "Existing grantee role", granteeIsSystem);
            var memberRole = new RoleDefinition(Guid.NewGuid(), "COMPANY_OPERATOR", "Origin membership only", false);
            var membership = new RoleAssignment(Guid.NewGuid(), user.Id, memberRole.Id, company.CompanyId,
                DateTimeOffset.UtcNow.AddHours(-1), null, null);
            membership.AddScope(AccessScopeType.Company, company.CompanyId);
            var grant = new ProductMasterAssignment(Guid.NewGuid(), user.Id, systemRole.Id, granted,
                issuer.Id, external.Id, Guid.NewGuid(), "explicit-controlled-test-decision", DateTimeOffset.UtcNow.AddHours(-1), null);
            seed.AddRange(user, issuer, external, systemRole, memberRole, membership, grant);
            // InMemory does not generate SQL rowversion. The fixture supplies bytes; this is
            // deliberately not evidence that SQL concurrency or issuer bootstrap has passed.
            seed.Entry(grant).Property(x => x.RowVersion).CurrentValue = [1, 0, 0, 0, 0, 0, 0, 0];
            await seed.SaveChangesAsync();
            var reader = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                .UseInMemoryDatabase(name, root).UseModel(seed.Model).Options);
            var current = new Actor(user.Id, company.CompanyId);
            return new(seed, reader, company, current, grant, systemRole,
                new(reader, current, company, new(issuer.Id, external.Id)));
        }

        public async ValueTask DisposeAsync() { await reader.DisposeAsync(); await seed.DisposeAsync(); }
    }
}
