using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The deductible VAT of one rate on one receipt line.</summary>
public sealed record AccountingExpenseVatPartV1(string VatRateCode, decimal Amount);

/// <summary>One claim line as the accountant read its receipt. No part means no VAT may be deducted, so the whole line is expense.</summary>
public sealed record AccountingExpenseVatLineV1(int LineNo, IReadOnlyList<AccountingExpenseVatPartV1> Vat);

/// <summary>
/// The separated VAT of one held claim. <paramref name="Prepare"/> names the person and their command for the draft it is stored with;
/// <paramref name="StillAllowed"/> measures their permission again right before that write.
/// </summary>
public sealed record AccountingExpenseVatSplitV1(IReadOnlyList<AccountingExpenseVatLineV1> Lines,
    Func<Guid, AccountingSourceDocumentPreparationV1> Prepare, Func<CancellationToken, Task<bool>> StillAllowed);

/// <summary>AG-078: offers a held expense claim together with the VAT a person separated; the claim itself stays exactly as Finance sent it.</summary>
public interface IAccountingExpenseVatSplitAdmissionV1
{
    Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitSplitAsync(AccountingSourceDocumentAdmissionRequestV1 request,
        AccountingExpenseVatSplitV1 split, CancellationToken cancellationToken = default);
}

public sealed partial class AccountingSourceDocumentAdmissionServiceV1
{
    public async Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitSplitAsync(AccountingSourceDocumentAdmissionRequestV1 request,
        AccountingExpenseVatSplitV1 split, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(split);
        return AccountingSourceDocumentKindsV1.IsExpenseClaim(request.DocumentKind) && request.Finance?.Expense is { } expense
            && AccountingExpenseVatSplitRulesV1.Covers(expense.Lines, split.Lines)
                ? await AdmitCoreAsync(request, split, cancellationToken)
                : AccountingSourceDocumentAdmissionAnswerV1.Refused(AccountingSourceDocumentAdmissionReasonsV1.RequestInvalid);
    }

    /// <summary>
    /// What a person cannot repair by separating the VAT; null when only the VAT is missing. It is said on the first offer, so nobody
    /// separates the VAT of a claim that then waits for something else.
    /// </summary>
    private static string? ExpenseProblem(IReadOnlyList<AccountingExpenseClaimLineV1> claim, decimal total)
    {
        var sum = 0m;
        foreach (var line in claim)
        {
            if (!AccountingSourceDocumentAmountsV1.TryParse(line.Amount, out var gross))
            {
                return AccountingSourceDocumentAdmissionReasonsV1.ExpenseAmountUnreadable;
            }

            sum += gross;
        }

        return sum != total ? AccountingSourceDocumentAdmissionReasonsV1.ExpenseTotalMismatch
            : claim.Any(line => line.DepartmentId is not { } department || department == Guid.Empty)
                ? AccountingSourceDocumentAdmissionReasonsV1.ExpenseDepartmentPending : null;
    }

