using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Identity.UnitTests;

/// <summary>SENTETIK database only: template identifiers are not real role definitions, assignments or acceptance.</summary>
public sealed class WorkDelegationPermissionHolderTests
{
    private static readonly Guid Company = Guid.Parse("d3120000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 11, 26, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task General_manager_identity_is_found_even_when_another_role_holds_the_requested_permission()
    {
        await using var db = Database();
        var actor = Guid.NewGuid();
        Grant(db, actor, ErpPersonaRoleCodes.GeneralManager, ErpPermissions.OrganizationContextRead, AccessScopeType.Company, Company);
        Grant(db, actor, "SENTETIK_ORDER_ROLE", ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company);
        await db.SaveChangesAsync();
        var answer = await Port(db).ListAsync(new(Company, ErpPermissions.SalesOrdersApprove));
        Assert.Equal(UserDirectoryOutcomeV1.Found, answer.Outcome);
        var holder = Assert.Single(answer.Holders);
        Assert.True(holder.IsGeneralManager);
        Assert.Null(holder.ModuleManagerScope);
    }

    [Fact]
    public async Task The_stored_system_administrator_role_code_marks_the_holder_so_ROL_D4_can_refuse_a_SYS_recipient()
    {
        // The setup file and the product master assignment store SYSTEM_ADMINISTRATOR; the old "SYS" template id never matched.
        Assert.Equal(ProductMasterAssignment.RequiredRoleCode, ErpPersonaRoleCodes.SystemAdministrator);
        await using var db = Database();
        var person = Guid.NewGuid();
        Grant(db, person, "SYSTEM_ADMINISTRATOR", ErpPermissions.IdentityAccessApprove, AccessScopeType.Company, Company);
        Grant(db, person, ErpPersonaRoleCodes.SalesManager, ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company);
        await db.SaveChangesAsync();
        var holder = Assert.Single((await Port(db).ListAsync(new(Company, ErpPermissions.SalesOrdersApprove))).Holders);
        Assert.True(holder.IsSystemAdministrator);
        Assert.NotNull(holder.ModuleManagerScope);
    }

    [Fact]
    public async Task System_only_permission_never_becomes_a_module_manager_scope_and_revocation_is_measured_again()
    {
        await using var db = Database();
        var system = Guid.NewGuid(); var manager = Guid.NewGuid();
        Grant(db, system, ErpPersonaRoleCodes.SystemAdministrator, ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company);
        var expires = At.AddHours(1);
        Grant(db, manager, ErpPersonaRoleCodes.SalesManager, ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company, expires);
        await db.SaveChangesAsync();
        var clock = new Clock(); var port = Port(db, clock);
        var answer = await port.ListAsync(new(Company, ErpPermissions.SalesOrdersApprove));
        Assert.Equal(UserDirectoryOutcomeV1.Found, answer.Outcome);
        Assert.Null(answer.Holders.Single(holder => holder.UserId == system).ModuleManagerScope);
        Assert.True(answer.Holders.Single(holder => holder.UserId == manager).ModuleManagerScope!.IsCompanyWide);
        clock.Now = expires;
        Assert.DoesNotContain((await port.ListAsync(new(Company, ErpPermissions.SalesOrdersApprove))).Holders, holder => holder.UserId == manager);
    }

    [Fact]
    public async Task A_broader_system_grant_is_kept_separate_from_the_managers_actual_site_scope()
    {
        await using var db = Database();
        var person = Guid.NewGuid(); var site = Guid.NewGuid();
        Grant(db, person, ErpPersonaRoleCodes.SystemAdministrator, ErpPermissions.IdentityAccessApprove, AccessScopeType.Company, Company);
        Grant(db, person, ErpPersonaRoleCodes.OperationsManager, ErpPermissions.IdentityAccessApprove, AccessScopeType.Site, site);
        await db.SaveChangesAsync();
        var answer = await Port(db).ListAsync(new(Company, ErpPermissions.IdentityAccessApprove));
        Assert.Equal(UserDirectoryOutcomeV1.Found, answer.Outcome);
        var holder = Assert.Single(answer.Holders);
        Assert.True(holder.IsCompanyWide);
        Assert.False(holder.ModuleManagerScope!.IsCompanyWide);
        Assert.Equal(new[] { site }, holder.ModuleManagerScope.SiteIds);
        Assert.Equal(UserDirectoryOutcomeV1.Denied, (await Port(db).ListAsync(new(Guid.NewGuid(), ErpPermissions.IdentityAccessApprove))).Outcome);
    }

    [Theory]
    [InlineData("active", true)]
    [InlineData("site-scope", true)]
    [InlineData("no-permission", true)]
    [InlineData("other-company", false)]
    [InlineData("expired", false)]
    [InlineData("future", false)]
    [InlineData("revoked", false)]
    [InlineData("inactive-role", false)]
    [InlineData("no-scope", false)]
    [InlineData("ordinary-manager", false)]
    public async Task System_persona_membership_is_measured_in_the_requested_company_independently_of_the_approval_grant(string state, bool expected)
    {
        await using var db = Database();
        var actor = Guid.NewGuid();
        Grant(db, actor, ErpPersonaRoleCodes.SalesManager, ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company);
        if (state != "ordinary-manager")
        {
            var role = new RoleDefinition(Guid.NewGuid(), ErpPersonaRoleCodes.SystemAdministrator, "SENTETIK system persona", false);
            // The role need not supply the approval permission to make its actual membership relevant to ROL-D4.
            if (state != "no-permission") role.AddPermission(ErpPermissions.OrganizationContextRead);
            var companyId = state == "other-company" ? Guid.NewGuid() : Company;
            var from = state == "future" ? At.AddMinutes(1) : At.AddDays(-1);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, role.Id, companyId, from,
                state == "expired" ? At : null, null);
            if (state != "no-scope") assignment.AddScope(state == "site-scope" ? AccessScopeType.Site : AccessScopeType.Company,
                state == "site-scope" ? Guid.NewGuid() : companyId);
            if (state == "revoked") assignment.Revoke(actor, At.AddMinutes(-1));
            db.Roles.Add(role); db.RoleAssignments.Add(assignment);
            if (state == "inactive-role") db.Entry(role).Property(item => item.IsActive).CurrentValue = false;
        }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var answer = await Port(db).ListAsync(new(Company, ErpPermissions.SalesOrdersApprove));
        Assert.Equal(UserDirectoryOutcomeV1.Found, answer.Outcome);
        var holder = Assert.Single(answer.Holders);
        Assert.True(holder.ModuleManagerScope!.IsCompanyWide);
        Assert.Equal(expected, holder.IsSystemAdministrator);
    }

