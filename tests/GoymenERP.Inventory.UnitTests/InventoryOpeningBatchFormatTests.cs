using System.Text;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>P2-b: the opening batch file is RFC 4180 UTF-8 CSV and every derived identity is stable per batch part. SENTETIK.</summary>
public sealed class InventoryOpeningBatchFormatTests
{
    [Fact]
    public void The_csv_reader_keeps_quoted_commas_quotes_and_line_breaks_and_ignores_a_bom_and_blank_lines()
    {
        var text = "﻿a,b,c\r\n\"x,1\",\"he said \"\"ok\"\"\",\"two\nlines\"\r\n\r\nlast,,\n";
        var rows = InventoryOpeningBatchService.ParseCsv(Encoding.UTF8.GetBytes(text));
        Assert.Equal(3, rows.Count);
        Assert.Equal(["a", "b", "c"], rows[0]);
        Assert.Equal(["x,1", "he said \"ok\"", "two\nlines"], rows[1]);
        Assert.Equal(["last", "", ""], rows[2]);
    }

    [Fact]
    public void An_unterminated_quote_or_invalid_utf8_is_refused()
    {
        Assert.Equal(InventoryOpeningBatchCodesV1.FileInvalid, Assert.Throws<InventoryOpeningBatchException>(
            () => InventoryOpeningBatchService.ParseCsv(Encoding.UTF8.GetBytes("a,\"b\n"))).Code);
        Assert.Equal(InventoryOpeningBatchCodesV1.FileInvalid, Assert.Throws<InventoryOpeningBatchException>(
            () => InventoryOpeningBatchService.ParseCsv([0x61, 0x2C, 0xC3, 0x28])).Code);
    }

    [Fact]
    public void Derived_identities_are_stable_distinct_per_purpose_and_part_and_version_5_shaped()
    {
        var owner = Guid.Parse("5e000000-0000-4000-8000-000000000001");
        var label = InventoryOpeningBatchService.Derive(owner, "label", 2);
        Assert.Equal(label, InventoryOpeningBatchService.Derive(owner, "label", 2));
        Assert.NotEqual(label, InventoryOpeningBatchService.Derive(owner, "label", 3));
        Assert.NotEqual(label, InventoryOpeningBatchService.Derive(owner, "lot", 2));
        Assert.NotEqual(label, InventoryOpeningBatchService.Derive(Guid.Parse("5e000000-0000-4000-8000-000000000002"), "label", 2));
        var text = label.ToString("D");
        Assert.Equal('5', text[14]);
        Assert.Contains(text[19], "89ab");
    }

    [Fact]
    public void The_template_header_matches_the_opening_template_contract()
    {
        var contract = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == InventoryOpeningBatchFormatV1.TemplateKind);
        Assert.Equal(kind.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("name").GetString()!),
            InventoryOpeningBatchFormatV1.Columns);
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
