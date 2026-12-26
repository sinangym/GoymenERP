using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D253 / FNS-D289 over real SQL (SENTETIK data only): while a supplier owes a refund, a payment above its open invoice
/// debt (500,000.00 here) is a new advance and goes only with a link to an open order; paying the debt itself is never stopped.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D253_a_supplier_that_owes_a_refund_is_paid_its_open_debt_and_one_kurus_more_needs_an_open_order()
    {
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "500000.00");
        await run.SeedReturnCreditAsync(invoice.InvoiceId, "10000.00");
        foreach (var (amount, outcome) in new[] { ("200000.00", CommandOutcome.Succeeded), ("500000.00", CommandOutcome.Succeeded),
                     ("500000.01", CommandOutcome.ValidationFailed) })
        {
            var draft = await run.SeedPaymentAsync(amount, ManualBankPaymentStatuses.Draft);
            var result = await run.ApprovePaymentAsync(draft);
            Assert.Equal((outcome, outcome == CommandOutcome.Succeeded ? null : FinanceSupplierRefundDebtCodesV1.OrderRequired),
                (result.Outcome, result.Issues.FirstOrDefault()?.Code));
            if (outcome != CommandOutcome.Succeeded) continue;
            // What the approver saw stays in the approval's audit, and the payment goes back to a draft, which uses no debt.
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND "
                + "ApprovalContextJson LIKE N'%\"total\":\"10000.00\"%'", ("@id", draft.ToString("D"))));
            await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET Status = 0, "
                + "ApprovedBy = NULL, ApprovedAtUtc = NULL WHERE Id = @id; SELECT 1", ("@id", draft));
        }

        // The same payment linked to an open order passes; once that order is closed it is again an advance without one.
        var linked = await run.SeedPaymentAsync("500000.01", ManualBankPaymentStatuses.Draft);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdvanceAsync("SENTETIK-linker", (service, context) => service.LinkAsync(context,
            new CommandMetadata("d253-debt-link"), new LinkFinanceSupplierAdvanceV1(linked, AdvanceOrder), CancellationToken.None))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApprovePaymentAsync(linked)).Outcome);
        run.OrderStates[AdvanceOrder] = FinancePurchaseOrderStateV1.Closed;
        Assert.Contains((await run.RecordSeededAsync(linked)).Issues, x => x.Code == FinanceSupplierRefundDebtCodesV1.OrderRequired);
        run.OrderStates[AdvanceOrder] = (FinancePurchaseOrderStateV1)0;
        Assert.Equal(CommandOutcome.Unavailable, (await run.RecordSeededAsync(linked)).Outcome);
        run.OrderStates[AdvanceOrder] = FinancePurchaseOrderStateV1.Open;
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordSeededAsync(linked)).Outcome);
    }

    [SqlServerFact]
    public async Task FNS_D253_two_payments_of_300000_recorded_at_once_never_pass_the_500000_debt_of_a_supplier_that_owes_a_refund()
    {
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "500000.00");
        await run.SeedReturnCreditAsync(invoice.InvoiceId, "10000.00");
        var first = await run.SeedPaymentAsync("300000.00", ManualBankPaymentStatuses.Approved);
        var second = await run.SeedPaymentAsync("300000.00", ManualBankPaymentStatuses.Approved);
        var answers = await Task.WhenAll(run.RecordSeededAsync(first), run.RecordSeededAsync(second));
        Assert.Equal(1, answers.Count(x => x.Outcome == CommandOutcome.Succeeded));
        Assert.Contains(answers, x => x.Issues.Any(issue => issue.Code == FinanceSupplierRefundDebtCodesV1.OrderRequired));
        Assert.Equal(300000.00m, await run.ScalarAsync<decimal>(
            "SELECT SUM(CAST(AmountText AS decimal(19,2))) FROM finance.OutgoingMoneyEvents"));
        // The approval counts the approved one too: a third 300,000.00 is refused while nothing else changed.
        var third = await run.SeedPaymentAsync("300000.00", ManualBankPaymentStatuses.Draft);
        Assert.Equal(CommandOutcome.ValidationFailed, (await run.ApprovePaymentAsync(third)).Outcome);
    }

    [SqlServerFact]
    public async Task FNS_D253_the_debt_is_gross_returns_and_cancelled_orders_once_and_open_or_closed_order_advances_are_only_shown()
    {
        // 10,000.00 return + 5,000.00 of a cancelled order = 15,000.00; the other order's 7,000.00 is information, open or closed.
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "500000.00");
        await run.SeedReturnCreditAsync(invoice.InvoiceId, "10000.00");
        await OrderAdvanceAsync(run, "5000.00", AdvanceOrder, "d289-a");
        await OrderAdvanceAsync(run, "7000.00", SecondOrder, "d289-b");
        run.OrderStates[AdvanceOrder] = FinancePurchaseOrderStateV1.Cancelled;
        var waiting = await run.SeedPaymentAsync("1000.00", ManualBankPaymentStatuses.Draft);
        var line = Assert.Single((await run.PaymentDetailAsync(waiting)).SupplierRefundDebt!.Currencies);
        Assert.Equal(new FinanceSupplierRefundDebtLineV1(Lira, "15000.00", "10000.00", "5000.00", "7000.00", "0"), line);
        run.OrderStates[SecondOrder] = FinancePurchaseOrderStateV1.Closed;
        line = Assert.Single((await run.PaymentDetailAsync(waiting)).SupplierRefundDebt!.Currencies);
        Assert.Equal(("15000.00", "0", "7000.00"), (line.Total, line.OpenOrderAdvance, line.ClosedOrderAdvance));
        // An order that cannot be read: no figure at all, and a payment above the debt waits (503), one inside it does not.
        run.OrderStates[SecondOrder] = (FinancePurchaseOrderStateV1)0;
        Assert.Equal((false, 0), ((await run.PaymentDetailAsync(waiting)).SupplierRefundDebt!.Readable,
            (await run.PaymentDetailAsync(waiting)).SupplierRefundDebt!.Currencies.Count));
        Assert.Equal(CommandOutcome.Unavailable,
            (await run.ApprovePaymentAsync(await run.SeedPaymentAsync("600000.00", ManualBankPaymentStatuses.Draft))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApprovePaymentAsync(waiting)).Outcome);
    }

    [SqlServerFact]
    public async Task FNS_D253_a_supplier_that_owes_nothing_back_is_paid_an_advance_without_an_order_as_before()
    {
        await using var run = await Run.StartAsync();
        await OrderAdvanceAsync(run, "7000.00", SecondOrder, "d289-none");
        var payment = await run.SeedPaymentAsync("900000.00", ManualBankPaymentStatuses.Draft);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApprovePaymentAsync(payment)).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.RecordSeededAsync(payment)).Outcome);
    }

    private sealed partial class Run
    {
        private readonly Guid debtProfile = Guid.NewGuid();

        public async Task SeedReturnCreditAsync(Guid invoice, string dueFromSupplier) => await ScalarAsync<int>(
            "INSERT INTO finance.CustomerReturnCredits (Id, CompanyId, SourceKind, DocumentId, DocumentVersion, OriginalInvoiceId, "
            + "OriginalInvoiceVersion, PartyId, CompanyAccountId, CurrencyId, AmountText, AppliedAmountText, AdvanceAmountText, BusinessDate, "
            + "IdempotencyKeyHash, PayloadHash, ActorId, ResultJson, CorrelationId, AcceptedAtUtc) VALUES (NEWID(), @c, "
            + "'official.supplier-return-invoice.v1', NEWID(), '1', @i, '1', @p, @a, @cur, @amount, '0.00', @amount, '2026-12-01', "
            + "REPLICATE('a', 64), REPLICATE('b', 64), N'SENTETIK', N'{}', N'SENTETIK', SYSDATETIMEOFFSET()); SELECT 1;",
            ("@c", CompanyA), ("@i", invoice), ("@p", Party), ("@a", Account), ("@cur", Lira), ("@amount", dueFromSupplier));

        /// <summary>A prepared (or approved) bank payment to the test supplier from an approved bank account.</summary>
        public async Task<Guid> SeedPaymentAsync(string amount, int status)
        {
            var id = Guid.NewGuid();
            var approved = status == ManualBankPaymentStatuses.Approved;
            await ScalarAsync<int>(
                "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, MoneyMovementEligible, Iban, Status, Version, "
                + "ProposedBy, ProposedAtUtc, ApprovedBy, ApprovedAtUtc, UpdatedAtUtc) SELECT @c, @c, @cur, N'SENTETIK banka', 1, "
                + "N'TR330006100519786457841326', 2, 2, N'SENTETIK-p', SYSDATETIMEOFFSET(), N'SENTETIK-a', SYSDATETIMEOFFSET(), "
                + "SYSDATETIMEOFFSET() WHERE NOT EXISTS (SELECT 1 FROM finance.BankAccounts WHERE Id = @c); "
                + "INSERT INTO finance.ManualBankPayments (Id, CompanyId, Version, PartyId, CompanyAccountId, TreasuryAccountId, CurrencyId, "
                + "AmountText, ProfileId, ProfileVersion, OccurredOn, Status, PreparedBy, PreparedAtUtc, ApprovedBy, ApprovedAtUtc, "
                + "BankResultConfirmed, Purpose, TreasuryKind) VALUES (@id, @c, 1, @p, @a, @c, @cur, @amount, @profile, '1', @day, @status, "
                + "N'SENTETIK-preparer', SYSDATETIMEOFFSET(), " + (approved ? "N'SENTETIK-approver', SYSDATETIMEOFFSET()" : "NULL, NULL")
                + ", 0, @purpose, @kind); SELECT 1;",
                ("@id", id), ("@c", CompanyA), ("@p", Party), ("@a", Account), ("@cur", Lira), ("@amount", amount), ("@status", status),
                ("@profile", debtProfile.ToString("D")), ("@day", DateTime.UtcNow.Date.AddDays(-1)),
                ("@purpose", (int)ManualBankPaymentPurpose.SupplierPayment), ("@kind", TreasuryKinds.Bank));
            return id;
        }

        /// <summary>The core approval; its production transaction (the guard) is only what the return cap's lock needs, so no cap here.</summary>
        public Task<ManualBankPaymentCommandResult> ApprovePaymentAsync(Guid payment) => PaymentAsync("SENTETIK-approver", null,
            debtProfile, (service, context) => service.ApproveAsync(context, new CommandMetadata($"debt-approve-{Guid.NewGuid():N}"),
                new ApproveManualBankPaymentRequest(payment, "1"), CancellationToken.None));

        public async Task<ManualBankPaymentCommandResult> RecordSeededAsync(Guid payment)
        {
            var version = await ScalarAsync<long>("SELECT Version FROM finance.ManualBankPayments WHERE Id = @id", ("@id", payment));
            return await PaymentAsync("SENTETIK-approver", NoReturns, debtProfile, (service, context) => service.RecordAsync(context,
                new CommandMetadata($"debt-record-{Guid.NewGuid():N}"), new RecordManualBankPaymentRequest(payment,
                    version.ToString(System.Globalization.CultureInfo.InvariantCulture), BankResultConfirmed: true), CancellationToken.None));
        }

        public async Task<ManualBankPaymentView> PaymentDetailAsync(Guid payment)
        {
            ReadResult<ManualBankPaymentView>? read = null;
            await PaymentAsync("SENTETIK-approver", NoReturns, debtProfile, async (service, context) =>
            {
                read = await service.DetailAuthorizedAsync(context, payment, CancellationToken.None);
                return null!;
            });
            Assert.Equal(ReadOutcome.Found, read!.Outcome);
            return read.Resource!;
        }

        private static CardPendingReturns NoReturns { get; } = new(Guid.Empty, "0");
    }
}
