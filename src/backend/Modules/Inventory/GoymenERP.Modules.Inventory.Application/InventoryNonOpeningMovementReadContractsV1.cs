using GoymenERP.Modules.Inventory.Domain.Opening;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// Q-19 (açılış muhasebe fişi, Şekil B): does the server-resolved company hold any stock movement that is not an opening
/// count (<see cref="OpeningCount.SourceKind"/>)? The opening journal is approved only before the first such movement.
/// Contract version 1.
/// </summary>
public static class InventoryNonOpeningMovementReadContractV1
{
    public const int Version = 1;

    /// <summary>The only movement source kind that counts as opening.</summary>
    public const string OpeningSourceKind = OpeningCount.SourceKind;
}

public enum InventoryNonOpeningMovementOutcomeV1
{
    Found = 1,

    /// <summary>No resolved company: nothing was read.</summary>
    Denied = 2,
}

/// <summary>
/// The owner answer. Found: <see cref="MovementCount"/> movements of another source kind (0 = only opening counts or none),
/// the earliest one's occurrence and source kind. Denied carries nothing.
/// </summary>
public sealed record InventoryNonOpeningMovementAnswerV1(
    InventoryNonOpeningMovementOutcomeV1 Outcome,
    Guid CompanyId,
    int MovementCount,
    DateTimeOffset? FirstOccurredAtUtc,
    string? FirstSourceKind)
{
    public int ContractVersion => InventoryNonOpeningMovementReadContractV1.Version;

    public static InventoryNonOpeningMovementAnswerV1 Denied() =>
        new(InventoryNonOpeningMovementOutcomeV1.Denied, Guid.Empty, 0, null, null);
}

/// <summary>
/// Read port V1, owned and implemented by Inventory. It reads only the server-resolved company's movements, untracked, and
/// writes nothing. It tells only whether such movements exist (no quantity or cost), so it measures no permission of its own:
/// the consumer (the Accounting opening approval) fences its own authority before and after.
/// </summary>
public interface IInventoryNonOpeningMovementReadPortV1
{
    Task<InventoryNonOpeningMovementAnswerV1> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Q-19 v2.4: a held opening-approval stock fence. While it is held no stock write of the company commits (a movement, a
/// balance, a cost pool or ledger row, a cost stamp, a transfer): its reads hold their locks. <see cref="Held"/> false means
/// nothing is held and the answers are not to be used. Disposing it releases the hold.
/// </summary>
public interface IInventoryOpeningApprovalStockFenceV1 : IAsyncDisposable
{
    bool Held { get; }

    InventoryNonOpeningMovementAnswerV1 Movements { get; }

    InventoryCompanyStockValueAnswerV1 StockValue { get; }
}

/// <summary>
/// Q-19 v2.4 port, owned and implemented by Inventory: hold the server-resolved company's stock writes for the Accounting
/// opening approval's save and read, under that hold, the non-opening movements and the current stock value (the same reads
/// as <see cref="IInventoryNonOpeningMovementReadPortV1"/> and <see cref="IInventoryCompanyStockValueReadPortV1"/>, the
/// latter with its own permission). Writes nothing. The consumer disposes it as soon as its own transaction ended.
/// </summary>
public interface IInventoryOpeningApprovalStockFencePortV1
{
    Task<IInventoryOpeningApprovalStockFenceV1> EnterAsync(CancellationToken cancellationToken = default);
}
