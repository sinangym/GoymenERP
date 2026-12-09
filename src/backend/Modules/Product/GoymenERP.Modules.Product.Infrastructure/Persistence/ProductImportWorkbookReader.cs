using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using GoymenERP.Modules.Product.Application.Contracts;
namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// Minimal deterministic OOXML reader for the first worksheet. It accepts the cell forms Excel writes for text and
/// scalar values, never executes formulas/macros/external links and never expands a row beyond the three mapped cells.
/// </summary>
public sealed class ProductImportWorkbookReader : IProductImportWorkbookReaderV1
{
    // A valid import can reference at most three cells per accepted row plus the header row.
    private const int MaximumSharedStrings = (ProductImportApiV1.MaximumRows + 1) * 3;

    public ProductImportPreviewV1 Read(ReadOnlyMemory<byte> workbook, ProductImportColumnMappingV1 mapping,
        IReadOnlySet<string> existingCodes, IReadOnlyDictionary<Guid, string> existingGroups)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(existingCodes);
        ArgumentNullException.ThrowIfNull(existingGroups);
        var groupsByPrefix = GroupsByPrefix(existingGroups);
        // Freeze caller-owned memory once. Hashing and parsing must observe the same immutable byte sequence.
        var frozenWorkbook = workbook.ToArray();
        var fileHash = Convert.ToHexString(SHA256.HashData(frozenWorkbook));
        var errors = new List<ProductImportErrorV1>();
        var accepted = new List<ProductImportSourceRowV1>();

