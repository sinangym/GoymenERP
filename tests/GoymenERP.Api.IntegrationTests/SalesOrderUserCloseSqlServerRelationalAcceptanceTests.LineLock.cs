using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The user closure reads its readiness under the order's line locks. A SYNTHETIC owner links to the line under the same lock while
/// the closure is on its way: the closure waits, then sees the link and is refused. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_user_closure_waits_for_a_link_being_made_on_its_line_and_then_sees_it_on_real_sql()
    {
        var axes = new SwitchableAxes();
        await using var run = await Run.StartAsync(readySeam: true, configure: services =>
        {
            services.RemoveAll<ISalesOrderOwnerAxesSourceV1>();
            services.AddSingleton<ISalesOrderOwnerAxesSourceV1>(axes);
        });
        var draft = await run.ApprovedDraftAsync(CompanyA, "k", "6");
        await run.ShippedInFullAsync(CompanyA, draft, "k");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersClose);
        using var client = run.Client(subject, CompanyA);
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/close";

        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var company = new CompanyContext();
        company.Set(CompanyA);
        await new SalesOrderLineSerializationLockHostBinder(company).Bind(connection, transaction).AcquireAsync(Assert.Single(draft.Lines).Id);

        var closing = client.SendAsync(Close(path, "SENTETIK-close-race", "4"));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.False(closing.IsCompleted);
        axes.Open = true;
        await transaction.CommitAsync();

        using (var refused = await closing)
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(SalesDraftProblemCodesV1.OrderNotReadyToClose, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draft.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftUserClosures] WHERE [DraftId] = @id", ("@id", draft.Id)));

        // A line that stays busy past the lock's wait refuses without recording anything; the same key closes once it is free.
        axes.Open = false;
        await using (var busy = (SqlTransaction)await connection.BeginTransactionAsync())
        {
            await new SalesOrderLineSerializationLockHostBinder(company).Bind(connection, busy).AcquireAsync(draft.Lines[0].Id);
            using var waited = await client.SendAsync(Close(path, "SENTETIK-close-later", "4"));
            Assert.Equal(HttpStatusCode.Conflict, waited.StatusCode);
            Assert.Contains(SalesDraftProblemCodesV1.ConcurrentChange, await waited.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using var closed = await client.SendAsync(Close(path, "SENTETIK-close-later", "4"));
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
    }

    private sealed class SwitchableAxes : ISalesOrderOwnerAxesSourceV1
    {
        public volatile bool Open;

        public Task<SalesOrderOwnerAxesV1?> ReadOrderOwnerAxesAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SalesOrderOwnerAxesV1?>(new SalesOrderOwnerAxesV1(CompanyA, orderId,
                Open ? new("SENTETIK-InProduction", false) : new("SENTETIK-FullySourced", true), new("SENTETIK-FullyInvoiced", true),
                new("SENTETIK-FinanciallyClosed", true)));
    }
}
