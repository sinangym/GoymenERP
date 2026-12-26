using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK: answers the approval's source check for facts about something else, without a Finance record.</summary>
internal sealed class SyntheticDraftSourceHoldPort(Func<NormalJournalDraftRecordV1, NormalJournalDraftSourceStateV1> state) : INormalJournalDraftSourceHoldPortV1
{
    public Task<INormalJournalDraftSourceHoldV1> HoldAsync(NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken = default) =>
        Task.FromResult<INormalJournalDraftSourceHoldV1>(new Hold(state(draft)));

    private sealed record Hold(NormalJournalDraftSourceStateV1 State) : INormalJournalDraftSourceHoldV1
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