        try
        {
            using var stream = new MemoryStream(frozenWorkbook, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            var shared = ReadSharedStrings(archive);
            var columns = RequiredColumns(mapping);
            var mappedHeaders = columns.Values.Select(value => value.Trim()).ToHashSet(StringComparer.Ordinal);
            var selectedColumns = new HashSet<int>();
            using var rows = ReadFirstSheet(archive, shared, mappedHeaders, selectedColumns).GetEnumerator();
            if (!rows.MoveNext())
            {
                errors.Add(Error(null, "workbook", ProductImportCodesV1.InvalidWorkbook, "Çalışma sayfası boş."));
                return Preview(fileHash, mapping, 0, accepted, errors);
            }

            var headers = rows.Current.Cells.Where(cell => cell.IsLosslessText)
                .ToDictionary(cell => cell.Value.Trim(), cell => cell.Column, StringComparer.Ordinal);
            foreach (var (field, header) in columns)
                if (string.IsNullOrWhiteSpace(header) || !headers.ContainsKey(header.Trim()))
                    errors.Add(Error(1, field, ProductImportCodesV1.RequiredColumnMissing, $"'{header}' kolonu bulunamadı."));
            if (errors.Count > 0)
            {
                var observedRows = 0;
                while (observedRows <= ProductImportApiV1.MaximumRows && rows.MoveNext())
                    if (rows.Current.HasAnyValue) observedRows++;
                if (observedRows > ProductImportApiV1.MaximumRows)
                    return TooManyRowsPreview(fileHash, mapping, observedRows, accepted, errors);
                return Preview(fileHash, mapping, observedRows, accepted, errors);
            }

            foreach (var header in columns.Values) selectedColumns.Add(headers[header.Trim()]);

            var sourceRowCount = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Consume the worksheet once and retain only the three mapped cells for each row.
            while (rows.MoveNext())
            {
                var row = rows.Current;
                if (!row.HasAnyValue) continue;
                sourceRowCount++;
                if (sourceRowCount > ProductImportApiV1.MaximumRows)
                    return TooManyRowsPreview(fileHash, mapping, sourceRowCount, accepted, errors);
                var legacyCell = Cell(row, headers[mapping.LegacyCode.Trim()]);
                var nameCell = Cell(row, headers[mapping.Name.Trim()]);
                var groupCell = Cell(row, headers[mapping.GroupId.Trim()]);
                var legacy = (legacyCell?.Value ?? string.Empty).Trim();
                var name = nameCell?.Value ?? string.Empty;
                var groupText = (groupCell?.Value ?? string.Empty).Trim();
                var before = errors.Count;
                if (legacy.Length == 0)
                    errors.Add(Error(row.Number, "legacyCode", ProductImportCodesV1.Required, "Eski kod zorunludur."));
                else if (legacyCell is not { IsLosslessText: true })
                    errors.Add(Error(row.Number, "legacyCode", ProductImportCodesV1.InvalidLegacyCode,
                        "Eski kod metin hücresi olmalıdır."));
                else if (!ProductCodeRegistration.IsStorageCompatibleLegacyCode(legacy))
                    errors.Add(Error(row.Number, "legacyCode", ProductImportCodesV1.InvalidLegacyCode, "Eski kod biçimi geçersiz."));
                else if (!seen.Add(legacy))
                    errors.Add(Error(row.Number, "legacyCode", ProductImportCodesV1.RepeatedLegacyCode, "Dosyada aynı eski kod birden çok kez bulunuyor."));
                else if (existingCodes.Contains(legacy))
                    errors.Add(Error(row.Number, "legacyCode", ProductImportCodesV1.ExistingLegacyCode, "Eski kod daha önce kaydedilmiş; mevcut kart güncellenmez."));

                string normalizedName = string.Empty;
                try
                {
                    if (nameCell is not { IsLosslessText: true }) throw new ArgumentException();
                    normalizedName = Domain.Products.Product.NormalizeName(name);
                }
                catch (ArgumentException)
                {
                    errors.Add(Error(row.Number, "name", ProductImportCodesV1.InvalidName, "Ürün adı geçersiz."));
                }

                var groupId = Guid.Empty;
                if (groupCell is not { IsLosslessText: true }
                    || !TryResolveGroup(groupText, existingGroups, groupsByPrefix, out groupId))
                    errors.Add(Error(row.Number, "groupId", ProductImportCodesV1.InvalidGroup, "Ürün grubu bulunamadı."));

                if (errors.Count == before)
                    accepted.Add(new(row.Number, legacy, normalizedName, groupId));
            }

            return Preview(fileHash, mapping, sourceRowCount, accepted, errors);
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlException or IOException or FormatException
                                          or ArgumentException)
        {
            errors.Add(Error(null, "workbook", ProductImportCodesV1.InvalidWorkbook, "Dosya geçerli bir .xlsx çalışma kitabı değil."));
            return Preview(fileHash, mapping, 0, accepted, errors);
        }
    }

    // Sinan 2026-12-07 "Kısa kod da kabul": the group cell takes the group id (UUID, unchanged) or the exact released
    // prefix (e.g. BRP). The prefix is matched ordinally after the row's trim, so "brp" is refused (Sinan, Issue #1189
    // SINAN-CEVAP 7475865295: upper case, exact match).
    // Prefixes are not unique in the schema; a prefix held by two groups resolves to nothing (fail closed).
    private static IReadOnlyDictionary<string, Guid?> GroupsByPrefix(IReadOnlyDictionary<Guid, string> groups) =>
        groups.GroupBy(group => group.Value, StringComparer.Ordinal)
            .ToDictionary(prefix => prefix.Key, prefix => prefix.Count() == 1 ? prefix.Single().Key : (Guid?)null,
                StringComparer.Ordinal);

    private static bool TryResolveGroup(string text, IReadOnlyDictionary<Guid, string> groups,
        IReadOnlyDictionary<string, Guid?> groupsByPrefix, out Guid groupId)
    {
        if (Guid.TryParseExact(text, "D", out groupId))
            return groupId != Guid.Empty && groups.ContainsKey(groupId);
        groupId = Guid.Empty;
        if (text.Length == 0 || !groupsByPrefix.TryGetValue(text, out var resolved) || resolved is not { } unique
            || unique == Guid.Empty)
            return false;
        groupId = unique;
        return true;
    }

