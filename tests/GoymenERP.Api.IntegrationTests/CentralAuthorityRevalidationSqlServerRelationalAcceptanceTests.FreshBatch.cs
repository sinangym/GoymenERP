using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CentralAuthorityRevalidationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fresh_permission_batch_uses_one_native_SQL_image_updates_cache_and_keeps_Work_delegation_and_company_fences()
    {
        var actor = Guid.NewGuid(); var company = TestCompanyIds.CompanyA;
        const string second = ErpPermissions.OrganizationWorkCentersRead;
        var reads = new FreshBatchReadCounter();
        await using var factory = new SqlServerRelationalApiFactory(Environment.GetEnvironmentVariable(
            SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!, services =>
        {
            services.RemoveAll<ICurrentUser>(); services.AddSingleton<ICurrentUser>(new FixedCurrentUser(actor, company));
            services.RemoveAll<IAuthorizationSnapshotReadObserver>(); services.AddSingleton<IAuthorizationSnapshotReadObserver>(reads);
        });
        using var client = factory.CreateClient(); using var health = await client.GetAsync("/health/live"); health.EnsureSuccessStatusCode();
        await GrantAsync(factory, actor, company);
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var role = await db.Roles.Include(row => row.Permissions).SingleAsync(row => row.Code.StartsWith("REVALIDATION-") &&
                db.RoleAssignments.Any(assignment => assignment.UserId == actor && assignment.RoleId == row.Id));
            role.AddPermission(second); await db.SaveChangesAsync();
        }
        await using var request = factory.Services.CreateAsyncScope();
        var cached = request.ServiceProvider.GetRequiredService<IErpAuthorizationService>();
        var fresh = request.ServiceProvider.GetRequiredService<IErpAuthorityRevalidationService>();
        var oldCapabilities = await cached.GetAuthorizationSnapshotAsync(company, [Permission, second]);
        var before = reads.Count;
        var batch = Assert.IsType<AuthorityRevalidationBatch>(await fresh.RevalidatePermissionScopesAsync([Permission, second], company));
        Assert.Equal(before + 1, reads.Count); Assert.Equal((company, actor.ToString("D")), (batch.CompanyId, batch.ActorId));
        Assert.All(batch.Snapshot.PermissionScopes.Values, value => Assert.True(value.IsGranted));
        await using (var revoke = factory.Services.CreateAsyncScope())
        {
            var db = revoke.ServiceProvider.GetRequiredService<IdentityDbContext>();
            db.RolePermissions.Remove(await db.RolePermissions.SingleAsync(row => row.PermissionCode == second &&
                db.RoleAssignments.Any(assignment => assignment.UserId == actor && assignment.RoleId == row.RoleId)));
            await db.SaveChangesAsync();
        }
        var changed = Assert.IsType<AuthorityRevalidationBatch>(await fresh.RevalidatePermissionScopesAsync([Permission, second], company));
        Assert.Equal(before + 2, reads.Count); Assert.True(changed.Snapshot.PermissionScopes[Permission].IsGranted);
        Assert.False(changed.Snapshot.PermissionScopes[second].IsGranted); Assert.False(await cached.HasPermissionAsync(second, company));
        Assert.Equal(oldCapabilities.Revision, (await cached.GetAuthorizationSnapshotAsync(company, [Permission, second])).Revision);
        Assert.Equal(before + 2, reads.Count);
        var delegationChecks = 0;
        using (request.ServiceProvider.GetRequiredService<WorkDecisionExecutionFenceV1>().Enter(_ =>
            { delegationChecks++; return Task.FromResult(false); }))
        {
            var refused = Assert.IsType<AuthorityRevalidationBatch>(await fresh.RevalidatePermissionScopesAsync([Permission, second], company));
            Assert.True(refused.IsDenied); Assert.Empty(refused.Snapshot.PermissionScopes);
        }
        Assert.Equal(1, delegationChecks);
        Assert.Equal(before + 2, reads.Count); // A refused Work guard must not query a permission image.
        // A real owner read during delegation verification can revoke the grant. The final
        // native batch must run AFTER that callback, not return an earlier coherent-but-stale pair.
        using (request.ServiceProvider.GetRequiredService<WorkDecisionExecutionFenceV1>().Enter(async _ =>
            { await RevokeAsync(factory, actor); return true; }))
        {
            var afterOwner = Assert.IsType<AuthorityRevalidationBatch>(await fresh.RevalidatePermissionScopesAsync([Permission, second], company));
            Assert.False(afterOwner.IsDenied);
            Assert.All(afterOwner.Snapshot.PermissionScopes.Values, value => Assert.False(value.IsGranted));
        }
        Assert.Equal(before + 3, reads.Count);
        Assert.Null(await fresh.RevalidatePermissionScopesAsync([Permission, second], TestCompanyIds.CompanyB));
    }
    private sealed class FreshBatchReadCounter : IAuthorizationSnapshotReadObserver
    {
        public int Count;
        public void ObserveDatabaseRead() => Count++;
    }
}
