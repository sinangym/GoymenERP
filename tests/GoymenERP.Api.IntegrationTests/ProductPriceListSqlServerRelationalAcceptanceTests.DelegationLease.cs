using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.PriceLists;
using GoymenERP.Modules.Product.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ProductPriceListSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Product_native_delegation_holds_thirteen_Work_Identity_locks_through_commit_and_replays_original_receipt() =>
        ProductDelegationBoundaryAsync("commit");

    [SqlServerFact]
    public Task Product_native_delegation_commit_expiry_withholds_response_preserves_receipt_and_original_key_replays() =>
        ProductDelegationBoundaryAsync("commit-expiry");

    private static async Task ProductDelegationBoundaryAsync(string boundary)
    {
        foreach (var (package, approve) in new[] { (false, true), (true, true), (true, false) })
        {
            await using var run = await Run.StartAsync();
            Guid list = Guid.Empty;
            if (package) await PackageSafetyPrepare(run); else list = await PublishSafetyPrepare(run);
            await using var preparation = run.Request();
            var connection = preparation.Context.Database.GetConnectionString()!;
            var kind = package ? WorkDecisionHostV1.ProductPackageStandard : WorkDecisionHostV1.ProductPriceList;
            var permission = package ? ProductPackageStandardPermissionsV3.Approve : ProductPriceListPermissionsV1.Publish;
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(connection, TestCompanyIds.CompanyA, kind, permission);
            // Native human price disclosure still requires Read; delegation never supplies an extra permission.
            if (!package)
            {
                await using var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                    .UseSqlServer(connection).Options, preparation.CompanyContext);
                foreach (var role in await identity.Roles.Where(row => row.Id == proof.SenderRole || row.Id == proof.TargetRole).ToListAsync())
                    role.AddPermission(ProductPriceListPermissionsV1.Read);
                await identity.SaveChangesAsync();
            }
            var id = package
                ? await preparation.Context.PackageStandardVersions.Where(row => row.Version == 1).Select(row => row.VersionId).SingleAsync()
                : await preparation.Context.Versions.Where(row => row.PriceListId == list).Select(row => row.VersionId).SingleAsync();
            var before = proof.Clock.Now; var commits = 0;
            var saved = new FinanceDelegationLeaseSaved(() => proof.Clock.Now = before.AddHours(2)) { Enabled = boundary == "save-expiry" };
            var committed = new FinanceDelegationLeaseCommitted(async () =>
            {
                await proof.AssertNativeLocksAsync(); commits++;
                if (boundary == "commit-expiry") proof.Clock.Now = before.AddHours(2);
            });
            var request = new WorkDecisionRequestV1("1", approve, package ? "SENTETIK native reason" : null, proof.Id,
                ProductPackageStandard: package && approve ? new("2026-11-16") : null);
            const string key = "SENTETIK-product-native-lease";
            const string originalCorrelation = "SENTETIK-product-native-lease-correlation";
            await using (var owner = new ProductNativeLeaseScope(run, proof, package, saved, committed))
            {
                if (boundary == "commit")
                {
                    var first = await owner.Host.DecideAsync(kind, id, request, key, default);
                    Assert.Equal((package ? approve ? "Approved" : "Rejected" : "Published", false), (first.State, first.Replayed));
                    Assert.Equal(originalCorrelation, first.OriginalCorrelationId);
                }
                else
                    Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(kind, id, request, key, default))).Status);
                Assert.True(saved.Saved); owner.AssertClean();
            }
            Assert.Equal(boundary == "save-expiry" ? 0 : 1, commits);
            await Durable(boundary != "save-expiry");
            proof.Clock.Now = before;
            await using (var owner = new ProductNativeLeaseScope(run, proof, package))
            {
                var first = await owner.Host.DecideAsync(kind, id, request, key, default);
                Assert.Equal(boundary != "save-expiry", first.Replayed);
                Assert.Equal(originalCorrelation, first.OriginalCorrelationId);
                var replay = await owner.Host.DecideAsync(kind, id, request, key, default);
                Assert.True(replay.Replayed); Assert.Equal(first.State, replay.State);
                Assert.Equal(first.OriginalCorrelationId, replay.OriginalCorrelationId); owner.AssertClean();
            }
            await Durable(true);

            Task Durable(bool effect) => package ? PackageSafetyDurable(run, effect ? 1 : 0, effect ? 1 : 0, effect ? 1 : 0)
                : PublishSafetyDurable(run, list, effect, effect ? 1 : 0, effect ? 1 : 0);
        }
    }

    private sealed class ProductNativeLeaseScope : IAsyncDisposable
    {
        private readonly RequestScope owner;
        public ProductPriceListDbContext Database { get; }
        public IAuditTransactionWriterV1 Writer { get; }
        public WorkDecisionHostV1 Host { get; }
        public ProductNativeLeaseScope(Run run, NativeFinanceDelegationProofV1 proof, bool package, params IInterceptor[] extra)
        {
            owner = run.Request();
            var company = owner.CompanyContext; var user = new PackageDecisionUser(proof.Target);
            var execution = new WorkDecisionExecutionFenceV1();
            var authority = new WorkDecisionAuthorityV1(proof.Authority, execution);
            var collector = owner.Services.GetRequiredService<AuditEventCollector>();
            Writer = owner.Services.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<ProductPriceListDbContext>().UseSqlServer(owner.Context.Database.GetConnectionString(),
                sql => sql.MigrationsHistoryTable(ProductPriceListDbContext.MigrationsHistoryTable, ProductPriceListDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector, company));
            if (extra.Length > 0) options.AddInterceptors(extra);
            Database = new(options.Options, company);
            var correlation = new CorrelationContext(); correlation.Set("SENTETIK-product-native-lease-correlation", null, "Web", null, null);
            IWorkInboxSourceV1 source;
            IProductPackageStandardServiceV3? packages = null; IProductPriceListServiceV1? prices = null;
            if (package)
            {
                packages = new GuardedProductPackageStandardService(new(Database, company, user, authority, collector,
                    new FixedClock(PackageClockNow)), Writer);
                source = new ProductPackageStandardWorkInboxSourceV1(Database, new(company, user, authority));
            }
            else
            {
                prices = new GuardedProductPriceListService(new(company, user, authority,
                    new(Database, company, collector, TimeProvider.System), TimeProvider.System, null, _ => true), Writer);
                source = new ProductPriceListVersionWorkInboxSourceV1(Database, new(company, user, authority));
            }
            Host = new(company, user, correlation, authority, [source], proof, execution, null!, null!,
                productPackageStandards: packages, productPriceLists: prices,
                delegationLeases: proof.Factory(company, user, correlation, Database));
        }
        public void AssertClean()
        {
            Assert.False(Database.ChangeTracker.HasChanges()); Assert.Null(Database.Database.CurrentTransaction);
            Assert.False(Writer.HasPendingDrafts);
        }
        public async ValueTask DisposeAsync() { try { await Database.DisposeAsync(); } finally { await owner.DisposeAsync(); } }
    }
}
