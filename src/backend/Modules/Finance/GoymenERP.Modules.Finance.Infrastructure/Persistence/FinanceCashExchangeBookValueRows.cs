namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

internal sealed class CashExchangeBookValueProposalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public string TransferSourceJson { get; set; } = string.Empty;
    public string TransferSourceHash { get; set; } = string.Empty;
    public string PreparationJson { get; set; } = string.Empty;
    public string PreparedBy { get; set; } = string.Empty;
    public DateTimeOffset PreparedAtUtc { get; set; }
}

internal sealed class CashExchangeBookValueDecisionRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ProposalId { get; set; }
    public Guid TransferId { get; set; }
    public bool Approved { get; set; }
    public string PreparedBy { get; set; } = string.Empty;
    public string DecidedBy { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string? Reason { get; set; }
}

/// <summary>
/// FNS-D221/D223: the counter record of an APPROVED book value whose exchange was rejected. It is written in the save of
/// the rejection (its reversal) and names that decision; the approved proposal and its decision stay as they are (never
/// deleted or changed). Append-only, at most one per transfer (only one approved book value exists per transfer).
/// </summary>
internal sealed class CashExchangeBookValueReversalRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ProposalId { get; set; }
    public Guid TransferId { get; set; }
    public Guid TransferDecisionId { get; set; }
    public DateOnly ReversalOccurredOn { get; set; }
    public string ReversedBy { get; set; } = string.Empty;
    public DateTimeOffset ReversedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

internal sealed class CashExchangeBookValueCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string Command { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
}
