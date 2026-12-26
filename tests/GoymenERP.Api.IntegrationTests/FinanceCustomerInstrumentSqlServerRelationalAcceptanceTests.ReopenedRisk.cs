using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-e3c against a REAL SQL Server. SINAN-CEVAP 7696971544 item 1 ("Evet, aynı kural"): an opening cheque whose receivable the
/// opening closed and that bounces live re-opens ONE open item; every collection allocated to that item lowers the cheque's
/// documentary risk and covering part by the same amount, the full collection settles the cheque (a recorded step 4 -> 10, out
/// of the risk, audited in the same save) and a release steps it back to Bounced with its risk. SINAN-CEVAP 7697199223 item 3
/// ("Açık alacakla sınırla"): a plain live bounced cheque (no item of its own) counts at most the account's open receivable,
/// so the customer's payments lower it. SENTETIK owner ports and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Collections_on_a_reopened_opening_receivable_lower_then_settle_its_bounced_cheques_risk_and_a_release_restores_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cheque = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-RISK-1", "100.00");
        await DishonourAsync(run, owners, cheque, new DateOnly(2026, 12, 1), "reopen-risk-bounce");
        var itemId = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId = @i AND SourceKind = @k",
            ("@i", cheque), ("@k", FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable));
        Assert.Equal("4|2", await InstrumentAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        // A receipt of 40 allocated to the re-opened item: risk 60, documentary and covering (the golden number).
        var first = await CollectAsync(run, owners, "SENTETIK-AC-TAHSIL-1", "40.00", "reopen-risk-1");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, first, itemId, "1", "40.00", "reopen-risk-1", new DateOnly(2026, 12, 6))).Outcome);
        Assert.Equal("4|2", await InstrumentAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: 60m, documentary: 60m);
        var partial = await RiskViewAsync(run, owners);
        Assert.Equal((1, "60.00"), (partial.Dishonoured.Count, partial.Dishonoured.Amount.Money!.Amount));
        // The dated view deducts the collection from its economic date on; before the dishonour the cheque was in the portfolio.
        Assert.Equal((1, "100.00"), ((await RiskViewAsync(run, owners, new DateOnly(2026, 12, 5))).Dishonoured.Count,
            (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 5))).Dishonoured.Amount.Money!.Amount));
        Assert.Equal("60.00", (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 6))).Dishonoured.Amount.Money!.Amount);
        Assert.Equal(0, (await RiskViewAsync(run, owners, new DateOnly(2026, 11, 30))).Dishonoured.Count);

        // Allocating the remaining 60 settles the cheque: one step 4 -> 10 on its next version, out of the risk, audited.
        var second = await CollectAsync(run, owners, "SENTETIK-AC-TAHSIL-2", "60.00", "reopen-risk-2");
        var full = await AllocateAsync(run, second, itemId, "2", "60.00", "reopen-risk-2", new DateOnly(2026, 12, 8));
        Assert.Equal(CommandOutcome.Succeeded, full.Outcome);
        Assert.Equal("10|3", await InstrumentAsync(run, cheque));
        Assert.Equal("1>4|2;4>10|3", await MovementsAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: null, documentary: null);
        Assert.Equal(0, (await RiskViewAsync(run, owners)).Dishonoured.Count);
        Assert.Equal(0, (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 8))).Dishonoured.Count);
        Assert.Equal("System|finance.dishonoured-instrument-link|Settle|2|3|1", await run.ScalarAsync<string>("""
            SELECT CONCAT(e.ActorType, '|', e.ActorId, '|', e.Operation, '|', e.EntityVersionBefore, '|', e.EntityVersionAfter, '|',
                IIF(e.CorrelationId COLLATE DATABASE_DEFAULT = a.CorrelationId COLLATE DATABASE_DEFAULT, 1, 0))
            FROM audit.AuditEvents e JOIN audit.AuditEvents a ON a.EntityId = @allocation
            WHERE e.EventType = 'finance.customer-instrument.dishonoured-settled.v1' AND e.EntityId = @instrument
            """, ("@allocation", full.Resource!.Id.ToString("D")), ("@instrument", cheque.ToString("D"))));

        // Releasing the second allocation re-opens 60 on the item and steps the cheque back to Bounced (not its opening status).
        await using (var allocation = run.Allocations(CompanyA))
        {
            var released = await allocation.Service.ReleaseAsync(allocation.Context, Key("reopen-risk-release"),
                new ReleaseFinanceAllocationRequest(full.Resource!.Id, "1", "3", "SENTETIK yanlış dağıtım", new DateOnly(2026, 12, 10)),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        }

        Assert.Equal("4|4", await InstrumentAsync(run, cheque));
        Assert.Equal("1>4|2;4>10|3;10>4|4", await MovementsAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: 60m, documentary: 60m);
        Assert.Equal("60.00", (await RiskViewAsync(run, owners)).Dishonoured.Amount.Money!.Amount);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.customer-instrument.dishonoured-reopened.v1' AND EntityId = @i",
            ("@i", cheque.ToString("D"))));

        // The write guard accepts the step only from the save step that read the item; the database admits 10 only for an
        // instrument whose receivable a linked item carries (never a live instrument with no opening status).
        await using (var direct = run.Context(CompanyA))
        {
            var row = direct.CustomerInstruments.Single(instrument => instrument.Id == cheque);
            row.Status = (int)CustomerInstrumentStatus.DishonouredSettled;
            row.Version++;
            await Assert.ThrowsAsync<InvalidOperationException>(() => direct.SaveChangesAsync());
        }

        var live = await run.ReceiveAsync(owners, Receive(owners) with { SerialNumber = "SENTETIK-CANLI-1" });
        await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstruments SET [Status] = 10 WHERE Id = @i; SELECT 1", ("@i", live.Id)));
    }

    [SqlServerFact]
    public async Task A_collection_on_one_companys_reopened_receivable_never_steps_another_companys_cheque_and_the_migration_Down_refuses_while_settled()
    {
        await using var run = await Run.StartAsync();
        var a = Owners.For(CompanyA);
        var b = Owners.For(CompanyB) with { Party = a.Party, Account = a.Account };
        await run.SeedApprovedBankAccountAsync(a);
        var chequeA = await SeedOpeningChequeAsync(run, a, "SENTETIK-ACILIS-SIRKET-1", "100.00");
        var chequeB = await SeedOpeningChequeAsync(run, b, "SENTETIK-ACILIS-SIRKET-1", "100.00");
        await DishonourAsync(run, a, chequeA, new DateOnly(2026, 12, 1), "reopen-company-a");
        await using (var clerk = run.Instruments(CompanyB, b))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("reopen-company-b"),
                new CustomerInstrumentStatusChangeRequest(chequeB, "1", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 12, 1), null, null), CancellationToken.None)).Outcome);
        }

        // The migration's forward-fix Down guard passes while no such instrument is settled.
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations.AddReopenedReceivableInstrumentSettlement()
                .DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));
        var itemA = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId = @i", ("@i", chequeA));
        var receipt = await CollectAsync(run, a, "SENTETIK-SIRKET-TAHSIL", "100.00", "reopen-company-collect");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, receipt, itemA, "1", "100.00", "reopen-company-allocate", new DateOnly(2026, 12, 6))).Outcome);

        Assert.Equal("10|3", await InstrumentAsync(run, chequeA));
        Assert.Equal("4|2", await InstrumentAsync(run, chequeB));
        // ... and refuses (52578) while one is: the settled instrument stays.
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52578, refused.Number);
        Assert.Equal("10|3", await InstrumentAsync(run, chequeA));
        await using var read = run.Context(CompanyB);
        var company = new CompanyContext();
        company.Set(CompanyB);
        var risk = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(b.Party, b.Account);
        Assert.Equal([100.00m], risk.OpenReceivables.Amounts.Select(amount => amount.Amount));
        Assert.Equal([100.00m], risk.DocumentaryRisk!.Amounts.Select(amount => amount.Amount));
        Assert.Equal([100.00m], risk.DocumentaryRiskCovering!.Amounts.Select(amount => amount.Amount));
    }

    [SqlServerFact]
    public async Task A_plain_live_bounced_cheque_counts_at_most_the_open_receivable_and_falls_as_the_customer_pays()
    {
        // SINAN-CEVAP 7697199223 item 3: invoice 100 + bounced cheque 100 -> risk 100; the customer pays 30 -> 70.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var invoice = await SeedOpeningInvoiceAsync(run, owners, "100.00");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-CANLI-KARSILIKSIZ-1", Money = new MoneyText("100.00", Currency),
        });
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "plain-bounce");
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @i", ("@i", bounced.Id)));
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        var payment = await CollectAsync(run, owners, "SENTETIK-CANLI-TAHSIL-1", "30.00", "plain-pay");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, payment, invoice, "1", "30.00", "plain-pay", new DateOnly(2026, 12, 6))).Outcome);

        await AssertRiskAsync(run, owners, receivable: 70m, documentary: 70m);
        // No status step: the bounced cheque stays bounced, whatever its capped amount.
        Assert.Equal("4|2", await InstrumentAsync(run, bounced.Id));
    }

    [SqlServerFact]
    public async Task The_credit_panel_shows_the_same_capped_documentary_risk_as_the_sales_risk_as_the_customer_pays()
    {
        // SINAN-CEVAP 7699654748: one rule for both — invoice 100 + live bounced cheque 100 -> 100 and 100; pay 30 -> 70 and 70.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var invoice = await SeedOpeningInvoiceAsync(run, owners, "100.00");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-PANEL-KARSILIKSIZ-1", Money = new MoneyText("100.00", Currency),
        });
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "panel-bounce");
        Assert.Equal((100m, 100m), await PanelAndSalesDocumentaryAsync(run, owners));

        var payment = await CollectAsync(run, owners, "SENTETIK-PANEL-TAHSIL-1", "30.00", "panel-pay");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, payment, invoice, "1", "30.00", "panel-pay", new DateOnly(2026, 12, 6))).Outcome);

        Assert.Equal((70m, 70m), await PanelAndSalesDocumentaryAsync(run, owners));
    }

    [SqlServerFact]
    public async Task The_dated_risk_view_keeps_a_live_bounced_cheques_face_value_and_flags_it_only_while_one_is_shown()
    {
        // SINAN-CEVAP 7699654748 (#1365 review B P2-2): a view of a day before today applies no open-receivable cap and says so
        // only when such a cheque is shown; a view of today or later caps it like the Sales risk and needs no note.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await SeedOpeningInvoiceAsync(run, owners, "30.00");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-NOT-KARSILIKSIZ-1", Money = new MoneyText("100.00", Currency),
        });
        Assert.False(await UncappedAsync(run, owners, new DateOnly(2026, 12, 10)));
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "note-bounce");

        // The Sales risk caps it at the open receivable (30); a past day's view shows 100 and the flag.
        await AssertRiskAsync(run, owners, receivable: 30m, documentary: 30m);
        Assert.Equal("100.00", (await RiskViewAsync(run, owners, new DateOnly(2026, 12, 10))).Dishonoured.Amount.Money!.Amount);
        Assert.True(await UncappedAsync(run, owners, new DateOnly(2026, 12, 10)));
        // Today or later (a far day, always after the business day of the clock): 30, as in the Sales risk, and no note.
        Assert.Equal("30.00", (await RiskViewAsync(run, owners, new DateOnly(2099, 12, 31))).Dishonoured.Amount.Money!.Amount);
        Assert.False(await UncappedAsync(run, owners, new DateOnly(2099, 12, 31)));
        // Before the dishonour day the cheque was in the portfolio: no note.
        Assert.False(await UncappedAsync(run, owners, new DateOnly(2026, 12, 1)));

        // SINAN-CEVAP 7711195449: an opening cheque dishonoured live is linked to its own re-opened item; a past day shows its
        // dated remaining (100, unchanged) without the pool, so the note is raised for it too; today's view needs none.
        var linked = Owners.For(CompanyA);
        var opening = await SeedOpeningChequeAsync(run, linked, "SENTETIK-NOT-ACILIS-1", "100.00");
        await DishonourAsync(run, linked, opening, new DateOnly(2026, 12, 1), "note-opening-bounce");
        Assert.Equal("100.00", (await RiskViewAsync(run, linked, new DateOnly(2026, 12, 10))).Dishonoured.Amount.Money!.Amount);
        Assert.True(await UncappedAsync(run, linked, new DateOnly(2026, 12, 10)));
        Assert.Equal("100.00", (await RiskViewAsync(run, linked, new DateOnly(2099, 12, 31))).Dishonoured.Amount.Money!.Amount);
        Assert.False(await UncappedAsync(run, linked, new DateOnly(2099, 12, 31)));
        Assert.False(await UncappedAsync(run, linked, new DateOnly(2026, 11, 30)));
    }

    [SqlServerFact]
    public async Task An_opening_endorsed_cheque_bounced_live_settles_keeping_its_endorsee_and_a_release_steps_it_back()
    {
        // #1365 review A P3-3 / review B P1-1: opening status 7 (endorsed in Mikro), dishonoured live (7 -> 4, the endorsee
        // kept, ONE re-opened item); its full collection steps it to 10 with the endorsee (CK_CustomerInstruments_State admits
        // it), a release steps it back to 4. SINAN-CEVAP 7696971544 item 1.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var supplier = (Party: Guid.NewGuid(), Account: Guid.NewGuid());
        var cheque = await SeedOpeningEndorsedChequeAsync(run, owners, supplier, "SENTETIK-ACILIS-CIRO-1", "100.00");
        await using (var clerk = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("opening-endorsed-bounce"),
                new CustomerInstrumentStatusChangeRequest(cheque, "1", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 12, 1), null, null), CancellationToken.None)).Outcome);
        }

        Assert.Equal($"4|2|{supplier.Account:D}", await EndorsedInstrumentAsync(run, cheque));
        var itemId = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpenItems WHERE SourceId = @i AND SourceKind = @k",
            ("@i", cheque), ("@k", FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable));
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        var receipt = await CollectAsync(run, owners, "SENTETIK-CIRO-TAHSIL-1", "100.00", "opening-endorsed-pay");
        var full = await AllocateAsync(run, receipt, itemId, "1", "100.00", "opening-endorsed-pay", new DateOnly(2026, 12, 6));
        Assert.Equal(CommandOutcome.Succeeded, full.Outcome);
        Assert.Equal($"10|3|{supplier.Account:D}", await EndorsedInstrumentAsync(run, cheque));
        Assert.Equal("7>4|2;4>10|3", await MovementsAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: null, documentary: null);

        await using (var allocation = run.Allocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await allocation.Service.ReleaseAsync(allocation.Context,
                Key("opening-endorsed-release"), new ReleaseFinanceAllocationRequest(full.Resource!.Id, "1", "2",
                    "SENTETIK yanlış dağıtım", new DateOnly(2026, 12, 8)), CancellationToken.None)).Outcome);
        }

        Assert.Equal($"4|4|{supplier.Account:D}", await EndorsedInstrumentAsync(run, cheque));
        Assert.Equal("7>4|2;4>10|3;10>4|4", await MovementsAsync(run, cheque));
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);
    }

    private static Task<string> EndorsedInstrumentAsync(Run run, Guid instrument) => run.ScalarAsync<string>(
        "SELECT CONCAT([Status], '|', Version, '|', LOWER(CONVERT(char(36), EndorseeCompanyAccountId))) "
        + "FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument));

    /// <summary>A SENTETIK opening cheque endorsed in Mikro before the opening (opening status 7, its endorsee named).</summary>
    private static async Task<Guid> SeedOpeningEndorsedChequeAsync(Run run, Owners owners, (Guid Party, Guid Account) supplier,
        string serial, string amount)
    {
        await using var db = run.Context(owners.Company);
        var now = DateTimeOffset.UtcNow;
        var openingDay = new DateOnly(2026, 9, 1);
        var row = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = owners.Company, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Endorsed, PartyId = owners.Party, CompanyAccountId = owners.Account,
            SerialNumber = serial, Drawer = "SENTETIK Keşideci", BankName = "SENTETIK Banka", BranchName = "SENTETIK Şube",
            DueOn = new DateOnly(2026, 11, 15), ReceivedOn = new DateOnly(2026, 8, 15), CurrencyId = Currency, AmountText = amount,
            ProfileId = ProfileId.ToString(), ProfileVersion = "1", StatusChangedOn = openingDay, OpeningOn = openingDay,
            OpeningStatus = (int)CustomerInstrumentStatus.Endorsed, EndorseePartyId = supplier.Party,
            EndorseeCompanyAccountId = supplier.Account, ReceivedBy = "SENTETIK-onaylayan", ReceivedAtUtc = now,
            UpdatedBy = "SENTETIK-onaylayan", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(row);
        db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = owners.Company, InstrumentId = row.Id, Version = 1, FromStatus = null,
            // The opening movement names no endorsee (CK_CustomerInstrumentMovements_Endorsee: only 1 -> 7 and 7 -> 4/5 do).
            ToStatus = row.Status, OccurredOn = openingDay, Note = "SENTETIK açılış (cirolu)", RecordedBy = "SENTETIK-onaylayan",
            RecordedAtUtc = now, CorrelationId = "SENTETIK-acilis",
        });
        await db.SaveChangesAsync();
        return row.Id;
    }

    [SqlServerFact]
    public async Task A_covering_portfolio_cheque_takes_its_receivable_out_of_a_live_bounced_cheques_risk_in_the_sales_risk()
    {
        // SINAN-CEVAP 7704604342 item 1 golden: invoice 100, live bounced cheque 100, portfolio cheque 100 -> documentary 100
        // (it was 200). Sales: max(0, 100 − covering 100) + 100 = 100 — the portfolio cheque is deducted once.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await SeedOpeningInvoiceAsync(run, owners, "100.00");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-HAVUZ-KARSILIKSIZ-1", Money = new MoneyText("100.00", Currency),
        });
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "pool-bounce");
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-HAVUZ-PORTFOY-1", Money = new MoneyText("100.00", Currency),
        });
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);
        Assert.Equal("4|2", await InstrumentAsync(run, bounced.Id));
    }

    [SqlServerFact]
    public async Task An_unallocated_payment_does_not_lower_a_live_bounced_cheques_cap_and_the_risk_counts_it_once()
    {
        // SINAN-CEVAP 7697199223 item 3 pin (#1365 follow-up): invoice 100, unallocated payment 30, live bounced cheque 100 ->
        // documentary 100 (the pool is the open items; the payment is the balance deduction). Sales: max(0, 100 − 30 − 100) +
        // 100 = 100.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await SeedOpeningInvoiceAsync(run, owners, "100.00");
        await CollectAsync(run, owners, "SENTETIK-DAGITILMAMIS-1", "30.00", "unallocated-pay");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-DAGITILMAMIS-KARSILIKSIZ-1", Money = new MoneyText("100.00", Currency),
        });
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "unallocated-bounce");

        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);
        await using var read = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var risk = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        Assert.Equal([30.00m], risk.BalanceDeductions!.Amounts.Select(amount => amount.Amount));
    }

    [SqlServerFact]
    public async Task A_covering_portfolio_cheque_takes_its_receivable_out_of_an_opening_KarsiliksizEvrak_cheques_risk_today()
    {
        // SINAN-CEVAP 7708109041 golden: KarsiliksizEvrak item 100, its opening bounced cheque 100, a portfolio cheque 100 ->
        // documentary 100 (it was 200), in the Sales risk and in today's risk view; a past day's view keeps the dated 100.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cheque = await SeedOpeningBouncedChequeAsync(run, owners, "SENTETIK-KE-HAVUZ-1", "100.00");
        await SeedDishonouredItemAsync(run, owners, "100.00", cheque);
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-KE-HAVUZ-PORTFOY-1", Money = new MoneyText("100.00", Currency),
        });
        await AssertRiskAsync(run, owners, receivable: 100m, documentary: 100m);

        var today = await RiskViewAsync(run, owners, new DateOnly(2099, 12, 31));
        Assert.Equal((0, "0.00"), (today.Dishonoured.Count, today.Dishonoured.Amount.Money!.Amount));
        Assert.Equal((1, "100.00"), (today.OpenExposure.Count, today.OpenExposure.Amount.Money!.Amount));
        var past = await RiskViewAsync(run, owners, new DateOnly(2026, 12, 10));
        Assert.Equal((1, "100.00"), (past.Dishonoured.Count, past.Dishonoured.Amount.Money!.Amount));
        // The pool changes no status: the cheque stays bounced until its item is collected.
        Assert.Equal("4|1", await InstrumentAsync(run, cheque));
    }

    [SqlServerFact]
    public async Task A_portfolio_cheque_never_covers_a_reopened_receivable_a_balance_transfer_moved_to_another_customer()
    {
        // #1384 review A P2-1, SINAN-CEVAP 7709839625 item 1 ("Karşılanmasın, risk tam kalsın"): the opening cheque bounced
        // (re-opened 100), the balance transfer moved that receivable to the successor; a portfolio cheque the old account
        // received afterwards does not cover it: the old account's documentary risk is 100 + 100 = 200, not 100.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var opening = await SeedOpeningChequeAsync(run, owners, "SENTETIK-ACILIS-DEVIR-HAVUZ-1", "100.00");
        await DishonourAsync(run, owners, opening, new DateOnly(2026, 9, 25), "devir-havuz-bounce");
        await TransferAsync(run, owners, "devir-havuz");
        await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-DEVIR-HAVUZ-PORTFOY-1", Money = new MoneyText("100.00", Currency),
        });

        await AssertRiskAsync(run, owners, receivable: null, documentary: 200m);
    }

    private static async Task<bool> UncappedAsync(Run run, Owners owners, DateOnly asOf)
    {
        await using var reader = run.Instruments(CompanyA, owners);
        var view = await reader.Service.RiskAuthorizedAsync(reader.Context,
            new CustomerInstrumentRiskRequest(asOf, owners.Party, owners.Account), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, view.Outcome);
        return view.Resource!.UncappedDishonoured;
    }

    private static async Task<(decimal Panel, decimal Sales)> PanelAndSalesDocumentaryAsync(Run run, Owners owners)
    {
        await using var read = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var sales = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(owners.Party, owners.Account);
        var panel = await new FinancePartyCreditPanelService(read, company, new FixedCurrentUser(run.Actor, CompanyA),
                new SyntheticPermissions(), new SyntheticParty(owners), new UnavailableCatalog(), TimeProvider.System)
            .GetAsync(new FinanceContext(CompanyA, run.Actor, "p2e3c-panel", null), owners.Party, owners.Account,
                CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, panel.Outcome);
        var shown = Assert.Single(panel.Resource!.DocumentaryRisk.Amounts);
        Assert.Equal(Currency, shown.CurrencyId);
        return (decimal.Parse(shown.Amount, System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(sales.DocumentaryRisk!.Amounts).Amount);
    }

    /// <summary>SENTETIK: no Settings collateral catalog (the panel's documentary figure does not need it).</summary>
    private sealed class UnavailableCatalog : IFinanceCollateralTypeCatalogReader
    {
        public Task<FinanceCollateralTypeCatalogAnswer> ListAsync(Guid companyId, DateOnly asOf, CancellationToken cancellationToken) =>
            Task.FromResult(FinanceCollateralTypeCatalogAnswer.NotAvailable);
    }

    private static Task<string> MovementsAsync(Run run, Guid instrument) => run.ScalarAsync<string>(
        "SELECT STRING_AGG(CONCAT(FromStatus, '>', ToStatus, '|', Version), ';') WITHIN GROUP (ORDER BY Version) "
        + "FROM finance.CustomerInstrumentMovements WHERE InstrumentId = @i AND FromStatus IS NOT NULL", ("@i", instrument));

    /// <summary>A SENTETIK opening receivable invoice (P2-e, a kind the Sales risk counts), as the opening batch writes it.</summary>
    private static async Task<Guid> SeedOpeningInvoiceAsync(Run run, Owners owners, string amount)
    {
        await using var db = run.Context(owners.Company);
        var now = DateTimeOffset.UtcNow;
        var receiptId = Guid.NewGuid();
        db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = receiptId, CompanyId = owners.Company, SourceKind = "opening.open-item-batch.v1", SourceVersion = "v1",
            SourceChecksum = new string('d', 64), IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            PayloadHash = new string('d', 64), ActorId = "SENTETIK", ResultJson = "{}", CorrelationId = "SENTETIK", AdmittedAtUtc = now,
        });
        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = owners.Company, SourceKind = FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "v1", SourceBatchId = receiptId, SourceBatchVersion = "v1", SourceBatchChecksum = new string('d', 64),
            PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Currency, OriginalAmountText = amount,
            OutstandingAmountText = amount, EconomicDate = new DateOnly(2026, 11, 1), LedgerOn = new DateOnly(2026, 11, 30),
            OpeningCutoffOn = new DateOnly(2026, 11, 30), DueOn = new DateOnly(2026, 11, 30),
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK",
            UpdatedAtUtc = now,
        };
        db.OpenItems.Add(item);
        await db.SaveChangesAsync();
        return item.Id;
    }
}
