using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The passive customer's refundable money over HTTP and real SQL (SENTETIK data only), measured by the opening lane's ONE
/// measure (<see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/>): the cash shipments hold is read through the
/// host-composed cash-use owner (<see cref="IFinanceCustomerCashUsePortV1"/>) — none composed or unanswered, every refund is
/// refused 503 at every step (draft, approval, record) and writes nothing; a known use is subtracted once — and an opening
/// customer advance (Mikro 340) counts with a new receipt exactly once, through the reading the sales risk port uses. Above
/// the refundable money by one kuruş the answer is the measure's own (409,
/// <see cref="FinanceCustomerRefundCashUseGuard.ExceedsCode"/>). The 503 carries the problem code
/// <see cref="FinanceCustomerRefundProblemCodesV1.CashUseUnavailable"/> and the issue field (a definite refusal); every other
/// Unavailable of the same command stays the platform's code-less 503.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_customer_advance_refund_is_refused_503_while_no_shipped_prepayment_source_is_wired_and_writes_nothing()
    {
        // (e) No cash-use owner is composed (the host's FinanceCustomerCashUseHostV1 removed): the measure is not Known.
        await using var run = await Run.StartAsync(services => PassiveRefundHost(services, shippedUse: null));
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;
        await RecordPassiveExcessReceiptAsync(maker, bank, "500.00", "unwired");

        // Past the receipt or within it, the refund waits for the measure: a temporary coded refusal, never a warning, never a
        // guess at the shipment use, nothing written.
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-unwired-refund-over",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.01"))))
        {
            await AssertCashUseUnavailableAsync(over);
        }

        using (var waiting = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-unwired-refund",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            await AssertCashUseUnavailableAsync(waiting);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p",
            ("@p", Party)));
    }

    [SqlServerFact]
    public async Task Passive_customer_advance_refund_waits_503_at_draft_approval_and_record_while_the_shipped_use_cannot_be_read()
    {
        // SENTETIK source whose answer the fact switches between known (0.00) and unreadable (null).
        var source = new SyntheticShippedUse { Amount = "0" };
        await using var run = await Run.StartAsync(services =>
        {
            PassiveRefundHost(services, shippedUse: null);
            UseCashUses(services, source);
        });
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;
        await RecordPassiveExcessReceiptAsync(maker, bank, "500.00", "unreadable");

        // Draft: unreadable → 503, nothing written; readable → saved.
        source.Amount = null;
        using (var draft = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-unreadable-draft",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            await AssertCashUseUnavailableAsync(draft);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));
        source.Amount = "0";
        Guid refundId;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-readable-draft",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            refundId = (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }

        // Approval: unreadable → 503, the draft stays a draft; readable → approved.
        source.Amount = null;
        using (var approval = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/approval",
                   "SENTETIK-unreadable-approval", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(refundId, "1"))))
        {
            await AssertCashUseUnavailableAsync(approval);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id = @p AND Status = 0", ("@p", refundId)));
        source.Amount = "0";
        await ApprovePaymentAsync(checker, refundId, "readable-approval", HttpStatusCode.OK);

        // Record: unreadable → 503, no money event; readable → recorded once.
        source.Amount = null;
        using (var record = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/record",
                   "SENTETIK-unreadable-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(refundId, "2", BankResultConfirmed: true))))
        {
            await AssertCashUseUnavailableAsync(record);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p",
            ("@p", refundId)));
        source.Amount = "0";
        using (var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/record",
                   "SENTETIK-readable-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(refundId, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p",
            ("@p", refundId)));
    }

    [SqlServerFact]
    public async Task Passive_customer_advance_refund_subtracts_a_known_shipped_prepayment_use_of_200_from_the_refundable_advance()
    {
        // SENTETIK cash-use owner: shipments hold 200.00 of the customer's cash for goods shipped and not invoiced.
        await using var run = await Run.StartAsync(services => PassiveRefundHost(services, shippedUse: "200.00"));
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;
        await RecordPassiveExcessReceiptAsync(maker, bank, "500.00", "shipped");

        // 500.00 credit less 200.00 shipped use: 300.01 is refused and writes nothing, 300.00 is refunded to the end.
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-shipped-refund-over",
                   Guid.NewGuid().ToString("N"), Refund(bank, "300.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(over)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));
        var refundId = await RecordPassiveRefundAsync(maker, checker, bank, "300.00", "shipped");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p",
            ("@p", refundId)));

        using (var more = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-shipped-refund-more",
                   Guid.NewGuid().ToString("N"), Refund(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, more.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(more)));
        }
    }

    [SqlServerFact]
    public async Task Passive_customer_opening_advance_5000_and_new_receipt_1000_are_refunded_6000_once_and_6000_01_is_refused()
    {
        await using var run = await Run.StartAsync(services => PassiveRefundHost(services, shippedUse: "0"));
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;

        // Mikro 340 at 31.12: the customer's opening advance of 5,000.00 (an open payable item), then a new 1,000.00 receipt.
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.OpeningCustomerAdvance, "5000.00");
        await RecordPassiveExcessReceiptAsync(maker, bank, "1000.00", "opening");

        // Each counted once (the risk port's own reading of the opening advance): 6,000.01 is refused, nothing written.
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-opening-refund-over",
                   Guid.NewGuid().ToString("N"), Refund(bank, "6000.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(over)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));

        // 6,000.00 is saved, approved and recorded; after it nothing is left to refund.
        var refundId = await RecordPassiveRefundAsync(maker, checker, bank, "6000.00", "opening");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p",
            ("@p", refundId)));
        using (var more = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-opening-refund-more",
                   Guid.NewGuid().ToString("N"), Refund(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, more.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(more)));
        }
    }

    [SqlServerFact]
    public async Task Passive_customer_advance_refund_record_with_treasury_balance_unavailable_stays_a_code_less_503()
    {
        // The shipped use is known (0.00); the SENTETIK treasury balance guard is switched to "cannot be read" at record.
        var balance = new SwitchableBankBalance();
        await using var run = await Run.StartAsync(services =>
        {
            PassiveRefundHost(services, shippedUse: "0");
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddSingleton<IFinanceTreasuryBalanceGuard>(balance);
        });
        var (maker, checker, bank) = await PassiveRefundClientsAsync(run);
        using var makerClient = maker;
        using var checkerClient = checker;
        await RecordPassiveExcessReceiptAsync(maker, bank, "500.00", "balance");

        Guid refundId;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-balance-draft",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            refundId = (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }
        await ApprovePaymentAsync(checker, refundId, "balance-approval", HttpStatusCode.OK);

        balance.Unavailable = true;
        using (var record = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/record",
                   "SENTETIK-balance-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(refundId, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, record.StatusCode);
            Assert.Equal("application/problem+json", record.Content.Headers.ContentType?.MediaType);
            var problem = await Json(record);
            Assert.Equal(503, problem.GetProperty("status").GetInt32());
            Assert.Equal("service_unavailable", problem.GetProperty("code").GetString());
            Assert.False(problem.TryGetProperty("field", out _));
            Assert.False(problem.TryGetProperty("issues", out _));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p",
            ("@p", refundId)));
    }

    /// <summary>
    /// The shipped-prepayment refusal over HTTP: a 503 problem carrying the code
    /// <see cref="FinanceCustomerRefundProblemCodesV1.CashUseUnavailable"/> and the issue field, never a command result.
    /// </summary>
    private static async Task AssertCashUseUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await Json(response);
        Assert.Equal(503, problem.GetProperty("status").GetInt32());
        Assert.Equal(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable, problem.GetProperty("code").GetString());
        Assert.Equal(FinancePassivePartyGate.RefundShippedPrepaymentUnavailableCode,
            FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);
        Assert.Equal("money.amount", problem.GetProperty("field").GetString());
        Assert.False(problem.TryGetProperty("outcome", out _));
        Assert.False(problem.TryGetProperty("issues", out _));
    }

    /// <summary>SENTETIK treasury balance: sufficient until <see cref="Unavailable"/> is set, then "cannot be read".</summary>
    private sealed class SwitchableBankBalance : IFinanceTreasuryBalanceGuard
    {
        public volatile bool Unavailable;

        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) => Answer();

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, DateOnly day, CancellationToken cancellationToken) => Answer();

        private Task<TreasuryBalanceAnswer> Answer() => Task.FromResult(Unavailable
            ? new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Unavailable, TreasuryBalanceAnswer.UnavailableCode)
            : new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null));
    }

    /// <summary>
    /// The passive party host of the refund facts. <paramref name="shippedUse"/> null removes the cash-use owner (none
    /// composed); an amount registers a SENTETIK owner whose shipments hold that amount (no invoice) for every account.
    /// </summary>
    private static void PassiveRefundHost(IServiceCollection services, string? shippedUse)
    {
        services.RemoveAll<IFinancePartyAccountPort>();
        services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
        services.RemoveAll<IFinanceRecordPeriodRule>();
        services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
        services.RemoveAll<IFinanceTreasuryBalanceGuard>();
        services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        services.RemoveAll<IFinanceCustomerCashUsePortV1>();
        if (shippedUse is not null) UseCashUses(services, new SyntheticShippedUse { Amount = shippedUse });
    }

    /// <summary>Replaces the host's cash-use owner with <paramref name="source"/> (one instance for the whole host).</summary>
    private static void UseCashUses(IServiceCollection services, SyntheticShippedUse source)
    {
        services.RemoveAll<IFinanceCustomerCashUsePortV1>();
        services.AddSingleton<IFinanceCustomerCashUsePortV1>(source);
    }

    private static async Task<(HttpClient Maker, HttpClient Checker, Guid Bank)> PassiveRefundClientsAsync(Run run)
    {
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        return (run.Client(Proposer, CompanyA), run.Client(Approver, CompanyA), bank);
    }

    /// <summary>Soru 9: a receipt from the passive customer is recorded; its excess stays the customer's credit.</summary>
    private static async Task RecordPassiveExcessReceiptAsync(HttpClient maker, Guid bank, string amount, string label)
    {
        var (id, version) = await SaveReceiptAsync(maker, bank, amount, $"excess-{label}");
        using var recorded = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{id:D}/record",
            $"SENTETIK-passive-excess-record-{label}", Guid.NewGuid().ToString("N"), new RecordRequest(id, version)));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(recorded)));
    }

    /// <summary>A customer advance refund saved, approved and recorded; each answer succeeds with no issue.</summary>
    private static async Task<Guid> RecordPassiveRefundAsync(HttpClient maker, HttpClient checker, Guid bank, string amount,
        string label)
    {
        Guid refundId;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, $"SENTETIK-refund-{label}",
                   Guid.NewGuid().ToString("N"), Refund(bank, amount))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var answer = await Json(saved);
            Assert.Empty(answer.GetProperty("issues").EnumerateArray());
            refundId = answer.GetProperty("resource").GetProperty("id").GetGuid();
        }
        await ApprovePaymentAsync(checker, refundId, $"refund-{label}", HttpStatusCode.OK);
        using var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/record",
            $"SENTETIK-refund-record-{label}", Guid.NewGuid().ToString("N"),
            new RecordManualBankPaymentRequest(refundId, "2", BankResultConfirmed: true)));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        Assert.Empty((await Json(recorded)).GetProperty("issues").EnumerateArray());
        return refundId;
    }

    /// <summary>
    /// SENTETIK cash-use owner (S10): shipments of every account hold <see cref="Amount"/> with no invoice attributed (goods
    /// shipped, not yet invoiced); null answers "cannot be read".
    /// </summary>
    private sealed class SyntheticShippedUse : IFinanceCustomerCashUsePortV1
    {
        public volatile string? Amount;

        public string LockResource(Guid companyId, Guid companyAccountId) => $"SENTETIK-cash-use:{companyId:N}:{companyAccountId:N}";

        public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Amount is { } held ? new FinanceCustomerCashUseV1(companyId, partyId, companyAccountId, currencyId, held, []) : null);
    }
}
