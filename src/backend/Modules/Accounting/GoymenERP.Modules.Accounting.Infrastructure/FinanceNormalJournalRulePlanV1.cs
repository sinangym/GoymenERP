using System.Globalization;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>Why a Finance source gets no rule from the active mapping yet. The source itself is kept; nothing is booked.</summary>
public static class FinanceNormalJournalWaitingReasonsV1
{
    public const string SourceNotEligible = "finance_source_not_eligible";

    /// <summary>Finance could not be read just now; it says nothing about the source itself.</summary>
    public const string FinanceUnavailable = "finance_unavailable";
    public const string TlAmountPending = "finance_tl_pending";

    /// <summary>FNS-D150: this bank receipt is known to carry an advance; it is held among the source documents, not booked to the party.</summary>
    public const string AdvanceRulePending = AccountingSourceDocumentAdmissionReasonsV1.AdvanceRulePending;

    /// <summary>
    /// FNS-D145/D149/D150: a direct expense payment states neither its department nor its VAT. The expense account is not guessed and the
    /// gross amount is never booked wholly as expense.
    /// </summary>
    public const string ExpenseDepartmentVatPending = "expense_department_vat_pending";
    public const string CreditInterestPending = "credit_interest_accrual_pending";
    public const string CreditNonCashPending = "credit_non_cash_pending";
    public const string CreditOpeningNotPosted = "credit_opening_not_posted";
    public const string MappingUnavailable = "mapping_unavailable";
    public const string MappingPending = "mapping_pending";
    public const string AccountsNotDistinct = "mapping_accounts_not_distinct";
}

/// <summary>The mapping purposes and keys this path asks for; migration 52625 admits them to the mapping table.</summary>
public static class FinanceNormalJournalMappingKeysV1
{
    public const string Treasury = "treasury";
    public const string Bank = "bank";
    public const string Cash = "cash";
    public const string PartyBankReceipt = "party-bank-receipt";
    public const string Party = "party";
    public const string PosCommission = "pos-commission";
    public const string ExpenseItem = "expense-item";
    public const string Expense = "expense";
    public const string CashExchange = "cash-exchange";
    public const string RealizedGain = "realized-gain";
    public const string RealizedLoss = "realized-loss";
    public const string Credit = "credit";
    public const string AccruedTotal = "accrued-total";
}

/// <summary>One account the rule needs: the rule's own key and side, and the mapping row that must answer it exactly.</summary>
public sealed record FinanceNormalJournalAccountQuestionV1(
    string RuleKey,
    PostingSide Side,
    string Purpose,
    string MappingKey,
    Guid? TreasuryAccountId = null,
    Guid? ExpenseItemId = null,
    Guid? CostCenterDepartmentId = null,
    string? LinePurpose = null);

/// <summary>
/// The active mapping version as one approved source of accounts. <see cref="Accounts"/> answers the questions in their order;
/// a null entry is a missing row. No default account exists.
/// </summary>
public sealed record FinanceNormalJournalAccountsV1(
    AccountPlanMirrorV1 Mirror,
    long MappingVersion,
    Guid ActivatedByUserId,
    DateTimeOffset ActivatedAtUtc,
    IReadOnlyList<AccountRef?> Accounts);

public interface IFinanceNormalJournalAccountReaderV1
{
    /// <summary>Null when the company has no active mapping for the day. Only exact selector rows answer.</summary>
    Task<FinanceNormalJournalAccountsV1?> ReadAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions, CancellationToken cancellationToken);
}

/// <summary>A rule, or the reason there is none.</summary>
public sealed record FinanceNormalJournalRuleAnswerV1(NormalJournalPostingRuleV1? Rule, string? WaitingReason);

