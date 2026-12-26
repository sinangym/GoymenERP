using System.Data;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// URT-D113 over SYNTHETIC owners: with the host's <see cref="ISalesOrderCancellationProductionDecisionParticipantV1"/> composed, linked
/// production is shown but does not stop the cancellation; the planner's decision is opened in the cancellation's own transaction.
/// Without it linked production blocks as before (<see cref="An_open_linked_supply_blocks_the_cancellation_and_the_force_close"/>).
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Theory]
    [InlineData(SalesLinkedSupplyDocumentTypesV1.ProductionOrder)]
    [InlineData(SalesLinkedSupplyDocumentTypesV1.ProductionPlan)]
    public async Task URT_D113_linked_production_is_shown_and_the_cancellation_opens_the_planners_decision_once(string documentType)
    {
        var (world, approved, line, decisions) = await ProducedAsync(documentType);

        var preview = await world.Service().GetCancellationImpactAsync(approved.Draft.Id);
        Assert.True(preview.Cancellable);
        Assert.Equal(SalesCancellationImpactStatusesV1.Present, Status(preview, SalesCancellationImpactSourcesV1.LinkedProduction));
        Assert.Empty(decisions.Requests);

        var request = new SalesDraftCancelRequest("4", "neden", preview.ImpactToken);
        var cancelled = await world.Service().CancelDraftAsync(approved.Draft.Id, request, Metadata("k-production"));
        Assert.Equal("Cancelled", cancelled.Detail.Draft.State);
        var asked = Assert.Single(decisions.Requests);
        Assert.Same(FakeTransaction.Instance, asked.Transaction);
        Assert.Equal((approved.Draft.Id, approved.Draft.DocumentNo), (asked.Request.OrderId, asked.Request.OrderNo));
        Assert.Equal([line], asked.Request.LineIds);
        Assert.Equal((CancelPermission, "k-production"), (asked.Request.Envelope.PermissionCode, asked.Request.Envelope.IdempotencyKey));

        Assert.True((await world.Service().CancelDraftAsync(approved.Draft.Id, request, Metadata("k-production"))).IsReplay);
        Assert.Single(decisions.Requests);
    }

    [Fact]
    public async Task URT_D113_the_decision_is_asked_even_when_the_preview_saw_no_production()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        Owners(world);
        var decisions = new FakeProductionDecisions();
        world.ProductionDecisions = decisions;
        var preview = await world.Service().GetCancellationImpactAsync(approved.Draft.Id);
        await world.Service().CancelDraftAsync(approved.Draft.Id, new SalesDraftCancelRequest("4", "neden", preview.ImpactToken),
            Metadata("k-production-late"));
        Assert.Single(decisions.Requests);
    }

    [Fact]
    public async Task URT_D113_a_refusing_production_owner_cancels_nothing_and_only_a_terminal_refusal_is_recorded()
    {
        var (world, approved, _, decisions) = await ProducedAsync(SalesLinkedSupplyDocumentTypesV1.ProductionOrder);
        var preview = await world.Service().GetCancellationImpactAsync(approved.Draft.Id);
        Task<SalesOrderDraftResponse> CancelAsync(string key) => world.Service().CancelDraftAsync(approved.Draft.Id,
            new SalesDraftCancelRequest("4", "neden", preview.ImpactToken), Metadata(key));

        decisions.Refusal = new SalesCancellationProductionDecisionException(500, "service_unavailable", terminal: false);
        var unread = await Assert.ThrowsAsync<SalesDraftServiceException>(() => CancelAsync("k-a"));
        Assert.Equal((503, "service_unavailable"), Status(unread));
        Assert.Empty(world.Store.Refusals);

        decisions.Refusal = new SalesCancellationProductionDecisionException(409, "synthetic_plan_conflict", terminal: true);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => CancelAsync("k-b"));
        Assert.Equal((409, "synthetic_plan_conflict"), Status(refused));
        Assert.Equal([new SalesDraftFieldError(SalesCancellationImpactSourcesV1.LinkedProduction, "synthetic_plan_conflict")], refused.Errors);
        Assert.Single(world.Store.Refusals);
        Assert.Empty(world.Store.Cancellations);

        decisions.Refusal = null;
        Assert.True((await Assert.ThrowsAsync<SalesDraftServiceException>(() => CancelAsync("k-b"))).IsReplay);
        Assert.Equal("Cancelled", (await CancelAsync("k-a")).Detail.Draft.State);
    }

    [Fact]
    public async Task URT_D113_changes_neither_linked_purchasing_nor_an_unreadable_production_nor_the_force_close()
    {
        var (world, approved, line, decisions) = await ProducedAsync(SalesLinkedSupplyDocumentTypesV1.ProductionOrder);
        var close = await world.Service().GetForceCloseImpactAsync(approved.Draft.Id);
        Assert.False(close.Closable);

        world.LinkedSupplies.Add(Linked(SalesLinkedSupplyKindsV1.Purchasing, SalesLinkedSupplyDocumentTypesV1.PurchaseOrder, line));
        var preview = await world.Service().GetCancellationImpactAsync(approved.Draft.Id);
        Assert.False(preview.Cancellable);
        var blocked = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().CancelDraftAsync(approved.Draft.Id,
            new SalesDraftCancelRequest("4", "neden", preview.ImpactToken), Metadata("k-purchase")));
        // Only what blocks is named: the production is not the obstacle.
        Assert.Equal([new SalesDraftFieldError(SalesCancellationImpactSourcesV1.LinkedPurchasing, SalesCancellationImpactStatusesV1.Present)], blocked.Errors);

        world.LinkedSupplies.Clear();
        world.LinkedSupplies.Add(new FakeLinkedSupply(SalesLinkedSupplyKindsV1.Production, (_, _) => throw new InvalidOperationException("SENTETIK")));
        Assert.False((await world.Service().GetCancellationImpactAsync(approved.Draft.Id)).Cancellable);
        Assert.Empty(decisions.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Linked_production_refuses_a_customer_or_a_currency_change_even_with_the_cancellation_decision_composed(bool currency)
    {
        var world = new World();
        Owners(world);
        var (approved, line) = await AcceptedApprovedAsync(world);
        var production = Linked(SalesLinkedSupplyKindsV1.Production, SalesLinkedSupplyDocumentTypesV1.ProductionOrder, line);
        world.LinkedSupplies.Add(production);
        var decisions = new FakeProductionDecisions();
        world.ProductionDecisions = decisions;
        var change = currency ? HeaderRevision("5", account: Account, currency: NewCurrency) : HeaderRevision("5", account: NewAccount);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseHeaderAsync(approved.Id, change,
            Metadata("k-linked")));
        Assert.Equal((409, SalesDraftProblemCodesV1.RevisionBlocked), Status(refused));
        Assert.Equal([new SalesDraftFieldError(SalesCancellationImpactSourcesV1.LinkedProduction, SalesDraftProblemCodesV1.RevisionBlocked)],
            refused.Errors);
        Assert.Empty(world.Store.Refusals);

        // Production linked after the revision was prepared refuses its approval in the same way.
        world.LinkedSupplies.Remove(production);
        await world.Service().ReviseHeaderAsync(approved.Id, change, Metadata("k-linked-later"));
        await world.Service().SubmitDraftAsync(approved.Id, Command("6"), Metadata("k-linked-submit"));
        world.LinkedSupplies.Add(production);
        var late = await Assert.ThrowsAsync<SalesDraftServiceException>(() => WithIndependentApproverAsync(world,
            () => world.Service().ApproveDraftAsync(approved.Id, Command("7"), Metadata("k-linked-approve"))));
        Assert.Equal((409, SalesDraftProblemCodesV1.RevisionBlocked), Status(late));
        Assert.Empty(decisions.Requests);
    }

    private static async Task<(World World, SalesOrderDraftDetailView Approved, Guid Line, FakeProductionDecisions Decisions)> ProducedAsync(
        string documentType)
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        var line = approved.Lines[0].LineId;
        Owners(world);
        world.LinkedSupplies.Add(Linked(SalesLinkedSupplyKindsV1.Production, documentType, line));
        var decisions = new FakeProductionDecisions();
        world.ProductionDecisions = decisions;
        return (world, approved, line, decisions);
    }

    private static FakeLinkedSupply Linked(string kind, string documentType, Guid line)
    {
        var item = new SalesOrderLinkedSupplyItemV1(Guid.NewGuid(), Guid.NewGuid(), documentType, "SENTETIK-1", line, "Approved", "1250.5",
            KgUnit, null, null);
        return new FakeLinkedSupply(kind, (query, answerKind) => Answer(query, answerKind, item));
    }

    /// <summary>A SYNTHETIC host participant: records each request and answers the case's refusal, if any.</summary>
    private sealed class FakeProductionDecisions : ISalesOrderCancellationProductionDecisionParticipantV1
    {
        public SalesCancellationProductionDecisionException? Refusal { get; set; }

        public List<(IDbTransaction Transaction, SalesOrderCancellationProductionDecisionRequestV1 Request)> Requests { get; } = [];

        public Task OpenDecisionsForCancelledOrderAsync(IDbTransaction transaction,
            SalesOrderCancellationProductionDecisionRequestV1 request, CancellationToken cancellationToken = default)
        {
            Requests.Add((transaction, request));
            return Refusal is null ? Task.CompletedTask : Task.FromException(Refusal);
        }
    }
}
