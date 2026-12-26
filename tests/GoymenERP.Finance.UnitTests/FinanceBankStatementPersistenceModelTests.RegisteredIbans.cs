using System.Globalization;
using GoymenERP.BuildingBlocks.Banking;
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
    public void Statement_counterparty_iban_storage_matches_native_registry_and_preserves_legacy_shrink_guard()
    {
        var company = new CompanyContext();
        company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model;
        var line = model.FindEntityType(typeof(FinanceBankStatementLineRow))!;
        var iban = line.FindProperty(nameof(FinanceBankStatementLineRow.CounterpartyIban))!;
        Assert.Equal(IbanRegistryV1.MaximumLength, iban.GetMaxLength());
        Assert.False(iban.IsUnicode());
        var content = Assert.Single(line.GetCheckConstraints(), x => x.Name == "CK_BankStatementLines_Content").Sql;
        foreach (var (country, length) in IbanRegistryV1.Lengths)
            Assert.Contains("(LEFT([CounterpartyIban], 2) = '" + country + "' AND LEN([CounterpartyIban]) = "
                + length.ToString(CultureInfo.InvariantCulture) + ")", content);
        Assert.Contains("SUBSTRING([CounterpartyIban], 3, 24) NOT LIKE '%[^0-9]%'", content);
        var migration = new AddBankStatementRegisteredCounterpartyIbans();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var alter = Assert.Single(migration.UpOperations.OfType<AlterColumnOperation>());
        Assert.Equal(("finance", "BankStatementLines", "CounterpartyIban"),
            (alter.Schema, alter.Table, alter.Name));
        Assert.Equal(IbanRegistryV1.MaximumLength, alter.MaxLength);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52421", guard);
        Assert.Contains("[finance].[BankStatementLines]", guard);
        Assert.Contains("UPDLOCK", guard);
        Assert.Contains("HOLDLOCK", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Single(migration.DownOperations.OfType<AlterColumnOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(new[] { nameof(AddBankStatementRegisteredCounterpartyIbans), nameof(ScopeBankStatementTransferMatchesToAccountLegs),
                nameof(RequireParsedBankStatementEvidence), nameof(RetainInvoiceEconomicDates),
                nameof(RetainAllocationEconomicDates), nameof(RetainCancellationEconomicDates),
                nameof(AddCreditLimitOpeningBatches), nameof(AddOpenItemOpeningBatches), nameof(AddOpenItemOpeningLineExchange),
                nameof(AddManualBankPaymentPurpose),
                nameof(AddGivenInstruments),
                nameof(AddRealizedExchangeDifferences),
                nameof(AddCrossCurrencyAllocations),
                nameof(AddCustomerInstrumentEndorsement), nameof(AddPartyOffsets), nameof(WidenRealizedExchangeSourcesForOffsets),
                nameof(AddCustomerInstrumentAllocations),
                nameof(AddEndorsementAllocationFxAndTransfer), nameof(AddPartyOffsetReversals),
                nameof(AddInstrumentOpeningBatches), nameof(AddDishonouredInstrumentOpeningItems),
                nameof(AddBankAccountCode), nameof(AddReopenedReceivableInstrumentSettlement), nameof(AddCashTreasuryMovements),
                nameof(AddCashReceiptRejections), nameof(AddExpensePaymentRecordApproval),
                nameof(AddCashTransferApprovals), nameof(AddDbsLines),
                nameof(AddCompanyCards), nameof(AddCompanyCardPayableSpends),
                nameof(AddCompanyCardPayableExchangeDifferences), nameof(AddExpenseClaims),
                nameof(AddExpenseClaimApproval), nameof(AddEmployeeAdvances),
                nameof(AddTreasuryOpeningBatches), nameof(AddEmployeeAdvanceMovements), nameof(AddPartyWorkingTerms),
                nameof(AddBankConfirmations), nameof(AddSupplierAdvanceOffsets),
                nameof(AddEmployeeAdvanceBankMovements), nameof(AddAdvanceAmountsAndOutgoingPurpose),
                nameof(AddExpensePaymentRejectionReceivables), nameof(AddReceiptPurposeAndAdvanceRefund),
                nameof(AddEndorsementSettlementEvidence), nameof(AddEmployeeAdvanceCancellationAndReversal),
                nameof(AddInvoiceAdmissionDocumentIdentity), nameof(AddManualBankPaymentClosure),
                nameof(AddEmployeeAdvancePaymentMoneyKept), nameof(AddOpeningLateTransfer),
                nameof(AddOpeningLedgerDay),
                nameof(AddSupplierReturnRefund), nameof(AddCustomerReturnRefusals), nameof(AddOpeningCompletionDeclaration) },
            db.Database.GetMigrations().TakeLast(53).Select(x => x.Split('_', 2)[1]));
    }
}
