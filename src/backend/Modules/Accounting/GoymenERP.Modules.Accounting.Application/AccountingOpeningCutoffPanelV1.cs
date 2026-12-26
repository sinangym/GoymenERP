namespace GoymenERP.Modules.Accounting.Application;

/// <summary>Where a date compared with the approved opening cutoff date comes from (Q-19 küçük paket (a)).</summary>
public static class AccountingOpeningCutoffSourcesV1
{
    /// <summary>A pending opening journal draft (its accounting date).</summary>
    public const string OpeningDraft = "OpeningDraft";

    /// <summary>A posted opening journal (its accounting date).</summary>
    public const string OpeningJournal = "OpeningJournal";

    /// <summary>An approved Inventory opening-count batch (its counted-on date).</summary>
    public const string InventoryOpeningCount = "InventoryOpeningCount";

    /// <summary>A Finance opening batch (its as-of date). Finance exposes no read port for it yet: always Unavailable.</summary>
    public const string FinanceOpeningBatch = "FinanceOpeningBatch";
}

public static class AccountingOpeningCutoffRowStatusesV1
{
    /// <summary>The source's date differs from the approved cutoff date.</summary>
    public const string Mismatch = "Mismatch";

    /// <summary>The source's dates could not be read; never read as "no difference".</summary>
    public const string Unavailable = "Unavailable";
}

/// <summary>
/// One row of the opening journal state's date check: <see cref="Source"/> (<see cref="AccountingOpeningCutoffSourcesV1"/>)
/// and its record (<see cref="SourceId"/>, null for an Unavailable source), the record's currency when it has one, its
/// <see cref="Date"/> and <see cref="Status"/>.
/// </summary>
public sealed record AccountingOpeningCutoffMismatchV1(string Source, Guid? SourceId, Guid? CurrencyId, DateOnly? Date,
    string Status);

/// <summary>
/// The approved opening cutoff date (<see cref="CutoffDate"/>, null while none is approved) and a waiting change
/// (<see cref="PendingCutoffDate"/>), with every compared date that differs from it and every source that could not be read.
/// Without an approved date nothing is compared (the opening approval refuses then).
/// </summary>
public sealed record AccountingOpeningCutoffPanelV1(DateOnly? CutoffDate, DateOnly? PendingCutoffDate,
    IReadOnlyList<AccountingOpeningCutoffMismatchV1> Rows)
{
    /// <summary>A pure projection; no date is computed or assumed.</summary>
    public static AccountingOpeningCutoffPanelV1 Build(
        AccountingOpeningCutoffRecordV1? cutoff,
        IEnumerable<AccountingOpeningJournalPostedRowV1> posted,
        IEnumerable<AccountingOpeningJournalPendingRowV1> pending,
        AccountingOpeningCountDatesAnswerV1? inventory)
    {
        ArgumentNullException.ThrowIfNull(posted);
        ArgumentNullException.ThrowIfNull(pending);
        var approved = AccountingOpeningCutoffRulesV1.Effective(cutoff);
        var waiting = cutoff?.Status == AccountingOpeningCutoffStatusesV1.Proposed ? cutoff.ProposedCutoffDate : (DateOnly?)null;
        if (approved is not { } date)
        {
            return new AccountingOpeningCutoffPanelV1(null, waiting, []);
        }

        var rows = new List<AccountingOpeningCutoffMismatchV1>();
        rows.AddRange(posted.Where(row => row.AccountingDate != date).OrderBy(row => row.JournalId)
            .Select(row => new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.OpeningJournal, row.JournalId,
                row.CurrencyId, row.AccountingDate, AccountingOpeningCutoffRowStatusesV1.Mismatch)));
        rows.AddRange(pending.Where(row => row.AccountingDate != date).OrderBy(row => row.DraftId)
            .Select(row => new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.OpeningDraft, row.DraftId,
                row.CurrencyId, row.AccountingDate, AccountingOpeningCutoffRowStatusesV1.Mismatch)));
        if (inventory is not { Known: true })
        {
            rows.Add(new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.InventoryOpeningCount, null, null,
                null, AccountingOpeningCutoffRowStatusesV1.Unavailable));
        }
        else
        {
            rows.AddRange(inventory.Batches.Where(batch => batch.CountedOn != date)
                .OrderBy(batch => batch.CountedOn).ThenBy(batch => batch.BatchId)
                .Select(batch => new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.InventoryOpeningCount,
                    batch.BatchId, null, batch.CountedOn, AccountingOpeningCutoffRowStatusesV1.Mismatch)));
        }

        // Finance exposes no read port of its opening batches' as-of dates yet (open item): "Finans açılış tarihleri
        // okunamadı" until it does. Never read as "no difference".
        rows.Add(new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.FinanceOpeningBatch, null, null, null,
            AccountingOpeningCutoffRowStatusesV1.Unavailable));
        return new AccountingOpeningCutoffPanelV1(date, waiting, rows);
    }
}

/// <summary>One approved Inventory opening-count batch and the date it was counted on.</summary>
public sealed record AccountingOpeningCountDateV1(Guid BatchId, DateOnly CountedOn);

/// <summary>Inventory's approved opening-count dates; <see cref="Known"/> false when Inventory could not tell.</summary>
public sealed record AccountingOpeningCountDatesAnswerV1(bool Known, IReadOnlyList<AccountingOpeningCountDateV1> Batches)
{
    public static AccountingOpeningCountDatesAnswerV1 Unknown { get; } = new(false, []);
}

/// <summary>
/// Consumer port: the approved opening-count batches' counted-on dates, through a host adapter over Inventory's
/// <c>IInventoryApprovedOpeningCountDatesReadPortV1</c>; Accounting reads no Inventory table. Dates only.
/// </summary>
public interface IAccountingOpeningCountDatesPortV1
{
    Task<AccountingOpeningCountDatesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}
