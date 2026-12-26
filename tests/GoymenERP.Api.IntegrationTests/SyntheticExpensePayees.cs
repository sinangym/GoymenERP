using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D249 (2a): SENTETIK payee owners for the expense payment SQL tests — one active employee and one active party account of
/// any company the test asks about; every other identity is not found. The real owners are the Organization employee reader
/// and the party account port (host composition).
/// </summary>
internal sealed class SyntheticExpensePayees : IFinanceExpenseClaimEmployeePortV1, IFinancePartyAccountPort
{
    public static readonly SyntheticExpensePayees Instance = new();
    public static readonly Guid EmployeeId = Guid.Parse("e2490000-0000-4000-8000-000000000001");
    public static readonly Guid EmployeeUserId = Guid.Parse("e2490000-0000-4000-8000-000000000002");
    public static readonly Guid PartyId = Guid.Parse("e2490000-0000-4000-8000-000000000003");
    public static readonly Guid PartyAccountId = Guid.Parse("e2490000-0000-4000-8000-000000000004");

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
