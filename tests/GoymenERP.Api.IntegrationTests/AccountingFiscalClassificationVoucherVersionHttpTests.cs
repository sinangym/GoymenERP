using System.Net;
using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AccountingFiscalClassificationVoucherVersionHttpTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Theory]
    [InlineData("null")] [InlineData("\"2\"")] [InlineData("1.0")] [InlineData("1e0")]
    [InlineData("0")] [InlineData("-1")] [InlineData("9223372036854775808")]
    public async Task Noncanonical_or_missing_positive_native_voucher_version_is_not_coerced(string value)
    {
        var store = new CapturingStore();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => Configure(services, store)));
        using var client = host.CreateClient();
        using var answer = await Send(client, value);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(0, store.Calls);
    }
    [Theory]
    [InlineData(null, null)]
    [InlineData("9223372036854775807", long.MaxValue)]
    public async Task Omitted_legacy_or_exact_I64_version_reaches_the_native_command_without_double_rounding(string? value, long? expected)
    {
        var store = new CapturingStore();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => Configure(services, store)));
        using var client = host.CreateClient();
        using var answer = await Send(client, value);
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode); // Synthetic owner refuses before any mutation.
        Assert.Equal(1, store.Calls); Assert.Equal(expected, store.Version);
    }
    private static void Configure(IServiceCollection services, CapturingStore store)
    {
        services.RemoveAll<IAccountingFiscalClassificationSharesStoreV1>(); services.AddSingleton<IAccountingFiscalClassificationSharesStoreV1>(store);
        services.RemoveAll<IErpAuthorizationService>(); services.RemoveAll<IErpAuthorityRevalidationService>();
        var authority = new ManageAuthority(); services.AddSingleton<IErpAuthorizationService>(authority); services.AddSingleton<IErpAuthorityRevalidationService>(authority);
    }
    private static Task<HttpResponseMessage> Send(HttpClient client, string? value)
    {
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        client.DefaultRequestHeaders.Add("Idempotency-Key", "SENTETIK-voucher-version");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        var optional = value is null ? "" : ",\"expectedVoucherVersion\":" + value;
        var body = "{\"sourceId\":\"d0400000-0000-4000-8000-000000000120\",\"sourceLineId\":\"d0400000-0000-4000-8000-000000000121\",\"expectedSourceVersion\":\"3\",\"expectedAdmissionVersion\":1,\"expectedClassificationVersion\":0,\"shares\":[{\"purpose\":\"resale\",\"quantity\":10}]" + optional + "}";
        return client.PostAsync("/api/v1/accounting/fiscal-classifications/shares", new StringContent(body, Encoding.UTF8, "application/json"));
    }
    private sealed class CapturingStore : IAccountingFiscalClassificationSharesStoreV1
    {
        public int Calls { get; private set; } public long? Version { get; private set; }
        public Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid document, Guid line, CancellationToken token = default) => throw new NotSupportedException();
        public Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default)
        { Calls++; Version = request.ExpectedVoucherVersion; throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "SENTETIK refused."); }
    }
    private sealed class ManageAuthority : IErpAuthorizationService, IErpAuthorityRevalidationService
    {
        private static PermissionScope Scope(string permission, Guid company) => new(permission == AccountingFiscalClassificationPermissionNamesV1.Manage
            && company == TestCompanyIds.CompanyA, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(permission, companyId).IsGranted);
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(permission, companyId));
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(permission, companyId));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions, CancellationToken token = default)
            => Task.FromResult(new AuthorizationSnapshot("SENTETIK-fiscal-version", new HashSet<Guid> { TestCompanyIds.CompanyA },
                permissions.ToDictionary(x => x, x => Scope(x, companyId), StringComparer.Ordinal)));
    }
}
