using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure;
using GoymenERP.Modules.Identity.Infrastructure.Bootstrap;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Identity.UnitTests;

/// <summary>
/// Setup file role catalogue (Sinan 2026-12-06, Issue #1189 7464560189) without SQL: every refusal path of the role set,
/// the system flag (System Administrator and its backup only) and the idempotent comparison on a controlled in-memory
/// model. SENTETIK roles only; the real-SQL evidence is PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests.
/// </summary>
public sealed class IdentityInitialReferenceRolesTests
{
    private const string AdminCode = "SENTETIK-SYS";

    private static readonly IdentityInitialRoleV1 Admin = new(Guid.Parse("5e000000-0000-4000-8000-0000000000aa"), AdminCode,
        "SENTETIK Sistem Yöneticisi", [ErpPermissions.IdentityRolesManage, ErpPermissions.OrganizationSitesRead]);

    private static readonly IdentityInitialRoleV1 Sales = new(Guid.Parse("5e000000-0000-4000-8000-0000000000b1"), "SENTETIK-SAT",
        "SENTETIK Satış", [ErpPermissions.OrganizationSitesRead, ErpPermissions.OrganizationContextRead]);

    private static readonly IdentityInitialRoleV1 Backup = new(Guid.Parse("5e000000-0000-4000-8000-0000000000b2"),
        ProductMasterAssignment.BackupRoleCode, "SENTETIK Sistem Yöneticisi Yedeği",
        [ErpPermissions.IdentityAccessApprove, ErpPermissions.OrganizationSitesRead]);

    [Fact]
    public void Only_the_administrator_and_its_backup_are_system_roles_and_critical_permissions_are_allowed_in_catalogue_roles()
    {
        var validated = IdentityInitialReferenceV1.ValidateInitialRoles(Services(), Admin, [Sales, Backup]);
        Assert.Equal([AdminCode, "SENTETIK-SAT", ProductMasterAssignment.BackupRoleCode], validated.Select(role => role.Code));
        Assert.Equal([true, false, true], validated.Select(role => role.IsSystem));
        Assert.Equal([ErpPermissions.OrganizationContextRead, ErpPermissions.OrganizationSitesRead], validated[1].Permissions);
        Assert.True(ErpPermissions.IsCritical(ErpPermissions.IdentityAccessApprove));
    }

    [Fact]
    public void Every_invalid_role_set_is_refused_before_any_database_read()
    {
        var services = Services();
        var cases = new (string Name, IdentityInitialRoleV1[] Roles)[]
        {
            ("same-id-as-admin", [Sales with { Id = Admin.Id }]),
            ("same-id-twice", [Sales, Backup with { Id = Sales.Id }]),
            ("same-code-as-admin-other-case", [Sales with { Code = AdminCode.ToLowerInvariant() }]),
            ("same-code-twice", [Sales, Backup with { Code = " SENTETIK-SAT " }]),
            ("empty-id", [Sales with { Id = Guid.Empty }]),
            ("blank-code", [Sales with { Code = " " }]),
            ("long-code", [Sales with { Code = new string('C', 65) }]),
            ("blank-name", [Sales with { Name = "" }]),
            ("long-name", [Sales with { Name = new string('N', 201) }]),
            ("no-permission", [Sales with { Permissions = [] }]),
            ("blank-permission", [Sales with { Permissions = [" "] }]),
            ("duplicate-permission", [Sales with { Permissions = [ErpPermissions.OrganizationSitesRead, ErpPermissions.OrganizationSitesRead] }]),
            ("unknown-permission", [Sales with { Permissions = ["sentetik.unknown.permission"] }]),
            ("first-admin", [Sales with { Permissions = [ErpPermissions.IdentityCompanyFirstAdminAssign] }]),
            ("companies-open", [Sales with { Permissions = [ErpPermissions.OrganizationCompaniesOpen] }]),
            ("administrator-code", [Sales with { Code = ProductMasterAssignment.RequiredRoleCode }]),
            ("backup-code-other-case", [Backup with { Code = ProductMasterAssignment.BackupRoleCode.ToLowerInvariant() }]),
        };
        foreach (var (name, roles) in cases)
        {
            var refusal = Record.Exception(() => IdentityInitialReferenceV1.ValidateInitialRoles(services, Admin, roles));
            Assert.True(refusal is IdentityInitialReferenceException, $"{name}: {refusal?.GetType().Name ?? "accepted"}");
        }

        Assert.Throws<IdentityInitialReferenceException>(() => IdentityInitialReferenceV1.ValidateInitialRoles(Services(adminCode: null), Admin, []));
        Assert.Throws<IdentityInitialReferenceException>(() => IdentityInitialReferenceV1.ValidateInitialRoles(services,
            Admin with { Permissions = [ErpPermissions.OrganizationSitesRead] }, [Sales]));
    }

