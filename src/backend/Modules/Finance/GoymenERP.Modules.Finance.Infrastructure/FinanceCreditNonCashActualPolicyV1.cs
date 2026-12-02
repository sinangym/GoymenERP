using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Additional FNS-D129 source shape and exact conservation checks. The existing native movement policy still validates
/// the containing source. This neither authorizes a write nor proves a retained debt/bank occurrence; the native owner
/// must re-read those facts under its own transaction and fresh authority. No interest, tax, rate or bank net is computed.
/// </summary>
public static class FinanceCreditNonCashActualPolicyV1
{
    public const int OccurrenceReferenceMaximumLength = 200;
    public const string InvalidActualCode = "credit_non_cash_actual_invalid";
    public const string InvalidDebtCode = "credit_non_cash_original_debt_invalid";
    public const string InvalidSettlementCode = "credit_non_cash_principal_settlement_invalid";

    public static IReadOnlyList<ValidationIssue> ValidateCompensation(CreditMovementProposeV1 source,
        CreditNonCashActualV1? actual)
    {
        ArgumentNullException.ThrowIfNull(source);
        var issues = Common(source, actual);
        if (source.Kind != CreditMovementKindV1.NonCashCompensation)
            issues.Add(new("kind", InvalidActualCode));
        if (actual is null) return issues;
        if (actual.Funding is not { } funding || !Enum.IsDefined(funding) || actual.OriginalDebt is not null)
            issues.Add(new("nonCashActual", InvalidActualCode));
        var principal = Principal(source);
        if (principal is null || principal.Value.IsZero)
            issues.Add(new("components", "credit_movement_principal_required"));
        switch (actual.Funding)
        {
            case CreditNonCashFundingV1.BankOwnFunds:
                if (source.BankEffect is not null || actual.PrincipalSettledAtCompensation is not null)
                    issues.Add(new("bankEffect", "credit_non_cash_bank_funds_are_not_company_money"));
                break;
            case CreditNonCashFundingV1.CompanyDirectDebit:
                if (!ValidBank(source.BankEffect)) issues.Add(new("bankEffect", InvalidActualCode));
                if (!Amount(actual.PrincipalSettledAtCompensation, out var settled) || principal is null
                    || settled.CompareTo(principal.Value) > 0
                    || source.BankEffect is not { } bank || !Amount(bank.Amount, out var debit)
                    || settled.CompareTo(debit) > 0)
                    issues.Add(new("nonCashActual.principalSettledAtCompensation", InvalidSettlementCode));
                break;
        }
        return issues;
    }

    public static IReadOnlyList<ValidationIssue> ValidateRepayment(CreditMovementProposeV1 source,
        CreditNonCashActualV1? actual)
    {
        ArgumentNullException.ThrowIfNull(source);
        var issues = Common(source, actual);
        if (source.Kind != CreditMovementKindV1.NonCashRepayment)
            issues.Add(new("kind", InvalidActualCode));
        if (actual is null) return issues;
        if (actual.Funding is not null || actual.PrincipalSettledAtCompensation is not null)
            issues.Add(new("nonCashActual", InvalidActualCode));
        if (actual.OriginalDebt is not { } debt || debt.CompensationMovementId == Guid.Empty
            || !Version(debt.ExpectedCompensationVersion))
            issues.Add(new("nonCashActual.originalDebt", InvalidDebtCode));
        if (!ValidBank(source.BankEffect)) issues.Add(new("bankEffect", InvalidActualCode));
        // The same-currency principal reduction cannot exceed the actual company bank outflow.
        // This is not a component-total or interest/fee allocation formula.
        if (Principal(source) is not { } principal
            || (source.BankEffect is { } bank && Amount(bank.Amount, out var debit)
                && principal.CompareTo(debit) > 0))
            issues.Add(new("components", InvalidSettlementCode));
        // No principal component means an explicitly documented interest/fee-only payment, never an inferred reduction.
        return issues;
    }

