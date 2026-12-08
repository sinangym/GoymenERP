using System.Data;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Infrastructure.Bootstrap;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Modules.Identity.Infrastructure;

/// <summary>An approved role of the initial reference file: the System Administrator (ROL-D6) or a catalogue role.</summary>
public sealed record IdentityInitialRoleV1(Guid Id, string Code, string Name, IReadOnlyList<string> Permissions);

/// <summary>What the load found for one role.</summary>
public enum IdentityInitialRoleOutcomeV1
{
    Created,
    AlreadyPresent,
}

/// <summary>One role of a checked or loaded initial role set, in file order (System Administrator first).</summary>
public sealed record IdentityInitialRoleResultV1(string Code, IdentityInitialRoleOutcomeV1 Outcome);

/// <summary>A refusal of the initial role load; nothing was written.</summary>
public sealed class IdentityInitialReferenceException(string message) : InvalidOperationException(message);

/// <summary>
/// S5 (Sinan 2026-12-02, Issue #1189 7349142492) and the setup file role catalogue (Sinan 2026-12-06, Issue #1189
/// 7464560189): writes the approved System Administrator role definition and, when the file carries them, the approved
/// catalogue roles into a fresh database through the Identity owner, so the founder bootstrap's precondition (an active
/// role named by <c>Identity:AdminRoleCode</c> with a Critical permission) holds and the approved roles exist before any
/// assignment. The role definitions are the approved human input; this load never assigns a role to anyone (the founder
/// bootstrap and later approvals do). Every permission must be a catalogued one, the first-administrator selection
/// permission never enters a role package (KIM-D56) and company opening never enters a catalogue role (ROL-D39; the
/// role draft marks it "no role"). Critical permissions are allowed in catalogue roles: the approved file is the human
/// decision (Sinan 2026-12-06, Issue #1189 7464636117).
/// <para>
/// One Serializable transaction compares the whole stored role table with the file. A stored role the file does not name,
/// or a stored role that differs from the file (code, name, system flag, active state, exact permission set), refuses the
/// whole load without a write. Otherwise the roles the file names but the database lacks are created and the identical
/// ones are reported as already present, so the same file again changes nothing. Uygulama ayrıntısı (geri alınabilir):
/// a database that already holds exactly the System Administrator of an earlier file without catalogue roles receives the
/// missing catalogue roles from a later file that repeats the same System Administrator; nothing stored is changed.
/// </para>
/// <para>
/// <see cref="RoleDefinition.IsSystem"/>: the System Administrator and its backup role
/// (<see cref="ProductMasterAssignment.BackupRoleCode"/>, ROL-D34/ROL-D43) are system roles because the global Product
/// master authority accepts only active system roles with those exact codes (Sinan 2026-12-06: the product master-data
/// holders are the System Administrator and its backup). Every other catalogue role is stored with
/// <c>IsSystem = false</c>. In Identity the flag gates nothing in the assignment (<c>/access/assignments</c>), grant
/// request or managed-user flows (they read the role id, its permissions and the configured admin code), so either value
/// keeps the catalogue roles assignable; <c>false</c> keeps them out of the Product master authority even if a code ever
/// collided, and the access screens show them as ordinary business roles. Uygulama ayrıntısı (geri alınabilir).
/// </para>
/// </summary>
public static class IdentityInitialReferenceV1
{
    private const int MaximumCodeLength = 64;
    private const int MaximumNameLength = 200;

    /// <summary>The S5 System Administrator-only load (a file without catalogue roles).</summary>
    public static async Task<IdentityInitialRoleOutcomeV1> LoadSystemAdministratorRoleAsync(this IServiceProvider services,
        IdentityInitialRoleV1 role, CancellationToken cancellationToken = default) =>
        (await services.LoadInitialRolesAsync(role, [], cancellationToken))[0].Outcome;

    /// <summary>Validates, compares with the stored roles and creates the missing ones in one Serializable transaction.</summary>
    public static Task<IReadOnlyList<IdentityInitialRoleResultV1>> LoadInitialRolesAsync(this IServiceProvider services,
        IdentityInitialRoleV1 systemAdministratorRole, IReadOnlyList<IdentityInitialRoleV1> roles,
        CancellationToken cancellationToken = default) =>
        ReconcileAsync(services, systemAdministratorRole, roles, write: true, cancellationToken);

