namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// FNS-D121: one IBAN on a cari card's list in one company. Immutable except the single deactivation step (version 1 → 2,
/// with who/when/why). No deletion; a corrected IBAN is a new row.
/// </summary>
internal sealed class CounterpartyPartyIbanRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartyId { get; set; }
    public long Version { get; set; }
    public string Iban { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public string AddedBy { get; set; } = string.Empty;
    public DateTimeOffset AddedAtUtc { get; set; }
    public string? DeactivatedBy { get; set; }
    public DateTimeOffset? DeactivatedAtUtc { get; set; }
    public string? DeactivationReason { get; set; }
}

internal sealed class CounterpartyPartyIbanCommandRow
{
    public Guid CompanyId { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string CommandName { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// KIM-D64 / CARI-DEC-004 (AG-034): a request to add or deactivate a cari IBAN. Pending at version 1; decided once (approved
/// or rejected) at version 2 by another person. No deletion.
/// </summary>
internal sealed class CounterpartyPartyIbanChangeRequestRow
{
    public const int AddAction = 1;
    public const int DeactivateAction = 2;
    public const int PendingStatus = 1;
    public const int ApprovedStatus = 2;
    public const int RejectedStatus = 3;

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartyId { get; set; }
    public int Action { get; set; }
    public Guid IbanId { get; set; }
    public string Iban { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Reason { get; set; }
    public long? TargetVersion { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public string RequestedBy { get; set; } = string.Empty;
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
}
