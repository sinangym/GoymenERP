using System.Globalization;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>One account question of a Finance document; every selector must match exactly.</summary>
public sealed record AccountingFinanceAccountQuestionV1(string Purpose, string MappingKey, Guid? TreasuryAccountId, string? LinePurpose,
    Guid? ExpenseItemId = null, Guid? CostCenterDepartmentId = null);

/// <summary>The answers in the order of the questions; null where the approved mapping names no account of the active plan.</summary>
public sealed record AccountingFinanceAccountAnswerV1(long MappingVersion, IReadOnlyList<Guid?> Accounts);

public interface IAccountingFinanceDocumentAccountReaderV1
{
    /// <summary>Null when no approved mapping is in force on the day. No default account exists.</summary>
    Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken);

    /// <summary>FNS-D150: whether this movement's own voucher carries an advance part. An opening advance stands in the opening balances.</summary>
    Task<bool> HasAdvanceVoucherAsync(Guid companyId, AccountingAdvanceSourceV1 source, CancellationToken cancellationToken);

    /// <summary>FNS-D249: the lines of this claim payment's own posted voucher; null while it has none, or when that voucher is being taken back.</summary>
    Task<IReadOnlyList<AccountingPostedExpenseLineV1>?> ReadPostedExpenseAsync(Guid companyId, Guid paymentId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AccountingPostedExpenseLineV1>?>(null);
}

