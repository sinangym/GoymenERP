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
        Assert.Equal("enum:" + string.Join('|', FinanceOpenItemOpeningBatchFormatV1.ItemKindsOf(templateKind)),
            columns.Single(column => column.GetProperty("name").GetString() == "kalemTuru").GetProperty("type").GetString());
        Assert.Equal("Finance", kind.GetProperty("owner").GetString());
        Assert.Contains(FinanceOpenItemOpeningBatchHttpCodesV1.Path, kind.GetProperty("currentPath").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "Fatura", FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemDirectionV1.Receivable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "Avans", FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemDirectionV1.Payable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "FazlaOdeme", FinanceOpenItemSourceKinds.OpeningCustomerOverpayment, FinanceOpenItemDirectionV1.Payable)]
    [InlineData(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "KarsiliksizEvrak", FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, FinanceOpenItemDirectionV1.Receivable)]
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
    public void A_dishonoured_instrument_is_a_receivables_item_only_and_is_not_an_invoice_kind()
    {
        Assert.Equal(["Fatura", "Avans", "FazlaOdeme", "KarsiliksizEvrak"],
            FinanceOpenItemOpeningBatchFormatV1.ItemKindsOf(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind));
        Assert.Equal(["Fatura", "Avans", "FazlaOdeme"], FinanceOpenItemOpeningBatchFormatV1.ItemKindsOf(FinanceOpenItemOpeningBatchFormatV1.PayablesKind));
        Assert.Throws<ArgumentOutOfRangeException>(() => FinanceOpenItemOpeningBatchFormatV1.SourceKindOf(
            FinanceOpenItemOpeningBatchFormatV1.PayablesKind, FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument));
        Assert.NotEqual(FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemOpeningBatchFormatV1.SourceKindOf(
            FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument));
        // The stored item kind column (16 characters) holds the new kind's name exactly.
        Assert.Equal(16, FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument.Length);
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
            // YOL-D264 item 2: a late completion line holds its document through the line it completes, not here.
            Assert.Equal("[Released] = 0 AND [CompletesBatchId] IS NULL", index.GetFilter());
        }

        // Amounts are exact text, never a binary or decimal column that could round.
        Assert.DoesNotContain(line.GetProperties(), property => property.ClrType == typeof(decimal));
        // Each opening kind carries its fixed direction in the database too.
        var item = design.FindEntityType(typeof(FinanceOpenItemRow))!;
        var direction = Assert.Single(item.GetCheckConstraints(), check => check.Name == "CK_OpenItems_Direction").Sql!;
        foreach (var kind in new[] { FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemSourceKinds.OpeningPayableInvoice,
                     FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemSourceKinds.OpeningSupplierAdvance,
                     FinanceOpenItemSourceKinds.OpeningCustomerOverpayment, FinanceOpenItemSourceKinds.OpeningSupplierOverpayment,
                     FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable })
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

    [Theory]
    [InlineData("1000", "35.1234", "35123.40")]
    [InlineData("123.45", "1.005", "124.07")] // 124.06725: half up at the third decimal
    [InlineData("0.01", "0.5", "0.01")] // 0.005 is rounded up (FNS-D164: ,005 and above up)
    [InlineData("0.01", "0.4999", "0.00")]
    [InlineData("2.5", "2", "5.00")]
    [InlineData("100.10", "34.5678912345", "3460.25")] // 3460.24591257345
    public void The_TL_value_is_the_open_amount_times_the_items_own_rate_rounded_to_kurus_half_up(string amount, string rate,
        string expected)
    {
        Assert.Equal(expected, FinanceFunctionalAmountCalculator.TlValue(amount, rate));
    }

    [Fact]
    public void The_TL_value_is_exact_beyond_decimal_range_and_refuses_text_that_is_not_an_exact_positive_amount()
    {
        Assert.Equal("792281625142643375935439503350.00", FinanceFunctionalAmountCalculator.TlValue("79228162514264337593543950335", "10"));
        foreach (var (amount, rate) in new[] { ("0", "1"), ("1", "0"), ("-1", "2"), ("1,5", "2"), ("1", ""), ("1.", "2"), (" 1", "2") })
            Assert.Null(FinanceFunctionalAmountCalculator.TlValue(amount, rate));
    }

    [Fact]
    public void A_lines_three_exchange_facts_are_nullable_text_bound_together_and_the_migrations_Down_refuses_while_a_line_has_a_rate()
    {
        using var context = Context();
        var line = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FinanceOpenItemOpeningBatchLineRow))!;
        foreach (var name in new[] { nameof(FinanceOpenItemOpeningBatchLineRow.ExchangeRateText),
                     nameof(FinanceOpenItemOpeningBatchLineRow.FunctionalAmountText), nameof(FinanceOpenItemOpeningBatchLineRow.MikroFunctionalAmountText) })
        {
            var property = line.FindProperty(name)!;
            Assert.True(property.IsNullable);
            Assert.Equal(typeof(string), property.ClrType);
        }

        Assert.Equal(FinanceDbContext.OpenItemOpeningLineExchangeCheck,
            Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_OpenItemOpeningBatchLines_Exchange").Sql);
        var migration = new AddOpenItemOpeningLineExchange();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52551", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ExchangeRateText] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    [Fact]
    public void A_dishonoured_instrument_line_needs_a_due_date_and_its_own_source_kind_and_the_migrations_Down_refuses_while_one_exists()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        var line = design.FindEntityType(typeof(FinanceOpenItemOpeningBatchLineRow))!;
        var facts = Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_OpenItemOpeningBatchLines_Facts").Sql!;
        Assert.Equal(FinanceDbContext.OpenItemOpeningLineCheck, facts);
        Assert.Contains("'KarsiliksizEvrak'", facts, StringComparison.Ordinal);
        Assert.Contains("[ItemKind] <> 'KarsiliksizEvrak' OR ([DueOn] IS NOT NULL AND [OpenItemSourceKind] = '"
            + FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable + "')", facts, StringComparison.Ordinal);
        var item = design.FindEntityType(typeof(FinanceOpenItemRow))!;
        var direction = Assert.Single(item.GetCheckConstraints(), check => check.Name == "CK_OpenItems_Direction").Sql!;
        Assert.Contains("'" + FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable + "') OR [Direction] = 1", direction,
            StringComparison.Ordinal);

        var migration = new AddDishonouredInstrumentOpeningItems();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52576", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ItemKind] = 'KarsiliksizEvrak'", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[SourceKind] = '" + FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable + "'", guard.Sql,
            StringComparison.Ordinal);
        Assert.Contains("[LinkedInstrumentId] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstruments] WHERE [Status] = 10", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ToStatus] = 10 OR [FromStatus] = 10", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        // Down restores #1307's instrument texts exactly.
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentOpeningStateCheck);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstrumentMovements_Status" && add.Sql == FinanceDbContext.CustomerInstrumentMovementOpeningStatusCheck);
    }

    [Fact]
    public void A_dishonoured_instrument_line_links_at_most_one_live_line_per_instrument_and_only_its_own_kind_links()
    {
        // P2-e3 (SINAN-CEVAP 7655514554 item 1): the link is resolved once and stored on the line.
        using var context = Context();
        var line = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FinanceOpenItemOpeningBatchLineRow))!;
        Assert.True(line.FindProperty(nameof(FinanceOpenItemOpeningBatchLineRow.LinkedInstrumentId))!.IsNullable);
        var index = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == "UX_OpenItemOpeningBatchLines_LinkedInstrument");
        Assert.True(index.IsUnique);
        Assert.Equal("[LinkedInstrumentId] IS NOT NULL AND [Released] = 0", index.GetFilter());
        Assert.Contains(line.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(CustomerInstrumentRow));
        Assert.Contains("([LinkedInstrumentId] IS NULL OR [ItemKind] = 'KarsiliksizEvrak')", FinanceDbContext.OpenItemOpeningLineCheck,
            StringComparison.Ordinal);
        // The settled status: only an opening bounced / protested instrument, only from and back to 4 / 5.
        Assert.Contains("([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (4, 5)", FinanceDbContext.CustomerInstrumentStateCheck,
            StringComparison.Ordinal);
        Assert.Contains("([ToStatus] <> 10 OR ISNULL([FromStatus], 0) IN (4, 5)) AND (ISNULL([FromStatus], 0) <> 10 OR [ToStatus] IN (4, 5))",
            FinanceDbContext.CustomerInstrumentMovementStatusCheck, StringComparison.Ordinal);
        Assert.Equal(10, (int)CustomerInstrumentStatus.DishonouredSettled);
    }

    [Fact]
    public void Every_risk_view_status_has_a_risk_state_and_a_settled_dishonoured_instrument_is_no_exposure()
    {
        // Review A v2 P1-1: the risk view maps every status it reads (the opening reversal is left out before it).
        foreach (var status in Enum.GetValues<CustomerInstrumentStatus>().Where(status => status != CustomerInstrumentStatus.OpeningReversed))
            _ = CustomerInstrumentRisk.StateOf(status, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 12));
        var settled = CustomerInstrumentRisk.StateOf(CustomerInstrumentStatus.DishonouredSettled, new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 12));
        Assert.Equal(CustomerInstrumentRiskState.Collected, settled);
        Assert.False(CustomerInstrumentRisk.IsOpenExposure(settled));
    }

    [Fact]
    public void The_reconciliation_report_lists_exactly_the_finance_dishonoured_instrument_warnings()
    {
        // SINAN-CEVAP 7655514554 item 3: contracts/migration/opening-templates-v1.json names them for the receivables kind.
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var receivables = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind);
        Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.ReconciliationExceptions,
            receivables.GetProperty("reconciliationExceptions").EnumerateArray().Select(code => code.GetString()!));
        Assert.Equal(["opening_instrument_not_found", "opening_instrument_mismatch"], FinanceOpenItemOpeningBatchCodesV1.ReconciliationExceptions);
    }

    [Fact]
    public void A_settled_instrument_whose_receivable_the_opening_closed_is_admitted_and_the_migrations_Down_refuses_while_one_exists()
    {
        // P2-e3c (SINAN-CEVAP 7696971544 item 1): opening status 1, 2 or 7 may reach 10 (an endorsed one keeps its endorsee).
        using var context = Context();
        var instrument = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(CustomerInstrumentRow))!;
        Assert.Equal(FinanceDbContext.CustomerInstrumentStateCheck,
            Assert.Single(instrument.GetCheckConstraints(), check => check.Name == "CK_CustomerInstruments_State").Sql);
        Assert.EndsWith(" OR ([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (1, 2, 7) AND [TreasuryAccountId] IS NULL "
            + "AND [CollectionSourceId] IS NULL)", FinanceDbContext.CustomerInstrumentStateCheck, StringComparison.Ordinal);
        Assert.StartsWith(FinanceDbContext.CustomerInstrumentDishonouredOpeningStateCheck, FinanceDbContext.CustomerInstrumentStateCheck,
            StringComparison.Ordinal);

        var migration = new AddReopenedReceivableInstrumentSettlement();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentStateCheck);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52578", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[Status] = 10 AND ISNULL([OpeningStatus], 0) IN (1, 2, 7)", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentDishonouredOpeningStateCheck);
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
