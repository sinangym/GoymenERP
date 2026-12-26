using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Seeding;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GoymenERP.Identity.UnitTests;

/// <summary>
/// The Accounting names, including the journal-reversal proposal and approval pair, are REGISTERED,
/// not granted: the platform knows them, nothing hands them out, an actor without an explicit assignment is denied,
/// a site-scoped assignment is denied (a period is company-wide), and only an explicitly, company-wide assigned
/// synthetic actor is granted. The production grant is a human gate. Same shape as the Inventory registration.
/// </summary>
public sealed class AccountingPermissionRegistrationTests
{
    private const string SeedPath = "src/backend/GoymenERP.Api/Seed/identity-seed.json";

    public static TheoryData<string> Permissions => new()
    {
        ErpPermissions.AccountingPeriodsRead,
        ErpPermissions.AccountingPeriodsPropose,
        ErpPermissions.AccountingPeriodsApprove,
        ErpPermissions.AccountingPeriodsClose,
        ErpPermissions.AccountingPeriodsReopen,
        ErpPermissions.AccountingJournalsRead,
        ErpPermissions.AccountingPostingQueuesRead,
        ErpPermissions.AccountingNormalJournalDraftCreate,
        ErpPermissions.AccountingNormalJournalDraftApprove,
        ErpPermissions.AccountingJournalReversePropose,
        ErpPermissions.AccountingJournalReverseApprove,
        ErpPermissions.AccountingJournalGmApprove,
        ErpPermissions.AccountingAccountPlanRead,
        ErpPermissions.AccountingSubledgerReconciliationRead,
        ErpPermissions.AccountingSubledgerReconciliationManage,
        ErpPermissions.AccountingSubledgerReconciliationApprove,
    };

    [Fact]
    public void The_names_are_spelled_as_the_slice_spells_them()
    {
        Assert.Equal("accounting.periods.read", ErpPermissions.AccountingPeriodsRead);
        Assert.Equal("accounting.periods.propose", ErpPermissions.AccountingPeriodsPropose);
        Assert.Equal("accounting.periods.approve", ErpPermissions.AccountingPeriodsApprove);
        Assert.Equal("accounting.periods.close", ErpPermissions.AccountingPeriodsClose);
        Assert.Equal("accounting.periods.reopen", ErpPermissions.AccountingPeriodsReopen);
        Assert.Equal("accounting.journals.read", ErpPermissions.AccountingJournalsRead);
        Assert.Equal("accounting.posting-queues.read", ErpPermissions.AccountingPostingQueuesRead);
        Assert.Equal("accounting.normal-journal.draft.create", ErpPermissions.AccountingNormalJournalDraftCreate);
        Assert.Equal("accounting.normal-journal.draft.approve", ErpPermissions.AccountingNormalJournalDraftApprove);
        Assert.Equal("accounting.journal.reverse.propose", ErpPermissions.AccountingJournalReversePropose);
        Assert.Equal("accounting.journal.reverse.approve", ErpPermissions.AccountingJournalReverseApprove);
        Assert.Equal("accounting.journal.gm-approve", ErpPermissions.AccountingJournalGmApprove);
        Assert.Equal("accounting.account-plan.read", ErpPermissions.AccountingAccountPlanRead);
        Assert.Equal("accounting.subledger-reconciliation.read", ErpPermissions.AccountingSubledgerReconciliationRead);
        Assert.Equal("accounting.subledger-reconciliation.manage", ErpPermissions.AccountingSubledgerReconciliationManage);
        Assert.Equal("accounting.subledger-reconciliation.approve", ErpPermissions.AccountingSubledgerReconciliationApprove);
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public void The_name_is_registered_once_company_wide_and_not_critical(string permission)
    {
        Assert.True(ErpPermissions.IsKnown(permission));
        Assert.Single(ErpPermissions.All, name => name == permission);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(permission));
        Assert.False(ErpPermissions.IsCritical(permission));
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public void No_seeded_role_carries_it_in_the_shipped_seed(string permission)
    {
        var seedText = File.ReadAllText(Path.Combine(FindRepositoryRoot(), SeedPath));
        var seed = JsonDocument.Parse(seedText).RootElement.GetProperty("IdentitySeed");
        Assert.DoesNotContain(permission, seedText);
        // Sanity: the seed really carries other permissions, so the absence is not an empty file.
        Assert.Contains(
            ErpPermissions.OrganizationLocationsRead,
            seed.GetProperty("Roles").EnumerateArray()
                .SelectMany(role => role.GetProperty("Permissions").EnumerateArray())
                .Select(value => value.GetString()));
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public async Task The_seeder_hands_it_to_nobody_and_an_explicit_company_wide_assignment_grants_it(string permission)
    {
        await using var dbContext = CreateDbContext();
        await new IdentityDataSeeder(dbContext, Options.Create(LoadShippedSeed())).SeedAsync(CancellationToken.None);

        var roles = await dbContext.Roles.Include(role => role.Permissions).ToListAsync();
        var assignments = await dbContext.RoleAssignments.Include(x => x.Scopes).ToListAsync();
        Assert.NotEmpty(roles);
        Assert.NotEmpty(assignments);
        Assert.DoesNotContain(roles, role => role.Permissions.Any(x => x.PermissionCode == permission));
        foreach (var assignment in assignments)
        {
            Assert.False(await Service(dbContext, assignment.UserId, assignment.CompanyId)
                .HasPermissionAsync(permission, assignment.CompanyId));
        }

        // Positive control in the same database: an explicit company-wide assignment is granted.
        var actor = Guid.NewGuid();
        var company = Guid.NewGuid();
        Grant(dbContext, actor, company, permission, AccessScopeType.Company, company);
        await dbContext.SaveChangesAsync();
        var scope = await Service(dbContext, actor, company).GetPermissionScopeAsync(permission, company);
        Assert.True(scope.IsGranted);
        Assert.True(scope.IsCompanyWide);
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public async Task A_site_scoped_assignment_does_not_grant_it(string permission)
    {
        var actor = Guid.NewGuid();
        var company = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        Grant(dbContext, actor, company, permission, AccessScopeType.Site, Guid.NewGuid());
        await dbContext.SaveChangesAsync();

        Assert.Equal(PermissionScope.Denied,
            await Service(dbContext, actor, company).GetPermissionScopeAsync(permission, company));
    }

    private static IdentitySeedOptions LoadShippedSeed()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRepositoryRoot(), SeedPath)));
        var section = document.RootElement.GetProperty(IdentitySeedOptions.SectionName).GetRawText();
        var seed = JsonSerializer.Deserialize<IdentitySeedOptions>(
            section, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(seed);
        return seed;
    }

    private static ErpAuthorizationService Service(IdentityDbContext dbContext, Guid actor, params Guid[] companies) =>
        new(dbContext, new RegistrationTestUser(actor, companies));

    private static void Grant(IdentityDbContext dbContext, Guid actor, Guid company, string permission,
        AccessScopeType scopeType, Guid scopeId)
    {
        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"ROLE-{roleId:N}", "Registration test role", true);
        role.AddPermission(permission);
        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company,
            DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(scopeType, scopeId);
        dbContext.Users.Add(new UserAccount(actor, "Registration test actor", null));
        dbContext.Roles.Add(role);
        dbContext.RoleAssignments.Add(assignment);
    }

    private static IdentityDbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase($"accounting-perm-registration-{Guid.NewGuid():N}").Options);

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SeedPath)))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("GöymenERP repository kökü bulunamadı.");
    }

    private sealed class RegistrationTestUser(Guid userId, params Guid[] companyIds) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = companyIds.ToHashSet();
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
