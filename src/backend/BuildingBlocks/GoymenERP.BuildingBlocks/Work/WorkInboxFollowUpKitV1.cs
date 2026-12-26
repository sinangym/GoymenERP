using System.Globalization;
using System.Text.RegularExpressions;

namespace GoymenERP.BuildingBlocks.Work;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): what the owner of one approval kind tells about one record's cycle
/// so <see cref="WorkInboxFollowUpKitV1.Answer"/> can give Work its <see cref="WorkInboxDecisionAnswerV1"/>. The owner reads
/// it from its own record only: <see cref="WaitingSinceUtc"/> is when the record's current cycle began, and a decision is
/// reported only with the time the owner recorded for it (never an invented or "last updated" time).
/// </summary>
public sealed record WorkInboxDecisionFactV1(
    Guid CompanyId,
    Guid ItemId,
    DateTimeOffset WaitingSinceUtc,
    bool StillPending,
    DateTimeOffset? DecidedAtUtc,
    string? Decision)
{
    /// <summary>The record still waits for this decision.</summary>
    public static WorkInboxDecisionFactV1 Pending(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc) =>
        new(companyId, itemId, waitingSinceUtc, true, null, null);

    /// <summary>The owner recorded <paramref name="decision"/> at <paramref name="decidedAtUtc"/>.</summary>
    public static WorkInboxDecisionFactV1 Decided(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        DateTimeOffset decidedAtUtc, string decision) =>
        new(companyId, itemId, waitingSinceUtc, false, decidedAtUtc, decision);

    /// <summary>The cycle ended another way: the owner records no decision with a time for it.</summary>
    public static WorkInboxDecisionFactV1 Ended(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc) =>
        new(companyId, itemId, waitingSinceUtc, false, null, null);
}

/// <summary>
/// WRK-03: the module-independent part of an <see cref="IWorkInboxFollowUpSourceV1"/>, so every owner follows the same
/// rules and supplies only its own query.
/// <list type="bullet">
/// <item>Company: the owner's "same company" check (its own server-resolved company context) runs before and after the read.
/// Another company is <see cref="NativeApprovalQueueOutcomeV1.Denied"/>; a read failure (not a cancellation) is
/// <see cref="NativeApprovalQueueOutcomeV1.Unavailable"/>.</item>
/// <item>Paging: oldest first, the owner reads at most <c>maxCount + 1</c> rows; the extra row only sets
/// <see cref="WorkInboxSourceResultV1.HasMore"/>. A row whose identity or company the owner cannot read as its own makes the
/// page unavailable, never a partial list.</item>
/// <item>Decision: the owner's <see cref="WorkInboxDecisionFactV1"/> becomes a <see cref="WorkInboxDecisionAnswerV1"/> that
/// <see cref="WorkInboxDecisionsV1.IsValid"/> accepts, or Unavailable.</item>
/// <item>Notification safety: a follow-up item keeps only rule names (no threshold, actual, deviation or unit) and a
/// document label that carries no amount; an unsafe label is replaced by the record's short reference (the item is still
/// followed). Maker, excluded deciders and scope are kept unchanged.</item>
/// </list>
/// </summary>
public static class WorkInboxFollowUpKitV1
{
    /// <summary>The short reference length of a record identity (first eight characters of its canonical text).</summary>
    public const int ShortReferenceLength = 8;

    private static readonly Regex AmountPattern = new(
        "\\d\\s*[.,]\\s*\\d|[\\u20BA$\\u20AC\\u00A3\\u00A5]|\\b(?:TL|TRY|USD|EUR|GBP|CHF)\\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The follow-up list: same company before and after the read, the owner's read and page builder, then notification-safe
    /// items. <paramref name="build"/> returns null items when a row breaks the owner's invariants (Unavailable).
    /// </summary>
    public static async Task<WorkInboxSourceResultV1> ListAsync<TSnapshot>(
        Guid companyId,
        int maxCount,
        Func<Guid, bool> sameCompany,
        Func<CancellationToken, Task<TSnapshot>> read,
        Func<TSnapshot, (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore)> build,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sameCompany);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || !sameCompany(companyId))
        {
            return WorkInboxSourceResultV1.Denied();
        }

        TSnapshot snapshot;
        try
        {
            snapshot = await read(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return sameCompany(companyId) ? WorkInboxSourceResultV1.Unavailable() : WorkInboxSourceResultV1.Denied();
        }

        // A provider can complete normally after the token was cancelled: never answer then.
        cancellationToken.ThrowIfCancellationRequested();
        if (!sameCompany(companyId))
        {
            return WorkInboxSourceResultV1.Denied();
        }

        IReadOnlyList<WorkInboxItemV1>? items;
        bool hasMore;
        try
        {
            (items, hasMore) = build(snapshot);
        }
        catch (Exception)
        {
            return WorkInboxSourceResultV1.Unavailable();
        }

        if (items is null || items.Any(item => item is null || item.ItemId == Guid.Empty))
        {
            return WorkInboxSourceResultV1.Unavailable();
        }

        return WorkInboxSourceResultV1.Found(companyId, [.. items.Select(NotificationSafe)], hasMore);
    }

