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
/// P2-f2 without a database: the <c>Cek_Senet</c> template v2 header against contracts/migration/opening-templates-v1.json,
/// the status rules per direction and kind, what an opening status means for the customer (each amount once), exact
/// totals, the item 8 serial identity, the batch model (company filter, checks, live source and serial indexes), the
/// instrument opening checks and the forward-fix Down. What SQL Server enforces is proven by the relational acceptance
/// tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceInstrumentOpeningBatchFormatTests
{
    [Fact]
    public void The_template_v2_header_and_statuses_match_the_opening_template_contract()
    {
        using var contract = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "contracts", "migration", "opening-templates-v1.json")));
        var kind = contract.RootElement.GetProperty("kinds").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "cheques-notes");
        var columns = kind.GetProperty("columns").EnumerateArray().ToArray();
        Assert.Equal(columns.Select(column => column.GetProperty("name").GetString()!), FinanceInstrumentOpeningBatchFormatV1.Columns);
        Assert.Equal(20, FinanceInstrumentOpeningBatchFormatV1.Columns.Count);
        Assert.Equal("enum:" + string.Join('|', FinanceInstrumentOpeningBatchFormatV1.ReceivedStatuses
                .Concat(FinanceInstrumentOpeningBatchFormatV1.GivenStatuses)),
            columns.Single(column => column.GetProperty("name").GetString() == "status").GetProperty("type").GetString());
        Assert.Contains(FinanceInstrumentOpeningBatchHttpCodesV1.Path, kind.GetProperty("currentPath").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Received", "Cheque", "InPortfolio", true)]
    [InlineData("Received", "Note", "AtBank", true)]
    [InlineData("Received", "Cheque", "Endorsed", true)]
    [InlineData("Received", "Cheque", "Bounced", true)]
    [InlineData("Received", "Note", "Bounced", false)]
    [InlineData("Received", "Note", "Protested", true)]
    [InlineData("Received", "Cheque", "Protested", false)]
    [InlineData("Received", "Cheque", "Issued", false)]
    [InlineData("Given", "Cheque", "Issued", true)]
    [InlineData("Given", "Note", "Issued", true)]
    [InlineData("Given", "Cheque", "InPortfolio", false)]
    [InlineData("Given", "Cheque", "Bounced", false)]
    public void A_status_fits_its_direction_and_kind(string direction, string kind, string status, bool allowed) =>
        Assert.Equal(allowed, FinanceInstrumentOpeningBatchFormatV1.IsAllowedStatus(direction, kind, status));

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, true, false)]
    [InlineData(CustomerInstrumentStatus.AtBankForCollection, true, false)]
    [InlineData(CustomerInstrumentStatus.Endorsed, true, true)]
    [InlineData(CustomerInstrumentStatus.Bounced, false, false)]
    [InlineData(CustomerInstrumentStatus.Protested, false, false)]
    public void An_opening_status_tells_whether_the_customer_was_already_credited(CustomerInstrumentStatus? opening,
        bool closedReceivable, bool endorsedBefore)
    {
        var status = (int?)opening;
        Assert.Equal(closedReceivable, CustomerInstrumentOpening.ClosedReceivable(status));
        Assert.Equal(endorsedBefore, CustomerInstrumentOpening.EndorsedBeforeOpening(status));
        Assert.Equal(closedReceivable, CustomerInstrumentOpening.ReopenedReceivable(status, (int)CustomerInstrumentStatus.Bounced));
        Assert.Equal(closedReceivable, CustomerInstrumentOpening.ReopenedReceivable(status, (int)CustomerInstrumentStatus.ReturnedToCustomer));
        Assert.False(CustomerInstrumentOpening.ReopenedReceivable(status, (int)CustomerInstrumentStatus.InPortfolio));
        Assert.False(CustomerInstrumentOpening.ReopenedReceivable(status, (int)CustomerInstrumentStatus.Collected));
    }

    [Fact]
    public void Totals_are_exact_sums_per_direction_status_and_currency_in_ordinal_order()
    {
        var huge = "79228162514264337593543950335";
        var totals = FinanceInstrumentOpeningBatchService.Totals([("Received", "InPortfolio", "TRY", "1500.50"),
            ("Given", "Issued", "EUR", "10"), ("Received", "InPortfolio", "TRY", "0.25"), ("Received", "Endorsed", "USD", huge),
            ("Received", "Endorsed", "USD", huge)]);
        Assert.Equal([("Given", "Issued", "EUR", 1, "10"), ("Received", "Endorsed", "USD", 2, "158456325028528675187087900670"),
                ("Received", "InPortfolio", "TRY", 2, "1500.75")],
            totals.Select(total => (total.Direction, total.Status, total.CurrencyCode, total.Lines, total.TotalAmount)));
    }

    [Fact]
    public void The_serial_identity_is_the_ERPs_own_one_per_direction()
    {
        var bank = Guid.NewGuid();
        // Received: kind, serial, drawer and bank (a note without a bank is one identity too).
        var cheque = FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Keşideci", "SENTETIK Banka", null);
        Assert.Equal(64, cheque.Length);
        Assert.Equal(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Keşideci", "SENTETIK Banka", bank));
        Assert.NotEqual(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Başka", "SENTETIK Banka", null));
        Assert.NotEqual(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 2, "SNT-1", "SENTETIK Keşideci", "SENTETIK Banka", null));
        Assert.NotEqual(FinanceInstrumentOpeningBatchService.SerialKey(1, 2, "SNT-1", "SENTETIK Keşideci", null, null),
            FinanceInstrumentOpeningBatchService.SerialKey(1, 2, "SNT-1", "SENTETIK Keşideci", "", null));
        // Given: own bank account, kind and serial.
        var given = FinanceInstrumentOpeningBatchService.SerialKey(2, 1, "SNT-1", null, null, bank);
        Assert.Equal(given, FinanceInstrumentOpeningBatchService.SerialKey(2, 1, "SNT-1", "x", "y", bank));
        Assert.NotEqual(given, FinanceInstrumentOpeningBatchService.SerialKey(2, 1, "SNT-1", null, null, Guid.NewGuid()));
    }

    [Fact]
    public void The_serial_identity_ignores_case_and_trailing_spaces_like_the_identity_index()
    {
        // #1307 review B P3-2: "AKBANK" and "Akbank " are one instrument (the database's case-insensitive collation, trailing
        // spaces ignored); a leading space or another letter is another one.
        var bank = Guid.NewGuid();
        var cheque = FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Keşideci", "AKBANK", null);
        Assert.Equal(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "snt-1 ", "sentetik keşideci", "Akbank ", null));
        Assert.NotEqual(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Keşideci", " AKBANK", null));
        Assert.NotEqual(cheque, FinanceInstrumentOpeningBatchService.SerialKey(1, 1, "SNT-1", "SENTETIK Keşideci", "AKBANKA", null));
        Assert.Equal(FinanceInstrumentOpeningBatchService.SerialKey(2, 1, "SNT-V-1", null, null, bank),
            FinanceInstrumentOpeningBatchService.SerialKey(2, 1, "snt-v-1  ", null, null, bank));
    }

    [Fact]
    public void The_batch_tables_are_company_scoped_and_a_source_and_a_serial_enter_once_while_a_line_holds_them()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(FinanceInstrumentOpeningBatchRow), typeof(FinanceInstrumentOpeningBatchLineRow),
                     typeof(FinanceInstrumentOpeningBatchCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
        }

        var batch = design.FindEntityType(typeof(FinanceInstrumentOpeningBatchRow))!;
        Assert.Equal(FinanceDbContext.InstrumentOpeningBatchStateCheck,
            Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_InstrumentOpeningBatches_State").Sql);
        Assert.Contains("[DecidedBy] <> [SubmittedBy]", FinanceDbContext.InstrumentOpeningBatchStateCheck, StringComparison.Ordinal);
        Assert.True(batch.FindProperty(nameof(FinanceInstrumentOpeningBatchRow.Version))!.IsConcurrencyToken);
        var line = design.FindEntityType(typeof(FinanceInstrumentOpeningBatchLineRow))!;
        Assert.Equal(FinanceDbContext.InstrumentOpeningLineCheck,
            Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_InstrumentOpeningBatchLines_Facts").Sql);
        Assert.Equal(FinanceDbContext.InstrumentOpeningLineExchangeCheck,
            Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_InstrumentOpeningBatchLines_Exchange").Sql);
        foreach (var name in new[] { "UX_InstrumentOpeningBatchLines_ActiveSource", "UX_InstrumentOpeningBatchLines_ActiveSerial" })
        {
            var index = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == name);
            Assert.True(index.IsUnique);
            Assert.Equal("[Released] = 0", index.GetFilter());
        }

        Assert.Contains(line.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstrumentId"]));
        Assert.DoesNotContain(line.GetProperties(), property => property.ClrType == typeof(decimal));
    }

    [Fact]
    public void The_instrument_opening_facts_are_nullable_checked_and_the_collection_without_a_source_is_only_an_opening_ones()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        var customer = design.FindEntityType(typeof(CustomerInstrumentRow))!;
        Assert.True(customer.FindProperty(nameof(CustomerInstrumentRow.OpeningOn))!.IsNullable);
        Assert.True(customer.FindProperty(nameof(CustomerInstrumentRow.OpeningStatus))!.IsNullable);
        Assert.Equal(FinanceDbContext.CustomerInstrumentOpeningCheck,
            Assert.Single(customer.GetCheckConstraints(), check => check.Name == "CK_CustomerInstruments_Opening").Sql);
        Assert.Contains("([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2))", FinanceDbContext.CustomerInstrumentStateCheck,
            StringComparison.Ordinal);
        Assert.Contains("([Status] = 9 AND [OpeningStatus] IS NOT NULL", FinanceDbContext.CustomerInstrumentStateCheck, StringComparison.Ordinal);
        var given = design.FindEntityType(typeof(GivenInstrumentRow))!;
        Assert.True(given.FindProperty(nameof(GivenInstrumentRow.OpeningOn))!.IsNullable);
        Assert.Contains("([Status] <> 5 OR [OpeningOn] IS NOT NULL)", FinanceDbContext.GivenInstrumentStateCheck, StringComparison.Ordinal);
        Assert.Equal("[Status] IN (1, 2)", Assert.Single(given.GetIndexes(),
            index => index.GetDatabaseName() == "UX_GivenInstruments_LiveSerial").GetFilter());
    }

    [Fact]
    public void The_migration_is_pure_ddl_up_and_its_Down_refuses_while_a_batch_or_an_opening_instrument_exists()
    {
        var migration = new AddInstrumentOpeningBatches();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52575", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[InstrumentOpeningBatches]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstruments] WHERE [OpeningOn] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[GivenInstruments] WHERE [OpeningOn] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentOpeningStateCheck);
        Assert.Contains(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_GivenInstruments_State" && add.Sql == FinanceDbContext.GivenInstrumentStateCheck);
        // Down restores the P2-f1a / P2-f1b texts exactly.
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentEndorsementStateCheck);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstrumentMovements_Status" && add.Sql == FinanceDbContext.CustomerInstrumentMovementEndorsementStatusCheck);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_GivenInstruments_State" && add.Sql == FinanceDbContext.GivenInstrumentLegacyStateCheck);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_GivenInstrumentMovements_Step" && add.Sql == FinanceDbContext.GivenInstrumentLegacyMovementStepCheck);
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
