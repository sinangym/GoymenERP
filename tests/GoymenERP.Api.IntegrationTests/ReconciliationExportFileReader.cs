using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M2 test support: reads an exported reconciliation file INDEPENDENTLY of the writer that produced it, so a test
/// can state the expected cells by hand. CSV: the UTF-8 text split into CRLF lines (BOM removed). XLSX: the zip opened and
/// <c>xl/worksheets/sheet1.xml</c> read cell by cell (reference → value); a shared-string cell is resolved through
/// <c>xl/sharedStrings.xml</c>, an inline-string cell through its own text.
/// </summary>
internal static class ReconciliationExportFileReader
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static string[] CsvLines(byte[] content)
    {
        var text = Encoding.UTF8.GetString(content);
        return text.TrimStart('\uFEFF').Split("\r\n");
    }

    public static IReadOnlyDictionary<string, string> XlsxCells(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var shared = zip.GetEntry("xl/sharedStrings.xml") is { } strings
            ? Load(strings).Descendants(Main + "si").Select(item => string.Concat(item.Descendants(Main + "t").Select(t => t.Value))).ToArray()
            : [];
        var sheet = Load(zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidOperationException("sheet1.xml missing"));
        var cells = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var cell in sheet.Descendants(Main + "c"))
        {
            var reference = (string?)cell.Attribute("r") ?? throw new InvalidOperationException("cell without reference");
            var type = (string?)cell.Attribute("t");
            cells[reference] = type switch
            {
                "inlineStr" => string.Concat(cell.Descendants(Main + "t").Select(t => t.Value)),
                "s" => shared[int.Parse(cell.Element(Main + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture)],
                _ => cell.Element(Main + "v")?.Value ?? string.Empty,
            };
        }

        return cells;
    }

    /// <summary>The value in column B of the first row whose column A is <paramref name="label"/> (the evidence lines).</summary>
    public static IReadOnlyList<string> LabelValues(IReadOnlyDictionary<string, string> cells, string label) =>
        [.. cells.Where(pair => pair.Key.StartsWith('A') && char.IsDigit(pair.Key[1]) && pair.Value == label)
            .Select(pair => cells.GetValueOrDefault("B" + pair.Key[1..], string.Empty))];

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
