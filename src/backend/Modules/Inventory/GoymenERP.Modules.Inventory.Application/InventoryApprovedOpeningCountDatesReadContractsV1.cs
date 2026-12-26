namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// Q-19 küçük paket (a): the counted-on dates of the server-resolved company's APPROVED opening-count batches, so the
/// Accounting opening journal state can show a batch whose date differs from the approved opening cutoff date. Contract
/// version 1. Dates only: no quantity, cost or line.
/// </summary>
public static class InventoryApprovedOpeningCountDatesReadContractV1
{
    public const int Version = 1;
}

public enum InventoryApprovedOpeningCountDatesOutcomeV1
{
    Found = 1,

    /// <summary>No resolved company: nothing was read.</summary>
    Denied = 2,
}

/// <summary>One approved opening-count batch and the business date it was counted on.</summary>
public sealed record InventoryApprovedOpeningCountDateV1(Guid BatchId, DateOnly CountedOn);

/// <summary>Found: every approved batch of <see cref="CompanyId"/> (empty when none), ordered by date then id.</summary>
public sealed record InventoryApprovedOpeningCountDatesAnswerV1(
    InventoryApprovedOpeningCountDatesOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<InventoryApprovedOpeningCountDateV1> Batches)
{
    public int ContractVersion => InventoryApprovedOpeningCountDatesReadContractV1.Version;

    public static InventoryApprovedOpeningCountDatesAnswerV1 Denied() =>
        new(InventoryApprovedOpeningCountDatesOutcomeV1.Denied, Guid.Empty, []);
}

/// <summary>
/// Read port V1, owned and implemented by Inventory. It reads only the server-resolved company's batches, untracked, and
/// writes nothing. It tells dates only, so it measures no permission of its own: the consumer (the Accounting opening
/// journal state) measures its own authority before and after.
/// </summary>
public interface IInventoryApprovedOpeningCountDatesReadPortV1
{
    Task<InventoryApprovedOpeningCountDatesAnswerV1> ReadAsync(CancellationToken cancellationToken = default);
}
