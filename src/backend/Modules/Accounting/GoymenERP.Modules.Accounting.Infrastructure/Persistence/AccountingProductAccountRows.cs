namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>A proposal and its decision. Only the decision fields and the status change after the insert.</summary>
internal abstract class AccountingTwoPersonRuleRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public required string Reason { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public Guid ProposedByUserId { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>KIM-D152: one product's account in one stock role from its first day on, optionally for one warehouse or branch.</summary>
internal sealed class AccountingProductAccountRuleRow : AccountingTwoPersonRuleRow, IAccountingTenantRow
{
    public Guid ProductId { get; set; }
    public required string Role { get; set; }
    public Guid? LocationId { get; set; }
    public Guid? BranchId { get; set; }
    public int Effect { get; set; }
    public Guid? AccountId { get; set; }
    public string? AccountCode { get; set; }
    public DateOnly ValidFrom { get; set; }
}

/// <summary>KIM-D153: whether an account takes movements, as two people of Accounting said it.</summary>
internal sealed class AccountingAccountPostingMarkRow : AccountingTwoPersonRuleRow, IAccountingTenantRow
{
    public Guid AccountId { get; set; }
    public required string AccountCode { get; set; }
    public bool IsClosed { get; set; }
}
