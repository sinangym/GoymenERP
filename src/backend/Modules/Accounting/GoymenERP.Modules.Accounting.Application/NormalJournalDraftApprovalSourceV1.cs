namespace GoymenERP.Modules.Accounting.Application;

public enum NormalJournalDraftSourceStateV1
{
    /// <summary>Its owner could not be read; the approval may be repeated later.</summary>
    Unavailable = 0,
    Stands,
    /// <summary>Taken back, changed, another version or not this company's: the draft can no longer be approved.</summary>
    Changed,
}

/// <summary>The answer about one draft's source. While it is not disposed a standing source cannot be taken back.</summary>
public interface INormalJournalDraftSourceHoldV1 : IAsyncDisposable
{
    NormalJournalDraftSourceStateV1 State { get; }
}

/// <summary>
/// Checks a draft's source at approval as the system, in the draft's own company. It is an integrity check, not a read for the approver:
/// it asks for no permission of the source's owner, and nothing of the source comes back.
/// </summary>
public interface INormalJournalDraftSourceHoldPortV1
{
    Task<INormalJournalDraftSourceHoldV1> HoldAsync(NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken = default);
}

/// <summary>
/// AG-078: at approval the source is read again and the draft must still be its exact amount. A draft prepared before that rule existed, or
/// whose source changed or was taken back, posts nothing (409). An unreadable source refuses the approval (503). A draft that did not come
/// through the public source route is not constrained here.
/// </summary>
internal static class NormalJournalDraftApprovalSourceV1
{
    /// <summary>
    /// Only a draft made through the public source route names a source that can be read again. An opening draft's source is the approved
    /// opening row, which has no amount: its gate reads that row itself and names what is wrong (409) instead of an unreadable source (503).
    /// </summary>
    internal static bool Applies(NormalJournalDraftRecordV1 draft) => draft.Request.Consumer == NormalJournalDraftPublicServiceV1.Consumer
        && !AccountingOpeningJournalV1.IsOpeningPurpose(draft.Request.Source.PostingPurpose);

    /// <summary>Null when the approval may continue; otherwise its refusal.</summary>
    internal static AccountingApiResult<NormalJournalDraftViewV1>? Refusal(INormalJournalDraftSourceHoldV1 source) => source.State switch
    {
        NormalJournalDraftSourceStateV1.Stands => null,
        NormalJournalDraftSourceStateV1.Changed => new(AccountingApiStatus.Conflict, null, false, NormalJournalDraftPreparationCodesV1.VersionConflict),
        _ => new(AccountingApiStatus.Unavailable, null, false, null),
    };
}
