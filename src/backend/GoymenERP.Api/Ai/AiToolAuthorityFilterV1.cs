using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Ai;

/// <summary>
/// AI-D87: the tools a planner may describe to a model are those whose every required permission this user holds company
/// wide. One coherent permission image is read for all of them (one owner read, not one per permission). The filter only
/// hides; the tool is still re-checked before it runs.
/// </summary>
internal static class AiToolAuthorityFilterV1
{
    /// <summary>The descriptors this user may run, in their original order.</summary>
    /// <exception cref="AiToolAuthorityUnavailableException">The permission image could not be read coherently.</exception>
    public static async Task<IReadOnlyList<AiToolDescriptorV1>> GrantedAsync(IErpAuthorityRevalidationService authority,
        IEnumerable<AiToolDescriptorV1> descriptors, Guid companyId, CancellationToken cancellationToken)
    {
        var candidates = descriptors.ToArray();
        var required = candidates.SelectMany(descriptor => descriptor.RequiredPermissions).Distinct(StringComparer.Ordinal).ToArray();
        if (required.Length == 0) return candidates;

        AuthorityRevalidationBatch? image;
        try
        {
            image = await authority.RevalidatePermissionScopesAsync(required, companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new AiToolAuthorityUnavailableException(exception);
        }

        // An owner guard refused entry for this company: no tool that needs a permission is shown.
        if (image is { IsDenied: true } && image.CompanyId == companyId)
            return candidates.Where(descriptor => descriptor.RequiredPermissions.Count == 0).ToArray();
        if (image is null || image.IsDenied || image.CompanyId != companyId || image.Snapshot is null
            || required.Any(permission => !image.Snapshot.PermissionScopes.ContainsKey(permission)))
            throw new AiToolAuthorityUnavailableException(null);

        var companyAllowed = image.Snapshot.AllowedCompanyIds.Contains(companyId);
        return candidates.Where(descriptor => descriptor.RequiredPermissions.All(permission =>
                companyAllowed && image.Snapshot.PermissionScopes[permission] is { IsGranted: true, IsCompanyWide: true }))
            .ToArray();
    }
}

/// <summary>The permission image for the planner's tool list could not be read; nothing is sent to a model.</summary>
internal sealed class AiToolAuthorityUnavailableException(Exception? inner)
    : Exception("The AI tool permission image could not be read.", inner);
