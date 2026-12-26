using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// Logistics's own tables in the <c>logistics</c> schema (LOG-4a; ADR-002, ADR-009, ADR-011; the Sales
/// SALES-P2 shape). Every row is a tenant row of the instruction's company: a global query filter on the
/// server-resolved company and a write guard that refuses any row of another company, any company change,
/// any delete and any column move outside the axis a command may move (the header's status / version /
/// time; a line's four share totals and block flag; a dispatch note's forward-only lifecycle columns and its lines' release flag;
/// the dispatch-note series' last number; shares, weighbridge records, unload weighings and attempts append only). The attempt key
/// (company, command, key hash) is a primary key under a binary collation; the raw key is never stored.
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
public sealed partial class LogisticsDbContext(DbContextOptions<LogisticsDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "logistics";
    public const string IdentityCollation = "Latin1_General_100_BIN2";
    internal const string WeighingKilogramAllocationCheck = "[KilogramAllocationJson] IS NULL OR (ISJSON([KilogramAllocationJson]) = 1 "
        + "AND JSON_QUERY(CASE WHEN ISJSON([KilogramAllocationJson]) = 1 THEN [KilogramAllocationJson] ELSE N'{}' END, '$.lines') IS NOT NULL)";

    /// <summary>A recorded share actor, when present, is not blank (SAT-D222: a blank name never counts as a shipper).</summary>
    public const string ShareRecordedByCheck = "[RecordedBy] IS NULL OR LEN([RecordedBy]) > 0";
    private const string EmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    internal DbSet<LoadingInstructionRow> Instructions => Set<LoadingInstructionRow>();

    internal DbSet<LoadingInstructionLineRow> Lines => Set<LoadingInstructionLineRow>();

    internal DbSet<LoadingShareRow> Shares => Set<LoadingShareRow>();

    internal DbSet<LoadingAttemptRow> Attempts => Set<LoadingAttemptRow>();

    internal DbSet<VehicleWeighingRow> Weighings => Set<VehicleWeighingRow>();

    internal DbSet<UnloadWeighingRow> UnloadWeighings => Set<UnloadWeighingRow>();

    internal DbSet<DispatchNoteRow> DispatchNotes => Set<DispatchNoteRow>();

    internal DbSet<DispatchNoteLineRow> DispatchNoteLines => Set<DispatchNoteLineRow>();

    internal DbSet<DispatchNoteSeriesRow> DispatchNoteSeries => Set<DispatchNoteSeriesRow>();

    internal DbSet<ShipmentCancellationRow> ShipmentCancellations => Set<ShipmentCancellationRow>();

    internal DbSet<CustomerReturnRow> CustomerReturns => Set<CustomerReturnRow>();

    internal DbSet<CustomerReturnSendBackRow> CustomerReturnSendBacks => Set<CustomerReturnSendBackRow>();

    internal DbSet<CustomerReturnAttemptRow> CustomerReturnAttempts => Set<CustomerReturnAttemptRow>();

    internal DbSet<TransferOutgoingDocumentRow> TransferOutgoingDocuments => Set<TransferOutgoingDocumentRow>();

    internal DbSet<TransferOutgoingDocumentLineRow> TransferOutgoingDocumentLines => Set<TransferOutgoingDocumentLineRow>();

    internal DbSet<TransferOutgoingDocumentAttemptRow> TransferOutgoingDocumentAttempts => Set<TransferOutgoingDocumentAttemptRow>();

    internal DbSet<WeighingDifferenceRecordRow> WeighingDifferences => Set<WeighingDifferenceRecordRow>();

    internal DbSet<WeighingDifferenceProductRow> WeighingDifferenceProducts => Set<WeighingDifferenceProductRow>();

    internal DbSet<WeighingDifferenceEnteredByRow> WeighingDifferenceEnteredBy => Set<WeighingDifferenceEnteredByRow>();

    internal DbSet<WeighingDifferenceAttemptRow> WeighingDifferenceAttempts => Set<WeighingDifferenceAttemptRow>();
    internal DbSet<ShipmentRiskExceptionUseRow> ShipmentRiskExceptionUses => Set<ShipmentRiskExceptionUseRow>();

    internal DbSet<LogisticsOutboxMessageRow> OutboxMessages => Set<LogisticsOutboxMessageRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        ConfigureInstructions(modelBuilder);
        ConfigureLines(modelBuilder);
        ConfigureShares(modelBuilder);
        ConfigureAttempts(modelBuilder);
        ConfigureWeighings(modelBuilder);
        ConfigureWeighingCorrections(modelBuilder);
        ConfigureUnloadWeighings(modelBuilder);
        ConfigureDispatchNotes(modelBuilder);
        ConfigureCustomerReturns(modelBuilder);
        ConfigureCustomerReturnSendBacks(modelBuilder);
        ConfigureDispatchTransports(modelBuilder);
        ConfigureShipmentCancellations(modelBuilder);
        ConfigureTransferOutgoingDocuments(modelBuilder);
        ConfigureTransferDepartures(modelBuilder);
        ConfigureWeighingDifferences(modelBuilder);
        ConfigureShipmentRiskGate(modelBuilder);
        ConfigurePlanExcess(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>F-020: Draft, Issued or Cancelled.</summary>
    internal const string InstructionStatusCheck = "[Status] IN (1, 2, 3)";

    /// <summary>F-020: the cancel marks are all present exactly when the instruction is Cancelled (3), never otherwise.</summary>
    internal const string InstructionCancelCheck =
        "([Status] = 3 AND [CancelledBy] IS NOT NULL AND LEN([CancelledBy]) > 0 AND [CancelledAtUtc] IS NOT NULL "
        + "AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0) "
        + "OR ([Status] <> 3 AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancelReason] IS NULL)";

    /// <summary>SAT-D539: the close marks come together and only on an Issued (2) instruction.</summary>
    internal const string InstructionCloseCheck =
        "([ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [CloseReason] IS NULL) "
        + "OR ([Status] = 2 AND [ClosedBy] IS NOT NULL AND LEN([ClosedBy]) > 0 AND [ClosedAtUtc] IS NOT NULL "
        + "AND [CloseReason] IS NOT NULL AND LEN([CloseReason]) > 0)";

    private void ConfigureInstructions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LoadingInstructionRow>();
        entity.ToTable("LoadingInstructions", Schema, table =>
        {
            table.HasCheckConstraint("CK_LoadingInstructions_Close", InstructionCloseCheck);
            table.HasCheckConstraint("CK_LoadingInstructions_Identity",
                $"[Id] <> {EmptyGuid} AND [CompanyId] <> {EmptyGuid} AND [CustomerPartyId] <> {EmptyGuid} AND [CompanyAccountId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_LoadingInstructions_Status", InstructionStatusCheck);
            table.HasCheckConstraint("CK_LoadingInstructions_ShipmentKind", "[ShipmentKind] IN (1, 2)");
            table.HasCheckConstraint("CK_LoadingInstructions_Cancel", InstructionCancelCheck);
            table.HasCheckConstraint("CK_LoadingInstructions_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_LoadingInstructions_Text", "LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.ShipmentKind).HasDefaultValue(1);
        entity.Property(x => x.EffectiveOn).HasColumnType("date");
        entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CancelledBy).HasMaxLength(128);
        entity.Property(x => x.CancelReason).HasMaxLength(500);
        entity.Property(x => x.ClosedBy).HasMaxLength(128);
        entity.Property(x => x.CloseReason).HasMaxLength(500);
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_LoadingInstructions_CompanyId_CreatedAtUtc_Id");
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_LoadingInstructions_CompanyId_Status_CreatedAtUtc_Id");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LoadingInstructionLineRow>();
        entity.ToTable("LoadingInstructionLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_LoadingInstructionLines_LineNo", "[LineNo] >= 1");
            table.HasCheckConstraint("CK_LoadingInstructionLines_Identity",
                $"[LineId] <> {EmptyGuid} AND [SourceOrderId] <> {EmptyGuid} AND [SourceOrderLineId] <> {EmptyGuid} "
                + $"AND [ProductId] <> {EmptyGuid} AND [UnitId] <> {EmptyGuid} AND ([AllocationId] IS NULL OR [AllocationId] <> {EmptyGuid})");
            table.HasCheckConstraint("CK_LoadingInstructionLines_Revision", "[SourceOrderRevision] >= 0");
            // S29 recorded link: a request id is never empty and never stands beside the independent-shipment declaration.
            table.HasCheckConstraint("CK_LoadingInstructionLines_RequestLink", RequestLinkCheck);
            // §7.4 / §13: instructed ≥ loaded ≥ shipped ≥ delivered ≥ 0, never counted twice.
            table.HasCheckConstraint("CK_LoadingInstructionLines_Shares",
                "[Instructed] > 0 AND [Loaded] >= 0 AND [Shipped] >= 0 AND [Delivered] >= 0 "
                + "AND [ApprovedPlanExcess]>=0 AND [ToleratedWeighingExcess]>=0 AND [Loaded] <= [Instructed]+[ApprovedPlanExcess]+[ToleratedWeighingExcess] AND [Shipped] <= [Loaded] AND [Delivered] <= [Shipped]");
        });
        entity.HasKey(x => new { x.CompanyId, x.InstructionId, x.LineNo });
        entity.HasIndex(x => new { x.CompanyId, x.InstructionId, x.LineId }).IsUnique().HasDatabaseName("UX_LoadingInstructionLines_LineId");
        entity.HasIndex(x => new { x.CompanyId, x.SourceOrderId, x.SourceOrderLineId }).HasDatabaseName("IX_LoadingInstructionLines_SourceOrderLine");
        foreach (var quantity in new[] { nameof(LoadingInstructionLineRow.Instructed), nameof(LoadingInstructionLineRow.Loaded),
                     nameof(LoadingInstructionLineRow.ApprovedPlanExcess), nameof(LoadingInstructionLineRow.ToleratedWeighingExcess),
                     nameof(LoadingInstructionLineRow.Shipped), nameof(LoadingInstructionLineRow.Delivered) })
        {
            entity.Property<decimal>(quantity).HasPrecision(18, 3);
        }

        entity.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>S29: a linked request id is not empty and is never set together with the independent declaration.</summary>
    internal const string RequestLinkCheck =
        $"[SalesShipmentRequestId] IS NULL OR ([SalesShipmentRequestId] <> {EmptyGuid} AND [IsIndependentShipment] = 0)";

    /// <summary>AK-4 (KLN-D119): a piece line's load / shipment physical kg is positive; a delivery never carries one.</summary>
    internal const string ShareQuantityKgCheck = "[QuantityKg] IS NULL OR ([QuantityKg] > 0 AND [Kind] IN (1, 2, 4))";

    /// <summary>AG-081: only a cancelled shipment share says when it was cancelled, and never before its own position.</summary>
    internal const string ShareCancelledCheck =
        "([Kind] = 4 AND [CancelledSharesBefore] IS NOT NULL AND [CancelledSharesBefore] >= [ShareNo]) "
        + "OR ([Kind] <> 4 AND [CancelledSharesBefore] IS NULL)";

    /// <summary>KIM-D66: pieces only on a kg line's shipment share (a piece line's quantity is already the pieces).</summary>
    internal const string SharePieceCountCheck = "[PieceCount] IS NULL OR ([PieceCount] > 0 AND [Kind] IN (2, 4) AND [QuantityKg] IS NULL)";

    /// <summary>KIM-D66: a dispatch note line's or a customer return's copied pieces are positive when present.</summary>
    internal const string CopiedPieceCountCheck = "[PieceCount] IS NULL OR [PieceCount] > 0";

    /// <summary>AK-4: a dispatch note line's copied physical kg is positive when present.</summary>
    internal const string DispatchNoteLineQuantityKgCheck = "[QuantityKg] IS NULL OR [QuantityKg] > 0";

    private void ConfigureShares(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LoadingShareRow>();
        entity.ToTable("LoadingShares", Schema, table =>
        {
            table.HasCheckConstraint("CK_LoadingShares_ShareNo", "[ShareNo] >= 1");
            table.HasCheckConstraint("CK_LoadingShares_Identity", $"[ShareId] <> {EmptyGuid} AND [LineId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_LoadingShares_Quantity", "[Quantity] > 0");
            // A load names how it was measured; a delivery names its source shipment; a shipment names neither.
            table.HasCheckConstraint("CK_LoadingShares_Kind",
                "([Kind] = 1 AND [Measurement] IN (1, 2) AND [SourceShipmentId] IS NULL) "
                + "OR ([Kind] = 2 AND [Measurement] IS NULL AND [SourceShipmentId] IS NULL) "
                + $"OR ([Kind] = 3 AND [Measurement] IS NULL AND [SourceShipmentId] IS NOT NULL AND [SourceShipmentId] <> {EmptyGuid}) "
                + "OR ([Kind] = 4 AND [Measurement] IS NULL AND [SourceShipmentId] IS NULL)");
            table.HasCheckConstraint("CK_LoadingShares_Cancelled", ShareCancelledCheck);
            table.HasCheckConstraint("CK_LoadingShares_RecordedBy", ShareRecordedByCheck);
            // AK-4 (KLN-D119): a piece line's load / shipment carries positive physical kg; a delivery never does.
            table.HasCheckConstraint("CK_LoadingShares_QuantityKg", ShareQuantityKgCheck);
            table.HasCheckConstraint("CK_LoadingShares_PieceCount", SharePieceCountCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.InstructionId, x.ShareNo });
        // SAT-D216: the recording actor, compared ordinally by Sales (binary collation); null only for pre-column shares.
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.HasIndex(x => new { x.CompanyId, x.InstructionId, x.ShareId }).IsUnique().HasDatabaseName("UX_LoadingShares_ShareId");
        // LOJ-D21: retained shares, including cancelled instructions, reserve their identity for this company.
        // Keep the instruction-scoped index above: PlanExcess uses its composite principal key.
        entity.HasIndex(x => new { x.CompanyId, x.ShareId }).IsUnique().HasDatabaseName("UX_LoadingShares_CompanyId_ShareId");
        entity.Property(x => x.Quantity).HasPrecision(18, 3);
        entity.Property(x => x.QuantityKg).HasPrecision(18, 3);
        entity.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureAttempts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LoadingAttemptRow>();
        entity.ToTable("LoadingAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_LoadingAttempts_Identity",
                $"[CompanyId] <> {EmptyGuid} AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_LoadingAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            // ADR-011 §7: a stored result or a recorded terminal refusal, never both.
            table.HasCheckConstraint("CK_LoadingAttempts_Outcome",
                $"([Outcome] = 1 AND [InstructionId] IS NOT NULL AND [InstructionId] <> {EmptyGuid} AND [RefusalJson] IS NULL) "
                + "OR ([Outcome] = 2 AND [InstructionId] IS NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)");
        });
        entity.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        entity.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        // One create attempt per stored instruction; the mutation commands' attempts share the instruction id (the Sales lesson).
        entity.HasIndex(x => new { x.CompanyId, x.InstructionId }).IsUnique().HasDatabaseName("UX_LoadingAttempts_InstructionId")
            .HasFilter("[InstructionId] IS NOT NULL AND [CommandName] = N'" + LogisticsCommands.CreateV1 + "'");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// AT-053: one manual weighbridge record per instruction (the key), append-only. SQL Server holds the calculation's
    /// shape too: the direction decides which weighing is the gross, the gross is strictly heavier (so the net is
    /// positive), net = gross − tare (WGT-001) and difference = net − loaded (WGT-002, signed). No tolerance column.
    /// </summary>
    private void ConfigureWeighings(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<VehicleWeighingRow>();
        entity.ToTable("VehicleWeighings", Schema, table =>
        {
            table.HasCheckConstraint("CK_VehicleWeighings_Identity", $"[WeighingId] <> {EmptyGuid} AND LEN([RecordedBy]) > 0");
            table.HasCheckConstraint("CK_VehicleWeighings_Direction", "[Direction] IN (1, 2)");
            table.HasCheckConstraint("CK_VehicleWeighings_Weights",
                "[FirstWeighingKg] > 0 AND [SecondWeighingKg] > 0 AND [NetKg] > 0 AND [LoadedKgAtWeighing] >= 0 AND [SharesBefore] >= 0");
            table.HasCheckConstraint("CK_VehicleWeighings_Net",
                "([Direction] = 1 AND [SecondWeighingKg] > [FirstWeighingKg] AND [NetKg] = [SecondWeighingKg] - [FirstWeighingKg]) "
                + "OR ([Direction] = 2 AND [FirstWeighingKg] > [SecondWeighingKg] AND [NetKg] = [FirstWeighingKg] - [SecondWeighingKg])");
            table.HasCheckConstraint("CK_VehicleWeighings_Difference", "[DifferenceKg] = [NetKg] - [LoadedKgAtWeighing]");
        });
        entity.HasKey(x => new { x.CompanyId, x.InstructionId });
        entity.HasIndex(x => new { x.CompanyId, x.WeighingId }).IsUnique().HasDatabaseName("UX_VehicleWeighings_WeighingId");
        foreach (var weight in new[] { nameof(VehicleWeighingRow.FirstWeighingKg), nameof(VehicleWeighingRow.SecondWeighingKg),
                     nameof(VehicleWeighingRow.NetKg), nameof(VehicleWeighingRow.LoadedKgAtWeighing), nameof(VehicleWeighingRow.DifferenceKg) })
        {
            entity.Property<decimal>(weight).HasPrecision(18, 3);
        }

        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// LOJ-D17: one unload weighing per cancelled instruction (the key), append-only. SQL Server holds the weighbridge shape as
    /// <c>VehicleWeighings</c> does (direction, gross heavier, net = gross − tare) and the signed difference against the kilograms
    /// loaded when the instruction was cancelled, which are positive (an instruction with nothing loaded takes no unload weighing).
    /// No threshold column: the warning is the backend's and is written to the audit record.
    /// </summary>
    private void ConfigureUnloadWeighings(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<UnloadWeighingRow>();
        entity.ToTable("UnloadWeighings", Schema, table =>
        {
            table.HasCheckConstraint("CK_UnloadWeighings_Identity", $"[WeighingId] <> {EmptyGuid} AND LEN([RecordedBy]) > 0");
            table.HasCheckConstraint("CK_UnloadWeighings_Direction", "[Direction] IN (1, 2)");
            table.HasCheckConstraint("CK_UnloadWeighings_Weights",
                "[FirstWeighingKg] > 0 AND [SecondWeighingKg] > 0 AND [NetKg] > 0 AND [LoadedKgAtCancel] > 0");
            table.HasCheckConstraint("CK_UnloadWeighings_Net",
                "([Direction] = 1 AND [SecondWeighingKg] > [FirstWeighingKg] AND [NetKg] = [SecondWeighingKg] - [FirstWeighingKg]) "
                + "OR ([Direction] = 2 AND [FirstWeighingKg] > [SecondWeighingKg] AND [NetKg] = [FirstWeighingKg] - [SecondWeighingKg])");
            table.HasCheckConstraint("CK_UnloadWeighings_Difference", "[DifferenceKg] = [NetKg] - [LoadedKgAtCancel]");
        });
        entity.HasKey(x => new { x.CompanyId, x.InstructionId });
        entity.HasIndex(x => new { x.CompanyId, x.WeighingId }).IsUnique().HasDatabaseName("UX_UnloadWeighings_WeighingId");
        foreach (var weight in new[] { nameof(UnloadWeighingRow.FirstWeighingKg), nameof(UnloadWeighingRow.SecondWeighingKg),
                     nameof(UnloadWeighingRow.NetKg), nameof(UnloadWeighingRow.LoadedKgAtCancel), nameof(UnloadWeighingRow.DifferenceKg) })
        {
            entity.Property<decimal>(weight).HasPrecision(18, 3);
        }

        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// AT-055: dispatch notes and their lines, company-scoped and bound to their instruction by the company-leading key, and the
    /// company's number series. Never deleted. A note row moves only along its lifecycle (user decision 2026-09-30): approval,
    /// cancellation and the e-İrsaliye number each fill their own columns once (check constraints hold each group's shape and the
    /// status that goes with it); a line row moves only its <c>Released</c> flag, once, when its note is cancelled. The single-link
    /// guard lives in SQL Server: <c>UX_DispatchNoteLines_ShipmentId</c> (company, instruction, shipment) is UNIQUE over the lines
    /// that are not released, so a definite shipment is on at most one non-cancelled note even against a writer that skipped the
    /// aggregate, and a cancelled note's shipments can be put on a new one. The system number (series + sequence) and the
    /// e-İrsaliye number are each unique per company (filtered unique keys over the rows that carry one).
    /// </summary>
    private void ConfigureDispatchNotes(ModelBuilder modelBuilder)
    {
        var note = modelBuilder.Entity<DispatchNoteRow>();
        note.ToTable("DispatchNotes", Schema, table =>
        {
            table.HasCheckConstraint("CK_DispatchNotes_Identity", $"[DispatchNoteId] <> {EmptyGuid} AND LEN([CreatedBy]) > 0");
            table.HasCheckConstraint("CK_DispatchNotes_Status", DispatchNoteSchema.StatusCheck);
            // A draft is made from at least one recorded shipment, so at least one share precedes it.
            table.HasCheckConstraint("CK_DispatchNotes_Order", DispatchNoteSchema.OrderCheck);
            table.HasCheckConstraint("CK_DispatchNotes_Approval", DispatchNoteSchema.ApprovalCheck);
            table.HasCheckConstraint("CK_DispatchNotes_Cancellation", DispatchNoteSchema.CancellationCheck);
            table.HasCheckConstraint("CK_DispatchNotes_EDispatchNumber", DispatchNoteSchema.EDispatchNumberCheck);
        });
        note.HasKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId });
        note.HasIndex(x => new { x.CompanyId, x.DispatchNoteId }).IsUnique().HasDatabaseName("UX_DispatchNotes_DispatchNoteId");
        note.HasIndex(x => new { x.CompanyId, x.InstructionId, x.NoteNo }).IsUnique().HasDatabaseName("UX_DispatchNotes_NoteNo");
        note.HasIndex(x => new { x.CompanyId, x.SeriesCode, x.SequenceNo }).IsUnique().HasDatabaseName("UX_DispatchNotes_Number")
            .HasFilter(DispatchNoteSchema.NumberFilter);
        note.HasIndex(x => new { x.CompanyId, x.EDispatchNumber }).IsUnique().HasDatabaseName("UX_DispatchNotes_EDispatchNumber")
            .HasFilter(DispatchNoteSchema.EDispatchNumberFilter);
        note.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        note.Property(x => x.SeriesCode).HasMaxLength(8);
        note.Property(x => x.ApprovedBy).HasMaxLength(128);
        note.Property(x => x.CancelledBy).HasMaxLength(128);
        note.Property(x => x.CancelReason).HasMaxLength(500);
        note.Property(x => x.EDispatchNumber).HasMaxLength(16).IsUnicode(false);
        note.Property(x => x.EDispatchNumberSetBy).HasMaxLength(128);
        note.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        note.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<DispatchNoteLineRow>();
        line.ToTable("DispatchNoteLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_DispatchNoteLines_LineNo", "[LineNo] >= 1");
            table.HasCheckConstraint("CK_DispatchNoteLines_Identity",
                $"[ShipmentId] <> {EmptyGuid} AND [InstructionLineId] <> {EmptyGuid} AND [SourceOrderId] <> {EmptyGuid} "
                + $"AND [SourceOrderLineId] <> {EmptyGuid} AND [ProductId] <> {EmptyGuid} AND [UnitId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_DispatchNoteLines_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_DispatchNoteLines_QuantityKg", DispatchNoteLineQuantityKgCheck);
            table.HasCheckConstraint("CK_DispatchNoteLines_PieceCount", CopiedPieceCountCheck);
        });
        line.HasKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId, x.LineNo });
        // AT-055: "Aynı sevkiyat gerçekleşmesi iki kez irsaliyeye bağlanamaz" — one ACTIVE dispatch-note line per shipment; a
        // cancelled note's lines are released and leave the key.
        line.HasIndex(x => new { x.CompanyId, x.InstructionId, x.ShipmentId }).IsUnique().HasDatabaseName("UX_DispatchNoteLines_ShipmentId")
            .HasFilter(DispatchNoteSchema.ActiveLineFilter);
        line.HasIndex(x => new { x.CompanyId, x.SourceOrderId }).HasDatabaseName("IX_DispatchNoteLines_SourceOrder");
        line.Property(x => x.Quantity).HasPrecision(18, 3);
        line.Property(x => x.QuantityKg).HasPrecision(18, 3);
        line.HasOne<DispatchNoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var series = modelBuilder.Entity<DispatchNoteSeriesRow>();
        series.ToTable("DispatchNoteSeries", Schema, table =>
            table.HasCheckConstraint("CK_DispatchNoteSeries_Sequence", DispatchNoteSchema.SeriesCheck));
        series.HasKey(x => new { x.CompanyId, x.SeriesCode });
        series.Property(x => x.SeriesCode).HasMaxLength(8);
        // The optimistic token: an approval's UPDATE matches only the number it read, so two approvals never share a number.
        series.Property(x => x.LastSequenceNo).IsConcurrencyToken();
        series.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        series.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    internal const string ShipmentCancellationStateCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [InventoryMovementId] IS NULL AND [ReturnVerifiedOn] IS NULL) "
        + "OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [InventoryMovementId] IS NOT NULL "
        + "AND [ReturnVerifiedOn] IS NOT NULL AND [ReturnReference] IS NOT NULL) "
        + "OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [InventoryMovementId] IS NULL)";

    /// <summary>AG-081: nobody decides their own request (ordinal comparison).</summary>
    internal const string ShipmentCancellationDeciderCheck =
        "[DecidedBy] IS NULL OR [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2";

    private void ConfigureShipmentCancellations(ModelBuilder modelBuilder)
    {
        var item = modelBuilder.Entity<ShipmentCancellationRow>();
        item.ToTable("ShipmentCancellations", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentCancellations_Identity",
                $"[CancellationId] <> {EmptyGuid} AND [InstructionId] <> {EmptyGuid} AND [ShipmentId] <> {EmptyGuid} "
                + "AND LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND [Version] >= 1");
            table.HasCheckConstraint("CK_ShipmentCancellations_State", ShipmentCancellationStateCheck);
            table.HasCheckConstraint("CK_ShipmentCancellations_Decider", ShipmentCancellationDeciderCheck);
            table.HasCheckConstraint("CK_ShipmentCancellations_Document",
                "([OfficialDocumentNumber] IS NULL AND [OfficialDocumentIssuedOn] IS NULL) "
                + "OR ([OfficialDocumentNumber] IS NOT NULL AND [OfficialDocumentIssuedOn] IS NOT NULL)");
        });
        item.HasKey(x => new { x.CompanyId, x.CancellationId });
        item.Property(x => x.Version).IsConcurrencyToken();
        item.Property(x => x.RowVersion).IsRowVersion();
        item.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        item.Property(x => x.RequestedBy).HasMaxLength(128).IsRequired();
        item.Property(x => x.DecidedBy).HasMaxLength(128);
        item.Property(x => x.DecisionNote).HasMaxLength(500);
        item.Property(x => x.ReturnReference).HasMaxLength(128);
        item.Property(x => x.OfficialDocumentNumber).HasMaxLength(128);
        // One open or approved cancellation per shipment; a rejected one does not block a new request.
        item.HasIndex(x => new { x.CompanyId, x.ShipmentId }).IsUnique().HasFilter("[Status] <> 3")
            .HasDatabaseName("UX_ShipmentCancellations_Shipment");
        item.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureCustomerReturns(ModelBuilder modelBuilder)
    {
        var item = modelBuilder.Entity<CustomerReturnRow>();
        item.ToTable("CustomerReturns", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturns_PieceCount", CopiedPieceCountCheck);
            table.HasCheckConstraint("CK_CustomerReturns_Identity",
                $"[CustomerReturnId] <> {EmptyGuid} AND [LoadingInstructionId] <> {EmptyGuid} AND [LoadingInstructionLineId] <> {EmptyGuid} "
                + $"AND [SourceDeliveryId] <> {EmptyGuid} AND [SourceShipmentId] <> {EmptyGuid} AND [SourceOrderId] <> {EmptyGuid} "
                + $"AND [SourceOrderLineId] <> {EmptyGuid} AND [UnitId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_CustomerReturns_Quantity",
                "[QuantityUnit] IN (1, 2) AND [Quantity] > 0 AND [SourceDeliveredQuantity] > 0 AND [Quantity] <= [SourceDeliveredQuantity]");
            table.HasCheckConstraint("CK_CustomerReturns_State", CustomerReturnStateCheck);
            table.HasCheckConstraint("CK_CustomerReturns_Actors", "LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0");
            table.HasCheckConstraint("CK_CustomerReturns_Weighing", CustomerReturnWeighingCheck);
        });
        item.HasKey(x => new { x.CompanyId, x.CustomerReturnId });
        item.Property(x => x.Version).IsConcurrencyToken();
        item.Property(x => x.RowVersion).IsRowVersion();
        item.Property(x => x.Quantity).HasPrecision(18, 3);
        item.Property(x => x.SourceDeliveredQuantity).HasPrecision(18, 3);
        item.Property(x => x.Reason).IsRequired();
        item.Property(x => x.RequestedBy).HasMaxLength(128).IsRequired();
        item.Property(x => x.HeldLocation).HasMaxLength(200);
        item.Property(x => x.HeldResponsible).HasMaxLength(200);
        item.Property(x => x.DecidedBy).HasMaxLength(128);
        item.Property(x => x.WeighingRecordedBy).HasMaxLength(128);
        item.Property(x => x.FirstWeighingKg).HasPrecision(18, 3);
        item.Property(x => x.SecondWeighingKg).HasPrecision(18, 3);
        item.Property(x => x.NetWeighingKg).HasPrecision(18, 3);
        item.HasIndex(x => new { x.CompanyId, x.WeighingId }).IsUnique().HasFilter("[WeighingId] IS NOT NULL")
            .HasDatabaseName("UX_CustomerReturns_WeighingId");
        item.HasIndex(x => new { x.CompanyId, x.SourceDeliveryId, x.Status, x.CustomerReturnId })
            .HasDatabaseName("IX_CustomerReturns_DeliveryStatus");
        item.HasIndex(x => new { x.CompanyId, x.SourceOrderId, x.SourceOrderLineId })
            .HasDatabaseName("IX_CustomerReturns_SourceOrderLine");
        item.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LoadingInstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<CustomerReturnAttemptRow>();
        attempt.ToTable("CustomerReturnAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Identity",
                "LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Outcome",
                $"([Outcome] = 1 AND [CustomerReturnId] IS NOT NULL AND [CustomerReturnId] <> {EmptyGuid} "
                + "AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson]) = 1 AND [RefusalJson] IS NULL) OR "
                + "([Outcome] = 2 AND [CustomerReturnId] IS NULL AND [ResultJson] IS NULL "
                + "AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)");
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<CustomerReturnRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerReturnId }).OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureTransferOutgoingDocuments(ModelBuilder modelBuilder)
    {
        var document = modelBuilder.Entity<TransferOutgoingDocumentRow>();
        document.ToTable("TransferOutgoingDocuments", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferOutgoingDocuments_Identity",
                $"[CompanyId] <> {EmptyGuid} AND [DocumentId] <> {EmptyGuid} AND [TransferId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_TransferOutgoingDocuments_State",
                "([Status] = 1 AND [Version] = 1 AND [EffectiveBy] IS NULL AND [EffectiveAtUtc] IS NULL "
                + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) OR "
                + "([Status] = 2 AND [Version] = 2 AND [EffectiveBy] IS NOT NULL AND [EffectiveAtUtc] IS NOT NULL "
                + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) OR "
                + "([Status] = 3 AND [Version] IN (2, 3) AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL "
                + "AND [CancellationReason] IS NOT NULL AND (([Version] = 2 AND [EffectiveBy] IS NULL AND [EffectiveAtUtc] IS NULL) "
                + "OR ([Version] = 3 AND [EffectiveBy] IS NOT NULL AND [EffectiveAtUtc] IS NOT NULL)))");
            table.HasCheckConstraint("CK_TransferOutgoingDocuments_Actors",
                "LEN([CreatedBy]) > 0 AND ([EffectiveBy] IS NULL OR LEN([EffectiveBy]) > 0) "
                + "AND ([CancelledBy] IS NULL OR LEN([CancelledBy]) > 0) "
                + "AND ([CancellationReason] IS NULL OR LEN([CancellationReason]) > 0) "
                + "AND ([EDispatchNumber] IS NULL OR LEN([EDispatchNumber]) > 0)");
        });
        document.HasKey(x => new { x.CompanyId, x.DocumentId });
        document.Property(x => x.Version).IsConcurrencyToken();
        document.Property(x => x.RowVersion).IsRowVersion();
        document.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        document.Property(x => x.EffectiveBy).HasMaxLength(128);
        document.Property(x => x.CancelledBy).HasMaxLength(128);
        document.Property(x => x.CancellationReason).HasMaxLength(500);
        document.Property(x => x.EDispatchNumber).HasMaxLength(64);
        document.HasIndex(x => new { x.CompanyId, x.TransferId }).IsUnique()
            .HasDatabaseName("UX_TransferOutgoingDocuments_TransferId");
        document.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        document.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<TransferOutgoingDocumentLineRow>();
        line.ToTable("TransferOutgoingDocumentLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferOutgoingDocumentLines_Identity",
                $"[DocumentId] <> {EmptyGuid} AND [TransferLineId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_TransferOutgoingDocumentLines_Ordinal", "[Ordinal] >= 1 AND [Ordinal] <= 200");
        });
        line.HasKey(x => new { x.CompanyId, x.DocumentId, x.Ordinal });
        line.HasIndex(x => new { x.CompanyId, x.DocumentId, x.TransferLineId }).IsUnique()
            .HasDatabaseName("UX_TransferOutgoingDocumentLines_LineId");
        line.HasOne<TransferOutgoingDocumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DocumentId }).OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<TransferOutgoingDocumentAttemptRow>();
        attempt.ToTable("TransferOutgoingDocumentAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferOutgoingDocumentAttempts_Identity",
                $"[DocumentId] <> {EmptyGuid} AND LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_TransferOutgoingDocumentAttempts_Hashes",
                "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_TransferOutgoingDocumentAttempts_Result", "ISJSON([ResultJson]) = 1");
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false)
            .UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        attempt.HasOne<TransferOutgoingDocumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DocumentId }).OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// STK-S24: the sales weighing-difference record, one per dispatch note. SQL Server holds its shape: the status follows the
    /// decision (no approval needed → recorded at version 1; approval needed → pending at version 1, approved at version 2 with
    /// the approver), the bands are all present (band level evaluated) or all absent (not evaluated), the difference is scale −
    /// note, and no excess means no approval.
    /// </summary>
    private void ConfigureWeighingDifferences(ModelBuilder modelBuilder)
    {
        var record = modelBuilder.Entity<WeighingDifferenceRecordRow>();
        record.ToTable("WeighingDifferences", Schema, table =>
        {
            table.HasCheckConstraint("CK_WeighingDifferences_Identity",
                $"[CompanyId] <> {EmptyGuid} AND [RecordId] <> {EmptyGuid} AND [InstructionId] <> {EmptyGuid} "
                + $"AND [DispatchNoteId] <> {EmptyGuid}");
            table.HasCheckConstraint("CK_WeighingDifferences_Quantities",
                "[TheoreticalKg] > 0 AND [ScaleKg] >= 0 AND [TotalExcessKg] >= 0 "
                + "AND [DifferenceKg] = [ScaleKg] - [TheoreticalKg]");
            table.HasCheckConstraint("CK_WeighingDifferences_Bands",
                "([BandLevel] = 0 AND [WarningBandPercent] IS NULL AND [ApprovalBandPercent] IS NULL AND [BlockBandPercent] IS NULL) "
                + "OR ([BandLevel] BETWEEN 1 AND 4 AND [WarningBandPercent] > 0 AND [ApprovalBandPercent] > [WarningBandPercent] "
                + "AND [BlockBandPercent] > [ApprovalBandPercent])");
            table.HasCheckConstraint("CK_WeighingDifferences_Decision",
                "([Decision] = 1 AND [TotalExcessKg] = 0) OR ([Decision] = 2 AND [TotalExcessKg] > 0 "
                + "AND [ApprovalRatePercent] IS NOT NULL) OR ([Decision] = 3 AND [TotalExcessKg] > 0)");
            table.HasCheckConstraint("CK_WeighingDifferences_Rate",
                "[ApprovalRatePercent] IS NULL OR ([ApprovalRatePercent] > 0 AND [ApprovalRatePercent] <= 100)");
            table.HasCheckConstraint("CK_WeighingDifferences_State",
                "([Status] = 1 AND [Version] = 1 AND [Decision] IN (1, 2) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR "
                + "([Status] = 2 AND [Version] = 1 AND [Decision] = 3 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR "
                + "([Status] = 3 AND [Version] = 2 AND [Decision] = 3 AND [EnteredByComplete] = 1 "
                + "AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint("CK_WeighingDifferences_Actors",
                "LEN([RecordedBy]) > 0 AND ([ApprovedBy] IS NULL OR LEN([ApprovedBy]) > 0)");
            table.HasCheckConstraint("CK_WeighingDifferences_KilogramAllocation", WeighingKilogramAllocationCheck);
        });
        record.HasKey(x => new { x.CompanyId, x.RecordId });
        record.HasIndex(x => new { x.CompanyId, x.DispatchNoteId }).IsUnique()
            .HasDatabaseName("UX_WeighingDifferences_DispatchNoteId");
        record.Property(x => x.Version).IsConcurrencyToken();
        record.Property(x => x.KilogramAllocationJson).HasColumnType("nvarchar(max)");
        record.Property(x => x.RowVersion).IsRowVersion();
        record.Property(x => x.TheoreticalKg).HasPrecision(18, 3);
        record.Property(x => x.ScaleKg).HasPrecision(18, 3);
        record.Property(x => x.DifferenceKg).HasPrecision(18, 3);
        record.Property(x => x.TotalExcessKg).HasPrecision(18, 3);
        record.Property(x => x.WarningBandPercent).HasPrecision(9, WeighingDifferencePercentScale);
        record.Property(x => x.ApprovalBandPercent).HasPrecision(9, WeighingDifferencePercentScale);
        record.Property(x => x.BlockBandPercent).HasPrecision(9, WeighingDifferencePercentScale);
        record.Property(x => x.ApprovalRatePercent).HasPrecision(9, WeighingDifferencePercentScale);
        record.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        record.Property(x => x.ApprovedBy).HasMaxLength(128);
        record.HasOne<DispatchNoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId })
            .OnDelete(DeleteBehavior.Restrict);
        record.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var product = modelBuilder.Entity<WeighingDifferenceProductRow>();
        product.ToTable("WeighingDifferenceProducts", Schema, table =>
        {
            table.HasCheckConstraint("CK_WeighingDifferenceProducts_Identity",
                $"[RecordId] <> {EmptyGuid} AND [ProductId] <> {EmptyGuid} AND [Ordinal] >= 1 AND [Ordinal] <= 200");
            table.HasCheckConstraint("CK_WeighingDifferenceProducts_Quantities",
                "[NoteKg] > 0 AND [ScaleKg] >= 0 AND [RemainingPhysicalKg] >= 0 AND [PhysicallyCoveredKg] >= 0 "
                + "AND [ExcessKg] >= 0 AND [DifferenceKg] = [ScaleKg] - [NoteKg] "
                + "AND [PhysicallyCoveredKg] <= [RemainingPhysicalKg] "
                + "AND [EnteredKg] >= 0 AND [EnteredKg] <= [NoteKg] "
                + "AND [PhysicallyCoveredKg] + [ExcessKg] = CASE WHEN [DifferenceKg] > 0 THEN [DifferenceKg] ELSE 0 END + [EnteredKg]");
            table.HasCheckConstraint("CK_WeighingDifferenceProducts_Target",
                "([ExcessKg] = 0 AND [TargetLineNo] IS NULL) OR ([ExcessKg] > 0 AND [TargetLineNo] >= 1)");
        });
        product.HasKey(x => new { x.CompanyId, x.RecordId, x.Ordinal });
        product.HasIndex(x => new { x.CompanyId, x.RecordId, x.ProductId }).IsUnique()
            .HasDatabaseName("UX_WeighingDifferenceProducts_ProductId");
        product.Property(x => x.NoteKg).HasPrecision(18, 3);
        product.Property(x => x.ScaleKg).HasPrecision(18, 3);
        product.Property(x => x.DifferenceKg).HasPrecision(18, 3);
        product.Property(x => x.RemainingPhysicalKg).HasPrecision(18, 3);
        product.Property(x => x.PhysicallyCoveredKg).HasPrecision(18, 3);
        product.Property(x => x.ExcessKg).HasPrecision(18, 3);
        product.Property(x => x.EnteredKg).HasPrecision(18, 3).HasDefaultValue(0m);
        product.HasOne<WeighingDifferenceRecordRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordId }).OnDelete(DeleteBehavior.Restrict);
        product.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var enteredBy = modelBuilder.Entity<WeighingDifferenceEnteredByRow>();
        enteredBy.ToTable("WeighingDifferenceEnteredBy", Schema, table =>
            table.HasCheckConstraint("CK_WeighingDifferenceEnteredBy_Actor",
                $"[RecordId] <> {EmptyGuid} AND LEN([ActorId]) > 0"));
        enteredBy.HasKey(x => new { x.CompanyId, x.RecordId, x.ActorId });
        enteredBy.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        enteredBy.HasOne<WeighingDifferenceRecordRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordId }).OnDelete(DeleteBehavior.Restrict);
        enteredBy.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<WeighingDifferenceAttemptRow>();
        attempt.ToTable("WeighingDifferenceAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_WeighingDifferenceAttempts_Identity",
                $"[RecordId] <> {EmptyGuid} AND LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_WeighingDifferenceAttempts_Hashes",
                "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_WeighingDifferenceAttempts_Result", "ISJSON([ResultJson]) = 1");
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false)
            .UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        attempt.HasOne<WeighingDifferenceRecordRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordId }).OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>The decimals a stored weighing-difference percentage (rate, band) keeps; a setting with more is not stored rounded.</summary>
    public const int WeighingDifferencePercentScale =
        GoymenERP.Modules.Logistics.Domain.WeighingDifferences.WeighingDifferenceCalculator.PercentDecimals;

    /// <summary>STK-S27: a consumed exception names a real order, shipment, instruction, a number from 1 and its recorder.</summary>
    internal const string ShipmentRiskExceptionUseCheck =
        "[ExceptionNo] >= 1 AND [SalesOrderId] <> " + EmptyGuid + " AND [ShipmentId] <> " + EmptyGuid
        + " AND [InstructionId] <> " + EmptyGuid + " AND LEN([RecordedBy]) > 0";

    /// <summary>STK-S27: an outbox row has identities, a schema version from 1, a correlation id and a JSON payload.</summary>
    internal const string OutboxEnvelopeCheck =
        "[EventId] <> " + EmptyGuid + " AND [SubjectId] <> " + EmptyGuid + " AND [SchemaVersion] >= 1 "
        + "AND LEN([CorrelationId]) > 0 AND ISJSON([PayloadJson]) = 1";

    /// <summary>STK-S27 (LOJ-D19): only the declared definite-shipment events are stored.</summary>
    internal const string OutboxEventTypeCheck =
        "[EventType] IN ('" + LogisticsDefiniteShipmentOutboxV1.RecordedEventType + "', '"
        + LogisticsDefiniteShipmentOutboxV1.CancelledEventType + "')";

    /// <summary>
    /// STK-S27 (L-4, LOJ-D19): the single-use record of a consumed risk exception and the Logistics outbox, both append only
    /// and written in the shipment's save. A consumed exception is unique per (company, order, number) and a shipment
    /// consumes at most one; an outbox row is unique per (company, event type, subject) and ordered by its rowversion.
    /// </summary>
    private void ConfigureShipmentRiskGate(ModelBuilder modelBuilder)
    {
        var use = modelBuilder.Entity<ShipmentRiskExceptionUseRow>();
        use.ToTable("ShipmentRiskExceptionUses", Schema, table =>
            table.HasCheckConstraint("CK_ShipmentRiskExceptionUses_Identity", ShipmentRiskExceptionUseCheck));
        use.HasKey(x => new { x.CompanyId, x.SalesOrderId, x.ExceptionNo });
        use.HasIndex(x => new { x.CompanyId, x.ShipmentId }).IsUnique().HasDatabaseName("UX_ShipmentRiskExceptionUses_ShipmentId");
        use.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        use.HasOne<LoadingInstructionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        use.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var outbox = modelBuilder.Entity<LogisticsOutboxMessageRow>();
        outbox.ToTable("OutboxMessages", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutboxMessages_Envelope", OutboxEnvelopeCheck);
            table.HasCheckConstraint("CK_OutboxMessages_EventType", OutboxEventTypeCheck);
        });
        outbox.HasKey(x => x.EventId);
        outbox.Property(x => x.EventId).ValueGeneratedNever();
        outbox.Property(x => x.EventType).HasMaxLength(160).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        outbox.Property(x => x.PayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        outbox.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        outbox.Property(x => x.CausationId).HasMaxLength(128);
        outbox.Property(x => x.Position).IsRowVersion().HasConversion<byte[]>();
        outbox.HasIndex(x => new { x.CompanyId, x.EventType, x.SubjectId }).IsUnique().HasDatabaseName("UX_OutboxMessages_Subject");
        outbox.HasIndex(x => new { x.CompanyId, x.Position }).HasDatabaseName("IX_OutboxMessages_CompanyId_Position");
        outbox.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        outbox.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        LogisticsAuditEventTenantGuard.Validate(this, companyContext);
        foreach (var entry in ChangeTracker.Entries<ILogisticsTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Sevkiyat kayıtları silinmez; değişiklik yeni bir kayıttır.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Sevkiyat kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Sevkiyat kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            GuardTransferDepartureChange(entry);
            if (entry.Entity is LogisticsPlanExcessRow && entry.State == EntityState.Modified
                && ((int)entry.OriginalValues[nameof(LogisticsPlanExcessRow.Status)]! != 1
                    || (long)entry.OriginalValues[nameof(LogisticsPlanExcessRow.Version)]! != 1L
                    || (int)entry.CurrentValues[nameof(LogisticsPlanExcessRow.Status)]! != 2
                    || (long)entry.CurrentValues[nameof(LogisticsPlanExcessRow.Version)]! != 2L
                    || entry.OriginalValues[nameof(LogisticsPlanExcessRow.ApprovedBy)] is not null
                    || entry.CurrentValues[nameof(LogisticsPlanExcessRow.ApprovedBy)] is not string { Length: > 0 }
                    || entry.CurrentValues[nameof(LogisticsPlanExcessRow.ApprovedAtUtc)] is not DateTimeOffset))
                throw new InvalidOperationException("Plan excess approval is a single forward transition.");
            if (entry.Entity is LoadingInstructionLineRow && entry.State == EntityState.Modified
                && (decimal)entry.CurrentValues[nameof(LoadingInstructionLineRow.ApprovedPlanExcess)]!
                    < (decimal)entry.OriginalValues[nameof(LoadingInstructionLineRow.ApprovedPlanExcess)]!)
                throw new InvalidOperationException("Approved exception capacity cannot decrease.");
            if (entry.Entity is LoadingInstructionLineRow && entry.State == EntityState.Modified
                && (decimal)entry.CurrentValues[nameof(LoadingInstructionLineRow.ToleratedWeighingExcess)]!
                    < (decimal)entry.OriginalValues[nameof(LoadingInstructionLineRow.ToleratedWeighingExcess)]!)
                throw new InvalidOperationException("Tolerated weighing capacity cannot decrease.");
            if (entry.Entity is LoadingAttemptRow && entry.State == EntityState.Modified
                && (Database.CurrentTransaction is not { } commandTransaction
                    || commandTransaction.GetDbTransaction().IsolationLevel != System.Data.IsolationLevel.Serializable))
                throw new InvalidOperationException("Özgün fason komut cevabı yalnız aynı aktif Serializable işlemde tamamlanır.");
            if (entry.State == EntityState.Modified)
            {
                string[] allowed = entry.Entity switch
                {
                    // F-020: the status, the update stamp and the set-once cancel marks.
                    LoadingInstructionRow =>
                    [
                        nameof(LoadingInstructionRow.Status), nameof(LoadingInstructionRow.UpdatedAtUtc), .. InstructionCancelMarks, .. InstructionCloseMarks,
                    ],
                    LoadingInstructionLineRow =>
                    [
                        nameof(LoadingInstructionLineRow.Loaded), nameof(LoadingInstructionLineRow.Shipped),
                        nameof(LoadingInstructionLineRow.Delivered), nameof(LoadingInstructionLineRow.IsBlocked),
                        nameof(LoadingInstructionLineRow.ApprovedPlanExcess), nameof(LoadingInstructionLineRow.ToleratedWeighingExcess),
                    ],
                    LoadingAttemptRow => [nameof(LoadingAttemptRow.ResultJson)],
                    // AG-081: a cancelled definite shipment changes its share's kind (RequireForwardOnly: that one way only).
                    LoadingShareRow => [nameof(LoadingShareRow.Kind), nameof(LoadingShareRow.CancelledSharesBefore)],
                    ShipmentCancellationRow =>
                    [
                        nameof(ShipmentCancellationRow.Status), nameof(ShipmentCancellationRow.Version),
                        nameof(ShipmentCancellationRow.DecidedBy), nameof(ShipmentCancellationRow.DecidedAtUtc),
                        nameof(ShipmentCancellationRow.DecisionNote), nameof(ShipmentCancellationRow.ReturnVerifiedOn),
                        nameof(ShipmentCancellationRow.ReturnReference), nameof(ShipmentCancellationRow.OfficialDocumentNumber),
                        nameof(ShipmentCancellationRow.OfficialDocumentIssuedOn), nameof(ShipmentCancellationRow.InventoryMovementId),
                    ],
                    LogisticsPlanExcessRow => [nameof(LogisticsPlanExcessRow.Status), nameof(LogisticsPlanExcessRow.ApprovedBy), nameof(LogisticsPlanExcessRow.ApprovedAtUtc)],
                    // AT-055 lifecycle: the status and each set-once group (approval + number, cancellation, e-İrsaliye number).
                    DispatchNoteRow => [nameof(DispatchNoteRow.Status), .. DispatchNoteSchema.SetOnceColumns],
                    DispatchNoteLineRow => [nameof(DispatchNoteLineRow.Released)],
                    DispatchNoteSeriesRow => [nameof(DispatchNoteSeriesRow.LastSequenceNo), nameof(DispatchNoteSeriesRow.UpdatedAtUtc)],
                    CustomerReturnRow =>
                    [
                        nameof(CustomerReturnRow.Status), nameof(CustomerReturnRow.Version), nameof(CustomerReturnRow.DecidedBy),
                        nameof(CustomerReturnRow.HeldLocation), nameof(CustomerReturnRow.HeldResponsible),
                        nameof(CustomerReturnRow.DecidedAtUtc), nameof(CustomerReturnRow.DecisionNote),
                        nameof(CustomerReturnRow.InventoryMovementId), nameof(CustomerReturnRow.OriginalLabelId),
                        nameof(CustomerReturnRow.OriginalShipmentMovementId),
                        .. CustomerReturnWeighingColumns,
                    ],
                    CustomerReturnSendBackRow =>
                    [
                        nameof(CustomerReturnSendBackRow.Status), nameof(CustomerReturnSendBackRow.Version),
                        nameof(CustomerReturnSendBackRow.CancelledBy), nameof(CustomerReturnSendBackRow.CancelledAtUtc),
                        nameof(CustomerReturnSendBackRow.CancellationReason), nameof(CustomerReturnSendBackRow.CancelKeyHash),
                        nameof(CustomerReturnSendBackRow.CancelRequestHash), nameof(CustomerReturnSendBackRow.CancelCorrelationId),
                    ],
                    TransferOutgoingDocumentRow =>
                    [
                        nameof(TransferOutgoingDocumentRow.Status), nameof(TransferOutgoingDocumentRow.Version),
                        nameof(TransferOutgoingDocumentRow.EffectiveBy), nameof(TransferOutgoingDocumentRow.EffectiveAtUtc),
                        nameof(TransferOutgoingDocumentRow.CancelledBy), nameof(TransferOutgoingDocumentRow.CancelledAtUtc),
                        nameof(TransferOutgoingDocumentRow.CancellationReason),
                    ],
                    TransferDepartureStateRow =>
                    [
                        nameof(TransferDepartureStateRow.Version), nameof(TransferDepartureStateRow.ExitWeighingAtUtc),
                        nameof(TransferDepartureStateRow.VehicleExitAtUtc), nameof(TransferDepartureStateRow.NoFurtherExitVersion),
                    ],
                    // STK-S24: only the approval moves; the evaluation, products, actors and attempts are append only.
                    WeighingDifferenceRecordRow =>
                    [
                        nameof(WeighingDifferenceRecordRow.Status), nameof(WeighingDifferenceRecordRow.Version),
                        nameof(WeighingDifferenceRecordRow.ApprovedBy), nameof(WeighingDifferenceRecordRow.ApprovedAtUtc),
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
                    throw new InvalidOperationException("Sevkiyat kaydının yalnız izinli alanı değişir; paylar ve deneme kayıtları eklenir, değişmez.");
                }

                RequireForwardOnly(entry);
            }
        }
    }

    /// <summary>F-020: the instruction cancel marks; each is written from empty exactly once, with the cancel.</summary>
    private static readonly string[] InstructionCancelMarks =
    [
        nameof(LoadingInstructionRow.CancelledBy), nameof(LoadingInstructionRow.CancelledAtUtc), nameof(LoadingInstructionRow.CancelReason),
    ];

    /// <summary>SAT-D539: the remainder close marks, also written from empty exactly once.</summary>
    private static readonly string[] InstructionCloseMarks =
    [
        nameof(LoadingInstructionRow.ClosedBy), nameof(LoadingInstructionRow.ClosedAtUtc), nameof(LoadingInstructionRow.CloseReason),
    ];

    /// <summary>
    /// F-020: an instruction cancel mark is written from empty exactly once (never cleared or rewritten).
    /// AT-055: a dispatch note only moves forward — a set-once column is written from empty exactly once (never cleared or
    /// rewritten), the status only climbs (Draft → Approved → Cancelled, or Draft → Cancelled), a line is released once (never
    /// re-linked in place), and the series only climbs by one.
    /// </summary>
    private static void RequireForwardOnly(EntityEntry<ILogisticsTenantRow> entry)
    {
        switch (entry.Entity)
        {
            case LoadingInstructionRow:
                foreach (var column in InstructionCancelMarks.Concat(InstructionCloseMarks))
                {
                    var property = entry.Property(column);
                    if (property.IsModified && (property.OriginalValue is not null || property.CurrentValue is null))
                    {
                        throw new InvalidOperationException("Yükleme talimatının iptal alanları bir kez yazılır; değiştirilmez.");
                    }
                }

                break;
            case LoadingShareRow:
                var kind = entry.Property(nameof(LoadingShareRow.Kind));
                if ((int)kind.OriginalValue! != (int)LoadingShareKind.Shipped || (int)kind.CurrentValue! != (int)LoadingShareKind.ShipmentCancelled)
                    throw new InvalidOperationException("A recorded share changes only when a definite shipment is cancelled.");
                break;
            case ShipmentCancellationRow:
                if ((int)entry.Property(nameof(ShipmentCancellationRow.Status)).OriginalValue! != (int)ShipmentCancellationStatus.Pending)
                    throw new InvalidOperationException("A shipment cancellation is decided once.");
                break;
            case LoadingAttemptRow:
                var result = entry.Property(nameof(LoadingAttemptRow.ResultJson));
                if (!result.IsModified || result.OriginalValue is not null || result.CurrentValue is not string { Length: > 0 })
                    throw new InvalidOperationException("Fason komutun özgün cevabı aynı işlemde bir kez tamamlanır; geçmişi değişmez.");
                break;
            case DispatchNoteRow:
                foreach (var column in DispatchNoteSchema.SetOnceColumns)
                {
                    var property = entry.Property(column);
                    if (property.IsModified && (property.OriginalValue is not null || property.CurrentValue is null))
                    {
                        throw new InvalidOperationException("İrsaliyenin onay, iptal ve e-İrsaliye alanları bir kez yazılır; değiştirilmez.");
                    }
                }

                var status = entry.Property(nameof(DispatchNoteRow.Status));
                if (status.IsModified && (int)status.CurrentValue! <= (int)status.OriginalValue!)
                {
                    throw new InvalidOperationException("İrsaliye durumu yalnız ileri gider (taslak → onaylı → iptal).");
                }

                break;
            case DispatchNoteLineRow:
                var released = entry.Property(nameof(DispatchNoteLineRow.Released));
                if (released.IsModified && ((bool)released.OriginalValue! || !(bool)released.CurrentValue!))
                {
                    throw new InvalidOperationException("İrsaliye satırı yalnız bir kez serbest bırakılır.");
                }

                break;
            case DispatchNoteSeriesRow:
                var sequence = entry.Property(nameof(DispatchNoteSeriesRow.LastSequenceNo));
                if (sequence.IsModified && (long)sequence.CurrentValue! != (long)sequence.OriginalValue! + 1)
                {
                    throw new InvalidOperationException("İrsaliye serisi yalnız birer birer ilerler.");
                }

                break;
            case CustomerReturnRow:
                RequireCustomerReturnForwardOnly(entry);
                break;
            case TransferOutgoingDocumentRow:
                var documentStatus = entry.Property(nameof(TransferOutgoingDocumentRow.Status));
                var documentVersion = entry.Property(nameof(TransferOutgoingDocumentRow.Version));
                if (!documentStatus.IsModified || !documentVersion.IsModified
                    || (int)documentVersion.CurrentValue! != (int)documentVersion.OriginalValue! + 1
                    || (int)documentStatus.CurrentValue! <= (int)documentStatus.OriginalValue!)
                    throw new InvalidOperationException("Transfer cikis belgesi yalniz ileri durum ve tek surum adimiyla ilerler.");
                break;
            case WeighingDifferenceRecordRow:
                var differenceStatus = entry.Property(nameof(WeighingDifferenceRecordRow.Status));
                var differenceVersion = entry.Property(nameof(WeighingDifferenceRecordRow.Version));
                var approvedBy = entry.Property(nameof(WeighingDifferenceRecordRow.ApprovedBy));
                var approvedAt = entry.Property(nameof(WeighingDifferenceRecordRow.ApprovedAtUtc));
                if (!differenceStatus.IsModified || (int)differenceStatus.OriginalValue! != 2
                    || (int)differenceStatus.CurrentValue! != 3
                    || !differenceVersion.IsModified || (int)differenceVersion.OriginalValue! != 1
                    || (int)differenceVersion.CurrentValue! != 2
                    || !approvedBy.IsModified || approvedBy.OriginalValue is not null || approvedBy.CurrentValue is null
                    || !approvedAt.IsModified || approvedAt.OriginalValue is not null || approvedAt.CurrentValue is null)
                    throw new InvalidOperationException("Kantar farkı kaydı yalnız onay bekliyor durumundan bir kez onaylanır.");
                break;
        }
    }
}
