using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin sevk ödeme kapısı on a REAL SQL Server with the REAL host: native Cari customers, approved priced orders, Finance's REAL
/// cash cover read (IFinancePartyCashCoverReadV1 through the Sales host adapter) over recorded receipts (the same explicit
/// recorded-receipt seed the owner-axes journey uses), and the REAL Sales participant on a real transaction with its real account
/// lock and append-only ledger. SYNTHETIC: the working terms source (Cash) and the Settings cap (10 000) — their owners are not
/// published yet. The Logistics call side (E) is not part of these facts. kural numbers: 12 000 kg at 25 TL + 20 % VAT = 360 000.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    /// <summary>The company's TL identity: the Settings cap is in TL (SettingsCurrencyIdentitiesV1.TurkishLira).</summary>
    private static readonly Guid CashCurrency = GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira;

    [SqlServerFact]
    public async Task Cash_gate_holds_without_payment_and_with_100k_and_covers_360k_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-1");

        var none = await CashStageAsync(run, Vehicle(order, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.NoCollection), (none.Result, none.HoldReason));

        await CashReceipt(run, order, "100000.00");
        var short1 = await CashStageAsync(run, Vehicle(order, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered), (short1.Result, short1.HoldReason));
        Assert.Equal(0, await CashUsesAsync(run));

        await CashReceipt(run, order, "260000.00");
        var vehicle = Vehicle(order, "12000");
        var paid = await CashStageAsync(run, vehicle);
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, false, false), (paid.Result, paid.RiskExceptionAllowed, paid.Replayed));
        Assert.Equal(360000m, await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses"));

        // The same shipment again (a retried transaction) writes nothing; another vehicle cannot spend the same 360 000.
        var replay = await CashStageAsync(run, vehicle);
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, true), (replay.Result, replay.Replayed));
        // inceleme / N3 / P2: the same shipment id with another customer, account, loading instruction, a higher
        // definite quantity (12 000 → 12 500), other definite kilograms or a re-weighed line is not the same request — a typed 409,
        // nothing written; the same request retried under another command key, or with the same decimals written differently, is
        // still the earlier decision.
        foreach (var foreign in new[]
                 {
                     vehicle with { PartyId = Guid.NewGuid() },
                     vehicle with { CompanyAccountId = Guid.NewGuid() },
                     vehicle with { LoadingInstructionId = Guid.NewGuid() },
                     vehicle with { ShipmentQuantity = "12500" },
                     vehicle with { ShipmentKg = "12500" },
                     vehicle with { Lines = [vehicle.Lines[0] with { LoadedKg = "12150" }, .. vehicle.Lines.Skip(1)] },
                 })
        {
            var conflict = await Assert.ThrowsAsync<SalesShipmentPaymentConflictException>(() => CashStageAsync(run, foreign));
            Assert.Equal((409, "sales_shipment_payment_conflict", vehicle.ShipmentId),
                (SalesShipmentPaymentConflictException.Status, SalesShipmentPaymentConflictException.Code, conflict.ShipmentId));
        }

        var rowsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentCashUses");
        var coveredBefore = await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses");
        var otherKey = await InCashTransactionAsync(run, participant => participant.StageAsync(vehicle,
            CashMetadata(vehicle.ShipmentId) with { IdempotencyKey = "SENTETIK-next-line-key" }));
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, true), (otherKey.Result, otherKey.Replayed));
        // inceleme: the replay under another key writes no new use (no second spend) and moves no covered amount.
        Assert.Equal((rowsBefore, coveredBefore), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentCashUses"),
            await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses")));
        var normalized = await CashStageAsync(run, vehicle with
        {
            ShipmentQuantity = vehicle.ShipmentQuantity + ".000",
            Lines = [vehicle.Lines[0] with { PlannedQuantity = vehicle.Lines[0].PlannedQuantity + ".0" }, .. vehicle.Lines.Skip(1)],
        });
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, true), (normalized.Result, normalized.Replayed));
        Assert.Equal(64, (await run.ScalarAsync<string>("SELECT VehicleHash FROM sales.ShipmentCashUses WHERE Kind = 1")).Length);
        var second = await CashStageAsync(run, Vehicle(order, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered), (second.Result, second.HoldReason));
        Assert.Equal(1, await CashUsesAsync(run));
    }

    [SqlServerFact]
    public async Task Cash_gate_covers_720k_paid_and_a_360k_partial_vehicle_of_a_720k_order_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var full = await CashOrder(run, party, account, "24000", "25", "cash-720");
        await CashReceipt(run, full, "720000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(full, "24000"))).Result);

        var (party2, account2) = await CashCustomer(run);
        var big = await CashOrder(run, party2, account2, "24000", "25", "cash-720-partial");
        await CashReceipt(run, big, "360000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(big, "12000"))).Result);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(big, "12000")));
    }

    [SqlServerFact]
    public async Task Cash_gate_the_same_shipment_from_two_accounts_at_once_records_one_use_and_the_other_is_a_409_never_a_500_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (partyA, accountA) = await CashCustomer(run);
        var (partyB, accountB) = await CashCustomer(run);
        var orderA = await CashOrder(run, partyA, accountA, "12000", "25", "cash-same-shipment-a");
        var orderB = await CashOrder(run, partyB, accountB, "12000", "25", "cash-same-shipment-b");
        await CashReceipt(run, orderA, "360000.00");
        await CashReceipt(run, orderB, "360000.00");
        var shipment = Guid.NewGuid();

        var attempts = new[] { Vehicle(orderA, "12000") with { ShipmentId = shipment }, Vehicle(orderB, "12000") with { ShipmentId = shipment } }
            .Select(async request =>
            {
                try { return (Answer: await CashStageAsync(run, request), Conflict: (SalesShipmentPaymentConflictException?)null); }
                catch (SalesShipmentPaymentConflictException conflict) { return (Answer: (SalesShipmentPaymentGateReadV1?)null, Conflict: conflict); }
            });
        var results = await Task.WhenAll(attempts);

        Assert.Single(results, result => result.Answer?.Result == SalesShipmentPaymentResultV1.Covered);
        Assert.Equal(shipment, Assert.Single(results, result => result.Conflict is not null).Conflict!.ShipmentId);
        Assert.Equal(1, await CashUsesAsync(run));
    }

    [SqlServerFact]
    public async Task Cash_gate_two_concurrent_vehicles_of_two_orders_spend_the_same_360k_only_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var first = await CashOrder(run, party, account, "12000", "25", "cash-race-1");
        var other = await CashOrder(run, party, account, "12000", "25", "cash-race-2");
        await CashReceipt(run, first, "360000.00");

        var results = await Task.WhenAll(CashStageAsync(run, Vehicle(first, "12000")), CashStageAsync(run, Vehicle(other, "12000")));

        Assert.Single(results, result => result.Result == SalesShipmentPaymentResultV1.Covered);
        Assert.Single(results, result => result.HoldReason == SalesShipmentPaymentHoldReasonV1.CashNotCovered);
        Assert.Equal((1, 360000m), (await CashUsesAsync(run),
            await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses")));
    }

    [SqlServerFact]
    public async Task Cash_gate_a_cancelled_shipment_gives_its_value_back_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-cancel");
        await CashReceipt(run, order, "360000.00");
        var shipped = Vehicle(order, "12000");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, shipped)).Result);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "12000")));

        var reversed = await CashReverseAsync(run, shipped.ShipmentId);
        var again = await CashReverseAsync(run, shipped.ShipmentId);
        Assert.Equal((true, false, true, true), (reversed.HadUse, reversed.Replayed, again.HadUse, again.Replayed));
        Assert.Equal(360000m, await run.ScalarAsync<decimal>("SELECT SUM(ReleasedAmount) FROM sales.ShipmentCashUses WHERE Kind = 2"));
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "12000"))).Result);

        // Append-only: the ledger refuses an update (THROW 52655).
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE sales.ShipmentCashUses SET CoveredAmount = 0; SELECT 1"));
        Assert.Equal(52655, refused.Number);
    }

    [SqlServerFact]
    public async Task Cash_gate_12150_kg_becomes_a_4500_debt_and_the_next_vehicle_stops_and_12000_tl_difference_stops_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "24150", "25", "cash-weigh");
        await CashReceipt(run, order, "360000.00");

        // Planned 12 000 kg, weighed 12 150 kg: 150 kg x 30 = 4 500 TL under the 10 000 cap becomes debt.
        var weighed = await CashStageAsync(run, Vehicle(order, "12000", loaded: "12150"));
        Assert.Equal(SalesShipmentPaymentResultV1.CoveredWithWeighingDebt, weighed.Result);
        Assert.Equal((360000m, 4500m), (await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses"),
            await run.ScalarAsync<decimal>("SELECT SUM(WeighingDebtAmount) FROM sales.ShipmentCashUses")));

        // The 4 500 is open: the next cash vehicle of this customer stops until it is paid.
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.OpenWeighingDifference),
            await ResultAsync(run, Vehicle(order, "100")));

        // Three lines each weighed 133.334 kg over plan: 400 kg x 30 = 12 000 TL above the 10 000 cap, with only the planned value
        // paid: the difference cannot become debt and the vehicle stops.
        var (party3, account3) = await CashCustomer(run);
        var capped = await CashOrder(run, party3, account3, "20000", "25", "cash-weigh-cap2", lines: 3);
        await CashReceipt(run, capped, "1080000.00");
        var overCap = Vehicle(capped, "12000", loaded: "12133.334", lines: 3);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.WeighingDifferenceOverLimit),
            await ResultAsync(run, overCap));
    }

    [SqlServerFact]
    public async Task Cash_gate_composed_without_a_terms_owner_holds_and_never_composed_stays_not_applicable_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-compose");

        async Task<SalesShipmentPaymentGateReadV1> Stage(bool composed)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            var request = Vehicle(order, "12000");
            await using var participant = await SalesShipmentPaymentParticipant.EnlistAsync(connection, transaction, CompanyA,
                terms: null, cover: null, cap: null, TimeProvider.System, composed);
            var answer = await participant.StageAsync(request, CashMetadata(request.ShipmentId));
            await transaction.CommitAsync();
            return answer;
        }

        var composed = await Stage(composed: true);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.SourceUnavailable, SalesPaymentTermsV1.Unavailable,
            false), (composed.Result, composed.HoldReason, composed.Terms, composed.RiskExceptionAllowed));
        var never = await Stage(composed: false);
        Assert.Equal((SalesShipmentPaymentResultV1.NotApplicable, (SalesShipmentPaymentHoldReasonV1?)null), (never.Result, never.HoldReason));
        Assert.Equal(0, await CashUsesAsync(run));

        // The real host composes the gate (Program.cs) and registers the Finance adapters.
        await using var scope = run.Factory.Services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetService<SalesCashShipmentGateCompositionV1>());
        Assert.IsType<SalesShipmentPaymentParticipantFactory>(scope.ServiceProvider.GetRequiredService<ISalesShipmentPaymentParticipantFactoryV1>());
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        Assert.IsType<SalesCashCoverHostV1>(scope.ServiceProvider.GetRequiredService<ISalesCashCoverSourceV1>());
    }

    /// <summary>
    /// proje kuralı (2): the business day is Istanbul's. An item due 22 Dec is overdue at 00.30 TSİ on 23 Dec (21.30 UTC on
    /// 22 Dec): 360 000 paid less 100 000 overdue does not cover a 360 000 vehicle. At 23.30 TSİ on 22 Dec the same item is not
    /// overdue yet and the vehicle is covered. A 1 000 000 credit debt due in 30 days is never deducted.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_gate_reads_overdue_debt_on_the_istanbul_business_day_and_never_deducts_debt_not_yet_due_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var due = new DateOnly(2026, 12, 22);
        var afterMidnightTr = new FixedClock(new DateTimeOffset(2026, 12, 22, 21, 30, 0, TimeSpan.Zero));
        var beforeMidnightTr = new FixedClock(new DateTimeOffset(2026, 12, 22, 20, 30, 0, TimeSpan.Zero));

        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-overdue");
        await CashReceipt(run, order, "360000.00");
        await CashOpenItem(run, order, "100000", due);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "12000"), afterMidnightTr));

        var (party2, account2) = await CashCustomer(run);
        var sameDay = await CashOrder(run, party2, account2, "12000", "25", "cash-overdue-sameday");
        await CashReceipt(run, sameDay, "360000.00");
        await CashOpenItem(run, sameDay, "100000", due);
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(sameDay, "12000"), beforeMidnightTr)).Result);

        var (party3, account3) = await CashCustomer(run);
        var credit = await CashOrder(run, party3, account3, "12000", "25", "cash-credit-debt");
        await CashReceipt(run, credit, "360000.00");
        await CashOpenItem(run, credit, "1000000", due.AddDays(30));
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(credit, "12000"), afterMidnightTr)).Result);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static async Task<Guid> CashOpenItem(Run run, SalesOrderDraft order, string amount, DateOnly dueOn, Guid? invoiceId = null,
        bool payable = false)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
        var batch = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow { Id = batch, CompanyId = CompanyA,
            SourceKind = payable ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, SourceVersion = "1",
            SourceChecksum = new string('a', 64), IdempotencyKeyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(batch.ToByteArray())).ToLowerInvariant(), PayloadHash = new string('c', 64),
            ActorId = run.Actor, ResultJson = "{}", CorrelationId = $"SENTETIK-batch-{batch:N}", AdmittedAtUtc = now });
        var itemId = Guid.NewGuid();
        db.OpenItems.Add(new FinanceOpenItemRow { Direction = payable ? FinanceOpenItemDirectionCodes.Payable : FinanceOpenItemDirectionCodes.Receivable, Id = itemId,
            CompanyId = CompanyA, SourceKind = payable ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, SourceId = invoiceId ?? Guid.NewGuid(),
            SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1",
            SourceBatchChecksum = new string('a', 64), PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId,
            CurrencyId = CashCurrency, OriginalAmountText = amount, OutstandingAmountText = amount, DueOn = dueOn,
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = run.Actor, CreatedAtUtc = now, UpdatedBy = run.Actor,
            UpdatedAtUtc = now });
        await db.SaveChangesAsync();
        return itemId;
    }

    /// <summary>
    /// S02 condition 5: a cash receipt awaiting approval never gives a shipment right (its own reason); the approved bank
    /// receipt does, and the pending one still adds nothing. Working terms not chosen hold with their own reason.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_gate_a_pending_cash_receipt_gives_no_right_and_terms_not_selected_holds_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-pending");
        await CashReceipt(run, order, "360000.00", pendingCash: true);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(order, "12000")));
        await CashReceipt(run, order, "300000.00");
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(order, "12000")));
        await CashReceipt(run, order, "60000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "12000"))).Result);

        // Açılış 2A (c36b10a7): a pending receipt matched to an overdue invoice closes nothing — Finance puts the 40 000 back as overdue debt and
        // the receipt gives no right. 360 000 approved then nets to 320 000 (still held); 40 000 more covers the vehicle exactly.
        var (party4, account4) = await CashCustomer(run);
        var matched = await CashOrder(run, party4, account4, "12000", "25", "cash-pending-matched");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var overdue = await CashOpenItem(run, matched, "40000", today.AddDays(-1));
        var pending = await CashReceipt(run, matched, "100000.00", pendingCash: true);
        await CashAllocate(run, pending, "100000", (overdue, "40000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(matched, "12000")));
        await CashReceipt(run, matched, "360000.00");
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(matched, "12000")));
        await CashReceipt(run, matched, "40000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(matched, "12000"))).Result);

        // A real Cari account with no working terms recorded: its own reason, never credit.
        var (party2, account2) = await CreatePhysicalClosureCustomer(run);
        var unchosen = await CashOrder(run, party2, account2, "12000", "25", "cash-not-selected");
        await CashReceipt(run, unchosen, "360000.00");
        var notSelected = await CashStageAsync(run, Vehicle(unchosen, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.TermsNotSelected, false),
            (notSelected.Result, notSelected.HoldReason, notSelected.RiskExceptionAllowed));

        // A credit ("vadeli") customer is never stopped by the payment gate: NotApplicable, the risk gate decides as today.
        var (party3, account3) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party3, account3, cash: false);
        var credit = await CashOrder(run, party3, account3, "12000", "25", "cash-credit-customer");
        var creditAnswer = await CashStageAsync(run, Vehicle(credit, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.NotApplicable, SalesPaymentTermsV1.Credit, true),
            (creditAnswer.Result, creditAnswer.Terms, creditAnswer.RiskExceptionAllowed));
        Assert.Equal(2, await CashUsesAsync(run));
    }

    /// <summary>
    /// proje kuralı (3) and "invoiced once": a 120 000 vehicle (two lines of 60 000) shipped in two shipments, invoiced in
    /// two invoices (one overdue, one not), paid 120 000. No extra right appears (a 30 TL vehicle stops), with or without the
    /// overdue invoice. When the collection is then allocated to both invoices the use is closed by it — never deducted twice:
    /// a new 360 000 collection covers a new 360 000 vehicle.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_gate_a_vehicle_split_over_two_invoices_gives_no_extra_right_and_is_never_deducted_twice_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "2000", "25", "cash-split", lines: 2);
        var receipt = await CashReceipt(run, order, "120000.00");
        var instruction = Guid.NewGuid();
        var gateLines = order.Lines.Select(line => new SalesShipmentPaymentGateLineV1(Guid.NewGuid(), order.Id, line.Id,
            line.OrderUnit.UnitId, "2000", null, null, null, null)).ToArray();
        SalesShipmentPaymentStageRequestV1 Ship(int index, Guid shipment) => new(CompanyA, party, account, instruction, shipment,
            gateLines[index].InstructionLineId, "2000", null, [.. gateLines.Select((line, i) => i <= index ? line with { ShippedQuantity = "2000" } : line)]);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Ship(0, first))).Result);
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Ship(1, second))).Result);
        Assert.Equal((120000m, 2), (await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses"),
            await CashUsesAsync(run)));

        var invoiceA = await CashInvoice(run, order, order.Lines[0].Id, first, "inv-a");
        var invoiceB = await CashInvoice(run, order, order.Lines[1].Id, second, "inv-b");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var itemA = await CashOpenItem(run, order, "60000", today.AddDays(-1), invoiceA);
        var itemB = await CashOpenItem(run, order, "60000", today.AddDays(30), invoiceB);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "1")));

        // The 120 000 is allocated to both invoices: the use is closed by the allocation, never deducted twice.
        await CashAllocate(run, receipt, "120000", (itemA, "60000"), (itemB, "60000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "1")));
        var next = await CashOrder(run, party, account, "12000", "25", "cash-split-next");
        await CashReceipt(run, next, "360000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(next, "12000"))).Result);
    }

    private static async Task<Guid> CashInvoice(Run run, SalesOrderDraft order, Guid lineId, Guid shipmentId, string key)
    {
        await using var sales = run.SalesContext(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var invoices = (ISalesInvoiceStore)new SalesStore(sales, company, new AuditEventCollector(), TimeProvider.System);
        var id = Guid.NewGuid();
        var terms = SalesDueTerms.Create([new(1, SalesDueBasis.OrderDate, 30, "100")]);
        var share = new SalesInvoiceShareInput(Guid.NewGuid(), shipmentId, Guid.NewGuid(), $"SENTETIK-{key}", 1, Day, order.Id, lineId,
            order.Revision, Product, KgUnit, 2000m, "2000", new CommercialDraftFields("25", KgUnit, null), PhysicalClosureTax());
        await invoices.StoreInvoiceAsync(run.SalesEnvelope($"{key}-create"), Hash($"{key}-create"), number =>
            SalesInvoice.Create(id, CompanyA, number, new(order.Header.PartyId, order.Header.CompanyAccountId, CashCurrency, MoneyProfile, "3", 2,
                Day, null), [share], SalesDueDateCalculator.Compute(terms, Day, Day).DueDates, terms, run.Actor, T0));
        return id;
    }

    /// <summary>
    /// Records an active allocation of <paramref name="receipt"/> and lowers its open items, as Finance's allocation does for any
    /// receipt; for a Pending cash receipt Finance's 2A read puts the amount back on the items (they stay open).
    /// </summary>
    private static async Task CashAllocate(Run run, Guid receipt, string original, params (Guid Item, string Amount)[] allocations)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
        var now = DateTimeOffset.UtcNow;
        db.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow { CompanyId = CompanyA, SourceId = receipt, CurrencyId = CashCurrency,
            OriginalAmountText = original, UnallocatedAmountText = Unallocated(original, allocations), Version = 1, UpdatedBy = run.Actor, UpdatedAtUtc = now });
        foreach (var (item, amount) in allocations)
        {
            db.Allocations.Add(new FinanceAllocationRow { Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = receipt, OpenItemId = item,
                CurrencyId = CashCurrency, AmountText = amount, Reason = "SENTETIK peşin eşleme", Status = FinanceAllocationStatuses.Active,
                Version = 1, CreatedBy = run.Actor, CreatedAtUtc = now });
        }

        await db.SaveChangesAsync();
        foreach (var (item, _) in allocations)
        {
            await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = '0', Version = Version + 1 WHERE Id = @id; SELECT 1",
                ("@id", item));
        }
    }

    private static string Unallocated(string original, (Guid Item, string Amount)[] allocations) =>
        (decimal.Parse(original, System.Globalization.CultureInfo.InvariantCulture) - allocations.Sum(allocation =>
            decimal.Parse(allocation.Amount, System.Globalization.CultureInfo.InvariantCulture)))
        .ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// SAT-D52 / kural rule: a cheque not yet collected is not a payment. 360 000 of cheques in the portfolio give no right;
    /// once the cheque is collected (Finance's CustomerInstrumentCollected money event) the same 360 000 covers the vehicle.
    /// </summary>
    [SqlServerFact]
    public async Task Cash_gate_an_uncollected_cheque_gives_no_right_and_the_collected_cheque_covers_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "12000", "25", "cash-cheque");
        var cheque = await CashChequeAsync(run, order, "360000.00");
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
            await ResultAsync(run, Vehicle(order, "12000")));

        await CashChequeCollectedAsync(run, order, cheque, "360000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order, "12000"))).Result);
    }

    private static async Task<Guid> CashChequeAsync(Run run, SalesOrderDraft order, string amount)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
        var id = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        db.CustomerInstruments.Add(new CustomerInstrumentRow
        {
            CompanyId = CompanyA, Id = id, Version = 1, Kind = 1, Status = 1, PartyId = order.Header.PartyId,
            CompanyAccountId = order.Header.CompanyAccountId, CurrencyId = CashCurrency, SerialNumber = id.ToString("N"),
            Drawer = "SENTETIK keşideci", BankName = "SENTETIK banka", DueOn = Day.AddMonths(1), ReceivedOn = Day, StatusChangedOn = Day,
            AmountText = amount, ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1", ReceivedBy = run.Actor,
            ReceivedAtUtc = now, UpdatedBy = run.Actor, UpdatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task CashChequeCollectedAsync(Run run, SalesOrderDraft order, Guid cheque, string amount)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
        // As CustomerInstrumentService.Collect posts it: a recorded receipt source and the CustomerInstrumentCollected money event.
        var source = Guid.NewGuid(); var treasury = Guid.NewGuid(); var at = DateTimeOffset.UtcNow;
        db.ReceiptDrafts.Add(new() { Id = source, CompanyId = CompanyA, Version = 1, PartyId = order.Header.PartyId,
            CompanyAccountId = order.Header.CompanyAccountId, CurrencyId = CashCurrency, TreasuryAccountId = treasury,
            AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day,
            Stage = ReceiptStages.Recorded, RecordedAtUtc = at, RecordedBy = run.Actor, CreatedAtUtc = at, CreatedBy = run.Actor,
            UpdatedAtUtc = at, UpdatedBy = run.Actor });
        db.MoneyEvents.Add(new() { Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = source, Kind = MoneyEventKinds.CustomerInstrumentCollected,
            PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId, CurrencyId = CashCurrency,
            TreasuryAccountId = treasury, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day,
            RecordedAtUtc = at, RecordedBy = run.Actor, CorrelationId = run.Correlation });
        await db.SaveChangesAsync();
        _ = cheque; // Finance counts the collection by its money event (the instrument's own state is the treasury's, not read here).
    }

    /// <summary>A native Cari customer recorded as Cash ("peşin") in Finance, in a company whose Settings cap is 10 000 TL.</summary>
    private static async Task<(Guid Party, Guid Account)> CashCustomer(Run run)
    {
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party, account, cash: true);
        await CashCapAsync(run);
        return (party, account);
    }

    private static async Task WorkingTermsAsync(Run run, Guid party, Guid account, bool cash)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .Options, company);
        if (!cash)
        {
            await FinanceWorkingTermsTestSeed.CreditAsync(db, CompanyA, party, account);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        db.PartyWorkingTerms.Add(new PartyWorkingTermsRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, PartyId = party, CompanyAccountId = account,
            Terms = FinancePartyWorkingTermsStore.Cash, Status = FinancePartyWorkingTermsStore.Approved,
            Source = FinancePartyWorkingTermsStore.SourceDirect, Reason = "SENTETIK peşin", BaseRevision = 0, AccountRevision = 1,
            Version = 1, ProposedBy = "SENTETIK-seed", ProposedAtUtc = now, DecidedBy = "SENTETIK-seed", DecidedAtUtc = now, UpdatedAtUtc = now,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>The company's first Settings cap version, 10 000 TL VAT inclusive (Açılış: the start value is an administrative record).</summary>
    private static async Task CashCapAsync(Run run)
    {
        if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM settings.CashShipmentWeighingDifferenceCapVersions WHERE CompanyId = @c",
                ("@c", CompanyA)) > 0)
        {
            return;
        }

        await run.ScalarAsync<int>("INSERT INTO settings.CashShipmentWeighingDifferenceCapVersions (CompanyId, Version, CurrencyId, CapAmount, "
            + "CapAmountScale, SourceKind, DecisionReference, RecordedAtUtc, RecordedBy, Reason) VALUES (@c, 1, @tl, 10000, 2, @kind, NULL, "
            + "SYSUTCDATETIME(), N'SENTETIK-settings', N'SENTETIK peşin kantar sınırı'); SELECT 1",
            ("@c", CompanyA), ("@tl", CashCurrency),
            ("@kind", GoymenERP.Modules.Settings.Application.Contracts.V1.SalesPolicySourceKindsV1.UserMaintained));
    }

    /// <summary>The synthetic authenticated shipper of a definite shipment request (the HTTP request's user in production).</summary>
    private sealed class CashShipper : GoymenERP.BuildingBlocks.Security.ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-shipper";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }

    private static SalesShipmentPaymentStageRequestV1 Vehicle(SalesOrderDraft order, string planned, string? loaded = null, int lines = 1)
    {
        var instruction = Guid.NewGuid();
        var gateLines = order.Lines.Take(lines).Select(line => new SalesShipmentPaymentGateLineV1(Guid.NewGuid(), order.Id, line.Id,
            line.OrderUnit.UnitId, planned, loaded, null, loaded ?? planned, null)).ToArray();
        return new SalesShipmentPaymentStageRequestV1(CompanyA, order.Header.PartyId, order.Header.CompanyAccountId, instruction,
            Guid.NewGuid(), gateLines[0].InstructionLineId, loaded ?? planned, null, gateLines);
    }

    private static async Task<(SalesShipmentPaymentResultV1, SalesShipmentPaymentHoldReasonV1?)> ResultAsync(Run run,
        SalesShipmentPaymentStageRequestV1 request, TimeProvider? clock = null)
    {
        var answer = await CashStageAsync(run, request, clock);
        return (answer.Result, answer.HoldReason);
    }

    private static Task<SalesShipmentPaymentGateReadV1> CashStageAsync(Run run, SalesShipmentPaymentStageRequestV1 request,
        TimeProvider? clock = null) =>
        InCashTransactionAsync(run, participant => participant.StageAsync(request, CashMetadata(request.ShipmentId)), clock);

    private static Task<SalesShipmentPaymentReverseV1> CashReverseAsync(Run run, Guid shipmentId) =>
        InCashTransactionAsync(run, participant => participant.ReverseAsync(new SalesShipmentPaymentReverseRequestV1(CompanyA, shipmentId),
            CashMetadata(shipmentId)));

    private static async Task<T> InCashTransactionAsync<T>(Run run, Func<ISalesShipmentPaymentParticipantV1, Task<T>> act,
        TimeProvider? clock = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var cover = new SalesCashCoverHostV1(scope.ServiceProvider.GetRequiredService<IFinancePartyCashCoverReadV1>());
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        // The REAL host owners: Finance working terms and the Settings weighing difference cap through the Sales host adapters.
        await using var participant = await SalesShipmentPaymentParticipant.EnlistAsync(connection, transaction, CompanyA,
            scope.ServiceProvider.GetRequiredService<ISalesCashTermsSourceV1>(), cover,
            // The real Settings provider needs the shipping request's authenticated user; the HTTP request supplies it in production.
            new SalesCashWeighingCapHostV1(new GoymenERP.Modules.Settings.Infrastructure.Persistence.SettingsSalesPolicyProviderV1(
                scope.ServiceProvider.GetRequiredService<GoymenERP.Modules.Settings.Infrastructure.Persistence.SettingsDbContext>(),
                scope.ServiceProvider.GetRequiredService<ICompanyContext>(), new CashShipper())),
            clock ?? TimeProvider.System, composed: true);
        var result = await act(participant);
        await transaction.CommitAsync();
        return result;
    }

    private static SalesShipmentPaymentMetadataV1 CashMetadata(Guid shipment) =>
        new("SENTETIK-shipper", "logistics.shipments.record", [], $"SENTETIK-cash-{shipment:N}", null, $"cash-{shipment:N}", "Web");

    private static Task<int> CashUsesAsync(Run run) => run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentCashUses WHERE Kind = 1");

    private static async Task<SalesOrderDraft> CashOrder(Run run, Guid party, Guid account, string quantity, string price, string key,
        int lines = 1)
    {
        await using var scope = run.SalesStore(CompanyA);
        var stored = await scope.Store.StoreDraftAsync(run.SalesEnvelope($"{key}-create"), Hash($"{key}-create"), number =>
        {
            var order = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, number,
                new(party, account, CashCurrency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30),
                new(CompanyA, CashCurrency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2), T0);
            var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
            var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
            var product = new ProductSnapshot(Product, "7", "GDC-001", "Sentetik bant", Day, binding, binding, binding);
            for (var i = 0; i < lines; i++)
            {
                order.AddLine(order.Version, new(Guid.NewGuid(), product, unit, quantity, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture),
                    Day.AddDays(3), Commercial: SalesOrderDraft.WithDiscountLimitCheck(new(price, KgUnit, null), SalesDiscountLimit.Undefined, run.Actor, T0),
                    Tax: PhysicalClosureTax()), T0);
            }

            return order;
        });
        var exceptions = stored.Draft.Lines.Select(line => new LineDiscountExceptionApprovalInput(line.Id, "SENTETIK fiyat")).ToList();
        var priced = await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope($"{key}-price", "SENTETIK-price-checker"),
            Hash($"{key}-price"), SalesDraftCommands.ApproveDiscountExceptionsV1, stored.Draft.Id, (order, now) =>
            { order.ApproveDiscountExceptions(order.Version, exceptions, "SENTETIK-price-checker", now); return null; },
            new("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"), _ => Task.CompletedTask,
            default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection);
        var submitted = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-submit"), Hash($"{key}-submit"),
            SalesDraftCommands.SubmitV1, stored.Draft.Id, (value, now) => value.Submit(priced!.Draft.Version, run.Actor, now), Submitted);
        return (await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-approve", "SENTETIK-order-checker"),
            Hash($"{key}-approve"), SalesDraftCommands.ApproveV1, stored.Draft.Id,
            (value, now) => value.Approve(submitted!.Draft.Version, "SENTETIK-order-checker", now), Approved))!.Draft;
    }

    private static async Task<Guid> CashReceipt(Run run, SalesOrderDraft order, string amount, bool pendingCash = false)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(new AuditEventCollector(), company)).Options, company);
        var source = Guid.NewGuid(); var treasury = Guid.NewGuid(); var at = TimeProvider.System.GetUtcNow();
        db.ReceiptDrafts.Add(new() { Id = source, CompanyId = CompanyA, Version = 1, PartyId = order.Header.PartyId,
            CompanyAccountId = order.Header.CompanyAccountId, CurrencyId = CashCurrency, TreasuryAccountId = treasury,
            AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day,
            Stage = ReceiptStages.Recorded, RecordedAtUtc = at, RecordedBy = run.Actor, CreatedAtUtc = at, CreatedBy = run.Actor,
            UpdatedAtUtc = at, UpdatedBy = run.Actor, TreasuryKind = pendingCash ? TreasuryKinds.Cash : TreasuryKinds.Bank,
            ApprovalStatus = pendingCash ? ReceiptApprovalStatuses.Pending : null });
        db.MoneyEvents.Add(new() { Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = source, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
            PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId, CurrencyId = CashCurrency,
            TreasuryAccountId = treasury, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = Day,
            RecordedAtUtc = at, RecordedBy = run.Actor, CorrelationId = run.Correlation,
            TreasuryKind = pendingCash ? TreasuryKinds.Cash : TreasuryKinds.Bank });
        await db.SaveChangesAsync();
        return source;
    }
}
