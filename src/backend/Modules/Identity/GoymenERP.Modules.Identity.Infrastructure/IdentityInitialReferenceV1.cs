using System.Data;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Infrastructure.Bootstrap;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Modules.Identity.Infrastructure;

/// <summary>The approved System Administrator role of the initial reference file (S5; its permissions are ROL-D6's list).</summary>
public sealed record IdentityInitialRoleV1(Guid Id, string Code, string Name, IReadOnlyList<string> Permissions);

/// <summary>What the load found for the role.</summary>
public enum IdentityInitialRoleOutcomeV1
{
    Created,
    AlreadyPresent,
}

/// <summary>A refusal of the initial role load; nothing was written.</summary>
public sealed class IdentityInitialReferenceException(string message) : InvalidOperationException(message);

/// <summary>
/// S5 (Sinan 2026-12-02, Issue #1189 7349142492): writes the approved System Administrator role definition into a fresh
/// database through the Identity owner so the founder bootstrap's precondition (an active role named by
/// <c>Identity:AdminRoleCode</c> with a Critical permission) holds. The role definition is the approved human input; this
/// load never assigns it to anyone (the founder bootstrap and later approvals do). Every permission must be a catalogued
/// one, at least one Critical, and the first-administrator selection permission never enters a role package (KIM-D56).
/// Re-running the same file changes nothing; a different stored role or any other role refuses the whole load.
/// </summary>
public static class IdentityInitialReferenceV1
{
    public static async Task<IdentityInitialRoleOutcomeV1> LoadSystemAdministratorRoleAsync(this IServiceProvider services,
        IdentityInitialRoleV1 role, CancellationToken cancellationToken = default)
    {
        var permissions = ValidateSystemAdministratorRole(services, role);

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var stored = await database.Roles.AsNoTracking().Include(row => row.Permissions).ToListAsync(cancellationToken);
        if (stored.Any(row => row.Id != role.Id))
            throw new IdentityInitialReferenceException("Veritabanında başka bir rol var; ilk kurulum rol yüklemesi yalnız boş kuruluma yapılır.");
        if (stored.SingleOrDefault() is { } existing)
        {
            if (!string.Equals(existing.Code, role.Code.Trim(), StringComparison.Ordinal)
                || !string.Equals(existing.Name, role.Name.Trim(), StringComparison.Ordinal) || !existing.IsSystem || !existing.IsActive
                || !existing.Permissions.Select(permission => permission.PermissionCode).Order(StringComparer.Ordinal)
                    .SequenceEqual(permissions, StringComparer.Ordinal))
                throw new IdentityInitialReferenceException($"{role.Code}: kayıtlı rol dosyadan farklı; hiçbir şey yazılmadı.");
            await transaction.CommitAsync(cancellationToken);
            return IdentityInitialRoleOutcomeV1.AlreadyPresent;
        }

        var definition = new RoleDefinition(role.Id, role.Code, role.Name, isSystem: true);
        foreach (var permission in permissions) definition.AddPermission(permission);
        database.Roles.Add(definition);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return IdentityInitialRoleOutcomeV1.Created;
    }

    /// <summary>The configuration and catalogue checks alone, without a database; returns the ordered permissions.</summary>
    public static IReadOnlyList<string> ValidateSystemAdministratorRole(IServiceProvider services, IdentityInitialRoleV1 role)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(role);
        var adminRoleCode = services.GetRequiredService<IOptions<IdentityBootstrapOptions>>().Value.AdminRoleCode?.Trim();
        if (string.IsNullOrWhiteSpace(adminRoleCode))
            throw new IdentityInitialReferenceException("Identity:AdminRoleCode yapılandırılmamış; rol yüklenmedi.");
        return Validate(role, adminRoleCode);
    }

    private static string[] Validate(IdentityInitialRoleV1 role, string adminRoleCode)
    {
        if (role.Id == Guid.Empty || string.IsNullOrWhiteSpace(role.Code) || string.IsNullOrWhiteSpace(role.Name)
            || role.Code.Trim().Length > 64 || role.Name.Trim().Length > 200)
            throw new IdentityInitialReferenceException("Rol kimliği, kodu ve adı gerekir.");
        if (!string.Equals(role.Code.Trim(), adminRoleCode, StringComparison.Ordinal))
            throw new IdentityInitialReferenceException("Rol kodu Identity:AdminRoleCode ile aynı değil; rol yüklenmedi.");
        ArgumentNullException.ThrowIfNull(role.Permissions);
        if (role.Permissions.Count == 0 || role.Permissions.Any(string.IsNullOrWhiteSpace)
            || role.Permissions.Distinct(StringComparer.Ordinal).Count() != role.Permissions.Count)
            throw new IdentityInitialReferenceException("İzin listesi boş olamaz ve tekrar içeremez.");
        var unknown = role.Permissions.Where(permission => !ErpPermissions.IsKnown(permission)).ToArray();
        if (unknown.Length > 0)
            throw new IdentityInitialReferenceException($"Katalogda olmayan izin: {string.Join(", ", unknown)}.");
        if (role.Permissions.Contains(ErpPermissions.IdentityCompanyFirstAdminAssign, StringComparer.Ordinal))
            throw new IdentityInitialReferenceException("İlk yönetici seçme izni rol paketine konamaz (KIM-D56).");
        if (!role.Permissions.Any(ErpPermissions.IsCritical))
            throw new IdentityInitialReferenceException("Kurucu rolü en az bir Critical izin taşımalıdır.");
        return role.Permissions.Order(StringComparer.Ordinal).ToArray();
    }
}
