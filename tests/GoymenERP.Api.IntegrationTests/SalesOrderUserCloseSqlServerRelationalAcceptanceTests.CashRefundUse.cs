using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 / S41 on a REAL SQL Server with the REAL host: the customer refund check
/// (<see cref="FinanceCustomerRefundCashUseGuard"/>, as the manual payment record runs it: inside its Finance transaction, the
/// customer-account lock first, then the REAL host adapter over Sales' persisted cash-use ledger and Finance's REAL cash cover)
/// followed by the refund's outgoing money event in the same transaction; and the REAL Sales payment gate participant. SYNTHETIC:
/// the working terms (Cash), the Settings cap, the receipts, the invoice's open item, the finalized return credit rows and the
/// offset, each written as its owner writes it. Amounts are TL, VAT included.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// (a) 10 000 received, a shipment uses 6 000: a 5 000 refund is refused (409, typed code; only 4 000 refundable) and writes
    /// nothing; 4 000 passes. (b) The 6 000 invoice is issued; nothing is refundable; a finalized 2 000 return frees 2 000: a
    /// 2 000 refund passes, 0,01 more is refused.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_refund_never_gives_back_cash_a_shipment_used_and_a_finalized_return_frees_its_part_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "5000", "refund-a");
        await CashReceipt(run, order, "10000.00");
        var vehicle = Vehicle(order, "1");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, vehicle)).Result);
        Assert.Equal(6000m, await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses WHERE CompanyAccountId = @a",
            ("@a", account)));

        var five = await RefundAsync(run, order, "5000.00");
        Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode), (five!.Value.Outcome, five.Value.Issue.Code));
        Assert.Equal(0m, await RefundedAsync(run, account));
        Assert.Null(await RefundAsync(run, order, "4000.00"));
        Assert.Equal(4000m, await RefundedAsync(run, account));

        var invoice = await CashInvoice(run, order, order.Lines[0].Id, vehicle.ShipmentId, "refund-a-inv");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var item = await CashOpenItem(run, order, "6000", today.AddDays(30), invoice);
        Assert.NotNull(await RefundAsync(run, order, "0.01"));

        await CashReturnCreditAsync(run, order, invoice, "2000", (item, "2000"));
        Assert.Null(await RefundAsync(run, order, "2000.00"));
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await RefundAsync(run, order, "0.01"))!.Value.Issue.Code);
        Assert.Equal(6000m, await RefundedAsync(run, account));
    }

    /// <summary>
    /// (c) 4 000 free, a 4 000 vehicle and a 4 000 refund on the same customer. Deterministic both ways: the one holding the
    /// customer-account lock commits first and the other, provably waiting on that lock meanwhile, is refused / held. Then both
    /// at once: exactly one of them uses the money; the sums stay consistent.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_refund_and_shipment_racing_on_the_same_free_money_use_it_exactly_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        // Shipment first: it holds the lock; the refund waits, then sees the use and is refused.
        var (party1, account1) = await CashCustomer(run);
        var order1 = await CashOrder(run, party1, account1, "1", "3333.33", "race-ship-first");
        await CashReceipt(run, order1, "4000.00");
        await using (var shipment = await OpenCashStageAsync(run, Vehicle(order1, "1")))
        {
            Assert.Equal(SalesShipmentPaymentResultV1.Covered, shipment.Answer.Result);
            var refund = RefundAsync(run, order1, "4000.00");
            await WaitBlockedByAsync(run, shipment.SessionId, refund);
            await shipment.CommitAsync();
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await refund)!.Value.Issue.Code);
        }

        Assert.Equal((4000m, 0m), (await UsedAsync(run, account1), await RefundedAsync(run, account1)));

        // Refund first: it holds the lock; the shipment waits, then sees the money gone and holds.
        var (party2, account2) = await CashCustomer(run);
        var order2 = await CashOrder(run, party2, account2, "1", "3333.33", "race-refund-first");
        await CashReceipt(run, order2, "4000.00");
        await using (var refund = await OpenRefundAsync(run, order2, "4000.00"))
        {
            Assert.Null(refund.Refusal);
            var shipment = CashStageAsync(run, Vehicle(order2, "1"));
            await WaitBlockedByAsync(run, refund.SessionId, shipment);
            await refund.CommitAsync();
            Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
                ((await shipment).Result, (await shipment).HoldReason));
        }

        Assert.Equal((0m, 4000m), (await UsedAsync(run, account2), await RefundedAsync(run, account2)));

        // Both at once: exactly one wins.
        var (party3, account3) = await CashCustomer(run);
        var order3 = await CashOrder(run, party3, account3, "1", "3333.33", "race-both");
        await CashReceipt(run, order3, "4000.00");
        var refundTask = RefundAsync(run, order3, "4000.00");
        var shipTask = CashStageAsync(run, Vehicle(order3, "1"));
        await Task.WhenAll(refundTask, shipTask);
        var refunded = (await refundTask) is null;
        var shipped = (await shipTask).Result == SalesShipmentPaymentResultV1.Covered;
        Assert.True(refunded ^ shipped, $"refunded={refunded} shipped={shipped}");
        Assert.Equal(4000m, await UsedAsync(run, account3) + await RefundedAsync(run, account3));
    }

    /// <summary>
    /// (d) S41: 10 000 received; a 6 000 shipment, its 6 000 invoice paid by allocating 6 000 of the receipt (use closed); a
    /// FINALIZED 3 000 return found nothing open, so it is a 3 000 advance; a 1 000 invoice offset against a 1 000 supplier
    /// payable (mahsup). The return counts once: collected 4 000 + 3 000 = 7 000 in the cash cover AND in the limit's balance
    /// deductions, never as a returned amount too. A 6 000 shipment is covered; then 1 000 is refundable, 0,01 more is refused,
    /// and the limit's balance deductions go on showing 7 000 with the 1 000 refund on the debt side (SAT-D492).
    /// </summary>
    [SqlServerFact]
    public async Task Cash_return_credit_counts_once_in_the_limit_and_the_cash_cover_with_refund_offset_and_shipment_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "2", "5000", "s41");
        var receipt = await CashReceipt(run, order, "10000.00");
        var first = Vehicle(order, "1");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, first)).Result);
        var invoice = await CashInvoice(run, order, order.Lines[0].Id, first.ShipmentId, "s41-inv");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var item = await CashOpenItem(run, order, "6000", today.AddDays(30), invoice);
        await CashAllocate(run, receipt, "10000.00", (item, "6000"));
        await CashReturnCreditAsync(run, order, invoice, "3000");

        // Mahsup: a 1 000 receivable netted with a 1 000 supplier payable — both go to zero, no money moves.
        var offsetReceivable = await CashOpenItem(run, order, "1000", today.AddDays(30));
        var offsetPayable = await CashOpenItem(run, order, "1000", today.AddDays(30), payable: true);
        foreach (var offset in new[] { offsetReceivable, offsetPayable })
        {
            await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = '0', Status = @closed, Version = Version + 1 "
                + "WHERE Id = @id; SELECT 1", ("@id", offset), ("@closed", FinanceOpenItemStatuses.Closed));
        }

        Assert.Equal(("7000", "0"), await CoverAsync(run, order, invoice, "6000"));
        Assert.Equal((7000m, 0m), await LimitAsync(run, order));

        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "1"))).Result);
        Assert.Equal(12000m, await UsedAsync(run, account));
        Assert.NotNull(await RefundAsync(run, order, "1000.01"));
        Assert.Null(await RefundAsync(run, order, "1000.00"));
        Assert.Equal(1000m, await RefundedAsync(run, account));
        Assert.Equal(("6000", "0"), await CoverAsync(run, order, invoice, "6000"));
        Assert.Equal((7000m, 1000m), await LimitAsync(run, order));
        Assert.NotNull(await RefundAsync(run, order, "0.01"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "1")));
    }

    /// <summary>
    /// FNS-D270: 4 000 refundable (10 000 received, a 6 000 shipment) and two 3 000 refund requests at
    /// once. A request reserves its amount from its draft save, measured as the draft save runs it (one transaction, the
    /// customer-account lock first, then the one measure with the other requests deducted). Deterministic: the first holds the
    /// lock uncommitted, the second provably waits on it, then is refused (409). Exactly one request is reserved.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_refund_two_requests_reserved_in_parallel_over_the_refundable_amount_only_one_passes_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "5000", "refund-two-requests");
        await CashReceipt(run, order, "10000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "1"))).Result);

        await using (var holder = await OpenReservationAsync(run, order, "3000.00"))
        {
            Assert.Null(holder.Refusal);
            var waiting = ReserveAsync(run, order, "3000.00");
            await WaitBlockedByAsync(run, holder.SessionId, waiting);
            await holder.CommitAsync();
            Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
                ((await waiting)!.Value.Outcome, (await waiting)!.Value.Issue.Code));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE CompanyAccountId = @a",
            ("@a", account)));
        // The 1 000 left is reservable to the kuruş: 1 000.01 refused, 1 000.00 passes.
        Assert.NotNull(await ReserveAsync(run, order, "1000.01"));
        Assert.Null(await ReserveAsync(run, order, "1000.00"));
    }

    /// <summary>proje (23 Aralık): the production host composes the refund's cash-use owner (fail-closed without it).</summary>
    [SqlServerFact]
    public async Task Cash_refund_cash_use_port_is_composed_by_the_production_host_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        Assert.IsType<FinanceCustomerCashUseHostV1>(scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>());
        Assert.IsType<SalesShipmentCashUseRead>(scope.ServiceProvider.GetRequiredService<ISalesShipmentCashUseReadV1>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IManualBankPaymentService>());
    }

    private static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> ReserveAsync(Run run, SalesOrderDraft order, string amount)
    {
        await using var reservation = await OpenReservationAsync(run, order, amount);
        await reservation.CommitAsync();
        return reservation.Refusal;
    }

    /// <summary>
    /// A refund request's draft save as the manual payment command runs it (FNS-D270): serializable; the customer-account lock
    /// first; the one measure (no own reservation yet); on success the Draft row (the reservation) in the same transaction.
    /// </summary>
    private static async Task<OpenRefund> OpenReservationAsync(Run run, SalesOrderDraft order, string amount)
    {
        var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>();
        var db = CashFinance(run);
        var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var company = new CompanyContext(); company.Set(CompanyA);
        const int refund = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;
        Assert.True(await FinanceCustomerRefundCashUseGuard.LockAsync(db, port, CompanyA, order.Header.CompanyAccountId, refund,
            CancellationToken.None));
        var refusal = await FinanceCustomerRefundCashUseGuard.RefusalAsync(db, company, port, CompanyA, order.Header.PartyId,
            order.Header.CompanyAccountId, CashCurrency, refund, amount,
            GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow), CancellationToken.None);
        if (refusal is null)
        {
            db.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, Version = 1, PartyId = order.Header.PartyId,
                CompanyAccountId = order.Header.CompanyAccountId, TreasuryAccountId = Guid.NewGuid(), CurrencyId = CashCurrency,
                AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day, Status = ManualBankPaymentStatuses.Draft,
                PreparedBy = "SENTETIK-maker", PreparedAtUtc = DateTimeOffset.UtcNow, Purpose = refund,
            });
            await db.SaveChangesAsync();
        }

        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT @@SPID";
        var session = Convert.ToInt16(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return new OpenRefund(scope, db, transaction, refusal, session);
    }

    private static Task<decimal> UsedAsync(Run run, Guid account) => run.ScalarAsync<decimal>(
        "SELECT COALESCE(SUM(CoveredAmount + WeighingDebtAmount), 0) - COALESCE(SUM(ReleasedAmount), 0) FROM sales.ShipmentCashUses "
        + "WHERE CompanyAccountId = @a", ("@a", account));

    private static Task<decimal> RefundedAsync(Run run, Guid account) => run.ScalarAsync<decimal>(
        "SELECT COALESCE(SUM(CAST(AmountText AS decimal(19, 4))), 0) FROM finance.OutgoingMoneyEvents WHERE CompanyAccountId = @a",
        ("@a", account));

    private static FinanceDbContext CashFinance(Run run)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
    }

    /// <summary>The cash cover's collected money and the invoice's returned amount, as the payment gate reads them.</summary>
    private static async Task<(string Collected, string Returned)> CoverAsync(Run run, SalesOrderDraft order, Guid invoice, string used)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var cover = await scope.ServiceProvider.GetRequiredService<IFinancePartyCashCoverReadV1>().ReadAsync(new FinancePartyCashCoverRequestV1(
            CompanyA, order.Header.PartyId, order.Header.CompanyAccountId, CashCurrency,
            GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow), [new(invoice, used)]), CancellationToken.None);
        return (cover!.CollectedAvailableText, cover.CashUseInvoices[0].ReturnedAmountText);
    }

    /// <summary>The Sales risk (limit) port's balance deductions and the refunds it puts on the debt side (SAT-D492), in TL.</summary>
    private static async Task<(decimal Deductions, decimal Refunds)> LimitAsync(Run run, SalesOrderDraft order)
    {
        await using var db = CashFinance(run);
        var refunds = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var credit = await FinanceSalesPartyRiskReadPortV1.UnallocatedPaymentsAsync(db, CompanyA, order.Header.PartyId,
            order.Header.CompanyAccountId, CancellationToken.None, refunds, null);
        var company = new CompanyContext(); company.Set(CompanyA);
        var deductions = await new FinanceSalesPartyRiskReadPortV1(db, company).BalanceDeductionsAsync(CompanyA, order.Header.PartyId,
            order.Header.CompanyAccountId, CancellationToken.None);
        var figure = Assert.Single(deductions.Amounts);
        Assert.Equal(decimal.Parse(credit![CashCurrency].Text, System.Globalization.CultureInfo.InvariantCulture), figure.Amount);
        return (figure.Amount, refunds.TryGetValue(CashCurrency, out var paid)
            ? decimal.Parse(paid.Text, System.Globalization.CultureInfo.InvariantCulture) : 0m);
    }

    /// <summary>A customer refund as the manual payment record runs it, committed (or refused, writing nothing).</summary>
    private static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> RefundAsync(Run run, SalesOrderDraft order, string amount)
    {
        await using var refund = await OpenRefundAsync(run, order, amount);
        await refund.CommitAsync();
        return refund.Refusal;
    }

    private static async Task<OpenRefund> OpenRefundAsync(Run run, SalesOrderDraft order, string amount)
    {
        var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>();
        Assert.IsType<FinanceCustomerCashUseHostV1>(port);
        var db = CashFinance(run);
        var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        var company = new CompanyContext(); company.Set(CompanyA);
        var refusal = await FinanceCustomerRefundCashUseGuard.RefusalAsync(db, company, port, CompanyA, order.Header.PartyId,
            order.Header.CompanyAccountId, CashCurrency, (int)ManualBankPaymentPurpose.CustomerAdvanceRefund, amount,
            GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow), CancellationToken.None);
        if (refusal is null)
        {
            var id = Guid.NewGuid(); var now = DateTimeOffset.UtcNow; var treasury = Guid.NewGuid();
            db.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = id, CompanyId = CompanyA, Version = 3, PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId,
                TreasuryAccountId = treasury, CurrencyId = CashCurrency, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1",
                OccurredOn = Day, Status = ManualBankPaymentStatuses.Recorded, PreparedBy = "SENTETIK-maker", PreparedAtUtc = now,
                ApprovedBy = "SENTETIK-checker", ApprovedAtUtc = now, RecordedBy = "SENTETIK-checker", RecordedAtUtc = now,
                BankResultConfirmed = true, Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
            });
            db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, PaymentId = id, PartyId = order.Header.PartyId,
                CompanyAccountId = order.Header.CompanyAccountId, TreasuryAccountId = treasury, CurrencyId = CashCurrency, AmountText = amount,
                ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day, RecordedAtUtc = now, RecordedBy = "SENTETIK-checker",
                CorrelationId = "SENTETIK-refund", Purpose = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund,
            });
            await db.SaveChangesAsync();
        }

        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT @@SPID";
        var session = Convert.ToInt16(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return new OpenRefund(scope, db, transaction, refusal, session);
    }

    private sealed class OpenRefund(AsyncServiceScope scope, FinanceDbContext db, IDbContextTransaction transaction,
        (CommandOutcome Outcome, ValidationIssue Issue)? refusal, short session) : IAsyncDisposable
    {
        private bool done;
        public (CommandOutcome Outcome, ValidationIssue Issue)? Refusal => refusal;
        public short SessionId => session;

        public async Task CommitAsync()
        {
            await transaction.CommitAsync();
            done = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!done) await transaction.RollbackAsync();
            await transaction.DisposeAsync();
            await db.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    private static async Task<OpenStage> OpenCashStageAsync(Run run, SalesShipmentPaymentStageRequestV1 request)
    {
        var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var cover = new SalesCashCoverHostV1(scope.ServiceProvider.GetRequiredService<IFinancePartyCashCoverReadV1>());
        var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        var participant = await SalesShipmentPaymentParticipant.EnlistAsync(connection, transaction, CompanyA,
            scope.ServiceProvider.GetRequiredService<ISalesCashTermsSourceV1>(), cover,
            new SalesCashWeighingCapHostV1(new GoymenERP.Modules.Settings.Infrastructure.Persistence.SettingsSalesPolicyProviderV1(
                scope.ServiceProvider.GetRequiredService<GoymenERP.Modules.Settings.Infrastructure.Persistence.SettingsDbContext>(),
                scope.ServiceProvider.GetRequiredService<ICompanyContext>(), new CashShipper())),
            TimeProvider.System, composed: true);
        var answer = await participant.StageAsync(request, CashMetadata(request.ShipmentId));
        await using var command = new SqlCommand("SELECT @@SPID", connection, transaction);
        var session = Convert.ToInt16(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return new OpenStage(scope, connection, transaction, participant, answer, session);
    }

    private sealed class OpenStage(AsyncServiceScope scope, SqlConnection connection, SqlTransaction transaction,
        SalesShipmentPaymentParticipant participant, SalesShipmentPaymentGateReadV1 answer, short session) : IAsyncDisposable
    {
        private bool done;
        public SalesShipmentPaymentGateReadV1 Answer => answer;
        public short SessionId => session;

        public async Task CommitAsync()
        {
            await transaction.CommitAsync();
            done = true;
        }

        public async ValueTask DisposeAsync()
        {
            await participant.DisposeAsync();
            if (!done) await transaction.RollbackAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    /// <summary>Waits until a request is provably blocked by <paramref name="holder"/> (sys.dm_exec_requests), else fails.</summary>
    private static async Task WaitBlockedByAsync(Run run, short holder, Task waiter)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (waiter.IsCompleted)
            {
                await waiter;
                Assert.Fail("The waiting path finished before the lock holder committed: it was not serialized.");
            }

            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @holder",
                    ("@holder", holder)) > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("No request waited on the lock holder within 30 seconds.");
    }

    /// <summary>
    /// A FINALIZED customer return credit as Finance's acceptance writes it (SAT-D291/D294): the credit, its item reductions and
    /// each reduced item's outstanding lowered; what no item held is the advance.
    /// </summary>
    private static async Task CashReturnCreditAsync(Run run, SalesOrderDraft order, Guid invoice, string amount,
        params (Guid Item, string Reduced)[] reductions)
    {
        await using var db = CashFinance(run);
        var applied = reductions.Sum(reduction => decimal.Parse(reduction.Reduced, System.Globalization.CultureInfo.InvariantCulture));
        var advance = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) - applied;
        var id = Guid.NewGuid();
        db.CustomerReturnCredits.Add(new FinanceCustomerReturnCreditRow
        {
            Id = id, CompanyId = CompanyA, SourceKind = "official.customer-return-invoice.v1", DocumentId = Guid.NewGuid(), DocumentVersion = "1",
            OriginalInvoiceId = invoice, OriginalInvoiceVersion = "1", PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId,
            CurrencyId = CashCurrency, AmountText = amount, AppliedAmountText = applied.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AdvanceAmountText = advance.ToString(System.Globalization.CultureInfo.InvariantCulture), BusinessDate = Day,
            IdempotencyKeyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id.ToByteArray())).ToLowerInvariant(),
            PayloadHash = new string('c', 64), ActorId = run.Actor, ResultJson = "{}", CorrelationId = $"SENTETIK-return-{id:N}",
            AcceptedAtUtc = DateTimeOffset.UtcNow,
        });
        foreach (var (item, reduced) in reductions)
        {
            db.CustomerReturnCreditItems.Add(new FinanceCustomerReturnCreditItemRow
            {
                CompanyId = CompanyA, CreditId = id, OpenItemId = item, ReducedAmountText = reduced,
            });
        }

        await db.SaveChangesAsync();
        foreach (var (item, reduced) in reductions)
        {
            await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = CAST(CAST(OutstandingAmountText AS decimal(19, 4)) "
                + "- CAST(@r AS decimal(19, 4)) AS decimal(19, 2)), Version = Version + 1 WHERE Id = @id; SELECT 1", ("@id", item), ("@r", reduced));
        }
    }
}
