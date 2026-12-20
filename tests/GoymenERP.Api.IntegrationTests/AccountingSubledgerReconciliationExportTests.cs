using System.Text;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M2: the reconciliation file is the report's own figures written by the shared WP14 writers. SENTETIK data only;
/// the real-SQL proof that the HTTP file equals the JSON read is in the Accounting relational acceptance suite.
/// </summary>
public sealed class AccountingSubledgerReconciliationExportTests
{
    private static readonly Guid Company = Guid.Parse("e0421000-0000-4000-8000-000000000001");
    private static readonly Guid Lira = Guid.Parse("e0421000-0000-4000-8000-0000000000a1");
    private static readonly Guid Dollar = Guid.Parse("e0421000-0000-4000-8000-0000000000a2");
    private static readonly Guid Account = Guid.Parse("e0421000-0000-4000-8000-000000000153");
    private static readonly Guid Bank = Guid.Parse("e0421000-0000-4000-8000-0000000000b1");

    private static AccountingSubledgerReconciliationReportV1 Report()
    {
        var parts = new[]
        {
            new AccountingStockValuePartV1(AccountingStockValuePartsV1.OnHand, "Value", "1000.004", null, null, null),
            new AccountingStockValuePartV1(AccountingStockValuePartsV1.HeldElsewhere, "Value", "200", null, null, null),
            new AccountingStockValuePartV1(AccountingStockValuePartsV1.InTransit, "Unavailable", null, "transfer_cost_missing",
                null, null),
        };
        var detail = new AccountingStockValueDetailV1(
            new AccountingStockValuationV1(Lira, "Unavailable", null, "transfer_cost_missing", null, null, parts),
            null, null,
            [new AccountingStockValuationV1(Dollar, "Value", "33.5", null, null, null, [])]);
        var readAt = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.Zero);
        return new(new DateOnly(2026, 11, 30),
        [
            new(AccountingSubledgerKindsV1.Bank, Bank, Lira, [Account], ["=102.01"], "-30.5", "-30.5", "0",
                AccountingSubledgerReconciliationStatusesV1.Equal, null, AccountingSubledgerValuationBasesV1.AsOf, null, null, null),
            new(AccountingSubledgerKindsV1.Party, null, Lira, [Account], ["120.01"], "1440", "1410", "30",
                AccountingSubledgerReconciliationStatusesV1.Difference, null, AccountingSubledgerValuationBasesV1.AsOf, null, null,
                new AccountingSubledgerLateAcceptanceNoteV1(AccountingSubledgerNoteCodesV1.PartyLateAcceptance, 2, "30")),
            new(AccountingSubledgerKindsV1.Stock, null, Lira, [Account], ["153"], "1200", null, null,
                AccountingSubledgerReconciliationStatusesV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable,
                AccountingSubledgerValuationBasesV1.Current, readAt, detail, null),
        ],
            new AccountingSubledgerReconciliationSummaryV1(1, 1, 1),
            new AccountingSubledgerReconciliationReceiptV1(AccountingSubledgerReconciliationServiceV1.SourceId,
                "sha256:" + new string('A', 64), Company, "SENTETIK-actor", readAt));
    }

    [Fact]
    public void The_csv_rows_are_the_server_figures_with_turkish_labels_and_no_guessed_value()
    {
        var file = AccountingSubledgerReconciliationExportV1.Write(Report(), AccountingSubledgerReconciliationExportFormatV1.Csv);

        Assert.Equal(("text/csv", "mutabakat-2026-11-30.csv"), (file.MediaType, file.FileName));
        var text = Encoding.UTF8.GetString(file.Content.AsSpan(3));
        var lines = text.Split("\r\n");
        Assert.StartsWith("Alt defter türü,Banka/kasa hesabı,Para birimi,Kontrol hesapları,Mizan,Alt defter,Fark,Durum", lines[0],
            StringComparison.Ordinal);
        // The bank line: exact text, the formula-like code is neutralised, the empty stock cells stay empty.
        Assert.Equal($"Banka,{Bank:D},{Lira:D},'=102.01,-30.5,-30.5,0,Eşit,,Tarihli,,,,,,,,,,{Account:D}", lines[1]);
        // The party line carries the server's late-acceptance note (count and amount) beside its unchanged difference.
        Assert.Equal($"Cari,,{Lira:D},120.01,1440,1410,30,Fark var,,Tarihli,,,,,,,,2,30,{Account:D}", lines[2]);
        // The stock line: no sub-ledger figure, no difference, the unreadable part is empty (never 0); USD is information.
        Assert.Equal($"Stok,,{Lira:D},153,1200,,,Okunamadı,Alt defter bu tarih için tutar veremedi.,Güncel değer,"
            + $"2026-12-20T09:30:00.0000000Z,1000.004,200,,,,{Dollar:D}: 33.5,,,{Account:D}", lines[3]);
        Assert.Contains(AccountingSubledgerReconciliationExportTexts.LateNote, text, StringComparison.Ordinal);
        Assert.Contains("Kanıt özeti,sha256:" + new string('A', 64), text, StringComparison.Ordinal);
        Assert.Contains("Mutabakat tarihi,2026-11-30", text, StringComparison.Ordinal);
        Assert.Contains("Okunamayan satır,1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_xlsx_is_one_sheet_of_the_same_rows()
    {
        var file = AccountingSubledgerReconciliationExportV1.Write(Report(), AccountingSubledgerReconciliationExportFormatV1.Xlsx);

        Assert.Equal((AccountingSubledgerReconciliationExportV1.XlsxMediaType, "mutabakat-2026-11-30.xlsx"),
            (file.MediaType, file.FileName));
        var cells = ReconciliationExportFileReader.XlsxCells(file.Content);
        // Header row, by hand: the late-acceptance columns are R and S.
        Assert.Equal(("Alt defter türü", "Mizan", "Fark", "Geç kabul edilen açık kalem sayısı", "Geç kabul edilen açık kalem tutarı"),
            (cells["A1"], cells["E1"], cells["G1"], cells["R1"], cells["S1"]));
        // Row 2 (bank): equal, no note cells at all.
        Assert.Equal(("Banka", "'=102.01", "-30.5", "0", "Eşit"), (cells["A2"], cells["D2"], cells["E2"], cells["G2"], cells["H2"]));
        Assert.False(cells.ContainsKey("R2"));
        Assert.False(cells.ContainsKey("S2"));
        // Row 3 (party): the server's difference and, beside it, the note's count and amount.
        Assert.Equal(("Cari", "1440", "1410", "30", "Fark var", "2", "30"),
            (cells["A3"], cells["E3"], cells["F3"], cells["G3"], cells["H3"], cells["R3"], cells["S3"]));
        // Row 4 (stock): no sub-ledger figure or difference, the unreadable part empty, the read moment and USD info.
        Assert.Equal(("Stok", "1200", "Okunamadı", "1000.004", "200", $"{Dollar:D}: 33.5"),
            (cells["A4"], cells["E4"], cells["H4"], cells["L4"], cells["M4"], cells["Q4"]));
        Assert.False(cells.ContainsKey("F4"));
        Assert.False(cells.ContainsKey("N4"));
        Assert.False(cells.ContainsKey("R4"));
        // The evidence lines after the table (label in A, value in B).
        Assert.Equal(["sha256:" + new string('A', 64)], ReconciliationExportFileReader.LabelValues(cells, "Kanıt özeti"));
        Assert.Contains(AccountingSubledgerReconciliationExportTexts.LateNote, ReconciliationExportFileReader.LabelValues(cells, "Not"));
        Assert.Equal(["2026-11-30"], ReconciliationExportFileReader.LabelValues(cells, "Mutabakat tarihi"));
    }

    [Theory]
    [InlineData("csv", AccountingSubledgerReconciliationExportFormatV1.Csv)]
    [InlineData("xlsx", AccountingSubledgerReconciliationExportFormatV1.Xlsx)]
    [InlineData("CSV", null)]
    [InlineData("pdf", null)]
    [InlineData("", null)]
    public void Only_the_two_lowercase_formats_are_accepted(string value, AccountingSubledgerReconciliationExportFormatV1? expected) =>
        Assert.Equal(expected, AccountingSubledgerReconciliationExportV1.TryFormat(value));
}
