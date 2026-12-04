using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyOpeningBatchFormatTests
{
    [Fact]
    public void The_template_header_matches_the_opening_template_contract()
    {
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == CounterpartyOpeningBatchFormatV1.TemplateKind);
        Assert.Equal(kind.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("name").GetString()!),
            CounterpartyOpeningBatchFormatV1.Columns);
        // KIM-D60: the ERP Cari code comes from the sequence; the file carries the old code only as the integration code.
        Assert.DoesNotContain("code", CounterpartyOpeningBatchFormatV1.Columns);
    }

    [Fact]
    public void The_placeholder_tax_numbers_are_the_three_document_stand_ins()
    {
        Assert.Equal(["1111111111", "2222222222", "11111111111"], CounterpartyOpeningBatchFormatV1.TaxIdentityPlaceholders);
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
