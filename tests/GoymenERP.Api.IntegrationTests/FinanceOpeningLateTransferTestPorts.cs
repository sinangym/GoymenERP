using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SENTETIK: the opening journal gate and the late-transfer last day as the opening batch SQL runs set them. Not an
/// Accounting or Settings source; the default is "not posted", so the earlier batch facts keep their meaning.
/// </summary>
internal sealed class SyntheticOpeningLateTransfer : IFinanceOpeningJournalGateReadPortV1, IFinanceOpeningLateTransferDeadlineReadPortV1
{
    public FinanceOpeningJournalGateAnswerV1 Gate { get; set; } = FinanceOpeningJournalGateAnswerV1.NotPosted;

    public FinanceOpeningLateTransferDeadlineAnswerV1 Deadline { get; set; } =
        new(FinanceOpeningLateTransferDeadlineStatusV1.Found, new DateOnly(2027, 1, 15), null, 0);

    /// <summary>The gate released an hour ago (the opening journal posted), its period open or not.</summary>
    public void Posted(bool periodOpen = true) => Gate = new FinanceOpeningJournalGateAnswerV1(FinanceOpeningJournalGateStatusV1.Posted,
        DateTimeOffset.UtcNow.AddHours(-1), new DateOnly(2026, 12, 31),
        periodOpen ? FinanceOpeningJournalPeriodStateV1.Open : FinanceOpeningJournalPeriodStateV1.NotOpen, null);

    /// <summary>A last day relative to today's Europe/Istanbul date (days ≥ 0: not passed; &lt; 0: passed).</summary>
    /// <param name="settingsVersion">The Settings policy version the answer names (ASSUMPTION-GECDEVIR-1; 0 = decided default).</param>
    public void LastDayFromToday(int days, long settingsVersion = 0)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        Deadline = new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Found, today.AddDays(days), null,
            settingsVersion);
    }

    /// <summary>ASSUMPTION-GECDEVIR-6 race: after this many more gate reads the opening journal is posted (an hour ago).</summary>
    public int? PostAfterReads { get; set; }

    Task<FinanceOpeningJournalGateAnswerV1> IFinanceOpeningJournalGateReadPortV1.ReadAsync(Guid companyId,
        CancellationToken cancellationToken)
    {
        if (PostAfterReads is { } left)
        {
            if (left <= 0)
            {
                PostAfterReads = null;
                Posted();
            }
            else
            {
                PostAfterReads = left - 1;
            }
        }

        return Task.FromResult(Gate);
    }

    Task<FinanceOpeningLateTransferDeadlineAnswerV1> IFinanceOpeningLateTransferDeadlineReadPortV1.ReadAsync(Guid companyId,
        CancellationToken cancellationToken) => Task.FromResult(Deadline);
}
