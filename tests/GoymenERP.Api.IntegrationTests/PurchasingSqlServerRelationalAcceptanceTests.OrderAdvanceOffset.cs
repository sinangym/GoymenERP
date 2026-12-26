using System.Globalization;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 end to end on real SQL Server (SENTETIK data): a real supplier advance is linked to the order Purchasing stored, the order's
/// real purchase invoice is finalized through Purchasing's workflow and the host's admission adapter, and Finance proposes and approves
/// the offset. Neither module's side is replaced; only the permission and party answers are synthetic.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Order_advance_of_200000_is_offset_against_the_orders_own_500000_invoice_and_leaves_300000_without_moving_money_again()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var lira = receipt.Match.CurrencyId;
        var advance = await RecordAdvancePaymentAsync(run, "200000.00", lira);

        // A draft order is refused with its own reason; the approved order takes the advance.
        var (draft, _) = await AdvanceOrderAsync(run, "SENTETIK-advance-draft", PurchaseOrderMoney.Of(lira, "TRY", InvoiceCostRateProfile, 1, 2, 4));
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.OrderNotApproved), await LinkAdvanceAsync(run, advance, draft));
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, advance, receipt.Match.OrderId));

        // Purchasing finalizes the order's 500,000.00 invoice; Finance proposes the whole advance in the admission's own save.
        var (item, proposal) = await InvoiceWithProposalAsync(run, receipt, advance, 500000m);
        Assert.Equal(500000m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", item));
        Assert.Equal(200000m, await AmountAsync(run, "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE Id=@i", proposal));

        // Who finalized the invoice made the proposal and cannot approve it; accounting can.
        Assert.Equal((CommandOutcome.Denied, FinanceSupplierAdvanceCodesV1.DeciderIsPreparer), await ApproveOffsetAsync(run, run.Actor, proposal));
        Assert.Equal((CommandOutcome.Succeeded, null), await ApproveOffsetAsync(run, "SENTETIK-muhasebe", proposal));
        Assert.Equal(300000m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", item));
        Assert.Equal(0m, await AmountAsync(run, "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId=@i", advance));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    [SqlServerFact]
    public async Task Order_advance_in_a_foreign_currency_is_proposed_but_its_offset_is_refused_while_that_policy_is_open()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m, foreign: true);
        var advance = await RecordAdvancePaymentAsync(run, "20.00", receipt.Match.CurrencyId);
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, advance, receipt.Match.OrderId));
        var (item, proposal) = await InvoiceWithProposalAsync(run, receipt, advance, 48m);

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ForeignCurrencyOpen),
            await ApproveOffsetAsync(run, "SENTETIK-muhasebe", proposal));

        Assert.Equal(48m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", item));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations"));
    }

    [SqlServerFact]
    public async Task Order_advance_is_not_proposed_against_the_invoice_of_another_order_of_the_same_supplier()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var billed = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var linked = await InvoiceCostRateOrderAsync(run, PurchaseOrderMoney.Of(billed.Match.CurrencyId, "TRY", InvoiceCostRateProfile, 1, 2), Day);
        var advance = await RecordAdvancePaymentAsync(run, "200000.00", billed.Match.CurrencyId);
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, advance, linked.Order));

        var invoice = await FinalizeIntoFinanceAsync(run, billed, 500000m);

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId=@i", ("@i", invoice)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.SupplierAdvanceOffsetProposals"));
    }

    /// <summary>
    /// FNS-D253 (Soru 33) with both owners real: the advance does not pay the supplier's older debt while its order can still be invoiced,
    /// and it is free once Purchasing answers that the order is fully invoiced.
    /// </summary>
    [SqlServerFact]
    public async Task Order_advance_never_pays_older_debt_until_purchasing_says_the_order_is_fully_invoiced()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var older = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var olderInvoice = await FinalizeIntoFinanceAsync(run, older, 50000m);
        var debt = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId=@i", ("@i", olderInvoice));
        var linked = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var advance = await RecordAdvancePaymentAsync(run, "200000.00", linked.Match.CurrencyId);
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, advance, linked.Match.OrderId));

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.InvoiceHasOtherOrders), await PayDebtAsync(run, "open", advance, debt));

        // Its own invoice is finalized and the proposed offset is refused: six of the ten are still to come, so nothing is free yet.
        var (_, proposal) = await InvoiceWithProposalAsync(run, linked, advance, 500000m);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.LinkedOffsetPending), await PayDebtAsync(run, "proposed", advance, debt));
        var refused = await AdvanceServiceAsync(run, "SENTETIK-muhasebe", (service, context) => service.RejectOffsetAsync(context,
            new CommandMetadata("e2e-reject"), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", null, "SENTETIK ret"), default));
        Assert.Equal(CommandOutcome.Succeeded, refused.Outcome);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.InvoiceHasOtherOrders), await PayDebtAsync(run, "remainder", advance, debt));
        Assert.Equal(50000m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", debt));

        await MutateAdvanceOrderAsync(run, linked.Match.OrderId, PurchasingCommands.OrderLineCloseV1, run.Actor,
            (order, now) => order.CloseLine(order.Version, linked.Match.OrderLineId, run.Actor, "SENTETIK kalan gelmeyecek", now), LineClosed);
        var answer = (await ReadAdvanceOrderAsync(run, CompanyA, linked.Match.OrderId)).Order!;
        Assert.Equal((FinancePurchaseOrderStateV1.FullyInvoiced, null), (answer.State, answer.UninvoicedAmountText));

        Assert.Equal((CommandOutcome.Succeeded, null), await PayDebtAsync(run, "invoiced", advance, debt));
        Assert.Equal(0m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", debt));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    /// <summary>
    /// FNS-D277 through the host's own translation, both owners real: one invoice of two orders, 48.00 each. An advance closes only its
    /// order's part, goods of the first order that went back lower that order alone, and the second order's advance is not touched by them.
    /// </summary>
    [SqlServerFact]
    public async Task Order_advances_of_a_shared_invoice_close_only_their_own_part_and_a_return_lowers_only_its_own_order()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var first = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var second = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var firstAdvance = await RecordAdvancePaymentAsync(run, "60.00", first.Match.CurrencyId);
        var secondAdvance = await RecordAdvancePaymentAsync(run, "20.00", first.Match.CurrencyId);
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, firstAdvance, first.Match.OrderId));
        Assert.Equal((CommandOutcome.Succeeded, null), await LinkAdvanceAsync(run, secondAdvance, second.Match.OrderId));

        var invoice = (await StoreReturnCostInvoiceAsync(run, first, 4m, 80m, finalize: false, extraAcceptance: second, vat: 16m, withholding: 0m)).Id;
        await FinalizeIntoFinanceAsync(run, invoice);
        var item = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId=@i", ("@i", invoice));
        async Task<Guid> ProposalAsync(Guid payment) => await run.ScalarAsync<Guid>(
            "SELECT Id FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId=@p AND OpenItemId=@i AND Status=1", ("@p", payment), ("@i", item));
        var firstProposal = await ProposalAsync(firstAdvance);
        var secondProposal = await ProposalAsync(secondAdvance);
        // 60 was paid for the first order; its part of the 96 is 48, so 48 is proposed and never the whole advance.
        Assert.Equal((48m, 20m), (await AmountAsync(run, "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE Id=@i", firstProposal),
            await AmountAsync(run, "SELECT ProposedAmountText FROM finance.SupplierAdvanceOffsetProposals WHERE Id=@i", secondProposal)));

        // Three of the first order's four go back (36): 12 of its part is left. The second order's part stays 48.
        _ = await StoreRecordedReturnAsync(run, first, 3m, 3m);
        async Task<(CommandOutcome, string?)> DecideAsync(string key, Guid proposal, string? amount)
        {
            var answer = await AdvanceServiceAsync(run, "SENTETIK-muhasebe", (service, context) => service.ApproveOffsetAsync(context,
                new CommandMetadata($"e2e-share-{key}"), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", amount, amount is null ? null : "SENTETIK iade"), default));
            return (answer.Outcome, answer.Code);
        }

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ExceedsOrderShare), await DecideAsync("over", firstProposal, "12.01"));
        Assert.Equal(96m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", item));
        Assert.Equal((CommandOutcome.Succeeded, null), await DecideAsync("fits", firstProposal, "12"));
        Assert.Equal((CommandOutcome.Succeeded, null), await DecideAsync("second", secondProposal, null));
        Assert.Equal(64m, await AmountAsync(run, "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@i", item));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    private const string AdvanceLinker = "SENTETIK-linker";

    private static async Task<decimal> AmountAsync(Run run, string sql, Guid id) =>
        decimal.Parse(await run.ScalarAsync<string>(sql, ("@i", id)), CultureInfo.InvariantCulture);

    private static async Task<(CommandOutcome, string?)> LinkAdvanceAsync(Run run, Guid payment, Guid order)
    {
        var answer = await AdvanceServiceAsync(run, AdvanceLinker, (service, context) => service.LinkAsync(context,
            new CommandMetadata($"e2e-link-{order:N}"), new LinkFinanceSupplierAdvanceV1(payment, order), default));
        return (answer.Outcome, answer.Code);
    }

    /// <summary>Finance's own hand allocation of the advance to a debt, asking the real order port.</summary>
    private static async Task<(CommandOutcome, string?)> PayDebtAsync(Run run, string key, Guid payment, Guid openItem)
    {
        var (company, collector) = BridgeCompany();
        await using var finance = BridgeFinance(run, company, collector);
        await using var purchasing = AdvanceContext(run, CompanyA, out var purchasingCompany);
        var service = new FinancePaymentAllocationService(finance, company, new ReturnCostUser("SENTETIK-muhasebe", CompanyA), new AdvancePermissions(),
            collector, new FinanceAuditEnvelope("synthetic.finance.allocations.write", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System,
            purchaseOrders: new PurchaseOrderFinanceReadPort(new PurchaseOrderAdvanceReadPort(purchasing, purchasingCompany)),
            orderShares: new PurchaseInvoiceOrderShareFinancePort(new PurchaseInvoiceOrderShareReadPort(purchasing, purchasingCompany)));
        var answer = await service.CreateAsync(new FinanceContext(CompanyA, "SENTETIK-muhasebe", $"debt-{Guid.NewGuid():N}", null),
            new CommandMetadata($"e2e-debt-{key}"), new(Guid.NewGuid(), payment, "3", openItem, "1", "50000.00", "SENTETIK eski borç"), default);
        return (answer.Outcome, answer.Issues.FirstOrDefault()?.Code);
    }

    private static async Task<(CommandOutcome, string?)> ApproveOffsetAsync(Run run, string actor, Guid proposal)
    {
        var answer = await AdvanceServiceAsync(run, actor, (service, context) => service.ApproveOffsetAsync(context,
            new CommandMetadata($"e2e-approve-{actor}"), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1", null, null), default));
        return (answer.Outcome, answer.Code);
    }

    private static async Task<(Guid OpenItem, Guid Proposal)> InvoiceWithProposalAsync(Run run, ReturnCostReceipt receipt, Guid advance, decimal net)
    {
        var invoice = await FinalizeIntoFinanceAsync(run, receipt, net);
        var item = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId=@i", ("@i", invoice));
        return (item, await run.ScalarAsync<Guid>("SELECT Id FROM finance.SupplierAdvanceOffsetProposals WHERE PaymentId=@p AND OpenItemId=@i AND Status=1",
            ("@p", advance), ("@i", item)));
    }

    /// <summary>The order's invoice finalized by Purchasing's workflow, with the host's own adapter and authority over Finance's real admission.</summary>
    private static async Task<Guid> FinalizeIntoFinanceAsync(Run run, ReturnCostReceipt receipt, decimal net)
    {
        var invoice = (await StoreReturnCostInvoiceAsync(run, receipt, 4m, net, finalize: false, vat: 0m, withholding: 0m)).Id;
        await FinalizeIntoFinanceAsync(run, invoice);
        return invoice;
    }

    private static async Task FinalizeIntoFinanceAsync(Run run, Guid invoice)
    {
        var (company, collector) = BridgeCompany();
        await using var finance = BridgeFinance(run, company, collector);
        await using var purchasing = AdvanceContext(run, CompanyA, out var purchasingCompany);
        var user = new ReturnCostUser(run.Actor, CompanyA);
        var authority = new PurchaseInvoiceFinanceAdmissionAuthority(Granted([]), company, user);
        var admission = new FinanceInvoiceOpenItemAdmissionService(finance, company, user, new BridgeParty(), authority, collector,
            new FinanceAuditEnvelope(PurchaseIncomingInvoicePermissionNamesV1.Finalize, authority.RoleCodes, "Web"), TimeProvider.System,
            SyntheticFinanceOpeningCutoffDate.Default,
            orderShares: new PurchaseInvoiceOrderShareFinancePort(new PurchaseInvoiceOrderShareReadPort(purchasing, purchasingCompany)));
        await using var scope = run.Store(CompanyA);
        var workflow = InvoiceWorkflowOver(run, scope,
            new PurchaseInvoiceFinanceAdmissionAdapter(admission, new PurchaseOrderAdvanceReadPort(purchasing, purchasingCompany)));
        var result = await workflow.FinalizeAsync(invoice, new("2"),
            new PurchasingCommandMetadata($"SENTETIK-advance-{invoice:N}", run.Correlation, null, AcceptanceTime));
        Assert.Equal((PurchaseIncomingInvoiceStatus.FinanceAccepted, "admitted"), (result.Invoice.Status, result.FinanceOutcome));
    }

    private static async Task<FinanceSupplierAdvanceCommandResultV1> AdvanceServiceAsync(Run run, string actor,
        Func<FinanceSupplierAdvanceServiceV1, FinanceContext, Task<FinanceSupplierAdvanceCommandResultV1>> call)
    {
        var (company, collector) = BridgeCompany();
        await using var finance = BridgeFinance(run, company, collector);
        await using var purchasing = AdvanceContext(run, CompanyA, out var purchasingCompany);
        var envelope = new FinanceAuditEnvelope("synthetic.finance.supplier-advances", ["SENTETIK-FINANCE"], "Web");
        var service = new FinanceSupplierAdvanceServiceV1(finance, company, new ReturnCostUser(actor, CompanyA), new AdvancePermissions(), collector,
            new FinanceSupplierAdvanceEnvelopes(envelope, envelope), TimeProvider.System,
            new PurchaseOrderFinanceReadPort(new PurchaseOrderAdvanceReadPort(purchasing, purchasingCompany)),
            orderShares: new PurchaseInvoiceOrderShareFinancePort(new PurchaseInvoiceOrderShareReadPort(purchasing, purchasingCompany)));
        return await call(service, new FinanceContext(CompanyA, actor, $"advance-{Guid.NewGuid():N}", null));
    }

    /// <summary>A recorded bank payment to the order's supplier with its one money event, as Finance stores it (SENTETIK).</summary>
    private static async Task<Guid> RecordAdvancePaymentAsync(Run run, string amount, Guid currency)
    {
        var (company, collector) = BridgeCompany();
        await using var finance = BridgeFinance(run, company, collector);
        Guid id = Guid.NewGuid(), treasury = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var profile = Guid.NewGuid().ToString("D");
        finance.ManualBankPayments.Add(new ManualBankPaymentRow
        {
            Id = id, CompanyId = CompanyA, Version = 3, PartyId = AcceptanceSupplier, CompanyAccountId = AcceptanceAccount, TreasuryAccountId = treasury,
            CurrencyId = currency, AmountText = amount, ProfileId = profile, ProfileVersion = "1", OccurredOn = today, ValueOn = today,
            Status = ManualBankPaymentStatuses.Recorded, PreparedBy = "SENTETIK-preparer", PreparedAtUtc = now, ApprovedBy = "SENTETIK-approver",
            ApprovedAtUtc = now, RecordedBy = "SENTETIK-recorder", RecordedAtUtc = now, BankResultConfirmed = true,
        });
        finance.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, PaymentId = id, PartyId = AcceptanceSupplier, CompanyAccountId = AcceptanceAccount,
            TreasuryAccountId = treasury, CurrencyId = currency, AmountText = amount, ProfileId = profile, ProfileVersion = "1",
            OccurredOn = today, ValueOn = today, RecordedAtUtc = now, RecordedBy = "SENTETIK-recorder", CorrelationId = "SENTETIK-advance",
        });
        await finance.SaveChangesAsync();
        return id;
    }

    /// <summary>SENTETIK owner answer; not a grant to anyone.</summary>
    private sealed class AdvancePermissions : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken) =>
            Task.FromResult(PermissionDecision.Allowed);
    }
}
