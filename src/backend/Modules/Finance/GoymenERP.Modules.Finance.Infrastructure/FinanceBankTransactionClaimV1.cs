using System.Data;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// <c>ConfirmerExcluded</c>: the person who confirmed the bank number
/// is the one finalising the source now, or prepared or recorded it; another person must finalise it.
/// </summary>
internal enum FinanceBankClaimOutcomeV1 { Staged, Unavailable, AlreadyClaimed, ConfirmerExcluded }

internal static class FinanceBankTransactionClaimV1
{
    internal const string UnavailableCode = "bank_transaction_verified_evidence_unavailable";
    internal const string DuplicateCode = "bank_transaction_already_claimed";
    /// <summary>inceleme-A: the bank number's confirmer finalises, prepared or recorded this source; another person must.</summary>
    internal const string ConfirmerCode = "bank_transaction_confirmer_excluded";

    internal static CommandOutcome OutcomeOf(FinanceBankClaimOutcomeV1 claim) =>
        claim is FinanceBankClaimOutcomeV1.AlreadyClaimed or FinanceBankClaimOutcomeV1.ConfirmerExcluded
            ? CommandOutcome.ValidationFailed : CommandOutcome.Unavailable;

    internal static string CodeOf(FinanceBankClaimOutcomeV1 claim) => claim switch
    {
        FinanceBankClaimOutcomeV1.AlreadyClaimed => DuplicateCode,
        FinanceBankClaimOutcomeV1.ConfirmerExcluded => ConfirmerCode,
        _ => UnavailableCode,
    };

    internal static async Task<FinanceBankClaimOutcomeV1> VerifyAndStageAsync(FinanceDbContext db,
        IFinanceBankTransactionEvidenceV1? issuer, FinanceContext context, FinanceBankTransactionRequestV1 facts,
        Func<Task<bool>> fresh, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (issuer is null || context.CompanyId != facts.CompanyId || !await fresh())
            return FinanceBankClaimOutcomeV1.Unavailable;
        FinanceVerifiedBankTransactionV1? proof;
        try { proof = await issuer.ReadVerifiedAsync(context, facts, token); }
        catch (Exception error) when (error is not OperationCanceledException) { return FinanceBankClaimOutcomeV1.Unavailable; }
        if (!await fresh() || !Matches(facts, proof)) return FinanceBankClaimOutcomeV1.Unavailable;
        FinanceVerifiedBankTransactionV1? current;
        try { current = await issuer.ReadVerifiedAsync(context, facts, token); }
        catch (Exception error) when (error is not OperationCanceledException) { return FinanceBankClaimOutcomeV1.Unavailable; }
        if (!await fresh() || current != proof) return FinanceBankClaimOutcomeV1.Unavailable;
        // inceleme-A: the two-person rule holds when the source is finalised, in the same transaction as the claim: the
        // confirmer of the number is never the one finalising it now, nor its preparer or recorder (read again here).
        // inceleme: an evidence that names no confirmer proves nothing here (fail closed).
        if (string.IsNullOrWhiteSpace(current!.ConfirmedBy)) return FinanceBankClaimOutcomeV1.Unavailable;
        var people = await FinanceBankSourceFactsV1.PeopleAsync(db, facts.CompanyId, facts.SourceKind, facts.SourceId, token);
        if (people is null) return FinanceBankClaimOutcomeV1.Unavailable;
        if (people.Append(context.ActorId).Any(person => GoymenERP.BuildingBlocks.Work.WorkInboxRulesV1.SameUser(person, current.ConfirmedBy)))
            return FinanceBankClaimOutcomeV1.ConfirmerExcluded;
        return await StageAsync(db, facts, current, token);
    }

    internal static bool Matches(FinanceBankTransactionRequestV1 request, FinanceVerifiedBankTransactionV1? proof) =>
        request.CompanyId != Guid.Empty && request.BankAccountId != Guid.Empty && request.CurrencyId != Guid.Empty
        && request.SourceId != Guid.Empty && request.Direction is FinanceBankDirectionV1.Incoming or FinanceBankDirectionV1.Outgoing
        && Enum.IsDefined(request.SourceKind) && request.TransactionOn != default
        && FinanceCreditMovementPolicyV1.Amount(request.Amount, false)
        && proof is not null && proof.Facts == request && proof.EvidenceId != Guid.Empty
        && FinanceCreditMovementPolicyV1.Text(proof.EvidenceVersion, 128)
        && FinanceCreditMovementPolicyV1.Text(proof.BankTransactionIdentity, 512);

    internal static async Task<FinanceBankClaimOutcomeV1> StageAsync(FinanceDbContext db,
        FinanceBankTransactionRequestV1 request, FinanceVerifiedBankTransactionV1? proof, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!db.MatchesBankClaimCompany(request.CompanyId) || !Matches(request, proof)) return FinanceBankClaimOutcomeV1.Unavailable;
        // No standalone save or transaction: claim and native effect must commit or roll back together.
        // Synthetic InMemory fixtures exercise policy only; they do not establish concurrency acceptance.
        if (db.Database.IsRelational() && (db.Database.CurrentTransaction is not { } transaction
            || transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable))
            return FinanceBankClaimOutcomeV1.Unavailable;
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(proof!.BankTransactionIdentity)));
        if (db.BankTransactionClaims.Local.Any(x => x.CompanyId == request.CompanyId && x.BankAccountId == request.BankAccountId
                && (x.IdentityHash == identity || x.SourceKind == (int)request.SourceKind && x.SourceId == request.SourceId))
            || await db.BankTransactionClaims.AsNoTracking().AnyAsync(x => x.CompanyId == request.CompanyId
                && x.BankAccountId == request.BankAccountId && (x.IdentityHash == identity
                    || x.SourceKind == (int)request.SourceKind && x.SourceId == request.SourceId), token))
            return FinanceBankClaimOutcomeV1.AlreadyClaimed;
        db.BankTransactionClaims.Add(new FinanceBankTransactionClaimRow
        {
            CompanyId = request.CompanyId, BankAccountId = request.BankAccountId, IdentityHash = identity,
            SourceKind = (int)request.SourceKind, SourceId = request.SourceId, CurrencyId = request.CurrencyId,
            AmountText = request.Amount, TransactionOn = request.TransactionOn, Direction = (int)request.Direction,
            EvidenceId = proof.EvidenceId, EvidenceVersion = proof.EvidenceVersion
        });
        return FinanceBankClaimOutcomeV1.Staged;
    }
}
