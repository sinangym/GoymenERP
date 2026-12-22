using System.Globalization;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>One account question of a Finance document; every selector must match exactly.</summary>
public sealed record AccountingFinanceAccountQuestionV1(string Purpose, string MappingKey, Guid? TreasuryAccountId, string? LinePurpose);

/// <summary>The answers in the order of the questions; null where the approved mapping names no account of the active plan.</summary>
public sealed record AccountingFinanceAccountAnswerV1(long MappingVersion, IReadOnlyList<Guid?> Accounts);

public interface IAccountingFinanceDocumentAccountReaderV1
{
    /// <summary>Null when no approved mapping is in force on the day. No default account exists.</summary>
    Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken);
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
        return AccountingSourceDocumentKindsV1.IsFinanceMovement(request.DocumentKind)
            && request.PartyId != Guid.Empty && request.CurrencyId != Guid.Empty && request.SourceActorId != Guid.Empty && request.DocumentDate != default
            && request.Lines is { Count: 0 } && request.ExchangeRate is null
            && request.SourceDocumentId == AccountingFinanceMovementVoucherPlanV1.DocumentId(request.DocumentKind, request.InvoiceId,
                request.FinalizedVersion.ToString(CultureInfo.InvariantCulture))
            && treasury == (finance.TreasuryKind is AccountingFinanceMovementVoucherPlanV1.CashKey or AccountingFinanceMovementVoucherPlanV1.BankKey)
            && card == (finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.CardKey) && card == (finance.Card is not null)
            && (treasury || card) == (finance.TreasuryAccountId is { } account && account != Guid.Empty)
            && (request.DocumentKind != AccountingSourceDocumentKindsV1.PartyCashReceipt
                || finance.TreasuryKind == AccountingFinanceMovementVoucherPlanV1.CashKey)
            && (request.DocumentKind != AccountingSourceDocumentKindsV1.PartyBankReceipt
                || finance is { TreasuryKind: AccountingFinanceMovementVoucherPlanV1.BankKey, ReversesSourceId: not null })
            && instrument == !string.IsNullOrWhiteSpace(finance.Step)
            && string.IsNullOrWhiteSpace(finance.OwnerProfileId) == string.IsNullOrWhiteSpace(finance.OwnerProfileVersion)
            && IsSingleAmount(request.DocumentTotals)
            && (IsUnknown(request.FunctionalTotals) || IsSingleAmount(request.FunctionalTotals));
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

        if (financeAccounts is null)
        {
            return (null, null);
        }

        var lines = AccountingFinanceMovementVoucherPlanV1.OfferLines(request.DocumentKind, finance, amount);
        AccountingFinanceAccountAnswerV1? answer;
        try
        {
            answer = await financeAccounts.ReadAccountsAsync(request.CompanyId, request.DocumentDate,
                [.. lines.Select(line => line.MappingKey is AccountingFinanceMovementVoucherPlanV1.CashKey or AccountingFinanceMovementVoucherPlanV1.BankKey
                    ? new AccountingFinanceAccountQuestionV1(AccountingPostingAccountMappingPurposesV1.Treasury, line.MappingKey, finance.TreasuryAccountId, null)
                    : new AccountingFinanceAccountQuestionV1(request.DocumentKind, line.MappingKey, null, line.LinePurpose))], cancellationToken);
        }
        catch (AccountingStoreException)
        {
            return (null, null);
        }

        if (answer is null || answer.Accounts.Count != lines.Count || answer.Accounts.Any(account => account is not { } id || id == Guid.Empty))
        {
            return (null, AccountingSourceDocumentAdmissionReasonsV1.MappingPending);
        }

        return (new(Guid.NewGuid(), answer.MappingVersion, [.. lines.Select((line, index) => new AccountingSourceDocumentVoucherLineV1(
            index + 1, line.MappingKey, line.Side, answer.Accounts[index]!.Value, line.Amount, null, null))]),
            AccountingSourceDocumentAdmissionReasonsV1.Admitted);
    }

    private static bool IsSingleAmount(AccountingSourceDocumentTotalsV1? totals) =>
        totals is not null && AccountingSourceDocumentAmountsV1.TryParse(totals.Payable, out var amount) && amount > 0m
        && totals.Net == totals.Payable && totals is { Vat: "0", Withholding: "0" };

    /// <summary>A movement whose TL amount Finance does not know says so with empty amounts, never with a zero.</summary>
    private static bool IsUnknown(AccountingSourceDocumentTotalsV1? totals) => totals is { Net: "", Vat: "", Withholding: "", Payable: "" };
}
