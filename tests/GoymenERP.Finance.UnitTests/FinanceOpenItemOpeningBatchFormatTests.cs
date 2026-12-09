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
/// P2-e without a database: both template headers against contracts/migration/opening-templates-v1.json, the item kind to
/// open item source kind (and so direction) table, exact totals, the batch model (company filter, checks, the live source and
/// document indexes) and the forward-fix Down. What SQL Server enforces is proven by the relational acceptance tests.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceOpenItemOpeningBatchFormatTests
{
    [Theory]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.PayablesKind)]
    public void The_template_header_and_item_kinds_match_the_opening_template_contract(string templateKind)
    {
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == templateKind);
        var columns = kind.GetProperty("columns").EnumerateArray().ToArray();
        Assert.Equal(columns.Select(column => column.GetProperty("name").GetString()!), FinanceOpenItemOpeningBatchFormatV1.Columns);
        Assert.Equal("enum:" + string.Join('|', FinanceOpenItemOpeningBatchFormatV1.ItemKinds),
            columns.Single(column => column.GetProperty("name").GetString() == "kalemTuru").GetProperty("type").GetString());
        Assert.Equal("Finance", kind.GetProperty("owner").GetString());
        Assert.Contains(FinanceOpenItemOpeningBatchHttpCodesV1.Path, kind.GetProperty("currentPath").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "Fatura", FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemDirectionV1.Receivable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "Avans", FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemDirectionV1.Payable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "FazlaOdeme", FinanceOpenItemSourceKinds.OpeningCustomerOverpayment, FinanceOpenItemDirectionV1.Payable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, "Fatura", FinanceOpenItemSourceKinds.OpeningPayableInvoice, FinanceOpenItemDirectionV1.Payable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, "Avans", FinanceOpenItemSourceKinds.OpeningSupplierAdvance, FinanceOpenItemDirectionV1.Receivable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.PayablesKind, "FazlaOdeme", FinanceOpenItemSourceKinds.OpeningSupplierOverpayment, FinanceOpenItemDirectionV1.Receivable)]
    public void An_invoice_keeps_its_documents_direction_and_an_advance_or_overpayment_runs_the_other_way(string templateKind,
        string itemKind, string sourceKind, FinanceOpenItemDirectionV1 direction)
    {
        Assert.Equal(sourceKind, FinanceOpenItemOpeningBatchFormatV1.SourceKindOf(templateKind, itemKind));
        Assert.Equal(direction, FinanceOpenItemDirections.FromSourceKind(sourceKind));
    }

    [Fact]
    public void An_unknown_template_or_item_kind_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FinanceOpenItemOpeningBatchFormatV1.SourceKindOf(
            FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "Iade"));
        Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.KindInvalid,
            Assert.Throws<FinanceOpenItemOpeningBatchException>(() => FinanceOpenItemOpeningBatchService.TemplateOf("customer-credit-limits")).Code);
    }

    [Fact]
    public void Totals_are_exact_sums_per_item_kind_and_currency_in_ordinal_order_without_decimal_overflow()
    {
        var huge = "79228162514264337593543950335";
        var totals = FinanceOpenItemOpeningBatchService.Totals([("Fatura", "TRY", "1500.50"), ("Avans", "EUR", "10"),
            ("Fatura", "TRY", "0.25"), ("Fatura", "USD", huge), ("Fatura", "USD", huge)]);
        Assert.Equal([("Avans", "EUR", 1, "10"), ("Fatura", "TRY", 2, "1500.75"), ("Fatura", "USD", 2, "158456325028528675187087900670")],
            totals.Select(total => (total.ItemKind, total.CurrencyCode, total.Lines, total.TotalOutstanding)));
    }

    [Fact]
    public void The_batch_tables_are_company_scoped_and_a_source_and_a_document_enter_once_while_a_line_holds_them()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(FinanceOpenItemOpeningBatchRow), typeof(FinanceOpenItemOpeningBatchLineRow),
                     typeof(FinanceOpenItemOpeningBatchCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
        }

        var batch = design.FindEntityType(typeof(FinanceOpenItemOpeningBatchRow))!;
        Assert.Equal(FinanceDbContext.OpenItemOpeningBatchStateCheck,
            Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_OpenItemOpeningBatches_State").Sql);
        Assert.Contains("[DecidedBy] <> [SubmittedBy]", FinanceDbContext.OpenItemOpeningBatchStateCheck, StringComparison.Ordinal);
        Assert.True(batch.FindProperty(nameof(FinanceOpenItemOpeningBatchRow.Version))!.IsConcurrencyToken);
        var line = design.FindEntityType(typeof(FinanceOpenItemOpeningBatchLineRow))!;
        foreach (var name in new[] { "UX_OpenItemOpeningBatchLines_ActiveSource", "UX_OpenItemOpeningBatchLines_ActiveDocument" })
        {
            var index = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == name);
            Assert.True(index.IsUnique);
            Assert.Equal("[Released] = 0", index.GetFilter());
        }

        // Amounts are exact text, never a binary or decimal column that could round.
        Assert.DoesNotContain(line.GetProperties(), property => property.ClrType == typeof(decimal));
        // Each opening kind carries its fixed direction in the database too.
        var item = design.FindEntityType(typeof(FinanceOpenItemRow))!;
        var direction = Assert.Single(item.GetCheckConstraints(), check => check.Name == "CK_OpenItems_Direction").Sql!;
        foreach (var kind in new[] { FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemSourceKinds.OpeningPayableInvoice,
                     FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemSourceKinds.OpeningSupplierAdvance,
                     FinanceOpenItemSourceKinds.OpeningCustomerOverpayment, FinanceOpenItemSourceKinds.OpeningSupplierOverpayment })
            Assert.Contains($"'{kind}'", direction, StringComparison.Ordinal);
    }

    [Fact]
    public void The_migration_is_pure_ddl_up_and_its_Down_refuses_while_a_batch_or_an_opening_item_exists()
    {
        var migration = new AddOpenItemOpeningBatches();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52548", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[OpenItemOpeningBatches]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[SourceKind] LIKE 'opening.%'", guard.Sql, StringComparison.Ordinal);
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
