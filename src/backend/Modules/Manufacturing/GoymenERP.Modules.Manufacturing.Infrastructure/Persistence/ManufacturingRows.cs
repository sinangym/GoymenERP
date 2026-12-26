namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

/// <summary>Every Manufacturing row belongs to one company and is filtered and guarded by it.</summary>
internal interface IManufacturingTenantRow
{
    Guid CompanyId { get; }
}

/// <summary>The nullable-on-legacy, all-or-none technical provenance shared by plan input rows.</summary>
internal interface IPlanTechnicalSnapshotRow
{
    Guid? TechnicalProductId { get; set; }
    string? TechnicalProductVersion { get; set; }
    Guid? TechnicalFamilyId { get; set; }
    string? TechnicalFamilyCode { get; set; }
    string? TechnicalFamilySourceRevision { get; set; }
    Guid? TechnicalTemplateId { get; set; }
    string? TechnicalTemplateVersion { get; set; }
    string? TechnicalTemplateCode { get; set; }
    string? TechnicalTemplateSourceRevision { get; set; }
    Guid? TechnicalKilogramUnitCompanyId { get; set; }
    Guid? TechnicalKilogramUnitId { get; set; }
    string? TechnicalKilogramUnitCode { get; set; }
    Guid? TechnicalKilogramProfileId { get; set; }
    string? TechnicalKilogramProfileVersion { get; set; }
    DateOnly? TechnicalEffectiveOn { get; set; }
    decimal? TechnicalThicknessMm { get; set; }
    decimal? TechnicalWidthMm { get; set; }
    decimal? TechnicalLengthMm { get; set; }
}

/// <summary>The nullable-on-legacy, all-or-none commercial context shared by plan and order input rows.</summary>
internal interface IPlanCommercialContextRow
{
    Guid? CommercialPartyId { get; set; }
    Guid? CommercialCompanyPartyAccountId { get; set; }
    string? CommercialPartyVersion { get; set; }
    string? CommercialAccountVersion { get; set; }
}

