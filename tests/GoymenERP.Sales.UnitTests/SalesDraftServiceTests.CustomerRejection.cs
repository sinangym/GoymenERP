using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D115 (EK14) over SYNTHETIC owners: the customer rejects the internally approved revision awaiting its acceptance (reason
/// required, under the customer-acceptance name). Nothing is deleted: the rejected revision stays recorded as rejected, and the
/// line port (SAT-D113), the invoicing gate (SAT-D114/D121), the realization basis and the acceptance axis continue on the
/// revision the customer last accepted. A newer revision is measured against that accepted revision too.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task SAT_D115_a_customer_rejection_keeps_shipping_and_invoicing_on_the_last_accepted_revision_and_nothing_is_deleted()
    {
        var world = new World();
        var (approved, line) = await AcceptedApprovedAsync(world);
        // SAT-D111/D112: the revision's submission reads Logistics' floor — the owners answer nothing here.
        Owners(world);
        var port = LinePort(world);

        // Rev.1: 1.25 → 2 kg, internally approved, waiting for the customer (SAT-D113: nothing ships; SAT-D114: invoicing waits).
        await world.Service().ReviseQuantityAsync(approved.Id,
            new SalesDraftQuantityRevisionRequest("5", "SENTETIK müşteri 2 kg istedi", [new SalesDraftLineQuantityV1(line, "2")]), Metadata("k-rj-up"));
        await world.Service().SubmitDraftAsync(approved.Id, Command("6"), Metadata("k-rj-submit"));
        await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(approved.Id, Command("7"), Metadata("k-rj-approve")));
        var waiting = await port.GetApprovedLineAsync(approved.Id, line);
        Assert.Equal((SalesOrderLineReferenceOutcomeV1.NotApproved, "CustomerAcceptancePending"), (waiting.Outcome, waiting.ApprovalState));
        Assert.Equal((SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance, (string?)null), await GateAsync(world, approved.Id));

        // The reason is required: 422, not recorded (the same key may carry a reason next).
        var blank = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Id, Command("8", "   "), Metadata("k-rj-reject")));
        Assert.Equal((422, "validation_failed", "reason", SalesRuleCodes.RevisionReasonRequired),
            (blank.Status, blank.Code, blank.Errors[0].Field, blank.Errors[0].Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.RecordCustomerRejectionV1);

        var rejected = await world.Service().RecordCustomerRejectionAsync(approved.Id, Command("8", "  SENTETIK müşteri 2 kg istemedi "),
            Metadata("k-rj-reject"));
        Assert.Equal(("9", "Rev.1", "Approved", SalesDraftApiV1.Rev0, false), (rejected.Detail.Draft.Version, rejected.Detail.Draft.Revision,
            rejected.Detail.Draft.ApprovalState, rejected.Detail.CustomerAcceptance.AcceptedRevision,
            rejected.Detail.CustomerAcceptance.IsCurrentRevisionAccepted));
        var recorded = Assert.Single(rejected.Detail.CustomerAcceptance.Rejections!);
        Assert.Equal(("Rev.1", Actor, "SENTETIK müşteri 2 kg istemedi"), (recorded.Revision, recorded.RejectedBy, recorded.Reason));
        // Still an order: it goes on as the customer accepted it.
        Assert.Equal(SalesCommercialStageV1.Order, rejected.Detail.Draft.CommercialStage);
        // The rejected Rev.1 stays as it is (2 kg); nothing is reverted or deleted.
        Assert.Equal("2", Assert.Single(rejected.Detail.Lines).Quantity);
        var transition = world.Store.Transitions[^1];
        Assert.Equal((SalesDraftCommands.RecordCustomerRejectionV1, SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord,
                "sales.order-draft.customer-rejection-recorded.v1"),
            (transition.Command, transition.Envelope.PermissionCode, transition.Audit.EventType));

        // SAT-D115: shipping continues on Rev.0 (1.25 kg, the cap), never on the rejected 2 kg.
        var answer = await port.GetApprovedLineForLoadingAsync(approved.Id, line, Day);
        Assert.Equal((SalesOrderLineReferenceOutcomeV1.Approved, 0, "1.25", "1.25", SalesOrderLineRevisionBasisV1.LastApprovedRevision, "CustomerRejected"),
            (answer.Outcome, answer.Line!.Revision, answer.Line.QuantityText, answer.Line.ShippingCapQuantityText, answer.Line.RevisionBasis,
                answer.Line.PendingApprovalState));
        Assert.Equal(("1.25", SalesOrderLineLoadingLimitSourcesV1.ReapprovalShippingCap),
            (answer.Line.LoadingLimit!.MaximumAggregateQuantityText, answer.Line.LoadingLimit.SourceOwner));
        var listed = Assert.Single((await port.ListApprovedLinesAsync(10, null)).Items);
        Assert.Equal((0, "1.25", "1.25"), (listed.Revision, listed.QuantityText, listed.ShippingCapQuantityText));
        // Invoicing opens at Rev.0's prices; the acceptance axis says the current revision was rejected; realization on Rev.0.
        Assert.Equal((SalesDraftInvoicingGatesV1.Open, SalesDraftApiV1.Rev0), await GateAsync(world, approved.Id));
        var status = await world.Service().GetDraftStatusAsync(approved.Id);
        Assert.Equal((SalesDraftStatusAxisStatesV1.Rejected, SalesDraftApiV1.Rev0, SalesDraftApiV1.Rev0),
            (status.CustomerAcceptance.State, status.CustomerAcceptance.AcceptedRevision, status.Realization.BasisRevision));
        Assert.Equal("1.25", Assert.Single(status.Realization.Lines).Ordered);

        // The same key and content: the recorded result again; nothing is written twice.
        var replay = await world.Service().RecordCustomerRejectionAsync(approved.Id, Command("8", "  SENTETIK müşteri 2 kg istemedi "),
            Metadata("k-rj-reject", correlation: "retry"));
        Assert.True(replay.IsReplay);
        Assert.Single(world.Store.Transitions, item => item.Command == SalesDraftCommands.RecordCustomerRejectionV1);

        // A rejected revision is neither rejected again nor accepted afterwards (409, recorded).
        var again = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Id, Command("9", "SENTETIK"), Metadata("k-rj-again")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), (again.Status, again.Code));
        var accept = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerAcceptanceAsync(approved.Id, Command("9"), Metadata("k-rj-accept")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), (accept.Status, accept.Code));
        // A stale version: the recorded 409 version_conflict.
        var stale = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Id, Command("8", "SENTETIK"), Metadata("k-rj-stale")));
        Assert.Equal((409, SalesDraftProblemCodesV1.VersionConflict), (stale.Status, stale.Code));

        // A new revision (Rev.2, 1 kg) is measured against the ACCEPTED Rev.0: shipping goes on there, the decrease caps it.
        await world.Service().ReviseQuantityAsync(approved.Id,
            new SalesDraftQuantityRevisionRequest("9", "SENTETIK yeni teklif 1 kg", [new SalesDraftLineQuantityV1(line, "1")]), Metadata("k-rj-down"));
        await AssertLastApprovedAsync(port, approved.Id, line, "Preparing", "1.25", "1", "10");
        Assert.Equal((SalesDraftInvoicingGatesV1.AwaitingReapproval, (string?)null), await GateAsync(world, approved.Id));
        var reread = await world.Service().GetDraftDetailAsync(approved.Id);
        Assert.Equal(("Rev.2", "Rev.1"), (reread.Draft.Revision, Assert.Single(reread.CustomerAcceptance.Rejections!).Revision));
    }

    /// <summary>
    /// K3-REVIEW-B P2-1, SAT-D115 / SAT-D166 (EK23): the risk's approved unshipped remainder is measured on the revision the
    /// customer last ACCEPTED once the customer rejected the newer one — the commitment that ships and is invoiced — never on
    /// the rejected revision, in either direction.
    /// </summary>
    [Theory]
    [InlineData("1", "1", "Unavailable", SalesDraftRiskReasonCodesV1.VatInclusiveAmountUnavailable)]
    [InlineData("2", "1.25", "Available", null)]
    public async Task SAT_D166_after_a_customer_rejection_the_risk_remainder_is_the_accepted_revisions(string rejectedQuantity,
        string shipped, string expectedState, string? expectedReason)
    {
        var world = new World();
        world.PartyRisk = new FakePartyRisk(FinanceLike([]));
        var approved = await PricedApprovedAsync(world, "risk-rj");
        var draftId = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        Owners(world);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        await world.Service().RecordCustomerAcceptanceAsync(draftId, Command("5"), Metadata("risk-rj-accept"));

        // Rev.0 1.25 kg accepted; Rev.1 asks another quantity, is approved and the customer rejects it.
        var revised = await world.Service().ReviseQuantityAsync(draftId,
            new SalesDraftQuantityRevisionRequest("6", "SENTETIK revizyon", [new SalesDraftLineQuantityV1(line, rejectedQuantity)]),
            Metadata("risk-rj-revise"));
        // SAT-D553 (a): the increase to 2 kg drops the line's discount approval; another person approves it again.
        if (rejectedQuantity == "2") revised = await ReapproveDiscountAfterIncreaseAsync(world, draftId, revised, "risk-rj-discount");
        var submitted = await world.Service().SubmitDraftAsync(draftId, Command(revised.Detail.Draft.Version), Metadata("risk-rj-r1-submit"));
        var decided = await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(draftId,
            Command(submitted.Detail.Draft.Version), Metadata("risk-rj-r1-approve")));
        var rejected = await world.Service().RecordCustomerRejectionAsync(draftId, Command(decided.Detail.Draft.Version, "SENTETIK müşteri istemedi"),
            Metadata("risk-rj-reject"));
        Assert.Equal(("Rev.1", rejectedQuantity), (rejected.Detail.Draft.Revision, rejected.Detail.Lines[0].Quantity));
        // SAT-D165: the print read names the accepted Rev.0 — its quantity and its OWN approval facts (K3-REVIEW-B round 2 P3-1).
        var print = await world.Service().GetOrderPrintPricingAsync(draftId);
        var printed = print.AcceptedRevision!;
        Assert.Equal(("Rev.0", "1.25"), (printed.Revision, Assert.Single(printed.Lines).Quantity));
        Assert.Equal((approved.Approval.SubmittedBy, approved.Approval.DecidedBy, approved.Approval.DecidedAtUtc),
            (printed.Approval!.SubmittedBy, printed.Approval.DecidedBy, printed.Approval.DecidedAtUtc));
        Assert.NotEqual(rejected.Detail.Approval.DecidedAtUtc, printed.Approval.DecidedAtUtc);
        // MOD-07: the printed totals are the calculator's on Rev.0's 1.25 kg × 12.50 = 15.625 → 15.63, never the rejected Rev.1's.
        var totals = print.Totals!;
        Assert.Equal(("Rev.0", "1.25", "15.63"), (totals.Revision, Assert.Single(totals.Lines).Total.Quantity, totals.Document.NetAmount));

        // Partly shipped: 1 kg of Rev.0's 1.25 leaves 0.25 kg priced at Rev.0 — unavailable (its VAT has no source), never a
        // recorded zero (Rev.1's 1 kg would leave nothing). 1.25 kg shipped leaves nothing of Rev.0 — a recorded zero (Rev.1's
        // 2 kg would leave 0.75 kg).
        var quantity = decimal.Parse(shipped, System.Globalization.CultureInfo.InvariantCulture);
        world.Deliveries = new FakeDeliveries(order => new(Company, order, [new(line, KgUnit, quantity, quantity)]));
        var check = await world.Service().GetDraftRiskCheckAsync(draftId);
        Assert.Equal((expectedState, expectedReason), (check.Components[2].State, check.Components[2].ReasonCode));
        if (expectedState == "Available")
        {
            Assert.Empty(check.Components[2].Amounts!);
        }
        else
        {
            Assert.Null(check.Components[2].Amounts);
        }
    }

    /// <summary>
    /// K3-REVIEW-B P3-1 / P3-2: a rejected revision that changed the customer account. Nothing ships (the accepted Rev.0 names
    /// another account than the header) and invoicing waits for the customer too — never Open at Rev.0 under a header the
    /// customer did not accept. A newer revision that returns to the accepted account is no customer change against the
    /// ACCEPTED revision (SAT-D103): shipping goes on under Rev.0 while it is prepared.
    /// </summary>
    [Fact]
    public async Task SAT_D115_a_rejected_customer_change_ships_and_invoices_nothing_and_returning_to_the_accepted_customer_ships_on_rev0()
    {
        var world = new World();
        Owners(world);
        var (approved, line) = await AcceptedApprovedAsync(world);
        var port = LinePort(world);

        await world.Service().ReviseHeaderAsync(approved.Id,
            HeaderRevision("5", account: NewAccount, reason: "SENTETIK cari hesap değişti"), Metadata("k-rjh-revise"));
        await world.Service().SubmitDraftAsync(approved.Id, Command("6"), Metadata("k-rjh-submit"));
        await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(approved.Id, Command("7"), Metadata("k-rjh-approve")));
        await world.Service().RecordCustomerRejectionAsync(approved.Id, Command("8", "SENTETIK müşteri cari değişikliğini istemedi"),
            Metadata("k-rjh-reject"));

        var stopped = await port.GetApprovedLineAsync(approved.Id, line);
        Assert.Equal((SalesOrderLineReferenceOutcomeV1.NotApproved, "HeaderRevisionPending"), (stopped.Outcome, stopped.ApprovalState));
        Assert.Equal((SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance, (string?)null), await GateAsync(world, approved.Id));
        Assert.Equal(SalesDraftStatusAxisStatesV1.Rejected, (await world.Service().GetDraftStatusAsync(approved.Id)).CustomerAcceptance.State);
        // K3-REVIEW-B round 2 P2-1: no PDF — the accepted Rev.0 cannot be printed under this header, the rejected Rev.1 never is.
        var pdf = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetOrderPrintPricingAsync(approved.Id));
        Assert.Equal((409, SalesDraftProblemCodesV1.OrderPdfCustomerRevisionPending), (pdf.Status, pdf.Code));
        // P3-2: the accepted Rev.0 is not this header's commitment — the remainder is unavailable, never Rev.0 counted under it.
        world.PartyRisk = new FakePartyRisk(FinanceLike([]));
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        var risk = await world.Service().GetDraftRiskCheckAsync(approved.Id);
        Assert.Equal(("Unavailable", SalesDraftRiskReasonCodesV1.OrderBasisUnreadable), (risk.Components[2].State, risk.Components[2].ReasonCode));

        // Rev.2 returns to the accepted account: compared with the ACCEPTED Rev.0, never the rejected Rev.1.
        var back = await world.Service().ReviseHeaderAsync(approved.Id,
            HeaderRevision("9", account: Account, reason: "SENTETIK eski cari hesaba dönüldü"), Metadata("k-rjh-back"));
        Assert.Equal(("Rev.2", "Preparing"), (back.Detail.Draft.Revision, back.Detail.Draft.ApprovalState));
        Assert.False((await world.Service().GetDraftHeaderAsync(approved.Id)).CustomerOrCurrencyRevisionPending);
        var answer = await port.GetApprovedLineAsync(approved.Id, line);
        Assert.Equal((SalesOrderLineReferenceOutcomeV1.Approved, 0, Account, SalesOrderLineRevisionBasisV1.LastApprovedRevision),
            (answer.Outcome, answer.Line!.Revision, answer.Line.CompanyAccountId, answer.Line.RevisionBasis));
        Assert.Equal((SalesDraftInvoicingGatesV1.AwaitingReapproval, (string?)null), await GateAsync(world, approved.Id));
    }

    [Fact]
    public async Task SAT_D115_a_revision_never_accepted_before_or_already_accepted_is_not_rejected_and_the_name_is_required()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        // Rev.0 never accepted: there is nothing to continue on (SAT-D113: Rev.0's behaviour is unchanged) — 409.
        var first = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Draft.Id, Command("4", "SENTETIK"), Metadata("k-rj0")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), (first.Status, first.Code));

        var accepted = await world.Service().RecordCustomerAcceptanceAsync(approved.Draft.Id, Command("4"), Metadata("k-rj0-accept"));
        var acceptedNow = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Draft.Id, Command(accepted.Detail.Draft.Version, "SENTETIK"), Metadata("k-rj0-b")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), (acceptedNow.Status, acceptedNow.Code));

        // Without the customer-acceptance name: 403 before anything is read or recorded.
        world.Authority.Denied.Add(SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord);
        var forbidden = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().RecordCustomerRejectionAsync(approved.Draft.Id, Command("5", "SENTETIK"), Metadata("k-rj0-c")));
        Assert.Equal(403, forbidden.Status);
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.RecordCustomerRejectionV1);
    }

    [Fact]
    public void SAT_D115_the_domain_refuses_a_stored_rejection_that_does_not_fit_the_revisions()
    {
        var currency = Guid.NewGuid();
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "S-1", new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), currency, Day),
            new MoneyProfileSnapshot(Company, currency, SalesOrderDraft.MoneyOperation, Guid.NewGuid(), "1", Day, true, Day, null, 2),
            DateTimeOffset.UnixEpoch, customerAcceptanceRequired: true);
        // Rev.0 is never a rejected revision, and nothing above the current revision exists.
        Assert.Throws<InvalidOperationException>(() => draft.RestoreCustomerRejection(
            new CustomerRejectionFacts(0, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK")));
        Assert.Throws<InvalidOperationException>(() => draft.RestoreCustomerRejection(
            new CustomerRejectionFacts(1, "SENTETIK", DateTimeOffset.UnixEpoch, "SENTETIK")));
        Assert.Empty(draft.CustomerRejections);
        Assert.Null(draft.CustomerAcceptedFallback);
    }
}
