using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D547: an instruction is issued through the real route while the real Sales store ends its order on another connection.
/// Both sides take the F-017 line lock, so whichever commits first is what the other one reads. The conversion to cash takes the
/// same lock; its own two facts belong to Sales and run on the joined tree.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit RaceCancelAudit = new("sales.order-draft.cancelled.v1", "Cancel", "SENTETIK iptal");
    private const string IssuedCount = "SELECT COUNT(*) FROM logistics.LoadingInstructions WHERE Id=@id AND Status=2";

    [SqlServerFact]
    public async Task An_issue_waits_for_a_cancellation_that_holds_the_line_lock_and_is_then_refused_without_a_record()
    {
        await using var run = await Run.StartAsync();
        var order = await run.ApprovedDraftAsync(CompanyA, "race-a", "6");
        var instruction = await DraftInstructionAsync(run, order, "race-a");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsCreate);
        using var client = run.Client(subject, CompanyA);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancel = CancelUnderLockAsync(run, order, locked, resume);
        HttpResponseMessage? response = null;
        try
        {
            await locked.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var issue = client.SendAsync(Issue(instruction, "race-a-issue"));
            await WaitForLineLockWaiterAsync(run);
            Assert.False(issue.IsCompleted);
            resume.TrySetResult();
            await cancel;
            response = await issue;
        }
        finally
        {
            resume.TrySetResult();
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains(LogisticsProblemCodesV1.OrderLineState, body);
            Assert.Contains("not_approved", body);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftCancellations WHERE DraftId=@id", ("@id", order.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>(IssuedCount, ("@id", instruction)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.LoadingAttempts WHERE CommandName=@name",
            ("@name", LogisticsCommands.IssueV1)));
    }

    [SqlServerFact]
    public async Task An_order_change_waits_for_an_issue_that_holds_the_line_lock_and_then_reads_the_issued_instruction()
    {
        var gate = new PausingSalesLines();
        await using var run = await Run.StartAsync(configure: services =>
        {
            var real = services.Last(service => service.ServiceType == typeof(ISalesOrderLineReferencePortV1));
            services.RemoveAll<ISalesOrderLineReferencePortV1>();
            services.AddScoped<ISalesOrderLineReferencePortV1>(provider => gate.Over(real.ImplementationFactory is { } create
                ? (ISalesOrderLineReferencePortV1)create(provider)
                : (ISalesOrderLineReferencePortV1)ActivatorUtilities.CreateInstance(provider, real.ImplementationType!)));
        });
        var order = await run.ApprovedDraftAsync(CompanyA, "race-b", "6");
        var instruction = await DraftInstructionAsync(run, order, "race-b");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsCreate);
        using var client = run.Client(subject, CompanyA);
        await using var other = new SqlConnection(run.Factory.DatabaseConnectionString);
        await other.OpenAsync();
        await using var transaction = (SqlTransaction)await other.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        gate.Armed = true;
        var issue = client.SendAsync(Issue(instruction, "race-b-issue"));
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var change = RaceLock(other, transaction).AcquireAsync(Assert.Single(order.Lines).Id);
            await WaitForLineLockWaiterAsync(run);
            Assert.False(change.IsCompleted);
            gate.Resume.TrySetResult();
            using var issued = await issue;
            Assert.True(issued.StatusCode == HttpStatusCode.OK, await issued.Content.ReadAsStringAsync());
            await change;
        }
        finally
        {
            gate.Resume.TrySetResult();
        }

        await using var read = other.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = IssuedCount;
        read.Parameters.AddWithValue("@id", instruction);
        Assert.Equal(1, (int)(await read.ExecuteScalarAsync())!);
    }

    private static ISalesOrderLineSerializationLockV1 RaceLock(DbConnection connection, DbTransaction transaction)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new SalesOrderLineSerializationLockHostBinder(company).Bind(connection, transaction);
    }

    private static async Task CancelUnderLockAsync(Run run, SalesOrderDraft order, TaskCompletionSource locked, TaskCompletionSource resume)
    {
        await using var sales = run.SalesStore(CompanyA);
        await sales.Store.CancelDraftAsync(run.SalesEnvelope("race-cancel"), Hash("race-cancel"), SalesDraftCommands.CancelV1, order.Id,
            (draft, impact, now) => draft.Cancel(order.Version, run.Actor, "SENTETIK müşteri vazgeçti", impact, now), RaceCancelAudit,
            (_, _) => Task.FromResult(new CancellationImpactSnapshot(new string('e', 64),
                [new(SalesCancellationImpactSourcesV1.ActiveAllocations, SalesCancellationImpactStatusesV1.None)])),
            async (draft, transaction, token) =>
            {
                var owned = Assert.IsAssignableFrom<DbTransaction>(transaction);
                foreach (var line in draft.AllLines.Select(line => line.Id).Order())
                {
                    await RaceLock(owned.Connection!, owned).AcquireAsync(line, token);
                }

                locked.TrySetResult();
                await resume.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
            });
    }

    /// <summary>Until SQL Server itself shows a session waiting for an application lock of this database.</summary>
    private static async Task WaitForLineLockWaiterAsync(Run run)
    {
        for (var attempt = 0; attempt < 80; attempt++)
        {
            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type=N'APPLICATION' "
                + "AND request_status=N'WAIT' AND resource_database_id=DB_ID()") > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("No session waited for the sales order line lock.");
    }

    private static async Task<Guid> DraftInstructionAsync(Run run, SalesOrderDraft order, string key)
    {
        var line = Assert.Single(order.Lines);
        await using var scope = run.LogisticsStore(CompanyA);
        var stored = await scope.Store.StoreInstructionAsync(run.LogisticsEnvelope(key), Hash(key), Day, () =>
        {
            var instruction = LoadingInstruction.Create(Guid.NewGuid(), CompanyA, order.Header.PartyId, order.Header.CompanyAccountId, T0);
            instruction.AddLine(instruction.Version, Guid.NewGuid(), new SourceOrderLineRef(order.Id, line.Id, order.Revision),
                line.Product.ProductId, KgUnit, null, Kg(6m), T0);
            return instruction;
        });
        return stored.Instruction.Instruction.Id;
    }

    private static HttpRequestMessage Issue(Guid instruction, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{LogisticsEndpoints.InstructionsPath}/{instruction:D}/issue")
        {
            Content = JsonContent.Create(new IssueLoadingInstructionRequest("2"), options: LogisticsJson.Options),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"SENTETIK-{Guid.NewGuid():N}");
        return request;
    }

    /// <summary>The real Sales port, paused once after it answered: the issue holds the line lock and has not written yet.</summary>
    private sealed class PausingSalesLines
    {
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ISalesOrderLineReferencePortV1 Over(ISalesOrderLineReferencePortV1 real) => new Port(this, real);

        private sealed class Port(PausingSalesLines gate, ISalesOrderLineReferencePortV1 real) : ISalesOrderLineReferencePortV1
        {
            public Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineAsync(Guid orderId, Guid lineId,
                CancellationToken cancellationToken = default) => real.GetApprovedLineAsync(orderId, lineId, cancellationToken);

            public async Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineForLoadingAsync(Guid orderId, Guid lineId, DateOnly effectiveOn,
                CancellationToken cancellationToken = default)
            {
                var answer = await real.GetApprovedLineForLoadingAsync(orderId, lineId, effectiveOn, cancellationToken);
                if (gate.Armed)
                {
                    gate.Entered.TrySetResult();
                    await gate.Resume.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                }

                return answer;
            }

            public Task<SalesApprovedLinePageV1> ListApprovedLinesAsync(int pageSize, string? cursor,
                CancellationToken cancellationToken = default) => real.ListApprovedLinesAsync(pageSize, cursor, cancellationToken);
        }
    }
}
