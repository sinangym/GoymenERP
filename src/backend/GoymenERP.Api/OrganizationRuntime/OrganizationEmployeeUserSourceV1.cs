using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Api.OrganizationRuntime;

/// <summary>
/// İP-15: the host adapter answering whether an ERP user is an active member of the company, from the Identity owner's
/// <see cref="IUserCompanyMembershipReadPortV1"/>, and listing/naming members for the user picker from
/// <see cref="IUserDirectoryReadPortV1"/> (display names only). A denial or owner failure is <c>null</c> (fail closed).
/// </summary>
internal sealed class OrganizationEmployeeUserSourceV1(
    IUserCompanyMembershipReadPortV1 memberships,
    IUserDirectoryReadPortV1 directory) : IOrganizationEmployeeUserSourceV1
{
    public async Task<bool?> IsActiveMemberAsync(Guid companyId, string actorId, Guid userId, CancellationToken cancellationToken)
    {
        var answer = await memberships.GetActiveCompaniesAsync(
            new UserCompanyMembershipRequestV1(companyId, actorId, userId, [companyId]), cancellationToken);
        return answer.Outcome switch
        {
            UserDirectoryOutcomeV1.Found => answer.ActiveCompanyIds.Contains(companyId),
            _ => null,
        };
    }

    public async Task<OrganizationEmployeeUserChoicesViewV1?> SearchAsync(Guid companyId, string actorId, string? query,
        CancellationToken cancellationToken)
    {
        var answer = await directory.SearchActiveAsync(
            new UserDirectorySearchRequestV1(companyId, actorId, query, OrganizationEmployeeInputLimitsV1.UserChoicePageSize),
            cancellationToken);
        return answer.Outcome == UserDirectoryOutcomeV1.Found
            ? new OrganizationEmployeeUserChoicesViewV1(answer.Items.Where(item => item.IsActiveInCompany)
                .Select(item => new OrganizationEmployeeUserChoiceV1(item.UserId, item.DisplayName)).ToArray(), answer.HasMore)
            : null;
    }

    public async Task<IReadOnlyDictionary<Guid, string>?> ResolveAsync(Guid companyId, string actorId,
        IReadOnlyList<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();
        var answer = await directory.ResolveAsync(new UserDirectoryResolveRequestV1(companyId, actorId, userIds), cancellationToken);
        return answer.Outcome == UserDirectoryOutcomeV1.Found
            ? answer.Items.ToDictionary(item => item.UserId, item => item.DisplayName)
            : null;
    }
}
