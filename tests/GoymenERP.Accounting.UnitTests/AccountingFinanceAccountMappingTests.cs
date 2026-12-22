using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingPostingAccountMappingCodesV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: a Finance row names its exact account or item; a general cash, bank or expense row cannot be prepared.</summary>
public sealed class AccountingFinanceAccountMappingTests
{
    private static readonly Guid Account = Guid.Parse("a7800000-0000-4000-8000-000000000001");
    private static readonly Guid Cash = Guid.Parse("a7800000-0000-4000-8000-000000000002");
    private static readonly Guid Item = Guid.Parse("a7800000-0000-4000-8000-000000000003");
    private static readonly Guid Department = Guid.Parse("a7800000-0000-4000-8000-000000000004");

    [Fact]
    public void Two_cash_accounts_and_an_expense_item_with_and_without_a_department_are_separate_rows()
    {
        AccountingPostingAccountMappingRowRequestV1[] rows =
        [
            Row("treasury", "cash") with { TreasuryAccountId = Cash },
            Row("treasury", "cash") with { TreasuryAccountId = Item },
            Row("expense-item", "expense") with { ExpenseItemId = Item },
            Row("expense-item", "expense") with { ExpenseItemId = Item, CostCenterDepartmentId = Department },
            Row("customer-instrument", "finance-debit") with { LinePurpose = "InPortfolio-Collected" },
            Row("party-payment", "party"),
            Row("treasury", "card") with { TreasuryAccountId = Department },
        ];

        Assert.Null(AccountingPostingAccountMappingPayloadV1.Validate(rows, out var validated));
        Assert.Equal([Cash, Item, null, null, null, null, Department], validated.Select(row => row.TreasuryAccountId));
        Assert.Equal((Item, (Guid?)Department), (validated[3].ExpenseItemId!.Value, validated[3].CostCenterDepartmentId));
        Assert.Equal(Codes.DuplicateRow, AccountingPostingAccountMappingPayloadV1.Validate([rows[0], rows[0]], out _)!.Code);
    }

    public static TheoryData<AccountingPostingAccountMappingRowRequestV1, string, string> Refused => new()
    {
        { Row("treasury", "cash"), Codes.SelectorInvalid, "rows[0].treasuryAccountId" },
        { Row("treasury", "card"), Codes.SelectorInvalid, "rows[0].treasuryAccountId" },
        { Row("treasury", "cash") with { TreasuryAccountId = Guid.Empty }, Codes.SelectorInvalid, "rows[0].treasuryAccountId" },
        { Row("expense-item", "expense"), Codes.SelectorInvalid, "rows[0].expenseItemId" },
        { Row("expense-item", "expense") with { ExpenseItemId = Item, CostCenterDepartmentId = Guid.Empty }, Codes.SelectorInvalid, "rows[0].costCenterDepartmentId" },
        { Row("sales-invoice", "receivable") with { TreasuryAccountId = Cash }, Codes.SelectorInvalid, "rows[0].treasuryAccountId" },
        { Row("purchase-invoice", "expense") with { ExpenseItemId = Item }, Codes.SelectorInvalid, "rows[0].expenseItemId" },
        { Row("party-payment", "party") with { ItemType = "Steel" }, Codes.SelectorInvalid, "rows[0]" },
        { Row("given-instrument", "finance-credit"), Codes.SelectorInvalid, "rows[0].linePurpose" },
        { Row("party-offset", "finance-credit") with { LinePurpose = "x" }, Codes.SelectorInvalid, "rows[0].linePurpose" },
        { Row("treasury", "party") with { TreasuryAccountId = Cash }, Codes.KeyUnknown, "rows[0].mappingKey" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_general_or_mixed_finance_row_is_refused(AccountingPostingAccountMappingRowRequestV1 row, string code, string field) =>
        Assert.Equal(new AccountingPostingAccountMappingPayloadV1.Issue(code, field), AccountingPostingAccountMappingPayloadV1.Validate([row], out _));

    /// <summary>The rule planner and the mapping screen must speak of the same purposes and keys.</summary>
    [Theory]
    [InlineData(FinanceNormalJournalMappingKeysV1.Treasury, FinanceNormalJournalMappingKeysV1.Bank, FinanceNormalJournalMappingKeysV1.Cash)]
    [InlineData(FinanceNormalJournalMappingKeysV1.PartyBankReceipt, FinanceNormalJournalMappingKeysV1.Party, FinanceNormalJournalMappingKeysV1.PosCommission)]
    [InlineData(FinanceNormalJournalMappingKeysV1.ExpenseItem, FinanceNormalJournalMappingKeysV1.Expense, FinanceNormalJournalMappingKeysV1.Expense)]
    [InlineData(FinanceNormalJournalMappingKeysV1.CashExchange, FinanceNormalJournalMappingKeysV1.RealizedGain, FinanceNormalJournalMappingKeysV1.RealizedLoss)]
    [InlineData(FinanceNormalJournalMappingKeysV1.Credit, "principal", FinanceNormalJournalMappingKeysV1.AccruedTotal)]
    public void Every_question_of_the_rule_plan_can_be_mapped(string purpose, string first, string second) =>
        Assert.True(AccountingPostingAccountMappingKeysV1.IsAllowed(purpose, first) && AccountingPostingAccountMappingKeysV1.IsAllowed(purpose, second));

    private static AccountingPostingAccountMappingRowRequestV1 Row(string purpose, string key) => new(purpose, key, null, null, null, Account);
}
