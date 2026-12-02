using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingPostingAccountMappingLifecycleV1Tests
{
    [Theory]
    [InlineData(-1)] [InlineData(10001)]
    public async Task Classification_workspace_bounds_are_validated_before_owner_read(int offset)
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalWorkspaceStore(company);
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new GrantingAuthority([AccountingFiscalClassificationPermissionNamesV1.Manage]), new FixedCorrelation("SENTETIK-workspace"));
        Assert.Equal(AccountingApiStatus.Invalid, (await service.WorkspaceAsync(offset)).Status);
        Assert.Equal(0, store.Calls);
    }
    [Theory]
    [InlineData(AccountingPostingAccountMappingPermissionNamesV1.Read)]
    [InlineData(AccountingPermissionManifestV1.PostingQueuesRead)]
    public async Task Classification_workspace_does_not_expand_existing_queue_or_mapping_read(string unrelated)
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalWorkspaceStore(company);
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new GrantingAuthority([unrelated]), new FixedCorrelation("SENTETIK-workspace"));
        Assert.Equal(AccountingApiStatus.Denied, (await service.WorkspaceAsync(0)).Status);
        Assert.Equal(0, store.Calls);
    }
    [Fact]
    public async Task Classification_workspace_late_authority_loss_refuses_the_released_snapshot()
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalWorkspaceStore(company);
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new LosingAuthority(3), new FixedCorrelation("SENTETIK-workspace"));
        Assert.Equal(AccountingApiStatus.Denied, (await service.WorkspaceAsync(0)).Status);
        Assert.Equal(1, store.Calls);
    }
    [Fact]
    public async Task Classification_workspace_never_releases_a_foreign_owner_result()
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalWorkspaceStore(Guid.NewGuid());
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new GrantingAuthority([AccountingFiscalClassificationPermissionNamesV1.Manage]), new FixedCorrelation("SENTETIK-workspace"));
        Assert.Equal(AccountingApiStatus.Unavailable, (await service.WorkspaceAsync(0)).Status);
    }
    private sealed class FiscalWorkspaceStore(Guid company) : IAccountingFiscalClassificationSharesStoreV1
    {
        public int Calls { get; private set; }
        public async Task<AccountingFiscalClassificationWorkspaceV1> WorkspaceAsync(int offset,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        { Calls++; await fence(token); return new(company, [], null); }
        public Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid document, Guid line, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
    }
}
