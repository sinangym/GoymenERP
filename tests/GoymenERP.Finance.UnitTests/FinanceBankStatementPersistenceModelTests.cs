using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceBankStatementPersistenceModelTests
{
    [Fact]
    public void Statement_tables_are_company_bound_checked_unique_per_account_line_and_the_down_refuses_while_rows_exist()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model;
        var import = model.FindEntityType(typeof(FinanceBankStatementImportRow))!;
        var line = model.FindEntityType(typeof(FinanceBankStatementLineRow))!;
        var command = model.FindEntityType(typeof(FinanceBankStatementCommandRow))!;
        foreach (var entity in new[] { import, line, command })
        {
            Assert.Equal(["CompanyId"], entity.FindPrimaryKey()!.Properties.Take(1).Select(x => x.Name).ToArray());
            Assert.NotEmpty(entity.GetDeclaredQueryFilters());
            Assert.Equal("finance", entity.GetSchema());
        }

        Assert.Equal(FinanceDbContext.BankStatementImportIdentityCheck,
            Assert.Single(import.GetCheckConstraints(), x => x.Name == "CK_BankStatementImports_Identity").Sql);
        Assert.Equal(FinanceDbContext.BankStatementImportStateCheck,
            Assert.Single(import.GetCheckConstraints(), x => x.Name == "CK_BankStatementImports_State").Sql);
        foreach (var required in new[] { "DocumentVersion", "DocumentSha256", "LastTransactionOn", "ParsedBy", "CsvMappingProfileVersion" })
            Assert.Contains("[" + required + "] IS NOT NULL", FinanceDbContext.BankStatementImportStateCheck);
        var evidenceMigration = new RequireParsedBankStatementEvidence();
        var evidenceUp = Assert.IsType<SqlOperation>(evidenceMigration.UpOperations[0]).Sql;
        Assert.Contains("THROW 52493", evidenceUp);
        Assert.Contains("without backfill", evidenceUp);
        Assert.Contains("UPDLOCK, HOLDLOCK", evidenceUp);
        Assert.Single(evidenceMigration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(FinanceDbContext.BankStatementImportStateCheck,
            Assert.Single(evidenceMigration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        var evidenceDown = Assert.IsType<SqlOperation>(evidenceMigration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52494", evidenceDown);
        Assert.Contains("[State] = 2", evidenceDown);
        Assert.Single(evidenceMigration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(FinanceDbContext.BankStatementLineCheck,
            Assert.Single(line.GetCheckConstraints(), x => x.Name == "CK_BankStatementLines_Content").Sql);
        Assert.True(import.FindProperty(nameof(FinanceBankStatementImportRow.Version))!.IsConcurrencyToken);
        var unique = Assert.Single(line.GetIndexes(), x => x.IsUnique);
        Assert.Equal(["CompanyId", "BankAccountId", "Fingerprint", "Occurrence"], unique.Properties.Select(x => x.Name).ToArray());
        Assert.Equal("varchar(max)", line.FindProperty(nameof(FinanceBankStatementLineRow.AmountText))!.GetColumnType());

        var migration = new AddBankStatementImports();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(3, migration.UpOperations.OfType<CreateTableOperation>().Count());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52250", guard);
        Assert.Contains("[finance].[BankStatementImports]", guard);
        Assert.Contains("[finance].[BankStatementLines]", guard);
        Assert.Contains("[finance].[BankStatementCommands]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Contains("20261122201621_AddBankStatementImports", db.Database.GetMigrations());
    }

    [Fact]
    public void Confirmed_matches_are_one_active_per_line_and_record_and_their_down_refuses_while_rows_exist()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model;
        var match = model.FindEntityType(typeof(FinanceBankStatementMatchRow))!;
        var reversal = model.FindEntityType(typeof(FinanceBankStatementMatchReversalRow))!;
        Assert.Equal(FinanceDbContext.BankStatementMatchCheck,
            Assert.Single(match.GetCheckConstraints(), x => x.Name == "CK_BankStatementMatches_Content").Sql);
        Assert.Equal(FinanceDbContext.BankStatementMatchReversalCheck,
            Assert.Single(reversal.GetCheckConstraints(), x => x.Name == "CK_BankStatementMatchReversals_Content").Sql);
        Assert.NotEmpty(match.GetDeclaredQueryFilters());
        Assert.NotEmpty(reversal.GetDeclaredQueryFilters());
        Assert.True(match.FindProperty(nameof(FinanceBankStatementMatchRow.Version))!.IsConcurrencyToken);
        var active = match.GetIndexes().Where(x => x.IsUnique).ToDictionary(x => x.GetDatabaseName()!);
        Assert.Equal(["CompanyId", "LineId"], active["UX_BankStatementMatches_ActiveLine"].Properties.Select(x => x.Name).ToArray());
        Assert.Equal(["CompanyId", "CandidateKind", "RecordId"],
            active["UX_BankStatementMatches_ActiveRecord"].Properties.Select(x => x.Name).ToArray());
        Assert.Equal("[ReversalId] IS NULL", active["UX_BankStatementMatches_ActiveLine"].GetFilter());
        Assert.Equal("[ReversalId] IS NULL AND [CandidateKind] <> 4", active["UX_BankStatementMatches_ActiveRecord"].GetFilter());
        Assert.Equal(["CompanyId", "BankAccountId", "RecordId"],
            active["UX_BankStatementMatches_ActiveTransferLeg"].Properties.Select(x => x.Name).ToArray());
        Assert.Equal("[ReversalId] IS NULL AND [CandidateKind] = 4", active["UX_BankStatementMatches_ActiveTransferLeg"].GetFilter());
        Assert.Equal(["CompanyId", "MatchId"], Assert.Single(reversal.GetIndexes(), x => x.IsUnique).Properties.Select(x => x.Name).ToArray());

        var migration = new AddBankStatementMatches();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(2, migration.UpOperations.OfType<CreateTableOperation>().Count());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52251", guard);
        Assert.Contains("[finance].[BankStatementMatches]", guard);
        Assert.Contains("[finance].[BankStatementMatchReversals]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(new[] { "20261122220335_AddBankStatementMatches", "20261126181654_AddLeasingInstallmentVat",
                "20261127071245_BindOfficialInvoiceClaimsToAdmissionReceipts", "20261128150123_AddNonCashCreditActuals",
                "20261128175517_AddVerifiedBankTransactionClaims", "20261129132840_AddBankStatementRegisteredCounterpartyIbans",
                "20261129143902_ScopeBankStatementTransferMatchesToAccountLegs",
                "20261129170457_RequireParsedBankStatementEvidence",
            "20261129213530_RetainInvoiceEconomicDates",
            "20261129220448_RetainAllocationEconomicDates",
            "20261129224042_RetainCancellationEconomicDates", "20261206192433_AddCreditLimitOpeningBatches",
            "20261206221031_AddOpenItemOpeningBatches", "20261209063140_AddOpenItemOpeningLineExchange",
            "20261209144804_AddManualBankPaymentPurpose",
            "20261209154235_AddGivenInstruments",
            "20261209171501_AddRealizedExchangeDifferences",
            "20261209190237_AddCrossCurrencyAllocations",
            "20261209193646_AddCustomerInstrumentEndorsement",
            "20261209235741_AddPartyOffsets",
            "20261210073544_WidenRealizedExchangeSourcesForOffsets",
            "20261210073605_AddCustomerInstrumentAllocations",
            "20261210103102_AddEndorsementAllocationFxAndTransfer",
            "20261212131622_AddPartyOffsetReversals",
            "20261212152526_AddInstrumentOpeningBatches",
            "20261212163346_AddDishonouredInstrumentOpeningItems",
            "20261212183211_AddBankAccountCode",
            "20261214113014_AddReopenedReceivableInstrumentSettlement",
                "20261214203721_AddCashTreasuryMovements",
                "20261214230133_AddCashReceiptRejections",
                "20261215110653_AddExpensePaymentRecordApproval", "20261215111433_AddCashTransferApprovals",
                "20261219173401_AddDbsLines", "20261219194744_AddCompanyCards",
                "20261219214918_AddCompanyCardPayableSpends", "20261220011929_AddCompanyCardPayableExchangeDifferences",
                "20261220093237_AddExpenseClaims", "20261220111830_AddExpenseClaimApproval",
                "20261222135048_AddEmployeeAdvances", "20261222143901_AddTreasuryOpeningBatches", "20261222154649_AddEmployeeAdvanceMovements",
                "20261222210243_AddPartyWorkingTerms", "20261222213444_AddBankConfirmations",
                "20261223025619_AddSupplierAdvanceOffsets", "20261223121121_AddEmployeeAdvanceBankMovements",
                "20261223133148_AddAdvanceAmountsAndOutgoingPurpose", "20261223142708_AddExpensePaymentRejectionReceivables",
                "20261223165033_AddReceiptPurposeAndAdvanceRefund", "20261223170413_AddEndorsementSettlementEvidence",
                "20261223170433_AddEmployeeAdvanceCancellationAndReversal", "20261223170801_AddInvoiceAdmissionDocumentIdentity",
                "20261223170855_AddManualBankPaymentClosure", "20261224001423_AddEmployeeAdvancePaymentMoneyKept",
                "20261224012450_AddOpeningLateTransfer",
                "20261226034348_AddOpeningLedgerDay",
                "20261226050758_AddSupplierReturnRefund",
                "20261226115324_AddCustomerReturnRefusals",
                "20261226134500_AddOpeningCompletionDeclaration" },
            db.Database.GetMigrations().TakeLast(58));
        var legMigration = new ScopeBankStatementTransferMatchesToAccountLegs();
        Assert.Empty(legMigration.UpOperations.OfType<SqlOperation>());
        var legGuard = Assert.IsType<SqlOperation>(legMigration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52491", legGuard);
        Assert.Contains("HAVING COUNT_BIG(*) > 1", legGuard);
        Assert.Single(legMigration.DownOperations.OfType<SqlOperation>());
    }
}
