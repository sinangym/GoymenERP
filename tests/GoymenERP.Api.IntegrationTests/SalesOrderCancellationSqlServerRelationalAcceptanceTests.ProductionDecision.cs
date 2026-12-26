using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D113 through the real route and the real Sales transaction. Production's own rows and its decision work are Manufacturing's
/// (its part proves them); here a SYNTHETIC owner writes one row on the transaction it is given. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderCancellationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task URT_D113_the_cancellation_and_the_planners_decision_commit_together_or_not_at_all_on_real_sql()
    {
        var decisions = new SyntheticProductionDecisions();
        Guid? producedLine = null;
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<ISalesOrderLinkedSupplyReadPortV1>();
            services.AddScoped<ISalesOrderLinkedSupplyReadPortV1>(_ => new SyntheticLinked(SalesLinkedSupplyKindsV1.Purchasing, null));
            services.AddScoped<ISalesOrderLinkedSupplyReadPortV1>(_ => new SyntheticLinked(SalesLinkedSupplyKindsV1.Production, producedLine));
            services.AddSingleton<ISalesOrderCancellationProductionDecisionParticipantV1>(decisions);
        });
        await run.ScalarAsync<int>("CREATE TABLE dbo.SyntheticDecisions (OrderId uniqueidentifier NOT NULL, LineCount int NOT NULL); SELECT 1;");
        var draft = await run.ApprovedDraftAsync(CompanyA, "k", "6");
        producedLine = Assert.Single(draft.Lines).Id;
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCancel);
        using var client = run.Client(subject, CompanyA);
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/cancellation";
        var preview = await run.JsonAsync(client, path + "-impact");
        Assert.True(preview.GetProperty("cancellable").GetBoolean());
        Assert.Contains(preview.GetProperty("sources").EnumerateArray(), source =>
            source.GetProperty("source").GetString() == SalesCancellationImpactSourcesV1.LinkedProduction
            && source.GetProperty("status").GetString() == SalesCancellationImpactStatusesV1.Present);
        var token = preview.GetProperty("impactToken").GetString()!;

        // The owner writes its row and then cannot finish: neither the row nor the cancellation stays, and the key may be used again.
        decisions.FailAfterWrite = true;
        var before = await run.EffectsAsync(draft.Id);
        using (var refused = await client.SendAsync(Cancel(path, "SENTETIK-uretim", "4", "SENTETIK neden", token)))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        }

        Assert.Equal((before, 0), (await run.EffectsAsync(draft.Id), await DecisionsAsync()));

        decisions.FailAfterWrite = false;
        using (var cancelled = await client.SendAsync(Cancel(path, "SENTETIK-uretim", "4", "SENTETIK neden", token)))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            Assert.Equal("Cancelled", (await cancelled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("draft")
                .GetProperty("state").GetString());
        }

        Assert.Equal(1, await DecisionsAsync());
        using (var replayed = await client.SendAsync(Cancel(path, "SENTETIK-uretim", "4", "SENTETIK neden", token)))
        {
            Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        }

        Assert.Equal(1, await DecisionsAsync());

        Task<int> DecisionsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.SyntheticDecisions WHERE OrderId = @id AND LineCount = 1",
            ("@id", draft.Id));
    }

    private sealed class SyntheticLinked(string kind, Guid? producedLine) : ISalesOrderLinkedSupplyReadPortV1
    {
        public string SupplyKind => kind;

        public Task<SalesOrderLinkedSupplyAnswerV1> ReadOrderLinkedSupplyAsync(SalesOrderLinkedSupplyQueryV1 query,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new SalesOrderLinkedSupplyAnswerV1(
                producedLine is null ? SalesCancellationImpactStatusesV1.None : SalesCancellationImpactStatusesV1.Present, query.CompanyId,
                query.OrderId, kind, producedLine is { } line ? [new SalesOrderLinkedSupplyItemV1(query.OrderId, null,
                    SalesLinkedSupplyDocumentTypesV1.ProductionOrder, null, line, "Released", null, null, "6", null)] : [], null));
        }
    }

    private sealed class SyntheticProductionDecisions : ISalesOrderCancellationProductionDecisionParticipantV1
    {
        public bool FailAfterWrite { get; set; }

        public async Task OpenDecisionsForCancelledOrderAsync(IDbTransaction transaction,
            SalesOrderCancellationProductionDecisionRequestV1 request, CancellationToken cancellationToken = default)
        {
            var sql = (SqlTransaction)transaction;
            await using var command = new SqlCommand("INSERT dbo.SyntheticDecisions (OrderId, LineCount) VALUES (@order, @lines);", sql.Connection, sql);
            command.Parameters.AddWithValue("@order", request.OrderId);
            command.Parameters.AddWithValue("@lines", request.LineIds.Count);
            await command.ExecuteNonQueryAsync(cancellationToken);
            if (FailAfterWrite)
            {
                throw new SalesCancellationProductionDecisionException(503, "service_unavailable", terminal: false);
            }
        }
    }
}
