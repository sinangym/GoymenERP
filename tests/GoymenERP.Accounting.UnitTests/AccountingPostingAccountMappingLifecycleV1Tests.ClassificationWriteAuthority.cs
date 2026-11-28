using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingPostingAccountMappingLifecycleV1Tests
{
    [Theory]
    [InlineData(AccountingPostingAccountMappingPermissionNamesV1.Read)]
    [InlineData(AccountingPostingAccountMappingPermissionNamesV1.Prepare)]
    [InlineData(NormalJournalPermissionNamesV1.DraftCreate)]
    public async Task Existing_read_mapping_or_journal_permission_never_authorizes_fiscal_classification(string unrelated)
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalAuthorityStore();
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new GrantingAuthority([unrelated]), new FixedCorrelation("SENTETIK-classify"));
        var result = await service.RecordAsync(FiscalAuthorityRequest(), "SENTETIK-key");
        Assert.Equal(AccountingApiStatus.Denied, result.Status); Assert.Equal(0, store.Calls);
    }
    [Fact]
    public async Task Fiscal_management_revocation_before_owned_write_blocks_the_mutation()
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalAuthorityStore();
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, company),
            new LosingAuthority(4), new FixedCorrelation("SENTETIK-classify"));
        var result = await service.RecordAsync(FiscalAuthorityRequest(), "SENTETIK-key");
        Assert.Equal(AccountingApiStatus.Denied, result.Status); Assert.Equal(1, store.Calls); Assert.False(store.Mutated);
    }
    [Fact]
    public async Task Fiscal_management_does_not_cross_the_current_user_company_boundary()
    {
        var company = Guid.NewGuid(); var context = new CompanyContext(); context.Set(company);
        var store = new FiscalAuthorityStore();
        var service = new AccountingFiscalClassificationServiceV1(store, context, new FixedUser(Preparer, Guid.NewGuid()),
            new GrantingAuthority([AccountingFiscalClassificationPermissionNamesV1.Manage]), new FixedCorrelation("SENTETIK-classify"));
        var result = await service.RecordAsync(FiscalAuthorityRequest(), "SENTETIK-key");
        Assert.Equal(AccountingApiStatus.Denied, result.Status); Assert.Equal(0, store.Calls);
    }
    private static RecordAccountingFiscalClassificationSharesV1 FiscalAuthorityRequest() => new(Guid.NewGuid(), Guid.NewGuid(), "5", 2, 0, [new("resale", 2m)]);
    private sealed class FiscalAuthorityStore : IAccountingFiscalClassificationSharesStoreV1
    {
        public int Calls { get; private set; }
        public bool Mutated { get; private set; }
        public Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid document, Guid line, CancellationToken token = default) => throw new NotSupportedException();
        public async Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default)
        {
            Calls++; await freshAuthorityFence(token); Mutated = true;
            throw new InvalidOperationException("This authority-only fixture must not reach mutation.");
        }
    }
}
