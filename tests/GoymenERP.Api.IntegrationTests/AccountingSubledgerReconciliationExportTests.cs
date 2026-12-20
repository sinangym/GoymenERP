using System.IO.Compression;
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
                AccountingSubledgerReconciliationStatusesV1.Equal, null, AccountingSubledgerValuationBasesV1.AsOf, null, null),
            new(AccountingSubledgerKindsV1.Stock, null, Lira, [Account], ["153"], "1200", null, null,
                AccountingSubledgerReconciliationStatusesV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable,
                AccountingSubledgerValuationBasesV1.Current, readAt, detail),
        ],
            new AccountingSubledgerReconciliationSummaryV1(1, 0, 1),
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
        Assert.Equal($"Banka,{Bank:D},{Lira:D},'=102.01,-30.5,-30.5,0,Eşit,,Tarihli,,,,,,,,{Account:D}", lines[1]);
        // The stock line: no sub-ledger figure, no difference, the unreadable part is empty (never 0); USD is information.
        Assert.Equal($"Stok,,{Lira:D},153,1200,,,Okunamadı,Alt defter bu tarih için tutar veremedi.,Güncel değer,"
            + $"2026-12-20T09:30:00.0000000Z,1000.004,200,,,,{Dollar:D}: 33.5,{Account:D}", lines[2]);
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
        using var zip = new ZipArchive(new MemoryStream(file.Content), ZipArchiveMode.Read);
        var sheet = Assert.Single(zip.Entries, entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal));
        using var reader = new StreamReader(sheet.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();
        Assert.Contains("<v>1000.004</v>", xml, StringComparison.Ordinal);
        Assert.Contains("Okunamadı", xml, StringComparison.Ordinal);
        Assert.Contains("sha256:" + new string('A', 64), xml, StringComparison.Ordinal);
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
