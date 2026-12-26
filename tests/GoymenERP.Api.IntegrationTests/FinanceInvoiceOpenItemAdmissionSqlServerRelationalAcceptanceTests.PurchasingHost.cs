using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 through the real Purchasing host adapter (SENTETIK data only): the supplier's own invoice number and date that
/// Purchasing puts on its offer reach Finance, so an invoice the opening balances already hold is refused with its reason —
/// Purchasing keeps the invoice FinancePending on a Refused answer — and no second payable is written.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task PurchaseInvoice_with_an_opening_line_is_refused_stays_finance_pending_and_writes_no_second_payable()
    {
        await using var run = await Run.StartAsync();
        await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningPayableInvoice,
            (2, "SNT-ALIS-0042", new DateOnly(2026, 12, 10), "250.00", "250.00"));
        var offer = PurchaseOffer("250.00") with { SourceDocumentNo = " snt-alis -0042 ", DocumentDate = new DateOnly(2026, 12, 10) };

        var refused = await run.AdmitThroughPurchasingHostAsync(offer, FoundCutoff);
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "finance_invoice_in_opening"), (refused.Outcome, refused.Reason));
        // The same offer again is judged again (no terminal refusal) and is refused the same way.
        var again = await run.AdmitThroughPurchasingHostAsync(offer, FoundCutoff);
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "finance_invoice_in_opening"), (again.Outcome, again.Reason));

        await using (var db = run.EconomicDateContext())
        {
            Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == offer.InvoiceId));
            Assert.Equal(0, await db.OpenItemSourceBatches.CountAsync(receipt => receipt.Id == offer.AdmissionId));
            // The only payable of the Cari is the opening line's own item, not yet created by its pending batch: none here.
            Assert.Equal(0, await db.OpenItems.CountAsync(item => item.PartyId == Party));
        }
    }

    [SqlServerFact]
    public async Task PurchaseInvoice_offer_without_a_document_date_never_takes_its_economic_date_and_waits_or_is_refused_without_a_row()
    {
        await using var run = await Run.StartAsync();
        // An offer built before Purchasing sent the supplier's date: the economic date (after the cut-off) does not stand in.
        var undated = PurchaseOffer("250.00") with { EconomicDate = Cutoff.AddDays(5) };
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "finance_invoice_date_required_for_opening_cutoff"),
            ToPair(await run.AdmitThroughPurchasingHostAsync(undated, FoundCutoff)));
        // A cut-off not yet approved is a wait (Purchasing keeps FinancePending and retries), with the reason carried.
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, "finance_invoice_opening_cutoff_not_configured"),
            ToPair(await run.AdmitThroughPurchasingHostAsync(undated,
                SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured))));
        await using var db = run.EconomicDateContext();
        Assert.Equal(0, await db.OpenItemSourceBatches.CountAsync(receipt => receipt.Id == undated.AdmissionId));
        Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == undated.InvoiceId));

        static (PurchaseInvoiceFinanceAdmissionOutcomeV1, string) ToPair(PurchaseInvoiceFinanceAdmissionAnswerV1 answer) =>
            (answer.Outcome, answer.Reason);
    }

    private static PurchaseInvoiceFinanceAdmissionRequestV1 PurchaseOffer(string amount) => new(CompanyA, Actor,
        $"SENTETIK-alis-{Guid.NewGuid():N}", null, $"SENTETIK-alis-key-{Guid.NewGuid():N}", Guid.NewGuid(), Guid.NewGuid(), "1",
        Party, Account, Lira, null,
        [new PurchaseInvoiceFinanceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2027, 2, 1), amount, null)],
        EconomicDate: new DateOnly(2026, 12, 10));

    private sealed partial class Run
    {
        public async Task<PurchaseInvoiceFinanceAdmissionAnswerV1> AdmitThroughPurchasingHostAsync(
            PurchaseInvoiceFinanceAdmissionRequestV1 offer, IFinanceOpeningCutoffDateReadPortV1 openingCutoff)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(offer.CompanyId);
            var collector = new AuditEventCollector();
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(offer.ActorId, offer.CompanyId), new SyntheticParty(offer.CompanyId),
                new SyntheticAuthority(PermissionDecision.Allowed), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, openingCutoff);
            return await new PurchaseInvoiceFinanceAdmissionAdapter(service, new NoParentOrders()).AdmitAsync(offer, CancellationToken.None);
        }
    }

    /// <summary>AG-031 merge: the adapter's order port; these offers name no mixed service order, so the ids pass unchanged.</summary>
    private sealed class NoParentOrders : GoymenERP.Modules.Purchasing.Application.Contracts.IPurchaseOrderAdvanceReadPortV1
    {
        public Task<GoymenERP.Modules.Purchasing.Application.Contracts.PurchaseOrderAdvanceAnswerV1> ReadAsync(Guid companyId,
            Guid orderId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> WithParentOrdersAsync(Guid companyId, IReadOnlyCollection<Guid> orderIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Guid>>([.. orderIds]);
    }
}
