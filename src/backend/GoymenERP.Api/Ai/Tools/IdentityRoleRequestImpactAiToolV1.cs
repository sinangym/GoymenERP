using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>Same native request-impact read as the Identity UI. No assignment, role lookup by name,
/// policy assessment or business command. Permission-code overlap never proves equal scope.</summary>
public sealed class IdentityRoleRequestImpactAiToolV1(IIdentityAccessRequestImpactReadV1? owner,
    ICompanyContext? company, ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time)
    : IAiOwnerReadToolV1
{
    public const string ToolId = "identity.role-request-impact.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "identity.user.role-request-impact";
    private static readonly string[] Fields = ["targetUserId", "roleId"];
    private static readonly string[] Permissions = [IdentityPermissionManifestV1.AssignmentsRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Identity", AiToolRiskClassV1.Read,
        AiDataClassV1.Confidential, Permissions, Fields, null,
        new("identity.role-request-impact.v1/input@1", "identity.role-request-impact.v1/native-code-impact-output@1",
            "identity.role-request-impact.v1/no-names-no-free-text-no-assignment@1", "identity.role-request-impact.v1/exact-user-role@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+identity.assignments.read@1",
            "IIdentityAccessRequestImpactReadV1.ReadAsync@v1", "identity.role-request-impact.v1/confidential-on-premises-only@1"),
        "Reads the native permission-code impact of requesting roleId for targetUserId in the current company. Both are explicit GUIDs; never resolve a person or role by name. Reports only the owner's current/requested codes, added/already-held codes and critical flags. Null HasSegregationOfDutiesConflict or ExpandsScope means UNASSESSED, never false, safe or approved. AlreadyHeldCodes does not establish equal scope. No assignment, screen fill, permission grant, policy publication or inferred rule.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var arguments, out var invalid)) return Invalid(invalid);
        if (!arguments.TryGuid("targetUserId", out var target) || target is null) return Invalid("targetUserId");
        if (!arguments.TryGuid("roleId", out var role) || role is null) return Invalid("roleId");
        if (owner is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        IdentityAccessRequestImpactAnswerV1 answer;
        try { answer = await owner.ReadAsync(new(target.Value, role.Value), cancellationToken); }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(AiToolOutcomeV1.Unavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current()) return new(AiToolOutcomeV1.Denied);
        // Detach the actual owner answer before another awaited callback can mutate its external collections.
        var impact = answer?.Impact;
        if (impact is not null && impact.CurrentPermissionCodes is not null && impact.RequestedRolePermissionCodes is not null
            && impact.AddedPermissionCodes is not null && impact.AlreadyHeldCodes is not null)
            impact = impact with { CurrentPermissionCodes = impact.CurrentPermissionCodes.ToArray(),
                RequestedRolePermissionCodes = impact.RequestedRolePermissionCodes.ToArray(),
                AddedPermissionCodes = impact.AddedPermissionCodes.ToArray(), AlreadyHeldCodes = impact.AlreadyHeldCodes.ToArray() };
        if (await Fence() is { } after) return new(after);
        if (answer?.Outcome != IdentityAccessRequestImpactOutcomeV1.Available)
            return new(answer?.Outcome switch { IdentityAccessRequestImpactOutcomeV1.Denied => AiToolOutcomeV1.Denied,
                IdentityAccessRequestImpactOutcomeV1.NotFound => AiToolOutcomeV1.NotFound, _ => AiToolOutcomeV1.Unavailable });
        if (impact is null || impact.CompanyId != context.CompanyId || impact.UserId != target || impact.RoleId != role
            || impact.CurrentPermissionCodes is null || impact.RequestedRolePermissionCodes is null
            || impact.AddedPermissionCodes is null || impact.AlreadyHeldCodes is null
            || !ValidPermissions(impact.CurrentPermissionCodes) || !ValidPermissions(impact.RequestedRolePermissionCodes)
            || !ValidCodes(impact.AddedPermissionCodes) || !ValidCodes(impact.AlreadyHeldCodes)) return new(AiToolOutcomeV1.Unavailable);
        // Integrity check of the native code-difference fields only, not a scope/SoD/assignment policy evaluation.
        var held = impact.CurrentPermissionCodes.Select(permission => permission.Code).ToHashSet(StringComparer.Ordinal);
        if (!impact.AddedPermissionCodes.SequenceEqual(impact.RequestedRolePermissionCodes.Where(permission => !held.Contains(permission.Code)).Select(permission => permission.Code))
            || !impact.AlreadyHeldCodes.SequenceEqual(impact.RequestedRolePermissionCodes.Where(permission => held.Contains(permission.Code)).Select(permission => permission.Code))
            || impact.RoleHasCriticalPermissions != impact.RequestedRolePermissionCodes.Any(permission => permission.IsCritical)) return new(AiToolOutcomeV1.Unavailable);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(impact, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, target.Value,
            "Rol talebi — kayıtlı izin kodu farkları", AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Confidential));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refused = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return !Current() ? AiToolOutcomeV1.Denied : refused;
        }
    }

    private static bool ValidPermissions(IReadOnlyList<IdentityAccessPermission>? permissions) => permissions is not null
        && permissions.All(permission => permission is not null && ErpPermissions.IsKnown(permission.Code)
            && permission.IsCritical == ErpPermissions.IsCritical(permission.Code))
        && ValidCodes(permissions.Select(permission => permission.Code).ToArray());
    private static bool ValidCodes(IReadOnlyList<string>? codes) => codes is not null && codes.All(ErpPermissions.IsKnown)
        && codes.SequenceEqual(codes.Distinct(StringComparer.Ordinal).OrderBy(code => code, StringComparer.Ordinal));
    private static AiReadResultV1 Invalid(string field) => new(AiToolOutcomeV1.Invalid, invalidFields: [field]);
}
