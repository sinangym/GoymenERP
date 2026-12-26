namespace GoymenERP.Modules.Inventory.Application;

/// <summary>What the owners of the card, the place and the tolerance said just before the store is called.</summary>
/// <param name="ToleranceSource">The profile and its version.</param>
public sealed record InventorySubcontractProcessingFactsV1(IReadOnlyDictionary<Guid, InventorySubcontractProcessingProductV1> Products,
    decimal TolerancePercent, string ToleranceSource);

public sealed record InventorySubcontractProcessingProductV1(string Code, string Name);

/// <summary>
/// The store of returned goods that a subcontractor processed; the caller measured identity, company and permission. <c>calculate</c> is
/// asked inside the transaction, with what is really there; it writes nothing.
/// </summary>
public interface IInventorySubcontractProcessingStoreV1
{
    Task<InventorySubcontractProcessingsV1> ReadSubcontractProcessingsAsync(Guid subcontractOrderId, string actorId, bool withCost,
        CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingSubcontractProcessingsAsync(string actorId, bool withCost,
        CancellationToken cancellationToken = default);

    /// <summary>The place the goods of a waiting return would enter; null when there is no such return.</summary>
    Task<Guid?> ReadWaitingSubcontractLocationAsync(Guid processingId, CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> RecordSubcontractProcessingAsync(RecordInventorySubcontractProcessingV1 request,
        InventorySubcontractProcessingFactsV1 facts, Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, bool withCost,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> DecideSubcontractProcessingAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventorySubcontractProcessingResultV1> ReverseSubcontractProcessingAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
        bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    /// <summary>Null when the same request was already carried out: nothing has to be calculated.</summary>
    Task<InventorySubcontractServiceCostResultV1> LinkSubcontractServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);
}

/// <summary>
/// KLN-D123: an invoiced service goes to the returns by the kilograms of goods that came back. Every part is cut to the kurus and the last
/// one takes what is left, so the parts always make the whole amount.
/// </summary>
public static class InventorySubcontractServiceSharesV1
{
    public static IReadOnlyList<decimal> Split(decimal netTl, IReadOnlyList<decimal> returnedKg)
    {
        ArgumentNullException.ThrowIfNull(returnedKg);
        if (netTl < 0m || returnedKg.Count == 0 || returnedKg.Any(kilograms => kilograms <= 0m))
            throw new ArgumentException("A service amount and returned goods are required.", nameof(returnedKg));
        var total = decimal.Round(netTl, 2, MidpointRounding.AwayFromZero);
        var all = returnedKg.Sum();
        var parts = returnedKg.Select(kilograms => decimal.Round(total * kilograms / all, 2, MidpointRounding.ToZero)).ToArray();
        parts[^1] = total - parts[..^1].Sum();
        return parts;
    }
}
