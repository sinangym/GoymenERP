namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D142: one expense claim ("masraf beyanı") of one employee in one currency. The header carries the state and
/// the version (the concurrency token); its lines live in <see cref="FinanceExpenseClaimLineRow"/> under the revision the
/// header names (<see cref="LinesRevision"/>): a revision writes a new set of lines, nothing is ever deleted.
/// <see cref="EmployeeUserId"/> keeps the ERP user linked to the employee when the claim was last saved, for the decision's
/// maker≠checker check.
/// </summary>
internal sealed class FinanceExpenseClaimRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public long LinesRevision { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid? EmployeeUserId { get; set; }
    public Guid CurrencyId { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Status { get; set; }
    public string TotalText { get; set; } = string.Empty;
    public string PreparedBy { get; set; } = string.Empty;
    public DateTimeOffset PreparedAtUtc { get; set; }
    public string LastSavedBy { get; set; } = string.Empty;
    public DateTimeOffset LastSavedAtUtc { get; set; }
    public string? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public string? WithdrawnBy { get; set; }
    public DateTimeOffset? WithdrawnAtUtc { get; set; }
    public string? WithdrawReason { get; set; }
    public string? FirstApprovedBy { get; set; }
    public DateTimeOffset? FirstApprovedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? RejectedBy { get; set; }
    public DateTimeOffset? RejectedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    /// <summary>The Settings approval policy the latest decision read (null: none configured, one step).</summary>
    public Guid? ApprovalPolicyId { get; set; }
    public long? ApprovalPolicyVersion { get; set; }
}

/// <summary>One immutable expense line of one claim revision, with the money profile its amount is exact at.</summary>
internal sealed class FinanceExpenseClaimLineRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ClaimId { get; set; }
    public long Revision { get; set; }
    public int LineNo { get; set; }
    public Guid ExpenseItemId { get; set; }
    public Guid CostCenterId { get; set; }
    public DateOnly SpentOn { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public Guid? ReceiptDocumentId { get; set; }
    public int? ReceiptVersionNo { get; set; }
    public string? ReceiptSha256 { get; set; }
}

/// <summary>The terminal answer of one expense claim command under its Idempotency-Key (replayed for the same key).</summary>
internal sealed class FinanceExpenseClaimCommandRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? ClaimId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal static class FinanceExpenseClaimStatuses
{
    public const int Draft = 0;
    public const int Submitted = 1;
    public const int Withdrawn = 2;
    public const int FirstApproved = 3;
    public const int Approved = 4;
    public const int Rejected = 5;
}
