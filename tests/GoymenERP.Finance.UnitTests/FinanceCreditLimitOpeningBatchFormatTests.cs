using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D76 without a database: the template header against contracts/migration/opening-templates-v1.json, the limit amount
/// rule (exact, at most two decimals, 0 = limit not set), the CSV reader, the batch model (company filter, checks, the live
/// account index that a 0 line does not hold) and the forward-fix Down. What SQL Server enforces is proven by the
/// relational acceptance tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceCreditLimitOpeningBatchFormatTests
{
    [Fact]
    public void The_template_header_matches_the_opening_template_contract_and_carries_no_source_columns()
    {
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == FinanceCreditLimitOpeningBatchFormatV1.TemplateKind);
        Assert.Equal(kind.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("name").GetString()!),
            FinanceCreditLimitOpeningBatchFormatV1.Columns);
        Assert.Equal("Finance", kind.GetProperty("owner").GetString());
        // Sinan 6 Aralık 2026: limits do not come from Mikro, so the kind names the decision that exempts it from DEC-MIG-001's columns.
        Assert.Contains("Sinan", kind.GetProperty("sourceIdentityExempt").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("sourceId", FinanceCreditLimitOpeningBatchFormatV1.Columns);
    }

    [Theory]
    [InlineData("1500", true)]
    [InlineData("1500.5", true)]
    [InlineData("1500.50", true)]
    [InlineData("0.01", true)]
    [InlineData("1500.505", false)]
    [InlineData("-5", false)]
    [InlineData("1,5", false)]
    [InlineData("1e3", false)]
    [InlineData(" 5", false)]
    [InlineData("0", false)]
    public void A_limit_is_an_exact_positive_amount_with_at_most_two_decimals(string amount, bool accepted) =>
        Assert.Equal(accepted, FinanceCreditLimitOpeningBatchService.IsLimitAmount(amount));

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.0", true)]
    [InlineData("00.00", true)]
    [InlineData("0.000", false)]
    [InlineData("0.", false)]
    [InlineData(".0", false)]
    [InlineData("0.01", false)]
    public void Zero_means_limit_not_set_and_is_recognized_only_in_the_sheet_format(string amount, bool zero) =>
        Assert.Equal(zero, FinanceCreditLimitOpeningBatchService.IsZeroAmount(amount));

    [Fact]
    public void Totals_are_exact_sums_per_currency_in_ordinal_order_without_decimal_overflow()
    {
        var huge = "79228162514264337593543950335";
        var totals = FinanceCreditLimitOpeningBatchService.Totals([("TRY", "1500.50"), ("EUR", "10"), ("TRY", "0.25"), ("USD", huge), ("USD", huge)]);
        Assert.Equal([("EUR", 1, "10"), ("TRY", 2, "1500.75"), ("USD", 2, "158456325028528675187087900670")],
            totals.Select(total => (total.CurrencyCode, total.Lines, total.TotalLimit)));
    }

    [Fact]
    public void The_csv_reader_handles_quotes_bom_and_crlf_and_refuses_an_open_quote_or_invalid_utf8()
    {
        var rows = FinanceOpeningCsv.Parse(System.Text.Encoding.UTF8.GetBytes("﻿a,b\r\n\"SENTETIK, \"\"A\"\"\",2\r\n"))!;
        Assert.Equal([["a", "b"], ["SENTETIK, \"A\"", "2"]], rows.Select(row => row.ToArray()).ToArray());
        Assert.Null(FinanceOpeningCsv.Parse(System.Text.Encoding.UTF8.GetBytes("a,\"b\n")));
        Assert.Null(FinanceOpeningCsv.Parse([0xC3, 0x28]));
    }

    [Fact]
    public void The_batch_tables_are_company_scoped_and_the_live_account_index_skips_released_and_zero_lines()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(FinanceCreditLimitOpeningBatchRow), typeof(FinanceCreditLimitOpeningBatchLineRow),
                     typeof(FinanceCreditLimitOpeningBatchCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
        }

        var batch = design.FindEntityType(typeof(FinanceCreditLimitOpeningBatchRow))!;
        Assert.Equal(FinanceDbContext.CreditLimitOpeningBatchStateCheck,
            Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_CreditLimitOpeningBatches_State").Sql);
        Assert.Contains("[DecidedBy] <> [SubmittedBy]", FinanceDbContext.CreditLimitOpeningBatchStateCheck, StringComparison.Ordinal);
        Assert.True(batch.FindProperty(nameof(FinanceCreditLimitOpeningBatchRow.Version))!.IsConcurrencyToken);
        var line = design.FindEntityType(typeof(FinanceCreditLimitOpeningBatchLineRow))!;
        var live = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == "UX_CreditLimitOpeningBatchLines_ActiveAccount");
        Assert.True(live.IsUnique);
        Assert.Equal("[Released] = 0 AND [IsZero] = 0", live.GetFilter());
        // The amount is exact text, never a binary or decimal column that could round.
        Assert.DoesNotContain(line.GetProperties(), property => property.ClrType == typeof(decimal));
    }

    [Fact]
    public void The_migration_is_pure_ddl_up_and_its_Down_refuses_while_a_batch_exists()
    {
        var migration = new AddCreditLimitOpeningBatches();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52549", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[CreditLimitOpeningBatches]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=SENTETIK;Database=SENTETIK;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