/// <summary>
/// A production plan. Its content (company, work center, process, target and inputs) never changes;
/// only the approval and the version do. <see cref="PayloadHash"/> is the canonical content hash
/// that tells a replayed plan from a different plan offered under the same id. MFG-PLAN-EDIT: this row and its
/// inputs stay the plan AS CREATED (revision 0); a Draft revision is appended in <see cref="PlanRevisionRow"/> and
/// moves only the version and the update time here.
/// </summary>
internal sealed class PlanRow : IManufacturingTenantRow, IPlanProcessSpecColumns
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WorkCenterId { get; set; }
    public int Process { get; set; }
    public int Status { get; set; }
    public int? TargetBasis { get; set; }
    public decimal? TargetKg { get; set; }

    /// <summary>MFG-6: the slitting spec's winding target, or null (no spec, or a spec that winds to no target).</summary>
    public decimal? WindingTargetKg { get; set; }

    /// <summary>Üretim U2-a: the slitting spec's plan-entered net usable width, or null. Creation content.</summary>
    public decimal? NetUsableWidthMm { get; set; }

    /// <summary>Üretim U2-a (URT-D9): the plan-entered line speed as created (revision 0), or null.</summary>
    public decimal? LineSpeedMetresPerMinute { get; set; }

    /// <summary>Üretim U2-b1 (API-12): the plan-entered process spec values (all null = no spec).</summary>
    public int? PackageCount { get; set; }
    public int? PiecesPerPackage { get; set; }
    public decimal? PieceLengthMm { get; set; }
    public decimal? UnitKg { get; set; }
    public decimal? PerimeterMm { get; set; }
    public decimal? TargetThicknessMm { get; set; }
    public string? PaintDescription { get; set; }
    public string? PaintColorCode { get; set; }
    public string? PaintSelectionJson { get; set; }

    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }

    /// <summary>Üretim U2-a: the cancellation (all three set exactly when the status is Cancelled).</summary>
    public Guid? CancelledByUserId { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }

    /// <summary>
    /// Üretim U2-b / API-16 (SAT-D219): the approved sales order line the plan supplies, as Sales answered for it (all
    /// eight set, or none), and how many times the link was set or removed. Not plan content: the version does not move.
    /// </summary>
    public Guid? SalesOrderId { get; set; }
    public Guid? SalesOrderLineId { get; set; }
    public Guid? SalesCustomerPartyId { get; set; }
    public Guid? SalesCustomerAccountId { get; set; }
    public Guid? SalesProductId { get; set; }
    public int? SalesOrderLineRevision { get; set; }
    public string? SalesOrderLinkedBy { get; set; }
    public DateTimeOffset? SalesOrderLinkedAtUtc { get; set; }
    public long SalesOrderLinkRevision { get; set; }

    /// <summary>
    /// Üretim F-010a (URT-D29): the termin a user entered by hand (a calendar day, no time), or null, and how many times it
    /// was set, changed or removed. Not plan content: the version does not move.
    /// </summary>
    public DateOnly? RequestedDueDate { get; set; }
    public long DueDateRevision { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string PayloadHash { get; set; } = string.Empty;

    /// <summary>Üretim U2-d (URT-D2): the actor who saved the plan; null on a plan stored before U2-d.</summary>
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One planned parent roll of a plan, in the plan's own order. Never changes.</summary>
internal sealed class PlanInputRow : IManufacturingTenantRow, IPlanTechnicalSnapshotRow, IPlanCommercialContextRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public Guid ParentRollId { get; set; }
    public int Sequence { get; set; }
    public decimal PlannedKg { get; set; }
    public long? ExpectedLabelVersion { get; set; }
    public Guid? TechnicalProductId { get; set; }
    public string? TechnicalProductVersion { get; set; }
    public Guid? TechnicalFamilyId { get; set; }
    public string? TechnicalFamilyCode { get; set; }
    public string? TechnicalFamilySourceRevision { get; set; }
    public Guid? TechnicalTemplateId { get; set; }
    public string? TechnicalTemplateVersion { get; set; }
    public string? TechnicalTemplateCode { get; set; }
    public string? TechnicalTemplateSourceRevision { get; set; }
    public Guid? TechnicalKilogramUnitCompanyId { get; set; }
    public Guid? TechnicalKilogramUnitId { get; set; }
    public string? TechnicalKilogramUnitCode { get; set; }
    public Guid? TechnicalKilogramProfileId { get; set; }
    public string? TechnicalKilogramProfileVersion { get; set; }
    public DateOnly? TechnicalEffectiveOn { get; set; }
    public decimal? TechnicalThicknessMm { get; set; }
    public decimal? TechnicalWidthMm { get; set; }
    public decimal? TechnicalLengthMm { get; set; }
    public Guid? CommercialPartyId { get; set; }
    public Guid? CommercialCompanyPartyAccountId { get; set; }
    public string? CommercialPartyVersion { get; set; }
    public string? CommercialAccountVersion { get; set; }
}

/// <summary>
/// MFG-6: one slit line of a plan's slitting spec, in the spec's own order. A plan has a spec exactly
/// when it has slit lines. Part of the plan's content: never changes.
/// </summary>
internal sealed class PlanSlitLineRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int Sequence { get; set; }
    public decimal BandWidthMm { get; set; }
    public int BandCount { get; set; }
}

/// <summary>
/// Üretim U1-b (DEC-PRDCT-008): the Settings parameter profile captured when the plan was approved — one row per approved
/// plan that had a profile. Written in the approval's save, never changed.
/// </summary>
internal sealed class PlanParameterSnapshotRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public Guid ProfileId { get; set; }
    public string ProfileVersion { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public int Process { get; set; }
    public Guid? ProfileWorkCenterId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveThrough { get; set; }
    public DateOnly SelectedForDate { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
}

/// <summary>One captured parameter value of a plan's snapshot: a number or a choice, with its unit. Never changes.</summary>
internal sealed class PlanParameterSnapshotValueRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public string ParameterKey { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal? NumericValue { get; set; }
    public string? ChoiceValue { get; set; }

    /// <summary>Üretim U2-a: null for the profile's value, <c>Plan</c> for a plan-entered value (the line speed).</summary>
    public string? ValueSource { get; set; }
}

/// <summary>One ordered coil-to-sheet cut line of the plan as created. Never changes.</summary>
internal sealed class PlanCutLineRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public Guid LineId { get; set; }
    public int Ordinal { get; set; }
    public int Sequence { get; set; }
    public decimal LengthMm { get; set; }
    public int Count { get; set; }
}

