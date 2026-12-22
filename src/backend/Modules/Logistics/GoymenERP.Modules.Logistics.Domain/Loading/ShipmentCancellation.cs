namespace GoymenERP.Modules.Logistics.Domain.Loading;

public enum ShipmentCancellationStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>AG-081: what the approver verified. A definite shipment is recorded once the goods have left, so stock comes back only
/// after somebody states when and by which record the goods were found to be back.</summary>
public sealed record ShipmentReturnEvidence(DateOnly VerifiedOn, string Reference);

/// <summary>AG-081: the official cancellation of the dispatch document, required when an e-dispatch number was recorded. The system
/// records it only; nothing is sent to the tax authority.</summary>
public sealed record OfficialDispatchCancellationDocument(string Number, DateOnly IssuedOn);

/// <summary>AG-081: one request to cancel a whole definite shipment, decided by a different person. Nothing is deleted.</summary>
public sealed class ShipmentCancellation
{
    public const int ReasonMaximumLength = 500;
    public const int ReferenceMaximumLength = 128;

    private ShipmentCancellation(Guid id, Guid companyId, Guid instructionId, Guid shipmentId, string reason, string requestedBy,
        DateTimeOffset requestedAtUtc)
    {
        Id = Identity.Require(id, nameof(id));
        CompanyId = Identity.Require(companyId, nameof(companyId));
        LoadingInstructionId = Identity.Require(instructionId, nameof(instructionId));
        ShipmentId = Identity.Require(shipmentId, nameof(shipmentId));
        Reason = Text(reason, ReasonMaximumLength, nameof(reason));
        RequestedBy = Text(requestedBy, ReferenceMaximumLength, nameof(requestedBy));
        RequestedAtUtc = requestedAtUtc.ToUniversalTime();
        Status = ShipmentCancellationStatus.Pending;
        Version = 1;
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public Guid LoadingInstructionId { get; }
    public Guid ShipmentId { get; }
    public string Reason { get; }
    public string RequestedBy { get; }
    public DateTimeOffset RequestedAtUtc { get; }
    public ShipmentCancellationStatus Status { get; private set; }
    public long Version { get; private set; }
    public string? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }
    public ShipmentReturnEvidence? Return { get; private set; }
    public OfficialDispatchCancellationDocument? OfficialDocument { get; private set; }
    public Guid? InventoryMovementId { get; private set; }

    public static ShipmentCancellation Request(Guid id, Guid companyId, Guid instructionId, Guid shipmentId, string reason,
        string requestedBy, DateTimeOffset now) => new(id, companyId, instructionId, shipmentId, reason, requestedBy, now);

    /// <summary>Restores a stored record; only the persistence store calls this.</summary>
    public static ShipmentCancellation Restore(Guid id, Guid companyId, Guid instructionId, Guid shipmentId, string reason,
        string requestedBy, DateTimeOffset requestedAtUtc, ShipmentCancellationStatus status, long version, string? decidedBy,
        DateTimeOffset? decidedAtUtc, string? note, ShipmentReturnEvidence? goodsReturn,
        OfficialDispatchCancellationDocument? officialDocument, Guid? inventoryMovementId) =>
        new(id, companyId, instructionId, shipmentId, reason, requestedBy, requestedAtUtc)
        {
            Status = status, Version = version, DecidedBy = decidedBy, DecidedAtUtc = decidedAtUtc, DecisionNote = note,
            Return = goodsReturn, OfficialDocument = officialDocument, InventoryMovementId = inventoryMovementId,
        };

    /// <summary>The version and the maker-checker rule, checkable before any stock or document read.</summary>
    public void RequireDecision(long expectedVersion, string actorId)
    {
        if (expectedVersion != Version)
        {
            throw new LogisticsVersionConflictException(expectedVersion, Version);
        }

        if (Status != ShipmentCancellationStatus.Pending)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelNotPending, "Bu iptal talebi zaten karara bağlandı.");
        }

        if (string.Equals(Text(actorId, ReferenceMaximumLength, nameof(actorId)), RequestedBy, StringComparison.Ordinal))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelOwnDecision, "Talep eden kendi talebine karar veremez.");
        }
    }

    public void Approve(long expectedVersion, string actorId, ShipmentReturnEvidence? goodsReturn,
        OfficialDispatchCancellationDocument? officialDocument, bool officialDocumentRequired, Guid inventoryMovementId,
        DateTimeOffset now, string? note)
    {
        RequireDecision(expectedVersion, actorId);
        if (goodsReturn is null || goodsReturn.VerifiedOn > DateOnly.FromDateTime(now.UtcDateTime.AddHours(3)))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelReturnNotVerified,
                "Malın geri döndüğü doğrulanmadan sevk iptali onaylanamaz.");
        }

        if (officialDocumentRequired && officialDocument is null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelOfficialDocumentRequired,
                "e-İrsaliye numarası kayıtlı sevk için resmi iptal belgesinin numarası ve tarihi gerekir.");
        }

        Return = goodsReturn with { Reference = Text(goodsReturn.Reference, ReferenceMaximumLength, nameof(goodsReturn)) };
        OfficialDocument = officialDocument is null ? null
            : officialDocument with { Number = Text(officialDocument.Number, ReferenceMaximumLength, nameof(officialDocument)) };
        InventoryMovementId = Identity.Require(inventoryMovementId, nameof(inventoryMovementId));
        Decide(ShipmentCancellationStatus.Approved, actorId, now, note);
    }

    public void Reject(long expectedVersion, string actorId, DateTimeOffset now, string? note)
    {
        RequireDecision(expectedVersion, actorId);
        Decide(ShipmentCancellationStatus.Rejected, actorId, now, note);
    }

    private void Decide(ShipmentCancellationStatus status, string actorId, DateTimeOffset now, string? note)
    {
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : Text(note, ReasonMaximumLength, nameof(note));
        Status = status;
        DecidedBy = actorId.Trim();
        DecidedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
    }

    private static string Text(string value, int maximum, string name) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= maximum ? value.Trim()
            : throw new ArgumentException("Alan boş olamaz ve izin verilen uzunluğu aşamaz.", name);
}