/// <summary>
/// AG-078 (S1): the accounts and sides one Finance source needs. It carries no amount: the existing source provider keeps
/// supplying the exact amounts. The posting purpose is fixed per source kind, so one source has one original journal.
/// </summary>
internal sealed record FinanceNormalJournalRulePlanV1(
    string? WaitingReason,
    string PostingPurpose,
    DateOnly BusinessDate,
    IReadOnlyList<FinanceNormalJournalAccountQuestionV1> Questions)
{
    internal const string BankReceiptPurpose = "finance.bank-receipt";
    internal const string ExpensePaymentPurpose = "finance.expense-payment";
    internal const string CashTransferPurpose = "finance.cash-transfer";

    /// <summary>
    /// The namespace every Finance source's posting purpose shares: the purposes above, the cash exchange
    /// (<see cref="CashExchangeJournalAmountsV1.PostingPurpose"/>) and the credit movement purposes
    /// (<see cref="CreditMovementJournalComponentsV1.Purpose(string)"/>).
    /// </summary>
    internal const string FinanceSourcePurposePrefix = "finance.";

    /// <summary>True for a posting purpose that comes from a Finance source (S26c: such a draft is not a manual draft).</summary>
    internal static bool IsFinanceSourcePurpose(string? postingPurpose) =>
        postingPurpose is not null && postingPurpose.StartsWith(FinanceSourcePurposePrefix, StringComparison.Ordinal);
    internal const string PartyKey = "bank-receipt.party";
    internal const string BankKey = "bank-receipt.bank";
    internal const string CommissionKey = "bank-receipt.commission";
    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;

    /// <summary>A card collection without a commission has no commission line (a zero line does not exist in a voucher).</summary>
    internal static bool HasCommission(PosCollectionView? pos) => IsPositive(pos?.Commission.Money?.Amount);

    /// <summary>A cash receipt is booked from its own event, never here.</summary>
    internal static FinanceNormalJournalRulePlanV1 From(SourceDetail detail)
    {
        var source = detail.Source;
        if (source.TreasuryKind is not null || source.Stage != SourceStage.Recorded
            || detail.ReversalSourceId is not null || detail.ReversesSourceId is not null)
        {
            return Waiting(FinanceNormalJournalWaitingReasonsV1.SourceNotEligible, BankReceiptPurpose, source.OccurredOn);
        }

        var questions = new List<FinanceNormalJournalAccountQuestionV1>
        {
            Treasury(BankKey, PostingSide.Debit, cash: false, source.TreasuryAccountId),
            new(PartyKey, PostingSide.Credit, FinanceNormalJournalMappingKeysV1.PartyBankReceipt, FinanceNormalJournalMappingKeysV1.Party),
        };
        if (HasCommission(detail.Pos))
        {
            questions.Add(new(CommissionKey, PostingSide.Debit, FinanceNormalJournalMappingKeysV1.PartyBankReceipt,
                FinanceNormalJournalMappingKeysV1.PosCommission));
        }

        return InTl(source.CurrencyId, BankReceiptPurpose, source.OccurredOn, questions);
    }

    /// <summary>Always waits: Finance's payment names an expense item only, and FNS-D149 also needs the department and the VAT.</summary>
    internal static FinanceNormalJournalRulePlanV1 From(ExpensePaymentPreparation expense) =>
        Waiting(expense.Money.CurrencyId == Tl ? FinanceNormalJournalWaitingReasonsV1.ExpenseDepartmentVatPending
            : FinanceNormalJournalWaitingReasonsV1.TlAmountPending, ExpensePaymentPurpose, expense.OccurredOn);

    internal static FinanceNormalJournalRulePlanV1 From(CashTransferPreparation transfer) =>
        transfer.Kind != CashTransferKind.SameCurrency
            ? Waiting(FinanceNormalJournalWaitingReasonsV1.SourceNotEligible, CashTransferPurpose, transfer.OccurredOn)
            : InTl(transfer.SourceMoney.CurrencyId, CashTransferPurpose, transfer.OccurredOn,
            [
                Treasury("cash-transfer.target", PostingSide.Debit, transfer.TargetKind == CashTransferAccountKind.Cash, transfer.TargetAccountId),
                Treasury("cash-transfer.source", PostingSide.Credit, transfer.SourceKind == CashTransferAccountKind.Cash, transfer.SourceAccountId),
            ]);

    /// <summary>The approved TL carrying value and TL receipt are the lines; only the difference that exists asks for its account.</summary>
    internal static FinanceNormalJournalRulePlanV1 FromExchange(CashTransferPreparation transfer, string sourceBookValueTl, string targetTl)
    {
        const string purpose = CashExchangeJournalAmountsV1.PostingPurpose;
        if (transfer.Kind == CashTransferKind.SameCurrency
            || CashExchangeJournalAmountsV1.TryCreate(sourceBookValueTl, targetTl) is not { } lines)
        {
            return Waiting(FinanceNormalJournalWaitingReasonsV1.SourceNotEligible, purpose, transfer.OccurredOn);
        }

        return new(null, purpose, transfer.OccurredOn, [.. lines.Select(line => line.MappingKey switch
        {
            CashExchangeJournalAmountsV1.TargetReceipt => Treasury(line.MappingKey, PostingSide.Debit,
                transfer.TargetKind == CashTransferAccountKind.Cash, transfer.TargetAccountId),
            CashExchangeJournalAmountsV1.SourceCarrying => Treasury(line.MappingKey, PostingSide.Credit,
                transfer.SourceKind == CashTransferAccountKind.Cash, transfer.SourceAccountId),
            CashExchangeJournalAmountsV1.RealizedGain => new(line.MappingKey, PostingSide.Credit,
                FinanceNormalJournalMappingKeysV1.CashExchange, FinanceNormalJournalMappingKeysV1.RealizedGain),
            _ => new FinanceNormalJournalAccountQuestionV1(line.MappingKey, PostingSide.Debit,
                FinanceNormalJournalMappingKeysV1.CashExchange, FinanceNormalJournalMappingKeysV1.RealizedLoss),
        })]);
    }

    /// <summary>
    /// A drawdown credits the principal, a repayment debits it; every documented cost is a debit. A repayment that carries interest
    /// or its taxes waits: the source does not say whether they were accrued before, and booking them again would double the expense.
    /// An opening balance never makes a journal: the company's opening voucher brings it.
    /// </summary>
    internal static FinanceNormalJournalRulePlanV1 From(CreditMovementSourceV1 source)
    {
        var purpose = CreditMovementJournalComponentsV1.Purpose(source.Kind);
        if (source.Kind == "OpeningBalance")
        {
            return Waiting(FinanceNormalJournalWaitingReasonsV1.CreditOpeningNotPosted, string.Empty, source.AccountingDate);
        }

        if (purpose is null)
        {
            return Waiting(FinanceNormalJournalWaitingReasonsV1.CreditNonCashPending, string.Empty, source.AccountingDate);
        }

        var kinds = source.Components.Where(component => IsPositive(component.Amount)).Select(component => component.Kind).ToArray();
        if (source.Kind == "Repayment" && kinds.Any(kind => kind is "interest" or "bsmv" or "kkdf"))
        {
            return Waiting(FinanceNormalJournalWaitingReasonsV1.CreditInterestPending, purpose, source.AccountingDate);
        }

        var questions = kinds.Select(kind => new FinanceNormalJournalAccountQuestionV1(CreditMovementJournalComponentsV1.ComponentKey(kind),
            kind == "principal" && source.Kind == "Drawdown" ? PostingSide.Credit : PostingSide.Debit,
            FinanceNormalJournalMappingKeysV1.Credit, kind)).ToList();
        if (source.BankEffect is { } bank)
        {
            questions.Add(Treasury(CreditMovementJournalComponentsV1.BankKey,
                source.Kind == "Drawdown" ? PostingSide.Debit : PostingSide.Credit, cash: false, bank.BankAccountId));
        }
        else
        {
            questions.Add(new(CreditMovementJournalComponentsV1.TotalKey, PostingSide.Credit,
                FinanceNormalJournalMappingKeysV1.Credit, FinanceNormalJournalMappingKeysV1.AccruedTotal));
        }

        return InTl(source.CurrencyId, purpose, source.AccountingDate, questions);
    }

    /// <summary>The rule of the active mapping version, or why it cannot be built. A missing row is never replaced by another account.</summary>
    internal FinanceNormalJournalRuleAnswerV1 Build(Guid companyId, FinanceNormalJournalAccountsV1? accounts)
    {
        if (WaitingReason is not null)
        {
            return new(null, WaitingReason);
        }

        if (accounts is null || accounts.Mirror.CompanyId != companyId || accounts.Accounts.Count != Questions.Count)
        {
            return new(null, FinanceNormalJournalWaitingReasonsV1.MappingUnavailable);
        }

        if (accounts.Accounts.Any(account => account is not { } known || known.CompanyId != companyId || accounts.Mirror.Lookup(known) is null))
        {
            return new(null, FinanceNormalJournalWaitingReasonsV1.MappingPending);
        }

        var mappings = Questions.Select((question, index) =>
            new NormalJournalMappingV1(question.RuleKey, question.Side, accounts.Accounts[index]!.Value)).ToArray();
        // A draft line names only its account and side, so two keys on one account and side could not be told apart.
        return mappings.GroupBy(mapping => (mapping.Side, mapping.Account)).Any(group => group.Count() > 1)
            ? new(null, FinanceNormalJournalWaitingReasonsV1.AccountsNotDistinct)
            : new(new NormalJournalPostingRuleV1(accounts.Mirror, PostingPurpose,
                FormattableString.Invariant($"posting-account-mapping-v{accounts.MappingVersion}"),
                accounts.ActivatedByUserId, accounts.ActivatedAtUtc, mappings), null);
    }

    private static FinanceNormalJournalAccountQuestionV1 Treasury(string key, PostingSide side, bool cash, Guid treasuryAccountId) =>
        new(key, side, FinanceNormalJournalMappingKeysV1.Treasury,
            cash ? FinanceNormalJournalMappingKeysV1.Cash : FinanceNormalJournalMappingKeysV1.Bank, treasuryAccountId);

    private static FinanceNormalJournalRulePlanV1 InTl(Guid currencyId, string purpose, DateOnly day,
        IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions) =>
        currencyId == Tl ? new(null, purpose, day, questions) : Waiting(FinanceNormalJournalWaitingReasonsV1.TlAmountPending, purpose, day);

    internal static FinanceNormalJournalRulePlanV1 Unavailable() => Waiting(FinanceNormalJournalWaitingReasonsV1.FinanceUnavailable, "", default);

    private static FinanceNormalJournalRulePlanV1 Waiting(string reason, string purpose, DateOnly day) => new(reason, purpose, day, []);

    private static bool IsPositive(string? amount) => decimal.TryParse(amount, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out var value) && value > 0m;
}
