using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 bind on a REAL SQL Server with the REAL host: a PASSIVE customer's advance refund
/// (<see cref="FinancePassivePartyGate.Direction.OutgoingRefund"/>) is measured by the opening lane's ONE measure
/// (<see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/>) through the host-composed cash-use owner
/// (<see cref="FinanceCustomerCashUseHostV1"/> over Sales' persisted cash-use ledger) — Finance keeps no second formula. The
/// gate runs as the manual payment record runs it for a passive account: in one Finance transaction, the passive party lock,
/// the payment's own lock, then the customer-account lock, then the gate; on success the recorded refund and its outgoing
/// money event in the same transaction. SYNTHETIC: the customer (Cash working terms), the Settings weighing cap, the receipts,
/// the shipments. Amounts are TL, VAT included.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    /// <summary>(a) + (b): 10 000 received, nothing shipped: 10 000,01 is refused (409) and writes nothing, exactly 10 000 passes, 0,01 more is refused.</summary>
    [SqlServerFact]
    public async Task Passive_customer_refund_of_exactly_the_refundable_money_passes_and_one_kurus_more_is_refused_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "5000", "passive-exact");
        await CashReceipt(run, order, "10000.00");

        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
            Refusal(await PassiveRefundAsync(run, order, "10000.01")));
        Assert.Equal((0, 0m), (await PassiveRefundRowsAsync(run, account), await RefundedAsync(run, account)));
        Assert.Null(await PassiveRefundAsync(run, order, "10000.00"));
        Assert.Equal((1, 10000m), (await PassiveRefundRowsAsync(run, account), await RefundedAsync(run, account)));
        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
            Refusal(await PassiveRefundAsync(run, order, "0.01")));
        Assert.Equal(10000m, await RefundedAsync(run, account));
    }

    /// <summary>(c): 10 000 received; a 6 000 shipment not yet invoiced holds its cash: only 4 000 is refundable to the kuruş.</summary>
    [SqlServerFact]
    public async Task Passive_customer_refund_is_lowered_by_the_cash_a_shipment_used_before_its_invoice_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "5000", "passive-shipped");
        await CashReceipt(run, order, "10000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "1"))).Result);
        Assert.Equal(6000m, await UsedAsync(run, account));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyAccountId = @a",
            ("@a", account)));

        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
            Refusal(await PassiveRefundAsync(run, order, "4000.01")));
        Assert.Equal(0m, await RefundedAsync(run, account));
        Assert.Null(await PassiveRefundAsync(run, order, "4000.00"));
        Assert.Equal(4000m, await RefundedAsync(run, account));
        Assert.NotNull(await PassiveRefundAsync(run, order, "0.01"));
    }

    /// <summary>
    /// (d): 40 000 received; a vehicle planned 1 000 kg (30 000) is weighed 1 100 kg: the 100 kg weighing difference (3 000,
    /// under the 10 000 cap) is used cash too, so 7 000 — not 10 000 — is refundable to the kuruş.
    /// </summary>
    [SqlServerFact]
    public async Task Passive_customer_refund_is_lowered_by_a_weighing_difference_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "2000", "25", "passive-weighed");
        await CashReceipt(run, order, "40000.00");
        var weighed = (await CashStageAsync(run, Vehicle(order, "1000", loaded: "1100"))).Result;
        Assert.Contains(weighed, new[] { SalesShipmentPaymentResultV1.Covered, SalesShipmentPaymentResultV1.CoveredWithWeighingDebt });
        Assert.Equal(33000m, await UsedAsync(run, account));

        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
            Refusal(await PassiveRefundAsync(run, order, "7000.01")));
        Assert.Null(await PassiveRefundAsync(run, order, "7000.00"));
        Assert.Equal(7000m, await RefundedAsync(run, account));
    }

    /// <summary>
    /// (e): no cash-use owner composed: the measure is not Known, so every passive refund — within the receipt or past it — is
    /// refused 503 with the coded issue (finance_customer_refund_cash_use_unavailable) and nothing is written.
    /// </summary>
    [SqlServerFact]
    public async Task Passive_customer_refund_without_a_cash_use_owner_is_refused_503_coded_and_writes_nothing_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "5000", "passive-no-owner");
        await CashReceipt(run, order, "10000.00");

        foreach (var amount in new[] { "1.00", "10000.00", "10000.01" })
        {
            var refusal = Refusal(await PassiveRefundAsync(run, order, amount, withoutCashUseOwner: true));
            Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundProblemCodesV1.CashUseUnavailable), refusal);
            Assert.Equal(FinancePassivePartyGate.RefundShippedPrepaymentUnavailableCode, refusal.Code);
        }

        Assert.Equal((0, 0m), (await PassiveRefundRowsAsync(run, account), await RefundedAsync(run, account)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p",
            ("@p", party)));
    }

    private static (CommandOutcome Outcome, string Code) Refusal((CommandOutcome Outcome, ValidationIssue Issue)? refusal)
    {
        Assert.NotNull(refusal);
        Assert.Equal("money.amount", refusal.Value.Issue.Field);
        return (refusal.Value.Outcome, refusal.Value.Issue.Code);
    }

    private static Task<int> PassiveRefundRowsAsync(Run run, Guid account) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE CompanyAccountId = @a", ("@a", account));

    /// <summary>
    /// A passive customer's advance refund as the manual payment record runs it (ManualBankPaymentService.PassivePartyAsync):
    /// one transaction; the passive party lock (LockPaymentAccountFirstAsync), the payment's own lock, the customer-account lock
    /// (the host owner's LockResource), then the passive gate measuring with the same owner and business day; on success the
    /// recorded refund and its outgoing money event, committed. Refused: nothing written, rolled back.
    /// </summary>
    private static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> PassiveRefundAsync(Run run, SalesOrderDraft order,
        string amount, bool withoutCashUseOwner = false)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        IFinanceCustomerCashUsePortV1? port = null;
        if (!withoutCashUseOwner)
        {
            port = scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>();
            Assert.IsType<FinanceCustomerCashUseHostV1>(port);
        }

        await using var db = CashFinance(run);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        var company = new CompanyContext(); company.Set(CompanyA);
        var (partyId, accountId) = (order.Header.PartyId, order.Header.CompanyAccountId);
        var paymentId = Guid.NewGuid();
        const int refund = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;
        Assert.True(await FinancePassivePartyGate.LockAccountAsync(db, CompanyA, accountId, CashCurrency, CancellationToken.None));
        Assert.True(await FinanceCustomerRefundCashUseGuard.LockPaymentAsync(db, CompanyA, paymentId, CancellationToken.None));
        Assert.True(await FinanceCustomerRefundCashUseGuard.LockAsync(db, port, CompanyA, accountId, refund, CancellationToken.None));
        var refusal = await FinancePassivePartyGate.RefusalAsync(db, CompanyA, partyId, accountId, CashCurrency, amount,
            FinancePassivePartyGate.Direction.OutgoingRefund, "money.amount", paymentId, CancellationToken.None,
            new FinancePassivePartyGate.RefundMeasure(company, port,
                GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow)));
        if (refusal is not null)
        {
            await transaction.RollbackAsync();
            return refusal;
        }

        var now = DateTimeOffset.UtcNow; var treasury = Guid.NewGuid();
        db.ManualBankPayments.Add(new ManualBankPaymentRow
        {
            Id = paymentId, CompanyId = CompanyA, Version = 3, PartyId = partyId, CompanyAccountId = accountId,
            TreasuryAccountId = treasury, CurrencyId = CashCurrency, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1",
            OccurredOn = Day, Status = ManualBankPaymentStatuses.Recorded, PreparedBy = "SENTETIK-maker", PreparedAtUtc = now,
            ApprovedBy = "SENTETIK-checker", ApprovedAtUtc = now, RecordedBy = "SENTETIK-checker", RecordedAtUtc = now,
            BankResultConfirmed = true, Purpose = refund,
        });
        db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, PaymentId = paymentId, PartyId = partyId, CompanyAccountId = accountId,
            TreasuryAccountId = treasury, CurrencyId = CashCurrency, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1",
            OccurredOn = Day, RecordedAtUtc = now, RecordedBy = "SENTETIK-checker", CorrelationId = "SENTETIK-passive-refund",
            Purpose = refund,
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return null;
    }
}
