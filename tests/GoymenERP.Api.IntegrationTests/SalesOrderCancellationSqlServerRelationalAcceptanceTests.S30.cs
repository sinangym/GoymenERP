using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S30 = a: "iptal ve sevk aynı anda istenirse gerçekleşen sevk yalnız bir kez sayılır". A shipment needs a load
/// on a live loading-instruction line, and a live instruction line blocks the cancellation (LoadingWithoutDispatchNote, Present).
/// The declared residual race of SalesDraftService.Cancellation — an instruction opened AFTER the preview the cancel carries — is
/// closed on both sides against a REAL SQL Server: (1) the cancellation re-reads the impact inside its single save and refuses as
/// the key's recorded 409 sales_cancellation_impact_changed, nothing cancelled; (2) once an order IS cancelled, the Sales line
/// answer Logistics re-reads immediately before every load (GetApprovedLineForLoadingAsync) is NotApproved, so no load and hence
/// no shipment can follow on the cancelled line (Logistics refuses with 409 order_line_state on that answer). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderCancellationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task S30_an_instruction_opened_after_the_preview_refuses_the_cancellation_and_a_cancelled_line_offers_no_load_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCancel);
        using var client = run.Client(subject, CompanyA);

        // (1) The race: the preview reads no loading, then Logistics opens an instruction for the line, then the cancel arrives.
        var raced = await run.ApprovedDraftAsync(CompanyA, "s30-race", "6");
        var racedLine = Assert.Single(raced.Lines);
        var preview = await run.JsonAsync(client, $"{SalesEndpoints.DraftsPath}/{raced.Id:D}/cancellation-impact");
        Assert.True(preview.GetProperty("cancellable").GetBoolean());
        await run.InstructedAsync(CompanyA, raced, "s30-race");
        using (var refused = await client.SendAsync(Cancel($"{SalesEndpoints.DraftsPath}/{raced.Id:D}/cancellation", "SENTETIK-s30-race", "4",
                   "SENTETIK yarış", preview.GetProperty("impactToken").GetString()!)))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(SalesDraftProblemCodesV1.CancellationImpactChanged,
                (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCancellations] WHERE [DraftId] = @id", ("@id", raced.Id)));
        Assert.Equal(SalesOrderLineReferenceOutcomeV1.Approved, (await LoadingAnswerAsync(run, raced.Id, racedLine.Id)).Outcome);

        // (2) A cancelled order: the answer Logistics reads before every load is NotApproved — no load, so no shipment follows.
        var cancelled = await run.ApprovedDraftAsync(CompanyA, "s30-cancelled", "6");
        var cancelledLine = Assert.Single(cancelled.Lines);
        var clean = await run.JsonAsync(client, $"{SalesEndpoints.DraftsPath}/{cancelled.Id:D}/cancellation-impact");
        using (var ok = await client.SendAsync(Cancel($"{SalesEndpoints.DraftsPath}/{cancelled.Id:D}/cancellation", "SENTETIK-s30-cancel", "4",
                   "SENTETIK iptal", clean.GetProperty("impactToken").GetString()!)))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        var loading = await LoadingAnswerAsync(run, cancelled.Id, cancelledLine.Id);
        Assert.Equal((SalesOrderLineReferenceOutcomeV1.NotApproved, "Cancelled"), (loading.Outcome, loading.ApprovalState));
    }

    /// <summary>The Sales line answer Logistics re-reads immediately before a load (the real port over the real store).</summary>
    private static async Task<SalesOrderLineReferenceAnswerV1> LoadingAnswerAsync(Run run, Guid orderId, Guid lineId)
    {
        await using var scope = run.SalesStore(CompanyA);
        var context = new CompanyContext();
        context.Set(CompanyA);
        return await new SalesOrderLineReferencePort(scope.Store, context).GetApprovedLineForLoadingAsync(orderId, lineId, Day);
    }
}