    private static ProductImportPreviewV1 TooManyRowsPreview(
        string fileHash,
        ProductImportColumnMappingV1 mapping,
        int sourceRowCount,
        List<ProductImportSourceRowV1> accepted,
        List<ProductImportErrorV1> errors)
    {
        accepted.Clear();
        errors.Clear();
        errors.Add(Error(null, "workbook", ProductImportCodesV1.TooManyRows,
            $"En fazla {ProductImportApiV1.MaximumRows} veri satırı kabul edilir."));
        return Preview(fileHash, mapping, sourceRowCount, accepted, errors);
    }

    private static ProductImportPreviewV1 Preview(string fileHash, ProductImportColumnMappingV1 mapping, int count,
        IReadOnlyList<ProductImportSourceRowV1> rows, IReadOnlyList<ProductImportErrorV1> errors)
    {
        var canonical = string.Join("\n", new[] { fileHash, mapping.LegacyCode.Trim(), mapping.Name.Trim(), mapping.GroupId.Trim() }
            .Concat(rows.Select(row => $"{row.RowNumber}|{row.LegacyCode}|{row.Name}|{row.GroupId:D}"))
            .Concat(errors.Select(error => $"{error.RowNumber}|{error.Field}|{error.Code}")));
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return new(fileHash, token, count, rows.ToArray(), errors.ToArray());
    }

