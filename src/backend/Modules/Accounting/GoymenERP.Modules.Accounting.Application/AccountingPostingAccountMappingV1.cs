using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Accounting.Application;

// B-04a (Sinan, #66 6707619685): invoice finalization creates a DRAFT voucher whose accounts are NOT hard-coded
// but mapped in Settings ("Ayarlar") per product type. This file is the Accounting-owned, versioned and
// maker-checker activated mapping catalog that holds those choices. It deliberately chooses none of them:
// how 150/153 is told apart (item type or line purpose), service purchases and the export flag are open
// (NEEDS-SINAN #66 6707675903), so every one of them is an optional selector a company configures, and a
// question no row answers is an explicit "unmapped", never a guessed account.
// Sinan #66 6707864938 then chose how a company fills it: 150/153 by the purchase LINE PURPOSE (production input /
// resale), service purchases to the expense key (770), scrap sales to revenue with an ItemType selector, 601 by
// the invoice's export scenario (IsExport) and 391/191 optionally per VAT rate (VatRateCode). Those are DATA rows
// of a version, not code: the catalog keeps every selector optional and outranks none of them.

public enum AccountingPostingAccountMappingStatusV1
{
    Prepared = 1,
    Active = 2,
    Superseded = 3,
}

/// <summary>The posting purposes a mapping row may serve. Exact, ordinal, lower-case text.</summary>
public static class AccountingPostingAccountMappingPurposesV1
{
    public const string SalesInvoice = "sales-invoice";
    public const string PurchaseInvoice = "purchase-invoice";
    public const string CostOfGoodsSold = "cost-of-goods-sold";

    // AG-078: Finance documents. Treasury and ExpenseItem rows answer only for the exact account or item they name.
    public const string Treasury = "treasury";
    public const string ExpenseItem = "expense-item";
    public const string PartyBankReceipt = "party-bank-receipt";
    public const string PartyCashReceipt = "party-cash-receipt";
    public const string PartyPayment = "party-payment";
    public const string CashExchange = "cash-exchange";
    public const string Credit = "credit";
    public const string EmployeeAdvance = "employee-advance";
    public const string PartyOffset = "party-offset";

    /// <summary>FNS-D150: the advance accounts of customers and suppliers and the party accounts an advance closes.</summary>
    public const string PartyAdvance = "party-advance";

    /// <summary>FNS-D249: the receivable a rejected expense payment opens; the accountant names it.</summary>
    public const string RejectedExpense = "rejected-expense";

    /// <summary>SAT-D319: the accountant chooses both accounts; without them a weighing difference waits.</summary>
    public const string WeighingDifference = AccountingWeighingDifferenceVoucherPlanV1.Purpose;
    /// <summary>KIM-D152: the stock account of a product group in one role; only <see cref="IAccountingProductAccountReaderV1"/> answers it.</summary>
    public const string ProductStock = "product-stock";

    /// <summary>The accounts of a production close; scrap value and scrap expense are two rows the accountant fills apart.</summary>
    public const string ProductionCost = "production-cost";
    public const string CustomerInstrument = "customer-instrument";
    public const string GivenInstrument = "given-instrument";

    public static IReadOnlyList<string> All { get; } = [SalesInvoice, PurchaseInvoice, CostOfGoodsSold, Treasury, ExpenseItem,
        PartyBankReceipt, PartyCashReceipt, PartyPayment, CashExchange, Credit, EmployeeAdvance, PartyOffset, CustomerInstrument, GivenInstrument, WeighingDifference,
        PartyAdvance, RejectedExpense, ProductStock, ProductionCost];

    public static bool IsKnown(string? purpose) => purpose is not null && All.Contains(purpose, StringComparer.Ordinal);

    /// <summary>A Finance purpose takes no invoice selector; an instrument alone names its status step as the line purpose.</summary>
    public static bool IsFinance(string? purpose) => IsKnown(purpose) && purpose is not (SalesInvoice or PurchaseInvoice or CostOfGoodsSold);

    public static bool IsInstrument(string? purpose) => purpose is CustomerInstrument or GivenInstrument;
}

