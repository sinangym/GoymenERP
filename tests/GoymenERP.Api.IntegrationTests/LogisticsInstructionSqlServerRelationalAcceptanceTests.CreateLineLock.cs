using System.Net;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>F-017: a new instruction and an order end (or conversion to cash) of the same sales order line never both commit.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_new_instruction_is_refused_while_the_sales_order_line_lock_is_held()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-CREATE-LOCK");
        var creator = await run.GrantAsync("SYN-CREATE-LOCK-CREATOR", CompanyA, LogisticsPermissionManifestV1.InstructionsCreate);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), creator, configure: services =>
        {
            services.RemoveAll<ILogisticsPartyAccountPortV1>();
            services.AddSingleton<ILogisticsPartyAccountPortV1>(new CreateLockAccounts(fixture));
        });
        using var client = HostedClientFor(host, creator, CompanyA);
        Task<int> InstructionsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingInstructions");
        var before = await InstructionsAsync();
        var body = new CreateLoadingInstructionRequest(fixture.Owners.Party, fixture.Owners.Account, Day,
            [new(Guid.NewGuid(), fixture.Owners.Order, fixture.OrderLineId, KgUnit, "1")]);
        const string path = "/api/v1/logistics/loading-instructions";

        await using (var holder = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await holder.OpenAsync();
            await using var held = (SqlTransaction)await holder.BeginTransactionAsync();
            await using (var take = holder.CreateCommand())
            {
                take.Transaction = held;
                take.CommandText = "EXEC sp_getapplock @Resource = @name, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
                take.Parameters.AddWithValue("@name",
                    SalesOrderLineSerializationLockContractV1.ResourceName(CompanyA, fixture.OrderLineId));
                await take.ExecuteNonQueryAsync();
            }

            using var refused = await SendCommandAsync(client, path, "create-lock", body);
            var text = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, text);
            Assert.Contains(SalesOrderLineSerializationLockContractV1.BusyCode, text);
            Assert.Equal(before, await InstructionsAsync());
        }

        // The refusal was not recorded under the key: the same command is accepted once the line is free.
        using var created = await SendCommandAsync(client, path, "create-lock", body);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        Assert.Equal(before + 1, await InstructionsAsync());
    }

    [SqlServerFact]
    public async Task A_new_instruction_reads_its_order_again_under_the_line_lock_and_is_refused_when_the_order_ended_meanwhile()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-CREATE-REREAD");
        var creator = await run.GrantAsync("SYN-CREATE-REREAD-CREATOR", CompanyA, LogisticsPermissionManifestV1.InstructionsCreate);
        var sales = new IssuableSalesLines(fixture.Owners, new Dictionary<Guid, Guid> { [fixture.OrderLineId] = fixture.ProductId });
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), creator, configure: services =>
        {
            services.RemoveAll<ILogisticsPartyAccountPortV1>();
            services.AddSingleton<ILogisticsPartyAccountPortV1>(new CreateLockAccounts(fixture));
            services.RemoveAll<ISalesOrderLineReferencePortV1>();
            services.AddSingleton<ISalesOrderLineReferencePortV1>(sales);
        });
        using var client = HostedClientFor(host, creator, CompanyA);
        var before = await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingInstructions");
        await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = held;
            take.CommandText = "EXEC sp_getapplock @Resource = @name, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
            take.Parameters.AddWithValue("@name", SalesOrderLineSerializationLockContractV1.ResourceName(CompanyA, fixture.OrderLineId));
            await take.ExecuteNonQueryAsync();
        }

        var create = SendCommandAsync(client, "/api/v1/logistics/loading-instructions", "create-reread",
            new CreateLoadingInstructionRequest(fixture.Owners.Party, fixture.Owners.Account, Day,
                [new(Guid.NewGuid(), fixture.Owners.Order, fixture.OrderLineId, KgUnit, "1")]));
        for (var attempt = 0; attempt < 80 && await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks "
            + "WHERE resource_type=N'APPLICATION' AND request_status=N'WAIT' AND resource_database_id=DB_ID()") == 0; attempt++)
        {
            await Task.Delay(50);
        }

        Assert.False(create.IsCompleted);
        Assert.Equal(1, sales.Reads);
        sales.EndedState = "Cancelled";
        await held.CommitAsync();
        using var refused = await create;

        var text = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, text);
        Assert.Contains(LogisticsProblemCodesV1.OrderLineState, text);
        Assert.Equal(2, sales.Reads);
        Assert.Equal(before, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingInstructions"));
    }

    /// <summary>SENTETIK Sales owner: approves the given lines (revision 0) until the order ends.</summary>
    private sealed class IssuableSalesLines(Owners owners, IReadOnlyDictionary<Guid, Guid> products) : ISalesOrderLineReferencePortV1
    {
        private int reads;
        public int Reads => Volatile.Read(ref reads);
        public string? EndedState { get; set; }

        public Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineForLoadingAsync(Guid orderId, Guid lineId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => GetApprovedLineAsync(orderId, lineId, cancellationToken);

        public Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineAsync(Guid orderId, Guid lineId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(EndedState is { } state
                ? new SalesOrderLineReferenceAnswerV1(SalesOrderLineReferenceOutcomeV1.NotApproved, null, state)
                : new SalesOrderLineReferenceAnswerV1(SalesOrderLineReferenceOutcomeV1.Approved, new SalesOrderLineReferenceV1(owners.Company,
                    owners.Order, lineId, 1, owners.Party, owners.Account, products[lineId], "7", KgUnit, "6", 0, 4), null));
        }

        public Task<SalesApprovedLinePageV1> ListApprovedLinesAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CreateLockAccounts(HostedShipmentFixture fixture) : ILogisticsPartyAccountPortV1
    {
        public Task<LogisticsPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId, Guid companyAccountId,
            CancellationToken cancellationToken = default) => Task.FromResult(new LogisticsPartyAccountAnswerV1(
                LogisticsPartyAccountOutcomeV1.Found, new(fixture.Owners.Party, fixture.Owners.Account, CompanyA, true, true,
                    "1", "1", "SYNTHETIC customer")));
    }
}
