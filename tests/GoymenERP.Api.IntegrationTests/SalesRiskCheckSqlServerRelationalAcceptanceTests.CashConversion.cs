using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D538 (Soru 12) inceleme on a REAL SQL Server with the REAL host, over HTTP: a vehicle on its way (an issued, not yet shipped
/// loading instruction in the REAL Logistics store, read through the REAL plan port) refuses the conversion; a read-only user is 403
/// and another company 404; after the shipment the order converts and its vehicle HOLDS at the risk gate (this host does not call
/// the cash gate — inceleme) with CashGateRequired, which no risk exception lifts (SAT-D527 (1)). P3-3: while another transaction holds the order line's F-017 lock (as an instruction issue would),
/// the conversion waits; the instruction committed meanwhile wins and the conversion answers "araç yolda".
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D538_over_http_a_vehicle_on_its_way_refuses_the_conversion_and_after_the_shipment_it_converts_and_holds_at_risk_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid());
        var draft = await run.ApprovedDraftAsync(CompanyA, customer, "cc", "10");
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/cash-conversion";
        var (instructionId, instructionLine, issuedVersion) = await run.IssuedInstructionAsync(CompanyA, draft, "cc", 10m);

        var editor = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersHeaderWrite);
        using var client = run.Client(editor, CompanyA);
        var inTransit = await ConvertAsync(client, path, "SENTETIK-cc-1", "5");
        Assert.Equal((HttpStatusCode.Conflict, "sales_cash_conversion_vehicle_in_transit"), (inTransit.Status, inTransit.Code));

        // Only whoever may edit the order converts: a read-only user is 403; another company does not see the order (404).
        var viewer = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, SalesPermissionManifestV1.DraftsRead);
        using (var viewerClient = run.Client(viewer, CompanyA))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await ConvertAsync(viewerClient, path, "SENTETIK-cc-viewer", "5")).Status);
        }

        var editorOfB = await run.GrantAsync(TestUsers.CompanyB, CompanyB, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersHeaderWrite);
        using (var clientOfB = run.Client(editorOfB, CompanyB))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ConvertAsync(clientOfB, path, "SENTETIK-cc-b", "5")).Status);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCashConversions]"));

        // The vehicle leaves (loaded and shipped in the real Logistics store): the order converts.
        await run.ShipIssuedAsync(CompanyA, instructionId, instructionLine, issuedVersion, "cc", 10m);
        var converted = await ConvertAsync(client, path, "SENTETIK-cc-2", "5");
        Assert.Equal(HttpStatusCode.OK, converted.Status);
        using (var read = await client.GetAsync(path))
        {
            var body = await read.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("SENTETIK müşteri ödemesi gecikti", body.GetProperty("cashConversion").GetProperty("reason").GetString());
        }

        // inceleme: this host does not call the cash gate, so a converted order's vehicle holds at the risk gate.
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        Assert.Null(scope.ServiceProvider.GetService<SalesCashShipmentGateCallerV1>());
        var gate = await scope.ServiceProvider.GetRequiredService<ISalesShipmentRiskGateReadPortV1>().GetAsync(draft.Id, Guid.NewGuid());
        Assert.Equal((SalesShipmentRiskResultV1.Unavailable, (SalesShipmentRiskHoldReasonV1?)SalesShipmentRiskHoldReasonV1.CashGateRequired),
            (gate.Result, gate.HoldReason));
    }

    [SqlServerFact]
    public async Task SAT_D538_P3_3_the_conversion_waits_for_the_order_line_lock_and_an_instruction_committed_under_it_wins_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid());
        var draft = await run.ApprovedDraftAsync(CompanyA, customer, "cl", "10");
        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/cash-conversion";
        var editor = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersHeaderWrite);
        using var client = run.Client(editor, CompanyA);

        // Another transaction holds the line's F-017 lock (what an instruction issue under the same contract does).
        await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        await using var holding = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var acquire = holder.CreateCommand())
        {
            acquire.Transaction = holding;
            acquire.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', "
                + "@LockOwner = N'Transaction', @LockTimeout = 0; SELECT @r;";
            acquire.Parameters.AddWithValue("@resource", SalesOrderLineSerializationLockContractV1.ResourceName(CompanyA, Assert.Single(draft.Lines).Id));
            Assert.Equal(0, (int)(await acquire.ExecuteScalarAsync())!);
        }

        var conversion = ConvertAsync(client, path, "SENTETIK-cl-1", "5");
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(conversion.IsCompleted);
        // The issue wins: its instruction is committed while the lock is held, then the lock is released.
        await run.IssuedInstructionAsync(CompanyA, draft, "cl", 10m);
        await holding.CommitAsync();

        var answer = await conversion;
        Assert.Equal((HttpStatusCode.Conflict, "sales_cash_conversion_vehicle_in_transit"), (answer.Status, answer.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCashConversions]"));
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ConvertAsync(HttpClient client, string path, string key, string version)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { expectedVersion = version, reason = "SENTETIK müşteri ödemesi gecikti" }),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"corr-{key}");
        using var response = await client.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return (response.StatusCode, null);
        }

        var text = await response.Content.ReadAsStringAsync();
        var code = string.IsNullOrWhiteSpace(text) ? null
            : JsonDocument.Parse(text).RootElement.TryGetProperty("code", out var element) ? element.GetString() : null;
        return (response.StatusCode, code);
    }
}
