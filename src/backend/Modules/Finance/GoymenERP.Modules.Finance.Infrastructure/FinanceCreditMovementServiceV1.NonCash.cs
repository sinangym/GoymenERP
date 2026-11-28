using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceCreditMovementServiceV1
{
    // Called by the native Sources path before staging a proposal or applying its approval. Prior still runs first:
    // an original-key replay returns its retained native answer, never a new settlement of today's remaining debt.
    private async Task<CreditMovementResultV1?> NonCashActualRefusalAsync(FinanceContext context, FinanceAction action,
        CreditMovementProposeV1 source, CreditAccountRow account, Guid? ownMovementId, CancellationToken token)
    {
        var compensation = source.Kind == CreditMovementKindV1.NonCashCompensation;
        if (!compensation && source.Kind != CreditMovementKindV1.NonCashRepayment)
            return source.NonCashActual is null ? null : NonCashFailure("nonCashActual", FinanceCreditNonCashActualPolicyV1.InvalidActualCode);
        var actual = source.NonCashActual;
        var issues = compensation ? FinanceCreditNonCashActualPolicyV1.ValidateCompensation(source, actual)
            : FinanceCreditNonCashActualPolicyV1.ValidateRepayment(source, actual);
        if (issues.Count != 0) return Failure(context, CommandOutcome.ValidationFailed, [.. issues]);
        if (account.CompanyId != context.CompanyId || account.Id != source.CreditAccountId
            || account.CreditGroup != FinanceCreditAccountService.NonCashGroup
            || account.LenderCompanyPartyAccountId is not { } lender || lender == Guid.Empty)
            return NonCashFailure("creditAccountId", "credit_non_cash_account_required");

        if (await Fresh() is { } before) return before;
        // One company-wide range read under the native SERIALIZABLE transaction. The source/payment keys deliberately
        // exclude credit-account and kind, so two credits cannot accept the same actual payment concurrently.
        // Join only the existing owner parent; no other module's table or an N+1 profile/read loop is involved.
        var retained = await (from movement in db.CreditMovements.AsNoTracking()
            join parent in db.CreditAccounts.AsNoTracking()
                on new { movement.CompanyId, Id = movement.CreditAccountId } equals new { parent.CompanyId, parent.Id }
            where movement.CompanyId == context.CompanyId && parent.CompanyId == context.CompanyId
                && (movement.Kind == (int)CreditMovementKindV1.NonCashCompensation || movement.Kind == (int)CreditMovementKindV1.NonCashRepayment)
                && (movement.Status == 1 || movement.Status == 2) && movement.Id != ownMovementId
            select new { Movement = movement, Parent = parent }).ToArrayAsync(token);
        if (await Fresh() is { } afterRead) return afterRead;

        var occurrence = FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(context.CompanyId, lender, source, actual!);
        var payment = source.BankEffect is { } bank
            ? FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(context.CompanyId, bank) : null;
        var sources = new Dictionary<Guid, CreditMovementProposeV1>();
        foreach (var entry in retained)
        {
            token.ThrowIfCancellationRequested();
            var row = entry.Movement;
            CreditMovementProposeV1? stored;
            try { stored = JsonSerializer.Deserialize<CreditMovementProposeV1>(row.SourceJson, Json); }
            catch (JsonException) { return Unreadable(); }
            if (stored?.NonCashActual is not { } facts || stored.CreditAccountId != row.CreditAccountId
                || (int)stored.Kind != row.Kind || row.CurrencyId != entry.Parent.CurrencyId
                || entry.Parent.CreditGroup != FinanceCreditAccountService.NonCashGroup
                || entry.Parent.Status != FinanceCreditAccountService.Approved
                || entry.Parent.LenderCompanyPartyAccountId is not { } storedLender || storedLender == Guid.Empty
                || !FinanceCreditMovementPolicyV1.Text(row.ProposedBy, 128)
                || FinanceCreditMovementPolicyV1.Validate(stored).Count != 0
                || !FinanceCreditNonCashActualPolicyV1.TryDebtDelta(stored, facts, out _)
                || row.SourceIdentityHash != FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(context.CompanyId, storedLender, stored, facts)
                || row.BankAccountId != stored.BankEffect?.BankAccountId || row.BankAmountText != stored.BankEffect?.Amount
                || row.Status == 1 && (row.Version != 1 || row.DecidedBy is not null || row.DecidedAtUtc is not null || row.RejectionReason is not null)
                || row.Status == 2 && (row.Version != 2 || string.IsNullOrWhiteSpace(row.DecidedBy)
                    || row.DecidedBy == row.ProposedBy || row.DecidedAtUtc is null || row.RejectionReason is not null))
                return Unreadable();
            if (row.SourceIdentityHash == occurrence)
                return NonCashFailure("nonCashActual.occurrenceReference", "credit_non_cash_occurrence_already_recorded");
            if (payment is not null && stored.BankEffect is { } oldBank
                && FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(context.CompanyId, oldBank) == payment)
                return NonCashFailure("bankEffect.sourceReference", "credit_non_cash_bank_payment_already_recorded");
            sources.Add(row.Id, stored);
        }

        if (!compensation)
        {
            var reference = actual!.OriginalDebt!;
            var origin = retained.SingleOrDefault(x => x.Movement.Id == reference.CompensationMovementId);
            if (origin is null) return NonCashFailure("nonCashActual.originalDebt", "credit_non_cash_original_debt_not_found");
            var row = origin.Movement;
            if (row.Status != 2 || row.Kind != (int)CreditMovementKindV1.NonCashCompensation
                || row.CreditAccountId != account.Id || row.CurrencyId != account.CurrencyId
                || reference.ExpectedCompensationVersion != row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return Failure(context, CommandOutcome.VersionConflict,
                    new ValidationIssue("nonCashActual.originalDebt", "credit_non_cash_original_debt_changed"));
            if (!FinanceCreditNonCashActualPolicyV1.TryDebtDelta(sources[row.Id], sources[row.Id].NonCashActual, out var remaining))
                return Unreadable();
            foreach (var paid in retained.Where(x => x.Movement.Status == 2 && x.Movement.Kind == (int)CreditMovementKindV1.NonCashRepayment))
            {
                var paidSource = sources[paid.Movement.Id];
                if (paidSource.NonCashActual!.OriginalDebt!.CompensationMovementId != row.Id) continue;
                if (paid.Movement.CreditAccountId != row.CreditAccountId || paid.Movement.CurrencyId != row.CurrencyId
                    || paidSource.NonCashActual.OriginalDebt.ExpectedCompensationVersion != reference.ExpectedCompensationVersion
                    || !FinanceCreditNonCashActualPolicyV1.TryDebtDelta(paidSource, paidSource.NonCashActual, out var delta))
                    return Unreadable();
                remaining = remaining.Add(delta);
            }
            // Pending proposals do not consume debt. The final approval repeats this read in the same transaction;
            // a concurrent partial repayment therefore cannot commit using the other approval's old remainder.
            if (remaining.Unscaled.Sign < 0) return Unreadable();
            if (!FinanceCreditNonCashActualPolicyV1.TryDebtDelta(source, actual, out var candidate)) return Unreadable();
            if (remaining.Add(candidate).Unscaled.Sign < 0)
                return NonCashFailure("components", "credit_non_cash_repayment_exceeds_remaining_principal");
        }
        return await Fresh();

        CreditMovementResultV1 NonCashFailure(string field, string code) =>
            Failure(context, CommandOutcome.ValidationFailed, new ValidationIssue(field, code));
        CreditMovementResultV1 Unreadable() => Failure(context, CommandOutcome.Unavailable,
            new ValidationIssue("nonCashActual", "credit_non_cash_retained_source_unavailable"));
        async Task<CreditMovementResultV1?> Fresh()
        {
            token.ThrowIfCancellationRequested();
            var answer = await Fence(context, action, token);
            token.ThrowIfCancellationRequested();
            return answer;
        }
    }
}
