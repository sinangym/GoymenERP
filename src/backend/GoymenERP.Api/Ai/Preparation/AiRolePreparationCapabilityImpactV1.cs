using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Shell;
using GoymenERP.Modules.Identity.Application.Contracts;

namespace GoymenERP.Api.Ai.Preparation;

public sealed record AiRoleCapabilityPrerequisiteV1(string CapabilityId, string ScreenId, string ContextRequirement,
    string ScopeRequirement, bool ImplementationAvailable, IReadOnlyList<string> RequiredPermissionCodes,
    IReadOnlyList<string> RequestedRolePrerequisiteCodes, IReadOnlyList<string> MissingAfterCodeUnion);
public sealed record AiRoleCapabilityImpactV1(string RoleSourceSha256, string RegistryRevision, string ProjectionSha256,
    IReadOnlyList<AiRoleCapabilityPrerequisiteV1> Candidates);
public sealed record AiRoleCapabilityImpactAnswerV1(int StatusCode, AiRoleCapabilityImpactV1? Projection = null);

/// <summary>Canonical declaration prerequisites only. Never a permission, runtime-readiness or SoD decision.</summary>
public sealed class AiRolePreparationCapabilityImpactServiceV1(AiCriticalRoleRequestPreparationServiceV1 preparation,
    ShellCapabilityRegistry registry)
{
    public async Task<AiRoleCapabilityImpactAnswerV1> ReadAsync(AiCriticalRoleRequestPreviewV1? request,
        bool criticalRequest, CancellationToken token = default)
    {
        var before = await preparation.PreviewCoreAsync(request, criticalRequest, token);
        if (before.StatusCode != 200 || before.Handoff is null) return new(before.StatusCode);
        var source = before.Handoff.Source;
        var projection = Project(source, registry);
        var after = await preparation.PreviewCoreAsync(request, criticalRequest, token);
        if (after.StatusCode != 200 || after.Handoff?.Source.SourceSha256 != source.SourceSha256
            || registry.Revision != projection.RegistryRevision) return new(503);
        return new(200, projection);
    }

    internal static AiRoleCapabilityImpactV1 Project(AiCriticalRoleRequestSourceV1 source, ShellCapabilityRegistry registry)
    {
        var requested = source.Impact.RequestedRolePermissionCodes.Select(x => x.Code).ToHashSet(StringComparer.Ordinal);
        var union = source.Impact.CurrentPermissionCodes.Select(x => x.Code).Concat(requested).ToHashSet(StringComparer.Ordinal);
        var candidates = registry.Registrations.Select(x => x.Declaration)
            .Where(x => x.RequiredPermissions.Any(requested.Contains))
            .OrderBy(x => x.CapabilityId, StringComparer.Ordinal)
            .Select(x => new AiRoleCapabilityPrerequisiteV1(x.CapabilityId, x.ScreenId, x.ContextRequirement.ToString(),
                x.ScopeRequirement.ToString(), x.ImplementationAvailable,
                x.RequiredPermissions.Order(StringComparer.Ordinal).ToArray(),
                x.RequiredPermissions.Where(requested.Contains).Order(StringComparer.Ordinal).ToArray(),
                x.RequiredPermissions.Where(code => !union.Contains(code)).Order(StringComparer.Ordinal).ToArray())).ToArray();
        // Hash the actual canonical declaration set as well as the registry revision. This does not alter the native role source hash.
        var proof = JsonSerializer.Serialize(new { source.SourceSha256, registry.Revision,
            declarations = registry.Registrations.OrderBy(x => x.Declaration.CapabilityId, StringComparer.Ordinal), candidates });
        return new(source.SourceSha256, registry.Revision,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(proof))), candidates);
    }
}
