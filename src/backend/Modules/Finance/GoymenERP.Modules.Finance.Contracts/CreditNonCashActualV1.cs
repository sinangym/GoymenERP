using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>FNS-D129: whose money actually funded this compensation, never inferred from a guarantee amount.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CreditNonCashFundingV1>))]
public enum CreditNonCashFundingV1
{
    BankOwnFunds = 1,
    CompanyDirectDebit = 2
}

/// <summary>The exact retained approved compensation whose unpaid principal this real payment settles.</summary>
public sealed record CreditNonCashDebtReferenceV1(Guid CompensationMovementId, string ExpectedCompensationVersion);

/// <summary>
/// Additional actual-source facts for the distinct non-cash compensation/repayment movement kinds.
/// OccurrenceReference identifies the documented partial occurrence within the source document; it is not a new
/// approval, a generated substitute for missing evidence, or a permission. BankEffect remains the ONE actual company
/// bank leg on the containing source. BankOwnFunds has neither that leg nor PrincipalSettledAtCompensation.
/// A direct debit states the principal settled by that same actual leg explicitly, including explicit zero when the
/// documented debit contains only other components. No component is derived from the bank total.
/// Repayment instead binds OriginalDebt and uses the containing source's documented principal component.
/// This carrier is absent on legacy kinds; their constructor, JSON, command hashes and retained receipts stay unchanged.
/// </summary>
public sealed record CreditNonCashActualV1(string OccurrenceReference, CreditNonCashFundingV1? Funding,
    CreditNonCashDebtReferenceV1? OriginalDebt, string? PrincipalSettledAtCompensation);