    /// <summary>One page of at most <paramref name="maxCount"/> items from at most <c>maxCount + 1</c> oldest-first rows.</summary>
    public static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) Page<TRow>(
        IReadOnlyList<TRow> rows,
        int maxCount,
        Func<TRow, WorkInboxItemV1?> map)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        var items = new List<WorkInboxItemV1>(Math.Min(rows.Count, maxCount));
        foreach (var row in rows.Take(maxCount))
        {
            if (map(row) is not { } item || item.ItemId == Guid.Empty)
            {
                return (null, false);
            }

            items.Add(item);
        }

        return (items, rows.Count > maxCount);
    }

    /// <summary>As <see cref="Page{TRow}(IReadOnlyList{TRow}, int, Func{TRow, WorkInboxItemV1?})"/>; a listed row of another company is invalid.</summary>
    public static (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) Page<TRow>(
        IReadOnlyList<TRow> rows,
        int maxCount,
        Guid companyId,
        Func<TRow, Guid> rowCompany,
        Func<TRow, WorkInboxItemV1?> map)
    {
        ArgumentNullException.ThrowIfNull(rowCompany);
        ArgumentNullException.ThrowIfNull(map);
        return Page(rows, maxCount, row => companyId != Guid.Empty && rowCompany(row) == companyId ? map(row) : null);
    }

    /// <summary>
    /// The owner's decision of one cycle: same company before and after the read, then <see cref="Answer"/>. An empty item,
    /// another company or a read failure is Unavailable.
    /// </summary>
    public static async Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(
        Guid companyId,
        Guid itemId,
        DateTimeOffset waitingSinceUtc,
        Func<Guid, bool> sameCompany,
        Func<CancellationToken, Task<WorkInboxDecisionFactV1?>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sameCompany);
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || itemId == Guid.Empty || !sameCompany(companyId))
        {
            return WorkInboxDecisionAnswerV1.Unavailable();
        }

        WorkInboxDecisionFactV1? fact;
        try
        {
            fact = await read(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return WorkInboxDecisionAnswerV1.Unavailable();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return sameCompany(companyId) ? Answer(companyId, itemId, waitingSinceUtc, fact) : WorkInboxDecisionAnswerV1.Unavailable();
    }

    /// <summary>
    /// The answer for the cycle <paramref name="itemId"/> waiting since <paramref name="waitingSinceUtc"/>. No fact (record not
    /// found), another company or item, a contradictory fact or an answer <see cref="WorkInboxDecisionsV1.IsValid"/> refuses is
    /// Unavailable. A record whose current cycle began at another time answers that the asked cycle ended without a decision.
    /// </summary>
    public static WorkInboxDecisionAnswerV1 Answer(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        WorkInboxDecisionFactV1? fact)
    {
        if (fact is null || companyId == Guid.Empty || itemId == Guid.Empty || fact.CompanyId != companyId || fact.ItemId != itemId
            || waitingSinceUtc == default)
        {
            return WorkInboxDecisionAnswerV1.Unavailable();
        }

        var decided = fact.DecidedAtUtc is not null || fact.Decision is not null;
        if (fact.StillPending && decided)
        {
            return WorkInboxDecisionAnswerV1.Unavailable();
        }

        if (fact.WaitingSinceUtc != waitingSinceUtc)
        {
            return WorkInboxDecisionAnswerV1.NoDecisionRecorded();
        }

        WorkInboxDecisionAnswerV1 answer;
        if (fact.StillPending)
        {
            answer = WorkInboxDecisionAnswerV1.StillPending();
        }
        else if (!decided)
        {
            answer = WorkInboxDecisionAnswerV1.NoDecisionRecorded();
        }
        else if (fact.DecidedAtUtc is { } at && fact.Decision is { } decision)
        {
            answer = WorkInboxDecisionAnswerV1.Decided(at, decision);
        }
        else
        {
            return WorkInboxDecisionAnswerV1.Unavailable();
        }

        return WorkInboxDecisionsV1.IsValid(answer, waitingSinceUtc) ? answer : WorkInboxDecisionAnswerV1.Unavailable();
    }

    /// <summary>
    /// The item as the follow-up may keep and notify it: rule names only, and a label without an amount (else the record's
    /// short reference). Everything else, the maker, the excluded deciders and the scope included, is unchanged.
    /// </summary>
    public static WorkInboxItemV1 NotificationSafe(WorkInboxItemV1 item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var rules = item.Rules ?? [];
        var label = IsNotificationSafeLabel(item.DocumentLabel, rules) ? item.DocumentLabel : ShortReference(item.ItemId);
        return item with
        {
            DocumentLabel = label,
            Rules = [.. rules.Select(rule => rule is null ? rule! : new WorkApprovalRuleResultV1(rule.RuleCode, null, null, null, null))],
        };
    }

    /// <summary>
    /// True when <paramref name="label"/> is a label the follow-up may show and notify: present, within the contract length,
    /// no control character, no amount shape (a decimal number, a currency sign or code) and none of the rules' numbers.
    /// </summary>
    public static bool IsNotificationSafeLabel(string? label, IReadOnlyList<WorkApprovalRuleResultV1>? rules)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Length > WorkInboxRulesV1.MaxDocumentLabelLength
            || label.Any(char.IsControl) || AmountPattern.IsMatch(label))
        {
            return false;
        }

        foreach (var rule in rules ?? [])
        {
            if (rule is null)
            {
                continue;
            }

            foreach (var value in new[] { rule.Threshold, rule.Actual, rule.Deviation })
            {
                var digits = value?.TrimStart('-');
                if (digits is { Length: >= 2 } && label.Contains(digits, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>The record's short reference: the first eight characters of its canonical identity, lowercase.</summary>
    public static string ShortReference(Guid id) => id.ToString("D", CultureInfo.InvariantCulture)[..ShortReferenceLength];
}
