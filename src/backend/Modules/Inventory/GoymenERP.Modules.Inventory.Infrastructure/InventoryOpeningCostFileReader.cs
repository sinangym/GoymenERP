using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Files;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// Z-05 opening cost file reader (pure; no database, no clock). The file is read with the one opening-file reader
/// (<see cref="OpeningCsvFile"/>); the unit cost uses the single-entry opening cost's own rule
/// (<see cref="InventoryStore.TryOpeningCost"/>), so a file line and a screen entry accept exactly the same values.
/// </summary>
public static class InventoryOpeningCostFileReader
{
    private const int KilogramScale = 3;
    private const int KilogramMaximumTextLength = 22;
    private const decimal MaximumKg = 999_999_999_999_999.999m;

    public static InventoryOpeningCostFilePreviewV1 Read(Guid companyId, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (companyId == Guid.Empty) throw new ArgumentException("A company is required.", nameof(companyId));
        if (content.Length == 0) throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.Empty);
        if (content.Length > InventoryOpeningCostFileFormatV1.MaximumFileBytes)
            throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.TooLarge);
        IReadOnlyList<IReadOnlyList<string>> rows;
        try { rows = OpeningCsvFile.Parse(content); }
        catch (FormatException) { throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.FileInvalid); }
        if (rows.Count == 0 || !rows[0].SequenceEqual(InventoryOpeningCostFileFormatV1.Columns, StringComparer.Ordinal))
            throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.Empty);
        if (rows.Count - 1 > InventoryOpeningCostFileFormatV1.MaximumLines)
            throw new InventoryOpeningCostFileException(InventoryOpeningCostFileCodesV1.TooLarge);

        var issues = new List<InventoryOpeningCostFileIssueV1>();
        var lines = new List<InventoryOpeningCostFileLineV1>();
        for (var index = 1; index < rows.Count; index++)
        {
            // Line numbers are the file's own row numbers (header = 1); blank rows are not counted by the reader.
            var lineNumber = index + 1;
            var cells = rows[index];
            if (cells.Count != InventoryOpeningCostFileFormatV1.Columns.Count)
            {
                issues.Add(new(lineNumber, "*", InventoryOpeningCostFileCodesV1.ColumnCount));
                continue;
            }

            if (ReadLine(lineNumber, cells, issues) is { } line) lines.Add(line);
        }

        foreach (var duplicate in lines.GroupBy(line => (line.MikroStockCode, line.StockClass, line.LocationCode))
                     .Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            issues.Add(new(duplicate.LineNumber, "mikroStockCode", InventoryOpeningCostFileCodesV1.DuplicatePosition));

        var refused = issues.Select(issue => issue.LineNumber).ToHashSet();
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        return new(FileId(companyId, sha), sha, rows.Count - 1, issues.Count == 0,
            lines.Where(line => !refused.Contains(line.LineNumber)).ToArray(),
            issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal).ToArray(),
            InventoryOpeningCostFileFormatV1.SourceVersion);
    }

    private static InventoryOpeningCostFileLineV1? ReadLine(int lineNumber, IReadOnlyList<string> cells,
        List<InventoryOpeningCostFileIssueV1> issues)
    {
        var before = issues.Count;
        string Cell(int column) => cells[column].Trim();
        var code = Text(lineNumber, Cell(0), "mikroStockCode", InventoryOpeningCostFileFormatV1.CodeMaximumLength, true, issues);
        var stockClass = Text(lineNumber, Cell(1), "stockClass", InventoryOpeningCostFileFormatV1.ClassMaximumLength, false, issues);
        var location = Text(lineNumber, Cell(2), "locationCode", InventoryOpeningCostFileFormatV1.CodeMaximumLength, true, issues);
        var kgText = Cell(3);
        string? kg = null;
        if (kgText.Length <= KilogramMaximumTextLength && kgText.All(character => char.IsAsciiDigit(character) || character == '.')
            && decimal.TryParse(kgText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity)
            && quantity > 0 && quantity <= MaximumKg && decimal.Round(quantity, KilogramScale) == quantity)
            kg = quantity.ToString("0.000", CultureInfo.InvariantCulture);
        else
            issues.Add(new(lineNumber, "quantityKg", InventoryOpeningCostFileCodesV1.QuantityInvalid));
        var costText = Cell(4);
        if (!InventoryStore.TryOpeningCost(costText, out _))
            issues.Add(new(lineNumber, "unitCostPerKg", InventoryOpeningCostFileCodesV1.UnitCostInvalid));
        var basis = Text(lineNumber, Cell(5), "basis", InventoryOpeningCostFileFormatV1.BasisMaximumLength, true, issues);
        return issues.Count != before ? null : new(lineNumber, code!, stockClass, location!, kg!, costText, basis!);
    }

    private static string? Text(int lineNumber, string value, string field, int maximum, bool required,
        List<InventoryOpeningCostFileIssueV1> issues)
    {
        if (value.Length == 0)
        {
            if (required) issues.Add(new(lineNumber, field, InventoryOpeningCostFileCodesV1.Required));
            return null;
        }

        if (value.Length > maximum || value.Any(char.IsControl))
        {
            issues.Add(new(lineNumber, field, InventoryOpeningCostFileCodesV1.TooLong));
            return null;
        }

        return value;
    }

    /// <summary>A name-based identity (RFC 4122 version 5 layout over SHA-256): same company + same bytes = same file.</summary>
    internal static Guid FileId(Guid companyId, string sha)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.inventory-opening-cost-file.v1|{companyId:N}|{sha}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }
}
