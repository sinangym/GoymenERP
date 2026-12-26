using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// Finance's own tables in the <c>finance</c> schema (FIN-T04a, ADR-002).
/// <list type="bullet">
/// <item>Every row is a tenant row: a global query filter on the server-resolved company, and a
/// write guard that refuses any row of another company, any company change and any write without a
/// resolved company.</item>
/// <item>A receipt draft changes only its preparation fields, version and update trace; nothing is
/// deleted. A command record is append-only.</item>
/// <item>A money event (FIN-T05a) is one per (company, source, kind) and append-only; a recorded source never
/// changes again.</item>
/// <item>A bank account (FS0) changes only by its one approval; the database itself refuses an
/// approval by the proposer (<c>CK_BankAccounts_Approval</c>, Ö4).</item>
/// <item>Idempotency (ADR-011): (company, command, key hash) is the command record's key, so one key
/// is one attempt per command and company under a race; the actor is kept and must match.</item>
/// </list>
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
/// <param name="auditEvents">
/// P2-e3 (review A v2): the request's audit collector (scoped, the same one the services and the audit interceptor use), so a
/// step Finance takes on its own inside a save — the dishonoured instrument settlement — is audited with that save. Absent
/// (design time, tools), the step is still recorded as its movement.
/// </param>
public sealed partial class FinanceDbContext(DbContextOptions<FinanceDbContext> options, ICompanyContext companyContext,
    GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector? auditEvents = null)
    : DbContext(options)
{
    public const string Schema = "finance";

    /// <summary>Binary collation: an actor id compares exactly (no case folding).</summary>
    public const string IdentityCollation = "Latin1_General_100_BIN2";
    internal const string OpenItemEconomicDateCheck = "[EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01'";

    internal DbSet<ReceiptDraftRow> ReceiptDrafts => Set<ReceiptDraftRow>();

    internal DbSet<FinanceCommandRow> Commands => Set<FinanceCommandRow>();

    internal DbSet<BankAccountRow> BankAccounts => Set<BankAccountRow>();

    internal DbSet<CashAccountRow> CashAccounts => Set<CashAccountRow>();

    internal DbSet<CashAccountCommandRow> CashAccountCommands => Set<CashAccountCommandRow>();

    internal DbSet<PartyCreditLimitRow> PartyCreditLimits => Set<PartyCreditLimitRow>();

    internal DbSet<PartyCreditLimitCommandRow> PartyCreditLimitCommands => Set<PartyCreditLimitCommandRow>();

    internal DbSet<PartyCollateralRow> PartyCollaterals => Set<PartyCollateralRow>();

    internal DbSet<PartyCollateralCommandRow> PartyCollateralCommands => Set<PartyCollateralCommandRow>();

    internal DbSet<OpeningBalanceRow> OpeningBalances => Set<OpeningBalanceRow>();

    internal DbSet<OpeningBalanceCommandRow> OpeningBalanceCommands => Set<OpeningBalanceCommandRow>();

    internal DbSet<OpeningBalanceReversalRow> OpeningBalanceReversals => Set<OpeningBalanceReversalRow>();

    internal DbSet<OpeningBalanceMovementRow> OpeningBalanceMovements => Set<OpeningBalanceMovementRow>();

    internal DbSet<CreditAccountRow> CreditAccounts => Set<CreditAccountRow>();

    internal DbSet<CreditAccountInstallmentRow> CreditAccountInstallments => Set<CreditAccountInstallmentRow>();

    internal DbSet<CreditAccountCommandRow> CreditAccountCommands => Set<CreditAccountCommandRow>();

    internal DbSet<MoneyEventRow> MoneyEvents => Set<MoneyEventRow>();

    internal DbSet<FinanceOpenItemRow> OpenItems => Set<FinanceOpenItemRow>();
    internal DbSet<FinanceOpenItemSourceBatchRow> OpenItemSourceBatches => Set<FinanceOpenItemSourceBatchRow>();

    internal DbSet<FinanceInvoiceCancellationRow> InvoiceCancellations => Set<FinanceInvoiceCancellationRow>();

    internal DbSet<FinanceInvoiceCancellationItemRow> InvoiceCancellationItems => Set<FinanceInvoiceCancellationItemRow>();

    internal DbSet<FinanceCustomerReturnCreditRow> CustomerReturnCredits => Set<FinanceCustomerReturnCreditRow>();

    internal DbSet<FinanceCustomerReturnCreditItemRow> CustomerReturnCreditItems => Set<FinanceCustomerReturnCreditItemRow>();

    internal DbSet<FinanceCustomerReturnInvoiceStateRow> CustomerReturnInvoiceStates => Set<FinanceCustomerReturnInvoiceStateRow>();

    internal DbSet<FinanceOfficialInvoiceImportBatchRow> OfficialInvoiceImportBatches => Set<FinanceOfficialInvoiceImportBatchRow>();

    internal DbSet<FinanceOfficialInvoiceImportApprovalRow> OfficialInvoiceImportApprovals => Set<FinanceOfficialInvoiceImportApprovalRow>();

    internal DbSet<FinanceOfficialInvoiceImportCommandRow> OfficialInvoiceImportCommands => Set<FinanceOfficialInvoiceImportCommandRow>();

    internal DbSet<FinanceOfficialInvoiceImportWorkDeliveryRow> OfficialInvoiceImportWorkDeliveries => Set<FinanceOfficialInvoiceImportWorkDeliveryRow>();

    /// <summary>FIN-S5 / FNS-D19: append-only official number and ETTN claims of admitted v2 file documents.</summary>
    internal DbSet<FinanceOfficialInvoiceIdentityClaimRow> OfficialInvoiceIdentityClaims => Set<FinanceOfficialInvoiceIdentityClaimRow>();

    internal DbSet<FinanceSourceAllocationStateRow> SourceAllocationStates => Set<FinanceSourceAllocationStateRow>();

    internal DbSet<FinanceAllocationRow> Allocations => Set<FinanceAllocationRow>();

    /// <summary>F3a / API-20: a recorded payment's distribution to payable items, and its per-payment balance.</summary>
    internal DbSet<FinancePaymentAllocationRow> PaymentAllocations => Set<FinancePaymentAllocationRow>();

    internal DbSet<FinancePaymentAllocationStateRow> PaymentAllocationStates => Set<FinancePaymentAllocationStateRow>();

    internal DbSet<ReversalProposalRow> ReversalProposals => Set<ReversalProposalRow>();
    internal DbSet<ReceiptRejectionRow> ReceiptRejections => Set<ReceiptRejectionRow>();

    internal DbSet<ManualBankPaymentRow> ManualBankPayments => Set<ManualBankPaymentRow>();

    internal DbSet<OutgoingMoneyEventRow> OutgoingMoneyEvents => Set<OutgoingMoneyEventRow>();

    internal DbSet<PaymentReversalProposalRow> PaymentReversalProposals => Set<PaymentReversalProposalRow>();

    internal DbSet<OutgoingMoneyEventReversalRow> OutgoingMoneyEventReversals => Set<OutgoingMoneyEventReversalRow>();

    internal DbSet<CustomerInstrumentRow> CustomerInstruments => Set<CustomerInstrumentRow>();

    internal DbSet<CustomerInstrumentMovementRow> CustomerInstrumentMovements => Set<CustomerInstrumentMovementRow>();

    /// <summary>F-005 D1: the manual official sales invoice record (maker≠approver) and its command receipts.</summary>
    internal DbSet<FinanceOfficialSalesInvoiceRow> OfficialSalesInvoices => Set<FinanceOfficialSalesInvoiceRow>();

    internal DbSet<FinanceOfficialSalesInvoiceCommandRow> OfficialSalesInvoiceCommands => Set<FinanceOfficialSalesInvoiceCommandRow>();

    /// <summary>#66 6860586175 (PDF first): the record ids reserved before the PDF upload; each record consumes one.</summary>
    internal DbSet<FinanceOfficialSalesInvoiceReservationRow> OfficialSalesInvoiceReservations =>
        Set<FinanceOfficialSalesInvoiceReservationRow>();

    /// <summary>FNS-D25 (API-25): the payment not tied to a party and its command receipts.</summary>
    internal DbSet<ExpensePaymentRow> ExpensePayments => Set<ExpensePaymentRow>();

    internal DbSet<ExpensePaymentCommandRow> ExpensePaymentCommands => Set<ExpensePaymentCommandRow>();

    internal DbSet<ExpensePaymentRejectionRow> ExpensePaymentRejections => Set<ExpensePaymentRejectionRow>();

    /// <summary>
    /// FNS-D24 (API-32/34): the transfer between two treasury accounts (one record for both legs, with the rate of a
    /// currency exchange) and its command receipts. Both append-only.
    /// </summary>
    internal DbSet<CashTransferRow> CashTransfers => Set<CashTransferRow>();

    internal DbSet<CashTransferCommandRow> CashTransferCommands => Set<CashTransferCommandRow>();

    /// <summary>FNS-D208/D213: the one decision on a recorded virman (approval, or the rejection that is its reversal).</summary>
    internal DbSet<CashTransferDecisionRow> CashTransferDecisions => Set<CashTransferDecisionRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        ConfigureReceiptDrafts(modelBuilder);
        ConfigureBankAccounts(modelBuilder);
        ConfigureCommands(modelBuilder);
        ConfigureMoneyEvents(modelBuilder);
        ConfigureOpenItemSourceBatches(modelBuilder);
        ConfigureOfficialInvoiceImports(modelBuilder);
        ConfigureOfficialInvoiceIdentityClaims(modelBuilder);
        ConfigureOpenItems(modelBuilder);
        ConfigureInvoiceCancellations(modelBuilder);
        ConfigureCustomerReturnCredits(modelBuilder);
        ConfigureCustomerReturnRefusals(modelBuilder);
        ConfigureSourceAllocationStates(modelBuilder);
        ConfigureAllocations(modelBuilder);
        ConfigureReversalProposals(modelBuilder);
        ConfigureReceiptRejections(modelBuilder);
        ConfigureManualBankPayments(modelBuilder);
        ConfigureOutgoingMoneyEvents(modelBuilder);
        ConfigureCustomerInstruments(modelBuilder);
        ConfigureCustomerInstrumentMovements(modelBuilder);
        ConfigureCustomerInstrumentAllocations(modelBuilder);
        ConfigureCustomerInstrumentSettlementReviews(modelBuilder);
        ConfigureGivenInstruments(modelBuilder);
        ConfigureSupplierAdvances(modelBuilder);
        ConfigurePaymentAllocations(modelBuilder);
        ConfigurePaymentAllocationStates(modelBuilder);
        ConfigurePaymentReversalProposals(modelBuilder);
        ConfigureOutgoingMoneyEventReversals(modelBuilder);
        ConfigureCashAccounts(modelBuilder);
        ConfigurePartyCreditLimits(modelBuilder);
        ConfigurePartyWorkingTerms(modelBuilder);
        ConfigureCreditLimitOpeningBatches(modelBuilder);
        ConfigureOpenItemOpeningBatches(modelBuilder);
        ConfigureTreasuryOpeningBatches(modelBuilder);
        ConfigureInstrumentOpeningBatches(modelBuilder);
        ConfigureOpeningLateLedger(modelBuilder);
        ConfigurePartyCollaterals(modelBuilder);
        ConfigureOpeningBalances(modelBuilder);
        ConfigureOfficialSalesInvoices(modelBuilder);
        ConfigureExpensePayments(modelBuilder);
        ConfigureExpensePaymentRejections(modelBuilder);
        ConfigureExpenseClaims(modelBuilder);
        ConfigureEmployeeAdvances(modelBuilder);
        ConfigureCashTransfers(modelBuilder);
        ConfigureCashExchangeBookValues(modelBuilder);
        ConfigureRealizedExchangeDifferences(modelBuilder);
        ConfigureCreditAccounts(modelBuilder);
        ConfigureCreditMovements(modelBuilder);
        ConfigureCreditLimits(modelBuilder);
        ConfigurePartyBalanceTransfers(modelBuilder);
        ConfigurePartyOffsets(modelBuilder);
        ConfigureDbs(modelBuilder);
        ConfigureCompanyCards(modelBuilder);
        ConfigurePeriodCarry(modelBuilder);
        ConfigureBankStatements(modelBuilder);
        ConfigureDocumentNumbers(modelBuilder);
        ConfigureBankTransactionClaims(modelBuilder);
        ConfigureBankConfirmations(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// P2-e3 (review A v2 P3): the dishonoured instrument steps the save step authorised after reading the linked item's
    /// outstanding (zero → settle, above zero → back). The write guard accepts a 4/5 ↔ 10 step only when it is here.
    /// </summary>
    private readonly HashSet<(Guid InstrumentId, long Version, int To)> authorizedDishonouredSteps = [];

    /// <summary>The request's audit collector the host gave this context (null at design time and in tools).</summary>
    internal GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector? AuditEvents => auditEvents;

    internal void AuthorizeDishonouredStep(Guid instrumentId, long version, int to) =>
        authorizedDishonouredSteps.Add((instrumentId, version, to));

    internal bool IsAuthorizedDishonouredStep(Guid instrumentId, long version, int to) =>
        authorizedDishonouredSteps.Contains((instrumentId, version, to));

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        // P2-e3: Finance's writers save asynchronously; a synchronous save of a changed dishonoured instrument item still
        // records its instrument's step (no synchronization context in the host).
        FinanceDishonouredInstrumentLink.SyncAsync(this, auditEvents, CancellationToken.None).GetAwaiter().GetResult();
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        // P2-e3 (SINAN-CEVAP 7655514554 item 1): whichever writer moved a KarsiliksizEvrak item's outstanding (an allocation, a
        // release, an offset or its reversal), its linked opening instrument settles or re-opens in the same save.
        await FinanceDishonouredInstrumentLink.SyncAsync(this, auditEvents, cancellationToken);
        ApplyWriteGuards();
        // YOL-D259: a save with dated rows and no transaction of its caller runs in its own short one, so the opening cut-off
        // lock is its first step whichever command writes them (no command has to remember it).
        await using var transaction = FinanceOpeningCutoffSave.WritesDatedRows(this)
            ? await FinanceOpeningCutoffSave.BeginAsync(this, cancellationToken)
            : null;
        if (transaction is null) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        // As SaveChanges' own transaction does, the changes are accepted only once the commit succeeded: after a failed commit
        // nothing is stored and nothing is tracked as stored.
        var written = await base.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (acceptAllChangesOnSuccess) ChangeTracker.AcceptAllChanges();
        return written;
    }

    private void ConfigureReceiptDrafts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ReceiptDraftRow>();
        entity.ToTable("ReceiptDrafts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ReceiptDrafts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ReceiptDrafts_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 "
                + "AND LEN([CreatedBy]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_ReceiptDrafts_Version", "[Version] >= 1");
            // FIN-T05a: a draft carries no record trace; a recorded source carries who and when.
            table.HasCheckConstraint("CK_ReceiptDrafts_Stage", StageCheck);
            // DEC-FIN-014: a bank transfer carries no POS fact; a POS collection carries all three.
            table.HasCheckConstraint("CK_ReceiptDrafts_Pos", PosCheck);
            // FNS-D206/D207: a cash receipt has no bank reference and no POS fact; only a recorded cash receipt waits for
            // the second person, who is not its recorder.
            table.HasCheckConstraint("CK_ReceiptDrafts_TreasuryKind", ReceiptTreasuryKindCheck);
            table.HasCheckConstraint("CK_ReceiptDrafts_Approval", ReceiptApprovalCheck);
            // FNS-D263: only a supplier advance refund names an advance, and it always does.
            table.HasCheckConstraint("CK_ReceiptDrafts_Purpose", ReceiptPurposeCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        // No local digit limit: the shared ExactPositiveDecimalV1 contract sets none (Finance examples README).
        entity.Property(x => x.PurposeChosenBy).HasMaxLength(128);
        entity.Property(x => x.ConfirmedOpenAdvanceText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.BankReference).HasMaxLength(128);
        entity.Property(x => x.Description).HasMaxLength(1000);
        entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128);
        // DEC-FIN-014: exact text like the amount; no database decimal is a money scale.
        entity.Property(x => x.PosCommissionAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.PosBankNetAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.HasIndex(x => new { x.CompanyId, x.UpdatedAtUtc, x.Id });
        // FNS-D263: an advance's marked refunds are read by the advance.
        entity.HasIndex(x => new { x.CompanyId, x.RefundsAdvanceId }, "IX_ReceiptDrafts_RefundsAdvance")
            .HasFilter("[RefundsAdvanceId] IS NOT NULL");
        entity.HasOne<ManualBankPaymentRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RefundsAdvanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        // FNS-D312: a supplier return's payments are read by the return.
        entity.HasIndex(x => new { x.CompanyId, x.RefundsReturnId }, "IX_ReceiptDrafts_RefundsReturn")
            .HasFilter("[RefundsReturnId] IS NOT NULL");
        entity.HasOne<FinanceCustomerReturnCreditRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RefundsReturnId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        // FNS-D207: Onaylarim lists the recorded cash receipts that wait for the second person.
        entity.HasIndex(x => new { x.CompanyId, x.ApprovalStatus, x.RecordedAtUtc, x.Id }, "IX_ReceiptDrafts_PendingCashApproval")
            .HasFilter("[ApprovalStatus] = 1");
        // The list's stable order (FIN-T04b): newest created first; an edit never moves a draft between pages.
        entity.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureBankAccounts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<BankAccountRow>();
        entity.ToTable("BankAccounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_BankAccounts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_BankAccounts_Text", "LEN([DisplayName]) > 0 AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_BankAccounts_Version", "[Version] >= 1");
            // Ö4: proposed carries no approval; approved carries one, by someone other than the proposer.
            table.HasCheckConstraint("CK_BankAccounts_Approval",
                "([Status] = 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR "
                + "([Status] = 2 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND LEN([ApprovedBy]) > 0 "
                + "AND [ApprovedBy] <> [ProposedBy])");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();

        // K2's card. Every column is NULLABLE, including the two K2 calls mandatory: the rows that
        // existed before K2 have no value for them, and making the column required would force this
        // slice to decide what those rows mean. B3 (#66 5750700247) has now decided it — UNDECLARED,
        // refused on the money path — and the answer does NOT change these columns: it adds a
        // declaration beside them rather than reinterpreting them. The mandatory pair is still
        // enforced where a card is WRITTEN, so new cards cannot omit it.
        entity.Property(x => x.BankName).HasMaxLength(200);
        entity.Property(x => x.AccountType).HasMaxLength(64);
        entity.Property(x => x.BranchName).HasMaxLength(200);
        entity.Property(x => x.BranchCode).HasMaxLength(64);
        // ISO 13616's maximum is 34 characters; stored normalised, so the column never holds spacing.
        entity.Property(x => x.Iban).HasMaxLength(34);
        entity.Property(x => x.AccountNumber).HasMaxLength(64);

        // B3's declaration. Nullable ONLY to carry the pre-declaration rows; NULL is read as UNDECLARED
        // and never as false, so the two can be told apart and shown apart.
        entity.Property(x => x.MoneyMovementEligible);

        // D4's pending IBAN change, beside the row and never in [Iban] until approved. The check keeps
        // the four members all-null or all-set, so a half-written pending change cannot exist.
        entity.Property(x => x.PendingIban).HasMaxLength(34);
        entity.Property(x => x.PendingIbanProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.PendingIbanReason).HasMaxLength(500);
        entity.ToTable(table => table.HasCheckConstraint("CK_BankAccounts_PendingIbanChange", PendingIbanCheck));

        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.HasIndex(x => new { x.CompanyId, x.Status });

        // YOL-D118: the short code, unique per company over every account that has one (proposed or approved).
        // ASCII by its rule, stored normalised; the check keeps an empty or untrimmed value out of the column.
        entity.Property(x => x.Code).HasMaxLength(FinanceBankAccountCode.MaximumLength).IsUnicode(false);
        entity.ToTable(table => table.HasCheckConstraint("CK_BankAccounts_Code", BankAccountCodeCheck));
        entity.HasIndex(x => new { x.CompanyId, x.Code }, "UX_BankAccounts_CompanyId_Code").IsUnique()
            .HasFilter("[Code] IS NOT NULL");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>YOL-D118: a stored bank account code is absent or a non-empty, trimmed value (the migration uses the same text).</summary>
    internal const string BankAccountCodeCheck =
        "[Code] IS NULL OR (LEN([Code]) > 0 AND DATALENGTH([Code]) = LEN([Code]) AND LEFT([Code], 1) <> ' ')";

    /// <summary>
    /// D4: a pending IBAN change is all four members or none of them (the migration that introduced it
    /// uses the same text). A half-written pending change would be a value nobody proposed — the
    /// approver would see an IBAN with no proposer to be different from, and Ö4 would have nothing to
    /// compare against.
    /// </summary>
    internal const string PendingIbanCheck =
        "([PendingIban] IS NULL AND [PendingIbanProposedBy] IS NULL AND [PendingIbanProposedAtUtc] IS NULL "
        + "AND [PendingIbanReason] IS NULL) OR "
        + "([PendingIban] IS NOT NULL AND [PendingIbanProposedBy] IS NOT NULL AND LEN([PendingIbanProposedBy]) > 0 "
        + "AND [PendingIbanProposedAtUtc] IS NOT NULL AND [PendingIbanReason] IS NOT NULL AND LEN([PendingIbanReason]) > 0)";

    /// <summary>The stage rule of a receipt source (FIN-T05a); the migration that introduced it uses the same text.</summary>
    internal const string StageCheck =
        "([Stage] = 0 AND [RecordedAtUtc] IS NULL AND [RecordedBy] IS NULL) OR "
        + "([Stage] = 1 AND [RecordedAtUtc] IS NOT NULL AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0)";

    /// <summary>
    /// DEC-FIN-014: the POS facts of a receipt source and of its money event are all NULL (a bank transfer) or all set,
    /// with a known bearer (1 company, 2 customer). The migration that introduced it uses the same text.
    /// </summary>
    internal const string PosCheck =
        "([PosCommissionAmountText] IS NULL AND [PosBankNetAmountText] IS NULL AND [PosCommissionBearer] IS NULL) OR "
        + "([PosCommissionAmountText] IS NOT NULL AND LEN([PosCommissionAmountText]) > 0 "
        + "AND [PosBankNetAmountText] IS NOT NULL AND LEN([PosBankNetAmountText]) > 0 "
        + "AND [PosCommissionBearer] IN (1, 2))";

    /// <summary>FNS-D206: the stored treasury kind is Bank (0, the default of every older row) or Cash (1).</summary>
    internal const string TreasuryKindCheck = "[TreasuryKind] IN (0, 1)";

    /// <summary>FNS-D206: a cash receipt source carries no bank reference and no POS fact.</summary>
    internal const string ReceiptTreasuryKindCheck =
        "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [BankReference] IS NULL AND [PosCommissionAmountText] IS NULL "
        + "AND [PosBankNetAmountText] IS NULL AND [PosCommissionBearer] IS NULL)";

    /// <summary>
    /// FNS-D207: no approval state (a bank receipt, a draft, a generated reversal source), or a recorded cash receipt that is
    /// pending, approved by someone other than its recorder, or rejected (the rejecter, the reason and the reversal are on its
    /// ReceiptRejections row; the database does not tie Rejected to that row, the service writes both in one save).
    /// </summary>
    internal const string ReceiptApprovalCheck =
        "([ApprovalStatus] IS NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR "
        + "([TreasuryKind] = 1 AND [Stage] = 1 AND [ApprovalStatus] IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR "
        + "([TreasuryKind] = 1 AND [Stage] = 1 AND [ApprovalStatus] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 "
        + "AND [ApprovedAtUtc] IS NOT NULL AND [RecordedBy] IS NOT NULL "
        + "AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)";

    /// <summary>
    /// FNS-D263: no purpose and no advance; a customer receipt without an advance; or a supplier advance refund that names one
    /// and is no POS collection. FNS-D312: a supplier return refund names its return, and nothing else does. Written without an UNKNOWN result, which a check constraint would let through.
    /// </summary>
    internal const string ReceiptPurposeCheck =
        "([Purpose] IS NULL AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NULL AND [PurposeChosenBy] IS NULL AND [ConfirmedOpenAdvanceText] IS NULL) OR "
        + "([Purpose] IS NOT NULL AND [Purpose] = 1 AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NULL "
        + "AND [PurposeChosenBy] IS NOT NULL) OR "
        + "([Purpose] IS NOT NULL AND [Purpose] = 2 AND [RefundsAdvanceId] IS NOT NULL AND [RefundsReturnId] IS NULL "
        + "AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL) OR "
        + "([Purpose] IS NOT NULL AND [Purpose] = 3 AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NOT NULL "
        + "AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL)";

    /// <summary>FNS-D206: a cash money event carries no POS fact and is a receipt or its reversal, never an instrument collection.</summary>
    internal const string MoneyEventTreasuryKindCheck =
        "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [PosCommissionAmountText] IS NULL AND [PosBankNetAmountText] IS NULL "
        + "AND [PosCommissionBearer] IS NULL AND [Kind] IN (1, 2))";

    /// <summary>FNS-D206: a cash payment (tediye) carries no bank reference.</summary>
    internal const string ManualBankPaymentTreasuryKindCheck =
        "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [BankReference] IS NULL)";

    /// <summary>
    /// FIN-T05a: one money event per (company, source, kind). Its source is the company's receipt source, and every
    /// fact is non-empty; the row is append-only (the write guard).
    /// </summary>
    private void ConfigureMoneyEvents(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<MoneyEventRow>();
        entity.ToTable("MoneyEvents", Schema, table =>
        {
            table.HasCheckConstraint("CK_MoneyEvents_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            // DEC-FIN-016: 3 is a customer instrument's collection (a kind of its own; FIN-T06 does not reverse it).
            table.HasCheckConstraint("CK_MoneyEvents_Kind", MoneyEventKindCheck);
            table.HasCheckConstraint("CK_MoneyEvents_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 "
                + "AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_MoneyEvents_Pos", PosCheck);
            table.HasCheckConstraint("CK_MoneyEvents_TreasuryKind", MoneyEventTreasuryKindCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.PosCommissionAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.PosBankNetAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        // Exactly once: a second event of the same kind for the same source cannot be stored, whoever races.
        entity.HasIndex(x => new { x.CompanyId, x.SourceId, x.Kind }).IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureReversalProposals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ReversalProposalRow>();
        entity.ToTable("ReversalProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_ReversalProposals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[OriginalSourceId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ReversalProposals_Text",
                "LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_ReversalProposals_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_ReversalProposals_Decision", ReversalProposalDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.DecisionReason).HasMaxLength(1000);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasIndex(x => new { x.CompanyId, x.OriginalSourceId }, "UX_ReversalProposals_PendingOriginal")
            .HasFilter("[Status] = 0").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.OriginalSourceId }, "UX_ReversalProposals_ApprovedOriginal")
            .HasFilter("[Status] = 1").IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalSourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalSourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>E-35 / FNS-D211: one rejection per receipt, one reversal per rejection, rejecter never the recorder.</summary>
    internal const string ReceiptRejectionCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OriginalSourceId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ReversalSourceId] <> '00000000-0000-0000-0000-000000000000' AND [ReversalSourceId] <> [OriginalSourceId] "
        + "AND LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([RejectedBy]) > 0 AND LEN([CorrelationId]) > 0 "
        + "AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2";

    private void ConfigureReceiptRejections(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ReceiptRejectionRow>();
        entity.ToTable("ReceiptRejections", Schema, table =>
            table.HasCheckConstraint("CK_ReceiptRejections_Shape", ReceiptRejectionCheck));
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.RejectedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.OriginalSourceId }, "UX_ReceiptRejections_Original").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.ReversalSourceId }, "UX_ReceiptRejections_Reversal").IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalSourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalSourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOpenItemSourceBatches(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinanceOpenItemSourceBatchRow>();
        entity.ToTable("OpenItemSourceBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpenItemSourceBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpenItemSourceBatches_Text",
                "LEN([SourceKind]) > 0 AND LEN([SourceVersion]) > 0 AND LEN([SourceChecksum]) = 64 AND "
                + "LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND "
                + "LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceChecksum).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ResultJson).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.SourceDocumentNo).HasMaxLength(SourceDocumentNoMaximumLength);
        entity.HasIndex(x => new { x.CompanyId, x.IdempotencyKeyHash }).IsUnique();
        // YOL-D259: the opening batch looks admitted invoices up by their document number; not unique.
        entity.HasIndex(x => new { x.CompanyId, x.SourceDocumentNo })
            .HasDatabaseName("IX_OpenItemSourceBatches_SourceDocumentNo").HasFilter("[SourceDocumentNo] IS NOT NULL");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// FIN-S5 / FNS-D19: an identity claim names one official number (D1 length, binary collation) or one canonical
    /// lowercase ETTN; each identity's generations start at 1 and are unique, so a concurrent second acceptance fails
    /// on the unique index instead of opening a second receivable.
    /// </summary>
    internal const string OfficialInvoiceIdentityClaimValueCheck =
        "([IdentityKind] = 'official-no' AND LEN([IdentityValue]) > 0 "
        + "AND DATALENGTH([IdentityValue]) = DATALENGTH(LTRIM(RTRIM([IdentityValue])))) OR "
        + "([IdentityKind] = 'ettn' AND LEN([IdentityValue]) = 36 AND DATALENGTH([IdentityValue]) = 72 "
        + "AND [IdentityValue] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f-]%')";

    private void ConfigureOfficialInvoiceIdentityClaims(ModelBuilder modelBuilder)
    {
        var claim = modelBuilder.Entity<FinanceOfficialInvoiceIdentityClaimRow>();
        claim.ToTable("OfficialInvoiceIdentityClaims", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialInvoiceIdentityClaims_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[HolderBatchId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[HolderSourceDocumentId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialInvoiceIdentityClaims_Value", OfficialInvoiceIdentityClaimValueCheck);
            table.HasCheckConstraint("CK_OfficialInvoiceIdentityClaims_Content",
                "[Generation] >= 1 AND LEN([ClaimedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        claim.HasKey(x => x.Id);
        claim.Property(x => x.Id).ValueGeneratedNever();
        claim.Property(x => x.IdentityKind).HasMaxLength(32).IsUnicode(false).IsRequired();
        claim.Property(x => x.IdentityValue).HasMaxLength(OfficialSalesInvoiceMaximumOfficialNoLength)
            .UseCollation(IdentityCollation).IsRequired();
        claim.Property(x => x.ClaimedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        claim.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        claim.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        claim.HasIndex(x => new { x.CompanyId, x.IdentityKind, x.IdentityValue, x.Generation }).IsUnique()
            .HasDatabaseName("UX_OfficialInvoiceIdentityClaims_Generation");
        claim.HasIndex(x => new { x.CompanyId, x.HolderBatchId, x.HolderSourceDocumentId })
            .HasDatabaseName("IX_OfficialInvoiceIdentityClaims_Holder");
        claim.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        // Both CSV and native Sales admissions own this Finance receipt. No synthetic upload parent is created.
        claim.HasOne<FinanceOpenItemSourceBatchRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.HolderBatchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        claim.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOfficialInvoiceImports(ModelBuilder modelBuilder)
    {
        var batch = modelBuilder.Entity<FinanceOfficialInvoiceImportBatchRow>();
        batch.ToTable("OfficialInvoiceImportBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialInvoiceImportBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialInvoiceImportBatches_Content",
                "LEN([BatchVersion]) > 0 AND LEN([BatchChecksum]) = 64 AND LEN([TemplateVersion]) > 0 AND DATALENGTH([FileBytes]) > 0 AND ISJSON([SourceRowsJson]) = 1 AND [RowCount] > 0 AND LEN([UploadedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        batch.HasKey(x => x.Id);
        batch.HasAlternateKey(x => new { x.CompanyId, x.Id });
        batch.Property(x => x.Id).ValueGeneratedNever();
        batch.Property(x => x.BatchVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        batch.Property(x => x.BatchChecksum).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        batch.Property(x => x.TemplateVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        batch.Property(x => x.FileBytes).IsRequired();
        batch.Property(x => x.SourceRowsJson).IsRequired();
        batch.Property(x => x.UploadedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        batch.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        batch.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        batch.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var approval = modelBuilder.Entity<FinanceOfficialInvoiceImportApprovalRow>();
        approval.ToTable("OfficialInvoiceImportApprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialInvoiceImportApprovals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialInvoiceImportApprovals_MakerChecker",
                "LEN([UploadedBy]) > 0 AND LEN([ApprovedBy]) > 0 AND [UploadedBy] <> [ApprovedBy] AND LEN([CorrelationId]) > 0");
        });
        approval.HasKey(x => x.Id);
        approval.Property(x => x.Id).ValueGeneratedNever();
        approval.Property(x => x.UploadedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        approval.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        approval.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        approval.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        approval.HasIndex(x => new { x.CompanyId, x.BatchId }).IsUnique();
        approval.HasOne<FinanceOfficialInvoiceImportBatchRow>().WithOne()
            .HasForeignKey<FinanceOfficialInvoiceImportApprovalRow>(x => new { x.CompanyId, x.BatchId })
            .HasPrincipalKey<FinanceOfficialInvoiceImportBatchRow>(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<FinanceOfficialInvoiceImportCommandRow>();
        command.ToTable("OfficialInvoiceImportCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialInvoiceImportCommands_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialInvoiceImportCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_OfficialInvoiceImportCommands_ProducerSchema",
                "[ProducerSchemaVersion] IS NULL OR [ProducerSchemaVersion] = 1");
        });
        command.HasKey(x => x.Id);
        command.HasAlternateKey(x => new { x.CompanyId, x.Id });
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var delivery = modelBuilder.Entity<FinanceOfficialInvoiceImportWorkDeliveryRow>();
        delivery.ToTable("OfficialInvoiceImportWorkDeliveries", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialInvoiceImportWorkDeliveries_Identity",
                "[DeliveryId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [CommandReceiptId] = [DeliveryId] AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND [EvidenceId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialInvoiceImportWorkDeliveries_State",
                "[PayloadSchemaVersion] = 1 AND (([ObservationOrdinal] = 1 AND [DesiredState] = 1 AND [EvidenceId] = [BatchId]) OR ([ObservationOrdinal] = 2 AND [DesiredState] = 2))");
            table.HasCheckConstraint("CK_OfficialInvoiceImportWorkDeliveries_Content",
                "[SourceKey] = 'finance.official-invoice-import.v1' AND [ScopeKey] = 'batch:' + LOWER(CONVERT(char(36), [BatchId])) AND DATALENGTH([PayloadUtf8]) > 0 AND DATALENGTH([PayloadSha256]) = 64 AND [PayloadSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%' AND LEN([CorrelationId]) > 0");
        });
        delivery.HasKey(x => x.DeliveryId);
        delivery.Property(x => x.DeliveryId).ValueGeneratedNever();
        delivery.Property(x => x.SourceKey).HasMaxLength(128).IsUnicode(false).IsRequired();
        delivery.Property(x => x.ScopeKey).HasMaxLength(128).IsUnicode(false).IsRequired();
        delivery.Property(x => x.PayloadUtf8).IsRequired();
        delivery.Property(x => x.PayloadSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        delivery.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        delivery.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        delivery.HasIndex(x => new { x.CompanyId, x.BatchId, x.ObservationOrdinal }).IsUnique();
        delivery.HasIndex(x => new { x.CompanyId, x.CommandReceiptId }).IsUnique();
        delivery.HasOne<FinanceOfficialInvoiceImportBatchRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        delivery.HasOne<FinanceOfficialInvoiceImportCommandRow>().WithOne()
            .HasForeignKey<FinanceOfficialInvoiceImportWorkDeliveryRow>(x => new { x.CompanyId, x.CommandReceiptId })
            .HasPrincipalKey<FinanceOfficialInvoiceImportCommandRow>(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        delivery.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOpenItems(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinanceOpenItemRow>();
        entity.ToTable("OpenItems", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpenItems_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[SourceId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[SourceLineId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[SourceBatchId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[PartyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpenItems_Text",
                "LEN([SourceKind]) > 0 AND LEN([SourceVersion]) > 0 AND "
                + "LEN([SourceBatchVersion]) > 0 AND LEN([SourceBatchChecksum]) = 64 AND "
                + "LEN([OriginalAmountText]) > 0 AND LEN([OutstandingAmountText]) > 0 AND "
                + "LEN([CreatedBy]) > 0 AND LEN([UpdatedBy]) > 0");
            // F2b: 3 = cancelled by its invoice's cancellation (SAT-D96), outstanding zero, reversed by its own fact.
            table.HasCheckConstraint("CK_OpenItems_Status", "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_OpenItems_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_OpenItems_EconomicDate", OpenItemEconomicDateCheck);
            table.HasCheckConstraint("CK_OpenItems_LedgerDay", OpenItemLedgerDayCheck);
            // MOD-15: a receivable (1) or a payable (2); a known official kind can carry only its own direction.
            table.HasCheckConstraint("CK_OpenItems_Direction",
                "[Direction] IN (1, 2) AND "
                + "([SourceKind] <> '" + FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                + "' OR [Direction] = 1) AND "
                + "([SourceKind] <> '" + FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                + "' OR [Direction] = 2) AND "
                // P2-e (YOL-D52, YOL-D81): each opening kind carries its own fixed direction.
                + "([SourceKind] NOT IN ('" + FinanceOpenItemSourceKinds.OpeningReceivableInvoice + "', '"
                + FinanceOpenItemSourceKinds.OpeningSupplierAdvance + "', '" + FinanceOpenItemSourceKinds.OpeningSupplierOverpayment
                // P2-f2: the receivable an opening instrument re-opens on its dishonour or return.
                + "', '" + FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable
                // P2-e3 (YOL-D115): the receivable of an instrument dishonoured / protested before the opening.
                + "', '" + FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable
                + "') OR [Direction] = 1) AND "
                + "([SourceKind] NOT IN ('" + FinanceOpenItemSourceKinds.OpeningPayableInvoice + "', '"
                + FinanceOpenItemSourceKinds.OpeningCustomerAdvance + "', '" + FinanceOpenItemSourceKinds.OpeningCustomerOverpayment
                + "') OR [Direction] = 2)");
            // F2a: a foreign-currency invoice row carries both its rate and its TL equivalent; a TL row carries neither.
            // IS NOT NULL is explicit: a CHECK passes on UNKNOWN, so LEN(NULL) > 0 alone would admit a half-filled row.
            table.HasCheckConstraint("CK_OpenItems_Exchange",
                "([ExchangeRateText] IS NULL AND [FunctionalAmountText] IS NULL) OR "
                + "([ExchangeRateText] IS NOT NULL AND [FunctionalAmountText] IS NOT NULL "
                + "AND LEN([ExchangeRateText]) > 0 AND LEN([FunctionalAmountText]) > 0)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Direction).IsRequired();
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceBatchVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceBatchChecksum).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        entity.Property(x => x.OriginalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.OutstandingAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ExchangeRateText).HasMaxLength(FinanceOpenItemExchange.RateMaximumLength).IsUnicode(false);
        entity.Property(x => x.FunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.EconomicDate).HasColumnType("date");
        entity.Property(x => x.LedgerOn).HasColumnType("date");
        entity.Property(x => x.OpeningCutoffOn).HasColumnType("date");
        entity.Property(x => x.DueOn).HasColumnType("date");
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId, x.SourceLineId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.CurrencyId, x.Status, x.DueOn });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceOpenItemSourceBatchRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceBatchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureInvoiceCancellations(ModelBuilder modelBuilder)
    {
        var header = modelBuilder.Entity<FinanceInvoiceCancellationRow>();
        header.ToTable("InvoiceCancellations", Schema, table =>
        {
            table.HasCheckConstraint("CK_InvoiceCancellations_EconomicDate", "[EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01'");
            table.HasCheckConstraint("CK_InvoiceCancellations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[InvoiceId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_InvoiceCancellations_Text",
                "LEN([SourceKind]) > 0 AND LEN([InvoiceVersion]) > 0 AND LEN([Reason]) > 0 AND "
                + "LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND "
                + "LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
        });
        header.HasKey(x => x.Id);
        header.HasAlternateKey(x => new { x.CompanyId, x.Id });
        header.Property(x => x.Id).ValueGeneratedNever();
        header.Property(x => x.SourceKind).HasMaxLength(128).IsUnicode(false).IsRequired();
        header.Property(x => x.InvoiceVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        header.Property(x => x.EconomicDate).HasColumnType("date");
        header.Property(x => x.Reason).HasMaxLength(FinanceInvoiceCancellationRules.ReasonMaximumLength).IsRequired();
        header.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        header.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        header.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        header.Property(x => x.ResultJson).IsRequired();
        header.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        header.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        header.HasIndex(x => new { x.CompanyId, x.IdempotencyKeyHash }).IsUnique();
        header.HasIndex(x => new { x.CompanyId, x.SourceKind, x.InvoiceId }).IsUnique();
        header.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        header.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var item = modelBuilder.Entity<FinanceInvoiceCancellationItemRow>();
        item.ToTable("InvoiceCancellationItems", Schema, table =>
            table.HasCheckConstraint("CK_InvoiceCancellationItems_Amount", "LEN([ReversedAmountText]) > 0"));
        item.HasKey(x => new { x.CompanyId, x.OpenItemId });
        item.HasAlternateKey(x => new { x.CompanyId, x.OpenItemId, x.CancellationId });
        item.Property(x => x.ReversedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        item.HasIndex(x => new { x.CompanyId, x.CancellationId });
        item.HasOne<FinanceInvoiceCancellationRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CancellationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        item.HasOne<FinanceOpenItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// F-019 / API-11 v2 (SAT-D291, SAT-D294): the reversing credit of an accepted customer return invoice and the original
    /// open items it reduced. Append-only; one credit per return document; the advance is the credit's unapplied part.
    /// </summary>
    private void ConfigureCustomerReturnCredits(ModelBuilder modelBuilder)
    {
        var header = modelBuilder.Entity<FinanceCustomerReturnCreditRow>();
        header.ToTable("CustomerReturnCredits", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnCredits_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[DocumentId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[OriginalInvoiceId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[PartyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerReturnCredits_Text",
                "LEN([SourceKind]) > 0 AND LEN([DocumentVersion]) > 0 AND LEN([OriginalInvoiceVersion]) > 0 AND "
                + "LEN([AmountText]) > 0 AND LEN([AppliedAmountText]) > 0 AND LEN([AdvanceAmountText]) > 0 AND "
                + "LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND "
                + "LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
            // IS NOT NULL is explicit: a CHECK passes on UNKNOWN (the F2a exchange rule).
            table.HasCheckConstraint("CK_CustomerReturnCredits_Functional",
                "[FunctionalAmountText] IS NULL OR LEN([FunctionalAmountText]) > 0");
        });
        header.HasKey(x => x.Id);
        header.HasAlternateKey(x => new { x.CompanyId, x.Id });
        header.Property(x => x.Id).ValueGeneratedNever();
        header.Property(x => x.SourceKind).HasMaxLength(128).IsUnicode(false).IsRequired();
        header.Property(x => x.DocumentVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        header.Property(x => x.OriginalInvoiceVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        header.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        header.Property(x => x.AppliedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        header.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        header.Property(x => x.FunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        header.Property(x => x.BusinessDate).HasColumnType("date");
        header.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        header.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        header.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        header.Property(x => x.ResultJson).IsRequired();
        header.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        header.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        header.HasIndex(x => new { x.CompanyId, x.IdempotencyKeyHash }).IsUnique();
        header.HasIndex(x => new { x.CompanyId, x.SourceKind, x.DocumentId }).IsUnique();
        header.HasIndex(x => new { x.CompanyId, x.OriginalInvoiceId });
        header.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        header.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var item = modelBuilder.Entity<FinanceCustomerReturnCreditItemRow>();
        item.ToTable("CustomerReturnCreditItems", Schema, table =>
            table.HasCheckConstraint("CK_CustomerReturnCreditItems_Amount", "LEN([ReducedAmountText]) > 0"));
        item.HasKey(x => new { x.CompanyId, x.CreditId, x.OpenItemId });
        item.Property(x => x.ReducedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        item.HasIndex(x => new { x.CompanyId, x.OpenItemId });
        item.HasOne<FinanceCustomerReturnCreditRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreditId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        item.HasOne<FinanceOpenItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var state = modelBuilder.Entity<FinanceCustomerReturnInvoiceStateRow>();
        state.ToTable("CustomerReturnInvoiceStates", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnInvoiceStates_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[OriginalInvoiceId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerReturnInvoiceStates_Text",
                "LEN([ReturnedAmountText]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_CustomerReturnInvoiceStates_Version", "[Version] >= 1");
        });
        state.HasKey(x => new { x.CompanyId, x.OriginalInvoiceId });
        state.Property(x => x.ReturnedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        state.Property(x => x.Version).IsConcurrencyToken();
        state.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        state.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        state.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureAllocations(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinanceAllocationRow>();
        entity.ToTable("Allocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_Allocations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[SourceId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Allocations_Text",
                "LEN([AmountText]) > 0 AND LEN([Reason]) > 0 AND LEN([CreatedBy]) > 0");
            table.HasCheckConstraint("CK_Allocations_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_Allocations_Status", AllocationStatusCheck);
            table.HasCheckConstraint("CK_Allocations_EconomicDates", AllocationEconomicDatesCheck);
            table.HasCheckConstraint("CK_Allocations_CrossCurrency", AllocationCrossCurrencyCheck);
        });
        ConfigureCrossCurrencyAllocation(entity);
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.EconomicDate).HasColumnType("date");
        entity.Property(x => x.ReleaseEconomicDate).HasColumnType("date");
        entity.HasOne<FinanceInvoiceCancellationItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId, x.ReleaseCancellationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OpenItemId, x.CancellationId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ReleasedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ReleaseReason).HasMaxLength(1000);
        entity.HasIndex(x => new { x.CompanyId, x.SourceId, x.Status });
        entity.HasIndex(x => new { x.CompanyId, x.OpenItemId, x.Status });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceOpenItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureSourceAllocationStates(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinanceSourceAllocationStateRow>();
        entity.ToTable("SourceAllocationStates", Schema, table =>
        {
            table.HasCheckConstraint("CK_SourceAllocationStates_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[SourceId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_SourceAllocationStates_Text",
                "LEN([OriginalAmountText]) > 0 AND LEN([UnallocatedAmountText]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_SourceAllocationStates_Version", "[Version] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.SourceId });
        entity.Property(x => x.OriginalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.UnallocatedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// F3a / API-20 (DEC-FIN-006): a recorded manual bank payment applied to an open payable item. Its own table, so the
    /// receipt allocation's keys and foreign keys keep their meaning; the status rule is the receipt allocation's.
    /// </summary>
    private void ConfigurePaymentAllocations(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinancePaymentAllocationRow>();
        entity.ToTable("PaymentAllocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_PaymentAllocations_Identity", PaymentAllocationIdentityCheck);
            table.HasCheckConstraint("CK_PaymentAllocations_Text",
                "LEN([AmountText]) > 0 AND LEN([Reason]) > 0 AND LEN([CreatedBy]) > 0");
            table.HasCheckConstraint("CK_PaymentAllocations_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_PaymentAllocations_Status", AllocationStatusCheck);
            table.HasCheckConstraint("CK_PaymentAllocations_EconomicDates", AllocationEconomicDatesCheck);
            table.HasCheckConstraint("CK_PaymentAllocations_CrossCurrency", AllocationCrossCurrencyCheck);
        });
        ConfigureCrossCurrencyAllocation(entity);
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.EconomicDate).HasColumnType("date");
        entity.Property(x => x.ReleaseEconomicDate).HasColumnType("date");
        entity.HasOne<FinanceInvoiceCancellationItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId, x.ReleaseCancellationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OpenItemId, x.CancellationId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ReleasedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ReleaseReason).HasMaxLength(1000);
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId, x.Status });
        entity.HasIndex(x => new { x.CompanyId, x.OpenItemId, x.Status });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceOpenItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePaymentAllocationStates(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinancePaymentAllocationStateRow>();
        entity.ToTable("PaymentAllocationStates", Schema, table =>
        {
            table.HasCheckConstraint("CK_PaymentAllocationStates_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[PaymentId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PaymentAllocationStates_Text",
                "LEN([OriginalAmountText]) > 0 AND LEN([UnallocatedAmountText]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_PaymentAllocationStates_Version", "[Version] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.PaymentId });
        entity.Property(x => x.OriginalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.UnallocatedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Maximum official invoice number length; mirrors Sales' SalesInvoice.MaximumOfficialNoLength.</summary>
    internal const int OfficialSalesInvoiceMaximumOfficialNoLength = 64;
    /// <summary>YOL-D259: an admitted invoice's document number on its receipt (normalised, not unique).</summary>
    internal const int SourceDocumentNoMaximumLength = 64;

    /// <summary>Canonical lowercase "D" GUID text of an ETTN; mirrors Sales' SalesInvoice.EttnLength.</summary>
    internal const int OfficialSalesInvoiceEttnLength = 36;

    /// <summary>
    /// FNS-D39 technical bound of the rejection reason; the same 1000-character bound as Finance's other decision
    /// reasons. It is not a business policy (OPEN: Sinan may set another length).
    /// </summary>
    internal const int OfficialSalesInvoiceMaximumRejectionReasonLength = 1000;

    /// <summary>
    /// FNS-D20 + maker≠approver + FNS-D39: a pending row carries no decision and is at version 1; an approved row
    /// names a DIFFERENT actor than the recorder; a rejected row names a DIFFERENT actor than the recorder and a
    /// non-empty reason; a withdrawn row names the recorder itself. Actors are compared byte-exact whatever the column
    /// collation is. Each decided state carries only its own decision columns.
    /// </summary>
    internal const string OfficialSalesInvoiceApprovalCheck =
        "([Status] = 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [Version] = 1 "
        + "AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL "
        + "AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL) OR "
        + "([Status] = 2 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND LEN([ApprovedBy]) > 0 "
        + "AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL "
        + "AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL) OR "
        + "([Status] = 3 AND [RejectedBy] IS NOT NULL AND [RejectedAtUtc] IS NOT NULL AND LEN([RejectedBy]) > 0 "
        + "AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 "
        + "AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL) OR "
        + "([Status] = 4 AND [WithdrawnBy] IS NOT NULL AND [WithdrawnAtUtc] IS NOT NULL "
        + "AND [WithdrawnBy] COLLATE Latin1_General_100_BIN2 = [RecordedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL)";

    /// <summary>
    /// FNS-D39 (author reading, reviewed with the migration): the official number, ETTN and PDF content are unique
    /// only among live records (pending or approved), so a rejected or withdrawn record frees them.
    /// </summary>
    internal const string OfficialSalesInvoiceLiveFilter = "[Status] IN (1, 2)";

    private void ConfigureOfficialSalesInvoices(ModelBuilder modelBuilder)
    {
        var reservation = modelBuilder.Entity<FinanceOfficialSalesInvoiceReservationRow>();
        reservation.ToTable("OfficialSalesInvoiceReservations", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialSalesInvoiceReservations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialSalesInvoiceReservations_Text",
                "LEN([ReservedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        reservation.HasKey(x => x.Id);
        reservation.HasAlternateKey(x => new { x.CompanyId, x.Id });
        reservation.Property(x => x.Id).ValueGeneratedNever();
        reservation.Property(x => x.ReservedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        reservation.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        reservation.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        reservation.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        reservation.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var invoice = modelBuilder.Entity<FinanceOfficialSalesInvoiceRow>();
        invoice.ToTable("OfficialSalesInvoices", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialSalesInvoices_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CustomerPartyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[PdfDocumentId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialSalesInvoices_Text",
                "LEN([OfficialNo]) > 0 AND DATALENGTH([Ettn]) = 36 "
                + "AND [Ettn] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f-]%' "
                + "AND LEN([PayableAmountText]) > 0 AND LEN([PayableFunctionalAmountText]) > 0 "
                + "AND LEN([TaxBaseFunctionalAmountText]) > 0 "
                + "AND LEN([VatFunctionalAmountText]) > 0 AND LEN([WithholdingFunctionalAmountText]) > 0 "
                + "AND [PdfDocumentVersionNo] >= 1 AND DATALENGTH([PdfSha256]) = 64 "
                + "AND [PdfSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%' "
                + "AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_OfficialSalesInvoices_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_OfficialSalesInvoices_InvoiceDate", "[InvoiceDate] IS NULL OR [InvoiceDate] > '00010101'");
            table.HasCheckConstraint("CK_OfficialSalesInvoices_Approval", OfficialSalesInvoiceApprovalCheck);
        });
        invoice.HasKey(x => x.Id);
        invoice.HasAlternateKey(x => new { x.CompanyId, x.Id });
        invoice.Property(x => x.Id).ValueGeneratedNever();
        invoice.Property(x => x.InvoiceDate).HasColumnType("date");
        invoice.Property(x => x.OfficialNo).HasMaxLength(OfficialSalesInvoiceMaximumOfficialNoLength)
            .UseCollation(IdentityCollation).IsRequired();
        invoice.Property(x => x.Ettn).HasMaxLength(OfficialSalesInvoiceEttnLength).IsUnicode(false).IsFixedLength()
            .UseCollation(IdentityCollation).IsRequired();
        invoice.Property(x => x.PayableAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        invoice.Property(x => x.PayableFunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        invoice.Property(x => x.TaxBaseFunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        invoice.Property(x => x.VatFunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        invoice.Property(x => x.WithholdingFunctionalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        invoice.Property(x => x.PdfSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength()
            .UseCollation(IdentityCollation).IsRequired();
        invoice.Property(x => x.Version).IsConcurrencyToken();
        invoice.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        invoice.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        invoice.Property(x => x.RejectedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        invoice.Property(x => x.RejectionReason).HasMaxLength(OfficialSalesInvoiceMaximumRejectionReasonLength);
        invoice.Property(x => x.WithdrawnBy).HasMaxLength(128).UseCollation(IdentityCollation);
        invoice.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        invoice.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        // FNS-D39: unique among live records only; a rejected or withdrawn record frees its number, ETTN and PDF.
        invoice.HasIndex(x => new { x.CompanyId, x.OfficialNo }).IsUnique()
            .HasFilter(OfficialSalesInvoiceLiveFilter)
            .HasDatabaseName("UX_OfficialSalesInvoices_OfficialNo");
        invoice.HasIndex(x => new { x.CompanyId, x.Ettn }).IsUnique()
            .HasFilter(OfficialSalesInvoiceLiveFilter)
            .HasDatabaseName("UX_OfficialSalesInvoices_Ettn");
        // #66 6860586175: one PDF content (vault SHA-256) belongs to at most one live record per company.
        invoice.HasIndex(x => new { x.CompanyId, x.PdfSha256 }).IsUnique()
            .HasFilter(OfficialSalesInvoiceLiveFilter)
            .HasDatabaseName("UX_OfficialSalesInvoices_PdfSha256");
        invoice.HasIndex(x => new { x.CompanyId, x.Status, x.RecordedAtUtc, x.Id })
            .HasDatabaseName("IX_OfficialSalesInvoices_List");
        invoice.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        // Every record consumes a reservation of its own company, once (the record id is the reservation id).
        invoice.HasOne<FinanceOfficialSalesInvoiceReservationRow>().WithOne()
            .HasForeignKey<FinanceOfficialSalesInvoiceRow>(x => new { x.CompanyId, x.Id })
            .HasPrincipalKey<FinanceOfficialSalesInvoiceReservationRow>(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        invoice.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<FinanceOfficialSalesInvoiceCommandRow>();
        command.ToTable("OfficialSalesInvoiceCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_OfficialSalesInvoiceCommands_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[InvoiceId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OfficialSalesInvoiceCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 "
                + "AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
        });
        command.HasKey(x => x.Id);
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    internal const string PaymentAllocationIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
        + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
        + "[PaymentId] <> '00000000-0000-0000-0000-000000000000' AND "
        + "[OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND "
        + "[CurrencyId] <> '00000000-0000-0000-0000-000000000000'";

    internal const string AllocationStatusCheck =
        "([Status] = 1 AND [ReleasedBy] IS NULL AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL) OR "
        + "([Status] = 2 AND [ReleasedBy] IS NOT NULL AND LEN([ReleasedBy]) > 0 "
        + "AND [ReleasedAtUtc] IS NOT NULL AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0)";

    internal const string ReversalProposalDecisionCheck =
        "([Status] = 0 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReversalSourceId] IS NULL) OR "
        + "([Status] = 1 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecisionReason] IS NULL AND [ReversalSourceId] IS NOT NULL AND [ReversalSourceId] <> [OriginalSourceId] "
        + "AND [ProposedBy] <> [DecidedBy]) OR "
        + "([Status] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0 AND [ReversalSourceId] IS NULL "
        + "AND [ProposedBy] <> [DecidedBy])";

    internal const string PaymentReversalProposalDecisionCheck =
        "([Status] = 0 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReversalEventId] IS NULL) OR "
        + "([Status] = 1 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecisionReason] IS NULL AND [ReversalEventId] IS NOT NULL AND [ProposedBy] <> [DecidedBy]) OR "
        + "([Status] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0 AND [ReversalEventId] IS NULL "
        + "AND [ProposedBy] <> [DecidedBy])";

    /// <summary>
    /// The status check as <c>AddManualBankPayments</c> created it. That migration reads THIS constant, so its text never
    /// changes (a widened text here would be applied before the closure columns exist). The model uses
    /// <see cref="ManualBankPaymentStatusWithClosureCheck"/>.
    /// </summary>
    internal const string ManualBankPaymentStatusCheck =
        "([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL "
        + "AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR "
        + "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL "
        + "AND [BankResultConfirmed] = 0) OR "
        + "([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 "
        + "AND [RecordedAtUtc] IS NOT NULL AND [BankResultConfirmed] = 1)";

    /// <summary>The status check from <c>AddManualBankPaymentClosure</c> on (the model's): the original states plus 3 and 4.</summary>
    internal const string ManualBankPaymentStatusWithClosureCheck = ManualBankPaymentStatusCheck + " OR "
        // Refund cancel/reject slice: Cancelled (3) by the preparer from Draft (no approval facts, reason optional) or Approved
        // (approval facts kept, reason required); Rejected (4) from Draft by another person with a reason. Never recorded.
        + "([Status] = 3 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL "
        + "AND [ClosedBy] COLLATE Latin1_General_100_BIN2 = [PreparedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0 "
        + "AND (([ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND ([ClosedReason] IS NULL OR LEN([ClosedReason]) > 0)) "
        + "OR ([ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] "
        + "AND [ClosedReason] IS NOT NULL AND LEN([ClosedReason]) > 0))) OR "
        + "([Status] = 4 AND [ClosedBy] IS NOT NULL AND LEN([ClosedBy]) > 0 AND [ClosedAtUtc] IS NOT NULL "
        + "AND [ClosedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [ClosedReason] IS NOT NULL AND LEN([ClosedReason]) > 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0)";

    /// <summary>Refund cancel/reject slice: the closure facts exist only on a Cancelled (3) or Rejected (4) row.</summary>
    internal const string ManualBankPaymentClosureCheck =
        "([Status] IN (3, 4)) OR ([ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosedReason] IS NULL)";

    /// <summary>
    /// The approve-then-record states (unchanged) for a payment whose <c>RecordApproval</c> is null, and FNS-D208's
    /// record-first states otherwise: a draft that moved no money; a recorded payment pending or rejected (no approver); an
    /// approved one whose after-record approver is neither its preparer nor its recorder (BIN2 identity columns).
    /// </summary>
    internal const string ExpensePaymentStatusCheck =
        "([RecordApproval] IS NULL AND (([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL "
        + "AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR "
        + "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL "
        + "AND [PaymentConfirmed] = 0) OR "
        + "([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 "
        + "AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1))) OR "
        + "([RecordApproval] IS NOT NULL AND (([Status] = 0 AND [RecordApproval] = 0 AND [ApprovedBy] IS NULL "
        + "AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR "
        + "([Status] = 2 AND [RecordApproval] IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1) OR "
        + "([Status] = 2 AND [RecordApproval] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 "
        + "AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL "
        + "AND LEN([RecordedBy]) > 0 AND [ApprovedBy] <> [RecordedBy] AND [RecordedAtUtc] IS NOT NULL "
        + "AND [PaymentConfirmed] = 1)))";

    private void ConfigureExpensePayments(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ExpensePaymentRow>();
        entity.ToTable("ExpensePayments", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpensePayments_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ExpensePayments_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([PreparedBy]) > 0 "
                + "AND LEN(LTRIM(RTRIM([Description]))) > 0 "
                + "AND ([Reference] IS NULL OR LEN(LTRIM(RTRIM([Reference]))) > 0)");
            table.HasCheckConstraint("CK_ExpensePayments_SourceKind", "[SourceKind] IN (0, 1)");
            table.HasCheckConstraint("CK_ExpensePayments_Dates", "[ValueOn] IS NULL OR [ValueOn] >= [OccurredOn]");
            table.HasCheckConstraint("CK_ExpensePayments_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_ExpensePayments_Status", ExpensePaymentStatusCheck);
            // FNS-D249 (2a): an employee payee names the employee only; a party payee its party and company account only.
            table.HasCheckConstraint("CK_ExpensePayments_Payee",
                "([PayeeKind] IS NULL AND [PayeeEmployeeId] IS NULL AND [PayeePartyId] IS NULL AND [PayeePartyAccountId] IS NULL) "
                + "OR ([PayeeKind] = 1 AND [PayeeEmployeeId] IS NOT NULL AND [PayeeEmployeeId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PayeePartyId] IS NULL AND [PayeePartyAccountId] IS NULL) "
                + "OR ([PayeeKind] = 2 AND [PayeeEmployeeId] IS NULL AND [PayeePartyId] IS NOT NULL "
                + "AND [PayeePartyId] <> '00000000-0000-0000-0000-000000000000' AND [PayeePartyAccountId] IS NOT NULL "
                + "AND [PayeePartyAccountId] <> '00000000-0000-0000-0000-000000000000')");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.Reference).HasMaxLength(128);
        entity.Property(x => x.Description).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.PreparedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        // FNS-D208/D213 (#1445 review B P3-1): an after-record decision keeps the version, so the decision state is a
        // concurrency token too; a second decider's update then matches no row even outside a Serializable read.
        entity.Property(x => x.RecordApproval).IsConcurrencyToken();
        entity.HasIndex(x => new { x.CompanyId, x.PreparedAtUtc, x.Id });
        // The cash passivation reading asks whether a recorded cash payment names the account.
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.TreasuryAccountId, x.Status });
        // FNS-D249: the party ledger reads the receivables of one party account.
        entity.HasIndex(x => new { x.CompanyId, x.PayeePartyId, x.PayeePartyAccountId }, "IX_ExpensePayments_PayeeParty")
            .HasFilter("[PayeePartyId] IS NOT NULL");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<ExpensePaymentCommandRow>();
        command.ToTable("ExpensePaymentCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpensePaymentCommands_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "([PaymentId] IS NULL OR [PaymentId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_ExpensePaymentCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 "
                + "AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
        });
        command.HasKey(x => x.Id);
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasOne<ExpensePaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>FNS-D213: one rejection per payment; the rejecter is never the recorder; the reversal's own facts.</summary>
    internal const string ExpensePaymentRejectionCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] IN (0, 1) "
        + "AND LEN([AmountText]) > 0 AND LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([RejectedBy]) > 0 "
        + "AND LEN([CorrelationId]) > 0 "
        + "AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2";

    private void ConfigureExpensePaymentRejections(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ExpensePaymentRejectionRow>();
        entity.ToTable("ExpensePaymentRejections", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpensePaymentRejections_Shape", ExpensePaymentRejectionCheck);
            // FNS-D249: a reversal names no receivable; an employee payee's receivable names its advance-ledger row.
            table.HasCheckConstraint("CK_ExpensePaymentRejections_Disposition",
                $"([Disposition] = {ExpensePaymentRejectionDispositions.Reversal} AND [ReceivableAdvanceId] IS NULL) "
                + $"OR ([Disposition] = {ExpensePaymentRejectionDispositions.Receivable} AND ([ReceivableAdvanceId] IS NULL "
                + "OR [ReceivableAdvanceId] <> '00000000-0000-0000-0000-000000000000'))");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.RejectedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Disposition).HasDefaultValue(ExpensePaymentRejectionDispositions.Reversal);
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId }, "UX_ExpensePaymentRejections_Payment").IsUnique();
        // The treasury ledger reads the reversals of one account.
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.TreasuryAccountId, x.OccurredOn },
            "IX_ExpensePaymentRejections_Account");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ExpensePaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceEmployeeAdvanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReceivableAdvanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureCashTransfers(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CashTransferRow>();
        entity.ToTable("CashTransfers", Schema, table =>
        {
            table.HasCheckConstraint("CK_CashTransfers_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetCurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CashTransfers_Text",
                "LEN([SourceAmountText]) > 0 AND LEN([TargetAmountText]) > 0 AND LEN([SourceProfileId]) > 0 "
                + "AND LEN([SourceProfileVersion]) > 0 AND LEN([TargetProfileId]) > 0 AND LEN([TargetProfileVersion]) > 0 "
                + "AND LEN([RecordedBy]) > 0 "
                + "AND ([Reference] IS NULL OR LEN(LTRIM(RTRIM([Reference]))) > 0) "
                + "AND ([Description] IS NULL OR LEN(LTRIM(RTRIM([Description]))) > 0)");
            table.HasCheckConstraint("CK_CashTransfers_AccountKinds", "[SourceKind] IN (0, 1) AND [TargetKind] IN (0, 1)");
            table.HasCheckConstraint("CK_CashTransfers_DistinctAccounts",
                "NOT ([SourceKind] = [TargetKind] AND [SourceAccountId] = [TargetAccountId])");
            // FNS-D24: a same-currency transfer moves the same amount text with no rate; an exchange names two
            // different currencies and carries its transaction rate on the same record.
            table.HasCheckConstraint("CK_CashTransfers_Kind",
                "([Kind] = 0 AND [SourceCurrencyId] = [TargetCurrencyId] AND [SourceAmountText] = [TargetAmountText] "
                + "AND [RateText] IS NULL) OR "
                + "([Kind] = 1 AND [SourceCurrencyId] <> [TargetCurrencyId] AND [RateText] IS NOT NULL "
                + "AND LEN([RateText]) > 0)");
            table.HasCheckConstraint("CK_CashTransfers_Dates", "[ValueOn] IS NULL OR [ValueOn] >= [OccurredOn]");
            table.HasCheckConstraint("CK_CashTransfers_Confirmed", "[TransferConfirmed] = 1");
            table.HasCheckConstraint("CK_CashTransfers_Version", "[Version] = 1");
            table.HasCheckConstraint("CK_CashTransfers_ExchangeSnapshot",
                "[ExchangeSnapshotJson] IS NULL OR ([Kind] = 1 AND ISJSON([ExchangeSnapshotJson]) = 1)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        // FNS-D204/D208: a decision row names its transfer together with the transfer's own recorder and its approval
        // rule, so the database ties the decision's recorder copy (checked against the decider) to the transfer itself.
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id, x.RecordedBy, x.RequiresApproval })
            .HasName("AK_CashTransfers_CompanyId_Id_RecordedBy_RequiresApproval");
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.SourceAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.TargetAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.TargetProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.TargetProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        // The rate's storage bound: at most 18 integer digits, a dot and 10 decimals (Settings' rate record bound).
        entity.Property(x => x.RateText).HasMaxLength(29).IsUnicode(false);
        entity.Property(x => x.ExchangeSnapshotJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.Reference).HasMaxLength(128);
        entity.Property(x => x.Description).HasMaxLength(1000);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.RecordedAtUtc, x.Id });
        // The cash passivation reading asks whether a transfer names the account on either leg.
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceAccountId });
        entity.HasIndex(x => new { x.CompanyId, x.TargetKind, x.TargetAccountId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<CashTransferCommandRow>();
        command.ToTable("CashTransferCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_CashTransferCommands_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[TransferId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CashTransferCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 "
                + "AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
        });
        command.HasKey(x => x.Id);
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasOne<CashTransferRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        ConfigureCashTransferDecisions(modelBuilder);
    }

    /// <summary>
    /// FNS-D208/D213/D215: one decision per virman by someone other than its recorder (binary comparison, as the service's
    /// ordinal one). An approval carries no reversal day and no reason; a rejection (its reversal) carries both.
    /// </summary>
    internal const string CashTransferDecisionCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TransferId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN([RecordedBy]) > 0 AND LEN([DecidedBy]) > 0 AND LEN([CorrelationId]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND (([Decision] = 2 AND [ReversalOccurredOn] IS NULL AND [Reason] IS NULL) "
        + "OR ([Decision] = 3 AND [ReversalOccurredOn] IS NOT NULL AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0)) "
        + "AND [TransferRequiresApproval] = 1";

    private void ConfigureCashTransferDecisions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CashTransferDecisionRow>();
        entity.ToTable("CashTransferDecisions", Schema, table =>
            table.HasCheckConstraint("CK_CashTransferDecisions_Shape", CashTransferDecisionCheck));
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ReversalOccurredOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000);
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        // One decision per virman: a second decider loses the race on this index and gets the winner's answer.
        entity.HasIndex(x => new { x.CompanyId, x.TransferId }, "UX_CashTransferDecisions_Transfer").IsUnique();
        // The treasury ledger reads the rejections (the reversals) by their day.
        entity.HasIndex(x => new { x.CompanyId, x.Decision, x.ReversalOccurredOn }, "IX_CashTransferDecisions_Reversal");
        // FNS-D204/D208 (#1441 review): the recorder copy and the approval rule are the transfer's own (composite key), so
        // the decider check above compares with the transfer's real recorder and a transfer recorded before the rule
        // (RequiresApproval = 0) cannot take a decision.
        entity.HasOne<CashTransferRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.RecordedBy, x.TransferRequiresApproval })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.RecordedBy, x.RequiresApproval })
            .HasConstraintName("FK_CashTransferDecisions_CashTransfers_Transfer")
            .OnDelete(DeleteBehavior.Restrict);
        // The book value counter record names the decision with its transfer and its kind (a rejection).
        entity.HasAlternateKey(x => new { x.CompanyId, x.TransferId, x.Id, x.Decision })
            .HasName("AK_CashTransferDecisions_Transfer_Decision");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>SINAN-CEVAP 7545246157: null (saved before the field) or one of <see cref="ManualBankPaymentPurpose"/>.</summary>
    internal const string ManualBankPaymentPurposeCheck = "[Purpose] IS NULL OR [Purpose] IN (1, 2)";

    private void ConfigureManualBankPayments(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ManualBankPaymentRow>();
        entity.ToTable("ManualBankPayments", Schema, table =>
        {
            table.HasCheckConstraint("CK_ManualBankPayments_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ManualBankPayments_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([PreparedBy]) > 0 "
                + "AND (([LinkedDocumentId] IS NULL AND [LinkedDocumentVersion] IS NULL) OR "
                + "([LinkedDocumentId] IS NOT NULL AND [LinkedDocumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LinkedDocumentVersion] IS NOT NULL AND LEN([LinkedDocumentVersion]) > 0))");
            table.HasCheckConstraint("CK_ManualBankPayments_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_ManualBankPayments_Status", ManualBankPaymentStatusWithClosureCheck);
            table.HasCheckConstraint("CK_ManualBankPayments_Closure", ManualBankPaymentClosureCheck);
            table.HasCheckConstraint("CK_ManualBankPayments_Purpose", ManualBankPaymentPurposeCheck);
            table.HasCheckConstraint("CK_ManualBankPayments_TreasuryKind", ManualBankPaymentTreasuryKindCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.BankReference).HasMaxLength(128);
        entity.Property(x => x.Description).HasMaxLength(1000);
        entity.Property(x => x.LinkedDocumentVersion).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.PreparedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ClosedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ClosedReason).HasMaxLength(500);
        entity.HasIndex(x => new { x.CompanyId, x.PreparedAtUtc, x.Id });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOutgoingMoneyEvents(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutgoingMoneyEventRow>();
        entity.ToTable("OutgoingMoneyEvents", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutgoingMoneyEvents_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OutgoingMoneyEvents_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_OutgoingMoneyEvents_Purpose", ManualBankPaymentPurposeCheck);
            table.HasCheckConstraint("CK_OutgoingMoneyEvents_TreasuryKind", TreasuryKindCheck);
        });
        entity.HasKey(x => x.Id);
        // API-23: the reversal references the original event within the same company.
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.ValueOn).HasColumnType("date");
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId }).IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePaymentReversalProposals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PaymentReversalProposalRow>();
        entity.ToTable("PaymentReversalProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_PaymentReversalProposals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[PaymentId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PaymentReversalProposals_Text",
                "LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_PaymentReversalProposals_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_PaymentReversalProposals_Decision", PaymentReversalProposalDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.DecisionReason).HasMaxLength(1000);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId }, "UX_PaymentReversalProposals_PendingPayment")
            .HasFilter("[Status] = 0").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId }, "UX_PaymentReversalProposals_ApprovedPayment")
            .HasFilter("[Status] = 1").IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOutgoingMoneyEventReversals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutgoingMoneyEventReversalRow>();
        entity.ToTable("OutgoingMoneyEventReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutgoingMoneyEventReversals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalEventId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProposalId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> [OriginalEventId]");
            table.HasCheckConstraint("CK_OutgoingMoneyEventReversals_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_OutgoingMoneyEventReversals_TreasuryKind", TreasuryKindCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        // Exactly once: a payment is reversed at most once, whoever races; one proposal yields one reversal.
        entity.HasIndex(x => new { x.CompanyId, x.PaymentId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.OriginalEventId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.ProposalId }).IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OutgoingMoneyEventRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalEventId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PaymentReversalProposalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProposalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// The command record's target rule; the migration that last changed it (<c>AddCustomerInstruments</c>, DEC-FIN-016:
    /// a customer instrument is the sixth target) uses the same text.
    /// </summary>
    internal const string TargetCheck =
        "([DraftId] IS NOT NULL AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL) OR "
        + "([BankAccountId] IS NOT NULL AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL) OR "
        + "([ReversalProposalId] IS NOT NULL AND [ReversalProposalId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] IS NULL AND [BankAccountId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL) OR "
        + "([ManualBankPaymentId] IS NOT NULL AND [ManualBankPaymentId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] IS NULL AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL) OR "
        + "([FinanceAllocationId] IS NOT NULL AND [FinanceAllocationId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] IS NULL AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [CustomerInstrumentId] IS NULL) OR "
        + "([CustomerInstrumentId] IS NOT NULL AND [CustomerInstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] IS NULL AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL) OR "
        + "([DraftId] IS NULL AND [BankAccountId] IS NULL AND [ReversalProposalId] IS NULL AND [ManualBankPaymentId] IS NULL AND [FinanceAllocationId] IS NULL AND [CustomerInstrumentId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') = 'ValidationFailed')";

    /// <summary>The money event kinds (1 recorded receipt, 2 its reversal, 3 a customer instrument's collection).</summary>
    internal const string MoneyEventKindCheck = "[Kind] IN (1, 2, 3)";

    /// <summary>
    /// DEC-FIN-016: a customer instrument's status and its bank / collection facts agree. The bank account is held
    /// only at the bank and after collection; only a collection names its receipt source; a cheque is dishonoured as
    /// Bounced (4), a note as Protested (5). The migration that introduced it uses the same text.
    /// </summary>
    internal const string CustomerInstrumentLegacyStateCheck =
        "([Status] IN (1, 6) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NOT NULL) OR "
        + "([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL)";

    /// <summary>
    /// P2-f1a (AddCustomerInstrumentEndorsement): the DEC-FIN-016 rule plus the endorsement. An instrument in the
    /// portfolio, at the bank or collected was never endorsed (there is no way back from Endorsed); Endorsed (7) and
    /// EndorsementSettled (8) name the endorsee and hold no bank or collection; a dishonoured or returned instrument may
    /// keep the endorsee it came back from.
    /// </summary>
    internal const string CustomerInstrumentEndorsementStateCheck =
        "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR "
        + "([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR "
        + "([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NOT NULL AND [EndorseePartyId] IS NULL) OR "
        + "([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL)";

    /// <summary>
    /// P2-f2 (AddInstrumentOpeningBatches): the P2-f1a rule with the opening instruments. A collected instrument names its
    /// receipt source exactly when its customer was not credited before: one whose receivable the opening closed (opening
    /// status 1 or 2; SINAN-CEVAP 7545199574 item 1) is collected as a bank inflow only and names none, so the customer is
    /// never credited twice. OpeningReversed (9) is reached only by an opening instrument and holds no collection.
    /// </summary>
    internal const string CustomerInstrumentOpeningStateCheck =
        "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR "
        + "([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR "
        + "([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND ("
        + "([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR "
        + "([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR "
        + "([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR "
        + "([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR "
        + "([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL)";

    /// <summary>
    /// P2-e3 (AddDishonouredInstrumentOpeningItems): the P2-f2 rule with the dishonoured settlement (10) — an opening bounced
    /// cheque / protested note whose linked <c>KarsiliksizEvrak</c> receivable is fully collected.
    /// </summary>
    internal const string CustomerInstrumentDishonouredOpeningStateCheck = CustomerInstrumentOpeningStateCheck + " OR "
        + "([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (4, 5) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL "
        + "AND [EndorseePartyId] IS NULL)";

    /// <summary>
    /// P2-e3c (AddReopenedReceivableInstrumentSettlement; SINAN-CEVAP 7696971544 item 1): the P2-e3 rule, and the dishonoured
    /// settlement (10) of an instrument whose receivable the opening closed (opening status 1, 2 or 7) once its re-opened
    /// receivable is fully collected. Such an instrument may keep the endorsee it came back from (as when bounced / protested).
    /// </summary>
    internal const string CustomerInstrumentStateCheck = CustomerInstrumentDishonouredOpeningStateCheck + " OR "
        + "([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (1, 2, 7) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL)";

    /// <summary>
    /// P2-f2: an opening instrument names its opening date and opening status together (1, 2, 4, 5 or 7; a cheque bounces,
    /// a note is protested), and was received on or before its opening date; every other instrument names neither.
    /// </summary>
    internal const string CustomerInstrumentOpeningCheck =
        "([OpeningOn] IS NULL AND [OpeningStatus] IS NULL) OR ([OpeningOn] IS NOT NULL AND [ReceivedOn] <= [OpeningOn] "
        + "AND (ISNULL([OpeningStatus], 0) IN (1, 2, 7) OR (ISNULL([OpeningStatus], 0) = 4 AND [Kind] = 1) OR (ISNULL([OpeningStatus], 0) = 5 AND [Kind] = 2)))";

    /// <summary>
    /// P2-f2: the instrument identity index covers every instrument but an opening reversal (its serial is free again).
    /// </summary>
    internal const string CustomerInstrumentIdentityFilter = "[Status] <> 9";

    /// <summary>P2-f1a: the endorsee is both ids or neither, never empty, and never the instrument's own account.</summary>
    internal const string CustomerInstrumentEndorseeCheck =
        "([EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL) OR "
        + "([EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [EndorseeCompanyAccountId] <> [CompanyAccountId])";

    /// <summary>DEC-FIN-016 movement statuses before P2-f1a (the AddCustomerInstruments text).</summary>
    internal const string CustomerInstrumentMovementLegacyStatusCheck =
        "[ToStatus] IN (1, 2, 3, 4, 5, 6) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6))";

    /// <summary>P2-f1a: the movement statuses, Endorsed (7) and EndorsementSettled (8) included.</summary>
    internal const string CustomerInstrumentMovementEndorsementStatusCheck =
        "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))";

    /// <summary>P2-f2: the movement statuses, the opening reversal (9) included (never a step out of it).</summary>
    internal const string CustomerInstrumentMovementOpeningStatusCheck =
        "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 9) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))";

    /// <summary>
    /// P2-e3: the movement statuses with the dishonoured settlement (10): reached only from a bounced / protested instrument
    /// and left only back to it (an allocation released).
    /// </summary>
    internal const string CustomerInstrumentMovementStatusCheck =
        "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 10)) "
        + "AND ([ToStatus] <> 10 OR ISNULL([FromStatus], 0) IN (4, 5)) AND (ISNULL([FromStatus], 0) <> 10 OR [ToStatus] IN (4, 5))";

    /// <summary>
    /// P2-f1a: exactly the PARTY steps name the endorsee — the endorsement (1 → 7) and the dishonour of an endorsed
    /// instrument (7 → 4 / 5) — and every other step names none, so the party ledgers read each fact once. FNS-D276
    /// widens it to the revoked settlement (<see cref="CustomerInstrumentMovementRevocationEndorseeCheck"/>); this text is
    /// the one the earlier migrations wrote and the new migration's Down restores.
    /// </summary>
    internal const string CustomerInstrumentMovementEndorseeCheck =
        "(((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) "
        + "AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL "
        + "AND [EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "(NOT ((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) "
        + "AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL)";

    /// <summary>DEC-FIN-016: a cheque names the bank it is drawn on; a note has none required.</summary>
    internal const string CustomerInstrumentBankCheck =
        "[Kind] = 2 OR ([BankName] IS NOT NULL AND LEN([BankName]) > 0)";

    private void ConfigureCustomerInstruments(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CustomerInstrumentRow>();
        entity.ToTable("CustomerInstruments", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstruments_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerInstruments_Text",
                "LEN([SerialNumber]) > 0 AND LEN([Drawer]) > 0 AND LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 "
                + "AND LEN([ProfileVersion]) > 0 AND LEN([ReceivedBy]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_CustomerInstruments_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_CustomerInstruments_Kind", "[Kind] IN (1, 2)");
            table.HasCheckConstraint("CK_CustomerInstruments_Bank", CustomerInstrumentBankCheck);
            table.HasCheckConstraint("CK_CustomerInstruments_State", CustomerInstrumentStateCheck);
            table.HasCheckConstraint("CK_CustomerInstruments_Endorsee", CustomerInstrumentEndorseeCheck);
            table.HasCheckConstraint("CK_CustomerInstruments_Opening", CustomerInstrumentOpeningCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.SerialNumber).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Drawer).HasMaxLength(200).IsRequired();
        entity.Property(x => x.BankName).HasMaxLength(200);
        entity.Property(x => x.BranchName).HasMaxLength(200);
        entity.Property(x => x.DueOn).HasColumnType("date");
        entity.Property(x => x.ReceivedOn).HasColumnType("date");
        entity.Property(x => x.StatusChangedOn).HasColumnType("date");
        entity.Property(x => x.OpeningOn).HasColumnType("date");
        // No local digit limit: the shared ExactPositiveDecimalV1 contract sets none.
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(1000);
        entity.Property(x => x.ReceivedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        // The workspace's "araç no mükerrer değil": one instrument per kind, serial, drawer and bank in a company.
        // Covers every row on purpose: a note has no bank, and SQL Server's unique index treats the NULLs as one value,
        // so a note is covered too. The filter is on the non-nullable CompanyId, i.e. true for every row: it exists only
        // because Finance's hand-written migrations carry no target model, and without an explicit filter EF's SQL
        // Server generator adds the legacy "[BankName] IS NOT NULL" filter, which would exempt every note (#501 SQL).
        // P2-f2: the filter leaves out only an opening reversal (status 9; still true for every note otherwise).
        entity.HasIndex(x => new { x.CompanyId, x.Kind, x.SerialNumber, x.Drawer, x.BankName },
            "UX_CustomerInstruments_Identity").IsUnique().HasFilter(CustomerInstrumentIdentityFilter);
        // Exactly once: a receipt source is the collection of at most one instrument.
        entity.HasIndex(x => new { x.CompanyId, x.CollectionSourceId }, "UX_CustomerInstruments_CollectionSource")
            .HasFilter("[CollectionSourceId] IS NOT NULL").IsUnique();
        // The portfolio list's stable order: newest received first.
        entity.HasIndex(x => new { x.CompanyId, x.ReceivedAtUtc, x.Id });
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.DueOn });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CollectionSourceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureCustomerInstrumentMovements(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CustomerInstrumentMovementRow>();
        entity.ToTable("CustomerInstrumentMovements", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Status", CustomerInstrumentMovementStatusCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Endorsee",
                CustomerInstrumentMovementRevocationEndorseeCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Evidence", CustomerInstrumentMovementEvidenceCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Text",
                "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_CustomerInstrumentMovements_Purpose", OutgoingPurposeCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.Note).HasMaxLength(500);
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        // One step per instrument version, whoever races.
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId, x.Version }).IsUnique();
        // P2-f1a: each party step at most once per instrument — one endorsement, one dishonour after it.
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId }, "UX_CustomerInstrumentMovements_Endorsement")
            .IsUnique().HasFilter("[ToStatus] = 7");
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId }, "UX_CustomerInstrumentMovements_EndorsedDishonour")
            .IsUnique().HasFilter("[FromStatus] = 7 AND [ToStatus] IN (4, 5)");
        // The endorsee's ledger reads its party steps by account.
        entity.HasIndex(x => new { x.CompanyId, x.EndorseePartyId, x.EndorseeCompanyAccountId })
            .HasFilter("[EndorseePartyId] IS NOT NULL");
        ConfigureCustomerInstrumentMovementEvidence(entity);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<CustomerInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// API-30: the cash account master and its own command records. Maker≠checker is a database fact:
    /// a decided row carries a decider other than the proposer, compared in binary collation so case
    /// folding cannot make two actors one. A proposed, approved or passive name is unique per company; a
    /// rejected row frees its name. Passivation and reactivation are held the same way
    /// (<c>CK_CashAccounts_StateChange</c>).
    /// </summary>
    private void ConfigureCashAccounts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CashAccountRow>();
        entity.ToTable("CashAccounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_CashAccounts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CashAccounts_Text", "LEN([DisplayName]) > 0 AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_CashAccounts_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_CashAccounts_Decision", CashAccountDecisionCheck);
            table.HasCheckConstraint("CK_CashAccounts_StateChange", CashAccountStateChangeCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        entity.Property(x => x.ChangeProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ChangeDecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ChangeRejectionReason).HasMaxLength(500);
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        entity.HasIndex(x => new { x.CompanyId, x.DisplayName }, "UX_CashAccounts_LiveName")
            .HasFilter(CashAccountLiveNameFilter).IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<CashAccountCommandRow>();
        command.ToTable("CashAccountCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_CashAccountCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_CashAccountCommands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            table.HasCheckConstraint("CK_CashAccountCommands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_CashAccountCommands_ResultJson", "ISJSON([ResultJson]) = 1");
            // A target always, except a recorded terminal refusal whose target does not exist (ADR-011 §7).
            table.HasCheckConstraint("CK_CashAccountCommands_Target",
                "([CashAccountId] IS NOT NULL AND [CashAccountId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([CashAccountId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') = 'ValidationFailed')");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CashAccountId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<CashAccountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CashAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// API-30 maker≠checker: a proposal carries no decision; an approval carries a decider other than the
    /// proposer and no reason; a rejection carries a decider other than the proposer and its reason.
    /// </summary>
    internal const string CashAccountDecisionCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] IN (2, 4) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NULL) OR "
        + "([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0)";

    /// <summary>A passive account keeps its name: it is still the company's account and may be reactivated.</summary>
    internal const string CashAccountLiveNameFilter = "[Status] IN (1, 2, 4)";

    /// <summary>
    /// API-30 passivation/reactivation, maker≠checker: no change at all (never a passive account); or the
    /// latest change — kind 1 passivation / 2 reactivation — pending (the account still in the state the
    /// change starts from), approved by someone other than its proposer (the account in the state the
    /// change leads to) or rejected by someone other than its proposer with a reason (the account unchanged).
    /// Kind and state are tested for NULL first: a comparison with NULL is unknown, and a check passes on unknown.
    /// </summary>
    internal const string CashAccountStateChangeCheck =
        "([ChangeKind] IS NULL AND [ChangeStatus] IS NULL AND [ChangeProposedBy] IS NULL AND [ChangeProposedAtUtc] IS NULL "
        + "AND [ChangeDecidedBy] IS NULL AND [ChangeDecidedAtUtc] IS NULL AND [ChangeRejectionReason] IS NULL "
        + "AND [Status] IN (1, 2, 3)) OR "
        + "([ChangeKind] IS NOT NULL AND [ChangeStatus] IS NOT NULL "
        + "AND [ChangeKind] IN (1, 2) AND [ChangeProposedBy] IS NOT NULL AND LEN([ChangeProposedBy]) > 0 "
        + "AND [ChangeProposedAtUtc] IS NOT NULL AND ("
        + "([ChangeStatus] = 1 AND [ChangeDecidedBy] IS NULL AND [ChangeDecidedAtUtc] IS NULL "
        + "AND [ChangeRejectionReason] IS NULL "
        + "AND (([ChangeKind] = 1 AND [Status] = 2) OR ([ChangeKind] = 2 AND [Status] = 4))) OR "
        + "([ChangeStatus] = 2 AND [ChangeDecidedBy] IS NOT NULL AND [ChangeDecidedAtUtc] IS NOT NULL "
        + "AND LEN([ChangeDecidedBy]) > 0 "
        + "AND [ChangeDecidedBy] COLLATE Latin1_General_100_BIN2 <> [ChangeProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [ChangeRejectionReason] IS NULL "
        + "AND (([ChangeKind] = 1 AND [Status] = 4) OR ([ChangeKind] = 2 AND [Status] = 2))) OR "
        + "([ChangeStatus] = 3 AND [ChangeDecidedBy] IS NOT NULL AND [ChangeDecidedAtUtc] IS NOT NULL "
        + "AND LEN([ChangeDecidedBy]) > 0 "
        + "AND [ChangeDecidedBy] COLLATE Latin1_General_100_BIN2 <> [ChangeProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [ChangeRejectionReason] IS NOT NULL AND LEN([ChangeRejectionReason]) > 0 "
        + "AND (([ChangeKind] = 1 AND [Status] = 2) OR ([ChangeKind] = 2 AND [Status] = 4)))))";

    /// <summary>
    /// API-85a (FNS-D27/D27a): the party credit limit history and its own command records. The account's
    /// effective record is its one approved row and at most one proposal is pending per account
    /// (<c>UX_PartyCreditLimits_Live</c>); an approved
    /// row's account revision is unique per account, so two concurrent changes from the same revision cannot
    /// both win. A proposal is decided by another actor (binary collation); a direct record is decided by its
    /// own author, who holds the approve authority (FNS-D27; one step, FNS-D56/FNS-D57(3)). No foreign key reaches the party or the company
    /// account: they are Counterparty's (read through <see cref="Contracts.IFinancePartyAccountPort"/>).
    /// </summary>
    private void ConfigurePartyCreditLimits(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyCreditLimitRow>();
        entity.ToTable("PartyCreditLimits", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyCreditLimits_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_PartyCreditLimits_Payload", PartyCreditLimitPayloadCheck);
            table.HasCheckConstraint("CK_PartyCreditLimits_Revision",
                "[Version] >= 1 AND [BaseRevision] >= 0 AND ([AccountRevision] IS NULL OR [AccountRevision] > [BaseRevision])");
            table.HasCheckConstraint("CK_PartyCreditLimits_Decision", PartyCreditLimitDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        // Status is a key column on purpose: a save that moves one row out of a live state and another into it
        // (an approval superseding the effective record) is ordered by EF Core on this index's values only
        // when a key column changes, so the row leaving the state is written first.
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.Status }, PartyCreditLimitLiveIndex)
            .HasFilter(PartyCreditLimitLiveFilter).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.AccountRevision }, "UX_PartyCreditLimits_Revision")
            .HasFilter("[AccountRevision] IS NOT NULL").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.ProposedAtUtc }, "IX_PartyCreditLimits_History");
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<PartyCreditLimitCommandRow>();
        command.ToTable("PartyCreditLimitCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyCreditLimitCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_PartyCreditLimitCommands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            table.HasCheckConstraint("CK_PartyCreditLimitCommands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_PartyCreditLimitCommands_ResultJson", "ISJSON([ResultJson]) = 1");
            // A target always, except a recorded terminal refusal (not found, stale revision or version, a
            // rule refusal) whose answer names no record (ADR-011 §7).
            table.HasCheckConstraint("CK_PartyCreditLimitCommands_Target",
                "([PartyCreditLimitId] IS NOT NULL AND [PartyCreditLimitId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([PartyCreditLimitId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') IN ('ValidationFailed', 'VersionConflict'))");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.PartyCreditLimitId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<PartyCreditLimitRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PartyCreditLimitId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// Per account at most one row per live state: one proposal awaiting its decision (status 1) and one
    /// effective record, its approved row (status 2, a Set or a Remove).
    /// </summary>
    internal const string PartyCreditLimitLiveIndex = "UX_PartyCreditLimits_Live";

    internal const string PartyCreditLimitLiveFilter = "[Status] IN (1, 2)";

    /// <summary>
    /// API-85a: a Set (kind 1) names a currency and an unsigned decimal text with at least one non-zero digit
    /// (digits and at most one inner dot); a Remove (kind 2) names neither. The service holds the exact parse;
    /// the database refuses what cannot be an amount at all. Kind is tested for NULL first by NOT NULL columns.
    /// </summary>
    internal const string PartyCreditLimitPayloadCheck =
        "([Kind] = 1 AND [CurrencyId] IS NOT NULL AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AmountText] IS NOT NULL AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' "
        + "AND [AmountText] LIKE '%[1-9]%') OR "
        + "([Kind] = 2 AND [CurrencyId] IS NULL AND [AmountText] IS NULL)";

    /// <summary>
    /// FNS-D27/D27a: a proposal carries no decision and no revision. An approved record carries a decider and
    /// a revision: a direct record is decided by its author (FNS-D27, one step by an approver), a proposal by
    /// someone other than its proposer (FNS-D27a). A rejection is a proposal's, by someone other than its
    /// proposer, with a reason. A superseded record is either a proposal never decided or an approved record,
    /// with the same rules as when it was approved. Actors compare in binary collation. FNS-D56/FNS-D57(3): this
    /// is again the check <c>AddPartyCreditLimits</c> created; <c>RestorePartyCreditLimitOneStep</c> puts it back
    /// over the second-person check of <c>RequirePartyCreditLimitSecondPerson</c>, which stays in the chain.
    /// </summary>
    internal const string PartyCreditLimitDecisionCheck =
        "([Status] = 1 AND [IsDirect] = 0 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NULL) OR "
        + "([Status] IN (2, 4) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [AccountRevision] IS NOT NULL AND [RejectionReason] IS NULL "
        + "AND (([Status] = 2 AND [SupersededAtUtc] IS NULL) OR ([Status] = 4 AND [SupersededAtUtc] IS NOT NULL)) "
        + "AND (([IsDirect] = 1 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 = [ProposedBy] COLLATE Latin1_General_100_BIN2) "
        + "OR ([IsDirect] = 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2))) OR "
        + "([Status] = 3 AND [IsDirect] = 0 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
        + "AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [AccountRevision] IS NULL "
        + "AND [SupersededAtUtc] IS NULL) OR "
        + "([Status] = 4 AND [IsDirect] = 0 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NOT NULL)";

    /// <summary>
    /// API-85b (FNS-D57/D31): the collateral revisions (received now, given with API-84) and their own command records.
    /// A collateral has at most one effective revision (<c>UX_PartyCollaterals_Live</c>) and its revision numbers are
    /// unique, so two concurrent changes from the same revision cannot both win. No foreign key reaches the party, the
    /// company account, the currency or the collateral type: they are Counterparty's and Settings' (read through ports).
    /// </summary>
    private void ConfigurePartyCollaterals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyCollateralRow>();
        entity.ToTable("PartyCollaterals", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyCollaterals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CollateralId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CollateralTypeId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CollateralTypeVersion]) > 0 AND LEN([RecordedBy]) > 0");
            table.HasCheckConstraint("CK_PartyCollaterals_Payload", PartyCollateralPayloadCheck);
            table.HasCheckConstraint("CK_PartyCollaterals_BankProof",
                "([BankInstitutionId] IS NULL AND [BankSourceVersion] IS NULL AND [BankProofJson] IS NULL) OR "
                + "([BankInstitutionId] IS NOT NULL AND [BankInstitutionId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [BankSourceVersion] IS NOT NULL AND LEN([BankSourceVersion]) > 0 AND [BankProofJson] IS NOT NULL "
                + "AND ISJSON([BankProofJson]) = 1 AND JSON_VALUE([BankProofJson], '$.companyId') IS NOT NULL "
                + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([BankProofJson], '$.companyId')) IS NOT NULL "
                + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([BankProofJson], '$.companyId')) = [CompanyId] "
                + "AND JSON_VALUE([BankProofJson], '$.bankInstitutionId') IS NOT NULL "
                + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([BankProofJson], '$.bankInstitutionId')) IS NOT NULL "
                + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([BankProofJson], '$.bankInstitutionId')) = [BankInstitutionId] "
                + "AND JSON_VALUE([BankProofJson], '$.sourceVersion') IS NOT NULL "
                + "AND JSON_VALUE([BankProofJson], '$.sourceVersion') COLLATE Latin1_General_100_BIN2 = [BankSourceVersion] "
                + "AND JSON_VALUE([BankProofJson], '$.name') IS NOT NULL AND LEN(JSON_VALUE([BankProofJson], '$.name')) > 0 "
                + "AND JSON_VALUE([BankProofJson], '$.eftCode') IS NOT NULL AND LEN(JSON_VALUE([BankProofJson], '$.eftCode')) > 0)");
            table.HasCheckConstraint("CK_PartyCollaterals_Kind", PartyCollateralKindCheck);
            table.HasCheckConstraint("CK_PartyCollaterals_Status",
                "([Status] = 1 AND [SupersededAtUtc] IS NULL) OR ([Status] = 2 AND [SupersededAtUtc] IS NOT NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.CollateralTypeVersion).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.BankSourceVersion).HasMaxLength(256).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.BankProofJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.ValidFrom).HasColumnType("date");
        entity.Property(x => x.ValidUntil).HasColumnType("date");
        entity.Property(x => x.DocumentReference).HasMaxLength(128);
        entity.Property(x => x.ReleaseReason).HasMaxLength(500);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        // Status is a key column on purpose (as for the credit limit): the revision leaving the live state is written
        // before the one entering it.
        entity.HasIndex(x => new { x.CompanyId, x.CollateralId, x.Status }, PartyCollateralLiveIndex)
            .HasFilter(PartyCollateralLiveFilter).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CollateralId, x.Revision }, "UX_PartyCollaterals_Revision").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.Status }, "IX_PartyCollaterals_Account");
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.RecordedAtUtc }, "IX_PartyCollaterals_History");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<PartyCollateralCommandRow>();
        command.ToTable("PartyCollateralCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyCollateralCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_PartyCollateralCommands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            table.HasCheckConstraint("CK_PartyCollateralCommands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_PartyCollateralCommands_ResultJson", "ISJSON([ResultJson]) = 1");
            // A target always, except a recorded terminal refusal whose answer names no revision (ADR-011 §7).
            table.HasCheckConstraint("CK_PartyCollateralCommands_Target",
                "([PartyCollateralRowId] IS NOT NULL AND [PartyCollateralRowId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([PartyCollateralRowId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') IN ('ValidationFailed', 'VersionConflict'))");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.PartyCollateralRowId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<PartyCollateralRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PartyCollateralRowId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Per collateral at most one effective revision (status 1).</summary>
    internal const string PartyCollateralLiveIndex = "UX_PartyCollaterals_Live";

    internal const string PartyCollateralLiveFilter = "[Status] = 1";

    /// <summary>
    /// API-85b: a known direction (1 received, 2 given) and source (1 Finance manual entry); an unsigned decimal amount
    /// text with at least one non-zero digit (digits and at most one inner dot; the service holds the exact parse); a
    /// validity that does not end before it starts; a document reference that is absent or not empty.
    /// </summary>
    internal const string PartyCollateralPayloadCheck =
        "[Direction] IN (1, 2) AND [SourceKind] = 1 AND [Version] >= 1 AND [Revision] >= 1 "
        + "AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' "
        + "AND [AmountText] LIKE '%[1-9]%' "
        + "AND ([ValidUntil] IS NULL OR [ValidUntil] >= [ValidFrom]) "
        + "AND ([DocumentReference] IS NULL OR LEN([DocumentReference]) > 0)";

    /// <summary>
    /// FNS-D57: the first revision is the record (kind 1); every later one is a change (kind 2) or a release (kind 3,
    /// the reverse record). Only a release carries a reason.
    /// </summary>
    internal const string PartyCollateralKindCheck =
        "([Kind] = 1 AND [Revision] = 1 AND [ReleaseReason] IS NULL) OR "
        + "([Kind] = 2 AND [Revision] > 1 AND [ReleaseReason] IS NULL) OR "
        + "([Kind] = 3 AND [Revision] > 1 AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0)";

    /// <summary>
    /// FIN-S9 (FNS-D23): the cash, bank and party opening balances and their own command records. At most one live
    /// (proposed or approved) opening per (target kind, target, currency) (<c>UX_OpeningBalances_Live</c>); a rejected one
    /// stays as history and frees the slot. The decision is made by another actor (binary collation). No foreign key reaches
    /// the cash/bank account (the service checks them; one module, but the opening outlives no account rule here) or the
    /// party: the party and its company account are Counterparty's (read through
    /// <see cref="Contracts.IFinancePartyAccountPort"/>).
    /// </summary>
    private void ConfigureOpeningBalances(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OpeningBalanceRow>();
        entity.ToTable("OpeningBalances", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBalances_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ProposedBy]) > 0 AND LEN([OpeningPeriodVersion]) > 0");
            table.HasCheckConstraint("CK_OpeningBalances_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_OpeningBalances_Target", OpeningBalanceTargetCheck);
            table.HasCheckConstraint("CK_OpeningBalances_Amount", OpeningBalanceAmountCheck);
            table.HasCheckConstraint("CK_OpeningBalances_Decision", OpeningBalanceDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.AsOfDate).HasColumnType("date");
        entity.Property(x => x.OpeningPeriodVersion).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        entity.HasIndex(x => new { x.CompanyId, x.TargetKind, x.TargetId, x.CurrencyId }, OpeningBalanceLiveIndex)
            .HasFilter(OpeningBalanceLiveFilter).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc }, "IX_OpeningBalances_Status");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<OpeningBalanceCommandRow>();
        command.ToTable("OpeningBalanceCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBalanceCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_OpeningBalanceCommands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            table.HasCheckConstraint("CK_OpeningBalanceCommands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_OpeningBalanceCommands_ResultJson", "ISJSON([ResultJson]) = 1");
            // A target always, except a recorded terminal refusal whose target does not exist (ADR-011 §7).
            table.HasCheckConstraint("CK_OpeningBalanceCommands_Target",
                "([OpeningBalanceId] IS NOT NULL AND [OpeningBalanceId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([OpeningBalanceId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') = 'ValidationFailed')");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.OpeningBalanceId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OpeningBalanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpeningBalanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        ConfigureOpeningBalanceReversals(modelBuilder);
        ConfigureOpeningBalanceMovements(modelBuilder);
    }

    /// <summary>
    /// FIN-S9 (FNS-D85): the reversal of an approved opening, decided by another actor (binary collation). At most one
    /// pending or approved reversal per opening (<c>UX_OpeningBalanceReversals_Live</c>); a rejected one stays as history.
    /// </summary>
    private void ConfigureOpeningBalanceReversals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OpeningBalanceReversalRow>();
        entity.ToTable("OpeningBalanceReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBalanceReversals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OpeningBalanceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ProposedBy]) > 0 AND LEN([OpeningPeriodVersion]) > 0 AND LEN([Reason]) > 0");
            table.HasCheckConstraint("CK_OpeningBalanceReversals_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_OpeningBalanceReversals_Decision", OpeningBalanceReversalDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        entity.Property(x => x.OpeningPeriodVersion).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        entity.HasIndex(x => new { x.CompanyId, x.OpeningBalanceId }, OpeningBalanceReversalLiveIndex)
            .HasFilter(OpeningBalanceLiveFilter).IsUnique();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OpeningBalanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpeningBalanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// FIN-S9 (FNS-D84, FNS-D85): the opening's one movement per kind (1 opening, 2 reversal), unique per (company, opening,
    /// kind) so an approval or a replay never writes it twice. Append-only; the target and amount rules are the opening's.
    /// </summary>
    private void ConfigureOpeningBalanceMovements(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OpeningBalanceMovementRow>();
        entity.ToTable("OpeningBalanceMovements", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBalanceMovements_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OpeningBalanceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([RecordedBy]) > 0");
            table.HasCheckConstraint("CK_OpeningBalanceMovements_Kind", "[Kind] IN (1, 2)");
            table.HasCheckConstraint("CK_OpeningBalanceMovements_Target", OpeningBalanceTargetCheck);
            table.HasCheckConstraint("CK_OpeningBalanceMovements_Amount", OpeningBalanceAmountCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.OccurredOn).HasColumnType("date");
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.OpeningBalanceId, x.Kind }, OpeningBalanceMovementIndex).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.PartyId, x.TargetId, x.OccurredOn },
            "IX_OpeningBalanceMovements_Party");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OpeningBalanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpeningBalanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// FIN-SC47 (FNS-D87, FNS-D88, FNS-D93, FNS-D94): the credit account, its imported repayment plan lines and its
    /// idempotency records. One live (proposed or approved) account per (lender, contract reference); the decision is taken
    /// by another actor (binary collation, as the opening's).
    /// </summary>
    private void ConfigureCreditAccounts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CreditAccountRow>();
        entity.ToTable("CreditAccounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditAccounts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ProposedBy]) > 0 AND LEN([LenderName]) > 0 AND LEN([ContractReference]) > 0");
            table.HasCheckConstraint("CK_CreditAccounts_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_CreditAccounts_Group", CreditAccountGroupCheck);
            table.HasCheckConstraint("CK_CreditAccounts_Amount", CreditAccountAmountCheck);
            table.HasCheckConstraint("CK_CreditAccounts_Decision", CreditAccountDecisionCheck);
            table.HasCheckConstraint("CK_CreditAccounts_SourceProfile", CreditAccountSourceProfileCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.LenderName).HasMaxLength(200).IsRequired();
        entity.Property(x => x.ContractReference).HasMaxLength(100).IsRequired();
        entity.Property(x => x.PrincipalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        entity.Property(x => x.StartDate).HasColumnType("date");
        entity.Property(x => x.SourceProfileJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        entity.HasIndex(x => new { x.CompanyId, x.LenderName, x.ContractReference }, CreditAccountLiveIndex)
            .HasFilter(CreditAccountLiveFilter + " AND [LenderPartyId] IS NULL").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.LenderPartyId, x.LenderCompanyPartyAccountId, x.ContractReference },
                "UX_CreditAccounts_LenderIdentity_Live")
            .HasFilter(CreditAccountLiveFilter + " AND [LenderPartyId] IS NOT NULL").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc }, "IX_CreditAccounts_Status");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var installment = modelBuilder.Entity<CreditAccountInstallmentRow>();
        installment.ToTable("CreditAccountInstallments", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditAccountInstallments_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CreditAccountId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CreditAccountInstallments_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_CreditAccountInstallments_Amounts", CreditAccountInstallmentAmountsCheck);
            table.HasCheckConstraint("CK_CreditAccountInstallments_Charges", CreditAccountInstallmentChargesCheck);
            table.HasCheckConstraint("CK_CreditAccountInstallments_Vat", CreditAccountInstallmentVatCheck);
        });
        installment.HasKey(x => new { x.CompanyId, x.CreditAccountId, x.Sequence });
        installment.Property(x => x.ChargesJson).HasColumnType("nvarchar(max)");
        installment.Property(x => x.VatText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        installment.Property(x => x.DueDate).HasColumnType("date");
        installment.Property(x => x.InstallmentText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        installment.Property(x => x.PrincipalText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        installment.Property(x => x.InterestText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        installment.Property(x => x.BsmvText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        installment.Property(x => x.KkdfText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation)
            .IsRequired();
        installment.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        installment.HasOne<CreditAccountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreditAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        installment.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<CreditAccountCommandRow>();
        command.ToTable("CreditAccountCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditAccountCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_CreditAccountCommands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            table.HasCheckConstraint("CK_CreditAccountCommands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_CreditAccountCommands_ResultJson", "ISJSON([ResultJson]) = 1");
            // A target always, except a recorded terminal refusal whose target does not exist (ADR-011 §7).
            table.HasCheckConstraint("CK_CreditAccountCommands_Target",
                "([CreditAccountId] IS NOT NULL AND [CreditAccountId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([CreditAccountId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') = 'ValidationFailed')");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CreditAccountId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<CreditAccountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreditAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Per (lender, contract reference) at most one live credit account (proposed or approved).</summary>
    internal const string CreditAccountLiveIndex = "UX_CreditAccounts_Live";

    internal const string CreditAccountLiveFilter = "[Status] IN (1, 2)";

    /// <summary>FNS-D87: the four groups (1 cash, 2 non-cash, 3 instrument and factoring, 4 leasing).</summary>
    internal const string CreditAccountGroupCheck = "[CreditGroup] IN (1, 2, 3, 4)";

    internal const string CreditAccountSourceProfileCheck = "([SourceProfileJson] IS NULL AND [LenderPartyId] IS NULL "
        + "AND [LenderCompanyPartyAccountId] IS NULL AND [LenderPartyVersion] IS NULL AND [LenderCompanyAccountVersion] IS NULL "
        + "AND [MoneyProfileId] IS NULL AND [MoneyProfileVersion] IS NULL AND [CurrencyScale] IS NULL) "
        + "OR ([SourceProfileJson] IS NOT NULL AND ISJSON([SourceProfileJson]) = 1 "
        + "AND [LenderPartyId] IS NOT NULL AND [LenderPartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LenderCompanyPartyAccountId] IS NOT NULL AND [LenderCompanyPartyAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LenderPartyVersion] IS NOT NULL AND [LenderPartyVersion] > 0 "
        + "AND [LenderCompanyAccountVersion] IS NOT NULL AND [LenderCompanyAccountVersion] > 0 "
        + "AND [MoneyProfileId] IS NOT NULL AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [MoneyProfileVersion] IS NOT NULL AND [MoneyProfileVersion] > 0 "
        + "AND [CurrencyScale] IS NOT NULL AND [CurrencyScale] BETWEEN 0 AND 28)";

    internal const string CreditAccountInstallmentVatCheck = "[VatText] IS NULL OR (LEN([VatText]) > 0"
        + " AND [VatText] NOT LIKE '%[^0-9.]%' AND [VatText] NOT LIKE '%.%.%'"
        + " AND [VatText] NOT LIKE '.%' AND [VatText] NOT LIKE '%.' )";

    internal const string CreditAccountInstallmentChargesCheck = "[ChargesJson] IS NULL OR ISJSON([ChargesJson]) = 1";

    /// <summary>The credit amount: an unsigned decimal text with at least one non-zero digit (the service parses it exactly).</summary>
    internal const string CreditAccountAmountCheck =
        "LEN([PrincipalAmountText]) > 0 AND [PrincipalAmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [PrincipalAmountText] NOT LIKE '%.%.%' AND [PrincipalAmountText] NOT LIKE '.%' "
        + "AND [PrincipalAmountText] NOT LIKE '%.' AND [PrincipalAmountText] LIKE '%[1-9]%'";

    /// <summary>
    /// FNS-D94: each plan amount is an unsigned decimal text (zero allowed: an interest-free or a tax-free line); the
    /// installment and principal sums are the service's deterministic calculator's (FinanceCreditPlanCalculator).
    /// </summary>
    internal const string CreditAccountInstallmentAmountsCheck =
        "LEN([InstallmentText]) > 0 AND [InstallmentText] NOT LIKE '%[^0-9.]%' AND [InstallmentText] NOT LIKE '%.%.%' "
        + "AND [InstallmentText] NOT LIKE '.%' AND [InstallmentText] NOT LIKE '%.' "
        + "AND LEN([PrincipalText]) > 0 AND [PrincipalText] NOT LIKE '%[^0-9.]%' AND [PrincipalText] NOT LIKE '%.%.%' "
        + "AND [PrincipalText] NOT LIKE '.%' AND [PrincipalText] NOT LIKE '%.' "
        + "AND LEN([InterestText]) > 0 AND [InterestText] NOT LIKE '%[^0-9.]%' AND [InterestText] NOT LIKE '%.%.%' "
        + "AND [InterestText] NOT LIKE '.%' AND [InterestText] NOT LIKE '%.' "
        + "AND LEN([BsmvText]) > 0 AND [BsmvText] NOT LIKE '%[^0-9.]%' AND [BsmvText] NOT LIKE '%.%.%' "
        + "AND [BsmvText] NOT LIKE '.%' AND [BsmvText] NOT LIKE '%.' "
        + "AND LEN([KkdfText]) > 0 AND [KkdfText] NOT LIKE '%[^0-9.]%' AND [KkdfText] NOT LIKE '%.%.%' "
        + "AND [KkdfText] NOT LIKE '.%' AND [KkdfText] NOT LIKE '%.'";

    /// <summary>
    /// FNS-D88 maker≠checker: a proposal carries no decision; an approval carries a decider other than the proposer and no
    /// reason; a rejection carries a decider other than the proposer and its reason (the opening reversal's rule).
    /// </summary>
    internal const string CreditAccountDecisionCheck = OpeningBalanceReversalDecisionCheck;

    /// <summary>Per opening at most one live reversal (proposed or approved).</summary>
    internal const string OpeningBalanceReversalLiveIndex = "UX_OpeningBalanceReversals_Live";

    /// <summary>Per (opening, kind) exactly one movement (FNS-D84: never produced twice).</summary>
    internal const string OpeningBalanceMovementIndex = "UX_OpeningBalanceMovements_Kind";

    /// <summary>FNS-D85: as the opening's decision — a reversal is decided by an actor other than its proposer.</summary>
    internal const string OpeningBalanceReversalDecisionCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NULL) OR "
        + "([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0)";

    /// <summary>Per (target kind, target, currency) at most one live opening balance (proposed or approved).</summary>
    internal const string OpeningBalanceLiveIndex = "UX_OpeningBalances_Live";

    internal const string OpeningBalanceLiveFilter = "[Status] IN (1, 2)";

    /// <summary>
    /// FNS-D23: a cash (1) or bank (2) opening names no party and no direction (the account's own currency); a party (3)
    /// opening names its party and a direction (1 debit, 2 credit). Kind is tested for NULL first: a check passes on unknown.
    /// </summary>
    internal const string OpeningBalanceTargetCheck =
        "([TargetKind] IN (1, 2) AND [PartyId] IS NULL AND [Direction] IS NULL) OR "
        + "([TargetKind] = 3 AND [PartyId] IS NOT NULL AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Direction] IS NOT NULL AND [Direction] IN (1, 2))";

    /// <summary>
    /// An unsigned decimal amount text with at least one non-zero digit (digits and at most one inner dot; the service
    /// holds the exact parse): a negative or a zero opening is never stored.
    /// </summary>
    internal const string OpeningBalanceAmountCheck =
        "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' "
        + "AND [AmountText] LIKE '%[1-9]%'";

    /// <summary>
    /// FNS-D23 maker≠approver: a proposal carries no decision; an approval carries a decider other than the proposer and no
    /// reason; a rejection carries a decider other than the proposer and its reason. A reversed opening (4, FNS-D85) keeps
    /// its approval as it was.
    /// </summary>
    internal const string OpeningBalanceDecisionCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] IN (2, 4) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NULL) OR "
        + "([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0)";

    private void ConfigureCommands(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FinanceCommandRow>();
        entity.ToTable("Commands", Schema, table =>
        {
            table.HasCheckConstraint("CK_Commands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Commands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
            // At most one target: a receipt draft or a bank account (FS0). No target only for a recorded
            // terminal refusal whose target does not exist (ADR-011 §7, FIN-UI-1), never for a success.
            table.HasCheckConstraint("CK_Commands_Target", TargetCheck);
            table.HasCheckConstraint("CK_Commands_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_Commands_ResultJson", "ISJSON([ResultJson]) = 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        entity.Property(x => x.CommandName).HasMaxLength(64);
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.DraftId });
        entity.HasIndex(x => new { x.CompanyId, x.BankAccountId });
        entity.HasIndex(x => new { x.CompanyId, x.ReversalProposalId });
        entity.HasIndex(x => new { x.CompanyId, x.ManualBankPaymentId });
        entity.HasIndex(x => new { x.CompanyId, x.FinanceAllocationId });
        entity.HasIndex(x => new { x.CompanyId, x.CustomerInstrumentId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReceiptDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<BankAccountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ReversalProposalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalProposalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ManualBankPaymentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ManualBankPaymentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceAllocationRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FinanceAllocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<CustomerInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerInstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        GuardCashExchangeBookValues();
        GuardRealizedExchangeDifferences();
        GuardDocumentNumbers();
        GuardBankTransactionClaims();
        GuardBankConfirmations();
        GuardGivenInstrumentFacts();
        GuardPartyOffsets();
        GuardExpenseClaims();
        GuardEmployeeAdvances();
        GuardSupplierAdvances();
        GuardDbs();
        GuardCompanyCards();
        if (ChangeTracker.Entries<FinancePeriodCarryVoucherRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinancePeriodCarryReversalRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Dönem devir ve ters devir fişleri değişmez; para hareketi değildir.");
        FinanceAuditEventTenantGuard.Validate(this, companyContext);

        if (ChangeTracker.Entries<FinanceOfficialInvoiceImportBatchRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceOfficialInvoiceImportApprovalRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceOfficialInvoiceImportCommandRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceOfficialInvoiceImportWorkDeliveryRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceOfficialInvoiceIdentityClaimRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Resmî fatura import kaynak, onay ve komut kayıtları append-only'dir.");
        }

        if (ChangeTracker.Entries<FinanceOfficialSalesInvoiceCommandRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceOfficialSalesInvoiceReservationRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Resmî satış faturası komut ve kimlik ayırma kayıtları append-only'dir.");
        }

        if (ChangeTracker.Entries<ExpensePaymentCommandRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Masraf ödemesi komut kayıtları append-only'dir.");
        }

        if (ChangeTracker.Entries<ReceiptRejectionRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Kasa tahsilatı ret kayıtları append-only'dir.");
        }

        if (ChangeTracker.Entries<ExpensePaymentRejectionRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Masraf ödemesi ret kayıtları append-only'dir.");
        }

        // FNS-D24: a committed transfer is the money fact of both legs; it and its receipt never change.
        if (ChangeTracker.Entries<CashTransferRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<CashTransferCommandRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            // FNS-D208/D213: the decision on a virman (and the rejection's reversal) is written once and never changes.
            || ChangeTracker.Entries<CashTransferDecisionRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Virman ve döviz bozdurma kayıtları ile komut kayıtları append-only'dir.");
        }

        foreach (var entry in ChangeTracker.Entries<IFinanceTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Finans kayıtları silinmez.");
            }
            GuardAllocationEconomicDates(entry.Entity);
            if (entry.Entity is FinanceInvoiceCancellationRow { EconomicDate: { } cancellationDate } && cancellationDate == default)
                throw new InvalidOperationException("Invoice cancellation economic date must be valid.");

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Finans kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Finans kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            if (entry.State == EntityState.Modified
                && entry.Entity is ReceiptDraftRow recordedReceipt
                && (int)entry.OriginalValues[nameof(ReceiptDraftRow.Stage)]! != ReceiptStages.Draft
                && !IsAllowedCashReceiptDecision(entry, recordedReceipt))
            {
                // FIN-T05a: a recorded source never changes again; its correction is a reversal (FIN-T06). FNS-D207: the one
                // exception is a pending cash receipt's single decision step by someone other than its recorder.
                throw new InvalidOperationException("Kesin kayda alınmış finans kaynağı değişmez.");
            }

            if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is FinancePartyBalanceAssignmentRow assignment
                    && assignment.Version != (long)entry.OriginalValues[nameof(FinancePartyBalanceAssignmentRow.Version)]! + 1)
                    throw new InvalidOperationException("Bakiye devir bağlantısı yalnız beklenen sürümü bir artırarak değişir.");
                if (entry.Entity is FinanceCreditMovementRow movement && !CreditMovementChangeAllowed(entry, movement))
                    throw new InvalidOperationException("Kredi hareketi yalnız ayrı kişinin kararı veya açık dönem ters kaydıyla değişir.");
                if (entry.Entity is FinanceCreditLimitRow limit && !CreditLimitChangeAllowed(entry, limit))
                    throw new InvalidOperationException("Kredi limiti yalnız ayrı kişinin kararı veya yeni onaylı kaynak sürümüyle değişir.");
                if (entry.Entity is ManualBankPaymentRow payment
                    && !IsAllowedManualBankPaymentTransition(entry, payment))
                {
                    throw new InvalidOperationException(
                        "Manuel banka ödemesi yalnız taslak, onay ve kesin kayıt geçişleriyle değişir.");
                }

                if (entry.Entity is ExpensePaymentRow expensePayment
                    && !IsAllowedExpensePaymentTransition(entry, expensePayment))
                {
                    throw new InvalidOperationException(
                        "Masraf ödemesi yalnız taslak, onay ve kesin kayıt geçişleriyle değişir.");
                }

                if (entry.Entity is BankAccountRow bankAccount
                    && !IsAllowedBankAccountTransition(entry, bankAccount))
                {
                    throw new InvalidOperationException(
                        "Banka hesabı yalnız ilk onay, bekleyen IBAN öneri/onay geçişi veya tek adımlı kod verme/değiştirmeyle değişir.");
                }

                if (entry.Entity is CashAccountRow cashAccount
                    && !IsAllowedCashAccountDecision(entry, cashAccount))
                {
                    throw new InvalidOperationException(
                        "Kasa hesabı yalnız açılış kararıyla veya pasife alma/yeniden etkinleştirme öneri ve kararıyla değişir.");
                }

                if (entry.Entity is PartyCreditLimitRow creditLimit
                    && !IsAllowedPartyCreditLimitTransition(entry, creditLimit))
                {
                    throw new InvalidOperationException(
                        "Kredi limiti kaydı yalnız öneri kararıyla veya yerine yenisi geçerek, sürümü bir artarak değişir.");
                }

                if (entry.Entity is PartyWorkingTermsRow workingTerms
                    && !IsAllowedPartyWorkingTermsTransition(entry, workingTerms))
                {
                    throw new InvalidOperationException(
                        "Çalışma şekli kaydı yalnız öneri kararıyla, yerine yenisi geçerek veya limit yazımının çitiyle değişir.");
                }

                if (entry.Entity is PartyCollateralRow collateral
                    && !IsAllowedPartyCollateralSupersede(entry, collateral))
                {
                    throw new InvalidOperationException(
                        "Teminat kaydı yalnız yerine yeni sürüm geçerek, sürümü bir artarak değişir.");
                }

                if (entry.Entity is OpeningBalanceRow openingBalance
                    && !IsAllowedOpeningBalanceDecision(entry, openingBalance))
                {
                    throw new InvalidOperationException(
                        "Açılış bakiyesi yalnız bekleyen öneriden bir kez, öneren dışındaki kişinin onay veya ret kararıyla ya da onaylı açılışın onaylı ters kaydıyla değişir.");
                }

                if (entry.Entity is OpeningBalanceReversalRow openingReversal
                    && !IsAllowedOpeningBalanceReversalDecision(entry, openingReversal))
                {
                    throw new InvalidOperationException(
                        "Açılış bakiyesi ters kaydı yalnız bekleyen öneriden bir kez, öneren dışındaki kişinin onay veya ret kararıyla değişir.");
                }

                if (entry.Entity is CreditAccountRow creditAccount
                    && !IsAllowedCreditAccountDecision(entry, creditAccount))
                {
                    throw new InvalidOperationException(
                        "Kredi hesabı yalnız bekleyen öneriden bir kez, öneren dışındaki kişinin onay veya ret kararıyla değişir.");
                }

                if (entry.Entity is FinanceAllocationRow allocation
                    && !IsAllowedAllocationRelease(entry, allocation))
                {
                    throw new InvalidOperationException(
                        "Finans dağıtımı yalnız aktif durumdan sürümlü serbest bırakma ile değişir.");
                }

                if (entry.Entity is FinancePaymentAllocationRow paymentAllocation
                    && !IsAllowedPaymentAllocationRelease(entry, paymentAllocation))
                {
                    throw new InvalidOperationException(
                        "Ödeme dağıtımı yalnız aktif durumdan sürümlü serbest bırakma ile değişir.");
                }

                if (entry.Entity is CustomerInstrumentAllocationRow instrumentAllocation
                    && !IsAllowedCustomerInstrumentAllocationRelease(entry, instrumentAllocation))
                {
                    throw new InvalidOperationException(
                        "Çek/senet ciro dağıtımı yalnız aktif durumdan sürümlü serbest bırakma ile değişir.");
                }

                if (entry.Entity is CustomerInstrumentRow instrument
                    && !IsAllowedCustomerInstrumentChange(entry, instrument))
                {
                    throw new InvalidOperationException(
                        "Müşteri çeki/senedi yalnız izinli bir durum adımıyla, sürümü bir artarak değişir.");
                }

                if (entry.Entity is GivenInstrumentRow givenInstrument
                    && !IsAllowedGivenInstrumentChange(entry, givenInstrument))
                {
                    throw new InvalidOperationException(
                        "Verilen çek/senet yalnız karara bağlı bir durum adımıyla, sürümü bir artarak değişir.");
                }

                if (entry.Entity is FinanceOfficialSalesInvoiceRow officialSalesInvoice
                    && !IsAllowedOfficialSalesInvoiceDecision(entry, officialSalesInvoice))
                {
                    // FNS-D20 + FNS-D39: the only change is one step out of PendingApproval: Approved or Rejected by
                    // a different actor, or Withdrawn by the recorder; a decided record never changes again.
                    throw new InvalidOperationException(
                        "Resmî satış faturası kaydı yalnız bekleyen durumdan bir kez onay, ret veya geri çekme ile değişir.");
                }

                if (entry.Entity is FinanceBankStatementImportRow statementImport
                    && (entry.State != EntityState.Modified
                        || entry.Property(nameof(FinanceBankStatementImportRow.State)).OriginalValue is not FinanceBankStatementImportStates.Reserved
                        || statementImport.State != FinanceBankStatementImportStates.Parsed
                        || entry.Property(nameof(FinanceBankStatementImportRow.Version)).OriginalValue is not long previousVersion
                        || statementImport.Version != previousVersion + 1))
                {
                    // WP12: an import changes once, Reserved -> Parsed with one version step; a parsed import never changes.
                    throw new InvalidOperationException("Banka ekstresi içe alma kaydı yalnız bir kez, dosya okunduğunda değişir.");
                }

                if (entry.Entity is FinanceBankStatementMatchRow statementMatch
                    && (entry.State != EntityState.Modified
                        || entry.Property(nameof(FinanceBankStatementMatchRow.ReversalId)).OriginalValue is not null
                        || statementMatch.ReversalId is null
                        || entry.Property(nameof(FinanceBankStatementMatchRow.Version)).OriginalValue is not 1L
                        || statementMatch.Version != 2))
                {
                    // FNS-D113: a confirmed match is never deleted; it changes once, when its reversal record is linked.
                    throw new InvalidOperationException("Banka ekstresi eşleşmesi silinmez; yalnız bir kez ters kayıtla geri alınır.");
                }

                string[] allowed = entry.Entity switch
                {
                    // FNS-D113: only the link to the reversal record; the match itself never changes.
                    FinanceBankStatementMatchRow => [nameof(FinanceBankStatementMatchRow.ReversalId)],
                    // WP12: only the parse result; the account, format and bank key never change. Lines are append-only.
                    FinanceBankStatementImportRow =>
                    [
                        nameof(FinanceBankStatementImportRow.State), nameof(FinanceBankStatementImportRow.DocumentId),
                        nameof(FinanceBankStatementImportRow.DocumentVersion), nameof(FinanceBankStatementImportRow.DocumentSha256),
                        nameof(FinanceBankStatementImportRow.CsvMappingProfileId),
                        nameof(FinanceBankStatementImportRow.CsvMappingProfileVersion),
                        nameof(FinanceBankStatementImportRow.LineCount), nameof(FinanceBankStatementImportRow.DuplicateLineCount),
                        nameof(FinanceBankStatementImportRow.FirstTransactionOn),
                        nameof(FinanceBankStatementImportRow.LastTransactionOn),
                        nameof(FinanceBankStatementImportRow.ParsedBy), nameof(FinanceBankStatementImportRow.ParsedAtUtc),
                    ],
                    FinanceCreditLimitRow => [nameof(FinanceCreditLimitRow.Status), nameof(FinanceCreditLimitRow.DecidedBy),
                        nameof(FinanceCreditLimitRow.DecidedAtUtc), nameof(FinanceCreditLimitRow.RejectionReason)],
                    FinanceCreditMovementRow => [nameof(FinanceCreditMovementRow.Status), nameof(FinanceCreditMovementRow.DecidedBy),
                        nameof(FinanceCreditMovementRow.DecidedAtUtc), nameof(FinanceCreditMovementRow.RejectionReason), nameof(FinanceCreditMovementRow.ReversedByMovementId)],
                    FinanceOfficialSalesInvoiceRow =>
                    [
                        nameof(FinanceOfficialSalesInvoiceRow.Status), nameof(FinanceOfficialSalesInvoiceRow.ApprovedBy),
                        nameof(FinanceOfficialSalesInvoiceRow.ApprovedAtUtc),
                        nameof(FinanceOfficialSalesInvoiceRow.RejectedBy),
                        nameof(FinanceOfficialSalesInvoiceRow.RejectedAtUtc),
                        nameof(FinanceOfficialSalesInvoiceRow.RejectionReason),
                        nameof(FinanceOfficialSalesInvoiceRow.WithdrawnBy),
                        nameof(FinanceOfficialSalesInvoiceRow.WithdrawnAtUtc),
                    ],
                    ReceiptDraftRow =>
                    [
                        nameof(ReceiptDraftRow.DocumentNumber), nameof(ReceiptDraftRow.DocumentNumberFormatVersion),
                        nameof(ReceiptDraftRow.PartyId), nameof(ReceiptDraftRow.CompanyAccountId),
                        nameof(ReceiptDraftRow.TreasuryAccountId), nameof(ReceiptDraftRow.CurrencyId),
                        nameof(ReceiptDraftRow.AmountText), nameof(ReceiptDraftRow.ProfileId),
                        nameof(ReceiptDraftRow.ProfileVersion), nameof(ReceiptDraftRow.OccurredOn),
                        nameof(ReceiptDraftRow.ValueOn), nameof(ReceiptDraftRow.BankReference),
                        nameof(ReceiptDraftRow.Description), nameof(ReceiptDraftRow.UpdatedAtUtc),
                        nameof(ReceiptDraftRow.UpdatedBy), nameof(ReceiptDraftRow.Stage),
                        nameof(ReceiptDraftRow.RecordedAtUtc), nameof(ReceiptDraftRow.RecordedBy),
                        nameof(ReceiptDraftRow.PosCommissionAmountText), nameof(ReceiptDraftRow.PosBankNetAmountText),
                        nameof(ReceiptDraftRow.PosCommissionBearer), nameof(ReceiptDraftRow.TreasuryKind),
                        nameof(ReceiptDraftRow.ApprovalStatus), nameof(ReceiptDraftRow.ApprovedBy),
                        nameof(ReceiptDraftRow.ApprovedAtUtc), nameof(ReceiptDraftRow.AdvanceAmountText),
                        nameof(ReceiptDraftRow.Purpose), nameof(ReceiptDraftRow.RefundsAdvanceId),
                        nameof(ReceiptDraftRow.RefundsReturnId),
                        nameof(ReceiptDraftRow.PurposeChosenBy), nameof(ReceiptDraftRow.ConfirmedOpenAdvanceText),
                    ],
                    // Initial approval, D4's two-step IBAN transition and YOL-D118's one-step code; the state-aware
                    // guard above prevents these columns from becoming general-purpose mutable fields.
                    BankAccountRow =>
                    [
                        nameof(BankAccountRow.Status), nameof(BankAccountRow.ApprovedBy),
                        nameof(BankAccountRow.ApprovedAtUtc), nameof(BankAccountRow.UpdatedAtUtc),
                        nameof(BankAccountRow.Iban), nameof(BankAccountRow.PendingIban),
                        nameof(BankAccountRow.PendingIbanProposedBy),
                        nameof(BankAccountRow.PendingIbanProposedAtUtc),
                        nameof(BankAccountRow.PendingIbanReason),
                        nameof(BankAccountRow.Code),
                    ],
                    // API-30: the opening decision or one step of a passivation/reactivation; the state-aware
                    // guard above admits only those transitions.
                    CashAccountRow =>
                    [
                        nameof(CashAccountRow.Status), nameof(CashAccountRow.DecidedBy),
                        nameof(CashAccountRow.DecidedAtUtc), nameof(CashAccountRow.RejectionReason),
                        nameof(CashAccountRow.ChangeKind), nameof(CashAccountRow.ChangeStatus),
                        nameof(CashAccountRow.ChangeProposedBy), nameof(CashAccountRow.ChangeProposedAtUtc),
                        nameof(CashAccountRow.ChangeDecidedBy), nameof(CashAccountRow.ChangeDecidedAtUtc),
                        nameof(CashAccountRow.ChangeRejectionReason),
                        nameof(CashAccountRow.UpdatedAtUtc),
                    ],
                    // API-85a: a proposal's decision, or a record superseded by a newer one; the state-aware guard
                    // above admits only those steps. The limit itself (kind, currency, amount) never changes.
                    PartyCreditLimitRow =>
                    [
                        nameof(PartyCreditLimitRow.Status), nameof(PartyCreditLimitRow.DecidedBy),
                        nameof(PartyCreditLimitRow.DecidedAtUtc), nameof(PartyCreditLimitRow.RejectionReason),
                        nameof(PartyCreditLimitRow.AccountRevision), nameof(PartyCreditLimitRow.SupersededAtUtc),
                        nameof(PartyCreditLimitRow.UpdatedAtUtc),
                    ],
                    // Peşin müşteri kuralı (22 Aralık 2026): a proposal's decision or a supersession (the state-aware guard
                    // above admits only those steps, and the limit write's fence bump, a concurrency token). The terms, the
                    // source and the reason never change.
                    PartyWorkingTermsRow =>
                    [
                        nameof(PartyWorkingTermsRow.Status), nameof(PartyWorkingTermsRow.DecidedBy),
                        nameof(PartyWorkingTermsRow.DecidedAtUtc), nameof(PartyWorkingTermsRow.RejectionReason),
                        nameof(PartyWorkingTermsRow.AccountRevision), nameof(PartyWorkingTermsRow.SupersededAtUtc),
                        nameof(PartyWorkingTermsRow.UpdatedAtUtc),
                    ],
                    // YOL-D76: a credit limit opening batch changes only by its one decision and its application outcome (the
                    // version moves under its concurrency token); a line only by its release (rejection or YOL-D55 exclusion).
                    // The file's values never change; a command record is append-only (no entry here).
                    FinanceCreditLimitOpeningBatchRow =>
                    [
                        nameof(FinanceCreditLimitOpeningBatchRow.Status), nameof(FinanceCreditLimitOpeningBatchRow.DecidedBy),
                        nameof(FinanceCreditLimitOpeningBatchRow.DecidedAtUtc), nameof(FinanceCreditLimitOpeningBatchRow.DecisionReason),
                        nameof(FinanceCreditLimitOpeningBatchRow.ApplyFailureCode),
                    ],
                    FinanceCreditLimitOpeningBatchLineRow => [nameof(FinanceCreditLimitOpeningBatchLineRow.Released)],
                    // P2-e: the open item opening batch changes only by its one decision (with its admission receipt) and its
                    // application outcome; a line only by its release. A command record is append-only (no entry here).
                    FinanceOpenItemOpeningBatchRow =>
                    [
                        nameof(FinanceOpenItemOpeningBatchRow.Status), nameof(FinanceOpenItemOpeningBatchRow.DecidedBy),
                        nameof(FinanceOpenItemOpeningBatchRow.DecidedAtUtc), nameof(FinanceOpenItemOpeningBatchRow.DecisionReason),
                        nameof(FinanceOpenItemOpeningBatchRow.ReceiptId), nameof(FinanceOpenItemOpeningBatchRow.ApplyFailureCode),
                    ],
                    // kural + YOL-D264 item 3: and by the late-day decision it was recorded with (who, when, why).
                    FinanceOpenItemOpeningBatchLineRow =>
                    [
                        nameof(FinanceOpenItemOpeningBatchLineRow.Released), nameof(FinanceOpenItemOpeningBatchLineRow.LateAcceptedBy),
                        nameof(FinanceOpenItemOpeningBatchLineRow.LateAcceptedAtUtc),
                        nameof(FinanceOpenItemOpeningBatchLineRow.LateAcceptanceReason),
                        nameof(FinanceOpenItemOpeningBatchLineRow.ExcludedReason),
                        nameof(FinanceOpenItemOpeningBatchLineRow.ExcludedBy), nameof(FinanceOpenItemOpeningBatchLineRow.ExcludedAtUtc),
                    ],
                    // P2-f2: the instrument opening batch likewise (its one decision and its application outcome); a line
                    // only by its release. A command record is append-only (no entry here).
                    FinanceInstrumentOpeningBatchRow =>
                    [
                        nameof(FinanceInstrumentOpeningBatchRow.Status), nameof(FinanceInstrumentOpeningBatchRow.DecidedBy),
                        nameof(FinanceInstrumentOpeningBatchRow.DecidedAtUtc),
                        nameof(FinanceInstrumentOpeningBatchRow.DecisionReason),
                        nameof(FinanceInstrumentOpeningBatchRow.ApplyFailureCode),
                    ],
                    FinanceInstrumentOpeningBatchLineRow =>
                    [
                        nameof(FinanceInstrumentOpeningBatchLineRow.Released), nameof(FinanceInstrumentOpeningBatchLineRow.LateAcceptedBy),
                        nameof(FinanceInstrumentOpeningBatchLineRow.LateAcceptedAtUtc),
                        nameof(FinanceInstrumentOpeningBatchLineRow.LateAcceptanceReason),
                        nameof(FinanceInstrumentOpeningBatchLineRow.ExcludedReason),
                        nameof(FinanceInstrumentOpeningBatchLineRow.ExcludedBy), nameof(FinanceInstrumentOpeningBatchLineRow.ExcludedAtUtc),
                    ],
                    // Q-04 B: the cash/bank opening batch likewise (its one decision and its application outcome); a line
                    // only by its release. A command record is append-only (no entry here).
                    FinanceTreasuryOpeningBatchRow =>
                    [
                        nameof(FinanceTreasuryOpeningBatchRow.Status), nameof(FinanceTreasuryOpeningBatchRow.DecidedBy),
                        nameof(FinanceTreasuryOpeningBatchRow.DecidedAtUtc),
                        nameof(FinanceTreasuryOpeningBatchRow.DecisionReason),
                        nameof(FinanceTreasuryOpeningBatchRow.ApplyFailureCode),
                    ],
                    FinanceTreasuryOpeningBatchLineRow => [nameof(FinanceTreasuryOpeningBatchLineRow.Released)],
                    // FIN-S9 (FNS-D23): only the one decision (and FNS-D85's reversed mark); the opening's values never
                    // change. A movement is append-only (no entry here).
                    OpeningBalanceRow =>
                    [
                        nameof(OpeningBalanceRow.Status), nameof(OpeningBalanceRow.DecidedBy),
                        nameof(OpeningBalanceRow.DecidedAtUtc), nameof(OpeningBalanceRow.RejectionReason),
                        nameof(OpeningBalanceRow.UpdatedAtUtc),
                    ],
                    OpeningBalanceReversalRow =>
                    [
                        nameof(OpeningBalanceReversalRow.Status), nameof(OpeningBalanceReversalRow.DecidedBy),
                        nameof(OpeningBalanceReversalRow.DecidedAtUtc),
                        nameof(OpeningBalanceReversalRow.RejectionReason),
                        nameof(OpeningBalanceReversalRow.UpdatedAtUtc),
                    ],
                    // FIN-SC47 (FNS-D88): only the one decision; the account's values and its imported plan never
                    // change (an installment line is append-only: no entry here).
                    CreditAccountRow =>
                    [
                        nameof(CreditAccountRow.Status), nameof(CreditAccountRow.DecidedBy),
                        nameof(CreditAccountRow.DecidedAtUtc), nameof(CreditAccountRow.RejectionReason),
                        nameof(CreditAccountRow.UpdatedAtUtc),
                    ],
                    // API-85b: only a revision superseded by a newer one; the collateral's values never change.
                    PartyCollateralRow =>
                    [
                        nameof(PartyCollateralRow.Status), nameof(PartyCollateralRow.SupersededAtUtc),
                        nameof(PartyCollateralRow.UpdatedAtUtc),
                    ],
                    ReversalProposalRow =>
                    [
                        nameof(ReversalProposalRow.Status), nameof(ReversalProposalRow.DecidedBy),
                        nameof(ReversalProposalRow.DecidedAtUtc), nameof(ReversalProposalRow.DecisionReason),
                        nameof(ReversalProposalRow.ReversalSourceId),
                    ],
                    // API-23: only the decision; the reversal event itself is append-only (no entry here).
                    PaymentReversalProposalRow =>
                    [
                        nameof(PaymentReversalProposalRow.Status), nameof(PaymentReversalProposalRow.DecidedBy),
                        nameof(PaymentReversalProposalRow.DecidedAtUtc),
                        nameof(PaymentReversalProposalRow.DecisionReason),
                        nameof(PaymentReversalProposalRow.ReversalEventId),
                    ],
                    ExpensePaymentRow =>
                    [
                        nameof(ExpensePaymentRow.DocumentNumber), nameof(ExpensePaymentRow.DocumentNumberFormatVersion),
                        nameof(ExpensePaymentRow.SourceKind), nameof(ExpensePaymentRow.TreasuryAccountId),
                        nameof(ExpensePaymentRow.ExpenseItemId), nameof(ExpensePaymentRow.CurrencyId),
                        nameof(ExpensePaymentRow.AmountText), nameof(ExpensePaymentRow.ProfileId),
                        nameof(ExpensePaymentRow.ProfileVersion), nameof(ExpensePaymentRow.OccurredOn),
                        nameof(ExpensePaymentRow.ValueOn), nameof(ExpensePaymentRow.Reference),
                        nameof(ExpensePaymentRow.Description), nameof(ExpensePaymentRow.Status),
                        nameof(ExpensePaymentRow.PreparedBy), nameof(ExpensePaymentRow.PreparedAtUtc),
                        nameof(ExpensePaymentRow.ApprovedBy), nameof(ExpensePaymentRow.ApprovedAtUtc),
                        nameof(ExpensePaymentRow.RecordedBy), nameof(ExpensePaymentRow.RecordedAtUtc),
                        nameof(ExpensePaymentRow.PaymentConfirmed), nameof(ExpensePaymentRow.RecordApproval),
                    ],
                    ManualBankPaymentRow =>
                    [
                        nameof(ManualBankPaymentRow.DocumentNumber), nameof(ManualBankPaymentRow.DocumentNumberFormatVersion),
                        nameof(ManualBankPaymentRow.PartyId), nameof(ManualBankPaymentRow.CompanyAccountId),
                        nameof(ManualBankPaymentRow.TreasuryAccountId), nameof(ManualBankPaymentRow.CurrencyId),
                        nameof(ManualBankPaymentRow.AmountText), nameof(ManualBankPaymentRow.ProfileId),
                        nameof(ManualBankPaymentRow.ProfileVersion), nameof(ManualBankPaymentRow.OccurredOn),
                        nameof(ManualBankPaymentRow.ValueOn), nameof(ManualBankPaymentRow.BankReference),
                        nameof(ManualBankPaymentRow.Description), nameof(ManualBankPaymentRow.LinkedDocumentId),
                        nameof(ManualBankPaymentRow.LinkedDocumentVersion), nameof(ManualBankPaymentRow.Status),
                        nameof(ManualBankPaymentRow.PreparedBy), nameof(ManualBankPaymentRow.PreparedAtUtc),
                        nameof(ManualBankPaymentRow.ApprovedBy), nameof(ManualBankPaymentRow.ApprovedAtUtc),
                        nameof(ManualBankPaymentRow.RecordedBy), nameof(ManualBankPaymentRow.RecordedAtUtc),
                        nameof(ManualBankPaymentRow.BankResultConfirmed), nameof(ManualBankPaymentRow.AdvanceAmountText),
                        nameof(ManualBankPaymentRow.ClosedBy), nameof(ManualBankPaymentRow.ClosedAtUtc),
                        nameof(ManualBankPaymentRow.ClosedReason),
                    ],
                    FinanceAllocationRow =>
                    [
                        nameof(FinanceAllocationRow.Status), nameof(FinanceAllocationRow.ReleasedBy),
                        nameof(FinanceAllocationRow.ReleasedAtUtc), nameof(FinanceAllocationRow.ReleaseEconomicDate), nameof(FinanceAllocationRow.ReleaseCancellationId), nameof(FinanceAllocationRow.ReleaseReason),
                        // FNS-D150: the advance part is written once, when the allocation is made (not changed later).
                    ],
                    FinancePaymentAllocationRow =>
                    [
                        nameof(FinancePaymentAllocationRow.Status), nameof(FinancePaymentAllocationRow.ReleasedBy),
                        nameof(FinancePaymentAllocationRow.ReleasedAtUtc), nameof(FinancePaymentAllocationRow.ReleaseEconomicDate), nameof(FinancePaymentAllocationRow.ReleaseCancellationId),
                        nameof(FinancePaymentAllocationRow.ReleaseReason),
                    ],
                    FinancePaymentAllocationStateRow =>
                    [
                        nameof(FinancePaymentAllocationStateRow.UnallocatedAmountText),
                        nameof(FinancePaymentAllocationStateRow.UpdatedBy),
                        nameof(FinancePaymentAllocationStateRow.UpdatedAtUtc),
                    ],
                    FinancePartyBalanceAssignmentRow =>
                    [
                        nameof(FinancePartyBalanceAssignmentRow.AvailableAmountText),
                        nameof(FinancePartyBalanceAssignmentRow.LastTransferId),
                    ],
                    FinanceOpenItemRow =>
                    [
                        nameof(FinanceOpenItemRow.OutstandingAmountText), nameof(FinanceOpenItemRow.Status),
                        nameof(FinanceOpenItemRow.UpdatedBy), nameof(FinanceOpenItemRow.UpdatedAtUtc),
                    ],
                    FinanceSourceAllocationStateRow =>
                    [
                        nameof(FinanceSourceAllocationStateRow.UnallocatedAmountText),
                        nameof(FinanceSourceAllocationStateRow.UpdatedBy),
                        nameof(FinanceSourceAllocationStateRow.UpdatedAtUtc),
                    ],
                    // F-019: only the running total of an invoice's accepted returns and its update stamp; the credit
                    // and its reductions are append-only (no entry here).
                    FinanceCustomerReturnInvoiceStateRow =>
                    [
                        nameof(FinanceCustomerReturnInvoiceStateRow.ReturnedAmountText),
                        nameof(FinanceCustomerReturnInvoiceStateRow.UpdatedBy),
                        nameof(FinanceCustomerReturnInvoiceStateRow.UpdatedAtUtc),
                    ],
                    // DEC-FIN-016: the facts never change; only the status step and its bank / collection trace. The
                    // state-aware guard above admits only an allowed step. A movement is append-only (no entry here).
                    CustomerInstrumentRow =>
                    [
                        nameof(CustomerInstrumentRow.Status), nameof(CustomerInstrumentRow.TreasuryAccountId),
                        nameof(CustomerInstrumentRow.CollectionSourceId), nameof(CustomerInstrumentRow.StatusChangedOn),
                        nameof(CustomerInstrumentRow.EndorseePartyId), nameof(CustomerInstrumentRow.EndorseeCompanyAccountId),
                        nameof(CustomerInstrumentRow.UpdatedBy), nameof(CustomerInstrumentRow.UpdatedAtUtc),
                    ],
                    // FX-F: an offset's facts never change; only its single decision (approve or reject) is written.
                    FinancePartyOffsetRow =>
                    [
                        nameof(FinancePartyOffsetRow.Status), nameof(FinancePartyOffsetRow.DecidedBy),
                        nameof(FinancePartyOffsetRow.DecidedAtUtc), nameof(FinancePartyOffsetRow.DecisionReason),
                    ],
                    // FNS-D201: a DBS line changes only its limit or closes; a proposal only its single decision; an
                    // assignment only its single closure (settled by an allocation or cancelled with a reason).
                    FinanceDbsLineRow =>
                    [
                        nameof(FinanceDbsLineRow.LimitAmountText), nameof(FinanceDbsLineRow.Status),
                        nameof(FinanceDbsLineRow.UpdatedBy), nameof(FinanceDbsLineRow.UpdatedAtUtc),
                    ],
                    FinanceDbsProposalRow =>
                    [
                        nameof(FinanceDbsProposalRow.Status), nameof(FinanceDbsProposalRow.DecidedBy),
                        nameof(FinanceDbsProposalRow.DecidedAtUtc), nameof(FinanceDbsProposalRow.DecisionReason),
                    ],
                    // FNS-D201 (E-42): a card changes only its limit or closes; a proposal only its single decision; a spend
                    // joins one statement or is cancelled; a statement only steps its version when a payment links.
                    FinanceCompanyCardRow =>
                    [
                        nameof(FinanceCompanyCardRow.LimitAmountText), nameof(FinanceCompanyCardRow.Status),
                        nameof(FinanceCompanyCardRow.UpdatedBy), nameof(FinanceCompanyCardRow.UpdatedAtUtc),
                    ],
                    // FNS-D310: a proposed late ledger day never changes; only its single decision is written (the key and the
                    // correlation of that decision with it). A decided row cannot be decided again: the service and the version.
                    FinanceOpeningLateLedgerDecisionRow =>
                    [
                        nameof(FinanceOpeningLateLedgerDecisionRow.Status), nameof(FinanceOpeningLateLedgerDecisionRow.DecidedBy),
                        nameof(FinanceOpeningLateLedgerDecisionRow.DecidedAtUtc),
                        nameof(FinanceOpeningLateLedgerDecisionRow.DecisionReason),
                        nameof(FinanceOpeningLateLedgerDecisionRow.DecideKeyHash),
                        nameof(FinanceOpeningLateLedgerDecisionRow.DecidePayloadHash),
                        nameof(FinanceOpeningLateLedgerDecisionRow.DecideCorrelationId),
                    ],
                    FinanceCompanyCardProposalRow =>
                    [
                        nameof(FinanceCompanyCardProposalRow.Status), nameof(FinanceCompanyCardProposalRow.DecidedBy),
                        nameof(FinanceCompanyCardProposalRow.DecidedAtUtc), nameof(FinanceCompanyCardProposalRow.DecisionReason),
                    ],
                    FinanceCompanyCardSpendRow =>
                    [
                        nameof(FinanceCompanyCardSpendRow.StatementId), nameof(FinanceCompanyCardSpendRow.Status),
                        nameof(FinanceCompanyCardSpendRow.CancelReason), nameof(FinanceCompanyCardSpendRow.ClosedBy),
                        nameof(FinanceCompanyCardSpendRow.ClosedAtUtc), nameof(FinanceCompanyCardSpendRow.CancelledOn),
                    ],
                    FinanceCompanyCardStatementRow =>
                    [
                        nameof(FinanceCompanyCardStatementRow.LastPaymentBy), nameof(FinanceCompanyCardStatementRow.LastPaymentAtUtc),
                    ],
                    FinanceDbsAssignmentRow =>
                    [
                        nameof(FinanceDbsAssignmentRow.Status), nameof(FinanceDbsAssignmentRow.SettlementAllocationId),
                        nameof(FinanceDbsAssignmentRow.CancelReason), nameof(FinanceDbsAssignmentRow.ClosedBy),
                        nameof(FinanceDbsAssignmentRow.ClosedAtUtc),
                    ],
                    // AG-043: a proposal's facts never change; only its single decision is written.
                    SupplierAdvanceOffsetProposalRow =>
                    [
                        nameof(SupplierAdvanceOffsetProposalRow.Status), nameof(SupplierAdvanceOffsetProposalRow.ApprovedAmountText),
                        nameof(SupplierAdvanceOffsetProposalRow.AllocationId), nameof(SupplierAdvanceOffsetProposalRow.DecidedBy),
                        nameof(SupplierAdvanceOffsetProposalRow.DecidedAtUtc), nameof(SupplierAdvanceOffsetProposalRow.DecisionReason),
                    ],
                    // FX-F3: a reversal's facts never change; only its single decision is written.
                    FinancePartyOffsetReversalRow =>
                    [
                        nameof(FinancePartyOffsetReversalRow.Status), nameof(FinancePartyOffsetReversalRow.DecidedBy),
                        nameof(FinancePartyOffsetReversalRow.DecidedAtUtc), nameof(FinancePartyOffsetReversalRow.DecisionReason),
                    ],
                    // P2-f1c: an endorsement allocation is only released (the guard above admits one version step).
                    CustomerInstrumentAllocationRow =>
                    [
                        nameof(CustomerInstrumentAllocationRow.Status), nameof(CustomerInstrumentAllocationRow.ReleaseKind),
                        nameof(CustomerInstrumentAllocationRow.ReleasedBy), nameof(CustomerInstrumentAllocationRow.ReleasedAtUtc),
                        nameof(CustomerInstrumentAllocationRow.ReleaseReason),
                        nameof(CustomerInstrumentAllocationRow.ReleaseEconomicDate),
                        nameof(CustomerInstrumentAllocationRow.ReleaseCancellationId),
                    ],
                    CustomerInstrumentAllocationStateRow =>
                    [
                        nameof(CustomerInstrumentAllocationStateRow.UnallocatedAmountText),
                        nameof(CustomerInstrumentAllocationStateRow.UpdatedBy),
                        nameof(CustomerInstrumentAllocationStateRow.UpdatedAtUtc),
                    ],
                    // P2-f1b: the facts never change; only the decided status step. Movements are append-only.
                    GivenInstrumentRow =>
                    [
                        nameof(GivenInstrumentRow.Status), nameof(GivenInstrumentRow.StatusChangedOn),
                        nameof(GivenInstrumentRow.UpdatedBy), nameof(GivenInstrumentRow.UpdatedAtUtc),
                    ],
                    // İP-15: a claim changes only by its own guarded step (GuardExpenseClaims); lines and commands are
                    // append-only (no entry here).
                    FinanceExpenseClaimRow =>
                    [
                        nameof(FinanceExpenseClaimRow.Version), nameof(FinanceExpenseClaimRow.LinesRevision),
                        nameof(FinanceExpenseClaimRow.EmployeeUserId), nameof(FinanceExpenseClaimRow.CurrencyId),
                        nameof(FinanceExpenseClaimRow.Description), nameof(FinanceExpenseClaimRow.Status),
                        nameof(FinanceExpenseClaimRow.TotalText), nameof(FinanceExpenseClaimRow.LastSavedBy),
                        nameof(FinanceExpenseClaimRow.LastSavedAtUtc), nameof(FinanceExpenseClaimRow.SubmittedBy),
                        nameof(FinanceExpenseClaimRow.SubmittedAtUtc), nameof(FinanceExpenseClaimRow.WithdrawnBy),
                        nameof(FinanceExpenseClaimRow.WithdrawnAtUtc), nameof(FinanceExpenseClaimRow.WithdrawReason),
                        nameof(FinanceExpenseClaimRow.FirstApprovedBy), nameof(FinanceExpenseClaimRow.FirstApprovedAtUtc),
                        nameof(FinanceExpenseClaimRow.ApprovedBy), nameof(FinanceExpenseClaimRow.ApprovedAtUtc),
                        nameof(FinanceExpenseClaimRow.RejectedBy), nameof(FinanceExpenseClaimRow.RejectedAtUtc),
                        nameof(FinanceExpenseClaimRow.RejectionReason), nameof(FinanceExpenseClaimRow.ApprovalPolicyId),
                        nameof(FinanceExpenseClaimRow.ApprovalPolicyVersion),
                    ],
                    // İP-15 3b-2: an advance changes only by its own guarded step (GuardEmployeeAdvances); commands are
                    // append-only (no entry here).
                    FinanceEmployeeAdvanceRow =>
                    [
                        nameof(FinanceEmployeeAdvanceRow.Version), nameof(FinanceEmployeeAdvanceRow.EmployeeUserId),
                        nameof(FinanceEmployeeAdvanceRow.CurrencyId), nameof(FinanceEmployeeAdvanceRow.AmountText),
                        nameof(FinanceEmployeeAdvanceRow.RemainingText), nameof(FinanceEmployeeAdvanceRow.Description),
                        nameof(FinanceEmployeeAdvanceRow.Status), nameof(FinanceEmployeeAdvanceRow.LastSavedBy),
                        nameof(FinanceEmployeeAdvanceRow.LastSavedAtUtc), nameof(FinanceEmployeeAdvanceRow.ApprovedBy),
                        nameof(FinanceEmployeeAdvanceRow.ApprovedAtUtc), nameof(FinanceEmployeeAdvanceRow.ApprovedOn),
                        nameof(FinanceEmployeeAdvanceRow.DueOn), nameof(FinanceEmployeeAdvanceRow.PolicyVersion),
                        nameof(FinanceEmployeeAdvanceRow.PolicyLimitText), nameof(FinanceEmployeeAdvanceRow.PolicyOpenDays),
                        nameof(FinanceEmployeeAdvanceRow.OpenBalanceAtApprovalText), nameof(FinanceEmployeeAdvanceRow.WithdrawnBy),
                        nameof(FinanceEmployeeAdvanceRow.WithdrawnAtUtc), nameof(FinanceEmployeeAdvanceRow.WithdrawReason),
                        // FNS-D252: the cancellation of an approved, unpaid advance.
                        nameof(FinanceEmployeeAdvanceRow.CancelledBy), nameof(FinanceEmployeeAdvanceRow.CancelledAtUtc),
                        nameof(FinanceEmployeeAdvanceRow.CancelReason),
                    ],
                    // FNS-D142: a claim cash payment records its one decision (GuardEmployeeAdvances); facts never change.
                    FinanceExpenseClaimCashPaymentRow =>
                    [
                        nameof(FinanceExpenseClaimCashPaymentRow.Version), nameof(FinanceExpenseClaimCashPaymentRow.Status),
                        nameof(FinanceExpenseClaimCashPaymentRow.DecidedBy), nameof(FinanceExpenseClaimCashPaymentRow.DecidedAtUtc),
                        nameof(FinanceExpenseClaimCashPaymentRow.RejectionReason), nameof(FinanceExpenseClaimCashPaymentRow.ReversalOn),
                        // FNS-D249: the rejection's receivable day (no reversal).
                        nameof(FinanceExpenseClaimCashPaymentRow.ReceivableOn),
                    ],
                    // İP-15 3b-2 c: a movement records its one decision (GuardEmployeeAdvances); facts never change.
                    FinanceEmployeeAdvanceMovementRow =>
                    [
                        nameof(FinanceEmployeeAdvanceMovementRow.Version), nameof(FinanceEmployeeAdvanceMovementRow.Status),
                        nameof(FinanceEmployeeAdvanceMovementRow.DecidedBy), nameof(FinanceEmployeeAdvanceMovementRow.DecidedAtUtc),
                        nameof(FinanceEmployeeAdvanceMovementRow.RejectionReason), nameof(FinanceEmployeeAdvanceMovementRow.ReversalOn),
                        // FNS-D252: the reversal of an approved payment from the wrong account.
                        nameof(FinanceEmployeeAdvanceMovementRow.ReversedBy), nameof(FinanceEmployeeAdvanceMovementRow.ReversedAtUtc),
                        nameof(FinanceEmployeeAdvanceMovementRow.ReversalReason),
                        // FNS-D284: the rejection day of a bank payment whose money stayed with the employee.
                        nameof(FinanceEmployeeAdvanceMovementRow.MoneyKeptOn),
                    ],
                    // S02: a bank confirmation records its one decision, its reuse opening or its revocation (GuardBankConfirmations).
                    FinanceBankConfirmationRow =>
                    [
                        nameof(FinanceBankConfirmationRow.Version), nameof(FinanceBankConfirmationRow.Status),
                        nameof(FinanceBankConfirmationRow.ReuseOpened), nameof(FinanceBankConfirmationRow.ReuseReason),
                        nameof(FinanceBankConfirmationRow.ReuseOpenedBy), nameof(FinanceBankConfirmationRow.DecidedBy),
                        nameof(FinanceBankConfirmationRow.DecidedAtUtc), nameof(FinanceBankConfirmationRow.RejectionReason),
                        // inceleme: a revocation keeps who revoked it and when.
                        nameof(FinanceBankConfirmationRow.RevokedBy), nameof(FinanceBankConfirmationRow.RevokedAtUtc),
                    ],
                    _ => [],
                };
                var changed = entry.Properties
                    .Where(property => property.IsModified && !property.Metadata.IsConcurrencyToken)
                    .Select(property => property.Metadata.Name)
                    .Where(name => !allowed.Contains(name))
                    .ToArray();
                if (changed.Length > 0 || allowed.Length == 0)
                {
                    throw new InvalidOperationException(
                        "Finans kaydının yalnız izinli alanı değişir; komut kayıtları değişmez.");
                }
            }
        }
    }

    private static bool IsAllowedOfficialSalesInvoiceDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        FinanceOfficialSalesInvoiceRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.Version)]!;
        if (originalStatus != (int)FinanceOfficialSalesInvoiceStatusV1.PendingApproval
            || current.Version != originalVersion + 1
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.ApprovedBy)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.ApprovedAtUtc)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.RejectedBy)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.RejectedAtUtc)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.RejectionReason)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.WithdrawnBy)] is not null
            || entry.OriginalValues[nameof(FinanceOfficialSalesInvoiceRow.WithdrawnAtUtc)] is not null)
        {
            return false;
        }

        var noRejection = current.RejectedBy is null && current.RejectedAtUtc is null
                          && current.RejectionReason is null;
        var noWithdrawal = current.WithdrawnBy is null && current.WithdrawnAtUtc is null;
        var noApproval = current.ApprovedBy is null && current.ApprovedAtUtc is null;
        return current.Status switch
        {
            (int)FinanceOfficialSalesInvoiceStatusV1.Approved =>
                noRejection && noWithdrawal
                && !string.IsNullOrWhiteSpace(current.ApprovedBy)
                && !string.Equals(current.ApprovedBy, current.RecordedBy, StringComparison.Ordinal)
                && current.ApprovedAtUtc is not null,
            (int)FinanceOfficialSalesInvoiceStatusV1.Rejected =>
                noApproval && noWithdrawal
                && !string.IsNullOrWhiteSpace(current.RejectedBy)
                && !string.Equals(current.RejectedBy, current.RecordedBy, StringComparison.Ordinal)
                && current.RejectedAtUtc is not null
                && !string.IsNullOrWhiteSpace(current.RejectionReason),
            (int)FinanceOfficialSalesInvoiceStatusV1.Withdrawn =>
                noApproval && noRejection
                && string.Equals(current.WithdrawnBy, current.RecordedBy, StringComparison.Ordinal)
                && current.WithdrawnAtUtc is not null,
            _ => false,
        };
    }

    private static readonly string[] ExpensePaymentPreparationColumns =
    [
        nameof(ExpensePaymentRow.SourceKind), nameof(ExpensePaymentRow.TreasuryAccountId),
        nameof(ExpensePaymentRow.ExpenseItemId), nameof(ExpensePaymentRow.CurrencyId),
        nameof(ExpensePaymentRow.AmountText), nameof(ExpensePaymentRow.ProfileId),
        nameof(ExpensePaymentRow.ProfileVersion), nameof(ExpensePaymentRow.OccurredOn),
        nameof(ExpensePaymentRow.ValueOn), nameof(ExpensePaymentRow.Reference),
        nameof(ExpensePaymentRow.Description), nameof(ExpensePaymentRow.PreparedBy),
        nameof(ExpensePaymentRow.PreparedAtUtc),
    ];

    /// <summary>
    /// FNS-D25: a draft is replaced only while a draft; approval (approver ≠ preparer) and the confirmed record are
    /// each one step, the version moving by exactly one. A recorded payment never changes again.
    /// </summary>
    private static bool IsAllowedExpensePaymentTransition(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        ExpensePaymentRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(ExpensePaymentRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(ExpensePaymentRow.Version)]!;
        var originalOrder = (int?)entry.OriginalValues[nameof(ExpensePaymentRow.RecordApproval)];
        // A record-first decision keeps the recorded version (Accounting binds to it); every other transition steps it by one.
        var deciding = originalStatus == ExpensePaymentStatuses.Recorded && originalOrder == ExpensePaymentRecordApprovals.Pending;
        if (current.Version != (deciding ? originalVersion : originalVersion + 1))
        {
            return false;
        }

        // Only Version is left out by name: RecordApproval is a concurrency token too (#1445), but a change to it must
        // still be named by the transition below, so a draft can never flip between the two orders (#1445 review B P2-1).
        var modified = entry.Properties
            .Where(property => property.IsModified
                && !string.Equals(property.Metadata.Name, nameof(ExpensePaymentRow.Version), StringComparison.Ordinal))
            .Select(property => property.Metadata.Name)
            .ToHashSet(StringComparer.Ordinal);
        bool Only(params string[] names) => modified.All(names.Contains);

        if (originalStatus == ExpensePaymentStatuses.Draft && current.Status == ExpensePaymentStatuses.Draft)
        {
            return Only(ExpensePaymentPreparationColumns);
        }

        if (originalOrder is not null)
        {
            // FNS-D208 record-first: Draft -> Recorded (Pending), then one decision by someone other than the preparer and the
            // recorder: Approved (the approver in ApprovedBy) or Rejected (its reversal is a separate append-only row).
            if (originalStatus == ExpensePaymentStatuses.Draft && originalOrder == ExpensePaymentRecordApprovals.AwaitingRecord
                && current.Status == ExpensePaymentStatuses.Recorded && current.RecordApproval == ExpensePaymentRecordApprovals.Pending)
            {
                return Only(nameof(ExpensePaymentRow.Status), nameof(ExpensePaymentRow.RecordedBy),
                           nameof(ExpensePaymentRow.RecordedAtUtc), nameof(ExpensePaymentRow.PaymentConfirmed),
                           nameof(ExpensePaymentRow.DocumentNumber), nameof(ExpensePaymentRow.DocumentNumberFormatVersion),
                           nameof(ExpensePaymentRow.RecordApproval))
                       && !string.IsNullOrWhiteSpace(current.RecordedBy)
                       && current.RecordedAtUtc is not null
                       && current.PaymentConfirmed;
            }

            if (originalStatus != ExpensePaymentStatuses.Recorded || originalOrder != ExpensePaymentRecordApprovals.Pending
                || current.Status != ExpensePaymentStatuses.Recorded) return false;
            if (current.RecordApproval == ExpensePaymentRecordApprovals.Approved)
            {
                return Only(nameof(ExpensePaymentRow.RecordApproval), nameof(ExpensePaymentRow.ApprovedBy),
                           nameof(ExpensePaymentRow.ApprovedAtUtc))
                       && !string.IsNullOrWhiteSpace(current.ApprovedBy) && current.ApprovedAtUtc is not null
                       && !string.Equals(current.PreparedBy, current.ApprovedBy, StringComparison.Ordinal)
                       && !string.Equals(current.RecordedBy, current.ApprovedBy, StringComparison.Ordinal);
            }

            return current.RecordApproval == ExpensePaymentRecordApprovals.Rejected
                   && Only(nameof(ExpensePaymentRow.RecordApproval));
        }

        if (current.RecordApproval is not null) return false;
        if (originalStatus == ExpensePaymentStatuses.Draft && current.Status == ExpensePaymentStatuses.Approved)
        {
            return Only(nameof(ExpensePaymentRow.Status), nameof(ExpensePaymentRow.ApprovedBy),
                       nameof(ExpensePaymentRow.ApprovedAtUtc))
                   && !string.IsNullOrWhiteSpace(current.ApprovedBy)
                   && !string.Equals(current.PreparedBy, current.ApprovedBy, StringComparison.Ordinal)
                   && current.ApprovedAtUtc is not null;
        }

        return originalStatus == ExpensePaymentStatuses.Approved
               && current.Status == ExpensePaymentStatuses.Recorded
               && Only(nameof(ExpensePaymentRow.Status), nameof(ExpensePaymentRow.RecordedBy),
                   nameof(ExpensePaymentRow.RecordedAtUtc), nameof(ExpensePaymentRow.PaymentConfirmed),
                   nameof(ExpensePaymentRow.DocumentNumber), nameof(ExpensePaymentRow.DocumentNumberFormatVersion))
               && !string.IsNullOrWhiteSpace(current.RecordedBy)
               && current.RecordedAtUtc is not null
               && current.PaymentConfirmed;
    }

    /// <summary>
    /// FNS-D207: a recorded cash receipt changes once, Pending -> Approved (by someone other than its recorder) or
    /// Pending -> Rejected (its reversal is a separate counter-event), with one version step and nothing else.
    /// </summary>
    private static bool IsAllowedCashReceiptDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        ReceiptDraftRow current)
    {
        if ((int)entry.OriginalValues[nameof(ReceiptDraftRow.Stage)]! != ReceiptStages.Recorded
            || current.Stage != ReceiptStages.Recorded || current.TreasuryKind != TreasuryKinds.Cash
            || (int)entry.OriginalValues[nameof(ReceiptDraftRow.TreasuryKind)]! != TreasuryKinds.Cash
            || entry.OriginalValues[nameof(ReceiptDraftRow.ApprovalStatus)] is not ReceiptApprovalStatuses.Pending
            || current.Version != (long)entry.OriginalValues[nameof(ReceiptDraftRow.Version)]! + 1)
            return false;
        var modified = entry.Properties
            .Where(property => property.IsModified && !property.Metadata.IsConcurrencyToken)
            .Select(property => property.Metadata.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (current.ApprovalStatus == ReceiptApprovalStatuses.Approved)
            return modified.All(name => name is nameof(ReceiptDraftRow.ApprovalStatus) or nameof(ReceiptDraftRow.ApprovedBy)
                    or nameof(ReceiptDraftRow.ApprovedAtUtc))
                && !string.IsNullOrWhiteSpace(current.ApprovedBy) && current.ApprovedAtUtc is not null
                && !string.Equals(current.ApprovedBy, current.RecordedBy, StringComparison.Ordinal);
        return current.ApprovalStatus == ReceiptApprovalStatuses.Rejected
            && modified.All(name => name is nameof(ReceiptDraftRow.ApprovalStatus))
            && current.ApprovedBy is null && current.ApprovedAtUtc is null;
    }

    private static bool IsAllowedManualBankPaymentTransition(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        ManualBankPaymentRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(ManualBankPaymentRow.Status)]!;
        var modified = entry.Properties
            .Where(property => property.IsModified && !property.Metadata.IsConcurrencyToken)
            .Select(property => property.Metadata.Name)
            .ToHashSet(StringComparer.Ordinal);
        bool Only(params string[] names) => modified.All(names.Contains);

        if (originalStatus == ManualBankPaymentStatuses.Draft && current.Status == ManualBankPaymentStatuses.Draft)
        {
            return Only(nameof(ManualBankPaymentRow.PartyId), nameof(ManualBankPaymentRow.CompanyAccountId),
                nameof(ManualBankPaymentRow.TreasuryAccountId), nameof(ManualBankPaymentRow.CurrencyId),
                nameof(ManualBankPaymentRow.AmountText), nameof(ManualBankPaymentRow.ProfileId),
                nameof(ManualBankPaymentRow.ProfileVersion), nameof(ManualBankPaymentRow.OccurredOn),
                nameof(ManualBankPaymentRow.ValueOn), nameof(ManualBankPaymentRow.BankReference),
                nameof(ManualBankPaymentRow.Description), nameof(ManualBankPaymentRow.LinkedDocumentId),
                nameof(ManualBankPaymentRow.LinkedDocumentVersion), nameof(ManualBankPaymentRow.PreparedBy),
                nameof(ManualBankPaymentRow.PreparedAtUtc), nameof(ManualBankPaymentRow.TreasuryKind));
        }

        if (originalStatus == ManualBankPaymentStatuses.Draft && current.Status == ManualBankPaymentStatuses.Approved)
        {
            return Only(nameof(ManualBankPaymentRow.Status), nameof(ManualBankPaymentRow.ApprovedBy),
                       nameof(ManualBankPaymentRow.ApprovedAtUtc))
                   && !string.IsNullOrWhiteSpace(current.ApprovedBy)
                   && !string.Equals(current.PreparedBy, current.ApprovedBy, StringComparison.Ordinal)
                   && current.ApprovedAtUtc is not null;
        }

        // Refund cancel/reject slice: the closure step changes only the status and its closure facts.
        if (current.Status is ManualBankPaymentStatuses.Cancelled or ManualBankPaymentStatuses.Rejected)
        {
            var from = current.Status == ManualBankPaymentStatuses.Cancelled
                ? originalStatus is ManualBankPaymentStatuses.Draft or ManualBankPaymentStatuses.Approved
                : originalStatus == ManualBankPaymentStatuses.Draft;
            return from
                   && Only(nameof(ManualBankPaymentRow.Status), nameof(ManualBankPaymentRow.ClosedBy),
                       nameof(ManualBankPaymentRow.ClosedAtUtc), nameof(ManualBankPaymentRow.ClosedReason))
                   && !string.IsNullOrWhiteSpace(current.ClosedBy) && current.ClosedAtUtc is not null
                   && string.Equals(current.PreparedBy, current.ClosedBy, StringComparison.Ordinal)
                       == (current.Status == ManualBankPaymentStatuses.Cancelled);
        }

        return originalStatus == ManualBankPaymentStatuses.Approved
               && current.Status == ManualBankPaymentStatuses.Recorded
               && Only(nameof(ManualBankPaymentRow.Status), nameof(ManualBankPaymentRow.RecordedBy),
                   nameof(ManualBankPaymentRow.RecordedAtUtc), nameof(ManualBankPaymentRow.BankResultConfirmed),
                   nameof(ManualBankPaymentRow.DocumentNumber), nameof(ManualBankPaymentRow.DocumentNumberFormatVersion),
                   // FNS-D150: the advance part is frozen in the recording save.
                   nameof(ManualBankPaymentRow.AdvanceAmountText))
               && !string.IsNullOrWhiteSpace(current.RecordedBy)
               && current.RecordedAtUtc is not null
               && current.BankResultConfirmed;
    }

    /// <summary>
    /// DEC-FIN-016: one allowed status step (<see cref="CustomerInstrumentRules"/>) per save, the version moving by
    /// exactly one; a collected instrument (its collection source set) never changes again.
    /// </summary>
    private bool IsAllowedCustomerInstrumentChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        CustomerInstrumentRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(CustomerInstrumentRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(CustomerInstrumentRow.Version)]!;
        var originalCollection = (Guid?)entry.OriginalValues[nameof(CustomerInstrumentRow.CollectionSourceId)];
        var originalEndorsee = (Guid?)entry.OriginalValues[nameof(CustomerInstrumentRow.EndorseePartyId)];
        var originalEndorseeAccount = (Guid?)entry.OriginalValues[nameof(CustomerInstrumentRow.EndorseeCompanyAccountId)];
        var kind = (CustomerInstrumentKind)current.Kind;
        var from = (CustomerInstrumentStatus)originalStatus;
        var to = (CustomerInstrumentStatus)current.Status;
        // P2-f1a: the endorsee is written once, by the endorsement, and never changes or disappears afterwards.
        var endorseeHolds = to == CustomerInstrumentStatus.Endorsed && from != CustomerInstrumentStatus.Endorsed
            ? originalEndorsee is null && originalEndorseeAccount is null
                && current.EndorseePartyId is not null && current.EndorseeCompanyAccountId is not null
            : current.EndorseePartyId == originalEndorsee && current.EndorseeCompanyAccountId == originalEndorseeAccount;
        // P2-f2: the opening facts never change; an opening instrument untouched since its opening (version 1, in its
        // opening status) may be reversed once.
        var openingHolds = Equals(entry.OriginalValues[nameof(CustomerInstrumentRow.OpeningOn)], current.OpeningOn)
            && Equals(entry.OriginalValues[nameof(CustomerInstrumentRow.OpeningStatus)], current.OpeningStatus);
        var openingReversal = to == CustomerInstrumentStatus.OpeningReversed && current.OpeningStatus is { } openingStatus
            && originalVersion == 1 && originalStatus == openingStatus && current.CollectionSourceId is null;
        // P2-e3 (SINAN-CEVAP 7655514554 item 1): an opening bounced cheque / protested note settles when its linked
        // dishonoured instrument receivable is fully collected, and returns to its opening status when that collection is
        // released (FinanceDishonouredInstrumentLink); no user command reaches or leaves DishonouredSettled. P2-e3c (SINAN-CEVAP
        // 7696971544 item 1): the same for a bounced / protested instrument whose receivable the opening closed, settled by its
        // re-opened receivable item and stepped back to a dishonoured status (the one its settlement left; the link reads it).
        var dishonouredSettlement = (current.OpeningStatus is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested
                ? (originalStatus == current.OpeningStatus && to == CustomerInstrumentStatus.DishonouredSettled)
                    || (from == CustomerInstrumentStatus.DishonouredSettled && current.Status == current.OpeningStatus)
                : CustomerInstrumentOpening.ClosedReceivable(current.OpeningStatus)
                    && ((from is CustomerInstrumentStatus.Bounced or CustomerInstrumentStatus.Protested
                            && to == CustomerInstrumentStatus.DishonouredSettled)
                        || (from == CustomerInstrumentStatus.DishonouredSettled
                            && to is CustomerInstrumentStatus.Bounced or CustomerInstrumentStatus.Protested)))
            && authorizedDishonouredSteps.Contains((current.Id, current.Version, current.Status));
        return originalCollection is null
            && endorseeHolds
            && openingHolds
            && current.Version == checked(originalVersion + 1)
            && Enum.IsDefined(kind) && Enum.IsDefined(from) && Enum.IsDefined(to)
            && (openingReversal || dishonouredSettlement || CustomerInstrumentRules.IsAllowedStatusChange(kind, from, to));
    }

    private static bool IsAllowedAllocationRelease(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        FinanceAllocationRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(FinanceAllocationRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(FinanceAllocationRow.Version)]!;
        return originalStatus == FinanceAllocationStatuses.Active
            && current.Status == FinanceAllocationStatuses.Released
            && current.Version == checked(originalVersion + 1)
            && entry.OriginalValues[nameof(FinanceAllocationRow.ReleasedBy)] is null
            && entry.OriginalValues[nameof(FinanceAllocationRow.ReleasedAtUtc)] is null
            && entry.OriginalValues[nameof(FinanceAllocationRow.ReleaseEconomicDate)] is null
            && entry.OriginalValues[nameof(FinanceAllocationRow.ReleaseCancellationId)] is null
            && entry.OriginalValues[nameof(FinanceAllocationRow.ReleaseReason)] is null
            && !string.IsNullOrWhiteSpace(current.ReleasedBy)
            && current.ReleasedAtUtc is not null
            && !string.IsNullOrWhiteSpace(current.ReleaseReason)
            && CrossCurrencySideUnchanged(entry);
    }

    private static bool IsAllowedPaymentAllocationRelease(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        FinancePaymentAllocationRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(FinancePaymentAllocationRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(FinancePaymentAllocationRow.Version)]!;
        return originalStatus == FinanceAllocationStatuses.Active
            && current.Status == FinanceAllocationStatuses.Released
            && current.Version == checked(originalVersion + 1)
            && entry.OriginalValues[nameof(FinancePaymentAllocationRow.ReleasedBy)] is null
            && entry.OriginalValues[nameof(FinancePaymentAllocationRow.ReleasedAtUtc)] is null
            && entry.OriginalValues[nameof(FinancePaymentAllocationRow.ReleaseEconomicDate)] is null
            && entry.OriginalValues[nameof(FinancePaymentAllocationRow.ReleaseCancellationId)] is null
            && entry.OriginalValues[nameof(FinancePaymentAllocationRow.ReleaseReason)] is null
            && !string.IsNullOrWhiteSpace(current.ReleasedBy)
            && current.ReleasedAtUtc is not null
            && !string.IsNullOrWhiteSpace(current.ReleaseReason)
            && CrossCurrencySideUnchanged(entry);
    }

    /// <summary>API-85b: a collateral revision only leaves the effective state, superseded by the next revision.</summary>
    /// <summary>
    /// FIN-S9 (FNS-D23): proposed → approved (no reason) or rejected (a reason), by an actor other than the proposer, exactly
    /// one version step; FNS-D85: approved → reversed, the approval kept as it was. Nothing else ever changes.
    /// </summary>
    private static bool IsAllowedOpeningBalanceDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry, OpeningBalanceRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        const int rejected = 3;
        const int reversed = 4;
        var originalVersion = (long)entry.OriginalValues[nameof(OpeningBalanceRow.Version)]!;
        if (current.Version != checked(originalVersion + 1))
        {
            return false;
        }

        if ((int)entry.OriginalValues[nameof(OpeningBalanceRow.Status)]! == approved)
        {
            return current.Status == reversed
                && Equals(entry.OriginalValues[nameof(OpeningBalanceRow.DecidedBy)], current.DecidedBy)
                && Equals(entry.OriginalValues[nameof(OpeningBalanceRow.DecidedAtUtc)], current.DecidedAtUtc)
                && current.RejectionReason is null;
        }

        if ((int)entry.OriginalValues[nameof(OpeningBalanceRow.Status)]! != proposed
            || entry.OriginalValues[nameof(OpeningBalanceRow.DecidedBy)] is not null
            || entry.OriginalValues[nameof(OpeningBalanceRow.DecidedAtUtc)] is not null
            || entry.OriginalValues[nameof(OpeningBalanceRow.RejectionReason)] is not null)
        {
            return false;
        }

        var decided = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
            && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
        return decided && ((current.Status == approved && current.RejectionReason is null)
            || (current.Status == rejected && !string.IsNullOrWhiteSpace(current.RejectionReason)));
    }

    /// <summary>
    /// FIN-S9 (FNS-D85): a reversal goes proposed → approved (no reason) or rejected (a reason), by an actor other than its
    /// proposer, exactly one version step; a decided reversal never changes again.
    /// </summary>
    private static bool IsAllowedOpeningBalanceReversalDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry, OpeningBalanceReversalRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        const int rejected = 3;
        var originalVersion = (long)entry.OriginalValues[nameof(OpeningBalanceReversalRow.Version)]!;
        if (current.Version != checked(originalVersion + 1)
            || (int)entry.OriginalValues[nameof(OpeningBalanceReversalRow.Status)]! != proposed
            || entry.OriginalValues[nameof(OpeningBalanceReversalRow.DecidedBy)] is not null
            || entry.OriginalValues[nameof(OpeningBalanceReversalRow.DecidedAtUtc)] is not null
            || entry.OriginalValues[nameof(OpeningBalanceReversalRow.RejectionReason)] is not null)
        {
            return false;
        }

        var decided = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
            && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
        return decided && ((current.Status == approved && current.RejectionReason is null)
            || (current.Status == rejected && !string.IsNullOrWhiteSpace(current.RejectionReason)));
    }

    /// <summary>
    /// FNS-D88: a credit account changes once, from a pending proposal to an approval (no reason) or a rejection (with its
    /// reason) by a person other than the proposer, exactly one version step; a decided account never changes again.
    /// </summary>
    private static bool IsAllowedCreditAccountDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry, CreditAccountRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        const int rejected = 3;
        var originalVersion = (long)entry.OriginalValues[nameof(CreditAccountRow.Version)]!;
        if (current.Version != checked(originalVersion + 1)
            || (int)entry.OriginalValues[nameof(CreditAccountRow.Status)]! != proposed
            || entry.OriginalValues[nameof(CreditAccountRow.DecidedBy)] is not null
            || entry.OriginalValues[nameof(CreditAccountRow.DecidedAtUtc)] is not null
            || entry.OriginalValues[nameof(CreditAccountRow.RejectionReason)] is not null)
        {
            return false;
        }

        var decided = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
            && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
        return decided && ((current.Status == approved && current.RejectionReason is null)
            || (current.Status == rejected && !string.IsNullOrWhiteSpace(current.RejectionReason)));
    }

    private static bool IsAllowedPartyCollateralSupersede(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        PartyCollateralRow current)
    {
        const int effective = 1;
        const int superseded = 2;
        var originalVersion = (long)entry.OriginalValues[nameof(PartyCollateralRow.Version)]!;
        var originalStatus = (int)entry.OriginalValues[nameof(PartyCollateralRow.Status)]!;
        return originalStatus == effective
            && entry.OriginalValues[nameof(PartyCollateralRow.SupersededAtUtc)] is null
            && current.Version == checked(originalVersion + 1)
            && current.Status == superseded && current.SupersededAtUtc is not null;
    }

    /// <summary>
    /// API-85a: one version step and one of four moves — a proposal approved (a decider other than its
    /// proposer and the account's next revision) or rejected (another decider and a reason), a proposal
    /// superseded undecided, or an approved record superseded with its decision kept.
    /// </summary>
    private static bool IsAllowedPartyCreditLimitTransition(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        PartyCreditLimitRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        const int rejected = 3;
        const int superseded = 4;
        var originalVersion = (long)entry.OriginalValues[nameof(PartyCreditLimitRow.Version)]!;
        var originalStatus = (int)entry.OriginalValues[nameof(PartyCreditLimitRow.Status)]!;
        var originalDecidedBy = (string?)entry.OriginalValues[nameof(PartyCreditLimitRow.DecidedBy)];
        var originalDecidedAt = (DateTimeOffset?)entry.OriginalValues[nameof(PartyCreditLimitRow.DecidedAtUtc)];
        var originalRevision = (long?)entry.OriginalValues[nameof(PartyCreditLimitRow.AccountRevision)];
        if (current.Version != checked(originalVersion + 1)
            || entry.OriginalValues[nameof(PartyCreditLimitRow.RejectionReason)] is not null
            || entry.OriginalValues[nameof(PartyCreditLimitRow.SupersededAtUtc)] is not null)
        {
            return false;
        }

        if (originalStatus == approved)
        {
            return current.Status == superseded && current.SupersededAtUtc is not null
                && string.Equals(current.DecidedBy, originalDecidedBy, StringComparison.Ordinal)
                && current.DecidedAtUtc == originalDecidedAt && current.AccountRevision == originalRevision
                && current.RejectionReason is null;
        }

        if (originalStatus != proposed || originalDecidedBy is not null || originalDecidedAt is not null
            || originalRevision is not null || current.IsDirect)
        {
            return false;
        }

        var otherDecider = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
            && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
        return current.Status switch
        {
            approved => otherDecider && current.AccountRevision is not null && current.RejectionReason is null
                && current.SupersededAtUtc is null,
            rejected => otherDecider && current.AccountRevision is null
                && !string.IsNullOrWhiteSpace(current.RejectionReason) && current.SupersededAtUtc is null,
            superseded => current.DecidedBy is null && current.DecidedAtUtc is null && current.AccountRevision is null
                && current.RejectionReason is null && current.SupersededAtUtc is not null,
            _ => false,
        };
    }

    private static bool IsAllowedCashAccountDecision(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        CashAccountRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        const int rejected = 3;
        const int passive = 4;
        const int pendingChange = 1;
        const int approvedChange = 2;
        const int rejectedChange = 3;
        const int passivation = 1;
        const int reactivation = 2;
        // Every opening decision, change proposal and change decision is exactly one version step.
        var originalVersion = (long)entry.OriginalValues[nameof(CashAccountRow.Version)]!;
        if (current.Version != checked(originalVersion + 1))
        {
            return false;
        }

        var originalStatus = (int)entry.OriginalValues[nameof(CashAccountRow.Status)]!;
        var originalDecidedBy = (string?)entry.OriginalValues[nameof(CashAccountRow.DecidedBy)];
        var originalDecidedAt = (DateTimeOffset?)entry.OriginalValues[nameof(CashAccountRow.DecidedAtUtc)];
        var originalReason = (string?)entry.OriginalValues[nameof(CashAccountRow.RejectionReason)];
        var originalChangeKind = (int?)entry.OriginalValues[nameof(CashAccountRow.ChangeKind)];
        var originalChangeStatus = (int?)entry.OriginalValues[nameof(CashAccountRow.ChangeStatus)];
        var originalChangeProposedBy = (string?)entry.OriginalValues[nameof(CashAccountRow.ChangeProposedBy)];
        var originalChangeProposedAt = (DateTimeOffset?)entry.OriginalValues[nameof(CashAccountRow.ChangeProposedAtUtc)];
        if (originalStatus == proposed)
        {
            // The opening decision: proposed → approved/rejected by another actor; no state change with it.
            if (originalDecidedBy is not null || originalDecidedAt is not null || originalReason is not null
                || originalChangeKind is not null || current.ChangeKind is not null || current.ChangeStatus is not null
                || current.ChangeProposedBy is not null || current.ChangeProposedAtUtc is not null
                || current.ChangeDecidedBy is not null || current.ChangeDecidedAtUtc is not null
                || current.ChangeRejectionReason is not null)
            {
                return false;
            }

            var decided = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
                && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
            return decided && ((current.Status == approved && current.RejectionReason is null)
                || (current.Status == rejected && !string.IsNullOrWhiteSpace(current.RejectionReason)));
        }

        // Past the opening decision that decision is history: only the state change moves.
        if ((originalStatus != approved && originalStatus != passive)
            || !string.Equals(current.DecidedBy, originalDecidedBy, StringComparison.Ordinal)
            || current.DecidedAtUtc != originalDecidedAt
            || !string.Equals(current.RejectionReason, originalReason, StringComparison.Ordinal))
        {
            return false;
        }

        if (originalChangeStatus != pendingChange)
        {
            // A new proposal: passivation of an active account or reactivation of a passive one; the account stays.
            var kind = originalStatus == approved ? passivation : reactivation;
            return current.Status == originalStatus && current.ChangeKind == kind && current.ChangeStatus == pendingChange
                && !string.IsNullOrWhiteSpace(current.ChangeProposedBy) && current.ChangeProposedAtUtc is not null
                && current.ChangeDecidedBy is null && current.ChangeDecidedAtUtc is null
                && current.ChangeRejectionReason is null;
        }

        // The decision of the pending change: by another actor; an approval moves the account, a rejection does not.
        var changeDecided = current.ChangeKind == originalChangeKind
            && string.Equals(current.ChangeProposedBy, originalChangeProposedBy, StringComparison.Ordinal)
            && current.ChangeProposedAtUtc == originalChangeProposedAt
            && !string.IsNullOrWhiteSpace(current.ChangeDecidedBy) && current.ChangeDecidedAtUtc is not null
            && !string.Equals(current.ChangeDecidedBy, current.ChangeProposedBy, StringComparison.Ordinal);
        var target = originalChangeKind == passivation ? passive : approved;
        return changeDecided && ((current.ChangeStatus == approvedChange && current.Status == target
                && current.ChangeRejectionReason is null)
            || (current.ChangeStatus == rejectedChange && current.Status == originalStatus
                && !string.IsNullOrWhiteSpace(current.ChangeRejectionReason)));
    }

    private static bool IsAllowedBankAccountTransition(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry,
        BankAccountRow current)
    {
        const int proposed = 1;
        const int approved = 2;
        var originalStatus = (int)entry.OriginalValues[nameof(BankAccountRow.Status)]!;
        var originalIban = (string?)entry.OriginalValues[nameof(BankAccountRow.Iban)];
        var originalApprovedBy = (string?)entry.OriginalValues[nameof(BankAccountRow.ApprovedBy)];
        var originalApprovedAt = (DateTimeOffset?)entry.OriginalValues[nameof(BankAccountRow.ApprovedAtUtc)];
        var originalPendingIban = (string?)entry.OriginalValues[nameof(BankAccountRow.PendingIban)];
        var originalPendingBy = (string?)entry.OriginalValues[nameof(BankAccountRow.PendingIbanProposedBy)];
        var originalPendingAt = (DateTimeOffset?)entry.OriginalValues[nameof(BankAccountRow.PendingIbanProposedAtUtc)];
        var originalPendingReason = (string?)entry.OriginalValues[nameof(BankAccountRow.PendingIbanReason)];
        var originalCode = (string?)entry.OriginalValues[nameof(BankAccountRow.Code)];
        // YOL-D118: the code moves only by its own one-step transition below; every other transition keeps it.
        var codeKept = string.Equals(current.Code, originalCode, StringComparison.Ordinal);

        var originalPendingEmpty = originalPendingIban is null && originalPendingBy is null
            && originalPendingAt is null && originalPendingReason is null;
        var originalPendingComplete = originalPendingIban is not null && !string.IsNullOrWhiteSpace(originalPendingBy)
            && originalPendingAt is not null && !string.IsNullOrWhiteSpace(originalPendingReason);
        var currentPendingEmpty = current.PendingIban is null && current.PendingIbanProposedBy is null
            && current.PendingIbanProposedAtUtc is null && current.PendingIbanReason is null;
        var currentPendingComplete = current.PendingIban is not null
            && !string.IsNullOrWhiteSpace(current.PendingIbanProposedBy)
            && current.PendingIbanProposedAtUtc is not null && !string.IsNullOrWhiteSpace(current.PendingIbanReason);

        var initialApproval = originalStatus == proposed && current.Status == approved
            && originalPendingEmpty && currentPendingEmpty
            && string.Equals(current.Iban, originalIban, StringComparison.Ordinal)
            && originalApprovedBy is null && originalApprovedAt is null
            && !string.IsNullOrWhiteSpace(current.ApprovedBy) && current.ApprovedAtUtc is not null;

        var proposesIban = originalStatus == approved && current.Status == approved
            && originalPendingEmpty && currentPendingComplete
            && string.Equals(current.Iban, originalIban, StringComparison.Ordinal)
            && string.Equals(current.ApprovedBy, originalApprovedBy, StringComparison.Ordinal)
            && current.ApprovedAtUtc == originalApprovedAt;

        // D4 explicitly keeps one waiting slot whose newest proposal replaces the previous waiting
        // proposal. Keep that approved service semantic without turning the pending columns into
        // generally mutable fields: both sides must be complete, the approved value/approval stay
        // untouched, and at least one pending-proposal fact must actually change.
        var replacesPendingIban = originalStatus == approved && current.Status == approved
            && originalPendingComplete && currentPendingComplete
            && string.Equals(current.Iban, originalIban, StringComparison.Ordinal)
            && string.Equals(current.ApprovedBy, originalApprovedBy, StringComparison.Ordinal)
            && current.ApprovedAtUtc == originalApprovedAt
            && (!string.Equals(current.PendingIban, originalPendingIban, StringComparison.Ordinal)
                || !string.Equals(current.PendingIbanProposedBy, originalPendingBy, StringComparison.Ordinal)
                || current.PendingIbanProposedAtUtc != originalPendingAt
                || !string.Equals(current.PendingIbanReason, originalPendingReason, StringComparison.Ordinal));

        var approvesIban = originalStatus == approved && current.Status == approved
            && originalPendingComplete && currentPendingEmpty
            && string.Equals(current.Iban, originalPendingIban, StringComparison.Ordinal)
            && string.Equals(current.ApprovedBy, originalApprovedBy, StringComparison.Ordinal)
            && current.ApprovedAtUtc == originalApprovedAt;

        // YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3, "Tek adımda"): a code is given or changed in one step, on a
        // proposed or an approved account alike. Nothing else of the card moves with it — status, approval, the IBAN and
        // the pending IBAN change stay as they were — and a code is never cleared (the decision gives or changes one).
        var setsCode = current.Status == originalStatus
            && current.Code is not null && !codeKept
            && string.Equals(current.Iban, originalIban, StringComparison.Ordinal)
            && string.Equals(current.ApprovedBy, originalApprovedBy, StringComparison.Ordinal)
            && current.ApprovedAtUtc == originalApprovedAt
            && string.Equals(current.PendingIban, originalPendingIban, StringComparison.Ordinal)
            && string.Equals(current.PendingIbanProposedBy, originalPendingBy, StringComparison.Ordinal)
            && current.PendingIbanProposedAtUtc == originalPendingAt
            && string.Equals(current.PendingIbanReason, originalPendingReason, StringComparison.Ordinal);

        return ((initialApproval || proposesIban || replacesPendingIban || approvesIban) && codeKept) || setsCode;
    }
}
