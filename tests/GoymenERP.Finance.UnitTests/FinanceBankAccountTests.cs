using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FS0 without a database: the bank account model (schema, filter, the Ö4 check, the command
/// target), the write guard, the payload hash and every refusal that must happen before anything
/// is read. What SQL Server enforces is proven by the relational acceptance tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceBankAccountTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CompanyB = Guid.Parse("12121212-1212-1212-1212-121212121212");
    private static readonly Guid Currency = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset At = new DateTimeOffset(2026, 9, 18, 9, 0, 0, TimeSpan.Zero);
    private const string Actor = "SENTETIK-proposer";

    [Fact]
    public void A_bank_account_is_a_company_row_whose_approval_is_held_by_the_database()
    {
        using var context = Context();
        var accounts = context.Model.FindEntityType(typeof(BankAccountRow))!;
        Assert.Equal((FinanceDbContext.Schema, "BankAccounts"), (accounts.GetSchema(), accounts.GetTableName()));
        Assert.Single(accounts.GetDeclaredQueryFilters());
        Assert.True(accounts.FindProperty(nameof(BankAccountRow.Version))!.IsConcurrencyToken);
        // Exactly the port's fields plus the lifecycle trace: no balance, no money column.
        Assert.DoesNotContain(accounts.GetProperties(), property => property.ClrType == typeof(decimal));

        var design = context.GetService<IDesignTimeModel>().Model;
        var designAccounts = design.FindEntityType(typeof(BankAccountRow))!;
        var approval = Assert.Single(designAccounts.GetCheckConstraints(), check => check.Name == "CK_BankAccounts_Approval");
        Assert.Contains("[ApprovedBy] <> [ProposedBy]", approval.Sql, StringComparison.Ordinal);
        Assert.Equal(FinanceDbContext.IdentityCollation, designAccounts.FindProperty(nameof(BankAccountRow.ProposedBy))!.GetCollation());
        Assert.Equal(FinanceDbContext.IdentityCollation, designAccounts.FindProperty(nameof(BankAccountRow.ApprovedBy))!.GetCollation());

        // The shared command record names at most one target; none only for a recorded refusal (ADR-011 §7).
        var commands = design.FindEntityType(typeof(FinanceCommandRow))!;
        var target = Assert.Single(commands.GetCheckConstraints(), check => check.Name == "CK_Commands_Target");
        Assert.Equal(FinanceDbContext.TargetCheck, target.Sql);
        Assert.EndsWith("OR ([DraftId] IS NULL AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') = 'ValidationFailed')",
            target.Sql, StringComparison.Ordinal);
        Assert.All(commands.GetForeignKeys().Where(key => key.PrincipalEntityType.ClrType != typeof(OrganizationCompanyReference)),
            key => Assert.False(key.IsRequired));
    }

    [Fact]
    public void The_bank_account_migration_is_discoverable()
    {
        using var context = Context();
        var migrations = context.Database.GetMigrations().ToArray();
        Assert.Contains(migrations, migration => migration.EndsWith("_AddBankAccounts", StringComparison.Ordinal));
        const string customerInstruments = "20260927180000_AddCustomerInstruments";
        const string officialInvoiceImport = "20260930185113_AddOfficialInvoiceImportApprovalV1";
        const string officialInvoiceImportWorkDelivery = "20261005213000_AddOfficialInvoiceImportWorkDeliveryV1";
        Assert.Contains(customerInstruments, migrations);
        Assert.Contains(officialInvoiceImport, migrations);
        Assert.Contains(officialInvoiceImportWorkDelivery, migrations);
        const string openItemDirection = "20261102134844_AddOpenItemDirection";
        Assert.Contains(openItemDirection, migrations);
        Assert.True(Array.IndexOf(migrations, customerInstruments) < Array.IndexOf(migrations, officialInvoiceImport));
        Assert.True(Array.IndexOf(migrations, officialInvoiceImport) < Array.IndexOf(migrations, officialInvoiceImportWorkDelivery));
        Assert.True(Array.IndexOf(migrations, officialInvoiceImportWorkDelivery) < Array.IndexOf(migrations, openItemDirection));
        const string openItemInvoiceExchange = "20261102220923_AddOpenItemInvoiceExchange";
        Assert.True(Array.IndexOf(migrations, openItemDirection) < Array.IndexOf(migrations, openItemInvoiceExchange));
        const string invoiceCancellations = "20261107131505_AddInvoiceCancellations";
        Assert.True(Array.IndexOf(migrations, openItemInvoiceExchange) < Array.IndexOf(migrations, invoiceCancellations));
        const string paymentAllocations = "20261107154419_AddPaymentAllocations";
        Assert.True(Array.IndexOf(migrations, invoiceCancellations) < Array.IndexOf(migrations, paymentAllocations));
        const string paymentReversals = "20261111184316_AddPaymentReversals";
        Assert.True(Array.IndexOf(migrations, paymentAllocations) < Array.IndexOf(migrations, paymentReversals));
        const string officialSalesInvoices = "20261111233047_AddOfficialSalesInvoices";
        Assert.True(Array.IndexOf(migrations, paymentReversals) < Array.IndexOf(migrations, officialSalesInvoices));
        const string cashAccounts = "20261112070144_AddCashAccounts";
        Assert.True(Array.IndexOf(migrations, officialSalesInvoices) < Array.IndexOf(migrations, cashAccounts));
        const string cashAccountStateChanges = "20261113161917_AddCashAccountStateChanges";
        Assert.True(Array.IndexOf(migrations, cashAccounts) < Array.IndexOf(migrations, cashAccountStateChanges));
        const string officialSalesInvoiceDecisions = "20261114073527_AddOfficialSalesInvoiceRejectionAndWithdrawal";
        Assert.True(Array.IndexOf(migrations, cashAccountStateChanges)
            < Array.IndexOf(migrations, officialSalesInvoiceDecisions));
        const string partyCreditLimits = "20261114200445_AddPartyCreditLimits";
        Assert.True(Array.IndexOf(migrations, officialSalesInvoiceDecisions) < Array.IndexOf(migrations, partyCreditLimits));
        const string customerReturnCredits = "20261114231451_AddCustomerReturnCredits";
        Assert.True(Array.IndexOf(migrations, partyCreditLimits) < Array.IndexOf(migrations, customerReturnCredits));
        const string expensePayments = "20261115000505_AddExpensePayments";
        Assert.True(Array.IndexOf(migrations, customerReturnCredits) < Array.IndexOf(migrations, expensePayments));
        const string partyCreditLimitSecondPerson = "20261115121907_RequirePartyCreditLimitSecondPerson";
        Assert.True(Array.IndexOf(migrations, expensePayments) < Array.IndexOf(migrations, partyCreditLimitSecondPerson));
        const string officialInvoiceIdentityClaims = "20261115122126_AddOfficialInvoiceIdentityClaims";
        Assert.True(Array.IndexOf(migrations, partyCreditLimitSecondPerson)
            < Array.IndexOf(migrations, officialInvoiceIdentityClaims));
        const string cashTransfers = "20261115145712_AddCashTransfers";
        Assert.True(Array.IndexOf(migrations, officialInvoiceIdentityClaims) < Array.IndexOf(migrations, cashTransfers));
        const string partyCreditLimitOneStep = "20261115163811_RestorePartyCreditLimitOneStep";
        Assert.True(Array.IndexOf(migrations, cashTransfers) < Array.IndexOf(migrations, partyCreditLimitOneStep));
        const string partyCollaterals = "20261115184536_AddPartyCollaterals";
        Assert.True(Array.IndexOf(migrations, partyCreditLimitOneStep) < Array.IndexOf(migrations, partyCollaterals));
        // The NEWEST migration is pinned by name on purpose: the customer collateral master (API-85b, FNS-D57/D31) is
        // the reviewed append, never an unreviewed migration that silently becomes authoritative. By
        // migration id the official sales invoice record itself (F-005 D1, FNS-D17…D21) sits between the payment
        // reversals (API-23) and the cash accounts (API-30), whose passivation and reactivation precede the
        // rejection and withdrawal of a pending official sales invoice record (FNS-D39), which the credit limit
        // master (API-85a L1, FNS-D27/D27a) follows; the customer return credits (F-019), the expense payments
        // (FNS-D25), the second-person credit limit check (FNS-D45, kept in the chain), the official invoice
        // identity claims (FIN-S5) and the transfer and currency exchange record (FNS-D24) follow it, and the
        // restored one-step credit limit check follows them; the customer collateral master follows it.
        // W5 then adds approved openings, their immutable reversals/movements and the credit master.
        const string openingBalances = "20261116080924_AddOpeningBalances";
        const string openingReversals = "20261116104128_AddOpeningBalanceReversalsAndMovements";
        const string creditAccounts = "20261116111738_AddCreditAccounts";
        Assert.Contains(openingBalances, migrations);
        Assert.Contains(openingReversals, migrations);
        Assert.Contains(creditAccounts, migrations);
        Assert.True(Array.IndexOf(migrations, partyCollaterals) < Array.IndexOf(migrations, openingBalances));
        Assert.True(Array.IndexOf(migrations, openingBalances) < Array.IndexOf(migrations, openingReversals));
        Assert.True(Array.IndexOf(migrations, openingReversals) < Array.IndexOf(migrations, creditAccounts));
        const string creditSourceProfiles = "20261116233417_AddCreditSourceProfiles";
        Assert.Contains(creditSourceProfiles, migrations);
        Assert.True(Array.IndexOf(migrations, creditAccounts) < Array.IndexOf(migrations, creditSourceProfiles));
        const string sourceDates = "20261117000542_AddOfficialSalesInvoiceSourceDate";
        Assert.Contains(sourceDates, migrations);
        Assert.True(Array.IndexOf(migrations, creditSourceProfiles) < Array.IndexOf(migrations, sourceDates));
        const string collateralBankProof = "20261117220054_AddCollateralBankProof";
        Assert.Contains(collateralBankProof, migrations);
        Assert.True(Array.IndexOf(migrations, sourceDates) < Array.IndexOf(migrations, collateralBankProof));
        // WP12 appends the bank statement import (FNS-D13/D52) after the collateral bank proof.
        const string bankStatementImports = "20261122201621_AddBankStatementImports";
        Assert.Contains(bankStatementImports, migrations);
        Assert.True(Array.IndexOf(migrations, collateralBankProof) < Array.IndexOf(migrations, bankStatementImports));
        // FNS-D113 then appends the confirmed matches and their reversal records.
        const string bankStatementMatches = "20261122220335_AddBankStatementMatches";
        Assert.True(Array.IndexOf(migrations, bankStatementImports) < Array.IndexOf(migrations, bankStatementMatches));
        const string leasingVat = "20261126181654_AddLeasingInstallmentVat";
        const string legalIdentity = "20261127071245_BindOfficialInvoiceClaimsToAdmissionReceipts";
        const string nonCashActuals = "20261128150123_AddNonCashCreditActuals";
        const string verifiedBankClaims = "20261128175517_AddVerifiedBankTransactionClaims";
        const string registeredStatementIbans = "20261129132840_AddBankStatementRegisteredCounterpartyIbans";
        Assert.Equal(new[] { bankStatementMatches, leasingVat, legalIdentity, nonCashActuals,
            verifiedBankClaims, registeredStatementIbans,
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
                "20261222135048_AddEmployeeAdvances",
            "20261222143901_AddTreasuryOpeningBatches", "20261222154649_AddEmployeeAdvanceMovements",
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
            migrations.TakeLast(58));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("edit-name")]
    [InlineData("edit-currency")]
    [InlineData("edit-proposer")]
    [InlineData("other-company")]
    public void An_account_is_never_deleted_renamed_recurrencied_or_written_for_another_company(string fault)
    {
        using var context = Context();
        switch (fault)
        {
            case "delete":
                context.BankAccounts.Remove(Attach(context, Account()));
                break;
            case "edit-name":
                Attach(context, Account()).DisplayName = "SENTETIK başka ad";
                break;
            case "edit-currency":
                Attach(context, Account()).CurrencyId = Guid.NewGuid();
                break;
            case "edit-proposer":
                Attach(context, Account()).ProposedBy = "SENTETIK-other";
                break;
            default:
                var row = Account();
                row.CompanyId = CompanyB;
                context.BankAccounts.Add(row);
                break;
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    /// <summary>
    /// YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3): the write guard admits the code's own one-step transition and
    /// nothing riding on it. A code is never cleared, and no other transition (approval, IBAN) may carry a code change.
    /// The database is unreachable here, so an admitted save fails only at the connection, past the guard.
    /// </summary>
    [Theory]
    [InlineData("give-code", true)]
    [InlineData("change-code", true)]
    [InlineData("clear-code", false)]
    [InlineData("code-with-approval", false)]
    [InlineData("code-with-iban", false)]
    [InlineData("code-with-name", false)]
    public void The_write_guard_admits_only_the_one_step_code_transition(string change, bool admitted)
    {
        using var context = Context();
        var row = Account();
        row.Code = change is "change-code" or "clear-code" ? "SNT-OLD" : null;
        Attach(context, row);
        switch (change)
        {
            case "give-code":
            case "change-code":
                row.Code = "SNT-NEW";
                break;
            case "clear-code":
                row.Code = null;
                break;
            case "code-with-approval":
                row.Code = "SNT-NEW";
                row.Status = 2;
                row.ApprovedBy = "SENTETIK-approver";
                row.ApprovedAtUtc = At;
                break;
            case "code-with-iban":
                row.Code = "SNT-NEW";
                row.Iban = "TR330006100519786457841326";
                break;
            default:
                row.Code = "SNT-NEW";
                row.DisplayName = "SENTETIK başka ad";
                break;
        }

        row.Version++;
        var error = Assert.IsType<InvalidOperationException>(Record.Exception(() => context.SaveChanges()));
        // The guards' own refusals name the bank account or the Finance row; the unreachable database (past the guards)
        // surfaces as EF's transient-failure wrapper instead.
        var guarded = error.Message.StartsWith("Banka hesabı", StringComparison.Ordinal)
            || error.Message.StartsWith("Finans kaydının", StringComparison.Ordinal);
        Assert.True(guarded != admitted, error.Message);
    }

    [Fact]
    public void The_payload_hash_names_the_command_and_every_field()
    {
        var propose = new BankAccountProposeRequest("SENTETIK hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false);
        var hash = FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand, propose);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand,
            new BankAccountProposeRequest("SENTETIK hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false)));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand,
            propose with { DisplayName = "SENTETIK hesap 2" }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand,
            propose with { CurrencyId = Guid.NewGuid() }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ApproveCommand, propose));
        // YOL-D118: the code takes part in the hash when it is given...
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand,
            propose with { Code = "SENTETIK-1" }));
    }

    [Fact]
    public void A_proposal_without_a_code_hashes_as_it_did_before_the_code_existed()
    {
        // ...and stays out of it when absent, so a key recorded before YOL-D118 still replays (no "code" member at all).
        var propose = new BankAccountProposeRequest("SENTETIK hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false);
        var legacy = new LegacyProposeRequest("SENTETIK hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false);
        Assert.Equal(FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand, legacy),
            FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand, propose));
    }

    [Theory]
    [InlineData("isbank-tl", "ISBANK-TL", true)]
    [InlineData("  Garanti_USD ", "GARANTI_USD", true)]
    [InlineData("01", "01", true)]
    [InlineData("A.B", "A.B", false)]
    [InlineData("_X", "_X", false)]
    [InlineData("iş-tl", "IŞ-TL", false)]
    [InlineData("   ", "", false)]
    public void A_bank_account_code_is_normalised_then_judged(string written, string normalized, bool valid)
    {
        Assert.Equal(normalized, FinanceBankAccountCode.Normalize(written));
        Assert.Equal(valid, FinanceBankAccountCode.IsValid(FinanceBankAccountCode.Normalize(written)));
    }

    [Fact]
    public void The_bank_account_code_is_a_nullable_per_company_unique_column_whose_Down_refuses_while_a_code_exists()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(BankAccountRow))!;
        var code = design.FindProperty(nameof(BankAccountRow.Code))!;
        Assert.True(code.IsNullable);
        Assert.Equal(FinanceBankAccountCode.MaximumLength, code.GetMaxLength());
        Assert.False(code.IsUnicode());
        var index = Assert.Single(design.GetIndexes(), candidate => candidate.GetDatabaseName() == "UX_BankAccounts_CompanyId_Code");
        Assert.True(index.IsUnique);
        Assert.Equal([nameof(BankAccountRow.CompanyId), nameof(BankAccountRow.Code)], index.Properties.Select(property => property.Name));
        Assert.Equal("[Code] IS NOT NULL", index.GetFilter());
        var check = Assert.Single(design.GetCheckConstraints(), candidate => candidate.Name == "CK_BankAccounts_Code");
        Assert.Equal(FinanceDbContext.BankAccountCodeCheck, check.Sql);

        var migration = new GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations.AddBankAccountCode();
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52577", guard, StringComparison.Ordinal);
        Assert.Contains("[Code] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
    }

    /// <summary>The propose request's shape before YOL-D118, member for member.</summary>
    private sealed record LegacyProposeRequest(string DisplayName, Guid CurrencyId, string BankName, string AccountType,
        bool MoneyMovementEligible, string? BranchName = null, string? BranchCode = null, string? Iban = null,
        string? AccountNumber = null);

    [Theory]
    [InlineData("other-actor", CommandOutcome.Denied, null)]
    [InlineData("other-company", CommandOutcome.Denied, null)]
    [InlineData("permission-denied", CommandOutcome.Denied, null)]
    [InlineData("permission-unavailable", CommandOutcome.Unavailable, "finance_permission_mapping_unavailable")]
    [InlineData("key-with-space", CommandOutcome.ValidationFailed, "idempotency_key_invalid")]
    [InlineData("null-name", CommandOutcome.ValidationFailed, "display_name_invalid")]
    // K2 (Sinan #66 5748258299): bank name and account type are MANDATORY on a card written from now
    // on, and an IBAN that is given must be structurally valid. These rows go through the real
    // ProposeAsync against an unreachable database, so they also pin that the card is judged BEFORE
    // anything is read — a refusal here cannot have touched a row.
    [InlineData("no-bank-name", CommandOutcome.ValidationFailed, "bank_name_required")]
    [InlineData("blank-bank-name", CommandOutcome.ValidationFailed, "bank_name_required")]
    [InlineData("no-account-type", CommandOutcome.ValidationFailed, "account_type_required")]
    [InlineData("bad-iban", CommandOutcome.ValidationFailed, "iban_invalid")]
    // B3 + K2: the IBAN requirement attaches to the DECLARATION, not to the other fields. A card that
    // says it is for payment or collection and carries no IBAN is refused; the very same card
    // declaring false is accepted, which is K2's IBAN-less special credit or term account.
    [InlineData("eligible-without-iban", CommandOutcome.ValidationFailed, "iban_required_for_money_movement")]
    // YOL-D118: a code that IS given must be a code (ASCII letters, digits, '_' or '-', at most 32), judged before any read.
    [InlineData("code-with-space", CommandOutcome.ValidationFailed, "bank_account_code_invalid")]
    [InlineData("code-turkish-letter", CommandOutcome.ValidationFailed, "bank_account_code_invalid")]
    [InlineData("code-too-long", CommandOutcome.ValidationFailed, "bank_account_code_invalid")]
    [InlineData("code-leading-dash", CommandOutcome.ValidationFailed, "bank_account_code_invalid")]
    public async Task A_proposal_is_refused_before_anything_is_read(string fault, CommandOutcome outcome, string? code)
    {
        var permission = fault switch
        {
            "permission-denied" => PermissionDecision.Denied,
            "permission-unavailable" => PermissionDecision.Unavailable,
            _ => PermissionDecision.Allowed,
        };
        await using var context = Context();
        var service = Service(context, permission);
        var finance = new FinanceContext(fault == "other-company" ? CompanyB : CompanyA,
            fault == "other-actor" ? "SENTETIK-someone-else" : Actor, "SENTETIK-correlation", null);
        var key = new CommandMetadata(fault == "key-with-space" ? " k-1" : "k-1");
        var request = new BankAccountProposeRequest(
            fault == "null-name" ? null! : "SENTETIK hesap",
            Currency,
            fault switch { "no-bank-name" => null!, "blank-bank-name" => "   ", _ => "SENTETIK Banka" },
            fault == "no-account-type" ? null! : "SENTETIK tür",
            // B3: only the money-eligible fault declares itself for money movement. Every other case
            // declares false, so the IBAN rule cannot be what refuses them.
            MoneyMovementEligible: fault == "eligible-without-iban",
            // A structurally invalid IBAN: the published TR example with one character altered, so the
            // refusal is the checksum and not the length or the shape.
            Iban: fault == "bad-iban" ? "TR330006100519786457841327" : null,
            Code: fault switch
            {
                "code-with-space" => "IS TL",
                "code-turkish-letter" => "İŞ-TL",
                "code-too-long" => new string('A', FinanceBankAccountCode.MaximumLength + 1),
                "code-leading-dash" => "-ISTL",
                _ => null,
            });

        // The context's database is unreachable: any read would throw, so a result proves nothing was read.
        var result = await service.ProposeAsync(finance, key, request, CancellationToken.None);

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Resource);
        if (code is not null)
        {
            Assert.Equal(code, Assert.Single(result.Issues).Code);
        }
    }

    [Theory]
    [InlineData("empty-account", "accountId")]
    [InlineData("null-version", "expectedVersion")]
    [InlineData("padded-version", "expectedVersion")]
    [InlineData("blank-version", "expectedVersion")]
    public async Task A_malformed_approval_names_its_own_field_before_anything_is_read(string fault, string field)
    {
        await using var context = Context();
        var request = new BankAccountApproveRequest(fault == "empty-account" ? Guid.Empty : Guid.NewGuid(), fault switch
        {
            "null-version" => null!,
            "padded-version" => " 1",
            "blank-version" => " ",
            _ => "1",
        });

        // The context's database is unreachable: a result proves nothing was read.
        var result = await Service(context, PermissionDecision.Allowed).ApproveAsync(
            new FinanceContext(CompanyA, Actor, "SENTETIK-correlation", null), new CommandMetadata("k-1"), request, CancellationToken.None);

        Assert.Equal(CommandOutcome.ValidationFailed, result.Outcome);
        Assert.Equal(field, Assert.Single(result.Issues).Field);
    }

    /// <summary>
    /// YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3, "Tek adımda"): setting a code is judged — authority, key,
    /// identity, version text, a code that is present and valid — before anything is read. The database here is
    /// unreachable, so a result proves no read happened; the authority asked is the propose name's action.
    /// </summary>
    [Theory]
    [InlineData("other-actor", CommandOutcome.Denied, null, null)]
    [InlineData("other-company", CommandOutcome.Denied, null, null)]
    [InlineData("permission-denied", CommandOutcome.Denied, null, null)]
    [InlineData("permission-unavailable", CommandOutcome.Unavailable, "permission", "finance_permission_mapping_unavailable")]
    [InlineData("key-with-space", CommandOutcome.ValidationFailed, "idempotencyKey", "idempotency_key_invalid")]
    [InlineData("empty-account", CommandOutcome.ValidationFailed, "expectedVersion", "identity_required")]
    [InlineData("padded-version", CommandOutcome.ValidationFailed, "expectedVersion", "identity_required")]
    [InlineData("null-code", CommandOutcome.ValidationFailed, "code", "bank_account_code_required")]
    [InlineData("blank-code", CommandOutcome.ValidationFailed, "code", "bank_account_code_required")]
    [InlineData("code-with-space", CommandOutcome.ValidationFailed, "code", "bank_account_code_invalid")]
    [InlineData("code-turkish-letter", CommandOutcome.ValidationFailed, "code", "bank_account_code_invalid")]
    [InlineData("code-too-long", CommandOutcome.ValidationFailed, "code", "bank_account_code_invalid")]
    [InlineData("code-leading-underscore", CommandOutcome.ValidationFailed, "code", "bank_account_code_invalid")]
    public async Task Setting_a_code_is_refused_before_anything_is_read(string fault, CommandOutcome outcome, string? field,
        string? code)
    {
        var decision = fault switch
        {
            "permission-denied" => PermissionDecision.Denied,
            "permission-unavailable" => PermissionDecision.Unavailable,
            _ => PermissionDecision.Allowed,
        };
        await using var context = Context();
        var permissions = new RecordingPermission(decision);
        var finance = new FinanceContext(fault == "other-company" ? CompanyB : CompanyA,
            fault == "other-actor" ? "SENTETIK-someone-else" : Actor, "SENTETIK-correlation", null);
        var request = new BankAccountCodeSetRequest(
            fault == "empty-account" ? Guid.Empty : Guid.NewGuid(),
            fault == "padded-version" ? " 1" : "1",
            fault switch
            {
                "null-code" => null!,
                "blank-code" => "   ",
                "code-with-space" => "IS TL",
                "code-turkish-letter" => "İŞ-TL",
                "code-too-long" => new string('A', FinanceBankAccountCode.MaximumLength + 1),
                "code-leading-underscore" => "_ISTL",
                _ => "SNT-BNK-01",
            });

        var result = await Service(context, permissions).SetCodeAsync(finance,
            new CommandMetadata(fault == "key-with-space" ? " k-1" : "k-1"), request, CancellationToken.None);

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Resource);
        Assert.False(result.IsReplay);
        if (code is not null)
        {
            var issue = Assert.Single(result.Issues);
            Assert.Equal(field, issue.Field);
            Assert.Equal(code, issue.Code);
        }

        // Only the code command's own action was measured: no other name stands in for it.
        Assert.All(permissions.Actions, action => Assert.Equal(FinanceAction.SetBankAccountCode, action));
    }

    [Fact]
    public void Setting_a_code_runs_on_the_existing_propose_name_and_its_own_command_name()
    {
        // SINAN-CEVAP 7660186861 item 3: "banka hesabı önerme yetkisi olan kişi" — the existing name, no new grant.
        Assert.Equal(ErpPermissions.FinanceBankAccountPropose, FinancePermissionPort.NameOf(FinanceAction.SetBankAccountCode));
        Assert.Equal("finance.bank-account.code.set", FinanceBankAccountService.SetCodeCommand);
        Assert.Equal(4, new[]
        {
            FinanceBankAccountService.ProposeCommand, FinanceBankAccountService.ProposeIbanChangeCommand,
            FinanceBankAccountService.ApproveCommand, FinanceBankAccountService.SetCodeCommand,
        }.Distinct(StringComparer.Ordinal).Count());

        var request = new BankAccountCodeSetRequest(Guid.Parse("44444444-4444-4444-4444-444444444444"), "3", "SNT-BNK-01");
        var hash = FinanceBankAccountService.PayloadHash(FinanceBankAccountService.SetCodeCommand, request);
        Assert.Equal(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.SetCodeCommand, request with { }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.SetCodeCommand,
            request with { Code = "SNT-BNK-02" }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.SetCodeCommand,
            request with { ExpectedVersion = "4" }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.SetCodeCommand,
            request with { AccountId = Guid.NewGuid() }));
        Assert.NotEqual(hash, FinanceBankAccountService.PayloadHash(FinanceBankAccountService.ProposeCommand, request));
    }

    [Theory]
    [InlineData("permission-denied", ReadOutcome.Denied)]
    [InlineData("permission-unavailable", ReadOutcome.Unavailable)]
    [InlineData("other-company", ReadOutcome.Denied)]
    public async Task A_read_is_refused_before_anything_is_read(string fault, ReadOutcome outcome)
    {
        var permission = fault switch
        {
            "permission-denied" => PermissionDecision.Denied,
            "permission-unavailable" => PermissionDecision.Unavailable,
            _ => PermissionDecision.Allowed,
        };
        await using var context = Context();
        var service = Service(context, permission);
        var finance = new FinanceContext(fault == "other-company" ? CompanyB : CompanyA, Actor, "SENTETIK-correlation", null);

        Assert.Equal(outcome, (await service.ListAuthorizedAsync(finance, CancellationToken.None)).Outcome);
        Assert.Equal(outcome, (await service.GetAuthorizedAsync(finance, Guid.NewGuid(), CancellationToken.None)).Outcome);
        Assert.Equal(outcome, (await service.ListMasterAsync(finance, CancellationToken.None)).Outcome);
        Assert.Equal(outcome, (await service.CurrencyCandidatesAsync(finance, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task The_currency_candidates_are_Settings_answer_as_given_and_never_a_default()
    {
        await using var context = Context();
        var finance = new FinanceContext(CompanyA, Actor, "SENTETIK-correlation", null);
        MoneyCurrencyCandidateV1[] given =
        [
            new MoneyCurrencyCandidateV1(Guid.Parse("33333333-3333-3333-3333-333333333333"), "USD", "SENTETIK Dolar"),
            new MoneyCurrencyCandidateV1(Currency, "TRY", "SENTETIK Lira"),
        ];
        var permissions = new RecordingPermission(PermissionDecision.Allowed);

        var found = await Service(context, permissions, new Candidates(given)).CurrencyCandidatesAsync(finance, CancellationToken.None);

        Assert.Equal(ReadOutcome.Found, found.Outcome);
        Assert.Equal(CompanyA, found.Resource!.CompanyId);
        // Order kept, nothing added, nothing picked.
        Assert.Equal(given.Select(item => (item.CurrencyId, item.Code, item.DisplayLabel)),
            found.Resource.Items.Select(item => (item.CurrencyId, item.Code, item.DisplayLabel)));
        // The propose authority is measured before Settings and again after it.
        Assert.Equal([FinanceAction.ProposeBankAccount, FinanceAction.ProposeBankAccount], permissions.Actions);

        // No candidates is an honest empty list, not a made-up one.
        var empty = await Service(context, PermissionDecision.Allowed, new Candidates([])).CurrencyCandidatesAsync(finance,
            CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, empty.Outcome);
        Assert.Empty(empty.Resource!.Items);
    }

    [Theory]
    [InlineData("settings_provider_unavailable", ReadOutcome.Unavailable)]
    [InlineData("settings_access_denied", ReadOutcome.Denied)]
    [InlineData("malformed", ReadOutcome.Unavailable)]
    public async Task An_unusable_candidate_source_is_refused_never_emptied(string fault, ReadOutcome outcome)
    {
        await using var context = Context();
        ISettingsMoneyCandidateReader reader = fault == "malformed"
            ? new Candidates([new MoneyCurrencyCandidateV1(Currency, "TRY", "A"), new MoneyCurrencyCandidateV1(Currency, "TRY", "B")])
            : new FailingCandidates(fault);

        var result = await Service(context, PermissionDecision.Allowed, reader).CurrencyCandidatesAsync(
            new FinanceContext(CompanyA, Actor, "SENTETIK-correlation", null), CancellationToken.None);

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Resource);
    }

    private static FinanceBankAccountService Service(FinanceDbContext context, PermissionDecision permission,
        ISettingsMoneyCandidateReader? currencies = null) =>
        Service(context, new RecordingPermission(permission), currencies);

    private static FinanceBankAccountService Service(FinanceDbContext context, IFinancePermissionPort permissions,
        ISettingsMoneyCandidateReader? currencies = null)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new FinanceBankAccountService(context, company, new FixedUser(Actor, CompanyA), permissions,
            currencies ?? new NoCandidates(), new AuditEventCollector(),
            new FinanceBankAccountEnvelopes(
                new FinanceAuditEnvelope("finance.bank-account.propose", ["SENTETIK-FINANCE"], "Web"),
                new FinanceAuditEnvelope("finance.bank-account.approve", ["SENTETIK-FINANCE"], "Web")),
            TimeProvider.System);
    }

    private static BankAccountRow Account() => new BankAccountRow
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, CurrencyId = Currency, DisplayName = "SENTETIK hesap", Status = 1, Version = 1,
        ProposedBy = Actor, ProposedAtUtc = At, UpdatedAtUtc = At,
    };

    private static T Attach<T>(FinanceDbContext context, T row) where T : class
    {
        context.Attach(row);
        return row;
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;")
            .Options;
        return new FinanceDbContext(options, company);
    }

    private sealed class RecordingPermission(PermissionDecision decision) : IFinancePermissionPort
    {
        public List<FinanceAction> Actions { get; } = [];

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            Actions.Add(action);
            return Task.FromResult(decision);
        }
    }

    private sealed class Candidates(IReadOnlyList<MoneyCurrencyCandidateV1> candidates) : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(candidates);
    }

    private sealed class FailingCandidates(string code) : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            throw new SettingsPrerequisiteException(code);
    }

    /// <summary>Never reached by these tests: every refusal comes before Settings is asked.</summary>
    private sealed class NoCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Settings must not be asked before the refusal.");
    }

    private sealed class FixedUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
