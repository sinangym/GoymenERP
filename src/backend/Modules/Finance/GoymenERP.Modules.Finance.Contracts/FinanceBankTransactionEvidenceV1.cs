namespace GoymenERP.Modules.Finance.Contracts;

public enum FinanceBankDirectionV1 { Incoming = 1, Outgoing = 2 }
public enum FinanceBankSourceV1 { CreditMovement = 1, ManualPayment = 2, ExpensePayment = 3, Receipt = 4, InstrumentCollection = 5, TreasuryTransfer = 6, GivenInstrumentPayment = 7 }

/// <summary>Native facts to verify. This is not a client-supplied bank reference or a payment instruction.</summary>
public sealed record FinanceBankTransactionRequestV1(Guid CompanyId, Guid BankAccountId, Guid CurrencyId,
    string Amount, DateOnly TransactionOn, FinanceBankDirectionV1 Direction, FinanceBankSourceV1 SourceKind, Guid SourceId);

/// <summary>
/// Returned only by a trusted bank-evidence owner. File Reference, parser fingerprints, user confirmation and
/// caller-provided text are not verified bank transaction identities. The issuer must re-read current evidence.
/// Source binding must itself be verified; matching date/amount/description is not evidence of identity.
/// </summary>
public sealed record FinanceVerifiedBankTransactionV1(FinanceBankTransactionRequestV1 Facts,
    string BankTransactionIdentity, Guid EvidenceId, string EvidenceVersion);

/// <summary>No implementation means unavailable, never permission to finalize an unverified bank leg.</summary>
public interface IFinanceBankTransactionEvidenceV1
{
    Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context,
        FinanceBankTransactionRequestV1 request, CancellationToken cancellationToken);
}
