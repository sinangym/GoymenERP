using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Identity.UnitTests;

public sealed partial class ErpAuthorizationServiceTests
{
    [Fact]
    public async Task Fresh_batch_reads_one_native_rowset_refreshes_permission_cache_but_preserves_capability_snapshot()
    {
        var actor = Guid.NewGuid(); var company = Guid.NewGuid();
        const string first = ErpPermissions.OrganizationLocationsRead, second = ErpPermissions.OrganizationWorkCentersRead;
        await using var db = CreateDbContext();
        AddAssignment(db, actor, company, first, AccessScopeType.Company, company);
        db.Roles.Local.Single().AddPermission(second); await db.SaveChangesAsync();
        var reads = new BatchSnapshotReads();
        var owner = new ErpAuthorizationService(db, new FakeCurrentUser(actor, company), reads);
        var original = await owner.GetAuthorizationSnapshotAsync(company, [first, second]);
        Assert.Equal(1, reads.Count);
        var batch = Assert.IsType<AuthorityRevalidationBatch>(await owner.RevalidatePermissionScopesAsync([first, second], company));
        Assert.Equal((company, actor.ToString("D")), (batch.CompanyId, batch.ActorId));
        Assert.All(batch.Snapshot.PermissionScopes.Values, scope => Assert.True(scope.IsGranted));
        Assert.Equal(2, reads.Count);
        db.RolePermissions.Remove(await db.RolePermissions.SingleAsync(row => row.PermissionCode == second)); await db.SaveChangesAsync();
        var changed = Assert.IsType<AuthorityRevalidationBatch>(await owner.RevalidatePermissionScopesAsync([first, second], company));
        Assert.Equal(3, reads.Count); Assert.True(changed.Snapshot.PermissionScopes[first].IsGranted);
        Assert.False(changed.Snapshot.PermissionScopes[second].IsGranted);
        Assert.False(await owner.HasPermissionAsync(second, company)); Assert.True(await owner.HasPermissionAsync(first, company));
        Assert.Equal(3, reads.Count);
        var unchangedCapability = await owner.GetAuthorizationSnapshotAsync(company, [first, second]);
        Assert.Equal(original.Revision, unchangedCapability.Revision); Assert.True(unchangedCapability.PermissionScopes[second].IsGranted);
        Assert.Equal(3, reads.Count);
    }

    [Fact]
    public async Task Fresh_batch_is_bound_to_current_actor_membership_and_rejects_unknown_or_duplicate_permissions_without_reads()
    {
        var actor = Guid.NewGuid(); var company = Guid.NewGuid(); var foreign = Guid.NewGuid();
        await using var db = CreateDbContext(); AddAssignment(db, actor, company, ErpPermissions.OrganizationLocationsRead, AccessScopeType.Company, company);
        await db.SaveChangesAsync();
        var user = new BatchUser(actor, company); var reads = new BatchSnapshotReads(); var owner = new ErpAuthorizationService(db, user, reads);
        Assert.Null(await owner.RevalidatePermissionScopesAsync([ErpPermissions.OrganizationLocationsRead], foreign));
        Assert.Null(await owner.RevalidatePermissionScopesAsync(["SENTETIK-unknown"], company));
        Assert.Null(await owner.RevalidatePermissionScopesAsync([ErpPermissions.OrganizationLocationsRead, ErpPermissions.OrganizationLocationsRead], company));
        Assert.Equal(0, reads.Count);
        reads.BeforeRead = () => user.Actor = Guid.NewGuid();
        Assert.Null(await owner.RevalidatePermissionScopesAsync([ErpPermissions.OrganizationLocationsRead], company));
        Assert.Equal(1, reads.Count);
    }

    [Fact]
    public async Task Unsupported_fresh_batch_never_falls_back_to_sequential_permission_reads()
    {
        var legacy = new BatchUnsupportedAuthority();
        Assert.Null(await ((IErpAuthorityRevalidationService)legacy).RevalidatePermissionScopesAsync(
            [ErpPermissions.OrganizationLocationsRead, ErpPermissions.OrganizationWorkCentersRead], Guid.NewGuid()));
        Assert.Equal(0, legacy.Calls);
    }

    private sealed class BatchSnapshotReads : IAuthorizationSnapshotReadObserver
    {
        public int Count; public Action? BeforeRead;
        public void ObserveDatabaseRead() { Count++; BeforeRead?.Invoke(); }
    }
    private sealed class BatchUser(Guid actor, Guid company) : ICurrentUser
    {
        public Guid Actor = actor;
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([company]);
        public bool CanAccessCompany(Guid value) => value == company;
    }
    private sealed class BatchUnsupportedAuthority : IErpAuthorityRevalidationService
    {
        public int Calls;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        { Calls++; return Task.FromResult(PermissionScope.Denied); }
    }
}
