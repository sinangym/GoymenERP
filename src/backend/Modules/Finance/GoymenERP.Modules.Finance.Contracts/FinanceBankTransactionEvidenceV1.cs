using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<FinanceBankDirectionV1>))]
public enum FinanceBankDirectionV1 { Incoming = 1, Outgoing = 2 }
[JsonConverter(typeof(JsonStringEnumConverter<FinanceBankSourceV1>))]
/// <remarks>FNS-D258: <c>EmployeeAdvanceMovement</c> is an employee advance paid from or refunded into a bank account.</remarks>
public enum FinanceBankSourceV1 { CreditMovement = 1, ManualPayment = 2, ExpensePayment = 3, Receipt = 4, InstrumentCollection = 5, TreasuryTransfer = 6, GivenInstrumentPayment = 7, EmployeeAdvanceMovement = 8 }

/// <summary>Native facts to verify. This is not a client-supplied bank reference or a payment instruction.</summary>
public sealed record FinanceBankTransactionRequestV1(Guid CompanyId, Guid BankAccountId, Guid CurrencyId,
    string Amount, DateOnly TransactionOn, FinanceBankDirectionV1 Direction, FinanceBankSourceV1 SourceKind, Guid SourceId);

/// <summary>
/// Returned only by a trusted bank-evidence owner. File Reference, parser fingerprints, user confirmation and
/// caller-provided text are not verified bank transaction identities. The issuer must re-read current evidence.
/// Source binding must itself be verified; matching date/amount/description is not evidence of identity.
/// </summary>
/// <remarks>
/// <c>ConfirmedBy</c>: the person who confirmed the bank number; the claim refuses a finalisation by that person.
/// The confirmation itself (S02 P3) already refused a confirmer who prepared, saved in between, revised or recorded the source
/// (FinanceBankSourceFactsV1.PeopleAsync; the module README lists them per kind). Null only for an evidence that names no confirmer
/// (synthetic fixtures).
/// </remarks>
public sealed record FinanceVerifiedBankTransactionV1(FinanceBankTransactionRequestV1 Facts,
    string BankTransactionIdentity, Guid EvidenceId, string EvidenceVersion, string? ConfirmedBy = null);

/// <summary>No implementation means unavailable, never permission to finalize an unverified bank leg.</summary>
public interface IFinanceBankTransactionEvidenceV1
{
    Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context,
        FinanceBankTransactionRequestV1 request, CancellationToken cancellationToken);
}
