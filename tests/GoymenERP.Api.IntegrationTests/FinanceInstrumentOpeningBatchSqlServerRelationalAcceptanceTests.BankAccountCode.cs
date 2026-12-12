using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4) against a REAL SQL Server: the opening file names a bank account by its short
/// code (<c>collectionBankAccountCode</c>, <c>ownBankAccountCode</c>), never by its display name. SENTETIK data only.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Instrument_opening_lines_name_a_bank_account_by_its_code_in_any_letter_case_and_never_by_its_display_name()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000331", "SENTETIK KAPPA", isCustomer: true);
        run.Party("CAR-000332", "SENTETIK LAMBDA TEDARIK", isSupplier: true);
        var bank = await run.SeedBankAsync("SNT-KOD-01", Try, displayName: "SNT-AD-01");

        await using (var scope = run.Open(Preparer))
        {
            // The display name is not a code: both bank columns are unknown when they carry it.
            var byName = await scope.Service.PreviewAsync("SENTETIK-ad.csv", Csv(
                "MIKRO,K-1,Received,Cheque,AtBank,SNT-C-501,SENTETIK Keşideci,SENTETIK Banka,,CAR-000331,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,SNT-AD-01,,",
                "MIKRO,K-2,Given,Cheque,Issued,SNT-V-502,,,,CAR-000332,2026-12-10,2026-12-31,2027-02-10,TRY,70,,,,,SNT-AD-01"), default);
            Assert.Equal([(2, "collectionBankAccountCode", FinanceInstrumentOpeningBatchCodesV1.BankAccountUnknown),
                    (3, "ownBankAccountCode", FinanceInstrumentOpeningBatchCodesV1.BankAccountUnknown)],
                byName.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        // The code resolves the account whatever its letter case; the staged line keeps the account's id and display name.
        var decided = await run.SubmitAndApproveAsync(Csv(
            "MIKRO,K-1,Received,Cheque,AtBank,SNT-C-501,SENTETIK Keşideci,SENTETIK Banka,,CAR-000331,2026-11-20,2026-12-31,2027-01-15,TRY,100,,,snt-kod-01,,",
            "MIKRO,K-2,Given,Cheque,Issued,SNT-V-502,,,,CAR-000332,2026-12-10,2026-12-31,2027-02-10,TRY,70,,,,,SNT-KOD-01"), "kod", preview =>
            Assert.Empty(preview.Issues));
        Assert.Equal((FinanceInstrumentOpeningBatchStatusesV1.Approved, 2), (decided.Batch.Status, decided.AppliedLines));
        await using (var scope = run.Open(Approver))
        {
            var lines = await scope.Service.ReadLinesAsync(decided.Batch.BatchId, forDecision: true, 0, 10, default);
            Assert.All(lines.Items, line => Assert.Equal((bank, "SNT-AD-01"), (line.BankAccountId!.Value, line.BankAccountName)));
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstruments WHERE SerialNumber = N'SNT-C-501' AND TreasuryAccountId = @bank", ("@bank", bank)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.GivenInstruments WHERE SerialNumber = N'SNT-V-502' AND BankAccountId = @bank", ("@bank", bank)));
    }
}