/// <summary>
/// The mapping keys of each purpose (B-04: sales receivable/revenue/output VAT; purchases payable,
/// inventory, input VAT, purchase withholding and an expense key for whatever a company decides to
/// expense). A key names a role in the voucher, never an account number.
/// </summary>
public static class AccountingPostingAccountMappingKeysV1
{
    public const string Receivable = "receivable";
    public const string Revenue = "revenue";
    public const string VatOutput = "vat-output";

    /// <summary>
    /// The sales-side VAT withholding the buyer keeps (KLN-D12): its counter-account is open (NEEDS-SINAN
    /// #66 6707860683); the key only lets a company configure it, and with no row the line is unmapped.
    /// </summary>
    public const string WithholdingReceivable = "withholding-receivable";
    public const string Payable = "payable";
    public const string Inventory = "inventory";
    public const string VatInput = "vat-input";
    public const string WithholdingPayable = "withholding-payable";
    public const string Expense = "expense";
    // SAT-D419/D422: explicit Product COGS classification, never Steel/Scrap ItemType or purchase origin.
    public const string TradeGoods = "trade-goods";
    public const string Manufactured = "manufactured";

    public const string CustomerAdvance = "customer-advance";
    public const string SupplierAdvance = "supplier-advance";
    public const string CustomerReceivable = "customer-receivable";
    public const string SupplierPayable = "supplier-payable";

    public static IReadOnlyList<string> SalesInvoice { get; } = [Receivable, Revenue, VatOutput, WithholdingReceivable];

    public static IReadOnlyList<string> PurchaseInvoice { get; } =
        [Payable, Inventory, VatInput, WithholdingPayable, Expense];
    public static IReadOnlyList<string> CostOfGoodsSold { get; } = [TradeGoods, Manufactured];

    /// <summary>The keys that are asked under <see cref="AccountingPostingAccountMappingPurposesV1.PartyAdvance"/>, whatever the document kind is.</summary>
    public static bool IsAdvance(string? key) => key is CustomerAdvance or SupplierAdvance or CustomerReceivable or SupplierPayable;

    public static bool IsAllowed(string? purpose, string? key) => purpose switch
    {
        AccountingPostingAccountMappingPurposesV1.SalesInvoice =>
            key is Receivable or Revenue or VatOutput or WithholdingReceivable,
        AccountingPostingAccountMappingPurposesV1.PurchaseInvoice =>
            key is Payable or Inventory or VatInput or WithholdingPayable or Expense,
        AccountingPostingAccountMappingPurposesV1.CostOfGoodsSold => key is TradeGoods or Manufactured,
        AccountingPostingAccountMappingPurposesV1.Treasury => key is "cash" or "bank" or "card",
        AccountingPostingAccountMappingPurposesV1.ExpenseItem => key is Expense,
        AccountingPostingAccountMappingPurposesV1.PartyBankReceipt => key is "party" or "pos-commission",
        AccountingPostingAccountMappingPurposesV1.PartyCashReceipt or AccountingPostingAccountMappingPurposesV1.PartyPayment => key is "party",
        AccountingPostingAccountMappingPurposesV1.CashExchange => key is "realized-gain" or "realized-loss",
        AccountingPostingAccountMappingPurposesV1.Credit =>
            key is "principal" or "interest" or "bsmv" or "kkdf" or "commission" or "fee" or "vat" or "accrued-total",
        AccountingPostingAccountMappingPurposesV1.EmployeeAdvance => key is "employee-advance",
        AccountingPostingAccountMappingPurposesV1.PartyAdvance => IsAdvance(key),
        AccountingPostingAccountMappingPurposesV1.RejectedExpense => key is Inbox.AccountingRejectedExpenseReceivableV1.ReceivableKey,
        AccountingPostingAccountMappingPurposesV1.ProductStock => AccountingProductAccountRolesV1.IsKnown(key),
        AccountingPostingAccountMappingPurposesV1.ProductionCost => key is "material-expense" or "reflection" or "scrap-value" or "scrap-expense",
        AccountingPostingAccountMappingPurposesV1.WeighingDifference =>
            key is AccountingWeighingDifferenceVoucherPlanV1.StockKey or AccountingWeighingDifferenceVoucherPlanV1.CounterKey,
        AccountingPostingAccountMappingPurposesV1.PartyOffset or AccountingPostingAccountMappingPurposesV1.CustomerInstrument
            or AccountingPostingAccountMappingPurposesV1.GivenInstrument => key is "finance-debit" or "finance-credit",
        _ => false,
    };
}

