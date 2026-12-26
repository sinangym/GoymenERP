using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-e (YOL-D51, YOL-D52, YOL-D55, YOL-D81, FNS-D23) against a REAL SQL Server: the open receivables and payables opening
/// batches on Finance's own migrations over the host's migrated and seeded database, with Audit's real save interceptor. The
/// Cari code answer, the Settings currency candidates, the Settings opening period and the fresh authority are ISOLATED
/// SYNTHETIC ports: no grant is implied, so these tests prove the store, its constraints and its rules, not a user outcome.
/// Every code, name, amount and currency below is SENTETIK / NOT_ENV test data. An opening open item moves no money.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";
    private const string OtherPreparer = "SENTETIK-hazirlayan-2";
    private const string SecondApprover = "SENTETIK-onaylayan-2";
    private const int DownGuardNumber = 52548;
    private const string Header =
        "sourceSystem,sourceId,partyCode,kalemTuru,documentNumber,documentDate,dueOn,currencyCode,originalAmount,outstandingAmount,faturaKuru,tlKarsiligi";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    // YOL-D105: a TL item is known by the Settings TL identity, so the fake candidates answer TRY with it.
    private static readonly Guid Try = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Eur = Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c02");
    private static readonly DateOnly OpeningCutoff = new(2026, 12, 31);

    [SqlServerFact]
    public async Task Open_item_opening_batches_record_receivables_and_payables_once_in_their_own_currency_and_aging_sees_them()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000201", "SENTETIK ALFA TICARET", salesCode: "120.01.SNT201", isCustomer: true);
        var supplier = run.Party("CAR-000202", "SENTETIK BETA TEDARIK", purchaseCode: "320.01.SNT202", isSupplier: true);
        run.Party("CAR-000203", "SENTETIK PASIF", salesCode: "120.01.SNT203", isCustomer: true, accountActive: false);

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var refused = Csv(
                "MIKRO,R-1,320.01.SNT202,Fatura,F-1,2026-11-01,,TRY,10,10,,",
                "MIKRO,R-2,120.01.SNT203,Fatura,F-2,2026-11-01,,TRY,10,10,,",
                "MIKRO,R-3,120.01.SNT201,Iade,F-3,2026-11-01,,TRY,10,10,,",
                "MIKRO,R-4,120.01.SNT201,Fatura,F-4,2026-13-01,,GBP,10,20,,",
                "MIKRO,R-4,120.01.SNT201,Fatura,F-5,2026-11-01,,TRY,-1,0,,",
                "MIKRO,R-6,CAR-000202,Fatura,F-6,2026-11-01,,TRY,10,10,,",
                "MIKRO,R-7,120.01.SNT201,Fatura,F-7,2026-11-01,,TRY,10,10,1.5,15",
                "MIKRO,R-8,120.01.SNT201,Fatura,F-8,2026-11-01,,EUR,10,10,,350",
                "MIKRO,R-9,120.01.SNT201,Fatura,F-9,2026-11-01,,EUR,10,10,abc,1e3",
                "MİKRO,R-10,120.01.SNT201,Fatura,F-10,2026-11-01,,TRY,10,10,,");
            var bad = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-hatali.csv", refused,
                default);
            Assert.Equal([
                    (2, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyUnknown),
                    (3, "partyCode", FinanceOpenItemOpeningBatchCodesV1.AccountInactive),
                    (4, "kalemTuru", FinanceOpenItemOpeningBatchCodesV1.ValueInvalid),
                    (5, "currencyCode", FinanceOpenItemOpeningBatchCodesV1.CurrencyUnknown),
                    (5, "documentDate", FinanceOpenItemOpeningBatchCodesV1.DateInvalid),
                    (5, "outstandingAmount", FinanceOpenItemOpeningBatchCodesV1.OutstandingAboveOriginal),
                    (6, "originalAmount", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid),
                    (6, "outstandingAmount", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid),
                    (6, "sourceId", FinanceOpenItemOpeningBatchCodesV1.Duplicate),
                    (7, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyRoleMissing),
                    // YOL-D103/YOL-D105: a TL item carries no rate or TL value, a foreign-currency item needs both, in exact form.
                    (8, "faturaKuru", FinanceOpenItemOpeningBatchCodesV1.LiraValueNotAllowed),
                    (8, "tlKarsiligi", FinanceOpenItemOpeningBatchCodesV1.LiraValueNotAllowed),
                    (9, "faturaKuru", FinanceOpenItemOpeningBatchCodesV1.Required),
                    (10, "faturaKuru", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid),
                    (10, "tlKarsiligi", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid),
                    (11, "sourceSystem", FinanceOpenItemOpeningBatchCodesV1.SourceSystemNotAscii)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.SubmitAsync(
                FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-hatali.csv", refused, bad.ContentSha256, scope.Context,
                Key("bad"), default))).Status);
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.KindInvalid), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.PreviewAsync("customer-credit-limits", "SENTETIK.csv", refused, default))));
        }

        var receivables = Csv(
            "MIKRO,A-1,120.01.SNT201,Fatura,SNT-F-001,2026-11-20,2027-01-15,TRY,1000.00,400.25,,",
            "MIKRO,A-2,CAR-000201,Fatura,SNT-F-002,2026-12-10,2027-02-10,EUR,500,500,35.1234,17561.69",
            "MIKRO,A-3,120.01.SNT201,Avans,SNT-AV-001,2026-12-01,,TRY,300,300,,");
        var receipts = await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, receivables, "a",
            preview =>
            {
                Assert.Empty(preview.Issues);
                Assert.Equal([("Avans", "TRY", 1, "300"), ("Fatura", "EUR", 1, "500"), ("Fatura", "TRY", 1, "400.25")],
                    preview.Totals.Select(total => (total.ItemKind, total.CurrencyCode, total.Lines, total.TotalOutstanding)));
                // YOL-D105, FNS-D164: 500 x 35.1234 = 17561.70 is the ERP's TL value; Mikro's 17561.69 only warns.
                Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.MatchedBySalesCode),
                        (3, FinanceOpenItemOpeningBatchCodesV1.FunctionalAmountDiffers), (4, FinanceOpenItemOpeningBatchCodesV1.MatchedBySalesCode)],
                    preview.Warnings.Select(warning => (warning.LineNumber, warning.Code)));
            });
        Assert.Equal((FinanceOpenItemOpeningBatchStatusesV1.Approved, 3, 3), (receipts.Batch.Status, receipts.AppliedLines, receipts.TotalLines));

        var payables = Csv(
            "MIKRO,B-1,320.01.SNT202,Fatura,SNT-AF-001,2026-10-05,2026-12-05,TRY,800,800,,",
            "MIKRO,B-2,CAR-000202,Avans,SNT-VA-001,2026-12-20,2027-01-01,TRY,200,200,,");
        var paid = await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, payables, "b",
            preview => Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.MatchedByPurchaseCode), (3, FinanceOpenItemOpeningBatchCodesV1.DueOnAdvance)],
                preview.Warnings.Select(warning => (warning.LineNumber, warning.Code))));
        Assert.Equal((2, 2), (paid.AppliedLines, paid.TotalLines));

        // One open item per line under one admission receipt per batch: the direction fixed by the template and the item kind,
        // the document date as the economic date, the line's own currency and exact text; a foreign-currency item keeps its own
        // invoice rate and the ERP's TL value (YOL-D103, YOL-D105), a TL item neither; the item starts at the open amount, the
        // document's amount stays on the line and in the audit event.
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE SourceKind = N'opening.open-item-batch.v1'"));
        Assert.Equal(
            "opening.customer-advance.v1|2|TRY|300|300|2026-12-01||||;"
            + "opening.payable-invoice.v1|2|TRY|800|800|2026-10-05|2026-12-05|||;"
            + "opening.receivable-invoice.v1|1|EUR|500|500|2026-12-10|2027-02-10|35.1234|17561.70|17561.69;"
            + "opening.receivable-invoice.v1|1|TRY|400.25|400.25|2026-11-20|2027-01-15|||;"
            + "opening.supplier-advance.v1|1|TRY|200|200|2026-12-20|2027-01-01|||",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(i.SourceKind, '|', i.Direction, '|', IIF(i.CurrencyId = @eur, 'EUR', 'TRY'), '|',
                    i.OriginalAmountText, '|', i.OutstandingAmountText, '|', CONVERT(char(10), i.EconomicDate, 23), '|',
                    CONVERT(char(10), i.DueOn, 23), '|', i.ExchangeRateText, '|', i.FunctionalAmountText, '|', l.MikroFunctionalAmountText COLLATE DATABASE_DEFAULT),
                    ';') WITHIN GROUP (ORDER BY i.SourceKind, IIF(i.CurrencyId = @eur, 0, 1))
                FROM finance.OpenItems i JOIN finance.OpenItemOpeningBatches b ON b.Id = i.SourceId AND b.ReceiptId = i.SourceBatchId
                JOIN finance.OpenItemOpeningBatchLines l ON l.CompanyId = i.CompanyId AND l.OpenItemId = i.Id
                WHERE i.Status = 1 AND i.CreatedBy = N'SENTETIK-onaylayan'
                """, ("@eur", Eur)));
        Assert.Equal(5, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%\"preparedBy\":\"SENTETIK-hazirlayan\"%'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item.opening-batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%\"documentAmount\":\"1000.00\"%'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));

        // The same source record and document never enter twice while the first batch holds them.
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var again = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-tekrar.csv",
                Csv("MIKRO,A-1,120.01.SNT201,Fatura,SNT-F-009,2026-11-20,,TRY,1,1,,", "MIKRO,A-9,CAR-000201,Fatura,SNT-F-002,2026-12-10,,EUR,1,1,2,2"),
                default);
            Assert.Equal([(2, "sourceId", FinanceOpenItemOpeningBatchCodesV1.SourceLoaded),
                    (3, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch)],
                again.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        // Aging and maturity read the opening items as of their economic date (the receivable direction: the customer's
        // invoices and the given supplier advance; the customer advance is a payable).
        await using (var scope = run.Open(CompanyA, Approver))
        {
            Assert.Equal(["400.25"], await run.AsOfAsync(scope, new DateOnly(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable));
            Assert.Equal(["200", "400.25", "500"], await run.AsOfAsync(scope, new DateOnly(2026, 12, 31), FinanceOpenItemDirectionV1.Receivable));
            Assert.Equal(["300", "800"], await run.AsOfAsync(scope, new DateOnly(2026, 12, 31), FinanceOpenItemDirectionV1.Payable));
            // The customer's sales risk counts the opening invoices in their own currency, less the opening customer advance
            // in the same currency (SAT-D486: 400.25 - 300); a supplier advance is not exposure.
            var risk = await new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company)
                .OpenReceivablesAsync(CompanyA, customer.PartyId, customer.CompanyAccountId, default);
            Assert.Equal(SalesPartyRiskFigureStateV1.Available, risk.State);
            Assert.Equal([(Eur, 500m), (Try, 100.25m)], risk.Amounts.OrderBy(amount => amount.CurrencyId == Try)
                .Select(amount => (amount.CurrencyId, amount.Amount)));
            var supplierRisk = await new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company)
                .OpenReceivablesAsync(CompanyA, supplier.PartyId, supplier.CompanyAccountId, default);
            Assert.Equal((SalesPartyRiskFigureStateV1.Available, 0), (supplierRisk.State, supplierRisk.Amounts.Count));

            // SAT-D492 on real SQL: the Sales risk port answers the gross receivables and, on their own, the balance deductions —
            // the customer's opening advance (TRY 300); for the supplier side, the open opening payable invoice (TRY 800, SAT-D490)
            // and never the supplier advance we gave (TRY 200, SAT-D494). Sales nets them in TL and floors at zero.
            var port = new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company);
            var answer = await port.ReadPartyRiskAsync(customer.PartyId, customer.CompanyAccountId);
            Assert.Equal([(Eur, 500m), (Try, 400.25m)], answer.OpenReceivables.Amounts.OrderBy(amount => amount.CurrencyId == Try)
                .Select(amount => (amount.CurrencyId, amount.Amount)));
            Assert.Equal((FinanceSalesPartyRiskReadPortV1.BalanceDeductionsSource, SalesPartyRiskFigureStateV1.Available),
                (answer.BalanceDeductions!.Source, answer.BalanceDeductions.State));
            Assert.Equal([(Try, 300m)], answer.BalanceDeductions.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
            var supplierAnswer = await port.ReadPartyRiskAsync(supplier.PartyId, supplier.CompanyAccountId);
            Assert.Empty(supplierAnswer.OpenReceivables.Amounts);
            Assert.Equal([(Try, 800m)], supplierAnswer.BalanceDeductions!.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
        }
    }

    [SqlServerFact]
    public async Task Open_item_opening_batch_needs_an_open_period_refuses_a_party_opening_balance_and_the_approver_excludes_a_blocked_line()
    {
        await using var run = await Run.StartAsync();
        var a = run.Party("CAR-000211", "SENTETIK DELTA", salesCode: "120.01.SNT211", isCustomer: true);
        var b = run.Party("CAR-000212", "SENTETIK EPSILON", salesCode: "120.01.SNT212", isCustomer: true);
        var c = run.Party("CAR-000213", "SENTETIK ZETA", salesCode: "120.01.SNT213", isCustomer: true);
        await run.SeedPartyOpeningBalanceAsync(c, Try);
        var file = Csv("MIKRO,D-1,120.01.SNT211,Fatura,SNT-F-1,2026-12-01,,TRY,700,700,,", "MIKRO,D-2,120.01.SNT212,Fatura,SNT-F-2,2026-12-01,,TRY,800,800,,");

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            // FNS-D23: the single-amount opening and the open items are never both recorded for an account and currency.
            var both = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-cift.csv",
                Csv("MIKRO,D-3,120.01.SNT213,Fatura,SNT-F-3,2026-12-01,,TRY,1,1,,", "MIKRO,D-4,120.01.SNT213,Fatura,SNT-F-4,2026-12-01,,EUR,1,1,2,2"),
                default);
            Assert.Equal([(2, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists)],
                both.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));

            // A closed opening period: preview still answers, nothing is submitted.
            run.Period = OpeningPeriodState.Closed;
            var preview = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK.csv", file, default);
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK.csv", file, preview.ContentSha256,
                    scope.Context, Key("closed"), default))));
            run.Period = OpeningPeriodState.Open;
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches"));
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, "s");

        var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = run.Open(CompanyA, Preparer))
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("self"), default))));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItemOpeningBatches SET Status = 3, DecidedBy = SubmittedBy, DecidedAtUtc = SYSDATETIMEOFFSET()"));

        // A party opening balance for account B appears after the approval's own re-check (a race): the line is not recorded.
        run.OnResolve(calls => calls == 2 ? run.SeedPartyOpeningBalanceAsync(b, Try) : Task.CompletedTask);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            run.Period = OpeningPeriodState.Closed;
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("closed"), default))));
            run.Period = OpeningPeriodState.Open;
            var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("approve"), default));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(3, FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((1, 0, FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists), (view.AppliedLines, view.ExcludedLines, view.ApplyFailureCode));
            var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
            Assert.Equal([(3, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists)],
                pending.Items.SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));
            var invalid = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceOpenItemOpeningLinesV1(view.Version, view.ContentSha256, [2, 3], "SENTETIK"), scope.Context, Key("x-bad"), default));
            Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.LineNotPending)], invalid.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        }

        await using (var scope = run.Open(CompanyA, SecondApprover))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            var done = await scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceOpenItemOpeningLinesV1(view.Version, view.ContentSha256, [3], "SENTETIK tek tutarla acildi"), scope.Context,
                Key("x"), default);
            Assert.Equal((1, 1, 1, null), (done.Result.AppliedLines, done.Result.TotalLines, done.Result.Batch.ExcludedLines,
                done.Result.Batch.ApplyFailureCode));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Equal([FinanceOpenItemOpeningLineStatesV1.Applied, FinanceOpenItemOpeningLineStatesV1.Excluded],
                (await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default)).Items.Select(line => line.State));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyAccountId = @a", ("@a", a.CompanyAccountId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyAccountId = @b", ("@b", b.CompanyAccountId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.open-item-opening-batch.lines-excluded.v1'"));
    }

    [SqlServerFact]
    public async Task The_line_exchange_migrations_Down_passes_with_only_lira_lines_and_refuses_while_a_line_carries_an_invoice_rate()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOpenItemOpeningLineExchange().DownOperations[0]).Sql;
        run.Party("CAR-000231", "SENTETIK TETA", purchaseCode: "320.01.SNT231", isSupplier: true);
        await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind,
            Csv("MIKRO,X-1,320.01.SNT231,Fatura,SNT-AF-31,2026-12-15,,TRY,50,50,,"), "x1");
        await run.ExecuteAsync(guard);

        await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind,
            Csv("MIKRO,X-2,320.01.SNT231,Fatura,SNT-AF-32,2026-12-15,,EUR,10.5,10.5,36.105,379.10"), "x2");
        Assert.Equal("36.105|379.10|379.10", await run.ScalarAsync<string>(
            "SELECT CONCAT(ExchangeRateText, '|', FunctionalAmountText, '|', MikroFunctionalAmountText) FROM finance.OpenItemOpeningBatchLines "
            + "WHERE SourceId = N'X-2'"));
        // A half-filled exchange row is refused by the database too (CK_OpenItemOpeningBatchLines_Exchange).
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItemOpeningBatchLines SET MikroFunctionalAmountText = NULL WHERE SourceId = N'X-2'"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52551, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines WHERE ExchangeRateText = '36.105'"));
    }

    [SqlServerFact]
    public async Task Open_item_opening_batch_rejection_releases_lines_other_company_sees_nothing_and_Down_refuses_while_a_batch_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOpenItemOpeningBatches().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        run.Party("CAR-000221", "SENTETIK ETA", purchaseCode: "320.01.SNT221", isSupplier: true);
        var file = Csv("MIKRO,E-1,320.01.SNT221,FazlaOdeme,SNT-OD-1,2026-12-15,,TRY,50,50,,");
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, file, "s");

        await using (var scope = run.Open(CompanyB, Approver))
        {
            Assert.Equal(404, (await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))).Status);
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
        }

        await using (var scope = run.Open(CompanyA, Approver))
        {
            var reject = new DecideFinanceOpenItemOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, null);
            Assert.Equal((400, FinanceOpenItemOpeningBatchCodesV1.ReasonRequired), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject, scope.Context, Key("r0"), default))));
            var rejected = await scope.Service.DecideAsync(submitted.BatchId, reject with { Reason = "SENTETIK duzeltilsin" }, scope.Context,
                Key("r1"), default);
            Assert.Equal((FinanceOpenItemOpeningBatchStatusesV1.Rejected, 0), (rejected.Result.Batch.Status, rejected.Result.AppliedLines));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.AlreadyDecided), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject with { ExpectedVersion = 2, Reason = "x" }, scope.Context, Key("r2"), default))));
        }

        // The rejected file's lines are released: the same file loads again under a new key; a rejection writes no receipt.
        var second = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, file, "s2");
        Assert.NotEqual(submitted.BatchId, second.BatchId);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemSourceBatches"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, refused.Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches"));
    }

    [SqlServerFact]
    public async Task A_dishonoured_instrument_opening_item_is_a_receivable_of_its_own_kind_counted_once_beside_its_opening_instrument()
    {
        // P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): KarsiliksizEvrak in the open receivables file.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddDishonouredInstrumentOpeningItems().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var customer = run.Party("CAR-000241", "SENTETIK KAPPA TICARET", salesCode: "120.01.SNT241", isCustomer: true);
        run.Party("CAR-000242", "SENTETIK LAMDA TEDARIK", purchaseCode: "320.01.SNT242", isSupplier: true);
        // The instrument opening's bounced cheques of the same customer (documentary risk only, no party row; SENTETIK).
        foreach (var (serial, amount) in new[] { ("SNT-CEK-077", "750.00"), ("SNT-CEK-079", "500.00"), ("SNT-CEK-080", "500.00") })
            await run.ExecuteAsync("""
            INSERT INTO finance.CustomerInstruments (Id, CompanyId, Version, Kind, [Status], PartyId, CompanyAccountId, SerialNumber,
                Drawer, BankName, DueOn, ReceivedOn, CurrencyId, AmountText, ProfileId, ProfileVersion, StatusChangedOn, OpeningOn,
                OpeningStatus, ReceivedBy, ReceivedAtUtc, UpdatedBy, UpdatedAtUtc)
            VALUES (NEWID(), @company, 1, 1, 4, @party, @account, @serial, N'SENTETIK KESIDECI', N'SENTETIK BANKA', '2026-11-20',
                '2026-10-01', @try, @amount, 'SENTETIK-profil', '1', '2026-11-20', '2026-12-31', 4, N'SENTETIK', SYSDATETIMEOFFSET(),
                N'SENTETIK', SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@party", customer.PartyId), ("@account", customer.CompanyAccountId), ("@try", Try),
                ("@serial", serial), ("@amount", amount));

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            // Receivables only; the dishonour / protest day is required as the due date.
            var payables = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, "SENTETIK-borc.csv",
                Csv("MIKRO,K-0,320.01.SNT242,KarsiliksizEvrak,SNT-CEK-001,2026-10-01,2026-11-20,TRY,10,10,,"), default);
            Assert.Equal([(2, "kalemTuru", FinanceOpenItemOpeningBatchCodesV1.ItemKindNotInTemplate)],
                payables.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Empty(payables.Totals);
            var undated = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-vadesiz.csv",
                Csv("MIKRO,K-1,120.01.SNT241,KarsiliksizEvrak,SNT-CEK-077,2026-10-01,,TRY,750,750,,"), default);
            Assert.Equal([(2, "dueOn", FinanceOpenItemOpeningBatchCodesV1.Required)],
                undated.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        var file = Csv(
            "MIKRO,K-1,120.01.SNT241,KarsiliksizEvrak,SNT-CEK-077,2026-10-01,2026-11-20,TRY,750.00,750.00,,",
            "MIKRO,K-2,CAR-000241,KarsiliksizEvrak,SNT-SEN-078,2026-09-15,2026-11-25,EUR,100,100,35,3500.00",
            "MIKRO,K-3,CAR-000241,Fatura,SNT-CEK-077,2026-11-01,2027-01-10,TRY,200,200,,",
            "MIKRO,K-4,CAR-000241,KarsiliksizEvrak,SNT-CEK-079,2026-10-05,2026-11-22,TRY,500,400,,",
            "MIKRO,K-5,CAR-000241,KarsiliksizEvrak,SNT-CEK-080,2026-10-06,2026-11-23,TRY,450,450,,");
        var applied = await run.SubmitAndApproveAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, file, "ke", preview =>
        {
            Assert.Empty(preview.Issues);
            Assert.Equal([("Fatura", "TRY", 1, "200"), ("KarsiliksizEvrak", "EUR", 1, "100"), ("KarsiliksizEvrak", "TRY", 3, "1600.00")],
                preview.Totals.Select(total => (total.ItemKind, total.CurrencyCode, total.Lines, total.TotalOutstanding)));
            // SINAN-CEVAP 7655514554 item 3: no opening bounced / protested instrument with this serial, or one whose amount or
            // currency differs from the line's document amount (500 instrument, 450 written), is only warned about; the line
            // loads unlinked. SINAN-CEVAP 7657376509 card 1 item 1: one partly paid before go-live (500 written, 400 open) links.
            Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.MatchedBySalesCode),
                    (3, FinanceOpenItemOpeningBatchCodesV1.OpeningInstrumentNotFound),
                    (6, FinanceOpenItemOpeningBatchCodesV1.OpeningInstrumentMismatch)],
                preview.Warnings.Select(warning => (warning.LineNumber, warning.Code)));
        });
        Assert.Equal((5, 5), (applied.AppliedLines, applied.TotalLines));
        // Item 1: only the exact matches (document amount = face value) are linked, once, to their instrument.
        Assert.Equal("K-1:SNT-CEK-077;K-4:SNT-CEK-079", await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(l.SourceId COLLATE DATABASE_DEFAULT, ':', i.SerialNumber COLLATE DATABASE_DEFAULT), ';')
                WITHIN GROUP (ORDER BY l.SourceId) FROM finance.OpenItemOpeningBatchLines l
            JOIN finance.CustomerInstruments i ON i.Id = l.LinkedInstrumentId
            """));

        // Its own source kind, the receivable direction, the dishonour day as due date, the invoice's exchange rules.
        Assert.Equal(
            "opening.dishonoured-instrument-receivable.v1|1|100|2026-11-25|35|3500.00;"
            + "opening.dishonoured-instrument-receivable.v1|1|400|2026-11-22||;"
            + "opening.dishonoured-instrument-receivable.v1|1|450|2026-11-23||;"
            + "opening.dishonoured-instrument-receivable.v1|1|750.00|2026-11-20||;"
            + "opening.receivable-invoice.v1|1|200|2027-01-10||",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(SourceKind, '|', Direction, '|', OutstandingAmountText, '|', CONVERT(char(10), DueOn, 23), '|',
                    ExchangeRateText, '|', FunctionalAmountText), ';') WITHIN GROUP (ORDER BY SourceKind, OutstandingAmountText)
                FROM finance.OpenItems WHERE PartyId = @party
                """, ("@party", customer.PartyId)));
        // The database holds the kind's facts too: a dishonoured instrument line keeps its due date and its own source kind,
        // and the source kind keeps the receivable direction.
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItemOpeningBatchLines SET DueOn = NULL WHERE SourceId = N'K-1'"));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItemOpeningBatchLines SET OpenItemSourceKind = 'opening.receivable-invoice.v1' WHERE SourceId = N'K-1'"));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpenItems SET Direction = 2 WHERE SourceKind = 'opening.dishonoured-instrument-receivable.v1'"));

        await using (var scope = run.Open(CompanyA, Approver))
        {
            // Aging reads it as an open receivable as of the opening.
            Assert.Equal(["100", "200", "400", "450", "750.00"], await run.AsOfAsync(scope, new DateOnly(2026, 12, 31), FinanceOpenItemDirectionV1.Receivable));
            // Counted once: the item is an open receivable; the opening bounced cheque is documentary risk and, its receivable
            // being open, in the covering part (Sales takes it out of the balance and adds it back after the floor).
            var answer = await new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company).ReadPartyRiskAsync(customer.PartyId,
                customer.CompanyAccountId);
            Assert.Equal([(Eur, 100m), (Try, 1800m)], answer.OpenReceivables.Amounts.OrderBy(amount => amount.CurrencyId == Try)
                .Select(amount => (amount.CurrencyId, amount.Amount)));
            // 077 whole (nothing collected), 079 only its open 400 (100 paid before go-live), the unlinked 080 whole: 1650.
            Assert.Equal([(Try, 1650m)], answer.DocumentaryRisk!.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
            Assert.Equal([(Try, 1650m)], answer.DocumentaryRiskCovering!.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52576, refused.Number);
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE SourceKind = 'opening.dishonoured-instrument-receivable.v1'"));
    }

    private static (int Status, string Code) Refusal(FinanceOpenItemOpeningBatchException exception) => (exception.Status, exception.Code);

    private static CommandMetadata Key(string key) => new($"SENTETIK-{key}");

    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes(Header + "\n" + string.Join("\n", lines) + "\n");

    [SqlServerFact]
    public async Task An_account_opening_is_recorded_once_from_either_side_two_approvers_race_to_one_decision_and_a_finished_replay_survives_the_period()
    {
        await using var run = await Run.StartAsync();
        var c = run.Party("CAR-000221", "SENTETIK ETA", salesCode: "120.01.SNT221", isCustomer: true);
        var d = run.Party("CAR-000222", "SENTETIK THETA", salesCode: "120.01.SNT222", isCustomer: true);
        var e = run.Party("CAR-000223", "SENTETIK IOTA", salesCode: "120.01.SNT223", isCustomer: true);

        // Review A/B P1: a submitted batch line already holds account C in TRY. SINAN-CEVAP 7560779188 (YOL-D52): a new
        // single-amount party opening is refused as closed in every currency, so the exclusion is proven on the approval of a
        // party balance proposed before the decision (seeded): in TRY only (here EUR is approved); after the batch approval
        // the recorded opening open item holds TRY (below).
        var submitted = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,R-1,120.01.SNT221,Fatura,SNT-F-21,2026-11-01,,TRY,900,900,,",
                "MIKRO,R-2,120.01.SNT223,Avans,SNT-A-23,2026-11-02,,TRY,1000,1000,,",
                "MIKRO,R-3,120.01.SNT223,Fatura,SNT-F-23,2026-11-03,,TRY,250.75,250.75,,"), "race");
        Assert.Equal(FinanceOpeningBalanceService.PartyTargetClosed, await run.ProposePartyOpeningAsync(c, Try, "c-try-1"));
        Assert.Equal(FinanceOpeningBalanceService.PartyTargetClosed, await run.ProposePartyOpeningAsync(c, Eur, "c-eur"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances WHERE TargetId = @a",
            ("@a", c.CompanyAccountId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceCommands"));
        await run.SeedPartyOpeningBalanceAsync(c, Eur);
        Assert.Null(await run.ApprovePartyOpeningAsync(c, Eur));

        // Two approvers decide the same version at once: one decision is stored, the other is refused, the lines enter once.
        var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using var first = run.Open(CompanyA, Approver);
        await using var second = run.Open(CompanyA, SecondApprover);
        var race = await Task.WhenAll(
            Attempt(() => first.Service.DecideAsync(submitted.BatchId, approve, first.Context, Key("race-1"), default)),
            Attempt(() => second.Service.DecideAsync(submitted.BatchId, approve, second.Context, Key("race-2"), default)));
        var winner = Assert.Single(race, attempt => attempt.Outcome is not null);
        var loser = Assert.Single(race, attempt => attempt.Refusal is not null);
        Assert.Equal(3, winner.Outcome!.Result.AppliedLines);
        Assert.Equal(409, loser.Refusal!.Status);
        Assert.Contains(loser.Refusal.Code, new[] { FinanceOpenItemOpeningBatchCodesV1.VersionConflict,
            FinanceOpenItemOpeningBatchCodesV1.AlreadyDecided, FinanceOpenItemOpeningBatchCodesV1.IdempotencyConflict });
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemOpeningBatchCommands WHERE CommandName = N'finance.open-item-opening-batch.decide' AND BatchId = @b", ("@b", submitted.BatchId)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @b", ("@b", submitted.BatchId)));
        Assert.Equal(FinanceOpeningBalanceService.PartyTargetClosed, await run.ProposePartyOpeningAsync(c, Try, "c-try-2"));
        await run.SeedPartyOpeningBalanceAsync(c, Try);
        Assert.Equal(FinanceOpeningBalanceService.OpeningOpenItemsExist, await run.ApprovePartyOpeningAsync(c, Try));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements m JOIN finance.OpeningBalances o ON o.Id = m.OpeningBalanceId "
            + "WHERE o.TargetId = @a AND o.CurrencyId = @c", ("@a", c.CompanyAccountId), ("@c", Try)));

        // Review B P2-1: the finished approval's replay is a replay even after the opening period closed.
        run.Period = OpeningPeriodState.Closed;
        var winnerScope = winner.Outcome.Result.Batch.DecidedBy == Approver ? first : second;
        var replay = await winnerScope.Service.DecideAsync(submitted.BatchId, approve, winnerScope.Context,
            Key(winnerScope == first ? "race-1" : "race-2"), default);
        Assert.Equal((true, 3), (replay.Replayed, replay.Result.AppliedLines));
        run.Period = OpeningPeriodState.Open;

        // Review A P2-1 (SAT-D486): an opening customer advance larger than the open invoice lowers the TRY risk to zero, never
        // below; the excess is not carried.
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var risk = await new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company)
                .OpenReceivablesAsync(CompanyA, e.PartyId, e.CompanyAccountId, default);
            Assert.Equal(SalesPartyRiskFigureStateV1.Available, risk.State);
            Assert.Equal([(Try, 0m)], risk.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
        }

        // The race the other way round: a party opening for D is proposed while D's batch is being submitted (seeded after the
        // submit, as if both checks passed). Neither side records: the balance's approval refuses on the live line, and the
        // batch's approval stops the line on the proposed balance.
        var dBatch = await run.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind,
            Csv("MIKRO,R-4,120.01.SNT222,Fatura,SNT-F-22,2026-11-04,,TRY,60,60,,"), "d");
        await run.SeedPartyOpeningBalanceAsync(d, Try);
        Assert.Equal(FinanceOpeningBalanceService.OpeningOpenItemsExist, await run.ApprovePartyOpeningAsync(d, Try));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE TargetId = @a AND CurrencyId = @c", ("@a", d.CompanyAccountId), ("@c", Try)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements m JOIN finance.OpeningBalances o ON o.Id = m.OpeningBalanceId WHERE o.TargetId = @a",
            ("@a", d.CompanyAccountId)));
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(dBatch.BatchId,
                new DecideFinanceOpenItemOpeningBatchV1(true, dBatch.Version, dBatch.ContentSha256, null), scope.Context, Key("d-approve"), default));
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.Stale), Refusal(stopped));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyAccountId = @a", ("@a", d.CompanyAccountId)));
    }

    private static async Task<(FinanceOpenItemOpeningDecisionOutcomeV1? Outcome, FinanceOpenItemOpeningBatchException? Refusal)> Attempt(
        Func<Task<FinanceOpenItemOpeningDecisionOutcomeV1>> decide)
    {
        try
        {
            return (await decide(), null);
        }
        catch (FinanceOpenItemOpeningBatchException exception)
        {
            return (null, exception);
        }
    }

    private sealed record Party(string PartyCode, Guid PartyId, Guid CompanyAccountId);

    private sealed partial class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private readonly List<FinanceOpeningPartyCodeV1> accounts = [];
        private int resolveCalls;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Correlation { get; } = $"p2e-{Guid.NewGuid():N}";
        public OpeningPeriodState Period { get; set; } = OpeningPeriodState.Open;
        /// <summary>YOL-D259: the company's opening cut-off (SENTETIK); every opening line of these tests is on or before it.</summary>
        public IFinanceOpeningCutoffDateReadPortV1 Cutoff { get; set; } = SyntheticFinanceOpeningCutoffDate.Found(OpeningCutoff);

        /// <summary>kural: the synthetic opening journal gate and last day (default: not posted).</summary>
        public SyntheticOpeningLateTransfer Late { get; } = new();

        /// <summary>FNS-D310: the release gate and the accounting months of the ledger day, and the clock (SENTETIK switches).</summary>
        public SyntheticFinanceOpeningRelease Release { get; } = new();
        public SyntheticFinanceRecordPeriods Periods { get; } = new();
        public SyntheticFinanceLateDeadline Deadline { get; } = new(new DateOnly(2027, 1, 15));
        public TimeProvider Clock { get; set; } = TimeProvider.System;
        /// <summary>When set, the periods of a line are read by this rule on the line's own context (the real Accounting reader).</summary>
        public Func<FinanceDbContext, ICompanyContext, ICurrentUser, IFinanceOpeningLedgerPeriodPortV1>? PeriodsFor { get; set; }
        private Func<int, Task>? AfterResolve { get; set; }

        /// <summary>Runs <paramref name="after"/> after each Cari answer from now on, with the answer's number (1, 2, …).</summary>
        public void OnResolve(Func<int, Task> after)
        {
            resolveCalls = 0;
            AfterResolve = after;
        }

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            await using var context = new FinanceDbContext(Options(factory.DatabaseConnectionString), companyContext);
            await context.Database.MigrateAsync();
            return run;
        }

        /// <summary>A synthetic Cari account answering by its ERP code and, when given, its Mikro sales or purchase code.</summary>
        public Party Party(string partyCode, string legalName, string? salesCode = null, string? purchaseCode = null,
            bool isCustomer = false, bool isSupplier = false, bool accountActive = true)
        {
            var party = new Party(partyCode, Guid.NewGuid(), Guid.NewGuid());
            var codes = new List<(string Code, FinanceOpeningPartyCodeMatchV1 Match)> { (partyCode, FinanceOpeningPartyCodeMatchV1.PartyCode) };
            if (salesCode is not null) codes.Add((salesCode, FinanceOpeningPartyCodeMatchV1.SalesCode));
            if (purchaseCode is not null) codes.Add((purchaseCode, FinanceOpeningPartyCodeMatchV1.PurchaseCode));
            foreach (var (code, match) in codes)
                accounts.Add(new FinanceOpeningPartyCodeV1(code, match, party.PartyId, partyCode, legalName, true, party.CompanyAccountId,
                    accountActive, isCustomer, isSupplier));
            return party;
        }

        public async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes)
        {
            var answer = accounts.Where(account => codes.Contains(account.Code)).ToArray();
            if (AfterResolve is { } after) await after(Interlocked.Increment(ref resolveCalls));
            return answer;
        }

        /// <summary>
        /// A proposed party opening balance (SENTETIK), as the single-amount opening recorded it before SINAN-CEVAP 7560779188
        /// closed the party target for new proposals.
        /// </summary>
        public Task SeedPartyOpeningBalanceAsync(Party party, Guid currency) => ExecuteAsync("""
            INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText, AsOfDate,
                Status, OpeningPeriodVersion, ProposedBy, ProposedAtUtc, Version, UpdatedAtUtc)
            VALUES (NEWID(), @company, 3, @account, @party, @currency, 1, N'10', '2026-12-31', 1, N'1', N'SENTETIK-uzman',
                SYSDATETIMEOFFSET(), 1, SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@account", party.CompanyAccountId), ("@party", party.PartyId), ("@currency", currency));

        /// <summary>
        /// Proposes a party opening balance through Finance's own service; null when proposed, else the issue code. Since
        /// SINAN-CEVAP 7560779188 every new party proposal answers <see cref="FinanceOpeningBalanceService.PartyTargetClosed"/>.
        /// </summary>
        public async Task<string?> ProposePartyOpeningAsync(Party party, Guid currency, string key)
        {
            var (dbContext, openings, context) = OpeningBalances(Preparer);
            await using (dbContext)
            {
                var result = await openings.ProposeAsync(context, Key(key), new OpeningBalanceProposeRequest(
                    OpeningBalanceTargetKind.PartyAccount, party.CompanyAccountId, party.PartyId, currency, OpeningBalanceDirection.Debit,
                    "10", new DateOnly(2026, 11, 30)), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        /// <summary>Approves the account's proposed party opening balance; null when approved, else the issue code.</summary>
        public async Task<string?> ApprovePartyOpeningAsync(Party party, Guid currency)
        {
            var id = await ScalarAsync<Guid>("SELECT Id FROM finance.OpeningBalances WHERE TargetId = @a AND CurrencyId = @c AND [Status] = 1",
                ("@a", party.CompanyAccountId), ("@c", currency));
            var (dbContext, openings, context) = OpeningBalances(Approver);
            await using (dbContext)
            {
                var result = await openings.ApproveAsync(context, Key($"approve-{id:N}"), new OpeningBalanceApproveRequest(id, "1"), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        private (FinanceDbContext Db, FinanceOpeningBalanceService Openings, FinanceContext Context) OpeningBalances(string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            var collector = new AuditEventCollector();
            var dbContext = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            var openings = new FinanceOpeningBalanceService(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new AllowedPermissions(), new SyntheticCandidates(), new SyntheticPartyAccounts(accounts), new SyntheticPeriod(this),
                collector, new FinanceOpeningBalanceEnvelopes(
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesPropose, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesApprove, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext));
            return (dbContext, openings, new FinanceContext(CompanyA, actor, Correlation, null));
        }

        public async Task<FinanceOpenItemOpeningBatchViewV1> SubmitAsync(string kind, byte[] file, string key)
        {
            await using var scope = Open(CompanyA, Preparer);
            var preview = await scope.Service.PreviewAsync(kind, $"SENTETIK-{key}.csv", file, default);
            Assert.Empty(preview.Issues);
            return (await scope.Service.SubmitAsync(kind, $"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key(key),
                default)).View;
        }

        public async Task<FinanceOpenItemOpeningDecisionResultV1> SubmitAndApproveAsync(string kind, byte[] file, string key,
            Action<FinanceOpenItemOpeningPreviewV1> check)
        {
            FinanceOpenItemOpeningBatchViewV1 submitted;
            await using (var scope = Open(CompanyA, Preparer))
            {
                var preview = await scope.Service.PreviewAsync(kind, $"SENTETIK-{key}.csv", file, default);
                check(preview);
                var first = await scope.Service.SubmitAsync(kind, $"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key(key),
                    default);
                // ADR-011: the same key and payload is a replay of the first answer with its first correlation.
                var again = await scope.Service.SubmitAsync(kind, $"SENTETIK-{key}.csv", file, preview.ContentSha256,
                    scope.Context with { CorrelationId = "SENTETIK-other" }, Key(key), default);
                Assert.Equal((false, true, Correlation), (first.Replayed, again.Replayed, again.OriginalCorrelationId));
                submitted = first.View;
            }

            await using (var scope = Open(CompanyA, Approver))
            {
                Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
                var approve = new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
                var decided = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key($"{key}-approve"), default);
                // The decision's replay records nothing more.
                var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key($"{key}-approve"), default);
                Assert.Equal((true, decided.Result.AppliedLines), (replay.Replayed, replay.Result.AppliedLines));
                Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
                return decided.Result;
            }
        }

        /// <summary>The outstanding amounts the as-of list shows for the direction, in ordinal order.</summary>
        public async Task<string[]> AsOfAsync(Scope scope, DateOnly asOf, FinanceOpenItemDirectionV1 direction)
        {
            var read = await new FinanceOpenItemReadService(scope.Db, scope.Company, new FixedCurrentUser(Approver, CompanyA),
                new AllowedPermissions()).ListAsOfAuthorizedAsync(scope.Context, asOf, direction, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            return [.. read.Resource!.Items.Select(item => item.OutstandingAmount.Money!.Amount).Order(StringComparer.Ordinal)];
        }

        public Scope Open(Guid company, string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var currentUser = new FixedCurrentUser(actor, company);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            // YOL-D259: a test that states the guard's ports (Guard) gets the cut-off guard on the context.
            if (GuardServices is not null) options.AddInterceptors(new FinanceOpeningCutoffGuard(GuardServices));
            var dbContext = new FinanceDbContext(options.Options, companyContext);
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, "Web", null, null);
            var periods = PeriodsFor?.Invoke(dbContext, companyContext, currentUser) ?? Periods;
            var service = new FinanceOpenItemOpeningBatchService(dbContext, new SyntheticParties(this), new SyntheticCandidates(),
                new SyntheticPeriod(this), companyContext, currentUser, new SyntheticAuthority(actor), collector, correlation,
                Clock, Late, Late, Cutoff, Release, periods);
            var late = new FinanceOpeningLateLedgerServiceV1(dbContext, companyContext, currentUser, new SyntheticAuthority(actor), collector,
                correlation, Clock, Cutoff, Release, Deadline, periods);
            return new Scope(dbContext, companyContext, service, late, new FinanceContext(company, actor, Correlation, null));
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        private static DbContextOptions<FinanceDbContext> Options(string connectionString) =>
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .Options;
    }

    private sealed class Scope(FinanceDbContext dbContext, CompanyContext company, FinanceOpenItemOpeningBatchService service,
        IFinanceOpeningLateLedgerServiceV1 late, FinanceContext context) : IAsyncDisposable
    {
        public FinanceDbContext Db => dbContext;
        public CompanyContext Company => company;
        public FinanceOpenItemOpeningBatchService Service => service;
        public IFinanceOpeningLateLedgerServiceV1 Late => late;
        public FinanceContext Context => context;

        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }

    /// <summary>SENTETIK: Cari's answer from the run's synthetic accounts. Not a Counterparty source.</summary>
    private sealed class SyntheticParties(Run run) : IFinanceOpeningPartyCodePortV1
    {
        public Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) => run.ResolveAsync(codes);
    }

    /// <summary>SENTETIK: the run's synthetic accounts as active (party, company account) pairs. Not a Counterparty source.</summary>
    private sealed class SyntheticPartyAccounts(IReadOnlyList<FinanceOpeningPartyCodeV1> accounts) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(accounts.Any(account => account.PartyId == partyId && account.CompanyAccountId == companyAccountId)
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, context.CompanyId, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: the run's opening period state. Not a Settings source.</summary>
    private sealed class SyntheticPeriod(Run run) : IFinanceOpeningPeriodReader
    {
        public Task<FinanceOpeningPeriodAnswer> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceOpeningPeriodAnswer(run.Period, "1"));
    }

    /// <summary>SENTETIK: two currency candidates. Not a Settings source.</summary>
    private sealed class SyntheticCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>(
                [new MoneyCurrencyCandidateV1(Try, "TRY", "SENTETIK TL"), new MoneyCurrencyCandidateV1(Eur, "EUR", "SENTETIK Avro")]);
    }

    /// <summary>SENTETIK: every open item read and amount allowed for the as-of check. Not a grant.</summary>
    private sealed class AllowedPermissions : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(
            new FinanceOpenItemReadAuthorityV1(context.CompanyId, context.ActorId, PermissionDecision.Allowed, PermissionDecision.Allowed));

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>
    /// SENTETIK fresh authority, company-wide: the preparer holds both names (so the self-decision rule, not a missing name,
    /// refuses them), the approvers only the approve name. Not a grant.
    /// </summary>
    private sealed class SyntheticAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted(permission) ? new PermissionScope(true, true,
            new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);

        private bool Granted(string permission) => actor switch
        {
            Preparer or OtherPreparer => permission is ErpPermissions.FinanceOpeningBalancesPropose or ErpPermissions.FinanceOpeningBalancesApprove,
            Approver or SecondApprover => permission == ErpPermissions.FinanceOpeningBalancesApprove,
            _ => false,
        };
    }

    private sealed class FixedCurrentUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