    /// <summary>
    /// Expense for each line without its VAT, deductible VAT per line and rate, and the employee advance, the receivable of a rejected
    /// payment (FNS-D285) or the exact cash account for the whole amount. The expense account needs both the item and the department of the cost centre; the VAT account is the one purchase
    /// invoices use.
    /// </summary>
    private async Task<(AccountingSourceDocumentVoucherDraftV1? Draft, string? Reason)> ResolveExpenseAsync(
        AccountingSourceDocumentAdmissionRequestV1 request, AccountingFinanceDocumentV1 finance, AccountingExpenseVatSplitV1 split,
        CancellationToken cancellationToken)
    {
        if (finance.ReversesSourceId is not null)
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending);
        }

        if (!AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Payable, out var total))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.FinanceTlPending);
        }

        var claim = finance.Expense!.Lines.OrderBy(line => line.LineNo).ToArray();
        if (ExpenseProblem(claim, total) is { } problem)
        {
            return (null, problem);
        }

        if (financeAccounts is null)
        {
            return (null, null);
        }

        var offset = request.DocumentKind == AccountingSourceDocumentKindsV1.ExpenseClaimOffset;
        var receivable = 0m;
        if (finance.Expense.ReceivableAmount is { } closes && !AccountingSourceDocumentAmountsV1.TryParse(closes, out receivable))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.ExpenseAmountUnreadable);
        }

        var counters = new List<(AccountingFinanceAccountQuestionV1 Question, decimal Amount)>();
        if (total != receivable)
        {
            counters.Add((offset ? new(AccountingPostingAccountMappingPurposesV1.EmployeeAdvance, AccountingFinanceMovementVoucherPlanV1.EmployeeAdvanceKey, null, null)
                : new(AccountingPostingAccountMappingPurposesV1.Treasury, AccountingFinanceMovementVoucherPlanV1.CashKey, finance.TreasuryAccountId, null), total - receivable));
        }

        if (receivable != 0m)
        {
            counters.Add((new(AccountingPostingAccountMappingPurposesV1.RejectedExpense, Inbox.AccountingRejectedExpenseReceivableV1.ReceivableKey, null, null), receivable));
        }

        var vatAccounts = new Dictionary<string, Guid>(StringComparer.Ordinal);
        AccountingFinanceAccountAnswerV1? answer;
        try
        {
            answer = await financeAccounts.ReadAccountsAsync(request.CompanyId, request.DocumentDate,
                [.. claim.Select(line => new AccountingFinanceAccountQuestionV1(AccountingPostingAccountMappingPurposesV1.ExpenseItem,
                        AccountingPostingAccountMappingKeysV1.Expense, null, null, line.ExpenseItemId, line.DepartmentId)),
                    .. counters.Select(counter => counter.Question)], cancellationToken);
            if (answer is null || answer.Accounts.Count != claim.Length + counters.Count || answer.Accounts.Any(account => account is not { } id || id == Guid.Empty))
            {
                return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingPending);
            }

            foreach (var code in split.Lines.SelectMany(line => line.Vat).Select(part => part.VatRateCode).Distinct(StringComparer.Ordinal))
            {
                var vat = await mappings.ResolveAsync(request.CompanyId, AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, request.DocumentDate,
                    AccountingPostingAccountMappingKeysV1.VatInput, vatRateCode: code, cancellationToken: cancellationToken);
                switch (vat.Kind)
                {
                    case AccountingPostingAccountMappingResolutionKindV1.Mapped when vat.AccountId is { } id && id != Guid.Empty:
                        if (vat.MappingVersion != answer.MappingVersion)
                        {
                            // A mapping was activated in between: two versions never share one voucher.
                            return (null, null);
                        }

                        vatAccounts[code] = id;
                        break;
                    case AccountingPostingAccountMappingResolutionKindV1.Ambiguous:
                        return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingAmbiguous);
                    case AccountingPostingAccountMappingResolutionKindV1.Unmapped:
                    case AccountingPostingAccountMappingResolutionKindV1.Unavailable
                        when vat.UnavailableReason is AccountingPostingAccountMappingUnavailableReasonsV1.NoActiveMapping
                            or AccountingPostingAccountMappingUnavailableReasonsV1.NotEffectiveForDate
                            or AccountingPostingAccountMappingUnavailableReasonsV1.AccountNotInActivePlan:
                        return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingPending);
                    default:
                        return (null, null);
                }
            }
        }
        catch (AccountingStoreException)
        {
            return (null, null);
        }

        var counterAccounts = answer.Accounts.Skip(claim.Length).Select(account => account!.Value).ToArray();
        if (answer.Accounts.Take(claim.Length).Any(account => counterAccounts.Contains(account!.Value)) || vatAccounts.Values.Any(counterAccounts.Contains))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingAccountsNotDistinct);
        }

        var vatByLine = split.Lines.ToDictionary(line => line.LineNo, line => line.Vat);
        var lines = new List<AccountingSourceDocumentVoucherLineV1>();
        for (var index = 0; index < claim.Length; index++)
        {
            var line = claim[index];
            var parts = vatByLine[line.LineNo];
            _ = AccountingSourceDocumentAmountsV1.TryParse(line.Amount, out var gross);
            Add(AccountingPostingAccountMappingKeysV1.Expense, AccountingSourceDocumentSidesV1.Debit, answer.Accounts[index]!.Value,
                gross - parts.Sum(part => part.Amount), line.LineNo, null);
            foreach (var part in parts)
            {
                Add(AccountingPostingAccountMappingKeysV1.VatInput, AccountingSourceDocumentSidesV1.Debit, vatAccounts[part.VatRateCode], part.Amount,
                    line.LineNo, part.VatRateCode);
            }
        }

        for (var index = 0; index < counters.Count; index++)
        {
            Add(counters[index].Question.MappingKey, AccountingSourceDocumentSidesV1.Credit, counterAccounts[index], counters[index].Amount, null, null);
        }

        if (lines.Sum(line => line.Side == AccountingSourceDocumentSidesV1.Debit ? line.Amount : -line.Amount) != 0m)
        {
            return (null, null);
        }

        return await split.StillAllowed(cancellationToken)
            ? (new(Guid.NewGuid(), answer.MappingVersion, lines), AccountingSourceDocumentAdmissionReasonsV1.Admitted)
            : (null, AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied);

        void Add(string key, int side, Guid account, decimal amount, int? sourceLine, string? rate) =>
            lines.Add(new(lines.Count + 1, key, side, account, amount, sourceLine, rate));
    }
}
