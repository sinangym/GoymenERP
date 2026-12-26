using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 / FNS-D270 and FNS-D253 on ONE account over HTTP and real SQL (SENTETIK data only): the party is a customer whose cash a
/// shipment partly used and a supplier that owes a refund. The customer refund and the supplier payment are measured apart: each
/// is refused one kuruş above its own limit with its own code, passes at its limit, and never uses the other's room.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D253_a_passive_accounts_customer_refund_and_supplier_payment_are_each_held_to_their_own_limit()
    {
        var parties = new SwitchableParties();
        await using var run = await Run.StartAsync(services =>
        {
            PassiveRefundHost(services, shippedUse: "200.00");
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<IFinancePartyAccountPort>(parties);
        });
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;

        // Customer side: 500.00 received, 200.00 held by a shipment: 300.00 may go back.
        // Supplier side: 400.00 of open invoice debt, and the supplier owes us 100.00 for returned goods.
        await RecordPassiveExcessReceiptAsync(maker, bank, "500.00", "two-sided");
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.OpeningPayableInvoice, "400.00");
        await SeedSupplierReturnCreditAsync(run, "100.00");

        // Passive: each side is refused at its own limit and nothing is written.
        using (var refund = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-two-sided-refund-over",
                   Guid.NewGuid().ToString("N"), Refund(bank, "300.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, refund.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(refund)));
        }
        using (var payment = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-two-sided-payment-over",
                   Guid.NewGuid().ToString("N"), Payment(bank, "400.01"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, payment.StatusCode);
            Assert.Equal(FinancePassivePartyGate.ExceedsCode, Issue(await Json(payment)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p", ("@p", Party)));

        // Active again, the same kuruş is a new advance to a supplier that owes a refund: refused at the approval, stays a draft.
        parties.IsActive = true;
        var over = await SaveAmountAsync("400.01", "active-over");
        using (var approval = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{over:D}/approval",
                   "SENTETIK-two-sided-active-approval", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(over, "1"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
            Assert.Equal(FinanceSupplierRefundDebtCodesV1.OrderRequired, Issue(await Json(approval)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id = @id AND Status = 0", ("@id", over)));

        // Passive: the whole refund goes and leaves the supplier's room as it was, then the whole debt is paid.
        parties.IsActive = false;
        var refunded = await RecordPassiveRefundAsync(maker, checker, bank, "300.00", "two-sided");
        var paid = await SaveAmountAsync("400.00", "passive-debt");
        await ApprovePaymentAsync(checker, paid, "two-sided-debt", HttpStatusCode.OK);
        using (var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paid:D}/record",
                   "SENTETIK-two-sided-debt-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(paid, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal((1, 1, 2), (await EventsAsync(refunded), await EventsAsync(paid), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p", ("@p", Party))));

        // Nothing is left on either side.
        using (var refund = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-two-sided-refund-more",
                   Guid.NewGuid().ToString("N"), Refund(bank, "0.01"))))
        {
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(refund)));
        }
        using (var payment = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-two-sided-payment-more",
                   Guid.NewGuid().ToString("N"), Payment(bank, "0.01"))))
        {
            Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, Issue(await Json(payment)));
        }

        Task<int> EventsAsync(Guid payment) =>
            run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @id", ("@id", payment));

        async Task<Guid> SaveAmountAsync(string amount, string label)
        {
            using var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, $"SENTETIK-two-sided-{label}",
                Guid.NewGuid().ToString("N"), Payment(bank, amount)));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }
    }

    /// <summary>What the supplier owes back for returned goods: an accepted supplier return credit that nothing used yet.</summary>
    private static Task<int> SeedSupplierReturnCreditAsync(Run run, string dueFromSupplier) => run.ScalarAsync<int>(
        "INSERT INTO finance.CustomerReturnCredits (Id, CompanyId, SourceKind, DocumentId, DocumentVersion, OriginalInvoiceId, "
        + "OriginalInvoiceVersion, PartyId, CompanyAccountId, CurrencyId, AmountText, AppliedAmountText, AdvanceAmountText, BusinessDate, "
        + "IdempotencyKeyHash, PayloadHash, ActorId, ResultJson, CorrelationId, AcceptedAtUtc) VALUES (NEWID(), @c, @kind, NEWID(), '1', "
        + "NEWID(), '1', @p, @a, @cur, @amount, '0.00', @amount, '2026-09-02', REPLICATE('a', 64), REPLICATE('b', 64), N'SENTETIK', "
        + "N'{}', N'SENTETIK', SYSDATETIMEOFFSET()); SELECT 1;",
        ("@c", CompanyA), ("@kind", FinanceCustomerReturnCreditRules.SupplierSourceKind), ("@p", Party), ("@a", PartyAccount),
        ("@cur", Lira), ("@amount", dueFromSupplier));

    /// <summary>SENTETIK: the test party's account of company A, passive until the fact makes it active.</summary>
    private sealed class SwitchableParties : IFinancePartyAccountPort
    {
        public volatile bool IsActive;

        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, CompanyA, IsActive, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }
}
