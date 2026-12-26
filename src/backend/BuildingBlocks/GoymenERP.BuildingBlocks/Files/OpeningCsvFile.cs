using System.Text;

namespace GoymenERP.BuildingBlocks.Files;

/// <summary>
/// The one opening-file reader (Z-05: "dosya biçimi ve okuyucu cari açılıştakinin aynısı"): RFC 4180 CSV in UTF-8 (BOM
/// allowed); quoted fields may hold commas, quotes ("") and line breaks; blank lines are skipped. Moved unchanged from the
/// Cari opening batch so every opening file reads alike. Invalid UTF-8 or an unterminated quote is a <see cref="FormatException"/>;
/// each module maps it to its own refusal code.
/// </summary>
public static class OpeningCsvFile
{
    public static IReadOnlyList<IReadOnlyList<string>> Parse(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException exception)
        {
            throw new FormatException("The opening file is not valid UTF-8.", exception);
        }

        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var rows = new List<IReadOnlyList<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"') { cell.Append('"'); index++; }
                else if (character == '"') quoted = false;
                else cell.Append(character);
                continue;
            }

            switch (character)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    break;
                case ',':
                    cells.Add(cell.ToString()); cell.Clear();
                    break;
                case '\r' when index + 1 < text.Length && text[index + 1] == '\n':
                    break;
                case '\r' or '\n':
                    cells.Add(cell.ToString()); cell.Clear();
                    if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
                    cells = [];
                    break;
                default:
                    cell.Append(character);
                    break;
            }
        }

        if (quoted) throw new FormatException("The opening file has an unterminated quoted field.");
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
        }

        return rows;
    }
}