public static class AccountingPostingAccountMappingCommandNamesV1
{
    public const string Prepare = "accounting.posting-account-mapping.prepare.v1";
    public const string Activate = "accounting.posting-account-mapping.activate.v1";
}

/// <summary>
/// Technical names only (B-04a). Central registration grants none of them to any role: who reads, prepares
/// or activates the mapping is a human grant decision.
/// </summary>
public static class AccountingPostingAccountMappingPermissionNamesV1
{
    public const string Read = "accounting.posting-mappings.read";
    public const string Prepare = "accounting.posting-mappings.prepare";
    public const string Activate = "accounting.posting-mappings.activate";

    public static IReadOnlyList<string> All { get; } = [Read, Prepare, Activate];
}

public static class AccountingPostingAccountMappingCodesV1
{
    public const string RowsRequired = "accounting_posting_mapping_rows_required";
    public const string RowLimitExceeded = "accounting_posting_mapping_row_limit_exceeded";
    public const string PurposeUnknown = "accounting_posting_mapping_purpose_unknown";
    public const string KeyUnknown = "accounting_posting_mapping_key_unknown";
    public const string SelectorInvalid = "accounting_posting_mapping_selector_invalid";
    public const string DuplicateRow = "accounting_posting_mapping_duplicate_row";
    public const string AccountUnknown = "accounting_posting_mapping_account_unknown";
    public const string AccountPlanUnavailable = "accounting_posting_mapping_account_plan_unavailable";
    public const string AccountNotInActivePlan = "accounting_posting_mapping_account_not_in_active_plan";
    /// <summary>KLN-D103: Sales publishes no export scenario yet, so an active row naming it would hold back every ordinary sale.</summary>
    public const string ExportScenarioNotPublished = "accounting_posting_mapping_export_scenario_not_published";
    public const string NotFound = "accounting_posting_mapping_not_found";
    public const string NotPrepared = "accounting_posting_mapping_not_prepared";
    public const string SelfActivation = "accounting_posting_mapping_self_activation";
    public const string SequenceConflict = "accounting_posting_mapping_sequence_conflict";

    /// <summary>The route-exact 422 codes of the prepare command.</summary>
    public static IReadOnlyList<string> PrepareUnprocessable { get; } =
    [
        RowsRequired, RowLimitExceeded, PurposeUnknown, KeyUnknown, SelectorInvalid, DuplicateRow, AccountUnknown,
    ];
}

/// <summary>Technical bounds of one version payload; they say nothing about which accounts a company uses.</summary>
public static class AccountingPostingAccountMappingLimitsV1
{
    public const int MaximumRows = 1_000;
    public const int MaximumSelectorLength = 64;
}

/// <summary>One requested row. Null selectors match only a question that leaves that dimension unknown.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingPostingAccountMappingRowRequestV1(
    string Purpose,
    string MappingKey,
    string? ItemType,
    string? LinePurpose,
    bool? IsExport,
    Guid AccountId,
    string? VatRateCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TreasuryAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExpenseItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CostCenterDepartmentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ProductFamilyId = null);

/// <summary>
/// The whole version payload. <see cref="ExpectedLatestMappingVersion"/> is the newest mapping version the
/// preparer saw (0 when none): another preparation in between is a recorded conflict, not a silent fork.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PrepareAccountingPostingAccountMappingRequestV1(
    long ExpectedLatestMappingVersion,
    DateOnly EffectiveFrom,
    IReadOnlyList<AccountingPostingAccountMappingRowRequestV1>? Rows);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ActivateAccountingPostingAccountMappingRequestV1(
    long ExpectedVersion,
    long ExpectedActiveMappingVersion);

/// <summary>A validated row as the store receives it.</summary>
public sealed record AccountingPostingAccountMappingDraftRowV1(
    string Purpose,
    string MappingKey,
    string? ItemType,
    string? LinePurpose,
    bool? IsExport,
    Guid AccountId,
    string? VatRateCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TreasuryAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExpenseItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CostCenterDepartmentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ProductFamilyId = null);

