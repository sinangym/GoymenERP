namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// Z-05 (YOL-D92) opening cost file — the base-independent part only: the file format and its reader, the row errors, the
/// all-or-nothing preview and the resubmission identity. One line is one POSITION: Mikro stock code (+ class) × location,
/// the counted kg, the unit cost (base currency per kg) and the basis note. Not here (they wait for the decided position key
/// and its base): resolving the Mikro code to cards, comparing the file kg with the company's own measured stock, refusing
/// customer goods, storing the batch and its approval (existing OpeningCostSubmit / OpeningCostApprove, preparer ≠ approver).
/// Nothing is stored by a preview.
/// </summary>
public static class InventoryOpeningCostFileFormatV1
{
    /// <summary>The header, exactly, in this order (the Cari / stock opening files' own reader and style).</summary>
    public static IReadOnlyList<string> Columns { get; } =
        ["mikroStockCode", "stockClass", "locationCode", "quantityKg", "unitCostPerKg", "basis"];

    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumLines = 20_000;
    public const int CodeMaximumLength = 64;
    public const int ClassMaximumLength = 32;
    public const int BasisMaximumLength = 1000;
    public const string SourceVersion = "inventory.opening-cost-file.v1";
}

public static class InventoryOpeningCostFileCodesV1
{
    public const string FileInvalid = "inventory_opening_cost_file_invalid";
    public const string Empty = "inventory_opening_cost_file_empty";
    public const string TooLarge = "inventory_opening_cost_file_too_large";
    public const string HeaderInvalid = "inventory_opening_cost_file_header_invalid";
    public const string ColumnCount = "inventory_opening_cost_file_column_count";
    public const string Required = "inventory_opening_cost_file_value_required";
    public const string TooLong = "inventory_opening_cost_file_value_too_long";
    public const string QuantityInvalid = "inventory_opening_cost_file_quantity_invalid";
    /// <summary>A missing cost is "yok": the line is refused, never read as zero (SAT-D304); zero and negative are refused too.</summary>
    public const string UnitCostInvalid = "inventory_opening_cost_file_unit_cost_invalid";
    /// <summary>Two lines for the same position: every later line is refused, nothing is averaged (Z-05 decision).</summary>
    public const string DuplicatePosition = "inventory_opening_cost_file_duplicate_position";
}

public sealed record InventoryOpeningCostFileIssueV1(int LineNumber, string Field, string Code);

/// <summary>One accepted line, with canonical text values (kg at 3 decimals, cost as entered after the scale check).</summary>
public sealed record InventoryOpeningCostFileLineV1(int LineNumber, string MikroStockCode, string? StockClass, string LocationCode,
    string QuantityKg, string UnitCostPerKg, string Basis);

/// <summary>
/// All or nothing: <c>Acceptable</c> only when there is no issue at all; every faulty line is listed with its file line
/// number (the header is line 1). <c>FileId</c> is derived from the company and the file bytes, so the same file sent again
/// is the same file (resubmission guard) and never a second batch.
/// </summary>
public sealed record InventoryOpeningCostFilePreviewV1(Guid FileId, string Sha256, int LineCount, bool Acceptable,
    IReadOnlyList<InventoryOpeningCostFileLineV1> Lines, IReadOnlyList<InventoryOpeningCostFileIssueV1> Issues, string SourceVersion);

public sealed class InventoryOpeningCostFileException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>The preview request: the file's own name and bytes (base64 in JSON), exactly as the Cari opening preview.</summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewInventoryOpeningCostFileV1(
    [property: System.Text.Json.Serialization.JsonRequired] string FileName,
    [property: System.Text.Json.Serialization.JsonRequired] byte[] Content);

public static class InventoryOpeningCostFileApiV1
{
    public const string PreviewPath = "/api/v1/inventory/opening-cost-files/preview";
    public const string PreviewOperationId = "PreviewInventoryOpeningCostFileV1";
    public const int FileNameMaximumLength = 260;
}

/// <summary>Reads and checks a file under the opening cost submit permission; stores nothing.</summary>
public interface IInventoryOpeningCostFilePreviewServiceV1
{
    Task<InventoryOpeningCostFilePreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken = default);
}

/// <summary>401/403/503 refusals of the preview (the file's own refusals are <see cref="InventoryOpeningCostFileException"/>).</summary>
public sealed class InventoryOpeningCostFileAccessException(int statusCode) : Exception($"opening cost file access {statusCode}")
{
    public int StatusCode { get; } = statusCode;
}
