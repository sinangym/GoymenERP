using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// The persistent model without a database: schema, tenant filters, the R4 unique identities,
/// the snapshot and the write guard, which refuses before any connection is opened. What SQL
/// Server itself enforces is proven by the relational acceptance tests, not here.
/// </summary>
public sealed class AccountingPersistenceModelTests
{
    private static readonly Guid CompanyA = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
    private static readonly Guid CompanyB = Guid.Parse("b0000000-0000-0000-0000-00000000000b");
    private static readonly DateTimeOffset At = new DateTimeOffset(2026, 9, 18, 9, 0, 0, TimeSpan.Zero);

    private static readonly Type[] TenantRows =
    [
        typeof(PeriodCalendarRow), typeof(PeriodRow), typeof(JournalRow), typeof(JournalLineRow), typeof(DeliveryRow),
        typeof(AccountingPeriodClosureRow), typeof(AccountingPeriodReopeningRow),
        typeof(PostingExceptionRow), typeof(PendingValuationRow), typeof(AccountingCommandRow),
        typeof(NormalJournalDraftRow), typeof(NormalJournalDraftLineRow),
        typeof(AccountingPostingAccountMappingVersionRow), typeof(AccountingPostingAccountMappingEntryRow),
        typeof(AccountingSourceDocumentAdmissionRow), typeof(AccountingSourceDocumentVoucherDraftRow),
        typeof(AccountingSourceDocumentVoucherDraftLineRow), typeof(AccountingFiscalClassificationRevisionRow),
        typeof(AccountingSourceInvoiceCancellationRow), typeof(AccountingFiscalCorrectionRow),
        typeof(ManufacturingCostDifferenceRow), typeof(CreditMovementProposalRow),
        typeof(InvoiceLineCogsProposalRow), typeof(InvoiceLineCogsRevisionRow),
        typeof(ManufacturingCostAttributionRow), typeof(ManufacturingCostAttributionShareRow), typeof(InvoiceCogsEconomicClaimRow),
        typeof(InvoiceCogsEconomicClaimSuccessionRow),
        typeof(PurchaseCostAttributionSourceRow), typeof(PurchaseCostAttributionCandidateRow), typeof(PurchaseCostAttributionApprovalRow),
        typeof(AccountingSubledgerControlAccountRow),
    ];

