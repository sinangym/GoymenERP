using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkDeadlineReadQueryV1Tests
{
    [Theory]
    [InlineData("grant")][InlineData("scope")][InlineData("extra-permission")]
    public async Task A_later_owner_cannot_release_earlier_deadlines_after_any_native_authority_change(string change)
    {
        var world = new World();
        var later = Later(() =>
        {
            if (change == "grant") world.Granted = false;
            else if (change == "scope") world.Scopes[SettingsLegalDeadlinePermissionsV1.DeadlinesRead] =
                new PermissionScope(true, false, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid> { Guid.NewGuid() }, new HashSet<Guid>());
            else world.Scopes[ErpPermissions.SalesOrdersPriceRead] = PermissionScope.Denied;
        });
        var result = await Query(world, [world.Source(), later]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(1, world.CalendarReads);
        Assert.Equal(1, later.Calls);
        Assert.Equal(2, world.BatchReads);
    }

    [Theory]
    [InlineData("company")][InlineData("access")][InlineData("actor")][InlineData("authentication")]
    [InlineData("correlation")][InlineData("causation")]
    public async Task A_later_owner_cannot_release_earlier_deadlines_after_request_identity_changes(string change)
    {
        var world = new World();
        var later = Later(() =>
        {
            switch (change)
            {
                case "company": world.CompanyContext.Set(OtherCompany); break;
                case "access": world.HasCompanyAccess = false; break;
                case "actor": world.Actor = "SENTETIK-other"; break;
                case "authentication": world.Authenticated = false; break;
                case "correlation": world.Correlation = "SENTETIK-other"; break;
                case "causation": world.Causation = "SENTETIK-other"; break;
            }
        });
        var result = await Query(world, [world.Source(), later]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(1, world.CalendarReads);
    }

    [Theory]
    [InlineData("null")][InlineData("unsupported")][InlineData("foreign-company")]
    [InlineData("foreign-actor")][InlineData("missing-permission")][InlineData("membership")]
    public async Task An_unavailable_or_wrong_native_authority_image_never_calls_the_deadline_owner(string mode)
    {
        var world = new World { BatchUnavailable = mode == "null" };
        world.BatchTransform = image => mode switch
        {
            "foreign-company" => image with { CompanyId = OtherCompany },
            "foreign-actor" => image with { ActorId = "SENTETIK-other" },
            "missing-permission" => image with { Snapshot = new AuthorizationSnapshot("SENTETIK", new HashSet<Guid> { Company },
                new Dictionary<string, PermissionScope>()) },
            "membership" => image with { Snapshot = new AuthorizationSnapshot("SENTETIK", new HashSet<Guid>(), image.Snapshot.PermissionScopes) },
            _ => image,
        };
        IErpAuthorityRevalidationService authority = mode == "unsupported" ? new SingleOnlyAuthority() : world;
        var result = await Query(world, [world.Source()], authority).ListAsync();
        Assert.Equal(mode == "membership" ? WorkDeadlineReadOutcomeV1.Denied : WorkDeadlineReadOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(0, world.CalendarReads);
    }

    [Theory]
    [InlineData("null")][InlineData("foreign-actor")][InlineData("missing-permission")][InlineData("scope-with-same-revision")]
    public async Task A_bad_final_image_withholds_the_already_read_owner_answer(string mode)
    {
        var world = new World();
        var later = Later(() =>
        {
            if (mode == "null") world.BatchUnavailable = true;
            else world.BatchTransform = image => mode switch
            {
                "foreign-actor" => image with { ActorId = "SENTETIK-other" },
                "missing-permission" => image with { Snapshot = new AuthorizationSnapshot(image.Snapshot.Revision,
                    image.Snapshot.AllowedCompanyIds, new Dictionary<string, PermissionScope>()) },
                _ => image with { Snapshot = new AuthorizationSnapshot(image.Snapshot.Revision, image.Snapshot.AllowedCompanyIds,
                    new Dictionary<string, PermissionScope> { [SettingsLegalDeadlinePermissionsV1.DeadlinesRead] = PermissionScope.Denied }) },
            };
        });
        var result = await Query(world, [world.Source(), later]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(1, world.CalendarReads);
        Assert.Equal(2, world.BatchReads);
    }

    [Fact]
    public async Task Initially_denied_owner_is_not_called_or_disclosed_and_cannot_be_added_by_a_later_owner()
    {
        var world = new World();
        world.Scopes[ErpPermissions.FinanceBankAccountApprove] = PermissionScope.Denied;
        var denied = new StubSource("alpha", "alpha.deadline.v1", WorkDeadlineSourceResultV1.Unavailable())
            { ReadPermission = ErpPermissions.FinanceBankAccountApprove };
        var result = await Query(world, [denied, world.Source()]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Found, result.Outcome);
        Assert.Equal("settings", Assert.Single(result.Resource!.Sources).Module);
        Assert.Equal(0, denied.Calls);
        Assert.Equal(2, world.BatchReads);
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task A_final_native_image_must_keep_membership_and_the_exact_captured_request(bool membership)
    {
        var world = new World();
        world.DuringFinalBatch = () =>
        {
            if (membership) world.HasCompanyAccess = false;
            else world.Correlation = "SENTETIK-changed-at-final-native-read";
        };
        var result = await Query(world, [world.Source()]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(1, world.CalendarReads);
    }

    [Fact]
    public async Task Owner_permission_metadata_is_captured_not_replaced_during_a_later_owner_await()
    {
        var world = new World();
        var first = new StubSource("alpha", "alpha.deadline.v1", WorkDeadlineSourceResultV1.Found([], false));
        var result = await Query(world, [first, Later(() => first.ReadPermission = ErpPermissions.FinanceBankAccountApprove)]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
    }

    [Fact]
    public async Task The_native_Settings_owner_declares_only_its_existing_read_permission()
    {
        var world = new World();
        Assert.Equal(SettingsLegalDeadlinePermissionsV1.DeadlinesRead, world.Source().ReadPermission);
        var result = await Query(world, [world.Source()]).ListAsync();
        Assert.Equal(WorkDeadlineReadOutcomeV1.Found, result.Outcome);
        Assert.Equal(2, world.BatchReads);
    }

    private static WorkDeadlineReadQueryV1 Query(World world, IWorkDeadlineSourceV1[] sources,
        IErpAuthorityRevalidationService? authority = null) => new(sources, world.CompanyContext, world, world, authority ?? world);

    private static StubSource Later(Action action) => new("zeta", "zeta.deadline.v1", WorkDeadlineSourceResultV1.Found([], false))
        { DuringRead = action };

    private sealed class SingleOnlyAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Sequential fallback must not be used.");
    }
}
