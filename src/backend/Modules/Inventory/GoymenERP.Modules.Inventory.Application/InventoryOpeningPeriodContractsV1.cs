namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The opening period as Inventory reads it. Anything but <see cref="Open"/> refuses an opening write.</summary>
public enum InventoryOpeningPeriodStateV1
{
    Unavailable = 0,
    Open = 1,
    Closed = 2,
}

/// <summary>The period's state and the owner's version text of it (required when Open or Closed).</summary>
public sealed record InventoryOpeningPeriodAnswerV1(InventoryOpeningPeriodStateV1 State, string? Version)
{
    public static InventoryOpeningPeriodAnswerV1 NotAvailable { get; } = new(InventoryOpeningPeriodStateV1.Unavailable, null);
}

/// <summary>
/// The consumer side of the company opening period (owner: Settings, the same company policy key Finance reads, FNS-D23).
/// Inventory declares it; the host answers it from Settings (<c>SettingsInventoryOpeningPeriodReader</c>). It carries no
/// authority (the opening commands fence before and after it), reads only the server-resolved company and never guesses
/// "open": an implementation that cannot answer returns <see cref="InventoryOpeningPeriodAnswerV1.NotAvailable"/>. Until a
/// reader is registered the commands refuse (fail-closed). Settings holds no opening date or cut-off, so only the open or
/// closed state is checked; no date rule is derived from it.
/// </summary>
public interface IInventoryOpeningPeriodReaderV1
{
    Task<InventoryOpeningPeriodAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken);
}