    [Fact]
    public async Task System_persona_expiry_is_remeasured_while_the_existing_manager_permission_remains_active()
    {
        await using var db = Database();
        var actor = Guid.NewGuid(); var expires = At.AddMinutes(1);
        Grant(db, actor, ErpPersonaRoleCodes.SalesManager, ErpPermissions.SalesOrdersApprove, AccessScopeType.Company, Company);
        Grant(db, actor, ErpPersonaRoleCodes.SystemAdministrator, ErpPermissions.OrganizationContextRead, AccessScopeType.Company, Company, expires);
        await db.SaveChangesAsync();
        var clock = new Clock(); var port = Port(db, clock);
        Assert.True(Assert.Single((await port.ListAsync(new(Company, ErpPermissions.SalesOrdersApprove))).Holders).IsSystemAdministrator);
        clock.Now = expires;
        var holder = Assert.Single((await port.ListAsync(new(Company, ErpPermissions.SalesOrdersApprove))).Holders);
        Assert.False(holder.IsSystemAdministrator);
        Assert.True(holder.ModuleManagerScope!.IsCompanyWide);
    }

    private static IdentityDbContext Database() => new(new DbContextOptionsBuilder<IdentityDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
    private static PermissionHolderListPortV1 Port(IdentityDbContext db, TimeProvider? clock = null)
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(db, company, clock ?? new Clock());
    }
    private static void Grant(IdentityDbContext db, Guid actor, string code, string permission,
        AccessScopeType scopeType, Guid scopeId, DateTimeOffset? until = null)
    {
        if (!db.Users.Local.Any(user => user.Id == actor)) db.Users.Add(new UserAccount(actor, "SENTETIK", null));
        var role = new RoleDefinition(Guid.NewGuid(), code, "SENTETIK role", false); role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor, role.Id, Company, At.AddMinutes(-1), until, null);
        assignment.AddScope(scopeType, scopeId);
        db.Roles.Add(role); db.RoleAssignments.Add(assignment);
    }
    private sealed class Clock : TimeProvider { public DateTimeOffset Now { get; set; } = At; public override DateTimeOffset GetUtcNow() => Now; }
}