    [Fact]
    public void Purchase_cost_candidates_keep_real_receipt_roots_and_one_approval_per_actual_invoice_line_source()
    {
        using var context = Context();
        var candidates = context.Model.FindEntityType(typeof(PurchaseCostAttributionCandidateRow))!;
        Assert.Equal(["CompanyId", "SourceEventId", "InvoiceLineId", "AcceptanceId", "MovementId", "MovementLineNumber"],
            candidates.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.False(Assert.Single(candidates.GetIndexes(), x => x.Properties.Select(p => p.Name)
            .SequenceEqual(["CompanyId", "MovementId", "MovementLineNumber"])).IsUnique);
        var approval = context.Model.FindEntityType(typeof(PurchaseCostAttributionApprovalRow))!;
        Assert.Equal(["CompanyId", "SourceEventId", "InvoiceLineId"], approval.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.True(approval.FindProperty("JournalId")!.IsNullable);
        Assert.All(approval.GetForeignKeys(), x => Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior));
    }

    [Fact]
    public void Posted_cost_shares_allow_two_output_roots_on_one_physical_line_but_the_initial_economic_claim_is_unique()
    {
        using var context = Context();
        var shares = context.Model.FindEntityType(typeof(ManufacturingCostAttributionShareRow))!;
        Assert.Equal(["CompanyId", "SourceEventId", "OutputId", "MovementId", "MovementLineNumber"],
            shares.FindPrimaryKey()!.Properties.Select(x => x.Name));
        var lookup = Assert.Single(shares.GetIndexes(), x => x.Properties.Select(p => p.Name)
            .SequenceEqual(["CompanyId", "MovementId", "MovementLineNumber"]));
        Assert.False(lookup.IsUnique);
        var claims = context.Model.FindEntityType(typeof(InvoiceCogsEconomicClaimRow))!;
        Assert.Equal(["CompanyId", "MovementId", "MovementLineNumber"], claims.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.All(new[] { typeof(ManufacturingCostAttributionRow), typeof(ManufacturingCostAttributionShareRow), typeof(InvoiceCogsEconomicClaimRow) }, type =>
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
            Assert.All(entity.GetIndexes().Where(x => x.IsUnique), index => Assert.Equal("CompanyId", index.Properties[0].Name));
        });
    }

    [Fact]
    public void Purchase_cost_attribution_migration_is_append_only_and_refuses_rollback_before_any_evidence_is_dropped()
    {
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddPostedPurchaseCostAttribution();
        Assert.Equal(3, migration.UpOperations.OfType<CreateTableOperation>().Count());
        var triggers = migration.UpOperations.OfType<SqlOperation>().ToArray();
        Assert.Equal(3, triggers.Length);
        Assert.All(triggers, sql =>
        {
            Assert.Contains("AFTER UPDATE, DELETE", sql.Sql);
            Assert.Contains("THROW 51805", sql.Sql);
            Assert.Contains("THROW 51806", sql.Sql);
        });
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51804", down.Sql);
        Assert.Contains("PurchaseCostAttributionSources", down.Sql);
        Assert.Contains("PurchaseCostAttributionCandidates", down.Sql);
        Assert.Contains("PurchaseCostAttributionApprovals", down.Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(3, migration.DownOperations.OfType<DropTableOperation>().Count());
    }

    [Fact]
    public void Every_accounting_table_is_in_its_schema_and_filtered_by_the_active_company()
    {
        using var context = Context();
        foreach (var type in TenantRows)
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(AccountingDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.NotNull(entity.FindProperty("CompanyId"));
        }

        var audit = context.Model.FindEntityType(typeof(AuditEvent))!;
        Assert.Equal(("audit", "AuditEvents"), (audit.GetSchema(), audit.GetTableName()));
        Assert.Single(audit.GetDeclaredQueryFilters());
    }

    [Fact]
    public void The_r4_identities_are_unique_keys_of_the_company()
    {
        using var context = Context();
        var deliveries = context.Model.FindEntityType(typeof(DeliveryRow))!;
        Assert.Equal(["CompanyId", "Consumer", "MessageId"],
            deliveries.FindPrimaryKey()!.Properties.Select(property => property.Name));

        var journals = context.Model.FindEntityType(typeof(JournalRow))!;
        var original = Assert.Single(journals.GetIndexes(), index => index.GetDatabaseName() == "UX_Journals_Original");
        var reversal = Assert.Single(journals.GetIndexes(), index => index.GetDatabaseName() == "UX_Journals_Reversal");
        var correction = Assert.Single(journals.GetIndexes(), index => index.GetDatabaseName() == "UX_Journals_Correction");
        Assert.True(original.IsUnique && reversal.IsUnique && correction.IsUnique);
        Assert.Equal(["CompanyId", "SourceId", "PostingPurpose"], original.Properties.Select(property => property.Name));
        Assert.Equal("[Kind] = 1", original.GetFilter());
        Assert.Equal(["CompanyId", "LinkedJournalId"], reversal.Properties.Select(property => property.Name));
        Assert.Equal("[Kind] = 2", reversal.GetFilter());
        Assert.Equal(["CompanyId", "CorrectionId"], correction.Properties.Select(property => property.Name));
        Assert.Equal("[CorrectionId] IS NOT NULL", correction.GetFilter());
        // No group-wide identity: every unique identity starts with the company.
        Assert.All(journals.GetIndexes().Where(index => index.IsUnique),
            index => Assert.Equal("CompanyId", index.Properties[0].Name));
    }

    [Fact]
    public void Identity_texts_compare_exactly_and_the_period_is_a_concurrency_token()
    {
        using var context = Context();
        // Collation is design-time configuration; the read-optimized runtime model does not keep it.
        var designModel = context.GetService<IDesignTimeModel>().Model;
        foreach (var (type, property) in new[]
                 {
                     (typeof(JournalRow), nameof(JournalRow.PostingPurpose)),
                     (typeof(DeliveryRow), nameof(DeliveryRow.Consumer)),
                     (typeof(DeliveryRow), nameof(DeliveryRow.MessageId)),
                     (typeof(PostingExceptionRow), nameof(PostingExceptionRow.PostingPurpose)),
                     (typeof(PendingValuationRow), nameof(PendingValuationRow.PostingPurpose)),
                     (typeof(NormalJournalDraftRow), nameof(NormalJournalDraftRow.Consumer)),
                     (typeof(NormalJournalDraftRow), nameof(NormalJournalDraftRow.MessageId)),
                     (typeof(NormalJournalDraftRow), nameof(NormalJournalDraftRow.PostingPurpose)),
                     (typeof(NormalJournalDraftLineRow), nameof(NormalJournalDraftLineRow.MappingKey)),
                 })
        {
            Assert.Equal(AccountingDbContext.IdentityCollation,
                designModel.FindEntityType(type)!.FindProperty(property)!.GetCollation());
        }

        var periods = context.Model.FindEntityType(typeof(PeriodRow))!;
        Assert.True(periods.FindProperty(nameof(PeriodRow.Version))!.IsConcurrencyToken);
        Assert.True(periods.FindProperty(nameof(PeriodRow.RowVersion))!.IsConcurrencyToken);
        Assert.True(context.Model.FindEntityType(typeof(PeriodCalendarRow))!.FindProperty(nameof(PeriodCalendarRow.Version))!
            .IsConcurrencyToken);
        var drafts = context.Model.FindEntityType(typeof(NormalJournalDraftRow))!;
        Assert.True(drafts.FindProperty(nameof(NormalJournalDraftRow.Version))!.IsConcurrencyToken);
        Assert.True(drafts.FindProperty(nameof(NormalJournalDraftRow.RowVersion))!.IsConcurrencyToken);
    }

    [Fact]
    public void Journals_reference_their_period_and_linked_journal_by_company_and_id()
    {
        using var context = Context();
        var journals = context.Model.FindEntityType(typeof(JournalRow))!;
        Assert.Contains(journals.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(PeriodRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "PeriodId"]));
        Assert.Contains(journals.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(JournalRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "LinkedJournalId"]));
        var lines = context.Model.FindEntityType(typeof(JournalLineRow))!;
        Assert.Contains(lines.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(JournalRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "JournalId"]));
        var drafts = context.Model.FindEntityType(typeof(NormalJournalDraftRow))!;
        Assert.Contains(drafts.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(JournalRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "PostedJournalId"]));
        var draftLines = context.Model.FindEntityType(typeof(NormalJournalDraftLineRow))!;
        Assert.Contains(draftLines.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(NormalJournalDraftRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "DraftId"]));
    }

    [Fact]
    public void The_migration_is_discoverable_and_the_snapshot_matches_the_model()
    {
        using var context = Context();
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_InitialAccounting", StringComparison.Ordinal));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddDeliveryRequestHash", StringComparison.Ordinal));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddPeriodApproval", StringComparison.Ordinal));
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_AddNormalJournalDrafts", StringComparison.Ordinal));
        Assert.Equal([
                "20261117095844_AddInvoiceLineCogsCorrections", "20261117102540_AddFinanceJournalSources",
                "20261117123611_AddSourceVoucherLifecycle", "20261117154311_AddPeriodClosureCarryAndReopening",
                "20261117171929_WidenPostingMappingsToCogs", "20261117175214_AddInventoryCostProposals",
                "20261117190022_AddPostedManufacturingCostAttribution", "20261117194231_AddInventoryCostComponentRounding",
                "20261117205436_AddPostedPurchaseCostAttribution", "20261117213704_AllowCashExchangeJournalSources",
                "20261117223234_AddInventoryCostComponentCancellations", "20261117232712_AddInvoiceCogsClaimSuccessions",
                "20261126223339_AddStaleCostProposalClosure", "20261128190952_AddAccountingFiscalClassificationRevisions",
                "20261129111600_AddAccountingFiscalCorrections", "20261219173625_AddSubledgerControlAccounts",
                "20261220180933_AddFinanceRejectionReversals", "20261222124434_AddJournalReversalGeneralManagerStep",
                "20261222141444_AddFinanceRejectionTransferReversals", "20261222173848_AddFinanceSourceVouchers",
                "20261222205656_AddFinancePartyReversals", "20261222230911_AddOpeningJournalUniqueness",
                "20261222231513_AddNormalJournalDraftGeneralManagerStep", "20261223083714_AddEmployeeAdvanceFinanceRejectionReversalKind",
                "20261223083725_AddSourceVoucherReturnsAndWeighingDifference", "20261223120722_AddPartyAdvanceVouchers",
                "20261223121318_AddNormalJournalDraftSupportingDocument", "20261223122410_AddForeignJournalLines",
                "20261223155644_AddRejectedExpenseReceivable", "20261223173602_AddProductionCostFacts",
                "20261223183746_AddProductAccounts", "20261223184338_AddOpeningCutoffDates",
                "20261223220029_AddCostComparisonRecords", "20261223235150_AddPurchaseCostReversals",
                "20261224042524_AddStockClassTransfers"],
            context.Database.GetMigrations().TakeLast(35));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Cost_comparison_records_name_a_second_person_and_a_Down_refuses_before_it_drops()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingCostComparisonRecordRow))!;
        Assert.Equal(("CostComparisonRecords", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.Equal(new[] { AccountingDbContext.CostComparisonActCheck, AccountingDbContext.CostComparisonIdentityCheck }.Order(StringComparer.Ordinal),
            row.GetCheckConstraints().Select(check => check.Sql).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "CompanyId", "FromMonth", "ToMonth", "Sequence" }, Assert.Single(row.GetIndexes(), index => index.IsUnique).Properties.Select(property => property.Name));
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddCostComparisonRecords();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52757", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void Fiscal_corrections_preserve_company_source_journal_foreign_keys_cas_and_retained_snapshot_constraints()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingFiscalCorrectionRow))!;
        Assert.Equal("FiscalCorrections", row.GetTableName());
        Assert.Equal("accounting", row.GetSchema());
        Assert.Equal(new[] { "CompanyId", "Id" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        var version = row.FindProperty(nameof(AccountingFiscalCorrectionRow.Version))!;
        Assert.True(version.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.Never, version.ValueGenerated);
        Assert.Contains(row.GetIndexes(), index => index.Properties.Select(x => x.Name)
            .SequenceEqual(new[] { "CompanyId", "SourceJournalId", "SourceLineId", "Status" }));
        foreach (var journalKey in new[] { "SourceJournalId", "CorrectionJournalId" })
        {
            var key = Assert.Single(row.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(JournalRow)
                && foreignKey.Properties.Select(x => x.Name).SequenceEqual(new[] { "CompanyId", journalKey }));
            Assert.Equal(new[] { "CompanyId", "Id" }, key.PrincipalKey.Properties.Select(x => x.Name));
            Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
        }
        var hash = row.FindProperty(nameof(AccountingFiscalCorrectionRow.SnapshotHash))!;
        Assert.Equal(64, hash.GetMaxLength());
        Assert.False(hash.IsNullable);
        Assert.False(hash.IsUnicode());
        Assert.Equal("nvarchar(max)", row.FindProperty(nameof(AccountingFiscalCorrectionRow.SnapshotJson))!.GetColumnType());
        var checks = row.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(3, checks.Count);
        Assert.Contains("[Version] IN (1,2)", checks["CK_FiscalCorrections_Identity"], StringComparison.Ordinal);
        Assert.Contains("[Status] IN (1,2,3)", checks["CK_FiscalCorrections_Identity"], StringComparison.Ordinal);
        Assert.Equal("ISJSON([SnapshotJson]) = 1 AND LEN([SnapshotHash]) = 64", checks["CK_FiscalCorrections_Record"]);
        Assert.Contains("[DecidedBy] <> [PreparedBy]", checks["CK_FiscalCorrections_Decision"], StringComparison.Ordinal);
        Assert.Contains("[Status]=2 AND [CorrectionJournalId] IS NOT NULL", checks["CK_FiscalCorrections_Decision"], StringComparison.Ordinal);
        Assert.Contains("[Status]=3 AND [CorrectionJournalId] IS NULL", checks["CK_FiscalCorrections_Decision"], StringComparison.Ordinal);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddAccountingFiscalCorrections();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("FiscalCorrections", table.Name);
        Assert.Equal("accounting", table.Schema);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52420", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FiscalCorrections]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("HOLDLOCK", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("FiscalCorrections", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void Finance_rejection_reversals_keep_one_rejection_per_source_link_one_proposal_and_refuse_rollback_while_any_exists()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingFinanceRejectionReversalRow))!;
        Assert.Equal(("FinanceRejectionReversals", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Equal(new[] { "CompanyId", "EventId" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.True(row.FindProperty(nameof(AccountingFinanceRejectionReversalRow.RowVersion))!.IsConcurrencyToken);
        Assert.True(row.FindProperty(nameof(AccountingFinanceRejectionReversalRow.ProposalId))!.IsNullable);
        var source = Assert.Single(row.GetIndexes(), index => index.Properties.Select(x => x.Name)
            .SequenceEqual(new[] { "CompanyId", "SourceKind", "SourceId" }));
        Assert.True(source.IsUnique);
        var proposal = Assert.Single(row.GetIndexes(), index => index.Properties.Select(x => x.Name)
            .SequenceEqual(new[] { "CompanyId", "ProposalId" }));
        Assert.True(proposal.IsUnique);
        Assert.Equal("[ProposalId] IS NOT NULL", proposal.GetFilter());
        var key = Assert.Single(row.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(AccountingJournalReversalProposalRow));
        Assert.Equal(new[] { "CompanyId", "Id" }, key.PrincipalKey.Properties.Select(x => x.Name));
        Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
        var checks = row.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(6, checks.Count);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalIdentityCheck, checks["CK_FinanceRejectionReversals_Identity"]);
        Assert.Contains("[RejectedBy] <> [RecordedBy]", checks["CK_FinanceRejectionReversals_Identity"], StringComparison.Ordinal);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalKindCheck, checks["CK_FinanceRejectionReversals_Kind"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalReasonCheck, checks["CK_FinanceRejectionReversals_Reason"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalStatusCheck, checks["CK_FinanceRejectionReversals_Status"]);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceRejectionReversals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("FinanceRejectionReversals", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52618", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("FinanceRejectionReversals", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void Virman_and_exchange_rejections_keep_a_parent_row_for_the_book_value_part_a_replay_progress_row_and_refuse_rollback_while_any_exists()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(AccountingFinanceRejectionReversalRow))!;
        Assert.True(row.FindProperty(nameof(AccountingFinanceRejectionReversalRow.ParentEventId))!.IsNullable);
        var parent = Assert.Single(row.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(AccountingFinanceRejectionReversalRow));
        Assert.Equal(new[] { "CompanyId", "ParentEventId" }, parent.Properties.Select(x => x.Name));
        Assert.Equal(new[] { "CompanyId", "EventId" }, parent.PrincipalKey.Properties.Select(x => x.Name));
        Assert.Equal(DeleteBehavior.Restrict, parent.DeleteBehavior);
        var checks = row.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalParentCheck, checks["CK_FinanceRejectionReversals_Parent"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalKindCheck, checks["CK_FinanceRejectionReversals_Kind"]);
        Assert.StartsWith("[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value'",
            checks["CK_FinanceRejectionReversals_Kind"], StringComparison.Ordinal);
        Assert.Contains("[Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] IN ('cash-exchange', 'employee-advance')",
            checks["CK_FinanceRejectionReversals_Status"], StringComparison.Ordinal);

        var replay = model.FindEntityType(typeof(AccountingFinanceRejectionReplayRow))!;
        Assert.Equal(("FinanceRejectionReplays", "accounting"), (replay.GetTableName(), replay.GetSchema()));
        Assert.Equal(new[] { "CompanyId" }, replay.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(replay.GetDeclaredQueryFilters());
        Assert.True(replay.FindProperty(nameof(AccountingFinanceRejectionReplayRow.RowVersion))!.IsConcurrencyToken);
        Assert.True(replay.FindProperty(nameof(AccountingFinanceRejectionReplayRow.Position))!.IsNullable);
        Assert.Equal(256, replay.FindProperty(nameof(AccountingFinanceRejectionReplayRow.Position))!.GetMaxLength());
        Assert.True(replay.FindProperty(nameof(AccountingFinanceRejectionReplayRow.CompletedAtUtc))!.IsNullable);
        var replayChecks = replay.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.FinanceRejectionReplayCountsCheck, replayChecks["CK_FinanceRejectionReplays_Counts"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReplayCompletionCheck, replayChecks["CK_FinanceRejectionReplays_Completion"]);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceRejectionTransferReversals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("FinanceRejectionReplays", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(x => x.Name, x => x.Sql);
        // FNS-D252 widened status 6 to employee-advance (AddEmployeeAdvanceFinanceRejectionReversalKind); this migration's text stays.
        Assert.Equal("([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] = 'cash-exchange')", added["CK_FinanceRejectionReversals_Status"]);
        // S9p widened the kind check again (AddFinancePartyReversals); this migration's own text stays as it was applied.
        Assert.Equal("[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value')",
            added["CK_FinanceRejectionReversals_Kind"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalParentCheck, added["CK_FinanceRejectionReversals_Parent"]);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52620", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[SourceKind] <> 'expense-payment' OR [ParentEventId] IS NOT NULL OR [Status] = 6", guard.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FinanceRejectionReplays", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Party_reversals_name_their_reversal_movement_once_relax_the_identity_check_only_for_party_kinds_and_refuse_rollback_while_any_exists()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(AccountingFinanceRejectionReversalRow))!;
        foreach (var name in new[] { nameof(AccountingFinanceRejectionReversalRow.ReversalSourceId),
                     nameof(AccountingFinanceRejectionReversalRow.ReversalSourceVersion), nameof(AccountingFinanceRejectionReversalRow.OriginalSourceVersion),
                     nameof(AccountingFinanceRejectionReversalRow.OriginalRecordedBy), nameof(AccountingFinanceRejectionReversalRow.ReversalAmount),
                     nameof(AccountingFinanceRejectionReversalRow.ReversalCurrencyId), nameof(AccountingFinanceRejectionReversalRow.OriginalPreparedBy),
                     nameof(AccountingFinanceRejectionReversalRow.ReversesRecordedBy), nameof(AccountingFinanceRejectionReversalRow.ReversesPreparedBy),
                     nameof(AccountingFinanceRejectionReversalRow.ReversalPreparedBy) })
            Assert.True(row.FindProperty(name)!.IsNullable);
        // S9p part 2: the amount and currency the reversal takes back are kept exactly (fail-closed partial reversal guard).
        Assert.Equal((38, 18), (row.FindProperty(nameof(AccountingFinanceRejectionReversalRow.ReversalAmount))!.GetPrecision(),
            row.FindProperty(nameof(AccountingFinanceRejectionReversalRow.ReversalAmount))!.GetScale()));
        var reversal = Assert.Single(row.GetIndexes(), index => index.Properties.Select(x => x.Name)
            .SequenceEqual(new[] { "CompanyId", "ReversalSourceId" }));
        Assert.True(reversal.IsUnique);
        Assert.Equal("[ReversalSourceId] IS NOT NULL", reversal.GetFilter());
        var checks = row.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalPartyCheck, checks["CK_FinanceRejectionReversals_Party"]);
        Assert.EndsWith("AND ([RejectedBy] <> [RecordedBy] OR [SourceKind] IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset'))",
            checks["CK_FinanceRejectionReversals_Identity"], StringComparison.Ordinal);
        Assert.Contains("'party-payment'", checks["CK_FinanceRejectionReversals_Kind"], StringComparison.Ordinal);
        Assert.Contains("[Status] NOT IN (3,5) OR [OriginalRecordedBy] IS NOT NULL", checks["CK_FinanceRejectionReversals_Party"], StringComparison.Ordinal);
        Assert.Contains("[ReversalAmount] > 0 AND [ReversalCurrencyId] IS NOT NULL", checks["CK_FinanceRejectionReversals_Party"], StringComparison.Ordinal);
        // S9p part 2b / FNS-D237: only a bank receipt names a draft preparer, and it is known once a proposal stands.
        Assert.Contains("[Status] NOT IN (3,5) OR [SourceKind] <> 'party-bank-receipt' OR [OriginalPreparedBy] IS NOT NULL",
            checks["CK_FinanceRejectionReversals_Party"], StringComparison.Ordinal);
        Assert.Contains("[OriginalRecordedBy] IS NULL AND [OriginalPreparedBy] IS NULL", checks["CK_FinanceRejectionReversals_Party"], StringComparison.Ordinal);
        Assert.Contains("[ReversalAmount] IS NULL AND [ReversalCurrencyId] IS NULL)", checks["CK_FinanceRejectionReversals_Party"], StringComparison.Ordinal);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinancePartyReversals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(x => x.Name, x => x.Sql);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalPartyCheck, added["CK_FinanceRejectionReversals_Party"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalIdentityCheck, added["CK_FinanceRejectionReversals_Identity"]);
        // FNS-D252 widened the kind check again (AddEmployeeAdvanceFinanceRejectionReversalKind); this text stays as it was applied.
        Assert.Equal("[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value', "
            + "'party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset')", added["CK_FinanceRejectionReversals_Kind"]);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52623", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ReversalSourceId] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void General_manager_steps_keep_one_step_per_proposal_the_widened_status_checks_and_refuse_rollback_while_any_exists()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(AccountingJournalReversalGeneralManagerStepRow))!;
        Assert.Equal(("JournalReversalGeneralManagerSteps", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Equal(new[] { "CompanyId", "ProposalId" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.True(row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.RowVersion))!.IsConcurrencyToken);
        Assert.True(row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.LimitTl))!.IsNullable);
        Assert.Equal((19, 2), (row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.LimitTl))!.GetPrecision(),
            row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.LimitTl))!.GetScale()));
        Assert.Equal((38, 18), (row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.TotalDebit))!.GetPrecision(),
            row.FindProperty(nameof(AccountingJournalReversalGeneralManagerStepRow.TotalDebit))!.GetScale()));
        var key = Assert.Single(row.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(AccountingJournalReversalProposalRow));
        Assert.Equal(new[] { "CompanyId", "Id" }, key.PrincipalKey.Properties.Select(x => x.Name));
        Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
        var checks = row.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(4, checks.Count);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepIdentityCheck, checks["CK_JournalReversalGeneralManagerSteps_Identity"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepFactsCheck, checks["CK_JournalReversalGeneralManagerSteps_Facts"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepStatusCheck, checks["CK_JournalReversalGeneralManagerSteps_Status"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepMakerCheckerCheck,
            checks["CK_JournalReversalGeneralManagerSteps_MakerChecker"]);
        Assert.Contains("[DecidedBy] <> [ManagerApprovedBy]", checks["CK_JournalReversalGeneralManagerSteps_MakerChecker"], StringComparison.Ordinal);
        var proposals = model.FindEntityType(typeof(AccountingJournalReversalProposalRow))!.GetCheckConstraints()
            .ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.JournalReversalProposalStatusCheck, proposals["CK_JournalReversalProposals_Status"]);
        Assert.Contains("[Status] = 4 AND [ReversalJournalId] IS NULL", proposals["CK_JournalReversalProposals_Status"], StringComparison.Ordinal);
        Assert.Contains("[Status] IN (3,5) AND [ProposalId] IS NOT NULL", AccountingDbContext.FinanceRejectionReversalStatusCheck,
            StringComparison.Ordinal);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddJournalReversalGeneralManagerStep();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("JournalReversalGeneralManagerSteps", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(x => x.Name, x => x.Sql);
        Assert.Equal(AccountingDbContext.JournalReversalProposalStatusCheck, added["CK_JournalReversalProposals_Status"]);
        // S9b widened this check again (status 6); the S26b migration keeps the check it added.
        Assert.Equal("([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL)",
            added["CK_FinanceRejectionReversals_Status"]);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52628", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[JournalReversalGeneralManagerSteps] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[JournalReversalProposals] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 5", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("JournalReversalGeneralManagerSteps", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void S26c_normal_draft_general_manager_steps_keep_the_shared_checks_and_refuse_rollback_while_a_new_kind_step_exists()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var step = model.FindEntityType(typeof(AccountingNormalJournalDraftGeneralManagerStepRow))!;
        Assert.Equal(("accounting", "NormalJournalDraftGeneralManagerSteps"), (step.GetSchema(), step.GetTableName()));
        Assert.Equal(["CompanyId", "DraftId"], step.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.NotEmpty(step.GetDeclaredQueryFilters());
        var checks = step.GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.NormalJournalDraftGeneralManagerStepIdentityCheck,
            checks["CK_NormalJournalDraftGeneralManagerSteps_Identity"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepFactsCheck, checks["CK_NormalJournalDraftGeneralManagerSteps_Facts"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepStatusCheck, checks["CK_NormalJournalDraftGeneralManagerSteps_Status"]);
        Assert.Equal(AccountingDbContext.JournalReversalGeneralManagerStepMakerCheckerCheck,
            checks["CK_NormalJournalDraftGeneralManagerSteps_MakerChecker"]);
        Assert.Equal(AccountingDbContext.NormalJournalDraftStatusCheck, model.FindEntityType(typeof(NormalJournalDraftRow))!
            .GetCheckConstraints().Single(x => x.Name == "CK_NormalJournalDrafts_Status").Sql);
        Assert.Contains("[Status] IN (1, 3, 4) AND [ApprovedByUserId] IS NULL", AccountingDbContext.NormalJournalDraftStatusCheck,
            StringComparison.Ordinal);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddNormalJournalDraftGeneralManagerStep();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("NormalJournalDraftGeneralManagerSteps", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        Assert.Equal(AccountingDbContext.NormalJournalDraftStatusCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52630", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[NormalJournalDraftGeneralManagerSteps] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[NormalJournalDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] IN (3, 4)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] AS [rejection]", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("NormalJournalDraftGeneralManagerSteps", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void FNS_D264_adds_the_optional_supporting_document_all_or_none_and_refuses_rollback_while_a_draft_carries_one()
    {
        using var context = Context();
        var draft = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(NormalJournalDraftRow))!;
        foreach (var name in new[] { nameof(NormalJournalDraftRow.SupportingDocumentType), nameof(NormalJournalDraftRow.SupportingDocumentNumber),
            nameof(NormalJournalDraftRow.SupportingDocumentDate), nameof(NormalJournalDraftRow.SupportingAttachmentId),
            nameof(NormalJournalDraftRow.Reason) })
            Assert.True(draft.FindProperty(name)!.IsNullable, name);
        // FNS-D264 C: the preparer's reason, nullable, in the same not-yet-shipped migration.
        Assert.Equal(GoymenERP.Modules.Accounting.Application.NormalJournalDraftReasonRulesV1.MaximumLength, draft.FindProperty(nameof(NormalJournalDraftRow.Reason))!.GetMaxLength());
        Assert.Equal(100, draft.FindProperty(nameof(NormalJournalDraftRow.SupportingDocumentType))!.GetMaxLength());
        Assert.Equal(100, draft.FindProperty(nameof(NormalJournalDraftRow.SupportingDocumentNumber))!.GetMaxLength());
        Assert.Equal("date", draft.FindProperty(nameof(NormalJournalDraftRow.SupportingDocumentDate))!.GetColumnType());
        Assert.Equal(AccountingDbContext.NormalJournalDraftSupportingDocumentCheck,
            draft.GetCheckConstraints().Single(x => x.Name == "CK_NormalJournalDrafts_SupportingDocument").Sql);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddNormalJournalDraftSupportingDocument();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(5, migration.UpOperations.OfType<AddColumnOperation>().Count(x => x.IsNullable));
        Assert.Contains(migration.UpOperations.OfType<AddColumnOperation>(), x => x.Name == "Reason" && x.MaxLength == 500);
        Assert.Equal(AccountingDbContext.NormalJournalDraftSupportingDocumentCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52708", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[NormalJournalDrafts] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("OR [Reason] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("Reason", Assert.IsType<DropColumnOperation>(migration.DownOperations[1]).Name);
        Assert.Equal("CK_NormalJournalDrafts_SupportingDocument",
            Assert.IsType<DropCheckConstraintOperation>(migration.DownOperations[2]).Name);
        Assert.Equal(5, migration.DownOperations.OfType<DropColumnOperation>().Count());
    }

    [Fact]
    public void FNS_D252_widens_only_the_rejection_kind_check_with_employee_advance_and_refuses_rollback_while_such_a_row_exists()
    {
        using var context = Context();
        var checks = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingFinanceRejectionReversalRow))!
            .GetCheckConstraints().ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalKindCheck, checks["CK_FinanceRejectionReversals_Kind"]);
        Assert.Contains("'party-offset', 'employee-advance')", AccountingDbContext.FinanceRejectionReversalKindCheck, StringComparison.Ordinal);
        foreach (var other in new[] { AccountingDbContext.FinanceRejectionReversalIdentityCheck, AccountingDbContext.FinanceRejectionReversalPartyCheck,
            AccountingDbContext.FinanceRejectionReversalParentCheck })
        {
            Assert.DoesNotContain("employee-advance", other, StringComparison.Ordinal);
        }

        // Status 6 (NoOriginalJournal) is allowed for cash-exchange and employee-advance only; nothing else in the check changed.
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalStatusCheck, checks["CK_FinanceRejectionReversals_Status"]);
        Assert.Equal("([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] IN ('cash-exchange', 'employee-advance'))",
            AccountingDbContext.FinanceRejectionReversalStatusCheck);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddEmployeeAdvanceFinanceRejectionReversalKind();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var widened = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(x => x.Name, x => x.Sql);
        Assert.Equal(2, widened.Count);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalKindCheck, widened["CK_FinanceRejectionReversals_Kind"]);
        Assert.Equal(AccountingDbContext.FinanceRejectionReversalStatusCheck, widened["CK_FinanceRejectionReversals_Status"]);
        Assert.Equal(["CK_FinanceRejectionReversals_Kind", "CK_FinanceRejectionReversals_Status"],
            migration.UpOperations.OfType<DropCheckConstraintOperation>().Select(x => x.Name));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52682", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] = N'employee-advance'", guard.Sql,
            StringComparison.Ordinal);
        Assert.Equal("CK_FinanceRejectionReversals_Kind", Assert.IsType<DropCheckConstraintOperation>(migration.DownOperations[1]).Name);
        var restored = Assert.IsType<AddCheckConstraintOperation>(migration.DownOperations[2]);
        Assert.DoesNotContain("employee-advance", restored.Sql, StringComparison.Ordinal);
        Assert.Equal("CK_FinanceRejectionReversals_Status", Assert.IsType<DropCheckConstraintOperation>(migration.DownOperations[3]).Name);
        var restoredStatus = Assert.IsType<AddCheckConstraintOperation>(migration.DownOperations[4]);
        Assert.Equal(("CK_FinanceRejectionReversals_Status", "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] = 'cash-exchange')"), (restoredStatus.Name, restoredStatus.Sql));
        Assert.Equal(5, migration.DownOperations.Count);
    }

    [Fact]
    public void Stale_cost_closures_keep_one_company_proposal_outbox_cursor_and_refuse_rollback_before_any_evidence_is_dropped()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingInventoryCostProposalRow))!;
        var cursor = row.FindProperty(nameof(AccountingInventoryCostProposalRow.OutboxPosition))!;
        Assert.True(cursor.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, cursor.ValueGenerated);
        Assert.Equal("rowversion", cursor.GetColumnType());
        Assert.Contains(row.GetIndexes(), index => index.Properties.Select(property => property.Name)
            .SequenceEqual(new[] { "CompanyId", "OutboxPosition" }));
        var closure = Assert.Single(row.GetIndexes(), index => index.GetDatabaseName() == "UX_InventoryCostProposals_StaleClosure");
        Assert.True(closure.IsUnique); Assert.Equal("[Status] = 7", closure.GetFilter());
        Assert.Equal(new[] { "CompanyId", "Id" }, closure.Properties.Select(property => property.Name));
        var state = row.GetCheckConstraints().Single(check => check.Name == "CK_InventoryCostProposals_State").Sql;
        Assert.Equal(AccountingDbContext.InventoryCostProposalStateCheck, state);
        Assert.Contains("([Status] = 7 AND [Version] > 2 AND [PreparedBy] IS NOT NULL AND [PeriodId] IS NOT NULL AND [ApprovedBy] IS NULL AND [JournalId] IS NULL)", state);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddStaleCostProposalClosure();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Collection(migration.UpOperations,
            operation => Assert.IsType<DropCheckConstraintOperation>(operation),
            operation => { var column = Assert.IsType<AddColumnOperation>(operation); Assert.Equal("OutboxPosition", column.Name); Assert.True(column.IsRowVersion); },
            operation => Assert.IsType<CreateIndexOperation>(operation),
            operation => Assert.IsType<CreateIndexOperation>(operation),
            operation => Assert.Equal(state, Assert.IsType<AddCheckConstraintOperation>(operation).Sql));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("[accounting].[InventoryCostProposals] WHERE [Status] = 7", guard);
        Assert.Contains("THROW 52140", guard); Assert.Contains("$.renewedFrom", guard); Assert.Contains("THROW 52141", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(6, migration.DownOperations.Count);
        Assert.Equal("OutboxPosition", Assert.Single(migration.DownOperations.OfType<DropColumnOperation>()).Name);
    }

    [Fact]
    public void Cost_claim_successions_keep_the_original_anchor_and_append_one_company_scoped_generation_with_forward_only_guards()
    {
        using var context = Context();
        var row = context.Model.FindEntityType(typeof(InvoiceCogsEconomicClaimSuccessionRow))!;
        Assert.Equal(["CompanyId", "MovementId", "MovementLineNumber", "Generation"], row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(row.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name)
            .SequenceEqual(["CompanyId", "SalesEventId", "MovementId", "MovementLineNumber"]));
        Assert.All(row.GetForeignKeys(), x => Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior));
        Assert.Contains(row.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(InvoiceCogsEconomicClaimRow));
        Assert.False(row.FindProperty("SuccessionJson")!.IsNullable); Assert.False(row.FindProperty("PreviousClaimSha256")!.IsNullable);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddInvoiceCogsClaimSuccessions();
        Assert.Contains("THROW 51840", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        var guard = Assert.Single(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 51842", guard.Sql); Assert.Contains("THROW 51843", guard.Sql);
        Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
    }

    [Fact]
    public void Posted_manufacturing_attribution_is_append_only_and_its_Down_protects_economic_claims_before_any_drop()
    {
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddPostedManufacturingCostAttribution();
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51800", down.Sql);
        Assert.Contains("[InventoryCostProposals] WHERE [Status] = 5", down.Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        var guards = migration.UpOperations.OfType<SqlOperation>().ToArray();
        Assert.Equal(3, guards.Length);
        Assert.All(guards, guard => { Assert.Contains("THROW 51801", guard.Sql); Assert.Contains("THROW 51802", guard.Sql); });
    }

    [Fact]
    public void Inventory_cost_rounding_widens_only_the_approved_zero_state_and_protects_exact_evidence_before_rollback()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(AccountingInventoryCostProposalRow))!;
        Assert.Equal(AccountingDbContext.InventoryCostProposalStateCheck,
            row.GetCheckConstraints().Single(x => x.Name == "CK_InventoryCostProposals_State").Sql);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddInventoryCostComponentRounding();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Collection(migration.UpOperations,
            op => Assert.IsType<DropCheckConstraintOperation>(op), op => Assert.IsType<AddCheckConstraintOperation>(op));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51803", guard.Sql);
        Assert.Contains("$.preparation.rounding", guard.Sql);
        Assert.Contains("$.component.recordedRounding", guard.Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void Subledger_control_accounts_keep_one_active_row_per_account_maker_checker_and_a_forward_fix_down()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingSubledgerControlAccountRow))!;
        Assert.Equal(("accounting", "SubledgerControlAccounts"), (row.GetSchema(), row.GetTableName()));
        Assert.Equal(["CompanyId", "Id"], row.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        var active = Assert.Single(row.GetIndexes(), index => index.GetDatabaseName() == "UX_SubledgerControlAccounts_ActiveAccount");
        Assert.True(active.IsUnique);
        Assert.Equal(["CompanyId", "AccountId"], active.Properties.Select(property => property.Name));
        Assert.Equal("[IsActive] = 1", active.GetFilter());
        Assert.True(row.FindProperty(nameof(AccountingSubledgerControlAccountRow.Version))!.IsConcurrencyToken);
        Assert.True(row.FindProperty(nameof(AccountingSubledgerControlAccountRow.ScopeId))!.IsNullable);
        Assert.True(row.FindProperty(nameof(AccountingSubledgerControlAccountRow.CurrencyId))!.IsNullable);
        var checks = row.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Equal(3, checks.Count);
        Assert.Equal(AccountingDbContext.SubledgerControlAccountKindCheck, checks["CK_SubledgerControlAccounts_Kind"]);
        Assert.Equal(AccountingDbContext.SubledgerControlAccountApprovalCheck, checks["CK_SubledgerControlAccounts_Approval"]);
        Assert.Contains("[ApprovedByUserId] <> [ApprovedRequestedByUserId]", checks["CK_SubledgerControlAccounts_Approval"],
            StringComparison.Ordinal);
        Assert.All(new[]
            {
                nameof(AccountingSubledgerControlAccountRow.PendingIsActive), nameof(AccountingSubledgerControlAccountRow.RequestedByUserId),
                nameof(AccountingSubledgerControlAccountRow.RequestedAtUtc), nameof(AccountingSubledgerControlAccountRow.ApprovedByUserId),
                nameof(AccountingSubledgerControlAccountRow.ApprovedAtUtc),
                nameof(AccountingSubledgerControlAccountRow.ApprovedRequestedByUserId),
            },
            name => Assert.True(row.FindProperty(name)!.IsNullable));
        Assert.Equal(AccountingDbContext.SubledgerControlAccountIdentityCheck, checks["CK_SubledgerControlAccounts_Identity"]);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddSubledgerControlAccounts();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("SubledgerControlAccounts", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52671", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[SubledgerControlAccounts]", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("SubledgerControlAccounts", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void One_opening_journal_per_company_and_currency_is_a_filtered_unique_index_with_a_forward_fix_down()
    {
        using var context = Context();
        var journal = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(JournalRow))!;
        var opening = Assert.Single(journal.GetIndexes(), index => index.GetDatabaseName() == "UX_Journals_Opening");
        Assert.True(opening.IsUnique);
        Assert.Equal(["CompanyId", "CurrencyId"], opening.Properties.Select(property => property.Name));
        Assert.Equal("[Kind] = 1 AND [PostingPurpose] = N'accounting.opening-balance'", opening.GetFilter());
        Assert.Equal(AccountingDbContext.OpeningJournalFilter, opening.GetFilter());

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddOpeningJournalUniqueness();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("UX_Journals_Opening", migration.UpOperations.OfType<CreateIndexOperation>().Select(index => index.Name));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52661", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("FROM [accounting].[Journals] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("N'accounting.opening-balance'", guard.Sql, StringComparison.Ordinal);
        // YOL-D151: the same guard keeps the purpose, purpose-history and root tables while any row exists (THROW 52698).
        Assert.Contains("THROW 52698", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(["AccountRoots", "OpeningStockPurposeChanges", "OpeningStockPurposes"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["AccountRoots", "OpeningStockPurposeChanges", "OpeningStockPurposes"],
            migration.DownOperations.OfType<DropTableOperation>().Select(table => table.Name).Order(StringComparer.Ordinal));
        Assert.Equal("UX_Journals_Opening", Assert.Single(migration.DownOperations.OfType<DropIndexOperation>()).Name);
    }

    [Fact]
    public void The_opening_stock_purpose_history_and_the_account_root_table_carry_their_checks_and_unique_indexes()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var purposes = model.FindEntityType(typeof(AccountingOpeningStockPurposeRow))!;
        Assert.Equal(AccountingDbContext.OpeningStockPurposeCheck, Assert.Single(purposes.GetCheckConstraints()).Sql);
        var changes = model.FindEntityType(typeof(AccountingOpeningStockPurposeChangeRow))!;
        Assert.Equal(AccountingDbContext.OpeningStockPurposeChangeCheck, Assert.Single(changes.GetCheckConstraints()).Sql);
        var codeVersion = Assert.Single(changes.GetIndexes());
        Assert.True(codeVersion.IsUnique);
        Assert.Equal(["CompanyId", "MikroCode", "Version"], codeVersion.Properties.Select(property => property.Name));
        var roots = model.FindEntityType(typeof(AccountingAccountRootRow))!;
        Assert.Equal([AccountingDbContext.AccountRootApprovalCheck, AccountingDbContext.AccountRootIdentityCheck],
            roots.GetCheckConstraints().OrderBy(check => check.Name, StringComparer.Ordinal).Select(check => check.Sql));
        var active = Assert.Single(roots.GetIndexes());
        Assert.Equal(("UX_AccountRoots_ActiveRoot", true, "[IsActive] = 1"), (active.GetDatabaseName(), active.IsUnique, active.GetFilter()));
        Assert.Equal(["CompanyId", "RootCode"], active.Properties.Select(property => property.Name));
    }

    [Fact]
    public void The_opening_cutoff_date_is_one_maker_checker_row_per_company_with_a_forward_fix_down()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingOpeningCutoffDateRow))!;
        Assert.Equal(("OpeningCutoffDates", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Equal(["CompanyId"], row.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.True(row.FindProperty(nameof(AccountingOpeningCutoffDateRow.Version))!.IsConcurrencyToken);
        Assert.Equal("date", row.FindProperty(nameof(AccountingOpeningCutoffDateRow.CutoffDate))!.GetColumnType());
        Assert.All(new[]
            {
                nameof(AccountingOpeningCutoffDateRow.CutoffDate), nameof(AccountingOpeningCutoffDateRow.ApprovedByUserId),
                nameof(AccountingOpeningCutoffDateRow.ApprovedAtUtc), nameof(AccountingOpeningCutoffDateRow.ApprovedProposedByUserId),
            },
            name => Assert.True(row.FindProperty(name)!.IsNullable));
        Assert.False(row.FindProperty(nameof(AccountingOpeningCutoffDateRow.ProposedByUserId))!.IsNullable);
        Assert.Equal("Latin1_General_100_BIN2", row.FindProperty(nameof(AccountingOpeningCutoffDateRow.Status))!.GetCollation());
        var checks = row.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Equal(3, checks.Count);
        Assert.Equal(AccountingDbContext.OpeningCutoffDateIdentityCheck, checks["CK_OpeningCutoffDates_Identity"]);
        Assert.Equal(AccountingDbContext.OpeningCutoffDateStatusCheck, checks["CK_OpeningCutoffDates_Status"]);
        Assert.Equal(AccountingDbContext.OpeningCutoffDateApprovalCheck, checks["CK_OpeningCutoffDates_Approval"]);
        Assert.Contains("[ApprovedByUserId] <> [ApprovedProposedByUserId]", checks["CK_OpeningCutoffDates_Approval"],
            StringComparison.Ordinal);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddOpeningCutoffDates();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal("OpeningCutoffDates", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52751", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("FROM [accounting].[OpeningCutoffDates] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Equal("OpeningCutoffDates", Assert.IsType<DropTableOperation>(migration.DownOperations[1]).Name);
    }

    [Fact]
    public void The_opening_cutoff_date_changes_only_its_maker_checker_state_and_is_never_deleted()
    {
        using var context = Context();
        var row = Attach(context, new AccountingOpeningCutoffDateRow
        {
            CompanyId = CompanyA, Status = "Proposed", ProposedCutoffDate = new DateOnly(2026, 12, 31),
            ProposedByUserId = Guid.NewGuid(), ProposedAtUtc = At, Version = 1, CreatedByUserId = Guid.NewGuid(),
            CreatedAtUtc = At, UpdatedByUserId = Guid.NewGuid(), UpdatedAtUtc = At,
        });
        row.CreatedByUserId = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        context.Entry(row).Property(x => x.CreatedByUserId).IsModified = false;
        context.OpeningCutoffDates.Remove(row);
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void A_subledger_control_account_changes_only_its_maker_checker_state_and_update_trace()
    {
        using var context = Context();
        var row = Attach(context, new AccountingSubledgerControlAccountRow
        {
            CompanyId = CompanyA, Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), AccountCode = "120.SENTETIK",
            SubledgerKind = "Party", IsActive = true, Version = 1, CreatedByUserId = Guid.NewGuid(), CreatedAtUtc = At,
            UpdatedByUserId = Guid.NewGuid(), UpdatedAtUtc = At,
        });
        row.SubledgerKind = "Stock";
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        context.Entry(row).Property(x => x.SubledgerKind).IsModified = false;
        row.SubledgerKind = "Party";
        context.SubledgerControlAccounts.Remove(row);
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void Posting_account_mappings_keep_one_active_version_maker_checker_and_a_forward_fix_down()
    {
        using var context = Context();
        var versions = context.Model.FindEntityType(typeof(AccountingPostingAccountMappingVersionRow))!;
        Assert.Equal(["CompanyId", "MappingVersion"], versions.FindPrimaryKey()!.Properties.Select(property => property.Name));
        var active = Assert.Single(versions.GetIndexes(),
            index => index.GetDatabaseName() == "UX_PostingAccountMappingVersions_Active");
        Assert.True(active.IsUnique);
        Assert.Equal(["CompanyId"], active.Properties.Select(property => property.Name));
        Assert.Equal("[Status] = 2", active.GetFilter());
        Assert.True(versions.FindProperty(nameof(AccountingPostingAccountMappingVersionRow.Version))!.IsConcurrencyToken);
        var designModel = context.GetService<IDesignTimeModel>().Model;
        var checks = designModel.FindEntityType(typeof(AccountingPostingAccountMappingVersionRow))!.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Equal(AccountingDbContext.PostingAccountMappingVersionStatusCheck,
            checks["CK_PostingAccountMappingVersions_Status"]);
        Assert.Equal(AccountingDbContext.PostingAccountMappingVersionMakerCheckerCheck,
            checks["CK_PostingAccountMappingVersions_MakerChecker"]);

        var rows = context.Model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!;
        var selector = Assert.Single(rows.GetIndexes(),
            index => index.GetDatabaseName() == "UX_PostingAccountMappingRows_Selector");
        Assert.True(selector.IsUnique);
        Assert.Null(selector.GetFilter());
        Assert.Equal(["CompanyId", "MappingVersion", "Purpose", "MappingKey", "ItemType", "LinePurpose", "IsExport", "VatRateCode",
                "TreasuryAccountId", "ExpenseItemId", "CostCenterDepartmentId", "ProductFamilyId"],
            selector.Properties.Select(property => property.Name));
        var rowChecks = designModel.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Equal(AccountingDbContext.PostingAccountMappingRowKeyCheck, rowChecks["CK_PostingAccountMappingRows_Key"]);
        Assert.Equal(AccountingDbContext.PostingAccountMappingRowVatRateCheck, rowChecks["CK_PostingAccountMappingRows_VatRate"]);
        foreach (var property in new[] { "ItemType", "LinePurpose", "IsExport", "VatRateCode" })
        {
            Assert.True(rows.FindProperty(property)!.IsNullable);
        }

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddPostingAccountMappings();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51212", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    [Fact]
    public void Inventory_cost_sources_and_proposal_versions_have_company_foreign_keys_unique_economic_identity_and_append_only_guards()
    {
        using var context = Context();
        var sources = context.Model.FindEntityType(typeof(AccountingInventoryCostSourceRow))!;
        var proposals = context.Model.FindEntityType(typeof(AccountingInventoryCostProposalRow))!;
        Assert.Equal(["CompanyId", "EventId"], sources.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Equal(["CompanyId", "Id", "Version"], proposals.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(sources.GetIndexes(), x => x.IsUnique && x.Properties.Select(y => y.Name)
            .SequenceEqual(["CompanyId", "Kind", "InvoiceId", "InvoiceVersion"]));
        Assert.Contains(proposals.GetIndexes(), x => x.IsUnique && x.Properties.Select(y => y.Name)
            .SequenceEqual(["CompanyId", "EventId", "ComponentKey", "Version"]));
        Assert.All(proposals.GetForeignKeys(), fk => Assert.Equal("CompanyId", fk.Properties[0].Name));
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddInventoryCostProposals();
        Assert.Equal(2, migration.UpOperations.OfType<CreateTableOperation>().Count());
        var triggers = migration.UpOperations.OfType<SqlOperation>().ToArray();
        Assert.Equal(2, triggers.Length);
        Assert.Contains("THROW 51931", triggers[0].Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 51932", triggers[1].Sql, StringComparison.Ordinal);
        Assert.All(triggers, x => Assert.Contains("AFTER UPDATE, DELETE", x.Sql, StringComparison.Ordinal));
        Assert.Contains("THROW 51930", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, x => x is SqlOperation);
    }

    /// <summary>AG-078: one migration opens the Finance documents, their exact account selectors and the frozen waiting content.</summary>
    [Fact]
    public void Finance_source_vouchers_are_pure_ddl_with_exact_checks_and_a_rollback_that_refuses_before_any_drop()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceSourceVouchers();
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);
        var expected = new Dictionary<string, (Type Row, string Sql)>
        {
            ["CK_PostingAccountMappingRows_FinanceSelector"] = (typeof(AccountingPostingAccountMappingEntryRow), AccountingDbContext.PostingAccountMappingRowFinanceSelectorCheck),
            ["CK_SourceDocumentAdmissions_Request"] = (typeof(AccountingSourceDocumentAdmissionRow), AccountingDbContext.SourceDocumentAdmissionRequestCheck),
            ["CK_SourceDocumentAdmissions_OwnerProfile"] = (typeof(AccountingSourceDocumentAdmissionRow), AccountingDbContext.SourceDocumentAdmissionOwnerProfileCheck),
            ["CK_FinanceJournalSources_Source"] = (typeof(FinanceJournalSourceRow), AccountingDbContext.FinanceJournalSourceKindCheck),
        };
        Assert.All(expected, check =>
        {
            Assert.Equal(check.Value.Sql, added[check.Key]);
            Assert.Equal(check.Value.Sql, model.FindEntityType(check.Value.Row)!.GetCheckConstraints().Single(row => row.Name == check.Key).Sql);
        });
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>(), column => Assert.True(column.IsNullable));
        Assert.Null(context.Model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!.GetIndexes()
            .Single(index => index.GetDatabaseName() == "UX_PostingAccountMappingRows_Selector").GetFilter());

        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52625", guard.Sql, StringComparison.Ordinal);
        foreach (var kept in new[] { "TreasuryAccountId", "ExpenseItemId", "CostCenterDepartmentId", "RequestJson", "OwnerProfileId", "EmployeeId", "manual-receipt" })
        {
            Assert.Contains(kept, guard.Sql, StringComparison.Ordinal);
        }
    }

    /// <summary>AG-078: the weighing difference only widens three checks of 52625, and a closed voucher no longer blocks its document's next one.</summary>
    [Fact]
    public void Voucher_returns_and_the_weighing_difference_are_pure_ddl_and_a_rollback_that_refuses_before_any_drop()
    {
        using var context = Context();
        var drafts = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftRow))!;
        var rows = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!;
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddSourceVoucherReturnsAndWeighingDifference();
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);
        // Later migrations widened these three; this migration keeps the text it had.
        string[] widenedLater = ["CK_PostingAccountMappingRows_Key", "CK_SourceDocumentVoucherDrafts_FinanceAmounts", "CK_SourceDocumentVoucherDrafts_Owner"];
        Assert.Equal([.. widenedLater, "CK_SourceDocumentVoucherDrafts_Return"], added.Keys.Order());
        Assert.All(widenedLater, name => Assert.True(added[name].Contains("N'weighing-difference", StringComparison.Ordinal)
            && !added[name].Contains("advance-allocation", StringComparison.Ordinal) && !added[name].Contains("party-advance", StringComparison.Ordinal)));
        Assert.All(added.Where(check => !widenedLater.Contains(check.Key)), check => Assert.Equal(check.Value, drafts.GetCheckConstraints().Concat(rows.GetCheckConstraints()).Single(row => row.Name == check.Key).Sql));
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("ReturnReason", true, 500), (column.Name, column.IsNullable, column.MaxLength));
        var index = drafts.GetIndexes().Single(x => x.GetDatabaseName() == "UX_SourceDocumentVoucherDrafts_Source");
        Assert.Equal((true, "[Status] <> 3"), (index.IsUnique, index.GetFilter()));

        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52670", guard.Sql, StringComparison.Ordinal);
    }

    /// <summary>FNS-D249: three checks are widened and nothing else changes; Down refuses before any drop.</summary>
    [Fact]
    public void Rejected_expense_migration_only_widens_checks_and_refuses_an_unsafe_rollback()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var checks = model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftRow))!.GetCheckConstraints()
            .Concat(model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!.GetCheckConstraints()).ToDictionary(check => check.Name!, check => check.Sql);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddRejectedExpenseReceivable();
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);

        Assert.Equal(["CK_PostingAccountMappingRows_Key", "CK_SourceDocumentVoucherDrafts_FinanceAmounts", "CK_SourceDocumentVoucherDrafts_Owner"], added.Keys.Order());
        // The mapping keys were widened again by AddProductAccounts; its own test compares that check with the model.
        Assert.All(added.Where(check => check.Key != "CK_PostingAccountMappingRows_Key"), check => Assert.Equal(checks[check.Key], check.Value));
        Assert.Contains("rejected-expense-receivable", added["CK_PostingAccountMappingRows_Key"], StringComparison.Ordinal);
        Assert.All(migration.UpOperations, operation => Assert.True(operation is AddCheckConstraintOperation or DropCheckConstraintOperation));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52742", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_cost_facts_are_kept_per_company_once_a_revision_and_the_rollback_refuses_while_one_exists()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingProductionCostFactRow))!;
        Assert.Equal(("ProductionCostFacts", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Equal(new[] { "CompanyId", "Id" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(row.GetDeclaredQueryFilters());
        var index = Assert.Single(row.GetIndexes(), item => item.IsUnique);
        Assert.Equal(new[] { "CompanyId", "Kind", "SubjectId", "Revision" }, index.Properties.Select(x => x.Name));
        Assert.Equal(AccountingDbContext.ProductionCostFactIdentityCheck, row.GetCheckConstraints().Single(x => x.Name == "CK_ProductionCostFacts_Identity").Sql);
        Assert.All(row.GetProperties(), property => Assert.False(property.IsNullable));

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddProductionCostFacts();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52726", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stock_class_transfer_is_kept_once_a_change_and_the_rollback_refuses_while_one_exists()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingStockClassTransferRow))!;
        Assert.Equal(("StockClassTransfers", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId,ChangeId"], row.GetIndexes().Where(x => x.IsUnique).Select(x => string.Join(',', x.Properties.Select(y => y.Name))));
        Assert.Equal(AccountingDbContext.StockClassTransferIdentityCheck, row.GetCheckConstraints().Single(x => x.Name == "CK_StockClassTransfers_Identity").Sql);
        Assert.DoesNotContain(row.GetProperties(), x => x.IsNullable);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddStockClassTransfers();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52725", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_purchase_cost_reversal_is_kept_once_an_invoice_and_the_rollback_refuses_while_one_exists()
    {
        using var context = Context();
        var row = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingPurchaseCostReversalRow))!;
        Assert.Equal(("PurchaseCostReversals", "accounting"), (row.GetTableName(), row.GetSchema()));
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId,CancellationId", "CompanyId,InvoiceId", "CompanyId,ReversedDifferenceEventId"],
            row.GetIndexes().Where(x => x.IsUnique).Select(x => string.Join(',', x.Properties.Select(y => y.Name))).Order(StringComparer.Ordinal));
        Assert.Equal(AccountingDbContext.PurchaseCostReversalIdentityCheck, row.GetCheckConstraints().Single(x => x.Name == "CK_PurchaseCostReversals_Identity").Sql);
        Assert.Equal(["ReversedDifferenceEventId"], row.GetProperties().Where(x => x.IsNullable).Select(x => x.Name));

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddPurchaseCostReversals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52758", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Product_account_rows_hold_one_rule_in_force_a_day_and_the_rollback_refuses_while_a_choice_exists()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var rule = model.FindEntityType(typeof(AccountingProductAccountRuleRow))!;
        var mark = model.FindEntityType(typeof(AccountingAccountPostingMarkRow))!;
        Assert.Equal(("ProductAccountRules", "accounting", "AccountPostingMarks", "accounting"), (rule.GetTableName(), rule.GetSchema(), mark.GetTableName(), mark.GetSchema()));
        var inForce = Assert.Single(rule.GetIndexes(), item => item.IsUnique);
        Assert.Equal(new[] { "CompanyId", "ProductId", "Role", "LocationId", "BranchId", "ValidFrom" }, inForce.Properties.Select(x => x.Name));
        Assert.Equal("[Status] = 2", inForce.GetFilter());
        var one = Assert.Single(mark.GetIndexes(), item => item.IsUnique);
        Assert.Equal((new[] { "CompanyId", "AccountId" }.Aggregate(string.Concat), "[Status] = 2"), (one.Properties.Select(x => x.Name).Aggregate(string.Concat), one.GetFilter()));
        Assert.Equal(AccountingDbContext.ProductAccountRuleCheck, rule.GetCheckConstraints().Single(x => x.Name == "CK_ProductAccountRules_Rule").Sql);
        foreach (var row in new[] { rule, mark })
        {
            Assert.Single(row.GetDeclaredQueryFilters());
            Assert.Equal(AccountingDbContext.TwoPersonRuleDecisionCheck, row.GetCheckConstraints().Single(x => x.Name!.EndsWith("_Decision", StringComparison.Ordinal)).Sql);
        }

        var mapping = model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!;
        Assert.True(mapping.FindProperty("ProductFamilyId")!.IsNullable);
        Assert.Equal(AccountingDbContext.PostingAccountMappingRowProductFamilyCheck, mapping.GetCheckConstraints().Single(x => x.Name == "CK_PostingAccountMappingRows_ProductFamily").Sql);
        Assert.Equal("ProductFamilyId", mapping.GetIndexes().Single(x => x.GetDatabaseName() == "UX_PostingAccountMappingRows_Selector").Properties[^1].Name);

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddProductAccounts();
        Assert.Equal(AccountingDbContext.PostingAccountMappingRowKeyCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>(), check => check.Name == "CK_PostingAccountMappingRows_Key").Sql);
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52741", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Party_advance_migration_adds_a_nullable_amount_and_refuses_an_unsafe_rollback()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var checks = model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftRow))!.GetCheckConstraints()
            .Concat(model.FindEntityType(typeof(AccountingPostingAccountMappingEntryRow))!.GetCheckConstraints()).ToDictionary(check => check.Name!, check => check.Sql);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddPartyAdvanceVouchers();
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(check => check.Name, check => check.Sql);

        Assert.Equal(["CK_PostingAccountMappingRows_Key", "CK_SourceDocumentVoucherDrafts_Advance", "CK_SourceDocumentVoucherDrafts_FinanceAmounts"], added.Keys.Order());
        Assert.Equal(checks["CK_SourceDocumentVoucherDrafts_Advance"], added["CK_SourceDocumentVoucherDrafts_Advance"]);
        Assert.All(added.Values, check => Assert.DoesNotContain("rejected-expense", check, StringComparison.Ordinal));
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("AdvanceAmount", true, 38, 18), (column.Name, column.IsNullable, column.Precision, column.Scale));
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52687", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Foreign_amounts_are_optional_on_every_voucher_line_and_a_rollback_refuses_before_any_drop()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddForeignJournalLines();
        foreach (var type in new[] { typeof(JournalLineRow), typeof(NormalJournalDraftLineRow), typeof(AccountingSourceDocumentVoucherDraftLineRow) })
        {
            var line = model.FindEntityType(type)!;
            Assert.Equal(AccountingDbContext.ForeignLineCheck, line.GetCheckConstraints().Single(check => check.Name == $"CK_{line.GetTableName()}_Foreign").Sql);
            Assert.Equal(6, migration.UpOperations.OfType<AddColumnOperation>().Count(column => column.Table == line.GetTableName() && column.IsNullable));
            Assert.Equal((19, 4), (line.FindProperty("ForeignAmount")!.GetPrecision(), line.FindProperty("ForeignAmount")!.GetScale()));
            Assert.Equal((19, 8), (line.FindProperty("ExchangeRate")!.GetPrecision(), line.FindProperty("ExchangeRate")!.GetScale()));
        }

        Assert.Equal(18, migration.UpOperations.OfType<AddColumnOperation>().Count());
        var change = model.FindEntityType(typeof(JournalDraftLineRateChangeRow))!;
        Assert.Equal(AccountingDbContext.RateChangeCheck, Assert.Single(change.GetCheckConstraints()).Sql);
        Assert.Single(change.GetDeclaredQueryFilters());
        Assert.True(Assert.Single(change.GetIndexes(), index => index.Properties.Count == 5).IsUnique);
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52716", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Cogs_mapping_constraint_only_adds_explicit_class_keys_and_refuses_an_unsafe_rollback()
    {
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.WidenPostingMappingsToCogs();
        Assert.Equal(2, migration.UpOperations.Count);
        Assert.IsType<DropCheckConstraintOperation>(migration.UpOperations[0]);
        var added = Assert.IsType<AddCheckConstraintOperation>(migration.UpOperations[1]);
        Assert.Equal("CK_PostingAccountMappingRows_Key", added.Name);
        Assert.StartsWith(added.Sql, AccountingDbContext.PostingAccountMappingRowKeyCheck, StringComparison.Ordinal);
        Assert.Contains("N'cost-of-goods-sold'", added.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51929", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("WHERE [Purpose] = N'cost-of-goods-sold'", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.DoesNotContain("cost-of-goods-sold", Assert.IsType<AddCheckConstraintOperation>(migration.DownOperations[2]).Sql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Source_document_admissions_keep_one_row_per_key_and_document_and_a_forward_fix_down()
    {
        using var context = Context();
        var designModel = context.GetService<IDesignTimeModel>().Model;
        var admissions = context.Model.FindEntityType(typeof(AccountingSourceDocumentAdmissionRow))!;
        Assert.Equal(["CompanyId", "SourceDocumentId"], admissions.FindPrimaryKey()!.Properties.Select(property => property.Name));
        foreach (var name in new[] { "UX_SourceDocumentAdmissions_Key", "UX_SourceDocumentAdmissions_Document" })
        {
            Assert.True(Assert.Single(admissions.GetIndexes(), index => index.GetDatabaseName() == name).IsUnique);
        }

        Assert.True(admissions.FindProperty(nameof(AccountingSourceDocumentAdmissionRow.Version))!.IsConcurrencyToken);
        var checks = designModel.FindEntityType(typeof(AccountingSourceDocumentAdmissionRow))!.GetCheckConstraints()
            .ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Contains(AccountingDbContext.SourceDocumentAdmissionStatusCheck, checks.Values);

        var drafts = context.Model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftRow))!;
        Assert.Equal(["CompanyId", "Id"], drafts.FindPrimaryKey()!.Properties.Select(property => property.Name));
        var lines = context.Model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftLineRow))!;
        Assert.Equal(["CompanyId", "DraftId", "LineNumber"], lines.FindPrimaryKey()!.Properties.Select(property => property.Name));

        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddSourceDocumentAdmissions();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51240", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    [Fact]
    public void Source_voucher_lifecycle_preserves_company_keys_frozen_source_and_real_journal_maker_checker()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var vouchers = model.FindEntityType(typeof(AccountingSourceDocumentVoucherDraftRow))!;
        Assert.Contains(vouchers.GetCheckConstraints(), check => check.Name == "CK_SourceDocumentVoucherDrafts_Status"
            && check.Sql == AccountingDbContext.SourceVoucherLifecycleStatusCheck);
        Assert.Contains(vouchers.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(JournalRow)
            && fk.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "JournalId"]));
        Assert.Contains(vouchers.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(PeriodRow)
            && fk.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "PeriodId"]));
        Assert.True(vouchers.FindProperty(nameof(AccountingSourceDocumentVoucherDraftRow.OfficialInvoiceNo))!.IsNullable);
        var cancellations = model.FindEntityType(typeof(AccountingSourceInvoiceCancellationRow))!;
        Assert.Equal(["CompanyId", "CancellationId"], cancellations.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(cancellations.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "SourceDocumentId"]));
        Assert.Contains(cancellations.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "DocumentKind", "InvoiceId", "FinalizedVersion"]));
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddSourceVoucherLifecycle();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51938", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[OfficialInvoiceNo] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    [Theory]
    [InlineData("edit-cancellation")]
    [InlineData("edit-voucher-amount")]
    [InlineData("rewrite-posted-voucher")]
    [InlineData("change-posted-approval")]
    [InlineData("change-posted-journal")]
    [InlineData("skip-posted-version")]
    public void Source_voucher_financial_facts_and_cancellation_receipts_are_immutable_before_database_access(string fault)
    {
        using var context = Context();
        if (fault == "edit-cancellation")
        {
            var row = new AccountingSourceInvoiceCancellationRow { CompanyId = CompanyA, CancellationId = Guid.NewGuid(), Reason = "SENTETIK" };
            context.Attach(row); row.Reason = "SENTETIK changed";
        }
        else
        {
            var row = new AccountingSourceDocumentVoucherDraftRow { CompanyId = CompanyA, Id = Guid.NewGuid(),
                SourceActorId = Guid.NewGuid(), Status = fault == "edit-voucher-amount" ? 1 : 2, Version = 1 };
            context.Attach(row); row.Version = 2;
            if (fault == "edit-voucher-amount") { row.Status = 3; row.FunctionalPayable = 100; }
            else if (fault == "change-posted-approval") row.ApprovedBy = Guid.NewGuid();
            else if (fault == "change-posted-journal") row.JournalId = Guid.NewGuid();
            else if (fault == "skip-posted-version") row.Version = 3;
            else row.Status = 3;
        }
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void Every_delivery_keeps_a_required_64_hex_content_hash()
    {
        using var context = Context();
        // Check constraints and unicode are design-time configuration, like collation.
        var deliveries = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(DeliveryRow))!;
        var hash = deliveries.FindProperty(nameof(DeliveryRow.RequestHash))!;
        // Required: no delivery row may replay without a content check (#307 review).
        Assert.False(hash.IsNullable);
        Assert.Equal(64, hash.GetMaxLength());
        Assert.False(hash.IsUnicode());
        Assert.Contains(deliveries.GetCheckConstraints(), check => check.Name == "CK_Deliveries_RequestHash");
    }

    [Theory]
    [InlineData("other-company")]
    [InlineData("no-company-context")]
    [InlineData("empty-company")]
    public void A_row_of_another_company_or_without_a_company_is_refused_before_the_database(string fault)
    {
        using var context = Context(resolved: fault != "no-company-context");
        context.Periods.Add(new PeriodRow
        {
            Id = Guid.NewGuid(),
            CompanyId = fault switch { "other-company" => CompanyB, "empty-company" => Guid.Empty, _ => CompanyA },
            StartsOn = new DateOnly(2026, 9, 1),
            EndsOn = new DateOnly(2026, 9, 30),
            Status = 1,
            Version = 1,
            CreatedAtUtc = At,
            UpdatedAtUtc = At,
        });

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Theory]
    [InlineData("delete-journal")]
    [InlineData("edit-journal")]
    [InlineData("edit-line")]
    [InlineData("edit-delivery")]
    [InlineData("edit-period-dates")]
    [InlineData("edit-period-preparer")]
    [InlineData("edit-command")]
    [InlineData("delete-command")]
    [InlineData("edit-normal-draft-source")]
    [InlineData("edit-normal-draft-line")]
    [InlineData("delete-normal-draft")]
    [InlineData("move-exception-to-another-company")]
    public void Stored_accounting_is_never_deleted_and_only_its_allowed_fields_change(string fault)
    {
        using var context = Context();
        switch (fault)
        {
            case "delete-journal":
                context.Journals.Remove(Attach(context, Journal()));
                break;
            case "edit-journal":
                Attach(context, Journal()).PostingRuleVersion = "synthetic-rule-changed";
                break;
            case "edit-line":
                Attach(context, Line()).Debit = 2m;
                break;
            case "edit-delivery":
                Attach(context, Delivery()).OutcomeKind = 3;
                break;
            case "edit-period-dates":
                Attach(context, Period()).EndsOn = new DateOnly(2026, 10, 31);
                break;
            case "edit-period-preparer":
                // Ö4: who prepared a period is its record; only the approval and the close are added later.
                Attach(context, Period()).PreparedByUserId = Guid.NewGuid();
                break;
            case "edit-command":
                Attach(context, Command()).ResultJson = "{\"outcome\":\"Refused\"}";
                break;
            case "delete-command":
                context.Commands.Remove(Attach(context, Command()));
                break;
            case "edit-normal-draft-source":
                Attach(context, NormalDraft()).SourceId = Guid.NewGuid();
                break;
            case "edit-normal-draft-line":
                Attach(context, NormalDraftLine()).Amount = 2m;
                break;
            case "delete-normal-draft":
                context.NormalJournalDrafts.Remove(Attach(context, NormalDraft()));
                break;
            default:
                Attach(context, QueueEntry()).CompanyId = CompanyB;
                break;
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    private static T Attach<T>(AccountingDbContext context, T row) where T : class
    {
        context.Attach(row);
        return row;
    }

    private static PeriodRow Period() => new PeriodRow
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, StartsOn = new DateOnly(2026, 9, 1), EndsOn = new DateOnly(2026, 9, 30),
        Status = 1, PreparedByUserId = Guid.NewGuid(), PreparedAtUtc = At, ApprovedByUserId = Guid.NewGuid(), ApprovedAtUtc = At,
        Version = 1, CreatedAtUtc = At, UpdatedAtUtc = At,
    };

    private static AccountingCommandRow Command() => new AccountingCommandRow
    {
        CompanyId = CompanyA, CommandName = "accounting.period.propose.v1", IdempotencyKeyHash = new string('a', 64),
        ActorId = "synthetic-actor", PayloadHash = new string('b', 64),
        ResultJson = "{\"outcome\":\"Recorded\"}", CorrelationId = "synthetic-correlation", RecordedAtUtc = At,
    };

    private static JournalRow Journal() => new JournalRow
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, Kind = 1, SourceId = Guid.NewGuid(), PostingPurpose = "synthetic-purpose",
        PostingRuleVersion = "synthetic-rule-1", CurrencyId = Guid.NewGuid(), TransactionDate = new DateOnly(2026, 9, 14),
        AccountingDate = new DateOnly(2026, 9, 15), RecordedAtUtc = At, PeriodId = Guid.NewGuid(), StoredAtUtc = At,
        StoredBy = "synthetic-actor", CorrelationId = "synthetic-correlation",
    };

    private static JournalLineRow Line() => new JournalLineRow
    {
        CompanyId = CompanyA, JournalId = Guid.NewGuid(), LineNumber = 1, AccountId = Guid.NewGuid(), Debit = 1m, Credit = 0m,
    };

    private static DeliveryRow Delivery() => new DeliveryRow
    {
        CompanyId = CompanyA, Consumer = "synthetic-consumer", MessageId = "m-1", OutcomeKind = 1, JournalId = Guid.NewGuid(),
        RecordedAtUtc = At, CorrelationId = "synthetic-correlation",
    };

    private static PostingExceptionRow QueueEntry() => new PostingExceptionRow
    {
        CompanyId = CompanyA, SourceId = Guid.NewGuid(), PostingPurpose = "synthetic-purpose", Status = 1,
        PostingRuleVersion = "synthetic-rule-1", MissingMappingKeysJson = "[\"k\"]", FirstMessageId = "m-1", Version = 1,
        UpdatedAtUtc = At,
    };

    private static NormalJournalDraftRow NormalDraft() => new NormalJournalDraftRow
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, Status = 1, Version = 1, ContentHash = new string('a', 64),
        PreparedByUserId = Guid.NewGuid(), PreparedAtUtc = At, Consumer = "synthetic-consumer", MessageId = "draft-1",
        SourceId = Guid.NewGuid(), PostingPurpose = "synthetic-purpose", PostingRuleVersion = "synthetic-rule-1",
        CurrencyId = Guid.NewGuid(), TransactionDate = new DateOnly(2026, 9, 14), AccountingDate = new DateOnly(2026, 9, 15),
        RecordedAtUtc = At, AccountPlanSourceVersion = "synthetic-plan-1", AccountPlanSourceSha256 = new string('b', 64),
        AccountPlanApprovedByUserId = Guid.NewGuid(), AccountPlanApprovedAtUtc = At,
        PostingRuleApprovedByUserId = Guid.NewGuid(), PostingRuleApprovedAtUtc = At, CreatedAtUtc = At, UpdatedAtUtc = At,
    };

    private static NormalJournalDraftLineRow NormalDraftLine() => new NormalJournalDraftLineRow
    {
        CompanyId = CompanyA, DraftId = Guid.NewGuid(), LineNumber = 1, MappingKey = "synthetic-debit",
        Side = 1, AccountId = Guid.NewGuid(), Amount = 1m,
    };

    /// <summary>A context of company A, or of no resolved company at all.</summary>
    private static AccountingDbContext Context(bool resolved = true)
    {
        var company = new CompanyContext();
        if (resolved)
        {
            company.Set(CompanyA);
        }

        var options = new DbContextOptionsBuilder<AccountingDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;")
            .Options;
        return new AccountingDbContext(options, company);
    }
}
