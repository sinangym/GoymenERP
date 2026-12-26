using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// Accounting's own tables in the <c>accounting</c> schema (plan §7.6, R4, ADR-002).
/// <list type="bullet">
/// <item>Every row is a tenant row: a global query filter on the server-resolved company, and a
/// write guard that refuses any row of another company, any company change and any write without
/// a resolved company.</item>
/// <item>R4 persistent identities: the inbox key (company, consumer, message id); one ORIGINAL
/// journal per (company, source, purpose); one reversal per journal; one journal per correction
/// id. Each is a unique key or filtered unique index, so it holds under a race.</item>
/// <item>A journal, its lines, a delivery and a command record are append-only; a period changes
/// only its approval and close traces and version; a queue entry only its current facts and version. Nothing is deleted.</item>
/// <item>Identity texts (posting purpose, consumer, message id) use a binary collation, the same
/// exact comparison the domain uses.</item>
/// </list>
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
public sealed partial class AccountingDbContext(DbContextOptions<AccountingDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "accounting";

    /// <summary>Binary collation: equality is exact, as the domain's ordinal identity comparison.</summary>
    public const string IdentityCollation = "Latin1_General_100_BIN2";

    internal DbSet<PeriodCalendarRow> PeriodCalendars => Set<PeriodCalendarRow>();

    internal DbSet<PeriodRow> Periods => Set<PeriodRow>();

    internal DbSet<JournalRow> Journals => Set<JournalRow>();

    internal DbSet<JournalLineRow> JournalLines => Set<JournalLineRow>();

    internal DbSet<DeliveryRow> Deliveries => Set<DeliveryRow>();

    internal DbSet<PostingExceptionRow> PostingExceptions => Set<PostingExceptionRow>();

    internal DbSet<PendingValuationRow> PendingValuations => Set<PendingValuationRow>();

    internal DbSet<AccountingCommandRow> Commands => Set<AccountingCommandRow>();

    internal DbSet<NormalJournalDraftRow> NormalJournalDrafts => Set<NormalJournalDraftRow>();

    internal DbSet<NormalJournalDraftLineRow> NormalJournalDraftLines => Set<NormalJournalDraftLineRow>();

    internal DbSet<AccountingJournalReversalProposalRow> JournalReversalProposals =>
        Set<AccountingJournalReversalProposalRow>();

    internal DbSet<ApprovedAccountingSourceCatalogRow> ApprovedSourceCatalogs =>
        Set<ApprovedAccountingSourceCatalogRow>();

    internal DbSet<AccountingPostingAccountMappingVersionRow> PostingAccountMappingVersions =>
        Set<AccountingPostingAccountMappingVersionRow>();

    internal DbSet<AccountingPostingAccountMappingEntryRow> PostingAccountMappingRows =>
        Set<AccountingPostingAccountMappingEntryRow>();

    internal DbSet<AccountingSourceDocumentAdmissionRow> SourceDocumentAdmissions =>
        Set<AccountingSourceDocumentAdmissionRow>();

    internal DbSet<AccountingSourceDocumentVoucherDraftRow> SourceDocumentVoucherDrafts =>
        Set<AccountingSourceDocumentVoucherDraftRow>();

    internal DbSet<AccountingSourceDocumentVoucherDraftLineRow> SourceDocumentVoucherDraftLines =>
        Set<AccountingSourceDocumentVoucherDraftLineRow>();

    /// <summary>
    /// B-04b: the facts follow the status. Waiting (1) and refused (3) carry a reason and no draft; admitted (2) carries
    /// the draft and the reason "admitted".
    /// </summary>
    internal const string SourceDocumentAdmissionStatusCheck =
        "([Status] = 1 AND [VoucherDraftId] IS NULL AND LEN([ReasonCode]) > 0) "
        + "OR ([Status] = 2 AND [VoucherDraftId] IS NOT NULL AND [ReasonCode] = 'admitted') "
        + "OR ([Status] = 3 AND [VoucherDraftId] IS NULL AND LEN([ReasonCode]) > 0 AND [ReasonCode] <> 'admitted')";

    /// <summary>
    /// B-04a: the facts follow the status. Prepared (1) has no activation; Active (2) and Superseded (3) carry
    /// the activator and instant.
    /// </summary>
    internal const string PostingAccountMappingVersionStatusCheck =
        "([Status] = 1 AND [ActivatedByUserId] IS NULL AND [ActivatedAtUtc] IS NULL) OR "
        + "([Status] IN (2, 3) AND [ActivatedByUserId] IS NOT NULL "
        + "AND [ActivatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ActivatedAtUtc] IS NOT NULL)";

    /// <summary>B-04a maker-checker: the activator is never the preparer.</summary>
    internal const string PostingAccountMappingVersionMakerCheckerCheck =
        "[ActivatedByUserId] IS NULL OR [ActivatedByUserId] <> [PreparedByUserId]";

    /// <summary>B-04a (Sinan #66 6707864938): only a VAT key may name an optional VAT rate sub-account selector.</summary>
    internal const string PostingAccountMappingRowVatRateCheck =
        "[VatRateCode] IS NULL OR (LEN([VatRateCode]) > 0 AND [MappingKey] IN (N'vat-output', N'vat-input'))";

    /// <summary>B-04a: the purposes and the mapping keys each purpose may carry (no account number).</summary>
    internal const string PostingAccountMappingRowKeyCheck =
        "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR "
        + "([Purpose] = N'purchase-invoice' AND [MappingKey] IN "
        + "(N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR "
        + "([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') "
        + "AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR "
        + "([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') "
        + "AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR "
        + "((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR "
        + "([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR "
        + "([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR "
        + "([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR "
        + "([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR "
        + "([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR "
        + "([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', "
        + "N'accrued-total')) OR "
        + "([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR "
        + "([Purpose] = N'party-advance' AND [MappingKey] IN (N'customer-advance', N'supplier-advance', N'customer-receivable', "
        + "N'supplier-payable')) OR "
        + "([Purpose] = N'rejected-expense' AND [MappingKey] = N'rejected-expense-receivable') OR "
        + "([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter')) OR "
        + "([Purpose] = N'product-stock' AND [MappingKey] IN (N'150', N'151', N'152', N'153')) OR "
        + "([Purpose] = N'production-cost' AND [MappingKey] IN (N'material-expense', N'reflection', N'scrap-value', N'scrap-expense'))) "
        + "AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)";

    /// <summary>
    /// AG-078: a treasury row always names its own cash or bank account and an expense row its own expense item, so a general cash or
    /// expense account cannot be stored. Every other purpose names none of them.
    /// </summary>
    internal const string PostingAccountMappingRowFinanceSelectorCheck =
        "([Purpose] = N'treasury' AND [TreasuryAccountId] IS NOT NULL AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ExpenseItemId] IS NULL AND [CostCenterDepartmentId] IS NULL) OR "
        + "([Purpose] = N'expense-item' AND [ExpenseItemId] IS NOT NULL AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ([CostCenterDepartmentId] IS NULL OR [CostCenterDepartmentId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND [TreasuryAccountId] IS NULL) OR "
        + "([Purpose] NOT IN (N'treasury', N'expense-item') AND [TreasuryAccountId] IS NULL AND [ExpenseItemId] IS NULL "
        + "AND [CostCenterDepartmentId] IS NULL)";

    /// <summary>KIM-D152: only a product stock row may name its product group; without one it answers every group.</summary>
    internal const string PostingAccountMappingRowProductFamilyCheck =
        "[ProductFamilyId] IS NULL OR ([Purpose] = N'product-stock' AND [ProductFamilyId] <> '00000000-0000-0000-0000-000000000000')";

    /// <summary>
    /// AG-078: an employee document names its employee and no party, a weighing difference (SAT-D319) neither of them; every other document
    /// names its party and no employee.
    /// </summary>
    internal const string SourceVoucherOwnerCheck =
        "([DocumentKind] IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [EmployeeId] IS NOT NULL "
        + "AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] IS NULL) OR "
        + "([DocumentKind] IN (N'weighing-difference', N'weighing-difference-reversal') AND [PartyId] IS NULL AND [EmployeeId] IS NULL) OR "
        + "([DocumentKind] = N'rejected-expense-receivable' AND [PartyId] IS NULL AND [EmployeeId] IS NOT NULL "
        + "AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "([DocumentKind] NOT IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment', N'weighing-difference', "
        + "N'weighing-difference-reversal') AND [PartyId] IS NOT NULL "
        + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] IS NULL)";

    /// <summary>AG-078: only a closed voucher of an expense claim carries the reason its approver sent it back for.</summary>
    internal const string SourceVoucherReturnCheck =
        "[ReturnReason] IS NULL OR ([Status] = 3 AND LEN([ReturnReason]) > 0 "
        + "AND [DocumentKind] IN (N'expense-claim-offset', N'expense-claim-payment'))";

    /// <summary>
    /// AG-078: a Finance movement is one amount without tax, so its document can never enter a VAT total. Expense claims are left out:
    /// their VAT is separated.
    /// </summary>
    internal const string SourceVoucherFinanceAmountsCheck =
        "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', "
        + "N'party-payment', N'employee-advance', N'company-card-spend', N'weighing-difference', N'weighing-difference-reversal', "
        + "N'advance-allocation', N'rejected-expense-receivable') OR "
        + "([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 "
        + "AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)";

    /// <summary>FNS-D150: the advance part a payment or receipt named, in its own currency; null when its event did not say one.</summary>
    internal const string SourceVoucherAdvanceCheck =
        "[AdvanceAmount] IS NULL OR ([DocumentKind] IN (N'party-payment', N'party-cash-receipt') AND [AdvanceAmount] >= 0 "
        + "AND [AdvanceAmount] <= [DocumentPayable])";

    /// <summary>AG-078: the Finance profile of a source is audit evidence only: both parts or neither.</summary>
    internal const string SourceDocumentAdmissionOwnerProfileCheck =
        "([OwnerProfileId] IS NULL AND [OwnerProfileVersion] IS NULL) OR ([OwnerProfileId] IS NOT NULL AND LEN([OwnerProfileId]) > 0 "
        + "AND [OwnerProfileVersion] IS NOT NULL AND LEN([OwnerProfileVersion]) > 0)";

    /// <summary>AG-078: the frozen content of a waiting document; null for a row stored before it existed.</summary>
    internal const string SourceDocumentAdmissionRequestCheck = "[RequestJson] IS NULL OR ISJSON([RequestJson]) = 1";

    /// <summary>
    /// ACC-V0 (Ö4): the facts follow the status exactly. Proposed (3): the preparer only; Open (1): the
    /// preparer and an approval by SOMEONE ELSE; Closed (2): both plus the close.
    /// </summary>
    internal const string PeriodStatusCheck =
        "([Status] = 3 AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL) OR "
        + "([Status] = 1 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovedByUserId] <> [PreparedByUserId] AND [ApprovedAtUtc] IS NOT NULL AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL) OR "
        + "([Status] = 2 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovedByUserId] <> [PreparedByUserId] AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ClosedByUserId] IS NOT NULL AND [ClosedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ClosedAtUtc] IS NOT NULL)";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        ConfigurePeriodCalendars(modelBuilder);
        ConfigurePeriods(modelBuilder);
        ConfigurePeriodLifecycle(modelBuilder);
        ConfigureJournals(modelBuilder);
        ConfigureJournalLines(modelBuilder);
        ConfigureDeliveries(modelBuilder);
        ConfigurePostingExceptions(modelBuilder);
        ConfigurePendingValuations(modelBuilder);
        ConfigureCommands(modelBuilder);
        ConfigureNormalJournalDrafts(modelBuilder);
        ConfigureNormalJournalDraftLines(modelBuilder);
        ConfigureNormalJournalDraftGeneralManagerSteps(modelBuilder);
        ConfigureJournalReversalProposals(modelBuilder);
        ConfigureApprovedSourceCatalogs(modelBuilder);
        ConfigurePostingAccountMappingVersions(modelBuilder);
        ConfigurePostingAccountMappingRows(modelBuilder);
        ConfigureSourceDocumentAdmissions(modelBuilder);
        ConfigureFiscalClassifications(modelBuilder);
        ConfigureFiscalCorrections(modelBuilder);
        ConfigureSourceDocumentVoucherDrafts(modelBuilder);
        ConfigureSourceDocumentVoucherDraftLines(modelBuilder);
        ConfigureForeignLines(modelBuilder);
        ConfigureSourceInvoiceCancellations(modelBuilder);
        ConfigureFinanceRejectionReversals(modelBuilder);
        ConfigureFinanceRejectionReplays(modelBuilder);
        ConfigureJournalReversalGeneralManagerSteps(modelBuilder);
        ConfigureManufacturingCostDifferences(modelBuilder);
        ConfigureInventoryCosts(modelBuilder);
        ConfigureInventoryCostCancellations(modelBuilder);
        ConfigureCostAttributions(modelBuilder);
        ConfigureCostClaimSuccessions(modelBuilder);
        ConfigurePurchaseCostAttributions(modelBuilder);
        ConfigureCreditMovementProposals(modelBuilder);
        ConfigureProductionCostFacts(modelBuilder);
        ConfigureStockClassTransfers(modelBuilder);
        ConfigurePurchaseCostReversals(modelBuilder);
        ConfigureProductAccounts(modelBuilder);
        ConfigureCostComparisons(modelBuilder);
        ConfigureFinanceJournalSources(modelBuilder);
        ConfigureInvoiceLineCogs(modelBuilder);
        ConfigureSubledgerControlAccounts(modelBuilder);
        ConfigureOpeningStockPurposes(modelBuilder);
        ConfigureAccountRoots(modelBuilder);
        ConfigureOpeningCutoffDates(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ConfigurePeriodCalendars(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PeriodCalendarRow>();
        entity.ToTable("PeriodCalendars", Schema, table =>
        {
            table.HasCheckConstraint("CK_PeriodCalendars_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PeriodCalendars_Version", "[Version] >= 1");
        });
        entity.HasKey(x => x.CompanyId);
        entity.Property(x => x.CompanyId).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePeriods(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PeriodRow>();
        entity.ToTable("Periods", Schema, table =>
        {
            table.HasCheckConstraint("CK_Periods_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Periods_Dates", "[EndsOn] >= [StartsOn]");
            table.HasCheckConstraint("CK_Periods_Prepared", "[PreparedByUserId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Periods_Status", PeriodStatusCheck);
            table.HasCheckConstraint("CK_Periods_Version", "[Version] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.StartsOn).HasColumnType("date");
        entity.Property(x => x.EndsOn).HasColumnType("date");
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.StartsOn, x.EndsOn });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Q-19: the filtered unique index that keeps one opening journal per company and currency.</summary>
    internal const string OpeningJournalIndex = "UX_Journals_Opening";

    internal const string OpeningJournalFilter = "[Kind] = 1 AND [PostingPurpose] = N'accounting.opening-balance'";

    private void ConfigureJournals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<JournalRow>();
        entity.ToTable("Journals", Schema, table =>
        {
            table.HasCheckConstraint("CK_Journals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PeriodId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Journals_Kind",
                "([Kind] = 1 AND [LinkedJournalId] IS NULL AND [CorrectionId] IS NULL) OR "
                + "([Kind] = 2 AND [LinkedJournalId] IS NOT NULL AND [CorrectionId] IS NULL) OR "
                + "([Kind] = 3 AND [LinkedJournalId] IS NOT NULL AND [CorrectionId] IS NOT NULL "
                + "AND [CorrectionId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_Journals_Text",
                "LEN([PostingPurpose]) > 0 AND LEN([PostingRuleVersion]) > 0 AND LEN([StoredBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.PostingPurpose).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PostingRuleVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.TransactionDate).HasColumnType("date");
        entity.Property(x => x.AccountingDate).HasColumnType("date");
        entity.Property(x => x.ValueDate).HasColumnType("date");
        entity.Property(x => x.StoredBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.SourceId, x.PostingPurpose })
            .IsUnique()
            .HasFilter("[Kind] = 1")
            .HasDatabaseName("UX_Journals_Original");
        entity.HasIndex(x => new { x.CompanyId, x.LinkedJournalId })
            .IsUnique()
            .HasFilter("[Kind] = 2")
            .HasDatabaseName("UX_Journals_Reversal");
        entity.HasIndex(x => new { x.CompanyId, x.CorrectionId })
            .IsUnique()
            .HasFilter("[CorrectionId] IS NOT NULL")
            .HasDatabaseName("UX_Journals_Correction");
        // Q-19: one opening journal per company and currency, held by the database under a race.
        entity.HasIndex(x => new { x.CompanyId, x.CurrencyId })
            .IsUnique()
            .HasFilter(OpeningJournalFilter)
            .HasDatabaseName(OpeningJournalIndex);
        entity.HasIndex(x => new { x.CompanyId, x.PeriodId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PeriodRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LinkedJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureJournalLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<JournalLineRow>();
        entity.ToTable("JournalLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_JournalLines_LineNumber", "[LineNumber] >= 1");
            table.HasCheckConstraint("CK_JournalLines_Account", "[AccountId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_JournalLines_OneSide",
                "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)");
        });
        entity.HasKey(x => new { x.CompanyId, x.JournalId, x.LineNumber });
        entity.Property(x => x.Debit).HasPrecision(38, 18);
        entity.Property(x => x.Credit).HasPrecision(38, 18);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureDeliveries(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DeliveryRow>();
        entity.ToTable("Deliveries", Schema, table =>
        {
            table.HasCheckConstraint("CK_Deliveries_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([Consumer]) > 0 AND LEN([MessageId]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Deliveries_Outcome",
                "([OutcomeKind] IN (1, 3, 6) AND [JournalId] IS NOT NULL AND [QueueEntryJson] IS NULL) OR "
                + "([OutcomeKind] IN (4, 5) AND [JournalId] IS NULL AND [QueueEntryJson] IS NOT NULL AND ISJSON([QueueEntryJson]) = 1)");
            table.HasCheckConstraint("CK_Deliveries_RequestHash", "LEN([RequestHash]) = 64");
        });
        entity.HasKey(x => new { x.CompanyId, x.Consumer, x.MessageId });
        entity.Property(x => x.Consumer).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.MessageId).HasMaxLength(200).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.QueueEntryJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.JournalId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePostingExceptions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PostingExceptionRow>();
        entity.ToTable("PostingExceptions", Schema, table =>
        {
            table.HasCheckConstraint("CK_PostingExceptions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([PostingPurpose]) > 0 AND LEN([PostingRuleVersion]) > 0 AND LEN([FirstMessageId]) > 0");
            table.HasCheckConstraint("CK_PostingExceptions_Status", "[Status] IN (1, 2)");
            table.HasCheckConstraint("CK_PostingExceptions_Keys", "ISJSON([MissingMappingKeysJson]) = 1");
            table.HasCheckConstraint("CK_PostingExceptions_Version", "[Version] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.SourceId, x.PostingPurpose });
        entity.Property(x => x.PostingPurpose).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PostingRuleVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.MissingMappingKeysJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.FirstMessageId).HasMaxLength(200).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePendingValuations(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PendingValuationRow>();
        entity.ToTable("PendingValuations", Schema, table =>
        {
            table.HasCheckConstraint("CK_PendingValuations_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([PostingPurpose]) > 0 AND LEN([PostingRuleVersion]) > 0 AND LEN([FirstMessageId]) > 0");
            table.HasCheckConstraint("CK_PendingValuations_Status", "[Status] IN (1, 2)");
            table.HasCheckConstraint("CK_PendingValuations_Lines", "[LinesAwaitingAmount] >= 1");
            table.HasCheckConstraint("CK_PendingValuations_Version", "[Version] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.SourceId, x.PostingPurpose });
        entity.Property(x => x.PostingPurpose).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PostingRuleVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.FirstMessageId).HasMaxLength(200).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureCommands(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingCommandRow>();
        entity.ToTable("Commands", Schema, table =>
        {
            table.HasCheckConstraint("CK_Commands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Commands_KeyHash", "LEN([IdempotencyKeyHash]) = 64");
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
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureNormalJournalDrafts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<NormalJournalDraftRow>();
        entity.ToTable("NormalJournalDrafts", Schema, table =>
        {
            table.HasCheckConstraint("CK_NormalJournalDrafts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PreparedByUserId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AccountPlanApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PostingRuleApprovedByUserId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_NormalJournalDrafts_Text",
                "LEN([Consumer]) > 0 AND LEN([MessageId]) > 0 AND LEN([PostingPurpose]) > 0 "
                + "AND LEN([PostingRuleVersion]) > 0 AND LEN([AccountPlanSourceVersion]) > 0");
            table.HasCheckConstraint("CK_NormalJournalDrafts_Hashes",
                "LEN([ContentHash]) = 64 AND LEN([AccountPlanSourceSha256]) = 64");
            table.HasCheckConstraint("CK_NormalJournalDrafts_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_NormalJournalDrafts_Status", NormalJournalDraftStatusCheck);
            table.HasCheckConstraint("CK_NormalJournalDrafts_SupportingDocument", NormalJournalDraftSupportingDocumentCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.ContentHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.Consumer).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.MessageId).HasMaxLength(200).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PostingPurpose).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PostingRuleVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.AccountPlanSourceVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.AccountPlanSourceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.TransactionDate).HasColumnType("date");
        entity.Property(x => x.AccountingDate).HasColumnType("date");
        entity.Property(x => x.ValueDate).HasColumnType("date");
        entity.Property(x => x.SupportingDocumentType).HasMaxLength(Application.NormalJournalSupportingDocumentRulesV1.TypeMaximumLength);
        entity.Property(x => x.SupportingDocumentNumber).HasMaxLength(Application.NormalJournalSupportingDocumentRulesV1.NumberMaximumLength);
        entity.Property(x => x.SupportingDocumentDate).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(Application.NormalJournalDraftReasonRulesV1.MaximumLength);
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.AccountingDate });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PostedJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureNormalJournalDraftLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<NormalJournalDraftLineRow>();
        entity.ToTable("NormalJournalDraftLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_NormalJournalDraftLines_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_NormalJournalDraftLines_Line", "[LineNumber] >= 1 AND LEN([MappingKey]) > 0");
            table.HasCheckConstraint("CK_NormalJournalDraftLines_Value", "[Side] IN (1, 2) AND [Amount] > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.DraftId, x.LineNumber });
        entity.Property(x => x.MappingKey).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Amount).HasPrecision(38, 18);
        entity.HasOne<NormalJournalDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureJournalReversalProposals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingJournalReversalProposalRow>();
        entity.ToTable("JournalReversalProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_JournalReversalProposals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceJournalId] <> '00000000-0000-0000-0000-000000000000' AND [PeriodId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProposedByUserId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_JournalReversalProposals_Text", "LEN([Reason]) > 0");
            table.HasCheckConstraint("CK_JournalReversalProposals_Version", "[Version] >= 1");
            // FNS-D238 (S26b): status 4 waits for the General Manager; nothing is decided or posted yet.
            table.HasCheckConstraint("CK_JournalReversalProposals_Status", JournalReversalProposalStatusCheck);
            table.HasCheckConstraint("CK_JournalReversalProposals_MakerChecker",
                "[DecidedByUserId] IS NULL OR [DecidedByUserId] <> [ProposedByUserId]");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.TransactionDate).HasColumnType("date");
        entity.Property(x => x.AccountingDate).HasColumnType("date");
        entity.Property(x => x.ValueDate).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1024).IsRequired();
        entity.Property(x => x.DecisionReason).HasMaxLength(1024);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.AccountingDate });
        entity.HasIndex(x => new { x.CompanyId, x.SourceJournalId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureApprovedSourceCatalogs(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ApprovedAccountingSourceCatalogRow>();
        entity.ToTable("ApprovedSourceCatalogs", Schema, table =>
        {
            table.HasCheckConstraint("CK_ApprovedSourceCatalogs_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PreparedByUserId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ApprovedSourceCatalogs_Status",
                "([Status] = 1 AND [CatalogVersion] IS NULL AND [ActivatedByUserId] IS NULL AND [ActivatedAtUtc] IS NULL) OR "
                + "([Status] IN (2, 3) AND [CatalogVersion] IS NOT NULL AND [CatalogVersion] >= 1 AND [ActivatedByUserId] IS NOT NULL "
                + "AND [ActivatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ActivatedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint("CK_ApprovedSourceCatalogs_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_ApprovedSourceCatalogs_Hashes",
                "LEN([AccountsSourceSha256]) = 64 AND LEN([PostingMappingsSourceSha256]) = 64");
            table.HasCheckConstraint("CK_ApprovedSourceCatalogs_Text",
                "LEN([TemplateVersion]) > 0 AND LEN([AccountPlanSourceVersion]) > 0 AND ISJSON([PackageJson]) = 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.TemplateVersion).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.AccountPlanSourceVersion).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.AccountsSourceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.PostingMappingsSourceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.PackageJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.Status })
            .IsUnique()
            .HasFilter("[Status] = 2")
            .HasDatabaseName("UX_ApprovedSourceCatalogs_Active");
        entity.HasIndex(x => new { x.CompanyId, x.CatalogVersion })
            .IsUnique()
            .HasFilter("[CatalogVersion] IS NOT NULL")
            .HasDatabaseName("UX_ApprovedSourceCatalogs_Version");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePostingAccountMappingVersions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingPostingAccountMappingVersionRow>();
        entity.ToTable("PostingAccountMappingVersions", Schema, table =>
        {
            table.HasCheckConstraint("CK_PostingAccountMappingVersions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [MappingVersion] >= 1 "
                + "AND [PreparedByUserId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PostingAccountMappingVersions_Status", PostingAccountMappingVersionStatusCheck);
            table.HasCheckConstraint("CK_PostingAccountMappingVersions_MakerChecker",
                PostingAccountMappingVersionMakerCheckerCheck);
            table.HasCheckConstraint("CK_PostingAccountMappingVersions_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_PostingAccountMappingVersions_Plan",
                "LEN([AccountPlanSourceVersion]) > 0 AND LEN([AccountPlanSourceSha256]) = 64");
        });
        entity.HasKey(x => new { x.CompanyId, x.MappingVersion });
        entity.Property(x => x.MappingVersion).ValueGeneratedNever();
        entity.Property(x => x.EffectiveFrom).HasColumnType("date");
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.AccountPlanSourceVersion).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.AccountPlanSourceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
        // One active version per company, under any race.
        entity.HasIndex(x => x.CompanyId)
            .IsUnique()
            .HasFilter("[Status] = 2")
            .HasDatabaseName("UX_PostingAccountMappingVersions_Active");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePostingAccountMappingRows(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingPostingAccountMappingEntryRow>();
        entity.ToTable("PostingAccountMappingRows", Schema, table =>
        {
            table.HasCheckConstraint("CK_PostingAccountMappingRows_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [MappingVersion] >= 1 AND [LineNumber] >= 1 "
                + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PostingAccountMappingRows_Key", PostingAccountMappingRowKeyCheck);
            table.HasCheckConstraint("CK_PostingAccountMappingRows_Text",
                "LEN([AccountCode]) > 0 AND ([ItemType] IS NULL OR LEN([ItemType]) > 0) "
                + "AND ([LinePurpose] IS NULL OR LEN([LinePurpose]) > 0)");
            table.HasCheckConstraint("CK_PostingAccountMappingRows_VatRate", PostingAccountMappingRowVatRateCheck);
            table.HasCheckConstraint("CK_PostingAccountMappingRows_FinanceSelector", PostingAccountMappingRowFinanceSelectorCheck);
            table.HasCheckConstraint("CK_PostingAccountMappingRows_ProductFamily", PostingAccountMappingRowProductFamilyCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.MappingVersion, x.LineNumber });
        entity.Property(x => x.Purpose).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.MappingKey).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ItemType).HasMaxLength(64).UseCollation(IdentityCollation);
        entity.Property(x => x.LinePurpose).HasMaxLength(64).UseCollation(IdentityCollation);
        entity.Property(x => x.AccountCode).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.VatRateCode).HasMaxLength(64).UseCollation(IdentityCollation);
        // Deliberately unfiltered: NULL selectors compare equal in a SQL Server unique index, so each
        // combination of named and unnamed selectors exists at most once per version.
        entity.HasIndex(x => new
            {
                x.CompanyId, x.MappingVersion, x.Purpose, x.MappingKey, x.ItemType, x.LinePurpose, x.IsExport, x.VatRateCode,
                x.TreasuryAccountId, x.ExpenseItemId, x.CostCenterDepartmentId, x.ProductFamilyId,
            })
            .IsUnique()
            .HasFilter(null)
            .HasDatabaseName("UX_PostingAccountMappingRows_Selector");
        entity.HasOne<AccountingPostingAccountMappingVersionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MappingVersion })
            .HasPrincipalKey(x => new { x.CompanyId, x.MappingVersion })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureSourceDocumentAdmissions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingSourceDocumentAdmissionRow>();
        entity.ToTable("SourceDocumentAdmissions", Schema, table =>
        {
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [SourceActorId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [FinalizedVersion] >= 1 AND LEN([DocumentKind]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_Status", SourceDocumentAdmissionStatusCheck);
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_Attempts", "[AttemptCount] >= 1 AND [Version] >= 1");
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_Hashes",
                "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_Request", SourceDocumentAdmissionRequestCheck);
            table.HasCheckConstraint("CK_SourceDocumentAdmissions_OwnerProfile", SourceDocumentAdmissionOwnerProfileCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.SourceDocumentId });
        entity.Property(x => x.SourceDocumentId).ValueGeneratedNever();
        entity.Property(x => x.DocumentKind).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.ReasonCode).HasMaxLength(64).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.RequestJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.OwnerProfileId).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.OwnerProfileVersion).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.HasIndex(x => new { x.CompanyId, x.IdempotencyKeyHash }).IsUnique()
            .HasDatabaseName("UX_SourceDocumentAdmissions_Key");
        entity.HasIndex(x => new { x.CompanyId, x.DocumentKind, x.InvoiceId, x.FinalizedVersion }).IsUnique()
            .HasDatabaseName("UX_SourceDocumentAdmissions_Document");
        entity.HasIndex(x => new { x.CompanyId, x.VoucherDraftId }).IsUnique()
            .HasFilter("[VoucherDraftId] IS NOT NULL")
            .HasDatabaseName("UX_SourceDocumentAdmissions_Draft");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AccountingSourceDocumentVoucherDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.VoucherDraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureSourceDocumentVoucherDrafts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingSourceDocumentVoucherDraftRow>();
        entity.ToTable("SourceDocumentVoucherDrafts", Schema, table =>
        {
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceActorId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [FinalizedVersion] >= 1 AND [MappingVersion] >= 1");
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Status",
                SourceVoucherLifecycleStatusCheck);
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Amounts",
                "[DocumentNet] >= 0 AND [DocumentVat] >= 0 AND [DocumentWithholding] >= 0 AND [DocumentPayable] >= 0 "
                + "AND [FunctionalNet] >= 0 AND [FunctionalVat] >= 0 AND [FunctionalWithholding] >= 0 AND [FunctionalPayable] >= 0 "
                + "AND [FunctionalWithholding] <= [FunctionalVat] AND [FunctionalPayable] = [FunctionalNet] + [FunctionalVat] - [FunctionalWithholding]");
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Owner", SourceVoucherOwnerCheck);
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_FinanceAmounts", SourceVoucherFinanceAmountsCheck);
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Return", SourceVoucherReturnCheck);
            table.HasCheckConstraint("CK_SourceDocumentVoucherDrafts_Advance", SourceVoucherAdvanceCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.DocumentKind).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ExchangeRate).HasMaxLength(40).IsUnicode(false);
        entity.Property(x => x.FiscalClassificationVersionsJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.OfficialInvoiceNo).HasMaxLength(256);
        entity.Property(x => x.ReturnReason).HasMaxLength(AccountingSourceVoucherReturnRulesV1.ReasonMaximumLength);
        entity.Property(x => x.DocumentDate).HasColumnType("date");
        entity.Property(x => x.DueDate).HasColumnType("date");
        entity.Property(x => x.DocumentNet).HasPrecision(38, 18);
        entity.Property(x => x.DocumentVat).HasPrecision(38, 18);
        entity.Property(x => x.DocumentWithholding).HasPrecision(38, 18);
        entity.Property(x => x.DocumentPayable).HasPrecision(38, 18);
        entity.Property(x => x.AdvanceAmount).HasPrecision(38, 18);
        entity.Property(x => x.FunctionalNet).HasPrecision(38, 18);
        entity.Property(x => x.FunctionalVat).HasPrecision(38, 18);
        entity.Property(x => x.FunctionalWithholding).HasPrecision(38, 18);
        entity.Property(x => x.FunctionalPayable).HasPrecision(38, 18);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // A closed voucher stays as history: a document has at most one voucher that is open or posted.
        entity.HasIndex(x => new { x.CompanyId, x.SourceDocumentId }).IsUnique()
            .HasFilter("[Status] <> 3")
            .HasDatabaseName("UX_SourceDocumentVoucherDrafts_Source");
        entity.HasOne<JournalRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PeriodRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureSourceDocumentVoucherDraftLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingSourceDocumentVoucherDraftLineRow>();
        entity.ToTable("SourceDocumentVoucherDraftLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_SourceDocumentVoucherDraftLines_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000' AND [LineNumber] >= 1 "
                + "AND ([SourceLineNumber] IS NULL OR [SourceLineNumber] >= 1) AND LEN([MappingKey]) > 0");
            table.HasCheckConstraint("CK_SourceDocumentVoucherDraftLines_Side", "[Side] IN (1, 2)");
            table.HasCheckConstraint("CK_SourceDocumentVoucherDraftLines_Amount", "[Amount] > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.DraftId, x.LineNumber });
        entity.Property(x => x.MappingKey).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.VatRateCode).HasMaxLength(64).UseCollation(IdentityCollation);
        entity.Property(x => x.Amount).HasPrecision(38, 18);
        entity.HasOne<AccountingSourceDocumentVoucherDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        AccountingAuditEventTenantGuard.Validate(this, companyContext);
        ValidateFiscalCorrections();
        foreach (var revision in ChangeTracker.Entries<AccountingFiscalClassificationRevisionRow>().Where(x => x.State == EntityState.Added))
            _ = AccountingFiscalClassificationSharesStoreV1.Restore(revision.Entity);

        foreach (var entry in ChangeTracker.Entries<IAccountingTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Muhasebe kayıtları silinmez; düzeltme yeni bir fiştir.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Muhasebe kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Muhasebe kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            if (entry.State == EntityState.Modified)
            {
                ValidatePeriodLifecycleChange(entry);
                if (entry.Entity is ManufacturingCostDifferenceRow difference) ValidateCostDifferenceChange(entry, difference);
                if (entry.Entity is AccountingSourceDocumentVoucherDraftRow voucher) ValidateSourceVoucherChange(entry, voucher);
                string[] allowed = entry.Entity switch
                {
                    AccountingPeriodClosureRow => [nameof(AccountingPeriodClosureRow.ReopeningId), nameof(AccountingPeriodClosureRow.ReopenedBy),
                        nameof(AccountingPeriodClosureRow.ReopenedAtUtc)],
                    AccountingPeriodReopeningRow => [nameof(AccountingPeriodReopeningRow.ApprovedBy), nameof(AccountingPeriodReopeningRow.ApprovedAtUtc)],
                    ManufacturingCostDifferenceRow => CostDifferenceMutableFields,
                    AccountingSourceDocumentVoucherDraftRow => SourceVoucherMutableFields,
                    AccountingFinanceRejectionReversalRow => FinanceRejectionReversalMutableFields,
                    AccountingFinanceRejectionReplayRow => FinanceRejectionReplayMutableFields,
                    AccountingJournalReversalGeneralManagerStepRow => JournalReversalGeneralManagerStepMutableFields,
                    AccountingNormalJournalDraftGeneralManagerStepRow => NormalJournalDraftGeneralManagerStepMutableFields,
                    PeriodCalendarRow => [nameof(PeriodCalendarRow.UpdatedAtUtc)],
                    // Ö4 / FNS-D42: opening, closing, and separately approved reopening;
                    // each close/reopening keeps its immutable source/history rows.
                    PeriodRow => [nameof(PeriodRow.Status), nameof(PeriodRow.ApprovedByUserId), nameof(PeriodRow.ApprovedAtUtc),
                        nameof(PeriodRow.ClosedByUserId), nameof(PeriodRow.ClosedAtUtc), nameof(PeriodRow.UpdatedAtUtc)],
                    PostingExceptionRow => [nameof(PostingExceptionRow.Status), nameof(PostingExceptionRow.PostingRuleVersion),
                        nameof(PostingExceptionRow.MissingMappingKeysJson), nameof(PostingExceptionRow.FirstMessageId),
                        nameof(PostingExceptionRow.UpdatedAtUtc)],
                    PendingValuationRow => [nameof(PendingValuationRow.Status), nameof(PendingValuationRow.PostingRuleVersion),
                        nameof(PendingValuationRow.LinesAwaitingAmount), nameof(PendingValuationRow.FirstMessageId),
                        nameof(PendingValuationRow.UpdatedAtUtc)],
                    NormalJournalDraftRow => [nameof(NormalJournalDraftRow.Status), nameof(NormalJournalDraftRow.ApprovedByUserId),
                        nameof(NormalJournalDraftRow.ApprovedAtUtc), nameof(NormalJournalDraftRow.PeriodId),
                        nameof(NormalJournalDraftRow.PostedJournalId), nameof(NormalJournalDraftRow.UpdatedAtUtc)],
                    AccountingFiscalCorrectionRow => [nameof(AccountingFiscalCorrectionRow.Status), nameof(AccountingFiscalCorrectionRow.DecidedBy),
                        nameof(AccountingFiscalCorrectionRow.DecidedAtUtc), nameof(AccountingFiscalCorrectionRow.DecisionReason), nameof(AccountingFiscalCorrectionRow.CorrectionJournalId)],
                    AccountingJournalReversalProposalRow => [nameof(AccountingJournalReversalProposalRow.Status),
                        nameof(AccountingJournalReversalProposalRow.ReversalJournalId),
                        nameof(AccountingJournalReversalProposalRow.DecidedByUserId),
                        nameof(AccountingJournalReversalProposalRow.DecidedAtUtc),
                        nameof(AccountingJournalReversalProposalRow.DecisionReason)],
                    ApprovedAccountingSourceCatalogRow => [nameof(ApprovedAccountingSourceCatalogRow.Status),
                        nameof(ApprovedAccountingSourceCatalogRow.CatalogVersion),
                        nameof(ApprovedAccountingSourceCatalogRow.ActivatedByUserId),
                        nameof(ApprovedAccountingSourceCatalogRow.ActivatedAtUtc),
                        nameof(ApprovedAccountingSourceCatalogRow.UpdatedAtUtc)],
                    // B-04a: a mapping version changes only by its activation or supersession; its rows never.
                    AccountingPostingAccountMappingVersionRow => [nameof(AccountingPostingAccountMappingVersionRow.Status),
                        nameof(AccountingPostingAccountMappingVersionRow.ActivatedByUserId),
                        nameof(AccountingPostingAccountMappingVersionRow.ActivatedAtUtc),
                        nameof(AccountingPostingAccountMappingVersionRow.UpdatedAtUtc)],
                    // KIM-D152: a proposal takes one decision; an approved row only makes room for its successor. What was proposed never changes.
                    AccountingTwoPersonRuleRow => entry.Property(nameof(AccountingTwoPersonRuleRow.Status)).OriginalValue switch
                    {
                        (int)AccountingRuleDecisionStatusV1.Proposed => [nameof(AccountingTwoPersonRuleRow.Status), nameof(AccountingTwoPersonRuleRow.DecidedByUserId),
                            nameof(AccountingTwoPersonRuleRow.DecidedAtUtc), nameof(AccountingTwoPersonRuleRow.DecisionNote)],
                        (int)AccountingRuleDecisionStatusV1.Approved => [nameof(AccountingTwoPersonRuleRow.Status)],
                        _ => Array.Empty<string>(),
                    },
                    // B-04b: an admission changes only by its attempt facts and its final answer; the draft and its lines never.
                    AccountingSourceDocumentAdmissionRow => [nameof(AccountingSourceDocumentAdmissionRow.Status),
                        nameof(AccountingSourceDocumentAdmissionRow.ReasonCode),
                        nameof(AccountingSourceDocumentAdmissionRow.VoucherDraftId),
                        nameof(AccountingSourceDocumentAdmissionRow.AttemptCount),
                        nameof(AccountingSourceDocumentAdmissionRow.LastAttemptedAtUtc),
                        nameof(AccountingSourceDocumentAdmissionRow.CorrelationId),
                        nameof(AccountingSourceDocumentAdmissionRow.UpdatedAtUtc),
                        // AG-067: only a return that waited without its lines may take the hash of the offer that carries them.
                        // FNS-D259: likewise only a foreign movement that waited for its TL amount may take the one that carries it.
                        .. entry.Property(nameof(AccountingSourceDocumentAdmissionRow.ReasonCode)).OriginalValue is string held
                            && held is AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending
                                or AccountingSourceDocumentAdmissionReasonsV1.FinanceTlPending
                                or AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending
                            ? new[] { nameof(AccountingSourceDocumentAdmissionRow.RequestHash), nameof(AccountingSourceDocumentAdmissionRow.RequestJson) }
                            : [],
                        // AG-078: content once stored never changes; a row that waited without it may take it once.
                        .. entry.Property(nameof(AccountingSourceDocumentAdmissionRow.RequestJson)).OriginalValue is null
                            ? new[] { nameof(AccountingSourceDocumentAdmissionRow.RequestJson) }
                            : []],
                    // İP-08 / M1: a control-account row only moves through its maker-checker state (a waiting change and its
                    // approval, FNS-D140); account, kind, scope and currency never change.
                    AccountingSubledgerControlAccountRow => [nameof(AccountingSubledgerControlAccountRow.IsActive),
                        nameof(AccountingSubledgerControlAccountRow.UpdatedByUserId),
                        nameof(AccountingSubledgerControlAccountRow.UpdatedAtUtc),
                        nameof(AccountingSubledgerControlAccountRow.PendingIsActive),
                        nameof(AccountingSubledgerControlAccountRow.RequestedByUserId),
                        nameof(AccountingSubledgerControlAccountRow.RequestedAtUtc),
                        nameof(AccountingSubledgerControlAccountRow.ApprovedByUserId),
                        nameof(AccountingSubledgerControlAccountRow.ApprovedAtUtc),
                        nameof(AccountingSubledgerControlAccountRow.ApprovedRequestedByUserId)],
                    // YOL-D151 / kural: a root row moves only through the same maker-checker state; its code and class never.
                    AccountingAccountRootRow => [nameof(AccountingAccountRootRow.IsActive),
                        nameof(AccountingAccountRootRow.UpdatedByUserId),
                        nameof(AccountingAccountRootRow.UpdatedAtUtc),
                        nameof(AccountingAccountRootRow.PendingIsActive),
                        nameof(AccountingAccountRootRow.RequestedByUserId),
                        nameof(AccountingAccountRootRow.RequestedAtUtc),
                        nameof(AccountingAccountRootRow.ApprovedByUserId),
                        nameof(AccountingAccountRootRow.ApprovedAtUtc),
                        nameof(AccountingAccountRootRow.ApprovedRequestedByUserId)],
                    // YOL-D151: a code's purpose row changes only its purpose and who/when chose it (under its version); the
                    // purpose history rows never change (append-only).
                    AccountingOpeningStockPurposeRow => [nameof(AccountingOpeningStockPurposeRow.Purpose),
                        nameof(AccountingOpeningStockPurposeRow.ChosenByUserId),
                        nameof(AccountingOpeningStockPurposeRow.ChosenAtUtc)],
                    // Q-19 küçük paket (a): the opening cutoff definition only moves through its maker-checker state.
                    AccountingOpeningCutoffDateRow => [nameof(AccountingOpeningCutoffDateRow.CutoffDate),
                        nameof(AccountingOpeningCutoffDateRow.Status),
                        nameof(AccountingOpeningCutoffDateRow.ProposedCutoffDate),
                        nameof(AccountingOpeningCutoffDateRow.ProposedByUserId),
                        nameof(AccountingOpeningCutoffDateRow.ProposedAtUtc),
                        nameof(AccountingOpeningCutoffDateRow.ApprovedByUserId),
                        nameof(AccountingOpeningCutoffDateRow.ApprovedAtUtc),
                        nameof(AccountingOpeningCutoffDateRow.ApprovedProposedByUserId),
                        nameof(AccountingOpeningCutoffDateRow.UpdatedByUserId),
                        nameof(AccountingOpeningCutoffDateRow.UpdatedAtUtc)],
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
                        "Muhasebe kaydının yalnız izinli alanı değişir; fişler, satırlar ve teslimat kayıtları değişmez.");
                }
            }
        }
    }
}
