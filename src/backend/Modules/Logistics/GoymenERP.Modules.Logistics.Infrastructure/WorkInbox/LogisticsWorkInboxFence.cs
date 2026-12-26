using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Logistics.Application;

namespace GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31): the fence every Logistics Work inbox source applies before and after its read. The server-resolved company
/// and the authenticated user must be the context's, the user must still reach the company, and the source's approver
/// permission must be granted company-wide as it stands now. Anything else is a refusal without items; an authority read
/// that fails is unavailable, never a grant.
/// </summary>
internal sealed class LogisticsWorkInboxFence(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    LogisticsRecordVisibilityV1? recordVisibility = null)
{
    private readonly LogisticsRecordVisibilityV1 records = recordVisibility ?? new LogisticsRecordVisibilityV1(authority);

    /// <summary>The instruction detail screen (L-02-DETAIL), where the dispatch notes and their kilogram records are decided.</summary>
    public const string InstructionDetailPath = "/lojistik/yukleme-talimatlari";

    /// <summary>Null when the caller may read; otherwise the outcome to return.</summary>
    public async Task<WorkInboxSourceResultV1?> CheckAsync(
        WorkInboxSourceContextV1 context,
        string permission,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return WorkInboxSourceResultV1.Denied();
        }

        try
        {
            var scope = await authority.RevalidatePermissionScopeAsync(permission, context.CompanyId, cancellationToken);
            return scope.IsGranted && scope.IsCompanyWide && SameContext(context) ? null : WorkInboxSourceResultV1.Denied();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return WorkInboxSourceResultV1.Unavailable();
        }
    }

    /// <summary>AG-006 (Q-14): whose records the caller sees; null when it cannot be measured (unavailable, never a grant).</summary>
    public async Task<RecordVisibilityV1?> RecordVisibilityAsync(WorkInboxSourceContextV1 context, CancellationToken cancellationToken)
    {
        try
        {
            var visibility = await records.MeasureAsync(context.CompanyId, context.UserId, cancellationToken);
            return SameContext(context) ? visibility : null;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>How many rows a list reads: one more than asked, or all pending ones when hidden rows are left out afterwards.</summary>
    public static int ReadLimit(RecordVisibilityV1 visibility, int maxCount) =>
        LogisticsRecordVisibilityV1.SeesAll(visibility) ? maxCount + 1 : int.MaxValue;

    /// <summary>The rows whose instruction (or whose own maker) the visibility covers, in order, at most one more than asked.</summary>
    public async Task<List<T>> VisibleAsync<T>(RecordVisibilityV1 visibility, List<T> rows, Func<T, Guid> instructionId, int maxCount,
        CancellationToken cancellationToken, Func<T, string?>? maker = null)
    {
        if (LogisticsRecordVisibilityV1.SeesAll(visibility))
        {
            return rows;
        }

        var seen = await records.VisibleInstructionsAsync(visibility, [.. rows.Select(instructionId)], cancellationToken);
        return [.. rows.Where(row => seen.Contains(instructionId(row)) || (maker is not null && visibility.Sees(maker(row)))).Take(maxCount + 1)];
    }

    /// <summary>The decision read's gate: a hidden record is no record; an unmeasurable scope fails the read.</summary>
    public async Task<bool> SeesAsync(WorkInboxSourceContextV1 context, Guid instructionId, CancellationToken cancellationToken, string? maker = null)
    {
        var visibility = await RecordVisibilityAsync(context, cancellationToken)
            ?? throw new InvalidOperationException("Kayıt kapsamı ölçülemedi.");
        return LogisticsRecordVisibilityV1.SeesAll(visibility) || (maker is not null && visibility.Sees(maker))
            || (await records.VisibleInstructionsAsync(visibility, [instructionId], cancellationToken)).Contains(instructionId);
    }

    /// <summary>AG-006: Logistics's "all records" name, for the follow-up cycle that has no caller to measure.</summary>
    public string RecordsAllReadPermission => records.AllRecordsName;

    /// <summary>The rows whose instruction the named person sees as their own; only for a person who does not hold the "all" name.</summary>
    public async Task<IReadOnlySet<Guid>> OwnInstructionsAsync(Guid userId, IReadOnlyCollection<Guid> instructionIds,
        CancellationToken cancellationToken) =>
        await records.VisibleInstructionsAsync(RecordVisibilityV1.Own(userId.ToString("D")), instructionIds, cancellationToken);

    /// <summary>WP2: the follow-up read runs for the server-resolved company only (no user is asked or impersonated).</summary>
    public bool SameCompany(Guid companyId) =>
        companyId != Guid.Empty && companyContext.IsResolved && companyContext.CompanyId == companyId;

    /// <summary>A failed read answers the fence's refusal when the caller lost access meanwhile, else unavailable.</summary>
    public async Task<WorkInboxSourceResultV1> UnavailableAsync(
        WorkInboxSourceContextV1 context,
        string permission,
        CancellationToken cancellationToken) =>
        await CheckAsync(context, permission, cancellationToken) ?? WorkInboxSourceResultV1.Unavailable();

    public bool SameContext(WorkInboxSourceContextV1 context) =>
        context.CompanyId != Guid.Empty
        && !string.IsNullOrWhiteSpace(context.UserId)
        && companyContext.IsResolved
        && companyContext.CompanyId == context.CompanyId
        && currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, context.UserId, StringComparison.Ordinal)
        && currentUser.CanAccessCompany(context.CompanyId);

    /// <summary>The identity as the Logistics screens carry it (lowercase, hyphenated).</summary>
    public static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    public static string InstructionLink(Guid instructionId) => InstructionDetailPath + "/" + Id(instructionId);

    public static WorkApprovalReferenceV1 InstructionReference(Guid instructionId) =>
        new("loading-instruction", Id(instructionId), instructionId, InstructionLink(instructionId));
}
