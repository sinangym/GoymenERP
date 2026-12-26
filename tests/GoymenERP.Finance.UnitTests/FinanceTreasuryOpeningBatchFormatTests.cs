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
/// Q-04 B without a database: the template header against contracts/migration/opening-templates-v1.json, the single-amount
/// amount rule the batch reuses (an exact decimal greater than zero; zero and negative refused), the totals and the account
/// id tail, the batch model (company filter, checks, the live source index, the opening's batch source columns), the write
/// guard and the forward-fix Down. What SQL Server enforces is proven by the relational acceptance tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceTreasuryOpeningBatchFormatTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void The_template_header_matches_the_cash_bank_opening_contract_and_carries_the_source_columns()
    {
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == FinanceTreasuryOpeningBatchFormatV1.TemplateKind);
        Assert.Equal(kind.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("name").GetString()!),
            FinanceTreasuryOpeningBatchFormatV1.Columns);
        Assert.Equal("Finance", kind.GetProperty("owner").GetString());
        Assert.Contains(FinanceTreasuryOpeningBatchHttpCodesV1.Path, kind.GetProperty("currentPath").GetString(), StringComparison.Ordinal);
        // DEC-MIG-001: every line carries its source system and record id; YOL-D93: no credit column.
        Assert.Equal(["sourceSystem", "sourceId"], FinanceTreasuryOpeningBatchFormatV1.Columns.Take(2));
        Assert.DoesNotContain(FinanceTreasuryOpeningBatchFormatV1.Columns, column => column.Contains("credit", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("1500", true)]
    [InlineData("1500.50", true)]
    [InlineData("0.01", true)]
    [InlineData("0", false)]
    [InlineData("0.00", false)]
    [InlineData("-5", false)]
    [InlineData("-0.01", false)]
    [InlineData("1,5", false)]
    [InlineData("1e3", false)]
    [InlineData(" 5", false)]
    public void An_amount_follows_the_single_amount_rule_zero_and_negative_are_refused(string amount, bool accepted) =>
        // FinanceOpeningBalanceService.PayloadRefusal uses the same helper; the batch only names an ambiguous text and a comma first (YOL-D268).
        Assert.Equal(accepted, FinancePartyCreditLimitService.IsExactAmount(amount));

    [Theory]
    [InlineData("12500", null)]
    [InlineData("12500.50", null)]
    [InlineData("12.5", null)]
    [InlineData("843.9960", null)]
    [InlineData("12.500", FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("1.250.000", FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("1.250", FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous)]
    [InlineData("12,5", FinanceTreasuryOpeningBatchCodesV1.AmountDecimalComma)]
    [InlineData("12,500", FinanceTreasuryOpeningBatchCodesV1.AmountDecimalComma)]
    [InlineData("12.500,50", FinanceTreasuryOpeningBatchCodesV1.AmountDecimalComma)]
    [InlineData("0", FinanceTreasuryOpeningBatchCodesV1.AmountInvalid)]
    [InlineData("-5", FinanceTreasuryOpeningBatchCodesV1.AmountInvalid)]
    public void An_ambiguous_amount_and_a_decimal_comma_are_refused_by_name_and_never_read(string amount, string? refusal) =>
        Assert.Equal(refusal, FinanceTreasuryOpeningBatchService.AmountRefusal(amount));

    [Theory]
    [InlineData("h1,h2\r\n\r\na,b\r\nc,d", "1,3,4")]
    [InlineData("h1,h2\n\"a\nb\",c\n\nd,e\n", "1,2,5")]
    [InlineData("\rh1,h2\ra,b", "2,3")]
    public void Every_row_keeps_the_line_of_the_file_it_starts_on_empty_lines_counted(string text, string expected)
    {
        Assert.NotNull(FinanceOpeningCsv.Parse(System.Text.Encoding.UTF8.GetBytes(text), out var lines));
        Assert.Equal(expected, string.Join(',', lines));
    }

    [Fact]
    public void Totals_are_exact_sums_per_kind_and_currency_in_ordinal_order()
    {
        var huge = "79228162514264337593543950335";
        var totals = FinanceTreasuryOpeningBatchService.Totals([(2, "TRY", "1500.50"), (1, "TRY", "10"), (2, "TRY", "0.25"),
            (2, "USD", huge), (2, "USD", huge)]);
        Assert.Equal([("Bank", "TRY", 2, "1500.75"), ("Bank", "USD", 2, "158456325028528675187087900670"), ("Cash", "TRY", 1, "10")],
            totals.Select(total => (total.TargetKind, total.CurrencyCode, total.Lines, total.TotalAmount)));
    }

    [Fact]
    public void Target_kinds_are_exact_and_the_account_id_tail_is_its_last_four_characters()
    {
        Assert.Equal(FinanceOpeningBalanceService.CashAccountKind, FinanceTreasuryOpeningBatchService.KindOf("Cash"));
        Assert.Equal(FinanceOpeningBalanceService.BankAccountKind, FinanceTreasuryOpeningBatchService.KindOf("Bank"));
        Assert.Equal(0, FinanceTreasuryOpeningBatchService.KindOf("cash"));
        Assert.Equal(0, FinanceTreasuryOpeningBatchService.KindOf("Kredi"));
        Assert.Equal("beef", FinanceTreasuryOpeningBatchService.Suffix(Guid.Parse("00000000-0000-0000-0000-00000000beef")));
    }

    [Fact]
    public void The_batch_tables_are_company_scoped_the_decider_differs_and_an_opening_names_its_batch_and_source_together()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(FinanceTreasuryOpeningBatchRow), typeof(FinanceTreasuryOpeningBatchLineRow),
                     typeof(FinanceTreasuryOpeningBatchCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
        }

        var batch = design.FindEntityType(typeof(FinanceTreasuryOpeningBatchRow))!;
        Assert.Equal(FinanceDbContext.TreasuryOpeningBatchStateCheck,
            Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_TreasuryOpeningBatches_State").Sql);
        Assert.Contains("[DecidedBy] <> [SubmittedBy]", FinanceDbContext.TreasuryOpeningBatchStateCheck, StringComparison.Ordinal);
        // Binary collation on both actor columns: case folding cannot make the preparer a different approver.
        Assert.Equal(FinanceDbContext.IdentityCollation, batch.FindProperty(nameof(FinanceTreasuryOpeningBatchRow.SubmittedBy))!.GetCollation());
        Assert.Equal(FinanceDbContext.IdentityCollation, batch.FindProperty(nameof(FinanceTreasuryOpeningBatchRow.DecidedBy))!.GetCollation());
        Assert.True(batch.FindProperty(nameof(FinanceTreasuryOpeningBatchRow.Version))!.IsConcurrencyToken);
        Assert.Equal(64, batch.FindProperty(nameof(FinanceTreasuryOpeningBatchRow.ContentSha256))!.GetMaxLength());

        var line = design.FindEntityType(typeof(FinanceTreasuryOpeningBatchLineRow))!;
        Assert.Equal(FinanceDbContext.TreasuryOpeningLineCheck,
            Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_TreasuryOpeningBatchLines_Facts").Sql);
        Assert.Contains(FinanceDbContext.OpeningBalanceAmountCheck, FinanceDbContext.TreasuryOpeningLineCheck, StringComparison.Ordinal);
        var source = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == "UX_TreasuryOpeningBatchLines_ActiveSource");
        Assert.True(source.IsUnique);
        Assert.Equal("[Released] = 0", source.GetFilter());
        Assert.Equal(["CompanyId", "SourceSystem", "SourceId"], source.Properties.Select(property => property.Name).ToArray());
        Assert.DoesNotContain(line.GetProperties(), property => property.ClrType == typeof(decimal));

        var opening = design.FindEntityType(typeof(OpeningBalanceRow))!;
        Assert.True(opening.FindProperty(nameof(OpeningBalanceRow.SourceBatchId))!.IsNullable);
        Assert.True(opening.FindProperty(nameof(OpeningBalanceRow.SourceId))!.IsNullable);
        Assert.Equal(FinanceDbContext.OpeningBalanceSourceCheck,
            Assert.Single(opening.GetCheckConstraints(), check => check.Name == "CK_OpeningBalances_Source").Sql);
        // UX_OpeningBalances_Live stays the last defence for both paths.
        var live = Assert.Single(opening.GetIndexes(), index => index.GetDatabaseName() == "UX_OpeningBalances_Live");
        Assert.Equal(("[Status] IN (1, 2)", true), (live.GetFilter(), live.IsUnique));
        Assert.Single(opening.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(FinanceTreasuryOpeningBatchRow));
    }

    [Fact]
    public void A_stored_batch_changes_only_by_its_decision_and_a_line_only_by_its_release()
    {
        using var context = Context();
        var batch = new FinanceTreasuryOpeningBatchRow
        {
            CompanyId = Company, Id = Guid.NewGuid(), Status = 1, FileName = "SENTETIK.csv", ContentSha256 = new string('a', 64),
            LineCount = 1, SubmittedBy = "SENTETIK-hazirlayan", SubmittedAtUtc = DateTimeOffset.UnixEpoch, Version = 1,
            CorrelationId = "SENTETIK",
        };
        context.TreasuryOpeningBatches.Attach(batch);
        batch.ContentSha256 = new string('b', 64);
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var other = Context();
        var line = new FinanceTreasuryOpeningBatchLineRow
        {
            CompanyId = Company, BatchId = Guid.NewGuid(), LineNumber = 2, SourceSystem = "MIKRO", SourceId = "SNT-1", TargetKind = 2,
            AccountCodeAsWritten = "BNK-SNT-TL", AccountId = Guid.NewGuid(), AccountName = "SENTETIK", CurrencyId = Guid.NewGuid(),
            CurrencyCode = "TRY", AmountText = "10", AsOfDate = new DateOnly(2026, 12, 31), OpeningBalanceId = Guid.NewGuid(),
        };
        other.TreasuryOpeningBatchLines.Attach(line);
        line.AmountText = "11";
        Assert.Throws<InvalidOperationException>(() => other.SaveChanges());
    }

    [Fact]
    public void The_migration_is_pure_ddl_up_and_its_Down_refuses_first_while_a_batch_or_a_batch_opening_exists()
    {
        var migration = new AddTreasuryOpeningBatches();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var columns = migration.UpOperations.OfType<AddColumnOperation>().ToArray();
        Assert.Equal([("OpeningBalances", "SourceBatchId", true), ("OpeningBalances", "SourceId", true)],
            columns.Select(column => (column.Table, column.Name, column.IsNullable)));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52677", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[TreasuryOpeningBatches]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[SourceBatchId] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Company);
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
