using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingFiscalCorrectionServiceAuthorityTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-1111-4111-8111-111111111111");
    private static readonly Guid Actor = Guid.Parse("bbbbbbbb-1111-4111-8111-111111111111");

    [Theory]
    [InlineData("GM")]
    [InlineData("MUH")]
    [InlineData("muhm")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Approval_requires_current_MUHM_owner_evidence_before_entering_the_store(string? role)
    {
        var store = new Store();
        var result = await Service(new Authority(_ => Scope(role)), store)
            .DecideAsync(Guid.NewGuid(), new(1, true, "SENTETIK approval"), "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
        Assert.Equal(0, store.Entries);
    }

    [Theory]
    [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public async Task Approval_remeasures_MUHM_at_metadata_native_transaction_and_result_fences(int loseAt)
    {
        var store = new Store();
        var result = await Service(new Authority(call => Scope(call < loseAt ? ErpPersonaRoleCodes.AccountingManager : "GM")), store)
            .DecideAsync(Guid.NewGuid(), new(1, true, "SENTETIK approval"), "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Approval_and_its_replay_keep_the_current_MUHM_gate(bool replay)
    {
        var store = new Store { Replay = replay };
        var result = await Service(new Authority(_ => Scope(ErpPersonaRoleCodes.AccountingManager)), store)
            .DecideAsync(Guid.NewGuid(), new(1, true, "SENTETIK approval"), "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Ok, result.Status);
        Assert.Equal(replay, result.IsReplay);
        Assert.Equal(1, store.Entries);
    }

    [Fact]
    public async Task A_previously_approved_result_cannot_be_replayed_after_MUHM_is_revoked()
    {
        var role = ErpPersonaRoleCodes.AccountingManager;
        var store = new Store();
        var service = Service(new Authority(_ => Scope(role)), store);
        var id = Guid.NewGuid(); var request = new DecideAccountingFiscalCorrectionV1(1, true, "SENTETIK approval");
        Assert.Equal(AccountingApiStatus.Ok, (await service.DecideAsync(id, request, "SENTETIK-key")).Status);
        store.Replay = true; role = "GM";

        var result = await service.DecideAsync(id, request, "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
        Assert.Equal(1, store.Entries);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("denied")]
    [InlineData("scoped")]
    public async Task MUHM_name_does_not_replace_a_current_company_wide_permission(string fault)
    {
        var store = new Store();
        var scope = Scope(ErpPersonaRoleCodes.AccountingManager);
        var authority = new Authority(_ => fault == "missing" ? null!
            : scope with { IsGranted = fault != "denied", IsCompanyWide = fault != "scoped" });

        var result = await Service(authority, store).DecideAsync(Guid.NewGuid(), new(1, true, "SENTETIK approval"), "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
        Assert.Equal(0, store.Entries);
    }

    [Fact]
    public async Task A_non_MUHM_current_permission_holder_keeps_the_existing_rejection_path()
    {
        var store = new Store();
        var result = await Service(new Authority(_ => Scope("GM")), store)
            .DecideAsync(Guid.NewGuid(), new(1, false, "SENTETIK rejection"), "SENTETIK-key");

        Assert.Equal(AccountingApiStatus.Ok, result.Status);
        Assert.Equal(1, store.Entries);
    }

    private static PermissionScope Scope(string? role) => new(true, true,
        role is null ? null! : new HashSet<string>(role.Length == 0 ? [] : [role], StringComparer.Ordinal),
        new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
    private static AccountingFiscalCorrectionServiceV1 Service(Authority authority, Store store)
    {
        var company = new CompanyContext(); company.Set(Company);
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-correlation", null, "test", null, null);
        return new(store, company, new User(), authority, correlation);
    }
    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
    private sealed class Authority(Func<int, PermissionScope> read) : IErpAuthorityRevalidationService
    {
        private int calls;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(AccountingFiscalCorrectionRulesV1.ApprovePermission, permission);
            Assert.Equal(Company, companyId);
            return Task.FromResult(read(++calls));
        }
    }
    // Authority protocol fixture only. Existing native SQL tests own maker/checker, persistence and rollback proof.
    private sealed class Store : IAccountingFiscalCorrectionStoreV1
    {
        public int Entries;
        public bool Replay;
        public async Task<AccountingFiscalCorrectionWriteV1> DecideAsync(Guid id, DecideAccountingFiscalCorrectionV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            Entries++;
            await fence(token); await fence(token);
            return new(null!, Replay, metadata.CorrelationId);
        }
        public Task<AccountingFiscalCorrectionExternalFollowUpPageV1> ExternalFollowUpsAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalCorrectionCandidatesV1> CandidatesAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalCorrectionSourceV1> PreviewAsync(AccountingFiscalCorrectionSelectionV1 selection, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalCorrectionViewV1?> ReadAsync(Guid id, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalCorrectionPageV1> PendingAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalCorrectionWriteV1> ProposeAsync(ProposeAccountingFiscalCorrectionV1 request, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
    }
}