    [Fact]
    public async Task A_fresh_model_receives_every_role_once_and_the_same_file_again_changes_nothing()
    {
        var services = Services(database: Guid.NewGuid().ToString("N"));
        var check = await services.CheckInitialRolesAsync(Admin, [Sales, Backup]);
        Assert.All(check, result => Assert.Equal(IdentityInitialRoleOutcomeV1.Created, result.Outcome));
        Assert.Equal(0, await CountAsync(services));

        var first = await services.LoadInitialRolesAsync(Admin, [Sales, Backup]);
        Assert.Equal([AdminCode, "SENTETIK-SAT", ProductMasterAssignment.BackupRoleCode], first.Select(result => result.Code));
        Assert.All(first, result => Assert.Equal(IdentityInitialRoleOutcomeV1.Created, result.Outcome));
        var again = await services.LoadInitialRolesAsync(Admin, [Sales, Backup]);
        Assert.All(again, result => Assert.Equal(IdentityInitialRoleOutcomeV1.AlreadyPresent, result.Outcome));
        Assert.Equal(3, await CountAsync(services));
        await using var scope = services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Roles.AsNoTracking()
            .Include(role => role.Permissions).ToDictionaryAsync(role => role.Code);
        Assert.False(stored["SENTETIK-SAT"].IsSystem);
        Assert.True(stored[ProductMasterAssignment.BackupRoleCode].IsSystem);
        Assert.True(stored[AdminCode].IsSystem);
        Assert.Equal(2, stored["SENTETIK-SAT"].Permissions.Count);
    }

    [Fact]
    public async Task A_differing_or_unnamed_stored_role_refuses_the_whole_load_and_writes_nothing()
    {
        var services = Services(database: Guid.NewGuid().ToString("N"));
        await services.LoadInitialRolesAsync(Admin, [Sales]);
        var cases = new (string Name, IdentityInitialRoleV1 Admin, IdentityInitialRoleV1[] Roles)[]
        {
            ("renamed", Admin, [Sales with { Name = "SENTETIK Değişmiş" }, Backup]),
            ("other-permissions", Admin, [Sales with { Permissions = [ErpPermissions.OrganizationSitesRead] }, Backup]),
            ("recoded", Admin, [Sales with { Code = "SENTETIK-SAT2" }, Backup]),
            ("stored-role-not-in-file", Admin, [Backup]),
            ("admin-differs", Admin with { Name = "SENTETIK Başka" }, [Sales, Backup]),
        };
        foreach (var (name, admin, roles) in cases)
        {
            var refusal = await Record.ExceptionAsync(() => services.LoadInitialRolesAsync(admin, roles));
            Assert.True(refusal is IdentityInitialReferenceException, $"{name}: {refusal?.GetType().Name ?? "accepted"}");
            Assert.True(await CountAsync(services) == 2, name);
        }

        // The S5 administrator-only call keeps its meaning: another stored role refuses it.
        await Assert.ThrowsAsync<IdentityInitialReferenceException>(() => services.LoadSystemAdministratorRoleAsync(Admin));

        // Uygulama ayrıntısı (geri alınabilir): a later file repeating the same roles adds only the missing ones.
        var extended = await services.LoadInitialRolesAsync(Admin, [Sales, Backup]);
        Assert.Equal([IdentityInitialRoleOutcomeV1.AlreadyPresent, IdentityInitialRoleOutcomeV1.AlreadyPresent,
            IdentityInitialRoleOutcomeV1.Created], extended.Select(result => result.Outcome));
    }

    private static async Task<int> CountAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Roles.CountAsync();
    }

    private static ServiceProvider Services(string? adminCode = AdminCode, string? database = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new IdentityBootstrapOptions { AdminRoleCode = adminCode }));
        var name = database ?? Guid.NewGuid().ToString("N");
        services.AddDbContext<IdentityDbContext>(options => options.UseInMemoryDatabase($"identity-initial-roles-{name}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        return services.BuildServiceProvider();
    }
}
