using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Costing;
using GoymenERP.Modules.Manufacturing.Domain.Lineage;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

/// <summary>
/// Manufacturing's own tables in the <c>manufacturing</c> schema (MFG-5; ADR-002, INV-2 pattern).
/// <list type="bullet">
/// <item>Every row is a tenant row of its company: a global query filter on the server-resolved
/// company, and a write guard that refuses any row of another company, any company change and any
/// write without a resolved company.</item>
/// <item>A work center is referenced by (company, work center) against Organization's alternate
/// key, so a plan or order can never point at another company's work center; a company by its id.
/// Parent rolls and outputs are Inventory label identities only: no foreign key to Inventory in
/// this slice (T15 integration).</item>
/// <item>Plans and orders keep their content; only the approval / close and the version change.
/// Inputs and facts are append-only. Nothing is ever deleted. MFG-PLAN-EDIT: a Draft plan's revision is appended
/// (<c>PlanRevisions</c>, <c>PlanRevisionInputs</c>); the plan row keeps its creation content.</item>
/// <item>A fact id is unique per company and kind (primary key), so a retried or duplicated slip
/// cannot be stored twice even by a racing writer.</item>
/// </list>
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
public sealed partial class ManufacturingDbContext(DbContextOptions<ManufacturingDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "manufacturing";
    internal const string PlanPaintSelectionJsonCheck = "[PaintSelectionJson] IS NULL OR ISJSON([PaintSelectionJson]) = 1";

    /// <summary>
    /// Üretim F-010a (URT-D29): the termin revision is never negative and counts every stored termin (a termin was set at
    /// least once).
    /// </summary>
    internal const string PlanDueDateRevisionCheck =
        "[DueDateRevision] >= 0 AND ([RequestedDueDate] IS NULL OR [DueDateRevision] >= 1)";

    /// <summary>
    /// URT-D66 (3): an order's termin revision is never negative, and a termin changed on the order always keeps a day (an
    /// order termin is changed, never removed). Revision 0 is the copy of the plan's termin, null on an older order.
    /// </summary>
    internal const string OrderDueDateRevisionCheck =
        "[DueDateRevision] >= 0 AND ([DueDateRevision] = 0 OR [DueDate] IS NOT NULL)";

    private const string TechnicalSnapshotCheck =
        "([TechnicalProductId] IS NULL AND [TechnicalProductVersion] IS NULL "
        + "AND [TechnicalFamilyId] IS NULL AND [TechnicalFamilyCode] IS NULL AND [TechnicalFamilySourceRevision] IS NULL "
        + "AND [TechnicalTemplateId] IS NULL AND [TechnicalTemplateVersion] IS NULL AND [TechnicalTemplateCode] IS NULL "
        + "AND [TechnicalTemplateSourceRevision] IS NULL AND [TechnicalKilogramUnitCompanyId] IS NULL "
        + "AND [TechnicalKilogramUnitId] IS NULL AND [TechnicalKilogramUnitCode] IS NULL "
        + "AND [TechnicalKilogramProfileId] IS NULL AND [TechnicalKilogramProfileVersion] IS NULL "
        + "AND [TechnicalEffectiveOn] IS NULL AND [TechnicalThicknessMm] IS NULL AND [TechnicalWidthMm] IS NULL "
        + "AND [TechnicalLengthMm] IS NULL) OR "
        + "([TechnicalProductId] IS NOT NULL AND [TechnicalProductId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TechnicalProductVersion] IS NOT NULL AND LEN([TechnicalProductVersion]) > 0 "
        + "AND [TechnicalFamilyId] IS NOT NULL AND [TechnicalFamilyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TechnicalFamilyCode] IS NOT NULL AND LEN([TechnicalFamilyCode]) > 0 "
        + "AND [TechnicalFamilySourceRevision] IS NOT NULL AND LEN([TechnicalFamilySourceRevision]) > 0 "
        + "AND [TechnicalTemplateId] IS NOT NULL AND [TechnicalTemplateId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TechnicalTemplateVersion] IS NOT NULL AND LEN([TechnicalTemplateVersion]) > 0 "
        + "AND [TechnicalTemplateCode] IS NOT NULL AND LEN([TechnicalTemplateCode]) > 0 "
        + "AND [TechnicalTemplateSourceRevision] IS NOT NULL AND LEN([TechnicalTemplateSourceRevision]) > 0 "
        + "AND [TechnicalKilogramUnitCompanyId] IS NOT NULL "
        + "AND [TechnicalKilogramUnitCompanyId] = [CompanyId] "
        + "AND [TechnicalKilogramUnitId] IS NOT NULL AND [TechnicalKilogramUnitId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TechnicalKilogramUnitCode] IS NOT NULL AND LEN([TechnicalKilogramUnitCode]) > 0 "
        + "AND [TechnicalKilogramProfileId] IS NOT NULL AND [TechnicalKilogramProfileId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [TechnicalKilogramProfileVersion] IS NOT NULL AND LEN([TechnicalKilogramProfileVersion]) > 0 "
        + "AND [TechnicalEffectiveOn] IS NOT NULL "
        + "AND [TechnicalThicknessMm] IS NOT NULL AND [TechnicalThicknessMm] > 0 "
        + "AND [TechnicalWidthMm] IS NOT NULL AND [TechnicalWidthMm] > 0 "
        + "AND ([TechnicalLengthMm] IS NULL OR [TechnicalLengthMm] > 0))";

    private const string CommercialContextCheck =
        "([CommercialPartyId] IS NULL AND [CommercialCompanyPartyAccountId] IS NULL "
        + "AND [CommercialPartyVersion] IS NULL AND [CommercialAccountVersion] IS NULL) OR "
        + "([CommercialPartyId] IS NOT NULL "
        + "AND [CommercialPartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CommercialCompanyPartyAccountId] IS NOT NULL "
        + "AND [CommercialCompanyPartyAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CommercialPartyVersion] IS NOT NULL AND DATALENGTH([CommercialPartyVersion]) > 0 "
        + "AND [CommercialAccountVersion] IS NOT NULL AND DATALENGTH([CommercialAccountVersion]) > 0)";

    internal DbSet<PlanRow> Plans => Set<PlanRow>();

    internal DbSet<PlanInputRow> PlanInputs => Set<PlanInputRow>();

    internal DbSet<PlanSlitLineRow> PlanSlitLines => Set<PlanSlitLineRow>();

    internal DbSet<PlanCutLineRow> PlanCutLines => Set<PlanCutLineRow>();

    /// <summary>MFG-PLAN-EDIT: the recorded Draft revisions of plans (append-only).</summary>
    internal DbSet<PlanRevisionRow> PlanRevisions => Set<PlanRevisionRow>();

    /// <summary>MFG-PLAN-EDIT: the complete planned inputs of each recorded revision (append-only).</summary>
    internal DbSet<PlanRevisionInputRow> PlanRevisionInputs => Set<PlanRevisionInputRow>();

    internal DbSet<PlanRevisionCutLineRow> PlanRevisionCutLines => Set<PlanRevisionCutLineRow>();

    /// <summary>Üretim U2-a: the recorded rejections of Draft plans (append-only).</summary>
    internal DbSet<PlanRejectionRow> PlanRejections => Set<PlanRejectionRow>();

    /// <summary>Üretim U3-a: the Inventory allocations written for a plan's inputs at its approval (append-only).</summary>
    internal DbSet<PlanInputAllocationRow> PlanInputAllocations => Set<PlanInputAllocationRow>();

    /// <summary>F-009 D5: the minimal re-approvals of plans released by a cancelled order (append-only).</summary>
    internal DbSet<PlanReapprovalRow> PlanReapprovals => Set<PlanReapprovalRow>();

    /// <summary>Üretim U1-b: the parameter profile captured at plan approval (append-only).</summary>
    internal DbSet<PlanParameterSnapshotRow> PlanParameterSnapshots => Set<PlanParameterSnapshotRow>();

    /// <summary>Üretim U1-b: the captured parameter values (append-only).</summary>
    internal DbSet<PlanParameterSnapshotValueRow> PlanParameterSnapshotValues => Set<PlanParameterSnapshotValueRow>();

    internal DbSet<OrderRow> Orders => Set<OrderRow>();

    internal DbSet<OrderInputRow> OrderInputs => Set<OrderInputRow>();

    internal DbSet<OrderClosureDecisionRow> OrderClosureDecisions => Set<OrderClosureDecisionRow>();

    internal DbSet<FactRow> Facts => Set<FactRow>();

    /// <summary>F-009 D2: output reversals, each linked to the output declaration it takes mass back from (append-only).</summary>
    internal DbSet<OutputReversalRow> OutputReversals => Set<OutputReversalRow>();

    /// <summary>URT-S13: the company's monthly scrap prices, one per calendar month (append-only).</summary>
    internal DbSet<MonthlyScrapPriceRow> MonthlyScrapPrices => Set<MonthlyScrapPriceRow>();

    /// <summary>URT-S20 (URT-D63): the input-label edges of declared outputs with their consumed kg (append-only).</summary>
    internal DbSet<OutputLineageEdgeRow> OutputLineageEdges => Set<OutputLineageEdgeRow>();

    internal DbSet<OutputLabelCodeRow> OutputLabelCodes => Set<OutputLabelCodeRow>();

    internal DbSet<CommandRow> Commands => Set<CommandRow>();

    /// <summary>Binary collation: an actor id compares exactly, as the command service compares it.</summary>
    public const string IdentityCollation = "Latin1_General_100_BIN2";

    /// <summary>AK-7: SQL decimal precision of the theoretical kg per piece (its scale is the domain's, 12 decimals).</summary>
    internal const int TheoreticalKgPerPiecePrecision = 28;

    /// <summary>URT-D125: a fact's shift is wholly unknown, or a day with both hours or with neither (outside every shift).</summary>
    internal const string FactShiftCheck =
        "([ShiftCalendarVersion] IS NULL AND [ShiftDay] IS NULL AND [ShiftStart] IS NULL AND [ShiftEnd] IS NULL) OR ([ShiftCalendarVersion] IS NOT NULL "
        + "AND [ShiftCalendarVersion] >= 0 AND [ShiftDay] IS NOT NULL AND (([ShiftStart] IS NULL AND [ShiftEnd] IS NULL) "
        + "OR ([ShiftStart] IS NOT NULL AND [ShiftEnd] IS NOT NULL AND [ShiftStart] <> [ShiftEnd])))";

    /// <summary>URT-D124: a measured width belongs to a roll that came out: an output (kind 3) that is neither scrap nor process loss.</summary>
    internal const string FactOutputWidthCheck =
        "[OutputWidthMm] IS NULL OR ([Kind] = 3 AND [OutputClass] IN (1, 2, 3) AND [OutputWidthMm] > 0)";

    /// <summary>
    /// AK-7 (URT-D112): the positive piece count of a counted output, only on an output that is not a process loss
    /// (class 5). The theoretical kg per piece is a positive figure with its named source, or both are absent when the
    /// card gives none; every other fact carries none of them.
    /// </summary>
    internal const string FactOutputPiecesCheck =
        "([OutputPieceCount] IS NULL AND [OutputTheoreticalKgPerPiece] IS NULL AND [OutputTheoreticalKgPerPieceSource] IS NULL) "
        + "OR ([OutputPieceCount] IS NOT NULL AND [Kind] = 3 AND [OutputClass] IN (1, 2, 3, 4) AND [OutputPieceCount] > 0 "
        + "AND (([OutputTheoreticalKgPerPiece] IS NULL AND [OutputTheoreticalKgPerPieceSource] IS NULL) "
        + "OR ([OutputTheoreticalKgPerPiece] IS NOT NULL AND [OutputTheoreticalKgPerPieceSource] IS NOT NULL AND [OutputTheoreticalKgPerPiece] > 0 AND LEN([OutputTheoreticalKgPerPieceSource]) > 0)))";

    /// <summary>
    /// F-009 D2 (URT-D30): a fact carries no plan output line (every fact but an output, and an output stored before
    /// D2), or an output carries exactly one well-formed line — a slit line by its 1-based position, a cut line by its
    /// id, or its class line; only a good product binds to a slit or cut line (ASSUMPTION-URT-F009-1).
    /// </summary>
    internal const string FactOutputLineCheck =
        "([OutputLineKind] IS NULL AND [OutputLineSequence] IS NULL AND [OutputLineId] IS NULL) "
        + "OR ([Kind] = 3 AND ("
        + "([OutputLineKind] = 1 AND [OutputClass] = 1 AND [OutputLineSequence] >= 1 AND [OutputLineId] IS NULL) "
        + "OR ([OutputLineKind] = 2 AND [OutputClass] = 1 AND [OutputLineSequence] IS NULL "
        + "AND [OutputLineId] IS NOT NULL AND [OutputLineId] <> '00000000-0000-0000-0000-000000000000') "
        + "OR ([OutputLineKind] = 3 AND [OutputLineSequence] IS NULL AND [OutputLineId] IS NULL)))";

    /// <summary>
    /// URT-S13, URT-D72: the unique index that holds one row per company, month and version (version 1 is the month's
    /// first entry, each correction one more).
    /// </summary>
    internal const string MonthlyScrapPriceVersionIndex = "IX_MonthlyScrapPrices_CompanyId_Year_Month_Version";

    /// <summary>F-009 D2: every id of an output reversal is set.</summary>
    internal const string OutputReversalIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OutputId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ParentRollId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>F-009 D2: a reversal names an output declaration (fact kind 3) and takes back a positive mass.</summary>
    internal const string OutputReversalMassCheck = "[OutputKind] = 3 AND [MassKg] > 0";

    /// <summary>AK-7 (URT-D112): a reversal takes back no pieces (null, uncounted) or a whole count that is not negative.</summary>
    internal const string OutputReversalPiecesCheck = "[PieceCount] IS NULL OR [PieceCount] >= 0";

    /// <summary>F-009 D2: the reason, the recorder and the correlation are never blank.</summary>
    internal const string OutputReversalTextCheck =
        "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>URT-S13: the price row and its company are set.</summary>
    internal const string MonthlyScrapPriceIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>
    /// URT-S13: a calendar month (year within the calendar the domain accepts, month 1-12) and a price above zero
    /// (URT-D74 (1)); the domain refuses a zero or negative price first.
    /// </summary>
    internal const string MonthlyScrapPricePeriodCheck =
        "[Year] >= 1 AND [Year] <= 9999 AND [Month] >= 1 AND [Month] <= 12 AND [TlPerKg] > 0";

    /// <summary>URT-S13: the recorder and the correlation are never blank.</summary>
    internal const string MonthlyScrapPriceTextCheck = "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// URT-D72: version 1 is the month's first entry and carries no reason; a correction (version 2 or more) always
    /// carries a reason that is not blank.
    /// </summary>
    internal const string MonthlyScrapPriceVersionCheck =
        "([Version] = 1 AND [Reason] IS NULL) OR ([Version] > 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)";

    /// <summary>URT-S20: every id of a lineage edge is set, and an output label is never its own input.</summary>
    internal const string OutputLineageEdgeIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OutputId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [InputLabelId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OutputLabelId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [GenealogyTransformationId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [InputLabelId] <> [OutputLabelId]";

    /// <summary>
    /// URT-S20: an edge names an output declaration (fact kind 3), carries a positive consumed kg (without consumption
    /// there is no edge) and the share calculator version it was checked with.
    /// </summary>
    internal const string OutputLineageEdgeMassCheck =
        "[OutputKind] = 3 AND [ConsumedKg] > 0 AND [CalculatorVersion] >= 1";

    /// <summary>URT-S20: the recorder and the correlation are never blank.</summary>
    internal const string OutputLineageEdgeTextCheck = "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>URT-S20: the forward-trace index (which outputs an input label went into).</summary>
    internal const string OutputLineageEdgeInputIndex = "IX_OutputLineageEdges_CompanyId_InputLabelId";

    /// <summary>URT-S20: the backward-trace index (which input labels an output label came from).</summary>
    internal const string OutputLineageEdgeOutputLabelIndex = "IX_OutputLineageEdges_CompanyId_OutputLabelId";

    /// <summary>URT-S21: every id of an output label code is set and it names an output declaration (kind 3).</summary>
    internal const string OutputLabelCodeIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OutputId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LabelId] <> '00000000-0000-0000-0000-000000000000' AND [OutputKind] = 3";

    /// <summary>
    /// URT-S21 (URT-D62): an entered code (1) carries no number and no format; a generated code (2) carries its positive
    /// number and the Ayarlar format it was made with.
    /// </summary>
    internal const string OutputLabelCodeSourceCheck =
        "([Source] = 1 AND [GeneratedNumber] IS NULL AND [Format] IS NULL) "
        + "OR ([Source] = 2 AND [GeneratedNumber] IS NOT NULL AND [GeneratedNumber] > 0 "
        + "AND [Format] IS NOT NULL AND LEN([Format]) > 0)";

    /// <summary>URT-S21: the code, the recorder and the correlation are never blank.</summary>
    internal const string OutputLabelCodeTextCheck =
        "LEN([LabelCode]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>URT-S21 (URT-D62): one output label code is given once in a company.</summary>
    internal const string OutputLabelCodeCodeIndex = "IX_OutputLabelCodes_CompanyId_LabelCode";

    /// <summary>URT-S21 (URT-D62): one generated output label number is given once in a company, never reused.</summary>
    internal const string OutputLabelCodeNumberIndex = "IX_OutputLabelCodes_CompanyId_GeneratedNumber";

    /// <summary>URT-S21: one output label code per output label.</summary>
    internal const string OutputLabelCodeLabelIndex = "IX_OutputLabelCodes_CompanyId_LabelId";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureOrganizationReferences(modelBuilder);
        ConfigurePlans(modelBuilder);
        ConfigurePlanInputs(modelBuilder);
        ConfigurePlanSlitLines(modelBuilder);
        ConfigurePlanCutLines(modelBuilder);
        ConfigurePlanRevisions(modelBuilder);
        ConfigurePlanRejections(modelBuilder);
        ConfigurePlanReapprovals(modelBuilder);
        ConfigureSalesCancellations(modelBuilder);
        ConfigurePlanPriorityVersions(modelBuilder);
        ConfigureManualQueues(modelBuilder);
        ConfigureReopenings(modelBuilder);
        ConfigureCostGenerations(modelBuilder);
        ConfigureNonKgInputs(modelBuilder);
        ConfigurePlanInputAllocations(modelBuilder);
        ConfigurePlanParameterSnapshots(modelBuilder);
        ConfigureOrders(modelBuilder);
        ConfigureOrderInputs(modelBuilder);
        ConfigureOrderClosureDecisions(modelBuilder);
        ConfigureFacts(modelBuilder);
        ConfigureOutputReversals(modelBuilder);
        ConfigureMonthlyScrapPrices(modelBuilder);
        ConfigureOutputLineageEdges(modelBuilder);
        ConfigureOutputLabelCodes(modelBuilder);
        ConfigureCommands(modelBuilder);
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

    private static void ConfigureOrganizationReferences(ModelBuilder modelBuilder)
    {
        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        var workCenter = modelBuilder.Entity<OrganizationWorkCenterReference>();
        workCenter.ToTable("WorkCenters", "organization", table => table.ExcludeFromMigrations());
        workCenter.HasKey(x => new { x.CompanyId, x.Id });
    }

    private void ConfigurePlans(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PlanRow>();
        entity.ToTable("Plans", Schema, table =>
        {
            table.HasCheckConstraint("CK_Plans_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'");
            // U2-a: 3 = Cancelled.
            table.HasCheckConstraint("CK_Plans_Enums", "[Process] IN (1, 2, 3, 4, 5) AND [Status] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_Plans_Target",
                "([TargetBasis] IS NULL AND [TargetKg] IS NULL) OR ([TargetBasis] IN (1, 2) AND [TargetKg] > 0)");
            // U2-a: a cancelled plan keeps its approval trace when it was approved before, and none otherwise.
            table.HasCheckConstraint("CK_Plans_Approval",
                "([Status] = 1 AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL) "
                + "OR ([Status] = 2 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL) "
                + "OR ([Status] = 3 AND (([ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL) "
                + "OR ([ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL)))");
            table.HasCheckConstraint("CK_Plans_Cancellation",
                "([Status] = 3 AND [CancelledByUserId] IS NOT NULL "
                + "AND [CancelledByUserId] <> '00000000-0000-0000-0000-000000000000' AND [CancelledAtUtc] IS NOT NULL "
                + "AND [CancellationReason] IS NOT NULL AND LEN([CancellationReason]) > 0) "
                + "OR ([Status] <> 3 AND [CancelledByUserId] IS NULL AND [CancelledAtUtc] IS NULL "
                + "AND [CancellationReason] IS NULL)");
            table.HasCheckConstraint("CK_Plans_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_Plans_WindingTarget", "[WindingTargetKg] IS NULL OR [WindingTargetKg] > 0");
            table.HasCheckConstraint("CK_Plans_NetUsableWidth",
                "[NetUsableWidthMm] IS NULL OR ([NetUsableWidthMm] > 0 AND [Process] = 1)");
            table.HasCheckConstraint("CK_Plans_LineSpeed",
                "[LineSpeedMetresPerMinute] IS NULL OR ([LineSpeedMetresPerMinute] > 0 AND [Process] IN (1, 3))");
            ProcessSpecValueChecks(table, "Plans");
            // U2-b1: each process spec value only on its processes (2 = Cold Rolling, 3 = Tube / Profile, 4 = Paint);
            // a Paint spec names its paint.
            table.HasCheckConstraint("CK_Plans_ProcessSpecProcess",
                "([PackageCount] IS NULL AND [PiecesPerPackage] IS NULL AND [PieceLengthMm] IS NULL OR [Process] IN (3, 4)) "
                + "AND ([UnitKg] IS NULL OR [Process] = 3) "
                + "AND ([PerimeterMm] IS NULL AND [PaintDescription] IS NULL AND [PaintColorCode] IS NULL AND [PaintSelectionJson] IS NULL OR [Process] = 4) "
                + "AND ([TargetThicknessMm] IS NULL OR [Process] = 2) "
                + "AND ([Process] <> 4 OR [PaintDescription] IS NOT NULL OR [PaintSelectionJson] IS NOT NULL OR ([PackageCount] IS NULL "
                + "AND [PiecesPerPackage] IS NULL AND [PieceLengthMm] IS NULL AND [PerimeterMm] IS NULL "
                + "AND [PaintColorCode] IS NULL))");
            // U2-d (URT-D2): the preparer, when kept, is a non-empty actor id.
            table.HasCheckConstraint("CK_Plans_CreatedBy", "[CreatedBy] IS NULL OR LEN([CreatedBy]) > 0");
            // U2-b / API-16 (SAT-D219): the sales order link is whole or absent, and every link counts in its revision.
            table.HasCheckConstraint("CK_Plans_SalesOrderLink",
                "([SalesOrderId] IS NULL AND [SalesOrderLineId] IS NULL AND [SalesCustomerPartyId] IS NULL "
                + "AND [SalesCustomerAccountId] IS NULL AND [SalesProductId] IS NULL AND [SalesOrderLineRevision] IS NULL "
                + "AND [SalesOrderLinkedBy] IS NULL AND [SalesOrderLinkedAtUtc] IS NULL) "
                + "OR ([SalesOrderId] IS NOT NULL AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesOrderLineId] IS NOT NULL AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesCustomerPartyId] IS NOT NULL "
                + "AND [SalesCustomerPartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesCustomerAccountId] IS NOT NULL "
                + "AND [SalesCustomerAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesProductId] IS NOT NULL AND [SalesProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesOrderLineRevision] IS NOT NULL AND [SalesOrderLineRevision] >= 0 "
                + "AND [SalesOrderLinkedBy] IS NOT NULL AND LEN([SalesOrderLinkedBy]) > 0 "
                + "AND [SalesOrderLinkedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint("CK_Plans_SalesOrderLinkRevision",
                "[SalesOrderLinkRevision] >= 0 AND ([SalesOrderLineId] IS NULL OR [SalesOrderLinkRevision] >= 1)");
            // F-010a (URT-D29): every stored termin is counted by its revision.
            table.HasCheckConstraint("CK_Plans_DueDateRevision", PlanDueDateRevisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.TargetKg).HasPrecision(18, 3);
        entity.Property(x => x.WindingTargetKg).HasPrecision(18, 3);
        entity.Property(x => x.NetUsableWidthMm).HasPrecision(18, 3);
        entity.Property(x => x.LineSpeedMetresPerMinute).HasPrecision(18, 6);
        ProcessSpecColumns(entity);
        entity.Property(x => x.CancellationReason).HasMaxLength(ProductionPlan.DecisionReasonMaximumLength);
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.CreatedBy).HasMaxLength(ProductionPlan.PreparedByMaximumLength);
        entity.Property(x => x.SalesOrderLinkedBy).HasMaxLength(PlanSalesOrderLink.LinkedByMaximumLength);
        entity.Property(x => x.SalesOrderLinkRevision).HasDefaultValue(0L);
        entity.Property(x => x.RequestedDueDate).HasColumnType("date");
        entity.Property(x => x.DueDateRevision).HasDefaultValue(0L);
        // U2-b / API-16: Sales' linked-supply read asks by (company, sales order).
        entity.HasIndex(x => new { x.CompanyId, x.SalesOrderId })
            .HasDatabaseName("IX_Plans_SalesOrder")
            .HasFilter("[SalesOrderId] IS NOT NULL");
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        WorkCenterOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePlanInputs(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PlanInputRow>();
        entity.ToTable("PlanInputs", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanInputs_Roll", "[ParentRollId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PlanInputs_Mass", "[PlannedKg] > 0");
            table.HasCheckConstraint("CK_PlanInputs_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_PlanInputs_LabelVersion",
                "[ExpectedLabelVersion] IS NULL OR [ExpectedLabelVersion] >= 1");
            table.HasCheckConstraint("CK_PlanInputs_TechnicalSnapshot", TechnicalSnapshotCheck);
            table.HasCheckConstraint("CK_PlanInputs_CommercialContext", CommercialContextCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.PlanId, x.ParentRollId });
        entity.HasIndex(x => new { x.CompanyId, x.PlanId, x.Sequence }).IsUnique();
        entity.Property(x => x.PlannedKg).HasPrecision(18, 3);
        ConfigureTechnicalSnapshot(entity);
        entity.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>MFG-6: a plan's slit lines, bound by (company, plan) like its inputs; append-only.</summary>
    private void ConfigurePlanSlitLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PlanSlitLineRow>();
        entity.ToTable("PlanSlitLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanSlitLines_Width", "[BandWidthMm] > 0");
            table.HasCheckConstraint("CK_PlanSlitLines_Count", "[BandCount] >= 1");
            table.HasCheckConstraint("CK_PlanSlitLines_Sequence", "[Sequence] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.PlanId, x.Sequence });
        entity.Property(x => x.BandWidthMm).HasPrecision(18, 3);
        entity.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePlanCutLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PlanCutLineRow>();
        entity.ToTable("PlanCutLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanCutLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [Ordinal] >= 1");
            table.HasCheckConstraint("CK_PlanCutLines_Length", "[LengthMm] > 0");
            table.HasCheckConstraint("CK_PlanCutLines_Count", "[Count] >= 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.PlanId, x.LineId });
        entity.HasIndex(x => new { x.CompanyId, x.PlanId, x.Ordinal }).IsUnique();
        entity.Property(x => x.LengthMm).HasPrecision(18, 3);
        entity.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Üretim U2-b1: the process spec values' own checks, alike on the plan and each revision.</summary>
    private static void ProcessSpecValueChecks<TRow>(TableBuilder<TRow> table, string tableName)
        where TRow : class
    {
        table.HasCheckConstraint($"CK_{tableName}_ProcessSpecValues",
            "([PackageCount] IS NULL OR [PackageCount] >= 1) AND ([PiecesPerPackage] IS NULL OR [PiecesPerPackage] >= 1) "
            + "AND ([PieceLengthMm] IS NULL OR [PieceLengthMm] > 0) AND ([UnitKg] IS NULL OR [UnitKg] > 0) "
            + "AND ([PerimeterMm] IS NULL OR [PerimeterMm] > 0) AND ([TargetThicknessMm] IS NULL OR [TargetThicknessMm] > 0) "
            + "AND ([PaintDescription] IS NULL OR LEN([PaintDescription]) > 0) "
            + "AND ([PaintColorCode] IS NULL OR LEN([PaintColorCode]) > 0)");
        table.HasCheckConstraint($"CK_{tableName}_PaintSelection", PlanPaintSelectionJsonCheck);
    }

    private static void ProcessSpecColumns<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IPlanProcessSpecColumns
    {
        entity.Property(x => x.PieceLengthMm).HasPrecision(18, 3);
        entity.Property(x => x.UnitKg).HasPrecision(18, 4);
        entity.Property(x => x.PerimeterMm).HasPrecision(18, 3);
        entity.Property(x => x.TargetThicknessMm).HasPrecision(18, 3);
        entity.Property(x => x.PaintDescription).HasMaxLength(PlanProcessSpec.PaintDescriptionMaximumLength);
        entity.Property(x => x.PaintColorCode).HasMaxLength(PlanProcessSpec.PaintColorCodeMaximumLength);
        entity.Property(x => x.PaintSelectionJson).HasColumnType("nvarchar(max)");
    }

    /// <summary>
    /// MFG-PLAN-EDIT: a plan's recorded Draft revisions and their complete inputs, bound by (company, plan) like the
    /// plan's own inputs; the revision's work center by (company, work center) to Organization's alternate key, as the
    /// plan's. Append-only: the write guard admits no column of either table.
    /// </summary>
    private void ConfigurePlanRevisions(ModelBuilder modelBuilder)
    {
        var revision = modelBuilder.Entity<PlanRevisionRow>();
        revision.ToTable("PlanRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanRevisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000' AND [RevisionNo] >= 1 AND [PlanVersion] >= 2");
            table.HasCheckConstraint("CK_PlanRevisions_Target",
                "([TargetBasis] IS NULL AND [TargetKg] IS NULL) OR ([TargetBasis] IN (1, 2) AND [TargetKg] > 0)");
            table.HasCheckConstraint("CK_PlanRevisions_Text",
                "LEN([Reason]) > 0 AND LEN([RevisedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_PlanRevisions_LineSpeed",
                "[LineSpeedMetresPerMinute] IS NULL OR [LineSpeedMetresPerMinute] > 0");
            ProcessSpecValueChecks(table, "PlanRevisions");
        });
        revision.HasKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo });
        revision.Property(x => x.TargetKg).HasPrecision(18, 3);
        revision.Property(x => x.LineSpeedMetresPerMinute).HasPrecision(18, 6);
        ProcessSpecColumns(revision);
        revision.Property(x => x.Reason).HasMaxLength(ManufacturingStoreCodes.PlanRevisionReasonMaximumLength).IsRequired();
        revision.Property(x => x.RevisedBy).HasMaxLength(128).IsRequired();
        revision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        revision.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        WorkCenterOf(revision);
        revision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var input = modelBuilder.Entity<PlanRevisionInputRow>();
        input.ToTable("PlanRevisionInputs", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanRevisionInputs_Roll", "[ParentRollId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PlanRevisionInputs_Mass", "[PlannedKg] > 0");
            table.HasCheckConstraint("CK_PlanRevisionInputs_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_PlanRevisionInputs_LabelVersion", "[ExpectedLabelVersion] >= 1");
            table.HasCheckConstraint("CK_PlanRevisionInputs_TechnicalSnapshot", TechnicalSnapshotCheck);
            table.HasCheckConstraint("CK_PlanRevisionInputs_CommercialContext", CommercialContextCheck);
        });
        input.HasKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo, x.ParentRollId });
        input.HasIndex(x => new { x.CompanyId, x.PlanId, x.RevisionNo, x.Sequence }).IsUnique();
        input.Property(x => x.PlannedKg).HasPrecision(18, 3);
        ConfigureTechnicalSnapshot(input);
        input.HasOne<PlanRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo })
            .HasPrincipalKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo })
            .OnDelete(DeleteBehavior.Restrict);
        input.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var cutLine = modelBuilder.Entity<PlanRevisionCutLineRow>();
        cutLine.ToTable("PlanRevisionCutLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanRevisionCutLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [Ordinal] >= 1");
            table.HasCheckConstraint("CK_PlanRevisionCutLines_Length", "[LengthMm] > 0");
            table.HasCheckConstraint("CK_PlanRevisionCutLines_Count", "[Count] >= 1");
        });
        cutLine.HasKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo, x.LineId });
        cutLine.HasIndex(x => new { x.CompanyId, x.PlanId, x.RevisionNo, x.Ordinal }).IsUnique();
        cutLine.Property(x => x.LengthMm).HasPrecision(18, 3);
        cutLine.HasOne<PlanRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo })
            .HasPrincipalKey(x => new { x.CompanyId, x.PlanId, x.RevisionNo })
            .OnDelete(DeleteBehavior.Restrict);
        cutLine.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// Üretim U2-a (URT-D2, API-10): a plan's recorded rejections, bound by (company, plan) like its revisions; numbered
    /// 1..n per plan. Append-only: the write guard admits no column of the table.
    /// </summary>
    private void ConfigurePlanRejections(ModelBuilder modelBuilder)
    {
        var rejection = modelBuilder.Entity<PlanRejectionRow>();
        rejection.ToTable("PlanRejections", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanRejections_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [RejectedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [RejectionNo] >= 1 "
                + "AND [PlanVersion] >= 2");
            table.HasCheckConstraint("CK_PlanRejections_Text", "LEN([Reason]) > 0 AND LEN([CorrelationId]) > 0");
        });
        rejection.HasKey(x => new { x.CompanyId, x.PlanId, x.RejectionNo });
        rejection.HasIndex(x => new { x.CompanyId, x.PlanId, x.PlanVersion }).IsUnique();
        rejection.Property(x => x.Reason).HasMaxLength(ProductionPlan.DecisionReasonMaximumLength).IsRequired();
        rejection.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        rejection.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        rejection.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// F-009 D5 (URT-D35/D39): a plan's minimal re-approvals, bound by (company, plan) like its rejections; numbered 1..n
    /// per plan, each at its own plan version.
    /// </summary>
    private void ConfigurePlanReapprovals(ModelBuilder modelBuilder)
    {
        var reapproval = modelBuilder.Entity<PlanReapprovalRow>();
        reapproval.ToTable("PlanReapprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanReapprovals_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ReapprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ReapprovalNo] >= 1 "
                + "AND [PlanVersion] >= 3");
            table.HasCheckConstraint("CK_PlanReapprovals_Text", "LEN([CorrelationId]) > 0");
        });
        reapproval.HasKey(x => new { x.CompanyId, x.PlanId, x.ReapprovalNo });
        reapproval.HasIndex(x => new { x.CompanyId, x.PlanId, x.PlanVersion }).IsUnique();
        reapproval.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        reapproval.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        reapproval.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// Üretim U3-a (URT-D21, B-01): one row per (company, plan, parent roll), written with the plan's approval in the same
    /// transaction as Inventory's allocation. Append-only: the write guard admits no column of the table.
    /// </summary>
    private void ConfigurePlanInputAllocations(ModelBuilder modelBuilder)
    {
        var allocation = modelBuilder.Entity<PlanInputAllocationRow>();
        allocation.ToTable("PlanInputAllocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanInputAllocations_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ParentRollId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AllocationId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PlanInputAllocations_Values",
                "[LabelVersionAfter] >= 1 AND [AllocatedKg] > 0 AND [PlanVersion] >= 2");
        });
        // F-009 D5: one generation per approval or re-approval — the plan version names the generation.
        allocation.HasKey(x => new { x.CompanyId, x.PlanId, x.PlanVersion, x.ParentRollId });
        allocation.HasIndex(x => new { x.CompanyId, x.AllocationId }).IsUnique();
        allocation.Property(x => x.AllocatedKg).HasPrecision(18, 3);
        allocation.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        allocation.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void ConfigureTechnicalSnapshot<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IPlanTechnicalSnapshotRow
    {
        entity.Property(x => x.TechnicalProductVersion)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumProductVersionLength).IsUnicode(false);
        entity.Property(x => x.TechnicalFamilyCode)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumCodeLength).IsUnicode(false);
        entity.Property(x => x.TechnicalFamilySourceRevision)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumRevisionLength).IsUnicode(false);
        entity.Property(x => x.TechnicalTemplateVersion)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumRevisionLength).IsUnicode(false);
        entity.Property(x => x.TechnicalTemplateCode)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumCodeLength).IsUnicode(false);
        entity.Property(x => x.TechnicalTemplateSourceRevision)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumRevisionLength).IsUnicode(false);
        entity.Property(x => x.TechnicalKilogramUnitCode)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumCodeLength).IsUnicode(false);
        entity.Property(x => x.TechnicalKilogramProfileVersion)
            .HasMaxLength(PlanTechnicalParameterSnapshotV1.MaximumRevisionLength).IsUnicode(false);
        entity.Property(x => x.TechnicalEffectiveOn).HasColumnType("date");
        entity.Property(x => x.TechnicalThicknessMm).HasPrecision(18, 3);
        entity.Property(x => x.TechnicalWidthMm).HasPrecision(18, 3);
        entity.Property(x => x.TechnicalLengthMm).HasPrecision(18, 3);
    }

    private void ConfigureOrders(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderRow>();
        entity.ToTable("Orders", Schema, table =>
        {
            table.HasCheckConstraint("CK_Orders_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Orders_Enums", "[Process] IN (1, 2, 3, 4, 5) AND [Status] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_Orders_Target",
                "([TargetBasis] IS NULL AND [TargetKg] IS NULL) OR ([TargetBasis] IN (1, 2) AND [TargetKg] > 0)");
            table.HasCheckConstraint("CK_Orders_Close",
                "([Status] = 1 AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL) "
                + "OR ([Status] = 2 AND [ClosedByUserId] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL) "
                + "OR ([Status] = 3 AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL)");
            // F-009 D5 (URT-D33/D34): a cancelled order carries its cancel trace and the plan version its release made.
            table.HasCheckConstraint("CK_Orders_Cancel",
                "([Status] = 3 AND [CancelledByUserId] IS NOT NULL "
                + "AND [CancelledByUserId] <> '00000000-0000-0000-0000-000000000000' AND [CancelledAtUtc] IS NOT NULL "
                + "AND [CancellationReason] IS NOT NULL AND LEN([CancellationReason]) > 0 "
                + "AND [PlanVersionAfterCancel] IS NOT NULL AND [PlanVersionAfterCancel] >= 3) "
                + "OR ([Status] <> 3 AND [CancelledByUserId] IS NULL AND [CancelledAtUtc] IS NULL "
                + "AND [CancellationReason] IS NULL AND [PlanVersionAfterCancel] IS NULL)");
            table.HasCheckConstraint("CK_Orders_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_Orders_DueDateRevision", OrderDueDateRevisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.TargetKg).HasPrecision(18, 3);
        entity.Property(x => x.DueDate).HasColumnType("date");
        entity.Property(x => x.DueDateRevision).HasDefaultValue(0L);
        entity.Property(x => x.CancellationReason).HasMaxLength(ProductionOrder.CancellationReasonMaximumLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // U2-a (URT-D1): one plan opens exactly one order — held by SQL too, so racing writers cannot open two.
        // F-009 D5 (URT-D34): a cancelled order no longer holds its plan; the plan may open one live order again.
        entity.HasIndex(x => new { x.CompanyId, x.PlanId }).IsUnique().HasFilter("[Status] <> 3");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        WorkCenterOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOrderInputs(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderInputRow>();
        entity.ToTable("OrderInputs", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderInputs_Roll", "[ParentRollId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OrderInputs_Mass", "[PlannedKg] > 0");
            table.HasCheckConstraint("CK_OrderInputs_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_OrderInputs_LabelVersion",
                "[ExpectedLabelVersion] IS NULL OR [ExpectedLabelVersion] >= 1");
            table.HasCheckConstraint("CK_OrderInputs_CommercialContext", CommercialContextCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.OrderId, x.ParentRollId });
        entity.HasIndex(x => new { x.CompanyId, x.OrderId, x.Sequence }).IsUnique();
        entity.Property(x => x.PlannedKg).HasPrecision(18, 3);
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// Üretim U1-b (DEC-PRDCT-008): one captured parameter profile per approved plan and its values, bound by (company,
    /// plan) like the plan's inputs; append-only (the write guard admits no modification).
    /// </summary>
    private void ConfigurePlanParameterSnapshots(ModelBuilder modelBuilder)
    {
        var snapshot = modelBuilder.Entity<PlanParameterSnapshotRow>();
        snapshot.ToTable("PlanParameterSnapshots", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanParameterSnapshots_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PlanId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProfileId] <> '00000000-0000-0000-0000-000000000000' AND [Process] IN (1, 2, 3, 4, 5) "
                + "AND ([ProfileWorkCenterId] IS NULL OR [ProfileWorkCenterId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_PlanParameterSnapshots_Source",
                "([Source] = 'Catalog' AND [ProfileVersion] = '0') "
                + "OR ([Source] = 'Settings' AND LEN([ProfileVersion]) > 0 AND [ProfileVersion] NOT LIKE '%[^0-9]%' "
                + "AND [ProfileVersion] LIKE '%[1-9]%')");
            table.HasCheckConstraint("CK_PlanParameterSnapshots_Window",
                "([EffectiveThrough] IS NULL OR [EffectiveThrough] >= [EffectiveFrom]) AND [SelectedForDate] >= [EffectiveFrom] "
                + "AND ([EffectiveThrough] IS NULL OR [SelectedForDate] <= [EffectiveThrough])");
        });
        snapshot.HasKey(x => new { x.CompanyId, x.PlanId });
        snapshot.Property(x => x.ProfileVersion).HasMaxLength(PlanParameterSnapshotV1.MaximumVersionLength).IsUnicode(false);
        snapshot.Property(x => x.Source).HasMaxLength(PlanParameterSnapshotV1.MaximumSourceLength).IsUnicode(false);
        snapshot.HasOne<PlanRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        snapshot.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var value = modelBuilder.Entity<PlanParameterSnapshotValueRow>();
        value.ToTable("PlanParameterSnapshotValues", Schema, table =>
        {
            table.HasCheckConstraint("CK_PlanParameterSnapshotValues_Key",
                "LEN([ParameterKey]) BETWEEN 1 AND 64 AND [ParameterKey] NOT LIKE '%[^A-Za-z0-9]%'");
            table.HasCheckConstraint("CK_PlanParameterSnapshotValues_Unit", "LEN(LTRIM(RTRIM([Unit]))) > 0");
            table.HasCheckConstraint("CK_PlanParameterSnapshotValues_Shape",
                "([NumericValue] IS NOT NULL AND [ChoiceValue] IS NULL) "
                + "OR ([NumericValue] IS NULL AND [ChoiceValue] IS NOT NULL AND LEN([ChoiceValue]) > 0)");
            // U2-a (URT-D9): a plan-entered value is a number.
            table.HasCheckConstraint("CK_PlanParameterSnapshotValues_Source",
                "[ValueSource] IS NULL OR ([ValueSource] = 'Plan' AND [NumericValue] IS NOT NULL)");
        });
        value.HasKey(x => new { x.CompanyId, x.PlanId, x.ParameterKey });
        value.Property(x => x.ParameterKey).HasMaxLength(PlanParameterValueV1.MaximumKeyLength).IsUnicode(false)
            .UseCollation(IdentityCollation);
        value.Property(x => x.Unit).HasMaxLength(PlanParameterValueV1.MaximumUnitLength).IsUnicode(false);
        value.Property(x => x.NumericValue).HasPrecision(18, 6);
        value.Property(x => x.ChoiceValue).HasMaxLength(PlanParameterValueV1.MaximumChoiceLength).IsUnicode(false);
        value.Property(x => x.ValueSource).HasMaxLength(PlanParameterValueV1.MaximumSourceLength).IsUnicode(false);
        value.HasOne<PlanParameterSnapshotRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.PlanId })
            .OnDelete(DeleteBehavior.Restrict);
        value.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOrderClosureDecisions(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderClosureDecisionRow>();
        entity.ToTable("OrderClosureDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderClosureDecisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderVersion] >= 1 AND [PolicyVersion] >= 0 AND [Process] IN (1, 2, 3, 4, 5) "
                + "AND LEN([MaximumFirePercent]) > 0 AND [IsActive] = 1");
            // U1-b (URT-D23): the catalog is version 0, a published Settings version ≥ 1; a decision stored before U1-b has
            // no source and is a published version.
            table.HasCheckConstraint("CK_OrderClosureDecisions_Source",
                "([PolicySource] = 'Catalog' AND [PolicyVersion] = 0) "
                + "OR (([PolicySource] IS NULL OR [PolicySource] = 'Settings') AND [PolicyVersion] >= 1)");
            table.HasCheckConstraint("CK_OrderClosureDecisions_Scope",
                "([PolicyWorkCenterId] IS NULL OR [PolicyWorkCenterId] <> '00000000-0000-0000-0000-000000000000') "
                + "AND ([MassBalanceDifferenceTolerancePercent] IS NULL OR LEN([MassBalanceDifferenceTolerancePercent]) > 0)");
            table.HasCheckConstraint("CK_OrderClosureDecisions_Window",
                "([EffectiveThrough] IS NULL OR [EffectiveThrough] >= [EffectiveFrom]) "
                + "AND [SelectedForDate] >= [EffectiveFrom] "
                + "AND ([EffectiveThrough] IS NULL OR [SelectedForDate] <= [EffectiveThrough])");
            table.HasCheckConstraint("CK_OrderClosureDecisions_Approval",
                "([ApprovedByUserId] IS NULL AND [ApprovalReason] IS NULL AND [ApprovalOrderVersion] IS NULL "
                + "AND [ApprovalPolicyId] IS NULL AND [ApprovalPolicyVersion] IS NULL AND [ApprovedAtUtc] IS NULL) "
                + "OR ([ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ApprovalReason] IS NOT NULL AND LEN([ApprovalReason]) > 0 "
                + "AND [ApprovalOrderVersion] IS NOT NULL AND [ApprovalOrderVersion] = [OrderVersion] "
                + "AND [ApprovalPolicyId] IS NOT NULL AND [ApprovalPolicyId] = [PolicyId] "
                + "AND [ApprovalPolicyVersion] IS NOT NULL AND [ApprovalPolicyVersion] = [PolicyVersion] "
                + "AND [ApprovedAtUtc] IS NOT NULL)");
        });
        entity.HasKey(x => new { x.CompanyId, x.OrderId, x.OrderVersion });
        entity.Property(x => x.MaximumFirePercent).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.PolicySource).HasMaxLength(16).IsUnicode(false);
        entity.Property(x => x.MassBalanceDifferenceTolerancePercent).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.ApprovalReason)
            .HasMaxLength(ClosureExceptionApprovalV1.ReasonMaximumLength);
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureFacts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<FactRow>();
        entity.ToTable("Facts", Schema, table =>
        {
            table.HasCheckConstraint("CK_Facts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ParentRollId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Facts_Kind", "[Kind] IN (1, 2, 3, 4)");
            // Issue, return and output carry a positive mass; a WIP reading may be zero, never negative.
            table.HasCheckConstraint("CK_Facts_Mass", "([Kind] = 4 AND [MassKg] >= 0) OR ([Kind] IN (1, 2, 3) AND [MassKg] > 0)");
            table.HasCheckConstraint("CK_Facts_Output",
                "([Kind] = 3 AND [OutputClass] IN (1, 2, 3, 4, 5) AND [CostStatus] IN (1, 2, 3)) "
                + "OR ([Kind] <> 3 AND [OutputClass] IS NULL AND [CostStatus] IS NULL)");
            table.HasCheckConstraint("CK_Facts_Text", "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Facts_OutputLine", FactOutputLineCheck);
            table.HasCheckConstraint("CK_Facts_OutputPieces", FactOutputPiecesCheck);
            table.HasCheckConstraint("CK_Facts_Shift", FactShiftCheck);
            table.HasCheckConstraint("CK_Facts_OutputWidth", FactOutputWidthCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Kind, x.Id });
        entity.Property(x => x.MassKg).HasPrecision(18, 3);
        entity.Property(x => x.OutputTheoreticalKgPerPiece)
            .HasPrecision(TheoreticalKgPerPiecePrecision, OutputTheoreticalKilogramsPerPiece.Scale);
        entity.Property(x => x.OutputTheoreticalKgPerPieceSource)
            .HasMaxLength(OutputTheoreticalKilogramsPerPiece.SourceVersionMaximumLength).IsUnicode(false);
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.OutputWidthMm).HasPrecision(18, 3);
        entity.Property(x => x.ShiftStart).HasPrecision(0);
        entity.Property(x => x.ShiftEnd).HasPrecision(0);
        entity.HasIndex(x => new { x.CompanyId, x.OrderId });
        entity.HasIndex(x => new { x.CompanyId, x.ShiftDay });
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// F-009 D2 (URT-D28, analysis §4.3): one row per output reversal, keyed by (company, id). It is bound by
    /// (company, order) to its order and by (company, kind 3, output id) to the output declaration it reverses, so it
    /// can never name another company's order or a fact that is not an output. The bound "reversals ≤ declaration" is
    /// the domain's, held under the order's concurrency token.
    /// </summary>
    private void ConfigureOutputReversals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutputReversalRow>();
        entity.ToTable("OutputReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutputReversals_Identity", OutputReversalIdentityCheck);
            table.HasCheckConstraint("CK_OutputReversals_Mass", OutputReversalMassCheck);
            table.HasCheckConstraint("CK_OutputReversals_Pieces", OutputReversalPiecesCheck);
            table.HasCheckConstraint("CK_OutputReversals_Text", OutputReversalTextCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.MassKg).HasPrecision(18, 3);
        entity.Property(x => x.Reason).HasMaxLength(OutputReversal.ReasonMaximumLength).IsRequired();
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.OrderId });
        entity.HasOne<FactRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OutputKind, x.OutputId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Kind, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// URT-S13 (URT-D47, URT-D65), URT-D72: the versions of a company's scrap price per (company, year, month), keyed by
    /// (company, id). The unique index on (company, year, month, version) holds one row per version also against a
    /// concurrent writer, so two first entries or two corrections of the same version never both land; the latest
    /// version is the month's effective price. The row is append-only (the default write guard refuses any change or
    /// delete): a correction adds a version, the old one stays.
    /// </summary>
    private void ConfigureMonthlyScrapPrices(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<MonthlyScrapPriceRow>();
        entity.ToTable("MonthlyScrapPrices", Schema, table =>
        {
            table.HasCheckConstraint("CK_MonthlyScrapPrices_Identity", MonthlyScrapPriceIdentityCheck);
            table.HasCheckConstraint("CK_MonthlyScrapPrices_Period", MonthlyScrapPricePeriodCheck);
            table.HasCheckConstraint("CK_MonthlyScrapPrices_Text", MonthlyScrapPriceTextCheck);
            table.HasCheckConstraint("CK_MonthlyScrapPrices_Version", MonthlyScrapPriceVersionCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.TlPerKg).HasPrecision(18, ScrapPriceTlPerKg.Scale);
        entity.Property(x => x.RecordedBy).HasMaxLength(MonthlyScrapPrice.RecordedByMaximumLength)
            .UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(MonthlyScrapPrice.ReasonMaximumLength);
        entity.HasIndex(x => new { x.CompanyId, x.Year, x.Month, x.Version })
            .IsUnique()
            .HasDatabaseName(MonthlyScrapPriceVersionIndex);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// URT-S20 (URT-D62, URT-D63): one lineage edge per (company, output, input label). It is bound by (company, order) to
    /// its order and by (company, kind 3, output id) to the output declaration it belongs to, so it can never name another
    /// company's order or a fact that is not an output. The two trace indexes serve the backward (output label) and the
    /// forward (input label) read. The row is append-only (the default write guard refuses any change or delete).
    /// </summary>
    private void ConfigureOutputLineageEdges(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutputLineageEdgeRow>();
        entity.ToTable("OutputLineageEdges", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutputLineageEdges_Identity", OutputLineageEdgeIdentityCheck);
            table.HasCheckConstraint("CK_OutputLineageEdges_Mass", OutputLineageEdgeMassCheck);
            table.HasCheckConstraint("CK_OutputLineageEdges_Text", OutputLineageEdgeTextCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.OutputId, x.InputLabelId });
        entity.Property(x => x.ConsumedKg).HasPrecision(18, Kilograms.Scale);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.InputLabelId }).HasDatabaseName(OutputLineageEdgeInputIndex);
        entity.HasIndex(x => new { x.CompanyId, x.OutputLabelId }).HasDatabaseName(OutputLineageEdgeOutputLabelIndex);
        entity.HasOne<FactRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OutputKind, x.OutputId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Kind, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// URT-S21 (URT-D62): one own code per (company, output), bound by (company, order) to its order and by (company, kind 3,
    /// output id) to its output declaration. The code is unique in the company, a generated number is unique in the company
    /// (the running number is never given twice), and an output label carries one code. Append-only (the default write
    /// guard refuses any change or delete).
    /// </summary>
    private void ConfigureOutputLabelCodes(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutputLabelCodeRow>();
        entity.ToTable("OutputLabelCodes", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutputLabelCodes_Identity", OutputLabelCodeIdentityCheck);
            table.HasCheckConstraint("CK_OutputLabelCodes_Source", OutputLabelCodeSourceCheck);
            table.HasCheckConstraint("CK_OutputLabelCodes_Text", OutputLabelCodeTextCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.OutputId });
        entity.Property(x => x.LabelCode).HasMaxLength(ProductionOutputLabelCodes.MaximumCodeLength).IsRequired();
        entity.Property(x => x.Format).HasMaxLength(ProductionOutputLabelCodes.MaximumFormatLength);
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.LabelCode }).IsUnique().HasDatabaseName(OutputLabelCodeCodeIndex);
        entity.HasIndex(x => new { x.CompanyId, x.GeneratedNumber })
            .IsUnique()
            .HasFilter("[GeneratedNumber] IS NOT NULL")
            .HasDatabaseName(OutputLabelCodeNumberIndex);
        entity.HasIndex(x => new { x.CompanyId, x.LabelId }).IsUnique().HasDatabaseName(OutputLabelCodeLabelIndex);
        entity.HasOne<FactRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OutputKind, x.OutputId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Kind, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        OrderOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// ADR-011 command log: one record per (company, command name, key hash); the key only as its
    /// uppercase SHA-256, the request hash and the actor beside it, the answer as JSON.
    /// </summary>
    private void ConfigureCommands(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CommandRow>();
        entity.ToTable("Commands", Schema, table =>
        {
            table.HasCheckConstraint("CK_Commands_Hashes",
                "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_Commands_Text",
                "LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND LEN([OriginalCorrelationId]) > 0");
            table.HasCheckConstraint("CK_Commands_ResultJson", "ISJSON([ResultJson]) = 1");
        });
        entity.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        entity.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.OriginalCorrelationId).HasMaxLength(128).IsRequired();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>A row at one work center, bound by (company, work center) to Organization's alternate key.</summary>
    private static void WorkCenterOf<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IManufacturingTenantRow
    {
        entity.HasOne<OrganizationWorkCenterReference>().WithMany()
            .HasForeignKey("CompanyId", "WorkCenterId")
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>A row of one order, bound by (company, order) so it can never name another company's order.</summary>
    private static void OrderOf<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IManufacturingTenantRow
    {
        entity.HasOne<OrderRow>().WithMany()
            .HasForeignKey("CompanyId", "OrderId")
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ApplyWriteGuards()
    {
        ManufacturingAuditEventTenantGuard.Validate(this, companyContext);

        foreach (var entry in ChangeTracker.Entries<IManufacturingTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Üretim kayıtları silinmez; düzeltme yeni bir olgudur.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Üretim kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Üretim kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            if (entry.State == EntityState.Modified)
            {
                // URT-D33/D34: cancellation facts may be written once, only on the initial Open → Cancelled transition.
                var initialOrderCancellation = entry.Entity is OrderRow order
                    && order.Status == (int)OrderStatus.Cancelled
                    && entry.Property<int>(nameof(OrderRow.Status)).OriginalValue == (int)OrderStatus.Open
                    && entry.Property<Guid?>(nameof(OrderRow.CancelledByUserId)).OriginalValue is null
                    && entry.Property<DateTimeOffset?>(nameof(OrderRow.CancelledAtUtc)).OriginalValue is null
                    && entry.Property<string?>(nameof(OrderRow.CancellationReason)).OriginalValue is null
                    && entry.Property<long?>(nameof(OrderRow.PlanVersionAfterCancel)).OriginalValue is null;
                string[] allowed = entry.Entity switch
                {
                    // U2-a: the cancellation moves the status and sets its three columns; the content never changes.
                    PlanRow => [nameof(PlanRow.Status), nameof(PlanRow.ApprovedByUserId), nameof(PlanRow.ApprovedAtUtc),
                        nameof(PlanRow.CancelledByUserId), nameof(PlanRow.CancelledAtUtc),
                        nameof(PlanRow.CancellationReason), nameof(PlanRow.Version), nameof(PlanRow.UpdatedAtUtc),
                        // U2-b / API-16: the sales order link snapshot and its own revision move together (all or none).
                        nameof(PlanRow.SalesOrderId), nameof(PlanRow.SalesOrderLineId),
                        nameof(PlanRow.SalesCustomerPartyId), nameof(PlanRow.SalesCustomerAccountId),
                        nameof(PlanRow.SalesProductId), nameof(PlanRow.SalesOrderLineRevision),
                        nameof(PlanRow.SalesOrderLinkedBy), nameof(PlanRow.SalesOrderLinkedAtUtc),
                        nameof(PlanRow.SalesOrderLinkRevision),
                        // F-010a (URT-D29): the hand-entered termin and its own revision move together.
                        nameof(PlanRow.RequestedDueDate), nameof(PlanRow.DueDateRevision)],
                    OrderRow when initialOrderCancellation => [nameof(OrderRow.Status), nameof(OrderRow.ClosedByUserId), nameof(OrderRow.ClosedAtUtc),
                        nameof(OrderRow.Version), nameof(OrderRow.UpdatedAtUtc), nameof(OrderRow.DueDate), nameof(OrderRow.DueDateRevision),
                        nameof(OrderRow.CancelledByUserId), nameof(OrderRow.CancelledAtUtc),
                        nameof(OrderRow.CancellationReason), nameof(OrderRow.PlanVersionAfterCancel)],
                    OrderRow => [nameof(OrderRow.Status), nameof(OrderRow.ClosedByUserId), nameof(OrderRow.ClosedAtUtc),
                        nameof(OrderRow.Version), nameof(OrderRow.UpdatedAtUtc),
                        // URT-D66 (3): the order's termin and its own revision move together.
                        nameof(OrderRow.DueDate), nameof(OrderRow.DueDateRevision)],
                    // MFG-PLAN-EDIT: a revision is APPEND-ONLY — it adds its rows and moves only the plan's version and
                    // update time (admitted above). Nothing of a recorded revision may change afterwards.
                    PlanRevisionRow => [],
                    PlanRevisionInputRow => [],
                    PlanCutLineRow => [],
                    PlanRevisionCutLineRow => [],
                    // URT-D113: the decision is written once.
                    SalesCancellationRow when entry.Property<int?>(nameof(SalesCancellationRow.Decision)).OriginalValue is null =>
                        [nameof(SalesCancellationRow.Decision), nameof(SalesCancellationRow.DecidedAtUtc), nameof(SalesCancellationRow.DecidedBy)],
                    // U2-a: a rejection is append-only too.
                    PlanRejectionRow => [],
                    // U3-a: a plan input allocation is append-only too.
                    PlanInputAllocationRow => [],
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
                        "Üretim kaydının yalnız izinli alanı değişir; girdiler ve olgular değişmez.");
                }
            }
        }
    }
}