/// <summary>A stored row: the account code is the active plan's code frozen at preparation.</summary>
public sealed record AccountingPostingAccountMappingEntryV1(
    int LineNumber,
    string Purpose,
    string MappingKey,
    string? ItemType,
    string? LinePurpose,
    bool? IsExport,
    Guid AccountId,
    string AccountCode,
    string? VatRateCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TreasuryAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExpenseItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CostCenterDepartmentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ProductFamilyId = null);

public sealed record AccountingPostingAccountMappingRecordV1(
    Guid CompanyId,
    long MappingVersion,
    DateOnly EffectiveFrom,
    AccountingPostingAccountMappingStatusV1 Status,
    long Version,
    string AccountPlanSourceVersion,
    string AccountPlanSourceSha256,
    Guid PreparedByUserId,
    DateTimeOffset PreparedAtUtc,
    Guid? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    IReadOnlyList<AccountingPostingAccountMappingEntryV1> Rows);

public sealed record AccountingPostingAccountMappingRowViewV1(
    string Purpose,
    string MappingKey,
    string? ItemType,
    string? LinePurpose,
    bool? IsExport,
    Guid AccountId,
    string AccountCode,
    string? VatRateCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TreasuryAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExpenseItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CostCenterDepartmentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ProductFamilyId = null);

public sealed record AccountingPostingAccountMappingViewV1(
    Guid CompanyId,
    long MappingVersion,
    DateOnly EffectiveFrom,
    string Status,
    long Version,
    string AccountPlanSourceVersion,
    string AccountPlanSourceSha256,
    Guid PreparedByUserId,
    DateTimeOffset PreparedAtUtc,
    Guid? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    IReadOnlyList<AccountingPostingAccountMappingRowViewV1> Rows)
{
    [System.Text.Json.Serialization.JsonIgnore] public AccountingPostingAccountMappingActivationReceiptV1? ActivationReceipt { get; init; }
}

/// <summary>A store refusal with the field it is about (a row index for an account, for example).</summary>
public sealed class AccountingPostingAccountMappingRefusalException(string code, string? field = null)
    : Exception($"The posting account mapping command was refused: {code}.")
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

/// <summary>The newest or active mapping version is not the one the caller named.</summary>
public sealed class AccountingPostingAccountMappingSequenceConflictException(
    string field,
    long expectedVersion,
    long currentVersion)
    : Exception("The posting account mapping sequence changed since it was read.")
{
    public string Field { get; } = field;
    public long ExpectedVersion { get; } = expectedVersion;
    public long CurrentVersion { get; } = currentVersion;
}

public sealed class AccountingPostingAccountMappingAuthorityDeniedException()
    : Exception("The posting account mapping authority is no longer valid.");

public interface IAccountingPostingAccountMappingStoreV1
{
    // Runtime activation owns the entire command, including original-key and terminal-refusal reads/writes.
    Task<AccountingApiResult<AccountingPostingAccountMappingViewV1>> RunActivationAsync(
        Func<bool, Task<AccountingApiResult<AccountingPostingAccountMappingViewV1>>> attempt,
        Func<CancellationToken, Task> freshFence, CancellationToken token = default) =>
        Task.FromResult(new AccountingApiResult<AccountingPostingAccountMappingViewV1>(AccountingApiStatus.Unavailable, null, false, null));

    Task<AccountingPostingAccountMappingRecordV1?> ReadAsync(
        long mappingVersion,
        CancellationToken cancellationToken = default);

    Task<AccountingPostingAccountMappingRecordV1?> ReadActiveAsync(CancellationToken cancellationToken = default);

