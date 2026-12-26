using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A9 (K3 review p1-b P2-4) against a REAL SQL Server: the forward-fix Down guards of AG-079 and AG-109 pass on an empty database
/// and refuse while a record exists — 52621 once a bağlantı is recorded, 52622 once a shipment request is. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A9_the_bagglanti_and_shipment_request_down_guards_pass_empty_and_refuse_52621_and_52622_once_recorded_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var commitmentGuard = Assert.IsType<SqlOperation>(new AddContractCommitments().DownOperations[0]).Sql;
        var requestGuard = Assert.IsType<SqlOperation>(new AddShipmentRequests().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(commitmentGuard + " SELECT 1"));
        Assert.Equal(1, await run.ScalarAsync<int>(requestGuard + " SELECT 1"));

        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        await run.ActiveCommitmentAsync(party, account, "a9");
        Assert.Equal(52621, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(commitmentGuard + " SELECT 1"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>(requestGuard + " SELECT 1"));

        var draft = await run.ApprovedDraftAsync("a9", party, account, "30");
        var line = Assert.Single(draft.Lines);
        await using (var scope = run.Scope())
        {
            await scope.Store.ChangeShipmentRequestsAsync(run.Envelope("a9-request", Seller, RequestPermission), Hash("a9-request"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line.Id, KgUnit,
                (ledger, now) => ledger.Request(0, Guid.NewGuid(), SalesShipmentRequestLine.Of(draft, line.Id)!, 5m, Day, null, 0m, Seller, now),
                Audit, new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line.Id, null));
        }

        Assert.Equal(52622, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(requestGuard + " SELECT 1"))).Number);
    }

    [SqlServerFact]
    public async Task A9_the_bagglanti_and_shipment_request_revisions_and_attempts_refuse_update_and_delete_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var contractId = await run.ActiveCommitmentAsync(party, account, "a9-append");
        var draft = await run.ApprovedDraftAsync("a9-append", party, account, "30");
        var line = Assert.Single(draft.Lines);
        await using (var scope = run.Scope())
        {
            await scope.Store.ChangeCommitmentAsync(run.Envelope("a9-append-bind", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash("a9-append-bind"), SalesContractCommitmentCommands.BindV1, contractId,
                (commitment, now) => commitment.Bind(1, Guid.NewGuid(), Modules.Sales.Domain.SalesContracts.SalesContractBindableLine.Of(draft, line.Id)!,
                    20m, Seller, now), Audit, requestFences: [new SalesShipmentRequestLedgerFence(line.Id, null)]);
            await scope.Store.ChangeShipmentRequestsAsync(run.Envelope("a9-append-request", Seller, RequestPermission), Hash("a9-append-request"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line.Id, KgUnit,
                (ledger, now) => ledger.Request(0, Guid.NewGuid(), SalesShipmentRequestLine.Of(draft, line.Id)! with { DeterminedQuantity = 20m },
                    5m, Day, null, 0m, Seller, now),
                Audit, new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line.Id, 20m));
        }

        (string Table, int Code)[] guarded =
        [
            ("ContractAllocationRevisions", 52634), ("ContractCommitmentAttempts", 52635),
            ("ShipmentRequestRevisions", 52636), ("ShipmentRequestAttempts", 52637),
        ];
        foreach (var (table, code) in guarded)
        {
            Assert.True(await run.ScalarAsync<int>($"SELECT COUNT(*) FROM [sales].[{table}]") > 0, table);
            var update = await Assert.ThrowsAsync<SqlException>(() =>
                run.ScalarAsync<int>($"UPDATE [sales].[{table}] SET [CorrelationId] = [CorrelationId]; SELECT 1"));
            var delete = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>($"DELETE FROM [sales].[{table}]; SELECT 1"));
            Assert.Equal((code, code), (update.Number, delete.Number));
        }
    }
}
