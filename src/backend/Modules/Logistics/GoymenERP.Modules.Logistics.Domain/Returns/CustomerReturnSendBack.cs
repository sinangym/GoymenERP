using GoymenERP.Modules.Logistics.Domain.Quantities;

namespace GoymenERP.Modules.Logistics.Domain.Returns;

public enum CustomerReturnSendBackStatus
{
    Recorded = 1,
    Cancelled = 2,
}

public static class CustomerReturnSendBackRuleCodesV1
{
    public const string ReturnNotRejected = "logistics_customer_return_send_back_not_rejected";
    public const string ExceedsRejected = "logistics_customer_return_send_back_exceeds_rejected";
    public const string AlreadyCancelled = "logistics_customer_return_send_back_already_cancelled";
}

/// <summary>
/// SAT-D546: one physical departure of refused return goods back to the customer. It creates no sale, invoice or account
/// movement and never touches free stock; a partial or repeated departure is a new document. A return that entered stock
/// (approved, then refused by the stock decision) names the Inventory movement; a return refused before entry has none.
/// </summary>
public sealed class CustomerReturnSendBack
{
    private CustomerReturnSendBack(Guid id, Guid companyId, Guid customerReturnId, Quantity quantity, int? pieceCount,
        string reason, string recordedBy, DateTimeOffset occurredAtUtc, DateTimeOffset recordedAtUtc, Guid? inventoryMovementId)
    {
        Id = id;
        CompanyId = companyId;
        CustomerReturnId = customerReturnId;
        Quantity = quantity;
        PieceCount = pieceCount;
        Reason = reason;
        RecordedBy = recordedBy;
        OccurredAtUtc = occurredAtUtc;
        RecordedAtUtc = recordedAtUtc;
        InventoryMovementId = inventoryMovementId;
        Status = CustomerReturnSendBackStatus.Recorded;
        Version = 1;
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public Guid CustomerReturnId { get; }
    public Quantity Quantity { get; }
    public int? PieceCount { get; }
    public string Reason { get; }
    public string RecordedBy { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public Guid? InventoryMovementId { get; }
    public CustomerReturnSendBackStatus Status { get; private set; }
    public long Version { get; private set; }
    public string? CancelledBy { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }

    /// <param name="source">The return the goods came back with.</param>
    /// <param name="earlier">Every earlier departure of the same return, cancelled ones included.</param>
    /// <param name="inventoryMovementId">Set exactly when the return entered stock; Inventory then bounds the quantity by its
    /// own refused balance.</param>
    public static CustomerReturnSendBack Record(Guid id, CustomerReturn source, IReadOnlyCollection<CustomerReturnSendBack> earlier,
        Quantity quantity, int? pieceCount, string reason, string actorId, DateTimeOffset occurredAtUtc, DateTimeOffset recordedAtUtc,
        Guid? inventoryMovementId)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(earlier);
        var enteredStock = source.Status == CustomerReturnStatus.Approved;
        if (!enteredStock && source.Status != CustomerReturnStatus.Rejected)
        {
            throw new CustomerReturnRuleException(CustomerReturnSendBackRuleCodesV1.ReturnNotRejected,
                "Yalniz reddedilmis iade mali musteriye geri gonderilebilir.");
        }

        if (id == Guid.Empty || string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(actorId)
            || enteredStock != (inventoryMovementId is { } movement && movement != Guid.Empty)
            || !enteredStock && inventoryMovementId is not null)
        {
            throw new ArgumentException("Geri gonderme bilgisi eksik veya gecersiz.");
        }

        source.Quantity.RequireSameUnit(quantity);
        if (quantity.IsZero || pieceCount is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity));
        }

        var sent = earlier.Where(item => item.Status == CustomerReturnSendBackStatus.Recorded).ToArray();
        if (quantity.Value > source.Quantity.Value - sent.Sum(item => item.Quantity.Value)
            || pieceCount is { } pieces && source.PieceCount is { } total && pieces > total - sent.Sum(item => item.PieceCount ?? 0))
        {
            throw new CustomerReturnRuleException(CustomerReturnSendBackRuleCodesV1.ExceedsRejected,
                "Geri gonderilen miktar reddedilen ve henuz gonderilmemis miktari asamaz.");
        }

        return new(id, source.CompanyId, source.Id, quantity, pieceCount, reason.Trim(), actorId.Trim(),
            occurredAtUtc.ToUniversalTime(), recordedAtUtc.ToUniversalTime(), inventoryMovementId);
    }

    /// <summary>Rebuilds a stored document; the bounds were enforced when it was recorded.</summary>
    public static CustomerReturnSendBack Restore(Guid id, Guid companyId, Guid customerReturnId, Quantity quantity, int? pieceCount,
        string reason, string recordedBy, DateTimeOffset occurredAtUtc, DateTimeOffset recordedAtUtc, Guid? inventoryMovementId) =>
        new(id, companyId, customerReturnId, quantity, pieceCount, reason, recordedBy, occurredAtUtc, recordedAtUtc, inventoryMovementId);

    public void Cancel(long expectedVersion, string actorId, string reason, DateTimeOffset at)
    {
        if (expectedVersion != Version) throw new CustomerReturnVersionConflictException(expectedVersion, Version);
        if (Status == CustomerReturnSendBackStatus.Cancelled)
        {
            throw new CustomerReturnRuleException(CustomerReturnSendBackRuleCodesV1.AlreadyCancelled,
                "Geri gonderme belgesi zaten iptal edilmis.");
        }

        if (string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Iptal nedeni ve iptal eden gerekir.");
        }

        Status = CustomerReturnSendBackStatus.Cancelled;
        CancelledBy = actorId.Trim();
        CancelledAtUtc = at.ToUniversalTime();
        CancellationReason = reason.Trim();
        Version++;
    }
}