    Task<AccountingPostingAccountMappingRecordV1> PrepareAsync(
        long expectedLatestMappingVersion,
        DateOnly effectiveFrom,
        IReadOnlyList<AccountingPostingAccountMappingDraftRowV1> rows,
        Guid preparedByUserId,
        DateTimeOffset preparedAtUtc,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingPostingAccountMappingRecordV1> ActivateAsync(
        long mappingVersion,
        long expectedVersion,
        long expectedActiveMappingVersion,
        Guid activatedByUserId,
        DateTimeOffset activatedAtUtc,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>The shape rules of one version payload: pure, deterministic and free of any account choice.</summary>
public static class AccountingPostingAccountMappingPayloadV1
{
    public sealed record Issue(string Code, string Field);

    public static Issue? Validate(
        IReadOnlyList<AccountingPostingAccountMappingRowRequestV1>? rows,
        out IReadOnlyList<AccountingPostingAccountMappingDraftRowV1> validated)
    {
        validated = [];
        if (rows is null || rows.Count == 0)
        {
            return new Issue(AccountingPostingAccountMappingCodesV1.RowsRequired, "rows");
        }

        if (rows.Count > AccountingPostingAccountMappingLimitsV1.MaximumRows)
        {
            return new Issue(AccountingPostingAccountMappingCodesV1.RowLimitExceeded, "rows");
        }

        var result = new List<AccountingPostingAccountMappingDraftRowV1>(rows.Count);
        var seen = new HashSet<(string, string, string?, string?, bool?, string?, Guid?, Guid?, Guid?, Guid?)>();
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var prefix = $"rows[{index}]";
            if (row is null)
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.RowsRequired, prefix);
            }

            if (!AccountingPostingAccountMappingPurposesV1.IsKnown(row.Purpose))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.PurposeUnknown, prefix + ".purpose");
            }

            if (!AccountingPostingAccountMappingKeysV1.IsAllowed(row.Purpose, row.MappingKey))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.KeyUnknown, prefix + ".mappingKey");
            }

            // The class is already the mapping key. No invoice/export/tax selector can redefine the Product class.
            if (row.Purpose == AccountingPostingAccountMappingPurposesV1.CostOfGoodsSold
                && (row.ItemType is not null || row.LinePurpose is not null || row.IsExport is not null || row.VatRateCode is not null))
                return new Issue(AccountingPostingAccountMappingCodesV1.SelectorInvalid, prefix);

            if (FinanceSelectorIssue(row) is { } field)
                return new Issue(AccountingPostingAccountMappingCodesV1.SelectorInvalid, prefix + field);

            if (!IsSelector(row.ItemType))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.SelectorInvalid, prefix + ".itemType");
            }

            if (!IsSelector(row.LinePurpose))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.SelectorInvalid, prefix + ".linePurpose");
            }

            // Sinan #66 6707864938: 391/191 may optionally be split per VAT rate; only a VAT key names a rate.
            if (!IsSelector(row.VatRateCode)
                || (row.VatRateCode is not null && row.MappingKey is not (AccountingPostingAccountMappingKeysV1.VatOutput
                    or AccountingPostingAccountMappingKeysV1.VatInput)))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.SelectorInvalid, prefix + ".vatRateCode");
            }

            if (row.AccountId == Guid.Empty)
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.AccountUnknown, prefix + ".accountId");
            }

            if (!seen.Add((row.Purpose, row.MappingKey, row.ItemType, row.LinePurpose, row.IsExport, row.VatRateCode,
                    row.TreasuryAccountId, row.ExpenseItemId, row.CostCenterDepartmentId, row.ProductFamilyId)))
            {
                return new Issue(AccountingPostingAccountMappingCodesV1.DuplicateRow, prefix);
            }

            result.Add(new AccountingPostingAccountMappingDraftRowV1(
                row.Purpose, row.MappingKey, row.ItemType, row.LinePurpose, row.IsExport, row.AccountId,
                row.VatRateCode, row.TreasuryAccountId, row.ExpenseItemId, row.CostCenterDepartmentId, row.ProductFamilyId));
        }

        validated = result;
        return null;
    }

    /// <summary>The same rule as the stored check: an exact account or item where the purpose needs one, nothing elsewhere.</summary>
    private static string? FinanceSelectorIssue(AccountingPostingAccountMappingRowRequestV1 row)
    {
        var treasury = row.Purpose == AccountingPostingAccountMappingPurposesV1.Treasury;
        var expense = row.Purpose == AccountingPostingAccountMappingPurposesV1.ExpenseItem;
        if (treasury ? row.TreasuryAccountId is null || row.TreasuryAccountId == Guid.Empty : row.TreasuryAccountId is not null) return ".treasuryAccountId";
        if (expense ? row.ExpenseItemId is null || row.ExpenseItemId == Guid.Empty : row.ExpenseItemId is not null) return ".expenseItemId";
        if (expense ? row.CostCenterDepartmentId == Guid.Empty : row.CostCenterDepartmentId is not null) return ".costCenterDepartmentId";
        if (row.Purpose == AccountingPostingAccountMappingPurposesV1.ProductStock ? row.ProductFamilyId == Guid.Empty : row.ProductFamilyId is not null)
            return ".productFamilyId";
        if (!AccountingPostingAccountMappingPurposesV1.IsFinance(row.Purpose)) return null;
        if (row.ItemType is not null || row.IsExport is not null || row.VatRateCode is not null) return string.Empty;
        return AccountingPostingAccountMappingPurposesV1.IsInstrument(row.Purpose) != row.LinePurpose is not null ? ".linePurpose" : null;
    }

    /// <summary>
    /// A selector is an exact code (for example a Product item type such as <c>Steel</c>, or a line purpose a
    /// company names): 1-64 ASCII letters, digits, '.', '_' or '-', starting with a letter or digit. It is
    /// compared ordinally; it is never trimmed, case-folded or looked up here.
    /// </summary>
    public static bool IsSelector(string? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value.Length is 0 or > AccountingPostingAccountMappingLimitsV1.MaximumSelectorLength
            || !char.IsAsciiLetterOrDigit(value[0]))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }
}

