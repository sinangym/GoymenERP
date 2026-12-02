namespace GoymenERP.Api.WorkRuntime;

/// <summary>Deterministic metadata only. Amounts, identities, labels, links, proposal bodies and explanations typed
/// by people never cross this projection. Rule codes carry no invented interpretation or recommendation.</summary>
internal sealed record WorkApprovalAiOwnerEvidenceV1(Guid CompanyId, string Module, string Kind, Guid ItemId,
    string OwnerVersion, bool Pending, DateTimeOffset WaitingSinceUtc, string AwaitingPermission,
    IReadOnlyList<string> RuleCodes, IReadOnlyList<string> ReferenceRoles);

public sealed partial class WorkDecisionHostV1
{
    internal static bool SupportsAiEvidenceKind(string kind) => Kinds.Contains(kind);

    internal async Task<WorkApprovalAiOwnerEvidenceV1> ReadAiEvidenceAsync(string kind, Guid id,
        string expectedVersion, CancellationToken token)
    {
        var actor = user.UserId;
        var first = await SnapshotAsync(kind, id, token);
        var source = sources.Single(entry => entry.Kind == kind);
        await RequireDecisionAuthorityAsync(kind, source.ApproverPermission, first.CompanyId, actor!, token);
        if (first.SourceVersion != expectedVersion) throw new WorkDecisionException(409);
        // Exact native reread: a successful earlier snapshot is not permission/version evidence after an await.
        var current = await SnapshotAsync(kind, id, token);
        await RequireDecisionAuthorityAsync(kind, source.ApproverPermission, first.CompanyId, actor!, token);
        if (current.CompanyId != first.CompanyId || current.SourceVersion != expectedVersion || user.UserId != actor
            || current.Item.WaitingSinceUtc != first.Item.WaitingSinceUtc || current.Pending != first.Pending)
            throw new WorkDecisionException(409);
        return new(current.CompanyId, current.Item.Module, kind, id, current.SourceVersion, current.Pending,
            current.Item.WaitingSinceUtc, source.ApproverPermission,
            current.Item.Rules.Select(rule => rule.RuleCode).Distinct(StringComparer.Ordinal).OrderBy(code => code, StringComparer.Ordinal).ToArray(),
            current.Item.References.Select(reference => reference.Role).Distinct(StringComparer.Ordinal).OrderBy(role => role, StringComparer.Ordinal).ToArray());
    }
}
