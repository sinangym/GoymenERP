using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The force-closure reads its impact under the order's line locks: a loading instruction recorded while another writer holds the
/// line is seen, and the impact the user confirmed no longer matches. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderForceCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_force_closure_waits_for_a_link_being_made_on_its_line_and_then_sees_it_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.ApprovedDraftAsync(CompanyA, "k", "6");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose);
        using var client = run.Client(subject, CompanyA);
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/force-close";
        var preview = await run.JsonAsync(client, $"{path}-impact");
        Assert.True(preview.GetProperty("closable").GetBoolean());
        var token = preview.GetProperty("impactToken").GetString()!;

        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var company = new CompanyContext();
        company.Set(CompanyA);
        await new SalesOrderLineSerializationLockHostBinder(company).Bind(connection, transaction).AcquireAsync(Assert.Single(draft.Lines).Id);

        var closing = client.SendAsync(ForceClose(path, "SENTETIK-force-race", "4", "neden", token));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.False(closing.IsCompleted);
        await run.InstructedAsync(CompanyA, draft, "k");
        await transaction.CommitAsync();

        using var refused = await closing;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains(SalesDraftProblemCodesV1.ForceCloseImpactChanged, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draft.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftForceClosures] WHERE [DraftId] = @id", ("@id", draft.Id)));
    }
}
