using GoymenERP.Modules.Audit.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 / FNS-D144 over real SQL (SENTETIK data only): a supplier advance linked to its purchase order is proposed against
/// the order's invoice when Finance admits it; accounting approves (partly or fully) or rejects; the approval is the ordinary
/// payment allocation and moves no money; the preparer never decides; a proposal its advance no longer covers is refused as
/// stale; an invoice cancellation opens the advance again; Down refuses while any advance fact exists.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private static readonly Guid AdvanceOrder = Guid.Parse("7c3f1f72-8d4c-4e9f-a021-3c4d5e6f7a01");
    private static readonly Guid SecondOrder = Guid.Parse("7c3f1f72-8d4c-4e9f-a021-3c4d5e6f7a02");
    private static readonly Guid DraftOrder = Guid.Parse("7c3f1f72-8d4c-4e9f-a021-3c4d5e6f7a03");
    private const string Accountant = "SENTETIK-muhasebe";
    private const string OtherAccountant = "SENTETIK-muhasebe-2";

    [SqlServerFact]
    public async Task AG043_a_200000_advance_is_proposed_against_its_orders_500000_invoice_and_approval_leaves_300000()
    {
        await using var run = await Run.StartAsync();
        var advance = await run.RecordPaymentAsync("200000.00");
        var euro = await run.RecordPaymentAsync("50000.00", currency: Euro);

        // The link: a draft (not approved) order is refused first; then once, replayed by its key, refused a second time; an
        // order in another currency is refused.
        Assert.Equal(FinanceSupplierAdvanceCodesV1.OrderNotApproved, (await run.AdvanceAsync("SENTETIK-linker", (service, context) =>
            service.LinkAsync(context, new CommandMetadata("ag043-link-draft"), new LinkFinanceSupplierAdvanceV1(advance, DraftOrder),
                CancellationToken.None))).Code);
        var link = await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(context,
            new CommandMetadata("ag043-link"), new LinkFinanceSupplierAdvanceV1(advance, AdvanceOrder), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, link.Outcome);
        Assert.True((await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(context,
            new CommandMetadata("ag043-link"), new LinkFinanceSupplierAdvanceV1(advance, AdvanceOrder), CancellationToken.None))).Replayed);
        Assert.Equal(FinanceSupplierAdvanceCodesV1.AlreadyLinked, (await run.AdvanceAsync("SENTETIK-linker", (service, context) =>
            service.LinkAsync(context, new CommandMetadata("ag043-link-again"), new LinkFinanceSupplierAdvanceV1(advance, SecondOrder),
                CancellationToken.None))).Code);
        Assert.Equal(FinanceSupplierAdvanceCodesV1.OrderMismatch, (await run.AdvanceAsync("SENTETIK-linker", (service, context) =>
            service.LinkAsync(context, new CommandMetadata("ag043-link-euro"), new LinkFinanceSupplierAdvanceV1(euro, AdvanceOrder),
                CancellationToken.None))).Code);

        // The order's 500,000.00 invoice: Finance proposes 200,000.00 in the admission's own save.
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var item = invoice.Installments[0].OpenItemId;
        var proposal = await run.ScalarAsync<Guid>("SELECT Id FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p "
            + "AND OpenItemId = @i AND Status = 1 AND ProposedAmountText = N'200000.00'", ("@p", advance), ("@i", item));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p",
            ("@p", euro)));

        // The preparers never decide: the admission (the proposal's maker) and the advance's own preparer.
        foreach (var preparer in new[] { Actor, "SENTETIK-preparer" })
            Assert.Equal((CommandOutcome.Denied, FinanceSupplierAdvanceCodesV1.DeciderIsPreparer),
                await DecideAsync(run, preparer, proposal, $"ag043-self-{preparer}", "1", approve: true));
        Assert.Equal(FinanceSupplierAdvanceCodesV1.AmountExceedsProposal,
            (await DecideAsync(run, Accountant, proposal, "ag043-over", "1", approve: true, amount: "200000.01")).Code);

        // Approved: one allocation, the payable is 300,000.00, the advance is used up, no money moved.
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await DecideAsync(run, Accountant, proposal, "ag043-approve", "1",
            approve: true));
        Assert.Equal("300000.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
            ("@i", item)));
        Assert.Equal("0.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @p", ("@p", advance)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE PaymentId = @p "
            + "AND OpenItemId = @i AND AmountText = N'200000.00' AND Status = 1", ("@p", advance), ("@i", item)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal((CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.VersionConflict),
            await DecideAsync(run, OtherAccountant, proposal, "ag043-approve-late", "1", approve: true));

        // The invoice is cancelled: the allocation is released and the advance is an open item again; still no money moved.
        var cancelled = await run.CancelAsync("ag043-cancel", invoice, releaseActiveAllocations: true);
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);
        Assert.Equal("200000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @p", ("@p", advance)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    [SqlServerFact]
    public async Task AG043_a_partial_approval_a_stale_proposal_a_rejection_and_two_racing_approvals_use_an_advance_once()
    {
        await using var run = await Run.StartAsync();
        var advance = await run.RecordPaymentAsync("200000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(
            context, new CommandMetadata("ag043-p-link"), new LinkFinanceSupplierAdvanceV1(advance, AdvanceOrder),
            CancellationToken.None))).Outcome);

        // Partly: 120,000.00 of the proposed 200,000.00; 80,000.00 of the advance stays open.
        var invoice = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "500000.00");
        var proposal = await ProposalAsync(run, advance, invoice.Installments[0].OpenItemId);
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await DecideAsync(run, Accountant, proposal, "ag043-part", "1",
            approve: true, amount: "120000.00"));
        Assert.Equal("380000.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
            ("@i", invoice.Installments[0].OpenItemId)));
        Assert.Equal("80000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @p", ("@p", advance)));

        // The next invoice of the order proposes the 80,000.00 left; while it waits, 30,000.00 of the advance is allocated by
        // hand to another invoice: the proposal no longer fits and is refused as stale, nothing changes; then rejected.
        var next = await run.AdmitOrderInvoiceAsync([AdvanceOrder], "100000.00");
        var stale = await ProposalAsync(run, advance, next.Installments[0].OpenItemId);
        Assert.Equal("80000.00", await run.ScalarAsync<string>(
            "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id", ("@id", stale)));
        // FNS-D253: while the proposal waits, the linked advance itself is not allocated by hand; another (unlinked) payment
        // pays 30,000.00 of the invoice instead — the 80,000.00 proposal no longer fits the item.
        var other = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "30000.00");
        Assert.Contains((await run.CreateAsync("ag043-by-hand", Allocate(advance, other.Installments[0].OpenItemId, "30000.00")
            with { ExpectedPaymentVersion = "3" })).Issues, x => x.Code == FinanceSupplierAdvanceCodesV1.LinkedOffsetPending);
        var unlinked = await run.RecordPaymentAsync("30000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("ag043-by-hand-other", Allocate(unlinked,
            next.Installments[0].OpenItemId, "30000.00"))).Outcome);
        Assert.Equal((CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.Stale),
            await DecideAsync(run, Accountant, stale, "ag043-stale", "1", approve: true));
        Assert.Equal("70000.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
            ("@i", next.Installments[0].OpenItemId)));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await DecideAsync(run, Accountant, stale, "ag043-reject", "1",
            approve: false, reason: "SENTETIK avans başka faturaya kullanıldı"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT Status FROM finance.SupplierAdvanceOffsetProposals WHERE Id = @id",
            ("@id", stale)));

        // Two accountants approve one proposal at once: exactly one allocation, the other answer is a refusal.
        var racing = await run.RecordPaymentAsync("50000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(
            context, new CommandMetadata("ag043-race-link"), new LinkFinanceSupplierAdvanceV1(racing, SecondOrder),
            CancellationToken.None))).Outcome);
        var raced = await run.AdmitOrderInvoiceAsync([SecondOrder], "50000.00");
        var shared = await ProposalAsync(run, racing, raced.Installments[0].OpenItemId);
        var answers = await Task.WhenAll(
            DecideAsync(run, Accountant, shared, "ag043-race-1", "1", approve: true),
            DecideAsync(run, OtherAccountant, shared, "ag043-race-2", "1", approve: true));
        Assert.Equal(1, answers.Count(answer => answer.Outcome == CommandOutcome.Succeeded));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE PaymentId = @p",
            ("@p", racing)));
        Assert.Equal("0.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @p", ("@p", racing)));
    }

    [SqlServerFact]
    public async Task AG043_the_supplier_advance_migrations_Down_passes_with_no_advance_and_refuses_while_a_link_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSupplierAdvanceOffsets().DownOperations[0]).Sql;
        Assert.Equal(-1, await run.ScalarAsync<int>(guard + "; SELECT -1"));
        var advance = await run.RecordPaymentAsync("1000.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(
            context, new CommandMetadata("ag043-down-link"), new LinkFinanceSupplierAdvanceV1(advance, AdvanceOrder),
            CancellationToken.None))).Outcome);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT -1"));
        Assert.Equal(52666, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceLinks"));
    }

    [SqlServerFact]
    public async Task AG043_Sinans_figures_hold_with_an_approved_advance_offset_388000_more_passes_and_one_kurus_more_does_not()
    {
        // 480,000.00 − 42,000.00 pending return = 438,000.00. A 50,000.00 advance is recorded and offset (approved) first: what
        // is left for new money is 388,000.00 — 250,000.00 bank + 138,000.00 card both pass, 138,000.01 cannot pass with it.
        foreach (var (card, passes) in new[] { ("138000.00", 2), ("138000.01", 1) })
        {
            await using var run = await Run.StartAsync();
            var cap = await SharedCap.StartAsync(run);
            Assert.True(await (await cap.PrepareAsync("advance", "50000.00"))(), string.Join(",", cap.Refusals));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals WHERE Status = 2"));
            var steps = new[] { await cap.PrepareAsync("bank", "250000.00"), await cap.PrepareAsync("card", card) };
            var results = await Task.WhenAll(steps.Select(step => step()));
            Assert.Equal(passes, results.Count(x => x));
            await cap.AssertWithinAsync($"advance(50000.00)+bank(250000.00)+card({card})");
        }
    }

    private static async Task<Guid> ProposalAsync(Run run, Guid payment, Guid item) =>
        await run.ScalarAsync<Guid>("SELECT Id FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId = @p AND OpenItemId = @i "
            + "AND Status = 1", ("@p", payment), ("@i", item));

    private static async Task<(CommandOutcome Outcome, string? Code)> DecideAsync(Run run, string actor, Guid proposal, string key,
        string version, bool approve, string? amount = null, string? reason = null)
    {
        var result = await run.AdvanceAsync(actor, (service, context) => approve
            ? service.ApproveOffsetAsync(context, new CommandMetadata(key), proposal,
                new DecideFinanceSupplierAdvanceOffsetV1(version, amount, reason), CancellationToken.None)
            : service.RejectOffsetAsync(context, new CommandMetadata(key), proposal,
                new DecideFinanceSupplierAdvanceOffsetV1(version, null, reason), CancellationToken.None));
        return (result.Outcome, result.Code);
    }

    private sealed partial class Run
    {
        /// <summary>A Purchasing invoice of the given orders (SENTETIK), admitted by <see cref="Actor"/>.</summary>
        public async Task<FinanceInvoiceOpenItemAdmissionV1> AdmitOrderInvoiceAsync(Guid[] orders, params string[] amounts)
        {
            var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Purchasing, Guid.NewGuid(),
                "invoice-v1", Party, Account, Lira, null,
                [.. amounts.Select((amount, index) => new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(),
                    index + 1, new DateOnly(2026, 12, 1).AddMonths(index), amount, null))], PurchaseOrderIds: orders);
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticParty(), new SyntheticAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default, orderShares: OrderShares));
            OrderShares.Admitted(invoice);
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, Actor, $"ag043-{Guid.NewGuid():N}", null),
                new CommandMetadata($"ag043-admit-{invoice.InvoiceId:N}"), invoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return invoice;
        }

        /// <summary>The supplier advance service as <paramref name="actor"/>, with the SENTETIK order read.</summary>
        public async Task<FinanceSupplierAdvanceCommandResultV1> AdvanceAsync(string actor,
            Func<FinanceSupplierAdvanceServiceV1, FinanceContext, Task<FinanceSupplierAdvanceCommandResultV1>> call,
            IFinanceSupplierReturnPendingPortV1? supplierReturns = null)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var envelope = new FinanceAuditEnvelope("synthetic.finance.supplier-advances", ["SENTETIK-FINANCE"], "Web");
            var service = new FinanceSupplierAdvanceServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new SyntheticPermissions([PermissionDecision.Allowed]), collector,
                new FinanceSupplierAdvanceEnvelopes(envelope, envelope), TimeProvider.System, new SyntheticOrders(),
                supplierReturns: supplierReturns, orderShares: OrderShares);
            return await call(service, new FinanceContext(CompanyA, actor, $"ag043-{Guid.NewGuid():N}", null));
        }
    }

    /// <summary>SENTETIK: two open purchase orders and one draft (not approved) order of the test supplier account, in lira.</summary>
    /// <summary>SENTETIK orders: Open unless <paramref name="states"/> says otherwise (FNS-D253 facts move an order on).</summary>
    private sealed class SyntheticOrders(IReadOnlyDictionary<Guid, FinancePurchaseOrderStateV1>? states = null)
        : IFinancePurchaseOrderReadPortV1
    {
        public Task<FinancePurchaseOrderReadResultV1> ReadAsync(Guid companyId, Guid purchaseOrderId,
            CancellationToken cancellationToken) =>
            Task.FromResult(states is not null && states.TryGetValue(purchaseOrderId, out var missing)
                    && missing == (FinancePurchaseOrderStateV1)(-1)
                ? new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.NotFound, null)
                : states is not null && states.TryGetValue(purchaseOrderId, out var unreadable)
                    && unreadable == (FinancePurchaseOrderStateV1)0
                ? new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.Unavailable, null)
                : companyId == CompanyA && (purchaseOrderId == AdvanceOrder || purchaseOrderId == SecondOrder
                    || purchaseOrderId == DraftOrder)
                ? new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.Found, new FinancePurchaseOrderV1(companyId,
                    purchaseOrderId, "1", "SENTETIK-SAS-1", Party, Account, Lira,
                    states is not null && states.TryGetValue(purchaseOrderId, out var state) ? state
                    : purchaseOrderId == DraftOrder ? FinancePurchaseOrderStateV1.NotApproved : FinancePurchaseOrderStateV1.Open))
                : new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.NotFound, null));
    }
}
