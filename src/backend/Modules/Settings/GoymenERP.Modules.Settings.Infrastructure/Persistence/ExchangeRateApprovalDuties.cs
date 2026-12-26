using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// The published approval duties, latest first, as they stand on one day, and the one place that asks the rule for a pending rate. Besides
/// everybody who changed the rate, a person who published the duties while that rate was waiting is excluded, and so is whoever a changer of
/// the rate appointed meanwhile: nobody appoints an approver, or themselves, into a decision that is already open.
/// </summary>
internal sealed class ExchangeRateApprovalDuties(IReadOnlyList<ExchangeRateApprovalDutiesRow> versions, DateOnly today)
{
    public IReadOnlyList<ExchangeRateApprovalDutiesRow> Versions { get; } = versions;

    /// <summary>The latest publication, in force or not: what a new one follows and what a decision must still find when it is saved.</summary>
    public ExchangeRateApprovalDutiesRow? Latest => Versions.Count == 0 ? null : Versions[0];

    /// <summary>The assignment in force: the latest one, or the last permanent one once the latest was temporary and has ended.</summary>
    public ExchangeRateApprovalDutiesRow? Current { get; } = InForce(versions, today);

    /// <summary>The last permanent assignment: what a temporary one returns to and whose general duty may publish.</summary>
    public ExchangeRateApprovalDutiesRow? Permanent => Versions.FirstOrDefault(version => version.TemporaryUntil is null);

    public static async Task<ExchangeRateApprovalDuties> ReadAsync(SettingsDbContext database, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var versions = await database.ExchangeRateApprovalDuties.AsNoTracking().OrderByDescending(row => row.Version).ToArrayAsync(cancellationToken);
        return new ExchangeRateApprovalDuties(versions, SettingsBusinessDate.Today(timeProvider));
    }

    /// <param name="currencyCode">The waiting rate's currency; null: the waiting record is the day's full/half-day mark (FNS-D283).</param>
    public ExchangeRateApproverV1 Approver(ExchangeRateRows rows, DateOnly date, string? currencyCode, ExchangeRateRecordRow pending)
    {
        var changers = currencyCode is null ? rows.HalfDayMarkers(date) : rows.Changers(date, currencyCode);
        var meanwhile = Versions.Where(version => version.PublishedAtUtc >= pending.RecordedAtUtc).ToArray();
        var appointed = meanwhile.Where(version => changers.Any(changer => PublishersOf(version).Any(publisher => IndependentPersonV1.IsSame(changer, publisher))))
            .SelectMany(People).Except(People(InForce([.. Versions.Except(meanwhile)], SettingsBusinessDate.Of(pending.RecordedAtUtc))));
        return ExchangeRateApprovalRuleV1.Approver(Current?.FinanceApproverUserId, Current?.GeneralApproverUserId,
            [.. changers, .. meanwhile.SelectMany(PublishersOf), .. appointed.Select(person => person.ToString("D"))]);
    }

    private static ExchangeRateApprovalDutiesRow? InForce(IReadOnlyList<ExchangeRateApprovalDutiesRow> versions, DateOnly day) =>
        versions.Count > 0 && versions[0].TemporaryUntil < day ? versions.FirstOrDefault(version => version.TemporaryUntil is null)
            : versions.Count == 0 ? null : versions[0];

    /// <summary>Who chose the version's people: its publisher and, for a setup or recovery, who started it.</summary>
    private static string[] PublishersOf(ExchangeRateApprovalDutiesRow version) =>
        version.ProposedBy is { } proposer ? [version.PublishedBy, proposer] : [version.PublishedBy];

    private static Guid[] People(ExchangeRateApprovalDutiesRow? version) =>
        version is null ? [] : [version.FinanceApproverUserId, version.GeneralApproverUserId];
}
