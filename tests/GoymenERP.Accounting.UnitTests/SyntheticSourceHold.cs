using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>One fixed answer about a draft's source; it counts how often it was asked and given back.</summary>
internal sealed class SyntheticSourceHold(NormalJournalDraftSourceStateV1 state) : INormalJournalDraftSourceHoldV1, INormalJournalDraftSourceHoldPortV1
{
    public NormalJournalDraftSourceStateV1 State => state;

    public int Asked { get; private set; }

    public int Released { get; private set; }

    public Action? OnRelease { get; init; }

    public Task<INormalJournalDraftSourceHoldV1> HoldAsync(NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken = default)
    {
        Asked++;
        return Task.FromResult<INormalJournalDraftSourceHoldV1>(this);
    }

    public ValueTask DisposeAsync()
    {
        Released++;
        OnRelease?.Invoke();
        return ValueTask.CompletedTask;
    }
}