    /// <summary>
    /// The same comparison without any write, run before the companies are loaded so that a role refusal leaves the
    /// database untouched; the load repeats it under its own Serializable transaction.
    /// </summary>
    public static Task<IReadOnlyList<IdentityInitialRoleResultV1>> CheckInitialRolesAsync(this IServiceProvider services,
        IdentityInitialRoleV1 systemAdministratorRole, IReadOnlyList<IdentityInitialRoleV1> roles,
        CancellationToken cancellationToken = default) =>
        ReconcileAsync(services, systemAdministratorRole, roles, write: false, cancellationToken);

    /// <summary>The configuration and catalogue checks of the System Administrator alone, without a database.</summary>
    public static IReadOnlyList<string> ValidateSystemAdministratorRole(IServiceProvider services, IdentityInitialRoleV1 role) =>
        ValidateInitialRoles(services, role, [])[0].Permissions;

    /// <summary>
    /// The configuration and catalogue checks of the whole role set, without a database. Returns the System Administrator
    /// followed by the catalogue roles, each trimmed with ordered permissions and its system flag.
    /// </summary>
    public static IReadOnlyList<ValidatedRole> ValidateInitialRoles(IServiceProvider services,
        IdentityInitialRoleV1 systemAdministratorRole, IReadOnlyList<IdentityInitialRoleV1> roles)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(systemAdministratorRole);
        ArgumentNullException.ThrowIfNull(roles);
        var adminRoleCode = services.GetRequiredService<IOptions<IdentityBootstrapOptions>>().Value.AdminRoleCode?.Trim();
        if (string.IsNullOrWhiteSpace(adminRoleCode))
            throw new IdentityInitialReferenceException("Identity:AdminRoleCode yapılandırılmamış; rol yüklenmedi.");

        var validated = new List<ValidatedRole>(roles.Count + 1)
        {
            ValidateSystemAdministrator(systemAdministratorRole, adminRoleCode),
        };
        foreach (var role in roles)
        {
            if (role is null) throw new IdentityInitialReferenceException("roles listesinde boş rol olamaz.");
            validated.Add(ValidateCatalogueRole(role));
        }

