using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// P2-e3 (SINAN-CEVAP 7655514554 item 1, YOL-D115): the link between the open receivables file's <c>KarsiliksizEvrak</c> open item
/// and the opening bounced cheque / protested note of the same Cari account with the same serial number, currency and amount.
/// The link is resolved once, when the file is analysed, and stored on the batch line
/// (<see cref="FinanceOpenItemOpeningBatchLineRow.LinkedInstrumentId"/>); nothing re-matches serial numbers later.
/// <list type="bullet">
/// <item>Risk: the instrument's documentary risk (and its covering part) is its amount less what has been collected on the
/// linked item (the item's initial amount less its outstanding), never below zero — a collection allocated to the item lowers
/// the risk by the same amount, and a released allocation restores it. The item itself stays the receivable, counted once.</item>
/// <item>Closing: when the item's outstanding reaches zero the instrument steps to
/// <see cref="CustomerInstrumentStatus.DishonouredSettled"/> (it leaves the risk); when it rises again (a release) the instrument
/// steps back to its opening status. Each step is a recorded movement on the instrument's next version, written in the same save
/// as the item's change (<see cref="FinanceDbContext"/>), so the item's and the instrument's version fences decide any race.</item>
/// </list>
/// The same rule for a normal (non-opening) dishonoured cheque is proposed separately (next slice).
/// </summary>
internal static class FinanceDishonouredInstrumentLink
{
    internal const string SettledNote = "Karşılıksız evrak alacağı tamamen tahsil edildi; evrak riskten çıktı.";
    internal const string ReopenedNote = "Karşılıksız evrak alacağının tahsilatı geri alındı; evrak yeniden riskte.";

    private static readonly TimeZoneInfo? Istanbul = FindIstanbul();

    /// <summary>
    /// Per linked instrument (of <paramref name="instrumentIds"/>), what has been collected on its <c>KarsiliksizEvrak</c> item:
    /// the item's initial amount less its outstanding (exact text), or null when a linked item cannot be read.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, string>?> CollectedAsync(FinanceDbContext dbContext,
        IReadOnlyCollection<Guid> instrumentIds, CancellationToken cancellationToken)
    {
        if (instrumentIds.Count == 0) return new Dictionary<Guid, string>();
        var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var rows = await (
                from line in dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                join item in dbContext.OpenItems.AsNoTracking() on line.OpenItemId equals item.Id
                where line.LinkedInstrumentId != null && !line.Released && instrumentIds.Contains(line.LinkedInstrumentId!.Value)
                    && item.SourceKind == kind
                select new { InstrumentId = line.LinkedInstrumentId!.Value, item.OriginalAmountText, item.OutstandingAmountText })
            .ToListAsync(cancellationToken);
        var collected = new Dictionary<Guid, string>();
        foreach (var row in rows)
        {
            if (!FinanceExactDecimalText.TryParsePositive(row.OriginalAmountText, out var original)
                || !FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var outstanding)
                || outstanding.CompareTo(original) > 0 || !collected.TryAdd(row.InstrumentId, original.Subtract(outstanding).Text))
            {
                return null;
            }
        }

        return collected;
    }

    /// <summary>The instrument's remaining documentary amount: its amount less the collected part, never below zero.</summary>
    internal static bool TryRemaining(string amountText, string? collectedText, out FinanceExactDecimalText remaining)
    {
        remaining = default;
        if (!FinanceExactDecimalText.TryParsePositive(amountText, out var amount)) return false;
        if (collectedText is null)
        {
            remaining = amount;
            return true;
        }

        if (!FinanceExactDecimalText.TryParseNonNegative(collectedText, out var collected)) return false;
        remaining = amount.CompareTo(collected) > 0 ? amount.Subtract(collected) : amount.Subtract(amount);
        return true;
    }

    /// <summary>
    /// Called by <see cref="FinanceDbContext"/> before every save: for each tracked <c>KarsiliksizEvrak</c> item whose outstanding
    /// changed, steps its linked opening instrument to <see cref="CustomerInstrumentStatus.DishonouredSettled"/> at zero, or back
    /// to its opening status above zero. Idempotent: an instrument already in the target status is left alone.
    /// </summary>
    internal static async Task SyncAsync(FinanceDbContext dbContext, CancellationToken cancellationToken)
    {
        var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var changed = dbContext.ChangeTracker.Entries<FinanceOpenItemRow>()
            .Where(entry => entry.State == EntityState.Modified && entry.Entity.SourceKind == kind
                && entry.Property(row => row.OutstandingAmountText).IsModified)
            .Select(entry => entry.Entity).ToList();
        if (changed.Count == 0) return;

        var itemIds = changed.Select(item => item.Id).ToList();
        var links = await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .Where(line => itemIds.Contains(line.OpenItemId) && !line.Released && line.LinkedInstrumentId != null)
            .Select(line => new { line.OpenItemId, InstrumentId = line.LinkedInstrumentId!.Value })
            .ToListAsync(cancellationToken);
        foreach (var link in links)
        {
            var item = changed.Single(row => row.Id == link.OpenItemId);
            var instrument = dbContext.CustomerInstruments.Local.FirstOrDefault(row => row.Id == link.InstrumentId)
                ?? await dbContext.CustomerInstruments.SingleOrDefaultAsync(row => row.Id == link.InstrumentId, cancellationToken);
            if (instrument is null || instrument.CompanyId != item.CompanyId
                || instrument.OpeningStatus is not ((int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested)
                || dbContext.Entry(instrument).State != EntityState.Unchanged)
            {
                continue;
            }

            var settled = FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding) && outstanding.IsZero;
            int to;
            if (settled && instrument.Status == instrument.OpeningStatus) to = (int)CustomerInstrumentStatus.DishonouredSettled;
            else if (!settled && instrument.Status == (int)CustomerInstrumentStatus.DishonouredSettled) to = instrument.OpeningStatus.Value;
            else continue;

            var from = instrument.Status;
            var day = BusinessDay(item.UpdatedAtUtc);
            var occurredOn = day > instrument.StatusChangedOn ? day : instrument.StatusChangedOn;
            instrument.Status = to;
            instrument.Version = checked(instrument.Version + 1);
            instrument.StatusChangedOn = occurredOn;
            instrument.UpdatedBy = item.UpdatedBy;
            instrument.UpdatedAtUtc = item.UpdatedAtUtc;
            dbContext.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = instrument.CompanyId, InstrumentId = instrument.Id, Version = instrument.Version,
                FromStatus = from, ToStatus = to, OccurredOn = occurredOn,
                Note = to == (int)CustomerInstrumentStatus.DishonouredSettled ? SettledNote : ReopenedNote,
                RecordedBy = item.UpdatedBy, RecordedAtUtc = item.UpdatedAtUtc,
                // The step belongs to the item's change: its version names the allocation, offset or release that moved it.
                CorrelationId = $"open-item:{item.Id:N}:v{item.Version}",
            });
        }
    }

    /// <summary>The Europe/Istanbul business day of an instant (UTC when the zone is not installed).</summary>
    internal static DateOnly BusinessDay(DateTimeOffset instant) =>
        DateOnly.FromDateTime(Istanbul is null ? instant.UtcDateTime : TimeZoneInfo.ConvertTime(instant, Istanbul).DateTime);

    private static TimeZoneInfo? FindIstanbul()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }
}