public sealed partial class AccountingSourceDocumentAdmissionServiceV1
{
    /// <summary>AG-078: exactly the Finance kinds carry the Finance part, with their own document id, one amount and no VAT.</summary>
    private static bool IsFinanceShapeValid(AccountingSourceDocumentAdmissionRequestV1 request)
    {
        if (request.Finance is not { } finance)
        {
            return !AccountingSourceDocumentKindsV1.IsFinanceMovement(request.DocumentKind);
        }

        var treasury = request.DocumentKind is AccountingSourceDocumentKindsV1.PartyCashReceipt or AccountingSourceDocumentKindsV1.PartyPayment
            or AccountingSourceDocumentKindsV1.PartyBankReceipt;
        var card = request.DocumentKind == AccountingSourceDocumentKindsV1.CompanyCardSpend;
        var instrument = request.DocumentKind is AccountingSourceDocumentKindsV1.CustomerInstrument or AccountingSourceDocumentKindsV1.GivenInstrument;
        var employee = AccountingSourceDocumentKindsV1.IsEmployeeDocument(request.DocumentKind);
        var claim = AccountingSourceDocumentKindsV1.IsExpenseClaim(request.DocumentKind);
        var advance = request.DocumentKind == AccountingSourceDocumentKindsV1.EmployeeAdvance;
        var allocation = request.DocumentKind == AccountingSourceDocumentKindsV1.AdvanceAllocation;
        var employeeCash = advance || request.DocumentKind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment;
        if (request.DocumentKind == AccountingSourceDocumentKindsV1.RejectedExpenseReceivable)
        {
            // Exactly one of an employee and a party owes it.
            return finance.RejectedPayment is { } rejected && rejected.PaymentId == request.InvoiceId && !string.IsNullOrWhiteSpace(rejected.Reason)
                && (request.PartyId == Guid.Empty) == (finance.EmployeeId is { } debtor && debtor != Guid.Empty)
                && (request.PartyId == Guid.Empty || rejected.ClaimId is null)
                && request.CurrencyId != Guid.Empty && request.SourceActorId != Guid.Empty && request.DocumentDate != default
                && request.Lines is { Count: 0 } && request.ExchangeRate is null && request.FinalizedVersion == 1
                && request.SourceDocumentId == AccountingFinanceMovementVoucherPlanV1.DocumentId(request.DocumentKind, request.InvoiceId, "1")
                && finance is { TreasuryKind: null, TreasuryAccountId: null, Step: null, ReversesSourceId: null, Card: null, Expense: null, PaymentPurpose: null,
                    AdvanceAmount: null, AdvanceSide: null, AdvanceSource: null, Rate: null }
                && IsSingleAmount(request.DocumentTotals) && (IsUnknown(request.FunctionalTotals) || IsSingleAmount(request.FunctionalTotals));
        }

        return finance.RejectedPayment is null && AccountingSourceDocumentKindsV1.IsFinanceMovement(request.DocumentKind)
            && employee == (request.PartyId == Guid.Empty) && employee == (finance.EmployeeId is { } person && person != Guid.Empty)
            && claim == (finance.Expense is { Lines.Count: > 0 } expense && expense.ClaimId != Guid.Empty)
            && (finance.Expense?.ReceivableAmount is not { } receivablePart || request.DocumentKind == AccountingSourceDocumentKindsV1.ExpenseClaimOffset
                && AccountingSourceDocumentAmountsV1.TryParse(receivablePart, out var closed) && closed > 0m
                && AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Payable, out var whole) && closed <= whole)
            && (!employeeCash || advance || finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.CashKey)
            && (finance.RefundedReceivableOf is not { } refunded || advance && refunded != Guid.Empty && finance.Step == AccountingEmployeeAdvanceMovementEventV1.Refund)
            && (!advance || finance.Step is AccountingEmployeeAdvanceMovementEventV1.Payment or AccountingEmployeeAdvanceMovementEventV1.Refund)
            && request.CurrencyId != Guid.Empty && request.SourceActorId != Guid.Empty && request.DocumentDate != default
            && request.Lines is { Count: 0 } && request.ExchangeRate is null
            && request.SourceDocumentId == AccountingFinanceMovementVoucherPlanV1.DocumentId(request.DocumentKind, request.InvoiceId,
                request.FinalizedVersion.ToString(CultureInfo.InvariantCulture))
            && (treasury || employeeCash) == (finance.TreasuryKind is AccountingFinanceMovementVoucherPlanV1.CashKey or AccountingFinanceMovementVoucherPlanV1.BankKey)
            && card == (finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.CardKey) && card == (finance.Card is not null)
            && (treasury || card || employeeCash) == (finance.TreasuryAccountId is { } account && account != Guid.Empty)
            && (request.DocumentKind != AccountingSourceDocumentKindsV1.PartyCashReceipt
                || finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.CashKey)
            && (request.DocumentKind != AccountingSourceDocumentKindsV1.PartyBankReceipt
                || finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.BankKey && (finance.ReversesSourceId is not null
                    || IsUnknown(request.FunctionalTotals) || !AccountingAdvanceVoucherRulesV1.IsPersonsBankReceipt(finance.PaymentPurpose, finance.AdvanceAmount)))
            && (instrument || advance || allocation) == !string.IsNullOrWhiteSpace(finance.Step)
            && allocation == (finance.AdvanceSource is { } source && source.Id != Guid.Empty && !string.IsNullOrWhiteSpace(source.Kind))
            && ((finance.PaymentPurpose is null && finance.AdvanceAmount is null) || AccountingSourceDocumentKindsV1.CarriesAdvance(request.DocumentKind)
                || AccountingSourceDocumentKindsV1.HoldsKnownAdvance(request.DocumentKind))
            && (finance.AdvanceSide is null || request.DocumentKind is AccountingSourceDocumentKindsV1.PartyOffset or AccountingSourceDocumentKindsV1.PartyOffsetReversal)
            && string.IsNullOrWhiteSpace(finance.OwnerProfileId) == string.IsNullOrWhiteSpace(finance.OwnerProfileVersion)
            && IsSingleAmount(request.DocumentTotals)
            && (IsUnknown(request.FunctionalTotals) || IsSingleAmount(request.FunctionalTotals))
            && (finance.Rate is null || request.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira && !IsUnknown(request.FunctionalTotals));
    }

    /// <summary>A draft with its reason, a waiting reason alone, or nothing when the accounts could not be read.</summary>
    private async Task<(AccountingSourceDocumentVoucherDraftV1? Draft, string? Reason)> ResolveFinanceAsync(
        AccountingSourceDocumentAdmissionRequestV1 request, AccountingFinanceDocumentV1 finance, CancellationToken cancellationToken)
    {
        if (finance.ReversesSourceId is not null)
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending);
        }

        if (!AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Payable, out var amount))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceTlPending);
        }

        if (finance.RejectedPayment is { } rejected)
        {
            return await ResolveRejectedExpenseAsync(request, rejected, amount, cancellationToken);
        }

        if (AccountingSourceDocumentKindsV1.IsExpenseClaim(request.DocumentKind))
        {
            return (null, ExpenseProblem(finance.Expense!.Lines, amount) switch
            {
                AccountingSourceDocumentAdmissionReasonsV1.ExpenseDepartmentPending => AccountingSourceDocumentAdmissionReasonsV1.ExpenseDepartmentVatPending,
                null => AccountingSourceDocumentAdmissionReasonsV1.ExpenseVatPending,
                var problem => problem,
            });
        }

        if (AccountingAdvanceVoucherRulesV1.WaitingReason(request, finance) is { } advancePending)
        {
            return (null, advancePending);
        }

        // Every line of a foreign movement states its foreign amount and rate; an unstorable or missing part keeps the document waiting.
        AccountingForeignAmountV1? foreign = null;
        if (request.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
        {
            if (finance.Rate is not { } stated || !stated.TryRead(out var rate) || AccountingForeignAmountV1.Of(request, stated, rate) is not { } known
                || !known.Gives(amount))
            {
                return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending);
            }

            foreign = known;
        }

        if (financeAccounts is null)
        {
            return (null, null);
        }

        var lines = AccountingFinanceMovementVoucherPlanV1.OfferLines(request.DocumentKind, finance, amount,
            AccountingAdvanceVoucherRulesV1.AdvanceTl(request, finance, amount));
        // The foreign amount is the whole document's; a split line would need its own, which no source gives yet.
        if (AccountingForeignAmountV1.ForLines(foreign, amount, lines.Select(line => line.Amount)) is not { } foreignParts)
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceForeignSplitPending);
        }

        AccountingFinanceAccountAnswerV1? answer;
        try
        {
            if (finance.AdvanceSource is { } source && !await financeAccounts.HasAdvanceVoucherAsync(request.CompanyId, source, cancellationToken))
            {
                return (null, AccountingSourceDocumentAdmissionReasonsV1.AdvanceSourcePending);
            }

            answer = await financeAccounts.ReadAccountsAsync(request.CompanyId, request.DocumentDate,
                [.. lines.Select(line => line.MappingKey is AccountingFinanceMovementVoucherPlanV1.CashKey or AccountingFinanceMovementVoucherPlanV1.BankKey
                    ? new AccountingFinanceAccountQuestionV1(AccountingPostingAccountMappingPurposesV1.Treasury, line.MappingKey, finance.TreasuryAccountId, null)
                    : new AccountingFinanceAccountQuestionV1(AccountingPostingAccountMappingKeysV1.IsAdvance(line.MappingKey)
                        ? AccountingPostingAccountMappingPurposesV1.PartyAdvance
                        : line.MappingKey == Inbox.AccountingRejectedExpenseReceivableV1.ReceivableKey ? AccountingPostingAccountMappingPurposesV1.RejectedExpense
                        : request.DocumentKind, line.MappingKey, null, line.LinePurpose))], cancellationToken);
        }
        catch (AccountingStoreException)
        {
            return (null, null);
        }

        if (answer is null || answer.Accounts.Count != lines.Count || answer.Accounts.Any(account => account is not { } id || id == Guid.Empty))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingPending);
        }

        // One account on both sides would make a voucher that moves nothing.
        var sides = lines.Select((line, index) => (line.Side, Account: answer.Accounts[index]!.Value)).ToLookup(x => x.Side, x => x.Account);
        if (sides[AccountingSourceDocumentSidesV1.Debit].Intersect(sides[AccountingSourceDocumentSidesV1.Credit]).Any())
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingAccountsNotDistinct);
        }

        return (new(Guid.NewGuid(), answer.MappingVersion, [.. lines.Select((line, index) => new AccountingSourceDocumentVoucherLineV1(
            index + 1, line.MappingKey, line.Side, answer.Accounts[index]!.Value, line.Amount, null, null, foreignParts[index]))]),
            AccountingSourceDocumentAdmissionReasonsV1.Admitted);
    }

    /// <summary>FNS-D249: only the payment's own posted voucher states what it booked: a claim payment's, or the one a person prepared for a single payment. Without it, it waits.</summary>
    private async Task<(AccountingSourceDocumentVoucherDraftV1? Draft, string? Reason)> ResolveRejectedExpenseAsync(
        AccountingSourceDocumentAdmissionRequestV1 request, AccountingRejectedExpensePaymentV1 rejected, decimal amount, CancellationToken cancellationToken)
    {
        if (financeAccounts is null) return (null, null);
        try
        {
            var posted = await financeAccounts.ReadPostedExpenseAsync(request.CompanyId, rejected.PaymentId, cancellationToken);
            var answer = posted is null ? null : await financeAccounts.ReadAccountsAsync(request.CompanyId, request.DocumentDate,
                [new(AccountingPostingAccountMappingPurposesV1.RejectedExpense, AccountingRejectedExpenseReceivableV1.ReceivableKey, null, null)], cancellationToken);
            var (lines, reason) = AccountingRejectedExpenseReceivableV1.Lines(amount, posted, answer?.Accounts is [{ } account] ? account : null);
            return reason is not null ? (null, reason) : (new(Guid.NewGuid(), answer!.MappingVersion, [.. lines.Select((line, index) =>
                new AccountingSourceDocumentVoucherLineV1(index + 1, line.MappingKey, line.Side, line.AccountId, line.Amount, null, null))]),
                AccountingSourceDocumentAdmissionReasonsV1.Admitted);
        }
        catch (AccountingStoreException)
        {
            return (null, null);
        }
    }

    private static bool IsSingleAmount(AccountingSourceDocumentTotalsV1? totals) =>
        totals is not null && AccountingSourceDocumentAmountsV1.TryParse(totals.Payable, out var amount) && amount > 0m
        && totals.Net == totals.Payable && totals is { Vat: "0", Withholding: "0" };

    /// <summary>A movement whose TL amount Finance does not know says so with empty amounts, never with a zero.</summary>
    private static bool IsUnknown(AccountingSourceDocumentTotalsV1? totals) => totals is { Net: "", Vat: "", Withholding: "", Payable: "" };
}
