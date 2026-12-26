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
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f2 (YOL-D53, SINAN-CEVAP 7545199574 item 1, 7555933914 items 4-8) against a REAL SQL Server: the cheque / note opening
/// batch on Finance's own migrations over the host's migrated and seeded database, with Audit's real save interceptor. The
/// Cari code answer, the Settings currency candidates and money profile, the Settings opening period and the fresh
/// authority are ISOLATED SYNTHETIC ports: no grant is implied, so these tests prove the store, its constraints and its
/// rules, not a user outcome. Every code, name, amount and currency below is SENTETIK / NOT_ENV test data.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";
    private const string SecondApprover = "SENTETIK-ikinci-onaylayan";
    private const string Unauthorized = "SENTETIK-yetkisiz";
    private const int DownGuardNumber = 52575;
    private const string Header =
        "sourceSystem,sourceId,direction,instrumentKind,status,serialNumber,drawer,bankName,branchName,partyCode,"
        + "issuedOrReceivedOn,asOfDate,dueOn,currencyCode,amount,kur,tlKarsiligi,collectionBankAccountCode,endorseePartyCode,"
        + "ownBankAccountCode";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid Try = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Eur = Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c02");
    private static readonly DateOnly OpeningDay = new(2026, 12, 31);

    [SqlServerFact]
    public async Task Instrument_opening_batches_record_received_and_given_instruments_once_and_each_amount_counts_once()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000301", "SENTETIK ALFA TICARET", salesCode: "120.01.SNT301", isCustomer: true);
        var supplier = run.Party("CAR-000302", "SENTETIK BETA TEDARIK", purchaseCode: "320.01.SNT302", isSupplier: true);
        run.Party("CAR-000303", "SENTETIK YALNIZ MUSTERI", isCustomer: true);
        var tlBank = await run.SeedBankAsync("SNT-BNK-TL-01", Try);
        await run.SeedBankAsync("SNT-BNK-EUR-01", Eur);
        await run.SeedBankAsync("SNT-BNK-TL-IBANSIZ", Try, iban: null);

        await using (var scope = run.Open(Preparer))
        {
            var refused = Csv(
                "MIKRO,X-1,Received,Cheque,InPortfolio,SNT-C-1,SENTETIK Keşideci,SENTETIK Banka,,120.01.SNT999,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,",
                "MIKRO,X-2,Given,Cheque,Issued,SNT-V-1,,,,CAR-000303,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,SNT-BNK-TL-01",
                "MIKRO,X-3,Received,Note,Bounced,SNT-C-2,SENTETIK Keşideci,,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,",
                "MIKRO,X-4,Given,Cheque,Issued,SNT-V-2,SENTETIK,,SENTETIK Şube,CAR-000302,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,SNT-BNK-TL-01",
                "MIKRO,X-5,Received,Cheque,AtBank,SNT-C-3,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2027-01-02,2026-12-31,2027-01-15,TRY,10,,,SNT-YOK,,",
                "MIKRO,X-6,Received,Cheque,InPortfolio,SNT-C-4,,,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,10.0050,2,20,,,",
                "MIKRO,X-7,Given,Cheque,Issued,SNT-V-3,,,,CAR-000302,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,SNT-BNK-TL-IBANSIZ",
                "MIKRO,X-8,Received,Cheque,Endorsed,SNT-C-5,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,CAR-000301,",
                "MIKRO,X-9,Received,Cheque,InPortfolio,SNT-C-6,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,",
                "MIKRO,X-10,Received,Cheque,InPortfolio,SNT-C-6,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,11,,,,,",
                "MIKRO,X-11,Received,Cheque,InPortfolio,SNT-C-7,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-01,2026-12-30,2027-01-15,TRY,10,,,,,",
                "MİKRO,X-12,Received,Cheque,InPortfolio,SNT-C-8,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-01,2026-12-31,2027-01-15,TRY,10,,,,,");
            var bad = await scope.Service.PreviewAsync("SENTETIK-hatali.csv", refused, default);
            Assert.Equal([
                    (2, "partyCode", FinanceInstrumentOpeningBatchCodesV1.PartyUnknown),
                    (3, "partyCode", FinanceInstrumentOpeningBatchCodesV1.PartyRoleMissing),
                    (4, "status", FinanceInstrumentOpeningBatchCodesV1.StatusNotAllowed),
                    (5, "branchName", FinanceInstrumentOpeningBatchCodesV1.FieldNotAllowed),
                    (5, "drawer", FinanceInstrumentOpeningBatchCodesV1.FieldNotAllowed),
                    (6, "collectionBankAccountCode", FinanceInstrumentOpeningBatchCodesV1.BankAccountUnknown),
                    (6, "issuedOrReceivedOn", FinanceInstrumentOpeningBatchCodesV1.DateAfterOpening),
                    (7, "amount", FinanceInstrumentOpeningBatchCodesV1.AmountScaleInvalid),
                    (7, "bankName", FinanceInstrumentOpeningBatchCodesV1.Required),
                    (7, "drawer", FinanceInstrumentOpeningBatchCodesV1.Required),
                    (7, "kur", FinanceInstrumentOpeningBatchCodesV1.LiraValueNotAllowed),
                    (7, "tlKarsiligi", FinanceInstrumentOpeningBatchCodesV1.LiraValueNotAllowed),
                    (8, "ownBankAccountCode", FinanceInstrumentOpeningBatchCodesV1.BankAccountIneligible),
                    (9, "endorseePartyCode", FinanceInstrumentOpeningBatchCodesV1.PartyRoleMissing),
                    (11, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialDuplicate),
                    (12, "asOfDate", FinanceInstrumentOpeningBatchCodesV1.AsOfDateMismatch),
                    (13, "sourceSystem", FinanceInstrumentOpeningBatchCodesV1.SourceSystemNotAscii)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.SubmitAsync(
                "SENTETIK-hatali.csv", refused, bad.ContentSha256, scope.Context, Key("bad"), default))).Status);
        }

        var file = Csv(
            "MIKRO,A-1,Received,Cheque,InPortfolio,SNT-C-101,SENTETIK Keşideci,SENTETIK Banka,Merkez,120.01.SNT301,2026-11-20,2026-12-31,2027-01-15,TRY,1000.00,,,,,",
            "MIKRO,A-2,Received,Cheque,AtBank,SNT-C-102,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-11-21,2026-12-31,2027-01-20,TRY,200,,,SNT-BNK-TL-01,,",
            "MIKRO,A-3,Received,Cheque,Endorsed,SNT-C-103,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-11-22,2026-12-31,2026-12-20,TRY,300,,,,320.01.SNT302,",
            "MIKRO,A-4,Received,Cheque,Bounced,SNT-C-104,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-10-01,2026-12-31,2026-11-01,TRY,400,,,,,",
            "MIKRO,A-5,Received,Note,Protested,SNT-S-105,SENTETIK Borçlu,,,CAR-000301,2026-10-02,2026-12-31,2026-11-02,TRY,50,,,,,",
            "MIKRO,A-6,Given,Cheque,Issued,SNT-V-106,,,,320.01.SNT302,2026-12-10,2026-12-31,2027-02-10,TRY,700,,,,,SNT-BNK-TL-01",
            "MIKRO,A-7,Received,Cheque,InPortfolio,SNT-C-107,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-12-15,2026-12-31,2027-03-15,EUR,500,35.1234,17561.69,,,");
        var decided = await run.SubmitAndApproveAsync(file, "a", preview =>
        {
            Assert.Empty(preview.Issues);
            Assert.Equal([("Given", "Issued", "TRY", 1, "700"), ("Received", "AtBank", "TRY", 1, "200"), ("Received", "Bounced", "TRY", 1, "400"),
                    ("Received", "Endorsed", "TRY", 1, "300"), ("Received", "InPortfolio", "EUR", 1, "500"),
                    ("Received", "InPortfolio", "TRY", 1, "1000.00"), ("Received", "Protested", "TRY", 1, "50")],
                preview.Totals.Select(total => (total.Direction, total.Status, total.CurrencyCode, total.Lines, total.TotalAmount)));
            Assert.Equal([(2, FinanceInstrumentOpeningBatchCodesV1.MatchedBySalesCode), (4, FinanceInstrumentOpeningBatchCodesV1.DueBeforeOpening),
                    (4, FinanceInstrumentOpeningBatchCodesV1.MatchedByPurchaseCode), (5, FinanceInstrumentOpeningBatchCodesV1.DueBeforeOpening),
                    (6, FinanceInstrumentOpeningBatchCodesV1.DueBeforeOpening), (7, FinanceInstrumentOpeningBatchCodesV1.MatchedByPurchaseCode),
                    (8, FinanceInstrumentOpeningBatchCodesV1.FunctionalAmountDiffers)],
                preview.Warnings.Select(warning => (warning.LineNumber, warning.Code)));
        });
        Assert.Equal((FinanceInstrumentOpeningBatchStatusesV1.Approved, 7, 7), (decided.Batch.Status, decided.AppliedLines, decided.TotalLines));

        // One instrument per line, each with its derived id (unique), its opening status and date, its first movement on the
        // opening date; an endorsed one names its endorsee but its opening movement names none (not a party step).
        Assert.Equal("1|1|1|0|2026-12-31|1000.00;1|2|2|0|2026-12-31|200;1|4|4|0|2026-12-31|400;1|7|7|0|2026-12-31|300;2|5|5|0|2026-12-31|50",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(c.Kind, '|', c.Status, '|', c.OpeningStatus, '|', IIF(m.EndorseePartyId IS NULL, 0, 1), '|',
                    CONVERT(char(10), m.OccurredOn, 23), '|', c.AmountText), ';') WITHIN GROUP (ORDER BY c.Kind, c.Status)
                FROM finance.CustomerInstruments c JOIN finance.CustomerInstrumentMovements m ON m.InstrumentId = c.Id AND m.Version = 1
                WHERE c.CurrencyId = @try
                """, ("@try", Try)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstruments WHERE CurrencyId = @eur AND OpeningStatus = 1 AND ReceivedOn = '2026-12-15'",
            ("@eur", Eur)));
        // SINAN-CEVAP 7591553851 item 5: the cheque's own bank and branch and the company's collection bank account are kept
        // apart on the instrument (the at-bank cheque names both; the portfolio cheque its branch, no collection account).
        Assert.Equal("SNT-C-101|SENTETIK Banka|Merkez|0;SNT-C-102|SENTETIK Banka||1", await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(SerialNumber, '|', BankName, '|', BranchName, '|', IIF(TreasuryAccountId = @bank, 1, 0)), ';')
                WITHIN GROUP (ORDER BY SerialNumber)
            FROM finance.CustomerInstruments WHERE SerialNumber IN (N'SNT-C-101', N'SNT-C-102')
            """, ("@bank", tlBank)));
        Assert.Equal("1|2026-12-10|2026-12-31|700", await run.ScalarAsync<string>(
            "SELECT CONCAT(Status, '|', CONVERT(char(10), IssuedOn, 23), '|', CONVERT(char(10), OpeningOn, 23), '|', AmountText) FROM finance.GivenInstruments"));
        Assert.Equal(7, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType IN (N'finance.customer-instrument.opening-recorded.v1',
                N'finance.given-instrument.opening-recorded.v1') AND ApprovalContextJson LIKE N'%"preparedBy":"SENTETIK-hazirlayan"%'
            """));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.InstrumentOpeningBatchLines WHERE ExchangeRateText = '35.1234' AND FunctionalAmountText = '17561.70'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));

        // Item 8: the same source record or instrument never enters twice while the batch holds it, and an instrument already
        // in the ERP (any status but an opening reversal) blocks the line.
        await run.ExecuteAsync("""
            INSERT INTO finance.CustomerInstruments (Id, CompanyId, Version, Kind, Status, PartyId, CompanyAccountId, SerialNumber, Drawer,
                BankName, DueOn, ReceivedOn, CurrencyId, AmountText, ProfileId, ProfileVersion, StatusChangedOn, ReceivedBy, ReceivedAtUtc,
                UpdatedBy, UpdatedAtUtc)
            VALUES (NEWID(), @company, 1, 1, 6, @party, @account, N'SNT-C-200', N'SENTETIK Keşideci', N'SENTETIK Banka', '2027-01-01',
                '2026-12-01', @try, '5', 'SENTETIK', '1', '2026-12-01', N'SENTETIK', SYSDATETIMEOFFSET(), N'SENTETIK', SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@party", customer.PartyId), ("@account", customer.CompanyAccountId), ("@try", Try));
        await using (var scope = run.Open(Preparer))
        {
            var again = await scope.Service.PreviewAsync("SENTETIK-tekrar.csv", Csv(
                "MIKRO,A-1,Received,Cheque,InPortfolio,SNT-C-900,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,",
                "MIKRO,A-9,Received,Cheque,InPortfolio,SNT-C-101,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,",
                "MIKRO,A-10,Received,Cheque,InPortfolio,SNT-C-200,SENTETIK Keşideci,SENTETIK Banka,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,",
                "MIKRO,A-11,Given,Cheque,Issued,SNT-V-106,,,,CAR-000302,2026-12-10,2026-12-31,2027-02-10,TRY,1,,,,,SNT-BNK-TL-01",
                "MIKRO,A-12,Received,Cheque,InPortfolio,SNT-C-200,SENTETIK Başka Keşideci,SENTETIK Banka,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,",
                // #1307 review B P3: the same instrument written in another case is the same instrument (the identity index's
                // case-insensitive collation), caught here and not only when it is written.
                "MIKRO,A-13,Received,Cheque,InPortfolio,snt-c-101,SENTETIK Keşideci,Sentetik Banka,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,",
                // #1307 review B P3-2: case and trailing-space variants of line 4 and of the instrument already in the ERP.
                "MIKRO,A-14,Received,Cheque,InPortfolio,snt-c-200 ,sentetik keşideci,SENTETIK BANKA ,,CAR-000301,2026-11-20,2026-12-31,2027-01-15,TRY,1,,,,,"),
                default);
            Assert.Equal([(2, "sourceId", FinanceInstrumentOpeningBatchCodesV1.SourceLoaded),
                    (3, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInOpenBatch),
                    (3, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse),
                    (4, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse),
                    (5, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInOpenBatch),
                    (5, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse),
                    (7, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialDuplicate),
                    (7, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInOpenBatch),
                    (7, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse),
                    (8, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialDuplicate),
                    (8, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse)],
                again.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        await using (var scope = run.Open(Approver))
        {
            // The customer: the opening pairs of the portfolio and at-bank cheques (TRY and EUR) cancel out; the endorsed,
            // bounced and protested ones write no row (their balances stay as Mikro carries them).
            var ledger = await run.LedgerAsync(scope, customer);
            Assert.Equal(4, ledger.Where(currency => currency.CurrencyId == Try).SelectMany(currency => currency.Entries).Count());
            Assert.All(ledger, currency => Assert.Equal(PartyLedgerBalanceSide.Zero, currency.ClosingBalance.Side));
            var supplierLedger = Assert.Single(await run.LedgerAsync(scope, supplier));
            Assert.Equal([PartyLedgerEntryKind.GivenInstrumentIssue, PartyLedgerEntryKind.OpeningGivenInstrumentDebt],
                supplierLedger.Entries.Select(entry => entry.Kind).Order());
            Assert.Equal(PartyLedgerBalanceSide.Zero, supplierLedger.ClosingBalance.Side);

            // The risk: every live instrument is documentary risk; only the bounced / protested ones (whose receivable is
            // open in the receivables opening file) are the covering part; nothing is credited for an endorsement.
            var port = new FinanceSalesPartyRiskReadPortV1(scope.Db, scope.Company);
            var risk = await port.ReadPartyRiskAsync(customer.PartyId, customer.CompanyAccountId);
            Assert.Equal([(Eur, 500m), (Try, 1950m)], risk.DocumentaryRisk!.Amounts.OrderBy(amount => amount.CurrencyId == Try)
                .Select(amount => (amount.CurrencyId, amount.Amount)));
            Assert.Equal([(Try, 450m)], risk.DocumentaryRiskCovering!.Amounts.Select(amount => (amount.CurrencyId, amount.Amount)));
            Assert.Empty(risk.OpenReceivables.Amounts);
            Assert.Empty(risk.BalanceDeductions!.Amounts);
            var supplierRisk = await port.ReadPartyRiskAsync(supplier.PartyId, supplier.CompanyAccountId);
            Assert.Empty(supplierRisk.BalanceDeductions!.Amounts);

            // The bank holds the at-bank cheque for collection: no inflow until it is collected.
            var treasury = await new FinanceTreasuryLedger(scope.Db, scope.Company)
                .ReadAsync(CompanyA, ExpensePaymentSourceKind.Bank, tlBank, Try, default);
            Assert.True(treasury!.IsZero);
        }
    }

    [SqlServerFact]
    public async Task An_opening_instrument_is_reversed_by_another_approver_only_while_untouched_and_its_serial_is_free_again()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000311", "SENTETIK GAMA", salesCode: "120.01.SNT311", isCustomer: true);
        run.Party("CAR-000312", "SENTETIK DELTA TEDARIK", purchaseCode: "320.01.SNT312", isSupplier: true);
        await run.SeedBankAsync("SNT-BNK-TL-11", Try);
        var file = Csv(
            "MIKRO,R-1,Received,Cheque,InPortfolio,SNT-C-301,SENTETIK Keşideci,SENTETIK Banka,,120.01.SNT311,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,,,",
            "MIKRO,R-2,Given,Note,Issued,SNT-V-302,,,,CAR-000312,2026-12-10,2026-12-31,2027-02-10,TRY,70,,,,,SNT-BNK-TL-11",
            "MIKRO,R-3,Received,Cheque,InPortfolio,SNT-C-303,SENTETIK Keşideci,SENTETIK Banka,,CAR-000311,2026-11-20,2026-12-31,2027-01-15,TRY,30,,,,,");
        var decided = await run.SubmitAndApproveAsync(file, "r", _ => { });
        var batch = decided.Batch;
        // A later step is a fact of its own: the instrument moved since the opening cannot take the opening reversal.
        await run.ExecuteAsync("UPDATE finance.CustomerInstruments SET Version = 2 WHERE SerialNumber = N'SNT-C-303'");

        await using (var scope = run.Open(Preparer))
        {
            var self = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.ReverseLinesAsync(batch.BatchId,
                new ReverseFinanceInstrumentOpeningLinesV1(batch.Version, batch.ContentSha256, [2], "SENTETIK yanlış"), scope.Context,
                Key("self"), default));
            Assert.Equal((409, FinanceInstrumentOpeningBatchCodesV1.SelfDecision), (self.Status, self.Code));
        }

        await using (var scope = run.Open(Approver))
        {
            var invalid = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.ReverseLinesAsync(batch.BatchId,
                new ReverseFinanceInstrumentOpeningLinesV1(batch.Version, batch.ContentSha256, [2, 4, 9], "SENTETIK yanlış"), scope.Context,
                Key("invalid"), default));
            Assert.Equal((422, FinanceInstrumentOpeningBatchCodesV1.LinesInvalid), (invalid.Status, invalid.Code));
            Assert.Equal([(4, FinanceInstrumentOpeningBatchCodesV1.InstrumentMoved), (9, FinanceInstrumentOpeningBatchCodesV1.LineNotApplied)],
                invalid.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var request = new ReverseFinanceInstrumentOpeningLinesV1(batch.Version, batch.ContentSha256, [2, 3], "SENTETIK yanlış yüklendi");
            var reversed = await scope.Service.ReverseLinesAsync(batch.BatchId, request, scope.Context, Key("reverse"), default);
            Assert.Equal((1, 2), (reversed.Result.Batch.AppliedLines, reversed.Result.Batch.ReversedLines));
            var replay = await scope.Service.ReverseLinesAsync(batch.BatchId, request, scope.Context, Key("reverse"), default);
            Assert.True(replay.Replayed);
            var lines = await scope.Service.ReadLinesAsync(batch.BatchId, forDecision: true, 0, 10, default);
            Assert.Equal([FinanceInstrumentOpeningLineStatesV1.Reversed, FinanceInstrumentOpeningLineStatesV1.Reversed,
                    FinanceInstrumentOpeningLineStatesV1.Applied], lines.Items.Select(line => line.State));
        }

        Assert.Equal("9|2|1", await run.ScalarAsync<string>(
            "SELECT CONCAT(Status, '|', Version, '|', OpeningStatus) FROM finance.CustomerInstruments WHERE SerialNumber = N'SNT-C-301'"));
        Assert.Equal("5|2", await run.ScalarAsync<string>("SELECT CONCAT(Status, '|', Version) FROM finance.GivenInstruments"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE InstrumentId IN "
            + "(SELECT Id FROM finance.CustomerInstruments WHERE SerialNumber = N'SNT-C-301')"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'finance.%-instrument.opening-reversed.v1'"));

        // Moving the cut-off: the batch still holds one instrument; no opening instrument or step of it is a dated record.
        await using (var scope = run.Open(Preparer))
            Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 0, null, null, ApprovedOpenings: 1),
                await new FinanceOpeningCutoffDependentAcceptanceReadPort(scope.Db, scope.Company).ReadAsync(CompanyA, new DateOnly(2027, 1, 31)));

        // The serial and the source record are free again: the corrected file loads.
        await run.SubmitAndApproveAsync(Csv(
            "MIKRO,R-1,Received,Cheque,InPortfolio,SNT-C-301,SENTETIK Keşideci,SENTETIK Banka,,CAR-000311,2026-11-20,2026-12-31,2027-01-15,TRY,110,,,,,",
            "MIKRO,R-2,Given,Note,Issued,SNT-V-302,,,,CAR-000312,2026-12-10,2026-12-31,2027-02-10,TRY,75,,,,,SNT-BNK-TL-11"), "r2", preview =>
            Assert.Empty(preview.Issues));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE SerialNumber = N'SNT-C-301'"));
    }

    [SqlServerFact]
    public async Task The_instrument_opening_migrations_Down_passes_without_an_opening_and_refuses_while_an_opening_instrument_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddInstrumentOpeningBatches().DownOperations[0]).Sql;
        // An ordinary instrument received in the ERP is not an opening: the guard passes.
        var party = run.Party("CAR-000321", "SENTETIK EPSILON", isCustomer: true);
        await run.ExecuteAsync("""
            INSERT INTO finance.CustomerInstruments (Id, CompanyId, Version, Kind, Status, PartyId, CompanyAccountId, SerialNumber, Drawer,
                BankName, DueOn, ReceivedOn, CurrencyId, AmountText, ProfileId, ProfileVersion, StatusChangedOn, ReceivedBy, ReceivedAtUtc,
                UpdatedBy, UpdatedAtUtc)
            VALUES (NEWID(), @company, 1, 1, 1, @party, @account, N'SNT-C-401', N'SENTETIK', N'SENTETIK Banka', '2027-01-01',
                '2026-12-01', @try, '5', 'SENTETIK', '1', '2026-12-01', N'SENTETIK', SYSDATETIMEOFFSET(), N'SENTETIK', SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@party", party.PartyId), ("@account", party.CompanyAccountId), ("@try", Try));
        await run.ExecuteAsync(guard);

        // #1307 review A P3-3: an open item re-opened from an opening instrument (SINAN-CEVAP 7591553851 item 2) also refuses
        // the Down, even without any opening instrument or batch left.
        var reopened = await run.SeedReopenedOpenItemAsync(party);
        var byItem = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, byItem.Number);
        await run.ExecuteAsync("DELETE FROM finance.OpenItems WHERE Id = @i", ("@i", reopened));
        await run.ExecuteAsync(guard);

        await run.ExecuteAsync("""
            UPDATE finance.CustomerInstruments SET OpeningOn = '2026-12-31', OpeningStatus = 1 WHERE SerialNumber = N'SNT-C-401';
            """);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE OpeningOn IS NOT NULL"));

        // The schema holds the opening rule itself: an opening instrument collected without a source is admitted only for a
        // closed-by-opening status, and an ordinary one never.
        var bank = await run.SeedBankAsync("SNT-BNK-TL-21", Try);
        var check = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("""
            UPDATE finance.CustomerInstruments SET OpeningOn = NULL, OpeningStatus = NULL, Status = 3, TreasuryAccountId = @bank
            WHERE SerialNumber = N'SNT-C-401';
            """, ("@bank", bank)));
        Assert.Contains("CK_CustomerInstruments_", check.Message, StringComparison.Ordinal);
        await run.ExecuteAsync("""
            UPDATE finance.CustomerInstruments SET Status = 3, TreasuryAccountId = @bank WHERE SerialNumber = N'SNT-C-401';
            """, ("@bank", bank));
    }

    private static byte[] Csv(params string[] lines) =>
        Encoding.UTF8.GetBytes(string.Join("\n", new[] { Header }.Concat(lines)) + "\n");

    private static CommandMetadata Key(string key) => new($"SENTETIK-p2f2-{key}");

    private sealed record Party(string PartyCode, Guid PartyId, Guid CompanyAccountId);

    private sealed partial class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private readonly List<FinanceOpeningPartyCodeV1> accounts = [];

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Correlation { get; } = $"p2f2-{Guid.NewGuid():N}";

        /// <summary>The synthetic Settings opening period's answer (a test switch).</summary>
        public OpeningPeriodState Period { get; set; } = OpeningPeriodState.Open;

        /// <summary>kural: the synthetic opening journal gate and last day (default: not posted).</summary>
        public SyntheticOpeningLateTransfer Late { get; } = new();

        /// <summary>YOL-D259: the company's opening cut-off (SENTETIK); every instrument of these files is stated as of it.</summary>
        public IFinanceOpeningCutoffDateReadPortV1 Cutoff { get; set; } =
            SyntheticFinanceOpeningCutoffDate.Found(new DateOnly(2026, 12, 31));
        /// <summary>FNS-D310: the release gate and the accounting months of the ledger day, and the clock (SENTETIK switches).</summary>
        public SyntheticFinanceOpeningRelease Release { get; } = new();
        public SyntheticFinanceRecordPeriods Periods { get; } = new();
        public SyntheticFinanceLateDeadline Deadline { get; } = new(new DateOnly(2027, 1, 15));
        public TimeProvider Clock { get; set; } = TimeProvider.System;

        /// <summary>When set, every context <see cref="Open"/> builds from then on carries the opening cut-off guard over these ports.</summary>
        public ServiceProvider? GuardServices { get; set; }

        /// <summary>When set, the periods of a line are read by this rule on the line's own context (the real Accounting reader).</summary>
        public Func<FinanceDbContext, ICompanyContext, ICurrentUser, IFinanceOpeningLedgerPeriodPortV1>? PeriodsFor { get; set; }

        /// <summary>When set, the synthetic Cari port throws it (a test switch).</summary>
        public Exception? PartyFailure { get; set; }

        /// <summary>Company accounts the synthetic Cari port answers as inactive (a test switch).</summary>
        public HashSet<Guid> Inactive { get; } = [];

        /// <summary>Called with the running count before each Cari answer (a test hook for "after the re-check").</summary>
        public Action<int>? OnResolve { get; set; }

        private int resolveCalls;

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
            bool isCustomer = false, bool isSupplier = false)
        {
            var party = new Party(partyCode, Guid.NewGuid(), Guid.NewGuid());
            var codes = new List<(string Code, FinanceOpeningPartyCodeMatchV1 Match)> { (partyCode, FinanceOpeningPartyCodeMatchV1.PartyCode) };
            if (salesCode is not null) codes.Add((salesCode, FinanceOpeningPartyCodeMatchV1.SalesCode));
            if (purchaseCode is not null) codes.Add((purchaseCode, FinanceOpeningPartyCodeMatchV1.PurchaseCode));
            foreach (var (code, match) in codes)
                accounts.Add(new FinanceOpeningPartyCodeV1(code, match, party.PartyId, partyCode, legalName, true, party.CompanyAccountId,
                    true, isCustomer, isSupplier));
            return party;
        }

        public Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes)
        {
            OnResolve?.Invoke(++resolveCalls);
            if (PartyFailure is { } failure) throw failure;
            return Task.FromResult<IReadOnlyList<FinanceOpeningPartyCodeV1>>([.. accounts.Where(account => codes.Contains(account.Code))
                .Select(account => Inactive.Contains(account.CompanyAccountId) ? account with { AccountIsActive = false } : account)]);
        }

        /// <summary>The count of Cari answers so far (a test hook reference point).</summary>
        public int ResolveCalls => resolveCalls;

        /// <summary>
        /// An approved, money-movement-eligible Finance bank account carrying this code (SENTETIK). YOL-D118: its display name
        /// differs from the code, so a file line resolves it by the code only.
        /// </summary>
        public async Task<Guid> SeedBankAsync(string code, Guid currency, string? iban = "TR330006100519786457841326",
            string? displayName = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            await using var db = new FinanceDbContext(Options(Factory.DatabaseConnectionString), companyContext);
            var row = new BankAccountRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, CurrencyId = currency, DisplayName = displayName ?? $"SENTETIK hesap {code}", Code = code, BankName = "SENTETIK",
                AccountType = "Vadesiz", Iban = iban, MoneyMovementEligible = true, Status = 2, Version = 2,
                ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow, ApprovedBy = "SENTETIK-bank-checker",
                ApprovedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            db.BankAccounts.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>A SENTETIK re-opened opening receivable open item with its own receipt row (no instrument behind it).</summary>
        public async Task<Guid> SeedReopenedOpenItemAsync(Party party)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            await using var db = new FinanceDbContext(Options(Factory.DatabaseConnectionString), companyContext);
            var now = DateTimeOffset.UtcNow;
            var receipt = new FinanceOpenItemSourceBatchRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = CustomerInstrumentService.ReopenedReceivableReceiptKind,
                SourceVersion = "v1", SourceChecksum = new string('c', 64), IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                PayloadHash = new string('c', 64), ActorId = "SENTETIK", ResultJson = "{}", CorrelationId = "SENTETIK", AdmittedAtUtc = now,
            };
            db.OpenItemSourceBatches.Add(receipt);
            var item = new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable,
                Direction = 1, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "v1", SourceBatchId = receipt.Id,
                SourceBatchVersion = "v1", SourceBatchChecksum = new string('c', 64), PartyId = party.PartyId,
                CompanyAccountId = party.CompanyAccountId, CurrencyId = Try, OriginalAmountText = "5", OutstandingAmountText = "5",
                EconomicDate = new DateOnly(2027, 1, 20), DueOn = new DateOnly(2027, 1, 20), Status = FinanceOpenItemStatuses.Open,
                Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now, UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
            };
            db.OpenItems.Add(item);
            await db.SaveChangesAsync();
            return item.Id;
        }

        public async Task<FinanceInstrumentOpeningDecisionResultV1> SubmitAndApproveAsync(byte[] file, string key,
            Action<FinanceInstrumentOpeningPreviewV1> check)
        {
            FinanceInstrumentOpeningBatchViewV1 submitted;
            await using (var scope = Open(Preparer))
            {
                var preview = await scope.Service.PreviewAsync($"SENTETIK-{key}.csv", file, default);
                check(preview);
                var first = await scope.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key(key), default);
                // ADR-011: the same key and payload is a replay of the first answer with its first correlation.
                var again = await scope.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256,
                    scope.Context with { CorrelationId = "SENTETIK-other" }, Key(key), default);
                Assert.Equal((false, true, Correlation), (first.Replayed, again.Replayed, again.OriginalCorrelationId));
                // YOL-D51: the preparer never decides their own file.
                var self = await Assert.ThrowsAsync<FinanceInstrumentOpeningBatchException>(() => scope.Service.DecideAsync(first.View.BatchId,
                    new DecideFinanceInstrumentOpeningBatchV1(true, first.View.Version, first.View.ContentSha256, null), scope.Context,
                    Key($"{key}-self"), default));
                Assert.Equal(FinanceInstrumentOpeningBatchCodesV1.SelfDecision, self.Code);
                submitted = first.View;
            }

            await using (var scope = Open(Approver))
            {
                Assert.Contains(submitted.BatchId, (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
                var approve = new DecideFinanceInstrumentOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
                var decided = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key($"{key}-approve"), default);
                // The decision's replay records nothing more: each instrument exactly once.
                var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key($"{key}-approve"), default);
                Assert.Equal((true, decided.Result.AppliedLines), (replay.Replayed, replay.Result.AppliedLines));
                return decided.Result;
            }
        }

        public async Task<IReadOnlyList<PartyLedgerCurrency>> LedgerAsync(Scope scope, Party party)
        {
            var ledger = new PartyLedgerService(scope.Db, scope.Company, new FixedCurrentUser(Approver, CompanyA), new AllowedPermissions());
            var result = await ledger.ReadAuthorizedAsync(scope.Context, new PartyLedgerRequest(party.PartyId, party.CompanyAccountId,
                new DateOnly(2026, 1, 1), new DateOnly(2027, 12, 31)), default);
            Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
            var summary = await ledger.SummarizeAuthorizedAsync(scope.Context, new PartyBalanceRequest(party.PartyId, party.CompanyAccountId),
                default);
            Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);
            return result.Ledger!.Currencies;
        }

        public Scope Open(string actor, Guid? company = null, bool authenticated = true)
        {
            var companyId = company ?? CompanyA;
            var companyContext = new CompanyContext();
            companyContext.Set(companyId);
            var currentUser = new FixedCurrentUser(actor, companyId, authenticated);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            if (GuardServices is not null) options.AddInterceptors(new FinanceOpeningCutoffGuard(GuardServices));
            var dbContext = new FinanceDbContext(options.Options, companyContext);
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, "Web", null, null);
            var periods = PeriodsFor?.Invoke(dbContext, companyContext, currentUser) ?? Periods;
            var service = new FinanceInstrumentOpeningBatchService(dbContext, new SyntheticParties(this), new SyntheticCandidates(),
                new SyntheticProfiles(), new SyntheticPeriod(this), companyContext, currentUser, new SyntheticAuthority(actor), collector,
                correlation, Clock, Late, Late, Cutoff, Release, periods);
            var late = new FinanceOpeningLateLedgerServiceV1(dbContext, companyContext, currentUser, new SyntheticAuthority(actor), collector,
                correlation, Clock, Cutoff, Release, Deadline, periods);
            return new Scope(dbContext, companyContext, service, late, new FinanceContext(companyId, actor, Correlation, null));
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

    private sealed class Scope(FinanceDbContext dbContext, CompanyContext company, FinanceInstrumentOpeningBatchService service,
        IFinanceOpeningLateLedgerServiceV1 late, FinanceContext context) : IAsyncDisposable
    {
        public FinanceDbContext Db => dbContext;
        public CompanyContext Company => company;
        public FinanceInstrumentOpeningBatchService Service => service;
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

    /// <summary>SENTETIK: the opening period as the run says (open by default). Not a Settings source.</summary>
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

    /// <summary>SENTETIK: an active scale-2 money profile for both currencies on any day — a test input, not a production scale.</summary>
    private sealed class SyntheticProfiles : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(CompanyA, currencyId,
            currencyId == Try ? "TRY" : "EUR", operation, new ProfileVersionV1(Guid.Parse("6a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c01"), 1), 2,
            true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>SENTETIK: every Finance read and amount allowed for the ledger check. Not a grant.</summary>
    private sealed class AllowedPermissions : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>
    /// SENTETIK fresh authority, company-wide: the preparer holds both names (so the self-decision rule, not a missing name,
    /// refuses them), the approver only the approve name. Not a grant.
    /// </summary>
    private sealed class SyntheticAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted(permission) ? new PermissionScope(true, true,
            new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);

        private bool Granted(string permission) => actor switch
        {
            Preparer => permission is ErpPermissions.FinanceOpeningBalancesPropose or ErpPermissions.FinanceOpeningBalancesApprove,
            Approver or SecondApprover => permission == ErpPermissions.FinanceOpeningBalancesApprove,
            _ => false,
        };
    }

    private sealed class FixedCurrentUser(string userId, Guid company, bool authenticated = true) : ICurrentUser
    {
        public bool IsAuthenticated => authenticated;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
