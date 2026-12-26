using System.Text;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryOpeningCostFileReaderTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private const string Header = "mikroStockCode,stockClass,locationCode,quantityKg,unitCostPerKg,basis";

    private static byte[] File(params string[] lines) => Encoding.UTF8.GetBytes(string.Join("\r\n", [Header, .. lines]) + "\r\n");

    [Fact]
    public void A_file_of_300_positions_is_accepted_whole()
    {
        var lines = Enumerable.Range(1, 300).Select(i => $"MK-{i:D4},,DEPO-1,{i}.5,12.3456,\"SENTETIK sayım, {i}\"").ToArray();
        var preview = InventoryOpeningCostFileReader.Read(Company, File(lines));
        Assert.True(preview.Acceptable);
        Assert.Equal((300, 300), (preview.LineCount, preview.Lines.Count));
        Assert.Empty(preview.Issues);
        Assert.Equal(("1.500", "12.3456", "SENTETIK sayım, 1", 2), (preview.Lines[0].QuantityKg, preview.Lines[0].UnitCostPerKg,
            preview.Lines[0].Basis, preview.Lines[0].LineNumber));
    }

    [Fact]
    public void Every_faulty_line_is_returned_with_its_line_number_and_the_file_is_not_acceptable()
    {
        var preview = InventoryOpeningCostFileReader.Read(Company, File(
            "MK-1,,DEPO-1,10,5,SENTETIK",
            "MK-2,,DEPO-1,10,,SENTETIK",
            "MK-3,,DEPO-1,10,0,SENTETIK",
            "MK-4,,DEPO-1,0,5,SENTETIK",
            "MK-5,,DEPO-1,1.2345,5,SENTETIK",
            ",,DEPO-1,10,5,",
            "MK-7,,DEPO-1,10,5.123456789,SENTETIK",
            "MK-8,,DEPO-1,10,5"));
        Assert.False(preview.Acceptable);
        Assert.Equal(new[]
        {
            (3, "unitCostPerKg", InventoryOpeningCostFileCodesV1.UnitCostInvalid),
            (4, "unitCostPerKg", InventoryOpeningCostFileCodesV1.UnitCostInvalid),
            (5, "quantityKg", InventoryOpeningCostFileCodesV1.QuantityInvalid),
            (6, "quantityKg", InventoryOpeningCostFileCodesV1.QuantityInvalid),
            (7, "basis", InventoryOpeningCostFileCodesV1.Required),
            (7, "mikroStockCode", InventoryOpeningCostFileCodesV1.Required),
            (8, "unitCostPerKg", InventoryOpeningCostFileCodesV1.UnitCostInvalid),
            (9, "*", InventoryOpeningCostFileCodesV1.ColumnCount),
        }, preview.Issues.Select(x => (x.LineNumber, x.Field, x.Code)));
        Assert.Equal(new[] { 2 }, preview.Lines.Select(x => x.LineNumber));
    }

    [Fact]
    public void A_second_line_for_the_same_position_is_refused_and_nothing_is_averaged()
    {
        var preview = InventoryOpeningCostFileReader.Read(Company, File(
            "MK-1,A,DEPO-1,10,5,SENTETIK", "MK-1,B,DEPO-1,10,6,SENTETIK", "MK-1,A,DEPO-2,10,7,SENTETIK", "MK-1,A,DEPO-1,4,9,SENTETIK"));
        Assert.False(preview.Acceptable);
        var issue = Assert.Single(preview.Issues);
        Assert.Equal((5, InventoryOpeningCostFileCodesV1.DuplicatePosition), (issue.LineNumber, issue.Code));
        Assert.Equal(new[] { "5", "6", "7" }, preview.Lines.Select(x => x.UnitCostPerKg));
    }

    [Fact]
    public void The_same_file_is_the_same_file_and_another_company_or_another_byte_is_not()
    {
        var file = File("MK-1,,DEPO-1,10,5,SENTETIK");
        var first = InventoryOpeningCostFileReader.Read(Company, file);
        Assert.Equal(first.FileId, InventoryOpeningCostFileReader.Read(Company, (byte[])file.Clone()).FileId);
        Assert.NotEqual(first.FileId, InventoryOpeningCostFileReader.Read(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), file).FileId);
        Assert.NotEqual(first.FileId, InventoryOpeningCostFileReader.Read(Company, File("MK-1,,DEPO-1,10,5,SENTETIK ")).FileId);
    }

    [Theory]
    [InlineData("", InventoryOpeningCostFileCodesV1.Empty)]
    [InlineData(Header, InventoryOpeningCostFileCodesV1.Empty)]
    [InlineData("mikroStockCode,locationCode,quantityKg,unitCostPerKg,basis\r\nMK,D,1,1,S", InventoryOpeningCostFileCodesV1.HeaderInvalid)]
    [InlineData(Header + "\r\n\"MK-1,,DEPO,1,1,S", InventoryOpeningCostFileCodesV1.FileInvalid)]
    public void A_file_without_lines_a_wrong_header_or_a_broken_quote_is_refused_whole(string text, string code)
    {
        var exception = Assert.Throws<InventoryOpeningCostFileException>(() => InventoryOpeningCostFileReader.Read(Company, Encoding.UTF8.GetBytes(text)));
        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public void Invalid_utf8_is_refused_whole()
    {
        var exception = Assert.Throws<InventoryOpeningCostFileException>(() => InventoryOpeningCostFileReader.Read(Company, [0xC3, 0x28]));
        Assert.Equal(InventoryOpeningCostFileCodesV1.FileInvalid, exception.Code);
    }
}