    private static IReadOnlyList<string> ReadSharedStrings(ZipArchive archive)
    {
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return [];
        using var reader = XmlReader.Create(entry.Open(), SafeXml());
        var values = new List<string>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
            if (values.Count == MaximumSharedStrings) break;
            using var item = reader.ReadSubtree();
            var value = new StringBuilder();
            while (item.Read())
                if (item.NodeType == XmlNodeType.Element && item.LocalName == "t")
                    value.Append(item.ReadElementContentAsString());
            values.Add(value.ToString());
        }
        return values;
    }

    private static IEnumerable<SheetRow> ReadFirstSheet(
        ZipArchive archive,
        IReadOnlyList<string> shared,
        IReadOnlySet<string> mappedHeaders,
        ISet<int> selectedColumns)
    {
        var entry = FirstWorksheet(archive);
        using var reader = XmlReader.Create(entry.Open(), SafeXml());
        var cells = new List<SheetCell>();
        var rowNumber = 0;
        var firstRow = true;
        var hasAnyValue = false;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row")
            {
                cells.Clear();
                hasAnyValue = false;
                rowNumber = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed : rowNumber + 1;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "c")
            {
                var reference = reader.GetAttribute("r") ?? throw new InvalidDataException("Hücre başvurusu yok.");
                var type = reader.GetAttribute("t");
                var column = Column(reference);
                var value = ReadCell(reader.ReadSubtree(), type, shared);
                hasAnyValue |= !string.IsNullOrWhiteSpace(value.Value);
                if (firstRow)
                {
                    var header = value.Value.Trim();
                    if (value.IsLosslessText && mappedHeaders.Contains(header))
                    {
                        if (cells.Any(cell => string.Equals(cell.Value.Trim(), header, StringComparison.Ordinal)))
                            throw new InvalidDataException("Eşlenen kolon başlığı yineleniyor.");
                        cells.Add(new(column, value.Value, true));
                    }
                }
                else if (selectedColumns.Contains(column))
                {
                    if (cells.Any(cell => cell.Column == column))
                        throw new InvalidDataException("Aynı hücre bir satırda yineleniyor.");
                    cells.Add(new(column, value.Value, value.IsLosslessText));
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "row")
            {
                yield return new(rowNumber, cells.ToArray(), hasAnyValue);
                firstRow = false;
            }
        }
    }

    private static ZipArchiveEntry FirstWorksheet(ZipArchive archive)
    {
        const string relationshipsNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var workbook = archive.GetEntry("xl/workbook.xml")
            ?? throw new InvalidDataException("Çalışma kitabı tanımı bulunamadı.");
        string? relationshipId = null;
        using (var reader = XmlReader.Create(workbook.Open(), SafeXml()))
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheet")
                {
                    relationshipId = reader.GetAttribute("id", relationshipsNamespace);
                    break;
                }
        if (string.IsNullOrWhiteSpace(relationshipId))
            throw new InvalidDataException("İlk çalışma sayfası ilişkisi bulunamadı.");

        var relationships = archive.GetEntry("xl/_rels/workbook.xml.rels")
            ?? throw new InvalidDataException("Çalışma kitabı ilişkileri bulunamadı.");
        string? target = null;
        using (var reader = XmlReader.Create(relationships.Open(), SafeXml()))
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship"
                    && string.Equals(reader.GetAttribute("Id"), relationshipId, StringComparison.Ordinal))
                {
                    if (string.Equals(reader.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)
                        || !(reader.GetAttribute("Type") ?? string.Empty).EndsWith("/worksheet", StringComparison.Ordinal))
                        throw new InvalidDataException("İlk çalışma sayfası ilişkisi geçersiz.");
                    target = reader.GetAttribute("Target");
                    break;
                }
        var path = ResolveWorkbookTarget(target);
        return archive.GetEntry(path) ?? throw new InvalidDataException("İlk çalışma sayfası bulunamadı.");
    }

    private static string ResolveWorkbookTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Contains('\\')
            || target.Contains(':') || target.Contains('?') || target.Contains('#'))
            throw new InvalidDataException("Çalışma sayfası hedefi geçersiz.");
        var parts = new List<string>();
        if (!target.StartsWith("/", StringComparison.Ordinal)) parts.Add("xl");
        foreach (var part in target.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count == 0) throw new InvalidDataException("Çalışma sayfası hedefi paket dışına çıkıyor.");
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        var path = string.Join('/', parts);
        if (!path.StartsWith("xl/", StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal))
            throw new InvalidDataException("Çalışma sayfası hedefi geçersiz.");
        return path;
    }

    private static SheetValue ReadCell(XmlReader reader, string? type, IReadOnlyList<string> shared)
    {
        string? value = null;
        var inline = new StringBuilder();
        var formula = false;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "f") formula = true;
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "v") value = reader.ReadElementContentAsString();
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t") inline.Append(reader.ReadElementContentAsString());
        }
        if (formula) throw new InvalidDataException("Formül hücreleri içe aktarılamaz.");
        if (type == "inlineStr") return new(inline.ToString(), true);
        if (type == "s")
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0 || index >= shared.Count)
                throw new InvalidDataException("Paylaşılan metin başvurusu sınır dışında.");
            return new(shared[index], true);
        }
        if (type == "str") return new(value ?? inline.ToString(), true);
        return new(value ?? inline.ToString(), false);
    }

    private static int Column(string reference)
    {
        var value = 0;
        try
        {
            foreach (var character in reference.TakeWhile(char.IsAsciiLetter))
                value = checked(value * 26 + (char.ToUpperInvariant(character) - 'A' + 1));
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("Hücre sütunu geçersiz.", exception);
        }

        if (value == 0) throw new InvalidDataException("Hücre sütunu geçersiz.");
        return value;
    }

    private static SheetCell? Cell(SheetRow row, int column) => row.Cells.FirstOrDefault(cell => cell.Column == column);

    private static IReadOnlyDictionary<string, string> RequiredColumns(ProductImportColumnMappingV1 mapping) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["legacyCode"] = mapping.LegacyCode,
            ["name"] = mapping.Name,
            ["groupId"] = mapping.GroupId,
        };

    private static ProductImportErrorV1 Error(int? row, string field, string code, string message) => new(row, field, code, message);

    private static XmlReaderSettings SafeXml() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 16_000_000,
    };

    private sealed record SheetRow(int Number, IReadOnlyList<SheetCell> Cells, bool HasAnyValue);
    private sealed record SheetCell(int Column, string Value, bool IsLosslessText);
    private sealed record SheetValue(string Value, bool IsLosslessText);
}
