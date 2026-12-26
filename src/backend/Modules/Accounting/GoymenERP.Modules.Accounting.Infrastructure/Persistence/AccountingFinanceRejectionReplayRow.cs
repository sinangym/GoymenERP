namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S9b / FNS-D227/D229: how far Accounting re-read Finance's outbox (<c>finance.outbox.v1</c>) for rejection events that
/// were stored before their consumer was registered. <see cref="Position"/> is the source's own opaque position of the last
/// page handled; <see cref="CompletedAtUtc"/> is set once the first pass reached the end of the outbox. Counts are
/// observations of the passes (a page re-read after a crash counts again); the rejection rows themselves are the record.
/// </summary>
internal sealed class AccountingFinanceRejectionReplayRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public string? Position { get; set; }
    public int ReadCount { get; set; }
    public int HandledCount { get; set; }
    public int RefusedCount { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
