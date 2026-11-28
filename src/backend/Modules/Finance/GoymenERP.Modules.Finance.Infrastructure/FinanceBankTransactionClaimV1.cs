using System.Data;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

internal enum FinanceBankClaimOutcomeV1 { Staged, Unavailable, AlreadyClaimed }

internal static class FinanceBankTransactionClaimV1
{
    internal const string UnavailableCode = "bank_transaction_verified_evidence_unavailable";
    internal const string DuplicateCode = "bank_transaction_already_claimed";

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