        // The stored code index follows the database collation, which may ignore case: compare codes case-insensitively.
        var duplicateId = validated.GroupBy(role => role.Id).FirstOrDefault(group => group.Count() > 1);
        if (duplicateId is not null)
            throw new IdentityInitialReferenceException($"Rol kimliği birden çok rolde kullanılmış: {duplicateId.Key:D}.");
        var duplicateCode = validated.GroupBy(role => role.Code, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateCode is not null)
            throw new IdentityInitialReferenceException($"Rol kodu birden çok rolde kullanılmış: {duplicateCode.Key}.");
        return validated;
    }

    /// <summary>A checked role: trimmed code and name, ordinal-ordered permissions and the stored system flag.</summary>
    public sealed record ValidatedRole(Guid Id, string Code, string Name, bool IsSystem, IReadOnlyList<string> Permissions);

    private static async Task<IReadOnlyList<IdentityInitialRoleResultV1>> ReconcileAsync(IServiceProvider services,
        IdentityInitialRoleV1 systemAdministratorRole, IReadOnlyList<IdentityInitialRoleV1> roles, bool write,
        CancellationToken cancellationToken)
    {
        var expected = ValidateInitialRoles(services, systemAdministratorRole, roles);

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var stored = await database.Roles.AsNoTracking().Include(row => row.Permissions).ToListAsync(cancellationToken);
        var expectedById = expected.ToDictionary(role => role.Id);
        if (stored.Any(row => !expectedById.ContainsKey(row.Id)))
            throw new IdentityInitialReferenceException(
                "Veritabanında dosyada olmayan bir rol var; ilk kurulum rol yüklemesi yalnız boş ya da aynı dosyayla kurulmuş veritabanına yapılır.");

        var results = new List<IdentityInitialRoleResultV1>(expected.Count);
        var missing = new List<ValidatedRole>();
        foreach (var role in expected)
        {
            var existing = stored.SingleOrDefault(row => row.Id == role.Id);
            if (existing is null)
            {
                missing.Add(role);
                results.Add(new IdentityInitialRoleResultV1(role.Code, IdentityInitialRoleOutcomeV1.Created));
                continue;
            }

            if (!string.Equals(existing.Code, role.Code, StringComparison.Ordinal)
                || !string.Equals(existing.Name, role.Name, StringComparison.Ordinal)
                || existing.IsSystem != role.IsSystem || !existing.IsActive
                || !existing.Permissions.Select(permission => permission.PermissionCode).Order(StringComparer.Ordinal)
                    .SequenceEqual(role.Permissions, StringComparer.Ordinal))
                throw new IdentityInitialReferenceException($"{role.Code}: kayıtlı rol dosyadan farklı; hiçbir şey yazılmadı.");
            results.Add(new IdentityInitialRoleResultV1(role.Code, IdentityInitialRoleOutcomeV1.AlreadyPresent));
        }

        if (write && missing.Count > 0)
        {
            foreach (var role in missing)
            {
                var definition = new RoleDefinition(role.Id, role.Code, role.Name, role.IsSystem);
                foreach (var permission in role.Permissions) definition.AddPermission(permission);
                database.Roles.Add(definition);
            }

            await database.SaveChangesAsync(cancellationToken);
        }

        if (write) await transaction.CommitAsync(cancellationToken);
        else await transaction.RollbackAsync(cancellationToken);
        return results;
    }

    private static ValidatedRole ValidateSystemAdministrator(IdentityInitialRoleV1 role, string adminRoleCode)
    {
        var (code, name, permissions) = ValidateShape(role);
        if (!string.Equals(code, adminRoleCode, StringComparison.Ordinal))
            throw new IdentityInitialReferenceException("Rol kodu Identity:AdminRoleCode ile aynı değil; rol yüklenmedi.");
        if (!permissions.Any(ErpPermissions.IsCritical))
            throw new IdentityInitialReferenceException("Kurucu rolü en az bir Critical izin taşımalıdır.");
        return new ValidatedRole(role.Id, code, name, IsSystem: true, permissions);
    }

    private static ValidatedRole ValidateCatalogueRole(IdentityInitialRoleV1 role)
    {
        var (code, name, permissions) = ValidateShape(role);
        // The Product master authority's System Administrator code belongs to systemAdministratorRole only.
        if (string.Equals(code, ProductMasterAssignment.RequiredRoleCode, StringComparison.OrdinalIgnoreCase))
            throw new IdentityInitialReferenceException(
                $"{code}: Sistem Yöneticisi rolü yalnız systemAdministratorRole alanında tanımlanır.");
        if (permissions.Contains(ErpPermissions.OrganizationCompaniesOpen, StringComparer.Ordinal))
            throw new IdentityInitialReferenceException($"{code}: şirket açma izni hiçbir role önerilmez (ROL-D39).");
        var isSystem = string.Equals(code, ProductMasterAssignment.BackupRoleCode, StringComparison.Ordinal);
        if (!isSystem && string.Equals(code, ProductMasterAssignment.BackupRoleCode, StringComparison.OrdinalIgnoreCase))
            throw new IdentityInitialReferenceException($"{code}: Sistem Yöneticisi Yedeği kodu tam olarak {ProductMasterAssignment.BackupRoleCode} olmalıdır.");
        return new ValidatedRole(role.Id, code, name, isSystem, permissions);
    }

    private static (string Code, string Name, string[] Permissions) ValidateShape(IdentityInitialRoleV1 role)
    {
        if (role.Id == Guid.Empty || string.IsNullOrWhiteSpace(role.Code) || string.IsNullOrWhiteSpace(role.Name)
            || role.Code.Trim().Length > MaximumCodeLength || role.Name.Trim().Length > MaximumNameLength)
            throw new IdentityInitialReferenceException("Rol kimliği, kodu ve adı gerekir.");
        var code = role.Code.Trim();
        if (role.Permissions is null || role.Permissions.Count == 0 || role.Permissions.Any(string.IsNullOrWhiteSpace)
            || role.Permissions.Distinct(StringComparer.Ordinal).Count() != role.Permissions.Count)
            throw new IdentityInitialReferenceException($"{code}: izin listesi boş olamaz ve tekrar içeremez.");
        var unknown = role.Permissions.Where(permission => !ErpPermissions.IsKnown(permission)).ToArray();
        if (unknown.Length > 0)
            throw new IdentityInitialReferenceException($"{code}: katalogda olmayan izin: {string.Join(", ", unknown)}.");
        if (role.Permissions.Contains(ErpPermissions.IdentityCompanyFirstAdminAssign, StringComparer.Ordinal))
            throw new IdentityInitialReferenceException($"{code}: ilk yönetici seçme izni rol paketine konamaz (KIM-D56).");
        return (code, role.Name.Trim(), role.Permissions.Order(StringComparer.Ordinal).ToArray());
    }
}
