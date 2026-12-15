using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// E-35 (FNS-D206): the draft-context read with <c>treasuryKind=Cash</c>, on SYNTHETIC owners. It is read under the cash
/// account read authority, through the cash account owner only (never the bank reader); only an approved, active account
/// without a pending passivation is usable; the view says Cash and carries the cash account in its V1 treasury member; a bank
/// read keeps its JSON without <c>treasuryKind</c>; a host without the cash owner is unavailable.
/// </summary>
public sealed class DraftReadContextCashTests
{
    [Fact]
    public async Task A_cash_context_reads_the_approved_cash_account_under_the_cash_read_authority_only()
    {
        var f = new Fixture();
        var result = await f.Read(FinanceTreasuryAccountKindV1.Cash);

        Assert.Equal(DraftReadOutcome.Found, result.Outcome);
        var view = result.Resource!;
        Assert.Equal(FinanceTreasuryAccountKindV1.Cash, view.TreasuryKind);
        Assert.Equal((f.Cash.Id, "SENTETIK kasa", f.Cash.CurrencyId, "7"),
            (view.BankAccount.Id, view.BankAccount.DisplayName, view.BankAccount.CurrencyId, view.BankAccount.Version));
        Assert.Equal(0, f.BankReads);
        Assert.Equal(1, f.CashReads);
        Assert.All(f.Actions, action => Assert.Equal(FinanceAction.ReadCashAccounts, action));
        var json = JsonSerializer.Serialize(view, FinanceJson.CreateOptions());
        Assert.Contains("\"treasuryKind\":\"Cash\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("amount", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_bank_context_keeps_its_V1_shape_and_never_asks_the_cash_owner()
    {
        var f = new Fixture();
        var result = await f.Read(null);

        Assert.Equal(DraftReadOutcome.Found, result.Outcome);
        Assert.Null(result.Resource!.TreasuryKind);
        Assert.Equal(0, f.CashReads);
        Assert.All(f.Actions, action => Assert.Equal(FinanceAction.ReadBankAccounts, action));
        Assert.DoesNotContain("treasuryKind",
            JsonSerializer.Serialize(result.Resource, FinanceJson.CreateOptions()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("proposed")]
    [InlineData("passive")]
    [InlineData("inactive")]
    [InlineData("passivation-pending")]
    [InlineData("missing")]
    public async Task A_cash_account_that_cannot_take_a_receipt_reads_as_not_found(string defect)
    {
        var f = new Fixture();
        f.Cash = defect switch
        {
            "proposed" => f.Cash with { Status = CashAccountStatus.Proposed, IsActive = false },
            "passive" => f.Cash with { Status = CashAccountStatus.Passive, IsActive = false },
            "inactive" => f.Cash with { IsActive = false },
            "passivation-pending" => f.Cash with { PendingChange = CashAccountStateChange.Passivation },
            _ => f.Cash,
        };
        f.CashFound = defect != "missing";

        var result = await f.Read(FinanceTreasuryAccountKindV1.Cash);

        Assert.Equal(DraftReadOutcome.NotFound, result.Outcome);
        Assert.Null(result.Resource);
        Assert.Equal(0, f.SettingsReads);
    }

    [Fact]
    public async Task Without_the_cash_owner_the_cash_context_is_unavailable_and_without_the_cash_read_it_is_denied()
    {
        var withoutOwner = new Fixture { WithCashOwner = false };
        var unavailable = await withoutOwner.Read(FinanceTreasuryAccountKindV1.Cash);
        Assert.Equal((DraftReadOutcome.Unavailable, "finance_bank_source_unavailable"), (unavailable.Outcome, unavailable.Code));
        Assert.Equal(0, withoutOwner.BankReads);

        var denied = new Fixture { Permission = PermissionDecision.Denied };
        var refused = await denied.Read(FinanceTreasuryAccountKindV1.Cash);
        Assert.Equal(DraftReadOutcome.Denied, refused.Outcome);
        Assert.Equal((0, 0), (denied.CashReads, denied.BankReads));
    }

    private sealed class Fixture : ICompanyContext, ICurrentUser, IFinancePermissionPort, IFinanceBankAccountReader,
        IFinancePartyAccountPort, ISettingsPrerequisiteProvider, IFinanceCashAccountMaster
    {
        public readonly Guid Company = Guid.NewGuid();
        public readonly DraftReadContextRequest Request;
        public CashAccountView Cash;
        public bool CashFound = true;
        public bool WithCashOwner = true;
        public PermissionDecision Permission = PermissionDecision.Allowed;
        public readonly List<FinanceAction> Actions = [];
        public int BankReads;
        public int CashReads;
        public int SettingsReads;
        private readonly Guid _currency = Guid.NewGuid();

        public Fixture()
        {
            Request = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 15));
            Cash = new(Request.TreasuryAccountId, Company, _currency, "SENTETIK kasa", CashAccountStatus.Approved, true,
                null, null, "7");
        }

        public Task<DraftReadContextResult> Read(FinanceTreasuryAccountKindV1? kind) =>
            new DraftReadContextReader(this, this, this, this, this, this, WithCashOwner ? this : null)
                .GetAsync(Request with { TreasuryKind = kind }, "SENTETIK-operation", "SENTETIK");

        public bool IsResolved => true;
        public Guid CompanyId => Company;
        public void Set(Guid companyId) => throw new NotSupportedException();
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK";
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            Actions.Add(action);
            return Task.FromResult(Permission);
        }

        public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId,
            CancellationToken cancellationToken)
        {
            BankReads++;
            return Task.FromResult(new ReadResult<BankAccountView>(ReadOutcome.Found,
                new BankAccountView(accountId, Company, _currency, "SENTETIK banka", true, true, "1")));
        }

        public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                new PartyAccountEligibility(partyId, companyAccountId, Company, true,
                    new(partyId, companyAccountId, "SENTETIK-code", "SENTETIK legal name", null, "1", "1"), true)));

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default)
        {
            SettingsReads++;
            return Task.FromResult(new MoneyProfileV1(Company, _currency, "SENTETIK", operation,
                new ProfileVersionV1(Guid.NewGuid(), 1), 2, true, new DateOnly(2026, 1, 1), null));
        }

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ReadResult<CashAccountView>> GetAsync(FinanceContext context, Guid accountId,
            CancellationToken cancellationToken)
        {
            CashReads++;
            return Task.FromResult(CashFound && accountId == Cash.Id
                ? new ReadResult<CashAccountView>(ReadOutcome.Found, Cash)
                : new ReadResult<CashAccountView>(ReadOutcome.NotFound, null));
        }

        public Task<CashAccountCommandResult> ProposeAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountProposeRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CashAccountCommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountApproveRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CashAccountCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountRejectRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CashAccountCommandResult> ProposeStateChangeAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CashAccountCommandResult> ApproveStateChangeAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CashAccountCommandResult> RejectStateChangeAsync(FinanceContext context, CommandMetadata metadata,
            CashAccountStateChange change, CashAccountStateChangeRejectRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReadResult<CashAccountMasterPage>> ListAsync(FinanceContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReadResult<CashAccountCurrencyCandidates>> CurrencyCandidatesAsync(FinanceContext context,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