/// <summary>
/// MFG-PLAN-EDIT: one recorded Draft revision of a plan (append-only). Revision 0 is the plan's own rows as created
/// and is never written here; a revision is the next number, with the complete work center and target it set, the
/// user's reason, who recorded it, when, and the plan version it produced. Never modified, never deleted.
/// </summary>
internal sealed class PlanRevisionRow : IManufacturingTenantRow, IPlanProcessSpecColumns
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int RevisionNo { get; set; }
    public Guid WorkCenterId { get; set; }
    public int? TargetBasis { get; set; }
    public decimal? TargetKg { get; set; }

    /// <summary>Üretim U2-a (URT-D9): the plan-entered line speed this revision set, or null.</summary>
    public decimal? LineSpeedMetresPerMinute { get; set; }

    /// <summary>Üretim U2-b1 (API-12): the plan-entered process spec values (all null = no spec).</summary>
    public int? PackageCount { get; set; }
    public int? PiecesPerPackage { get; set; }
    public decimal? PieceLengthMm { get; set; }
    public decimal? UnitKg { get; set; }
    public decimal? PerimeterMm { get; set; }
    public decimal? TargetThicknessMm { get; set; }
    public string? PaintDescription { get; set; }
    public string? PaintColorCode { get; set; }
    public string? PaintSelectionJson { get; set; }

    public string Reason { get; set; } = string.Empty;
    public long PlanVersion { get; set; }
    public string RevisedBy { get; set; } = string.Empty;
    public DateTimeOffset RevisedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Üretim U2-a (URT-D2, API-10): one recorded rejection of a Draft plan by its approver (append-only) — numbered 1..n per
/// plan, with the reason, who rejected it, when, the plan version it produced and the request's correlation. Never
/// modified, never deleted.
/// </summary>
internal sealed class PlanRejectionRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int RejectionNo { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long PlanVersion { get; set; }
    public Guid RejectedByUserId { get; set; }
    public DateTimeOffset RejectedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// F-009 D5 (URT-D35/D39): a minimal re-approval of a plan released by a cancelled order, numbered 1..n per plan; each
/// names the plan version it produced. Append-only: the write guard admits no column of the table.
/// </summary>
internal sealed class PlanReapprovalRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int ReapprovalNo { get; set; }
    public long PlanVersion { get; set; }
    public Guid ReapprovedByUserId { get; set; }
    public DateTimeOffset ReapprovedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Üretim U3-a (URT-D21, B-01): Manufacturing's copy of the allocation Inventory wrote for one plan input at the plan's
/// approval, in the same transaction. The label version Inventory returned is what the plan's order and its input issue
/// use; the allocation identity is what the input issue names. Inventory remains the owner of the allocation's state
/// (active, consumed, released); this row is append-only.
/// </summary>
internal sealed class PlanInputAllocationRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public Guid ParentRollId { get; set; }
    public Guid AllocationId { get; set; }
    public long LabelVersionAfter { get; set; }
    public decimal AllocatedKg { get; set; }
    public long PlanVersion { get; set; }
    public DateTimeOffset AllocatedAtUtc { get; set; }
}

