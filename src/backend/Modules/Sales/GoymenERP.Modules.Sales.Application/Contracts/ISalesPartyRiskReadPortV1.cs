using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// MOD-01 (Satış hazırlık planı v1 §5): the Sales-declared read port the CUSTOMER-FINANCE OWNER answers with the risk inputs of
/// one customer account — its open receivables, its credit limit and its collateral (DEC-FIN-007 / DEC-FIN-009). The owner
/// implements it over its own company-filtered store and registers it in its own module (the
/// <see cref="ISalesOrderDeliveryReadPortV1"/> shape); Sales never reads another module's tables and keeps no copy.
/// <para>
/// The port carries NO authority: the consumer (the Sales risk-check read) measures its own permission before and after asking.
/// It reads under the caller's server-resolved company only — another company's records are invisible — and it CREATES NOTHING.
/// Every figure says whether its owner answered: an input without owner data on main is <see cref="SalesPartyRiskFigureStateV1.NoSource"/>
/// and an owner that cannot answer is <see cref="SalesPartyRiskFigureStateV1.Unavailable"/> — never a zero.
/// </para>
/// </summary>
public interface ISalesPartyRiskReadPortV1
{
    /// <summary>The risk inputs of <paramref name="partyId"/>'s <paramref name="companyAccountId"/> in the context company.</summary>
    Task<SalesPartyRiskReadAnswerV1> ReadPartyRiskAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default);
}

/// <summary>Whether the owner answered one figure.</summary>
public enum SalesPartyRiskFigureStateV1
{
    /// <summary>The owner cannot answer (its own failure, a malformed record): fail-closed, never a default.</summary>
    Unavailable = 0,

    /// <summary>No owner record of this figure exists on main yet (no credit-limit or collateral master): never zero.</summary>
    NoSource = 1,

    /// <summary>The owner's recorded figure; an empty amount list is a recorded zero (e.g. no open receivable).</summary>
    Available = 2,
}

/// <summary>
/// The owner's answer for one customer account of the context company. <paramref name="Collateral"/> is reported for the screen
/// only: it is a net-risk input (DEC-FIN-007 note, OPEN-010 haircut) and never enters the gross risk.
/// <para>
/// <paramref name="BalanceDeductions"/> (SAT-D492, SAT-D488–SAT-D491, SAT-D494): when the owner answers it, its
/// <paramref name="OpenReceivables"/> are the GROSS open receivables (not netted) and this figure lists, per currency, what the
/// risk's balance component deducts — the customer's unallocated payments and received advances/overpayments (SAT-D52: a
/// cheque or DBS not yet paid is not a payment) and the account's open supplier invoices, due or not (SAT-D490; a supplier
/// advance we gave is neither, SAT-D494). The consumer nets both in TL at the check day's rate and floors the result at zero
/// (<c>SalesCustomerRiskCalculator</c>). Null: an owner that does not separate them (its receivables are already net per
/// currency, the pre-SAT-D492 shape).
/// </para>
/// <para>
/// <paramref name="DocumentaryRisk"/> (SAT-D492 with SINAN-CEVAP 7545199574 §3, FNS-D31 (2)): the customer's received cheques
/// and notes not yet collected (in the portfolio or at the bank), per currency. The receivable they cover is taken out of the
/// balance component (never netted with supplier debt or advances) and the instruments are added after the zero floor as
/// documentary risk. Null: an owner that does not answer it (nothing is moved out of the balance).
/// </para>
/// <para>
/// <paramref name="DocumentaryRiskCovering"/> (P2-f3; SINAN-CEVAP 7545199574 §1 and 7555933914 items 2 and 5): the part of
/// <paramref name="DocumentaryRisk"/>, per currency, whose receivable is still OPEN and is therefore taken out of the balance.
/// An instrument whose receivable is already closed — an opening instrument (its opening receivable is written and closed by
/// the instrument, Mikro's way) or one endorsed to a supplier (the customer is credited at endorsement) — is only ADDED after
/// the floor, never taken out. Null: all of the documentary risk covers an open receivable (the pre-P2-f meaning). When
/// present it is never more than <paramref name="DocumentaryRisk"/> in any currency.
/// </para>
/// </summary>
public sealed record SalesPartyRiskReadAnswerV1(
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    SalesPartyRiskFigureV1 OpenReceivables,
    SalesPartyRiskFigureV1 CreditLimit,
    SalesPartyRiskFigureV1 Collateral,
    SalesPartyRiskFigureV1? BalanceDeductions = null,
    SalesPartyRiskFigureV1? DocumentaryRisk = null,
    SalesPartyRiskFigureV1? DocumentaryRiskCovering = null);

/// <summary>
/// One figure: its state, the owner's stable source name, the amounts per currency (exact, never converted or rounded), whether
/// those amounts include taxes (null when the notion does not apply, as for a limit) and the owner's stable reason when it is
/// not available.
/// </summary>
public sealed record SalesPartyRiskFigureV1(
    SalesPartyRiskFigureStateV1 State,
    string Source,
    IReadOnlyList<SalesPartyRiskAmountV1> Amounts,
    bool? IncludesTax,
    string? ReasonCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SalesPartyRiskPolicyProofV1>? PolicyProofs = null);

/// <summary>K6 evidence only: the real collateral revision and actual type/bank policy rate used by its owner.
/// These facts do not enter the gross-risk formula and are withheld with the figure's amounts.</summary>
public sealed record SalesPartyRiskPolicyProofV1(Guid CompanyId, Guid CollateralId, string CollateralRevision,
    Guid CollateralTypeId, string TypeVersion, Guid? BankInstitutionId, string? BankSourceVersion,
    string RatePercent, string SourceVersion, string Scope, DateOnly BusinessDate);

/// <summary>One exact amount of a figure in one currency (the Settings currency identity).</summary>
public sealed record SalesPartyRiskAmountV1(Guid CurrencyId, decimal Amount);