    /// <summary>
    /// A new actual occurrence is unique across kinds, document revisions and credit accounts for the same lender.
    /// Payload/receipt hashing separately retains the full document revision and all raw supplied fields.
    /// </summary>
    public static string OccurrenceIdentityHash(Guid companyId, Guid lenderCompanyPartyAccountId,
        CreditMovementProposeV1 source, CreditNonCashActualV1 actual)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(actual);
        if (companyId == Guid.Empty || lenderCompanyPartyAccountId == Guid.Empty || !ValidOccurrence(source, actual))
            throw new ArgumentException("The actual non-cash source identity is incomplete.");
        return FinanceCreditAccountService.PayloadHash("finance.credit.non-cash-occurrence.v1",
            new { companyId, lenderCompanyPartyAccountId, source.SourceDocument.Reference,
                source.SourceDocument.DocumentDate, actual.OccurrenceReference });
    }

    /// <summary>The actual company bank payment is not made new by selecting another credit, kind or document revision.</summary>
    public static string BankPaymentIdentityHash(Guid companyId, CreditBankEffectV1 bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (companyId == Guid.Empty || !ValidBank(bank))
            throw new ArgumentException("The actual company bank payment identity is incomplete.");
        return FinanceCreditAccountService.PayloadHash("finance.credit.non-cash-bank-payment.v1",
            new { companyId, bank.BankAccountId, bank.SourceReference });
    }

    // For the existing credit outstanding/limit assessment only, using its own exact decimal representation.
    // This is principal conservation, never a new valuation, payment allocation engine or component-total formula.
    internal static bool TryDebtDelta(CreditMovementProposeV1 source, CreditNonCashActualV1? actual,
        out FinanceExactDecimalText delta)
    {
        delta = default;
        if (source.Kind == CreditMovementKindV1.NonCashCompensation)
        {
            if (ValidateCompensation(source, actual).Count != 0 || Principal(source) is not { } principal) return false;
            if (actual!.Funding == CreditNonCashFundingV1.BankOwnFunds) delta = principal;
            else
            {
                if (!Amount(actual.PrincipalSettledAtCompensation, out var settled)) return false;
                delta = principal.Subtract(settled);
            }
            return true;
        }
        if (source.Kind != CreditMovementKindV1.NonCashRepayment || ValidateRepayment(source, actual).Count != 0
            || Principal(source) is not { } repaid) return false;
        delta = new(-repaid.Unscaled, repaid.Scale);
        return true;
    }

    private static List<ValidationIssue> Common(CreditMovementProposeV1 source, CreditNonCashActualV1? actual)
    {
        var issues = new List<ValidationIssue>();
        if (actual is null || !ValidOccurrence(source, actual)) issues.Add(new("nonCashActual", InvalidActualCode));
        if (source.ReplacesOpeningMovementId is not null || source.ExpectedOpeningMovementVersion is not null)
            issues.Add(new("replacesOpeningMovementId", InvalidActualCode));
        return issues;
    }

    private static bool ValidOccurrence(CreditMovementProposeV1 source, CreditNonCashActualV1 actual) =>
        FinanceCreditMovementPolicyV1.Text(actual.OccurrenceReference, OccurrenceReferenceMaximumLength)
        && source.SourceDocument is { } document && FinanceCreditMovementPolicyV1.Text(document.Reference, 200)
        && FinanceCreditMovementPolicyV1.Text(document.Revision, 100) && document.DocumentDate != default;

    private static bool ValidBank(CreditBankEffectV1? bank) => bank is not null && bank.BankAccountId != Guid.Empty
        && FinanceCreditMovementPolicyV1.Amount(bank.Amount, false) && FinanceCreditMovementPolicyV1.Text(bank.SourceReference, 200);

    private static bool Amount(string? text, out FinanceExactDecimalText amount)
    {
        amount = default;
        return text is { Length: <= 128 } && FinanceExactDecimalText.TryParseNonNegative(text, out amount);
    }

    private static FinanceExactDecimalText? Principal(CreditMovementProposeV1 source)
    {
        if (source.Components is not { Count: > 0 and <= 7 } || source.Components.Any(x => x is null)) return null;
        var principal = source.Components.Where(x => x.Kind == "principal").ToArray();
        if (principal.Length == 0) return new FinanceExactDecimalText(0, 0);
        return principal.Length == 1 && Amount(principal[0].Amount, out var amount) ? amount : null;
    }

    private static bool Version(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture,
        out var version) && version > 0 && version.ToString(CultureInfo.InvariantCulture) == value;
}