/// <summary>
/// MFG-PLAN-EDIT: one planned parent roll of a recorded revision, in the revision's own order, with the Inventory
/// label version accepted for it. The complete input set of the revision; append-only.
/// </summary>
internal sealed class PlanRevisionInputRow : IManufacturingTenantRow, IPlanTechnicalSnapshotRow, IPlanCommercialContextRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int RevisionNo { get; set; }
    public Guid ParentRollId { get; set; }
    public int Sequence { get; set; }
    public decimal PlannedKg { get; set; }
    public long ExpectedLabelVersion { get; set; }
    public Guid? TechnicalProductId { get; set; }
    public string? TechnicalProductVersion { get; set; }
    public Guid? TechnicalFamilyId { get; set; }
    public string? TechnicalFamilyCode { get; set; }
    public string? TechnicalFamilySourceRevision { get; set; }
    public Guid? TechnicalTemplateId { get; set; }
    public string? TechnicalTemplateVersion { get; set; }
    public string? TechnicalTemplateCode { get; set; }
    public string? TechnicalTemplateSourceRevision { get; set; }
    public Guid? TechnicalKilogramUnitCompanyId { get; set; }
    public Guid? TechnicalKilogramUnitId { get; set; }
    public string? TechnicalKilogramUnitCode { get; set; }
    public Guid? TechnicalKilogramProfileId { get; set; }
    public string? TechnicalKilogramProfileVersion { get; set; }
    public DateOnly? TechnicalEffectiveOn { get; set; }
    public decimal? TechnicalThicknessMm { get; set; }
    public decimal? TechnicalWidthMm { get; set; }
    public decimal? TechnicalLengthMm { get; set; }
    public Guid? CommercialPartyId { get; set; }
    public Guid? CommercialCompanyPartyAccountId { get; set; }
    public string? CommercialPartyVersion { get; set; }
    public string? CommercialAccountVersion { get; set; }
}

/// <summary>One ordered coil-to-sheet cut line of an append-only Draft revision.</summary>
internal sealed class PlanRevisionCutLineRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public int RevisionNo { get; set; }
    public Guid LineId { get; set; }
    public int Ordinal { get; set; }
    public int Sequence { get; set; }
    public decimal LengthMm { get; set; }
    public int Count { get; set; }
}

/// <summary>
/// A production order with its own snapshot of the plan's target (the inputs are
/// <see cref="OrderInputRow"/>). Only the close and the version change.
/// </summary>
internal sealed class OrderRow : IManufacturingTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PlanId { get; set; }
    public Guid WorkCenterId { get; set; }
    public int Process { get; set; }
    public int Status { get; set; }
    public int? TargetBasis { get; set; }
    public decimal? TargetKg { get; set; }
    public Guid? ClosedByUserId { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public long Version { get; set; }

    /// <summary>URT-D66 (3): the order's termin — the plan's, copied when the order opens; null on an older order.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>URT-D66 (3): how many times the order's termin was changed on the order (0 = as copied).</summary>
    public long DueDateRevision { get; set; }

    /// <summary>F-009 D5 (URT-D33): who cancelled the order; set only with <c>Status = Cancelled</c>.</summary>
    public Guid? CancelledByUserId { get; set; }

    /// <summary>F-009 D5 (URT-D33): when the order was cancelled.</summary>
    public DateTimeOffset? CancelledAtUtc { get; set; }

    /// <summary>F-009 D5 (URT-D33): the cancel reason.</summary>
    public string? CancellationReason { get; set; }

    /// <summary>F-009 D5 (URT-D34): the plan version the cancel's release produced on the order's plan.</summary>
    public long? PlanVersionAfterCancel { get; set; }

    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One planned parent roll of an order's snapshot. Never changes.</summary>
internal sealed class OrderInputRow : IManufacturingTenantRow, IPlanCommercialContextRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ParentRollId { get; set; }
    public int Sequence { get; set; }
    public decimal PlannedKg { get; set; }
    public long? ExpectedLabelVersion { get; set; }
    public Guid? CommercialPartyId { get; set; }
    public Guid? CommercialCompanyPartyAccountId { get; set; }
    public string? CommercialPartyVersion { get; set; }
    public string? CommercialAccountVersion { get; set; }
}

