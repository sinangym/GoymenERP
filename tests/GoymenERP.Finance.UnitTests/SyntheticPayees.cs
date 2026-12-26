using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D249 (2a): SENTETIK payee owners for the expense payment tests — one active employee and one active party account of
/// any company the test asks about; every other identity is not found.
/// </summary>
internal sealed class SyntheticPayees : IFinanceExpenseClaimEmployeePortV1, IFinancePartyAccountPort
{
    public static readonly Guid EmployeeId = Guid.Parse("f2490000-0000-4000-8000-000000000001");
    public static readonly Guid EmployeeUserId = Guid.Parse("f2490000-0000-4000-8000-000000000002");
    public static readonly Guid PartyId = Guid.Parse("f2490000-0000-4000-8000-000000000003");
    public static readonly Guid PartyAccountId = Guid.Parse("f2490000-0000-4000-8000-000000000004");

    public static ExpensePaymentPayeeV1 Employee => new(ExpensePaymentPayeeKindV1.Employee, EmployeeId, null, null);

    public static ExpensePaymentPayeeV1 Party => new(ExpensePaymentPayeeKindV1.Party, null, PartyId, PartyAccountId);

    public Task<FinanceExpenseClaimEmployeeAnswerV1> GetAsync(Guid companyId, Guid employeeId, CancellationToken cancellationToken) =>
        Task.FromResult(employeeId == EmployeeId
            ? new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.Found,
                new FinanceExpenseClaimEmployeeV1(EmployeeId, "SENTETIK-P1", "SENTETIK Personel", EmployeeUserId, true))
            : new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null));

    public Task<FinanceExpenseClaimEmployeeAnswerV1> FindByUserAsync(Guid companyId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null));

    public Task<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?> ListActiveAsync(Guid companyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?>([]);

    public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken) =>
        Task.FromResult(partyId == PartyId && companyAccountId == PartyAccountId
            ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                new PartyAccountEligibility(PartyId, PartyAccountId, context.CompanyId, true, IsPartyActive: true))
            : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
}