public enum AccountingPostingAccountMappingMatchKindV1
{
    Unmapped = 1,
    Mapped = 2,
    Ambiguous = 3,
}

/// <summary>
/// The resolution rule, pure and deterministic. A row matches when every selector it names equals the
/// question's value (a named selector never matches an unknown question value); the match with the most
/// named selectors wins. Two or more winners at that level are <see cref="AccountingPostingAccountMappingMatchKindV1.Ambiguous"/>
/// and no row is <see cref="AccountingPostingAccountMappingMatchKindV1.Unmapped"/>: no selector outranks
/// another, no default is invented.
/// </summary>
public static class AccountingPostingAccountMappingMatcherV1
{
    public static (AccountingPostingAccountMappingMatchKindV1 Kind, AccountingPostingAccountMappingEntryV1? Entry) Match(
        IEnumerable<AccountingPostingAccountMappingEntryV1> entries,
        string purpose,
        string mappingKey,
        string? itemType,
        string? linePurpose,
        bool? isExport,
        string? vatRateCode = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var best = -1;
        var winners = new List<AccountingPostingAccountMappingEntryV1>();
        foreach (var entry in entries)
        {
            if (!string.Equals(entry.Purpose, purpose, StringComparison.Ordinal)
                || !string.Equals(entry.MappingKey, mappingKey, StringComparison.Ordinal)
                || (entry.ItemType is not null && !string.Equals(entry.ItemType, itemType, StringComparison.Ordinal))
                || (entry.LinePurpose is not null
                    && !string.Equals(entry.LinePurpose, linePurpose, StringComparison.Ordinal))
                || (entry.IsExport is { } export && export != isExport)
                || (entry.VatRateCode is not null
                    && !string.Equals(entry.VatRateCode, vatRateCode, StringComparison.Ordinal)))
            {
                continue;
            }

            var specificity = (entry.ItemType is null ? 0 : 1) + (entry.LinePurpose is null ? 0 : 1)
                + (entry.IsExport is null ? 0 : 1) + (entry.VatRateCode is null ? 0 : 1);
            if (specificity > best)
            {
                best = specificity;
                winners.Clear();
            }

            if (specificity == best)
            {
                winners.Add(entry);
            }
        }

        return winners.Count switch
        {
            0 => (AccountingPostingAccountMappingMatchKindV1.Unmapped, null),
            1 => (AccountingPostingAccountMappingMatchKindV1.Mapped, winners[0]),
            _ => (AccountingPostingAccountMappingMatchKindV1.Ambiguous, null),
        };
    }
}