/// <summary>
/// The append-only decision that justified one policy-backed order close. A missing row is valid only for a legacy
/// order closed before this runtime existed. Company/order come from the composite key; the optional approval fields
/// are all-or-none and repeat the exact order/policy versions they approved.
/// </summary>
internal sealed class OrderClosureDecisionRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }
    public long OrderVersion { get; set; }
    public Guid PolicyId { get; set; }
    public long PolicyVersion { get; set; }
    public int Process { get; set; }
    public string MaximumFirePercent { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveThrough { get; set; }
    public DateOnly SelectedForDate { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public string? ApprovalReason { get; set; }
    public long? ApprovalOrderVersion { get; set; }
    public Guid? ApprovalPolicyId { get; set; }
    public long? ApprovalPolicyVersion { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }

    /// <summary>U1-b (URT-D23): <c>Catalog</c> (version 0) or <c>Settings</c>; null on a decision stored before U1-b.</summary>
    public string? PolicySource { get; set; }

    /// <summary>U1-b (URT-D6): the line the tolerance version was scoped to; null = process-wide.</summary>
    public Guid? PolicyWorkCenterId { get; set; }

    /// <summary>U1-b (URT-D6): the ± mass-balance percent of the version, invariant text; null = unknown.</summary>
    public string? MassBalanceDifferenceTolerancePercent { get; set; }
}

/// <summary>The kind of a stored realization fact.</summary>
internal enum FactKind
{
    InputIssue = 1,
    InputReturn = 2,
    OutputDeclaration = 3,
    WipMeasurement = 4,
}

/// <summary>
/// One realization fact (R6): its own id, its order and parent roll, its mass and when it happened;
/// for an output also its class and cost status. Append-only. A fact id is unique per company and
/// kind; <see cref="PayloadHash"/> is the canonical content hash that tells a replay from a
/// different fact offered under the same id.
/// </summary>
internal sealed class FactRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public int Kind { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid ParentRollId { get; set; }
    public decimal MassKg { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public int? OutputClass { get; set; }
    public int? CostStatus { get; set; }

    /// <summary>
    /// F-009 D2 (URT-D30): the plan output line kind of an output (1 slit line, 2 cut line, 3 class line); null for an
    /// output stored before D2 ("satırsız") and for every other kind of fact.
    /// </summary>
    public int? OutputLineKind { get; set; }

    /// <summary>F-009 D2: the slit line's 1-based position, set only with <see cref="OutputLineKind"/> 1.</summary>
    public int? OutputLineSequence { get; set; }

    /// <summary>F-009 D2: the cut line's id, set only with <see cref="OutputLineKind"/> 2.</summary>
    public Guid? OutputLineId { get; set; }

    /// <summary>
    /// AK-7 (URT-D112): the declared piece count of a counted output (at least one); null for an uncounted output, every
    /// output stored before AK-7 and every other kind of fact. Set together with the two theoretical columns below.
    /// </summary>
    public int? OutputPieceCount { get; set; }

    /// <summary>AK-7: the Product owner's theoretical kg per piece captured with <see cref="OutputPieceCount"/>.</summary>
    public decimal? OutputTheoreticalKgPerPiece { get; set; }

    /// <summary>AK-7: the source evidence (card, formula, policy and unit-profile versions) of the theoretical figure.</summary>
    public string? OutputTheoreticalKgPerPieceSource { get; set; }

    /// <summary>URT-D124: the width measured on a slit roll, in millimetres; null when nobody measured it.</summary>
    public decimal? OutputWidthMm { get; set; }

    /// <summary>
    /// URT-D125: the business day of the shift the work happened in. The hours are null outside every shift; all four values are null for a fact
    /// stored before shifts were kept, or while the calendar could not be read.
    /// </summary>
    public DateOnly? ShiftDay { get; set; }

    public TimeOnly? ShiftStart { get; set; }
    public TimeOnly? ShiftEnd { get; set; }

    /// <summary>The work center calendar revision that answered.</summary>
    public long? ShiftCalendarVersion { get; set; }

    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// F-009 D2 (URT-D28, analysis §4.3): one output reversal — its own id, its order, the output declaration it takes
/// mass back from (with that declaration's parent roll), the mass, the reason, when it happened and who recorded it.
/// Append-only (R6): the declaration row is never changed. <see cref="PayloadHash"/> tells a replay from a different
/// reversal offered under the same id.
/// </summary>
internal sealed class OutputReversalRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }

    /// <summary>Always <see cref="FactKind.OutputDeclaration"/>: with <see cref="OutputId"/> it names the reversed fact.</summary>
    public int OutputKind { get; set; }

    public Guid OutputId { get; set; }
    public Guid ParentRollId { get; set; }
    public decimal MassKg { get; set; }

    /// <summary>
    /// AK-7 (URT-D112): the pieces taken back from a counted declaration (zero when only the kg is corrected); null for a
    /// reversal of an uncounted declaration and every reversal stored before AK-7.
    /// </summary>
    public int? PieceCount { get; set; }

    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// URT-S20 (URT-D62, URT-D63): one lineage edge of a declared output — an input label the output's order consumed and
/// the kg consumed of it, as Inventory staged them for the output's genealogy in the same transaction. One row per
/// (company, output, input label); append-only: the edge is a snapshot taken when the output is declared and is never
/// changed or deleted here. The share is not stored: it is <c>ProductionLineageShareCalculatorV1</c>'s answer over the
/// output's rows, so every reader takes it from the one calculator.
/// </summary>
internal sealed class OutputLineageEdgeRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }

    /// <summary>Always <see cref="FactKind.OutputDeclaration"/>: with <see cref="OutputId"/> it names the output fact.</summary>
    public int OutputKind { get; set; }

    public Guid OutputId { get; set; }
    public Guid InputLabelId { get; set; }

    /// <summary>The output's own label in Inventory (URT-D62: an independent number; the edge is the link).</summary>
    public Guid OutputLabelId { get; set; }

    /// <summary>Inventory's manufacturing genealogy transformation the edge was read from.</summary>
    public Guid GenealogyTransformationId { get; set; }

    public decimal ConsumedKg { get; set; }

    /// <summary>The share calculator version the edges were checked with when they were recorded.</summary>
    public int CalculatorVersion { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// URT-S21 (URT-D62): the output label's own code, one row per (company, output). <see cref="Source"/> is 1 (entered) or 2
/// (generated from the Ayarlar format); a generated code carries its number and the format it was made with, an entered
/// code neither. The number is the company's running output label number: a generated number is never given twice and
/// never reused. The input labels the output came from are its lineage edges, never part of this code. Append-only.
/// </summary>
internal sealed class OutputLabelCodeRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }

    /// <summary>Always <see cref="FactKind.OutputDeclaration"/>: with <see cref="OutputId"/> it names the output fact.</summary>
    public int OutputKind { get; set; }

    public Guid OutputId { get; set; }

    /// <summary>The output's label in Inventory the code was given to.</summary>
    public Guid LabelId { get; set; }

    public string LabelCode { get; set; } = string.Empty;
    public int Source { get; set; }
    public long? GeneratedNumber { get; set; }
    public string? Format { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// URT-S13 (URT-D47, URT-D65), URT-D72: one version of the company's scrap price of one calendar month, in TL per kg.
/// One row per (company, year, month, version); append-only: a version is never changed or deleted, a correction adds
/// the next version with its reason and the latest version is the month's effective price.
/// </summary>
internal sealed class MonthlyScrapPriceRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal TlPerKg { get; set; }
    public int Version { get; set; }
    public string? Reason { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>Organization's company table, referenced for the foreign key only; not migrated here.</summary>
/// <summary>
/// One completed command attempt (ADR-011): (company, command, key hash) is its key; the key itself
/// is never stored, only its uppercase SHA-256. Append-only.
/// </summary>
internal sealed class CommandRow : IManufacturingTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public string OriginalCorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// Organization's work-center table, referenced by (company, work center) against Organization's
/// alternate key, so a plan or order can never point at another company's work center. Not
/// migrated here.
/// </summary>
internal sealed class OrganizationWorkCenterReference
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
}

/// <summary>Üretim U2-b1: the process spec columns the plan row (as created) and each revision row carry alike.</summary>
internal interface IPlanProcessSpecColumns
{
    int? PackageCount { get; set; }
    int? PiecesPerPackage { get; set; }
    decimal? PieceLengthMm { get; set; }
    decimal? UnitKg { get; set; }
    decimal? PerimeterMm { get; set; }
    decimal? TargetThicknessMm { get; set; }
    string? PaintDescription { get; set; }
    string? PaintColorCode { get; set; }
    string? PaintSelectionJson { get; set; }
}
