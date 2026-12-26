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
/// FNS-D223/D226: what the rejection of an exchange did to its book value, written in the save of that rejection (its
/// reversal) and naming it. <see cref="BookValueApproved"/> true: the counter record of the APPROVED book value (the
/// approved proposal and its decision stay as they are). False: the closure of the PENDING proposal, whose own decision
/// row ("işlem reddedildi") the same save wrote. Append-only, at most one per transfer: a transfer has at most one
/// approved book value or one pending proposal, never both.
/// </summary>
internal sealed class CashExchangeBookValueReversalRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ProposalId { get; set; }
    public Guid TransferId { get; set; }
    public Guid TransferDecisionId { get; set; }

    /// <summary>Always <see cref="CashTransferDecisions.Rejected"/>; part of the composite key to the virman decision.</summary>
    public int TransferDecision { get; set; } = CashTransferDecisions.Rejected;

    /// <summary>Part of the composite key to the book value decision: approved (countered) or rejected (closed).</summary>
    public bool BookValueApproved { get; set; }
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
