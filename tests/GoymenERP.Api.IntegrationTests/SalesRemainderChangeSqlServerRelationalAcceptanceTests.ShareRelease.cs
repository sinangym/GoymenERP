using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S31 = a on the PRODUCTION path against a REAL SQL Server: the native remainder approval runs under its owned
/// Serializable decision boundary (WithRemainderDecisionSafety), composed with the S16 re-check (WithRevisionRequestFit) and the
/// host's sales order line lock. The 10 kg line is 6 loaded / 4 shipped and bound 10 kg to a bağlantı; the approved reduction to
/// 8 kg releases 2 kg of the share in the decision's own transaction and single save; the same key replays the decision and
/// releases nothing twice. With a 9 kg shipment request recorded on the line (S29 floor 9 kg), the same approval is refused
/// (409 sales_revision_conflicts_requests) and the line, the share and the decision rows stay as they were. Owners other than
/// Sales and Logistics are the host's. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesRemainderChangeSqlServerRelationalAcceptanceTests
{
    private const string ShareSeller = "SENTETIK-s31-seller";

    [SqlServerFact]
    public async Task S31_the_owned_serializable_remainder_approval_releases_the_share_above_the_new_quantity_once()
    {
        await using var run = await Run.StartAsync();
        var (draftId, line, contractId) = await SeedRemainderWithShareAsync(run, "s31-owned", requested: null);
        var key = "s31-owned-" + draftId.ToString("N");
        await using (var safe = RemainderShareScope(run))
        {
            var first = await DecideOwnedRemainder(safe, draftId, key, approve: true);
            Assert.False(first.IsReplay);
            var replay = await DecideOwnedRemainder(safe, draftId, key, approve: true);
            Assert.True(replay.IsReplay);
        }

        Assert.Equal("8", (await run.HeaderAsync(draftId)).QuantityText);
        Assert.Equal((8m, -2m, 4), (
            await run.ScalarAsync<decimal>(LastShareRevision("[Quantity]"), ("@l", line)),
            await run.ScalarAsync<decimal>(LastShareRevision("[Delta]"), ("@l", line)),
            await run.ScalarAsync<int>(LastShareRevision("[Change]"), ("@l", line))));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l",
            ("@l", line)));
        Assert.Equal(8m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'sales.contract.allocation-released-by-remainder.v1' "
            + "AND [EntityId] = @c", ("@c", contractId.ToString("D"))));
        Assert.Equal(1, await run.AttemptsAsync(key));
    }

    [SqlServerFact]
    public async Task S31_the_owned_approval_below_shipped_plus_open_requests_is_refused_and_the_share_is_kept()
    {
        await using var run = await Run.StartAsync();
        var (draftId, line, contractId) = await SeedRemainderWithShareAsync(run, "s31-floor", requested: 9m);
        var before = await run.EffectsAsync(draftId);
        await using (var safe = RemainderShareScope(run))
        {
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
                DecideOwnedRemainder(safe, draftId, "s31-floor-" + draftId.ToString("N"), approve: true));
            Assert.Equal((409, SalesDraftService.RevisionConflictsRequestsCode), (refused.Status, refused.Code));
        }

        Assert.Equal("10", (await run.HeaderAsync(draftId)).QuantityText);
        Assert.Equal(10m, await run.ScalarAsync<decimal>(LastShareRevision("[Quantity]"), ("@l", line)));
        Assert.Equal(10m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
        Assert.Equal(before, await run.EffectsAsync(draftId));
    }

    private static string LastShareRevision(string column) =>
        $"SELECT TOP (1) {column} FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l ORDER BY [Revision] DESC";

    /// <summary>
    /// The 10 kg order of company A, 6 loaded / 4 shipped / 2.5 delivered, bound 10 kg to an active contract's bağlantı (optionally
    /// with a shipment request of <paramref name="requested"/> kg), then a pending remainder reduction to 8 kg.
    /// </summary>
    private static async Task<(Guid DraftId, Guid Line, Guid ContractId)> SeedRemainderWithShareAsync(Run run, string key, decimal? requested)
    {
        var draft = await run.ApprovedDraftAsync(CompanyA, key + "-" + Guid.NewGuid().ToString("N"), "10");
        var line = Assert.Single(draft.Lines).Id;
        await run.PartlyDeliveredAsync(CompanyA, draft, key + "-floor-" + Guid.NewGuid().ToString("N"), 6m, 4m, 2.5m);
        var (dbContext, store) = ShareStore(run, withLineLocks: true);
        await using (dbContext)
        {
            var money = new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);
            var contract = (await store.StoreContractAsync(run.SalesEnvelope(key + "-contract", ShareSeller), Hash(key + "-contract"),
                (number, now) => SalesContract.Create(Guid.NewGuid(), CompanyA, number, draft.Header.PartyId, draft.Header.CompanyAccountId,
                    money, From, null, [new SalesContractInstallmentInput(new DateOnly(2026, 12, 1), 1000m)], null, null, null, ShareSeller,
                    now), Submitted)).Contract;
            await store.StoreCommitmentAsync(run.SalesEnvelope(key + "-commitment", ShareSeller), Hash(key + "-commitment"),
                SalesContractCommitment.Create(contract, KgUnit, 100m, ShareSeller, T0), Submitted);
            await store.ChangeCommitmentAsync(run.SalesEnvelope(key + "-bind", ShareSeller), Hash(key + "-bind"),
                SalesContractCommitmentCommands.BindV1, contract.Id,
                (commitment, now) => commitment.Bind(1, Guid.NewGuid(), SalesContractBindableLine.Of(draft, line)!, 10m, ShareSeller, now),
                Submitted);
            if (requested is { } quantity)
            {
                var open = GoymenERP.Modules.Sales.Domain.ShipmentRequests.SalesShipmentRequestLine.Of(draft, line)! with { DeterminedQuantity = 10m };
                await store.ChangeShipmentRequestsAsync(run.SalesEnvelope(key + "-request", ShareSeller), Hash(key + "-request"),
                    SalesShipmentRequestCommands.RequestV1, draft.Id, line, KgUnit,
                    (ledger, now) => ledger.Request(0, Guid.NewGuid(), open, quantity, Day, null, 0m, ShareSeller, now), Submitted,
                    new SalesOrderVersionFence(draft.Id, draft.Version));
            }

            var current = (await store.FindDraftAsync(draft.Id))!;
            await store.ChangeRemainderAsync(run.SalesEnvelope(key + "-remainder"), Hash(key + "-remainder"),
                SalesDraftCommands.RequestRemainderChangeV1, draft.Id,
                (order, now) => order.RequestRemainderChange(current.Version, line, RemainderChangeKind.Revise, "8", 8m, "SENTETIK kalan",
                    new(6m, 4m, 2.5m), run.Actor, now),
                new(RequestedEvent, "RequestRemainderChange", "SENTETIK kalan"), (_, _) => Task.CompletedTask);
            return (draft.Id, line, contract.Id);
        }
    }

    /// <summary>A Sales store of company A on the run's database, optionally with the host's sales order line lock.</summary>
    private static (SalesDbContext DbContext, SalesStore Store) ShareStore(Run run, bool withLineLocks)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var collector = new AuditEventCollector();
        var dbContext = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
        return (dbContext, new SalesStore(dbContext, company, collector, TimeProvider.System,
            salesLineLocks: withLineLocks ? new GoymenERP.Api.Endpoints.SalesOrderLineSerializationLockHostBinder(company) : null));
    }

    /// <summary>
    /// The production remainder composition: the owned decision boundary, the host future-demand participant, the S16 re-check over
    /// the same store, and the host's sales order line lock on that store.
    /// </summary>
    private static RemainderSafetyScope RemainderShareScope(Run run)
    {
        var scope = run.Factory.Services.CreateAsyncScope();
        var p = scope.ServiceProvider;
        var company = p.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var collector = p.GetRequiredService<AuditEventCollector>();
        var writer = p.GetRequiredService<IAuditTransactionWriterV1>();
        var db = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, x => x.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
        var store = new SalesStore(db, company, collector, TimeProvider.System, officialCancellationAuditWriter: writer,
            salesLineLocks: new GoymenERP.Api.Endpoints.SalesOrderLineSerializationLockHostBinder(company));
        var authority = new RemainderAuthority();
        var roles = new RemainderRoles();
        var user = new RemainderUser();
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-remainder-original", null, "Web", null, null);
        var service = new SalesDraftService(company, user, authority, roles, correlation,
            p.GetRequiredService<ISalesPartyAccountPortV1>(), p.GetRequiredService<ISettingsPrerequisiteProvider>(),
            p.GetService<IProductSalesEligibilityV1>(), store, new(), TimeProvider.System,
            allocations: p.GetRequiredService<ISalesOrderAllocationReadPortV1>(), loadings: p.GetRequiredService<ISalesOrderLoadingReadPortV1>(),
            requests: store,
            futureDemandReduction: new GoymenERP.Api.Endpoints.SalesFutureDemandReductionHostParticipant(
                new GoymenERP.Api.Endpoints.SalesOrderLineSerializationLockHostBinder(company),
                new GoymenERP.Api.Endpoints.PurchaseLineSerializationLockHostBinder(company),
                p.GetRequiredService<GoymenERP.Modules.Inventory.Application.IInventoryFutureAllocationReleasePortV1>(),
                company, user, authority)).WithRemainderDecisionSafety().WithRevisionRequestFit(store, store);
        return new(scope, db, service, authority, writer, collector, roles, company, user);
    }
}
