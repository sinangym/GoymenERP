namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// İP-15 (C's posting account mapping screen): one read-only list of the Settings dimensions an expense mapping keeps — the
/// departments (top level of the cost centers, FNS-D145) and the expense items (the Settings ExpenseType list, FNS-D51) — both
/// active and inactive, each by code. The ids are the same ids the expense events carry (costCenterDepartmentId, expenseItemId).
/// Read under <see cref="AccountingPostingAccountMappingPermissionNamesV1.Read"/>; no Finance or Settings permission is asked.
/// </summary>
public sealed record AccountingExpenseDimensionsViewV1(
    Guid CompanyId,
    IReadOnlyList<AccountingExpenseDimensionV1> Departments,
    IReadOnlyList<AccountingExpenseDimensionV1> ExpenseItems);

/// <summary>One department or expense item; <c>IsActive</c> false: shown on an old mapping, never offered for a new one.</summary>
public sealed record AccountingExpenseDimensionV1(Guid Id, string Code, string Name, bool IsActive);
