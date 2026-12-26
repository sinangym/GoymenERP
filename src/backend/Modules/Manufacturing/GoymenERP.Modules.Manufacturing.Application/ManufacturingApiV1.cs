using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Engines;
using GoymenERP.Modules.Manufacturing.Domain.Engines.Balance;
using GoymenERP.Modules.Manufacturing.Domain.Lineage;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Manufacturing.Application;

// MFG-API (#313, card approved 2026-09-18): the authorized Manufacturing command surface. Kilograms
// travel as lossless invariant text (Ö2), as Inventory's reads do; a JSON number would lose digits in
// a browser. Every id is the caller's (R3): the same id with the same content is a replay.

/// <summary>
/// A new Draft plan. Üretim U2-a: <see cref="LineSpeedMetresPerMinute"/> is the optional line speed entered on a Slitting
/// or Tube / Profile plan (URT-D9), lossless positive decimal text; it wins over the parameter profile for this plan.
/// </summary>
public sealed record SavePlanRequestV1(
    Guid PlanId, Guid WorkCenterId, IReadOnlyList<PlannedInputRequestV1>? Inputs, TargetRequestV1? Target,
    SlittingSpecRequestV1? SlittingSpec = null, CutToLengthSpecRequestV1? CutToLengthSpec = null,
    string? LineSpeedMetresPerMinute = null, PlanProcessSpecRequestV1? ProcessSpec = null);

public sealed record SlitLineRequestV1(string? BandWidthMm, int Count);

/// <summary>
/// The immutable Slitting content declared when a plan is created. Line order is significant and preserved.
/// <see cref="WindingTargetKg"/> is optional. Üretim U2-a: <see cref="NetUsableWidthMm"/> (optional, Ö2 millimetres) is
/// the net usable width entered on the plan; it cannot exceed a planned parent coil's width. All other calculation
/// inputs remain owner-provided and fail closed when unavailable.
/// </summary>
public sealed record SlittingSpecRequestV1(
    IReadOnlyList<SlitLineRequestV1>? Lines,
    string? WindingTargetKg = null,
    string? NetUsableWidthMm = null);

public sealed record CutToLengthLineRequestV1(Guid LineId, int Sequence, string? LengthMm, int Count);

public sealed record CutToLengthSpecRequestV1(IReadOnlyList<CutToLengthLineRequestV1>? Lines);

public sealed record PlanCommercialContextRequestV1(
    Guid PartyId,
    Guid CompanyPartyAccountId,
    string? PartyVersion,
    string? AccountVersion);

public sealed record PlannedInputRequestV1(
    Guid ParentRollId,
    string? PlannedKg,
    string ExpectedLabelVersion,
    PlanCommercialContextRequestV1? CommercialContext = null);

/// <summary><see cref="Basis"/> is <c>InputMass</c> or <c>GoodOutputMass</c>, the plan's declared basis.</summary>
public sealed record TargetRequestV1(string? Basis, string? Kg);

public sealed record ApprovePlanRequestV1(long ExpectedVersion);

/// <summary>
/// Üretim U2-a (URT-D2, API-10): the approver's rejection of a Draft plan at the version the caller read, with the
/// reason (1–256 characters, required). The plan stays a Draft with the rejection recorded.
/// </summary>
public sealed record RejectPlanRequestV1(long ExpectedVersion, string? Reason);

/// <summary>
/// Üretim U2-a (API-11): the cancellation of a Draft plan, or of an approved plan that opened no order, at the version the
/// caller read, with the reason (1–256 characters, required). The plan is kept as Cancelled, never deleted.
/// </summary>
public sealed record CancelPlanRequestV1(long ExpectedVersion, string? Reason);

/// <summary>
/// MFG-PLAN-EDIT: the Draft plan's new content AS A WHOLE — work center, planned inputs (each with the Inventory label
/// version the caller read) and the optional target — at the version the caller read, with the user's reason. The
/// process is not in the request: it is the plan's own and never changes. The same grammar as the plan save.
/// </summary>
public sealed record RevisePlanRequestV1(
    long ExpectedVersion, Guid WorkCenterId, IReadOnlyList<PlannedInputRequestV1>? Inputs, TargetRequestV1? Target,
    string? Reason, CutToLengthSpecRequestV1? CutToLengthSpec = null, string? LineSpeedMetresPerMinute = null,
    PlanProcessSpecRequestV1? ProcessSpec = null);

public sealed record CreateOrderRequestV1(Guid OrderId, Guid PlanId);

/// <summary>
/// The close of the order at the version the caller read. <see cref="ExceptionReason"/> is absent on the normal
/// attempt and may be supplied only after the server requires the separately authorized tolerance exception.
/// </summary>
public sealed record CloseOrderRequestV1(long ExpectedVersion, string? ExceptionReason = null);

/// <summary>An input issue, an unused-input return or a WIP reading of one parent roll, at its own time (R6).</summary>
public sealed record RecordFactRequestV1(
    Guid FactId, long ExpectedVersion, Guid ParentRollId, string? Kg, DateTimeOffset? OccurredAtUtc);

public sealed record IssueInventoryInputRequestV1(
    Guid IssueId, long ExpectedVersion, Guid ParentRollId, Guid MovementId, string? Kg,
    DateTimeOffset? OccurredAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

public sealed record ReturnInventoryInputRequestV1(
    Guid ReturnId, long ExpectedVersion, Guid ParentRollId, string? ExpectedParentLabelVersion,
    Guid MovementId, string? Kg, DateTimeOffset? OccurredAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SourceIssueMovementId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

/// <summary>
/// F-009 D3 (API-25, URT-S2): takes <see cref="Kg"/> back from one recorded output declaration (the path's fact id) as an
/// append-only reversal. <see cref="ReversalId"/> is the new reversal fact, <see cref="MovementId"/> Inventory's reversal
/// movement and <see cref="LabelId"/> the output's label at its read <see cref="ExpectedLabelVersion"/>.
/// <see cref="Reason"/> is required (1 to the domain's maximum characters, trimmed, no control characters).
/// </summary>
/// <para>
/// AK-7 (URT-D112): <see cref="PieceCount"/> is the number of pieces the correction takes back from a counted output
/// (zero when only the weighed kg is corrected); it is required for a counted output and refused for an uncounted one.
/// </para>
public sealed record CorrectOutputRequestV1(
    Guid ReversalId, long ExpectedVersion, Guid LabelId, string? ExpectedLabelVersion, Guid MovementId, string? Kg,
    string? Reason, DateTimeOffset? OccurredAtUtc, int? PieceCount = null);

/// <summary>
/// URT-S16 (BS-14, URT-D43): <see cref="RemnantClassification"/> is the stock label classification the operator chose
/// for a <c>UsableRemnant</c> output, <c>Standard</c> or <c>SecondQuality</c>; omitted or null means SecondQuality. It
/// is refused with any other output class, whose label classification follows the fixed mapping.
/// AK-7 (URT-D112): <see cref="PieceCount"/> is the counted pieces of the output, with <see cref="Kg"/> the weighed kg;
/// required when the product's card names the piece unit with a theoretical kg per piece, refused when it does not.
/// <see cref="AccountClass"/> is optional: <c>SemiFinished</c> (151) or <c>FinishedProduced</c> (152). Without it the product card decides, and
/// when the card does not, the output is recorded without a class. Refused for a customer's goods and for scrap.
/// </summary>
public sealed record DeclareInventoryOutputRequestV1(
    Guid OutputId, long ExpectedVersion, Guid ParentRollId, string? ExpectedParentLabelVersion,
    string? OutputClass, Guid ProductId, string? ExpectedProductVersion, Guid LotId, Guid LabelId,
    string? LabelCode, string? HeatNumber, string? CoilNumber, IReadOnlyList<string>? RequiredDocuments,
    string? OwnerKind, Guid OwnerId, string? CustodianKind, Guid CustodianId, Guid LocationId,
    string? InitialBlock, Guid MovementId, string? Kg, DateTimeOffset? OccurredAtUtc,
    string? RemnantClassification = null, ManufacturingOutputLineReferenceV1? OutputLine = null, int? PieceCount = null,
    string? AccountClass = null, string? WidthMm = null);

/// <summary>
/// The outputs of one order recorded together, in the order they are listed: all of them or none. <see cref="ExpectedVersion"/> is the order's
/// version before the first one; each recorded output moves it by one. A refusal names the row it met as <c>outputs[2].labelCode</c>
/// (counted from zero).
/// </summary>
public sealed record DeclareInventoryOutputsRequestV1(long ExpectedVersion, IReadOnlyList<DeclareInventoryOutputRowV1>? Outputs)
{
    /// <summary>A technical bound on one transaction, not a production rule.</summary>
    public const int MaximumRows = 100;
}

/// <summary>One output of <see cref="DeclareInventoryOutputsRequestV1"/>; every field means what it means on
/// <see cref="DeclareInventoryOutputRequestV1"/>.</summary>
public sealed record DeclareInventoryOutputRowV1(
    Guid OutputId, Guid ParentRollId, string? ExpectedParentLabelVersion,
    string? OutputClass, Guid ProductId, string? ExpectedProductVersion, Guid LotId, Guid LabelId,
    string? LabelCode, string? HeatNumber, string? CoilNumber, IReadOnlyList<string>? RequiredDocuments,
    string? OwnerKind, Guid OwnerId, string? CustodianKind, Guid CustodianId, Guid LocationId,
    string? InitialBlock, Guid MovementId, string? Kg, DateTimeOffset? OccurredAtUtc,
    string? RemnantClassification = null, ManufacturingOutputLineReferenceV1? OutputLine = null, int? PieceCount = null,
    string? AccountClass = null, string? WidthMm = null)
{
    internal DeclareInventoryOutputRequestV1 At(long expectedVersion) => new(OutputId, expectedVersion, ParentRollId,
        ExpectedParentLabelVersion, OutputClass, ProductId, ExpectedProductVersion, LotId, LabelId, LabelCode, HeatNumber, CoilNumber,
        RequiredDocuments, OwnerKind, OwnerId, CustodianKind, CustodianId, LocationId, InitialBlock, MovementId, Kg, OccurredAtUtc,
        RemnantClassification, OutputLine, PieceCount, AccountClass, WidthMm);
}

/// <summary>URT-D30: the user's exact plan output line, or the class line for an unlined output class.</summary>
public sealed record ManufacturingOutputLineReferenceV1(string Kind, int? SlitLineSequence, Guid? CutLineId);

/// <summary><see cref="OutputClass"/> is one of the five <c>OutputClass</c> names.</summary>
public sealed record DeclareOutputRequestV1(
    Guid FactId, long ExpectedVersion, Guid ParentRollId, string? OutputClass, string? Kg, DateTimeOffset? OccurredAtUtc);

public sealed record CapturedPlanFamilyRevisionViewV1(Guid FamilyId, string FamilyCode, string SourceRevision);

public sealed record CapturedPlanTemplateRevisionViewV1(
    Guid TemplateId, string TemplateVersion, string TemplateCode, string SourceRevision);

public sealed record CapturedPlanKilogramUnitViewV1(
    Guid CompanyId, Guid UnitId, string UnitCode, Guid ProfileId, string ProfileVersion);

/// <summary>
/// Product/Settings facts captured for this exact planned Inventory label. Null on legacy plans;
/// legacy is unavailable and is never filled by reading the current Product card.
/// </summary>
public sealed record CapturedPlanTechnicalSnapshotViewV1(
    Guid ProductId,
    string ProductVersion,
    CapturedPlanFamilyRevisionViewV1 Family,
    CapturedPlanTemplateRevisionViewV1 Template,
    string ThicknessMm,
    string WidthMm,
    string? LengthMm,
    CapturedPlanKilogramUnitViewV1 UnitKg,
    DateOnly EffectiveOn);

/// <summary>
/// Exact Counterparty party/account provenance captured for a customer or tolling input. Null is legacy or
/// company-owned input; a read never replaces a captured version with the Counterparty record's current version.
/// </summary>
public sealed record CapturedPlanCommercialContextViewV1(
    Guid PartyId,
    Guid CompanyPartyAccountId,
    string PartyVersion,
    string AccountVersion);

public sealed record PlannedInputViewV1(
    Guid ParentRollId,
    string PlannedKg,
    CapturedPlanTechnicalSnapshotViewV1? TechnicalSnapshot = null,
    CapturedPlanCommercialContextViewV1? CommercialContext = null);

public sealed record TargetViewV1(string Basis, string Kg);

public sealed record SlitLineViewV1(string BandWidthMm, int Count);

/// <summary>The plan's slitting spec; <see cref="NetUsableWidthMm"/> (U2-a) is null when it was not entered.</summary>
public sealed record SlittingSpecViewV1(IReadOnlyList<SlitLineViewV1> Lines, string? WindingTargetKg,
    string? NetUsableWidthMm = null);

public sealed record CutToLengthLineViewV1(Guid LineId, int Sequence, string LengthMm, int Count);

public sealed record CutToLengthSpecViewV1(IReadOnlyList<CutToLengthLineViewV1> Lines);

/// <summary>
/// One captured parameter value (Üretim U1-b): the engine input name (= the Settings key), its unit and either the
/// number as lossless invariant text or the choice. <see cref="Source"/> (U2-a) is <c>Plan</c> for a value entered on the
/// plan that replaced the profile's (the line speed, URT-D9), null for the profile's own value.
/// </summary>
public sealed record PlanParameterValueViewV1(string Key, string Unit, string? Number, string? Choice,
    string? Source = null);

/// <summary>
/// The Settings parameter profile captured when the plan was approved (DEC-PRDCT-008, URT-D9): the exact profile id,
/// version text, source (<c>Catalog</c> = reviewed version 0, <c>Settings</c> = a published version), the line it is scoped
/// to (null = the process profile), its window, the date it was selected for and its values. Every later calculation of
/// the plan uses these values; a newer profile published later never changes them.
/// </summary>
public sealed record PlanParameterSnapshotViewV1(
    Guid ProfileId, string ProfileVersion, string Source, Guid? WorkCenterId, DateOnly EffectiveFrom,
    DateOnly? EffectiveThrough, DateOnly SelectedForDate, IReadOnlyList<PlanParameterValueViewV1> Values);

/// <summary>Üretim U2-a: one recorded rejection of the plan — its reason, the rejecting user, when, and the version it produced.</summary>
public sealed record PlanRejectionViewV1(int Number, string Reason, Guid RejectedByUserId, DateTimeOffset RejectedAtUtc,
    long PlanVersion);

/// <summary>Üretim U2-a: the plan's cancellation — its reason, the cancelling user and when.</summary>
public sealed record PlanCancellationViewV1(string Reason, Guid CancelledByUserId, DateTimeOffset CancelledAtUtc);

/// <summary>
/// A plan. <see cref="ParameterSnapshot"/> (U1-b, additive) is the profile captured at approval; null for a draft (whose
/// <see cref="Calculation"/> uses the profile in force today), for a plan approved before U1-b and for an approval for
/// which Settings had no profile of the process. Üretim U2-a (additive): <see cref="LineSpeedMetresPerMinute"/> is the
/// plan-entered line speed (Slitting, Tube / Profile), <see cref="OrderId"/> the one order the plan opened (URT-D1),
/// <see cref="Rejections"/> every recorded rejection (oldest first) and <see cref="Cancellation"/> the cancellation of a
/// Cancelled plan. Üretim U2-d (additive, URT-D2): <see cref="PreparedBy"/> is the actor id of who prepared the current
/// version (its last reviser, else who saved it) — that user cannot approve or reject it; null for a plan stored before
/// U2-d and never revised. An id only, never a name. Üretim U2-b / API-16 (additive, SAT-D219):
/// <see cref="SalesOrderLink"/> is the approved sales order line the plan supplies, or null, and
/// <see cref="SalesOrderLinkRevision"/> how many times the link was set or removed (the next link request sends it back).
/// Üretim F-010a (additive, URT-D29): <see cref="RequestedDueDate"/> is the termin a user entered by hand (a calendar day,
/// no time), or null, and <see cref="DueDateRevision"/> how many times it was set, changed or removed (the next termin
/// request sends it back). Neither moves the plan's version.
/// </summary>
public sealed record PlanReapprovalViewV1(int Number, Guid ReapprovedByUserId, DateTimeOffset ReapprovedAtUtc, long PlanVersion);

public sealed record PlanViewV1(
    Guid PlanId, Guid CompanyId, Guid WorkCenterId, string Process, string Status, long Version,
    IReadOnlyList<PlannedInputViewV1> Inputs, TargetViewV1? Target, Guid? ApprovedByUserId, DateTimeOffset? ApprovedAtUtc,
    PlanPreviewViewV1? Calculation = null, SlittingSpecViewV1? SlittingSpec = null,
    CutToLengthSpecViewV1? CutToLengthSpec = null, PlanParameterSnapshotViewV1? ParameterSnapshot = null,
    string? LineSpeedMetresPerMinute = null, Guid? OrderId = null,
    IReadOnlyList<PlanRejectionViewV1>? Rejections = null, PlanCancellationViewV1? Cancellation = null,
    PlanProcessSpecViewV1? ProcessSpec = null, string? PreparedBy = null,
    PlanSalesOrderLinkViewV1? SalesOrderLink = null, long SalesOrderLinkRevision = 0,
    DateOnly? RequestedDueDate = null, long DueDateRevision = 0, bool RequiresReapproval = false,
    IReadOnlyList<PlanReapprovalViewV1>? Reapprovals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Operation = null);

/// <summary>
/// MFG-PLAN-EDIT: one planned parent roll of a history entry, with the Inventory label version accepted for it
/// (null only for a plan stored before label versions were kept). The edit form sends it back for a kept roll, and
/// Inventory revalidates it; a roll whose label moved on is refused and must be selected again.
/// </summary>
public sealed record PlanRevisionInputViewV1(
    Guid ParentRollId,
    string PlannedKg,
    string? ExpectedLabelVersion,
    CapturedPlanCommercialContextViewV1? CommercialContext = null,
    CapturedPlanTechnicalSnapshotViewV1? TechnicalSnapshot = null);

/// <summary>
/// MFG-PLAN-EDIT: one entry of a plan's history. Revision 0 is the plan as created (no reason, no reviser); each later
/// revision is one Draft edit: the complete content it set, the plan version it produced, its reason, the actor id
/// that recorded it and when. The last entry is the plan's current content.
/// </summary>
public sealed record PlanRevisionViewV1(
    int Revision, long PlanVersion, Guid WorkCenterId, IReadOnlyList<PlanRevisionInputViewV1> Inputs,
    TargetViewV1? Target, string? Reason, string? RevisedBy, DateTimeOffset RecordedAtUtc,
    CutToLengthSpecViewV1? CutToLengthSpec = null, string? LineSpeedMetresPerMinute = null,
    PlanProcessSpecViewV1? ProcessSpec = null);

/// <summary>MFG-PLAN-EDIT: the plan's history, oldest first.</summary>
public sealed record PlanRevisionListViewV1(Guid PlanId, IReadOnlyList<PlanRevisionViewV1> Revisions);

/// <summary>
/// One parent roll's balance from the stored facts: issued − returned = outputs + WIP + unexplained.
/// The unexplained difference keeps its sign and is never folded into a class.
/// </summary>
public sealed record RollBalanceViewV1(
    Guid ParentRollId, string PlannedKg, string IssuedKg, string ReturnedKg, string NetIssuedKg,
    IReadOnlyDictionary<string, string> OutputsKg, string WorkInProgressKg, string UnexplainedKg, bool IsFullyAccounted,
    CapturedPlanCommercialContextViewV1? CommercialContext = null);

/// <summary>Only in the basis the plan declared; otherwise <c>Basis</c> is null (unavailable, never 0).</summary>
public sealed record RemainingTargetViewV1(string? Basis, string? TargetKg, string? AchievedKg, string? RemainingKg);

/// <summary>URT-D32/D56: the prior close and its separate reasoned reopening; retained through every later correction.</summary>
public sealed record OrderReopeningViewV1(long ClosedOrderVersion, Guid ClosedByUserId, DateTimeOffset ClosedAtUtc,
    long ReopenedOrderVersion, Guid ReopenedByUserId, DateTimeOffset ReopenedAtUtc, string Reason);

/// <summary>
/// Cost is a status only in this view; separate versioned cost reads carry figures. AK-7 (URT-D112):
/// <see cref="OutputPieces"/> lists the counted outputs with their real/theoretical kg per piece deviation; it is omitted
/// (not serialized) for an order without a counted output, so earlier answers keep their shape.
/// </summary>
public sealed record OrderViewV1(
    Guid OrderId, Guid CompanyId, Guid PlanId, Guid WorkCenterId, string Process, string Status, long Version,
    TargetViewV1? Target, RemainingTargetViewV1 RemainingTarget, IReadOnlyList<RollBalanceViewV1> Rolls,
    string CostStatus, Guid? ClosedByUserId, DateTimeOffset? ClosedAtUtc,
    DateOnly? DueDate = null, long DueDateRevision = 0, DateOnly? PlanDueDate = null, bool DueDateDiffersFromPlan = false,
    string? CancellationReason = null, Guid? CancelledByUserId = null, DateTimeOffset? CancelledAtUtc = null,
    IReadOnlyList<ManufacturingOutputLineReferenceV1>? OutputLines = null,
    IReadOnlyList<OrderReopeningViewV1>? Reopenings = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<OutputPieceViewV1>? OutputPieces = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Operation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<OutputWidthViewV1>? OutputWidths = null);

/// <summary>
/// URT-D124: the names of the operations that are a special case of a process. The process stays what it is
/// (<c>Slitting</c>); a plan or order that is no special case has no operation name.
/// </summary>
public static class ManufacturingOperationNamesV1
{
    /// <summary>One narrower roll out of each parent roll (kenar dilme).</summary>
    public const string EdgeTrim = "EdgeTrim";
}

/// <summary>
/// URT-D124: the widths of one slit roll. <see cref="ParentWidthMm"/> and <see cref="PlannedWidthMm"/> are the plan's own figures
/// (null when the plan has none); <see cref="MeasuredWidthMm"/> is what the declaration carried, null when nobody measured it;
/// <see cref="DifferenceMm"/> is measured − planned. No tolerance is applied: none is decided.
/// </summary>
public sealed record OutputWidthViewV1(
    Guid OutputId, Guid ParentRollId, string OutputClass, string NetKg, string? ParentWidthMm, string? PlannedWidthMm,
    string? MeasuredWidthMm, string? DifferenceMm);

/// <summary>
/// One plan in the plan list (MFG-PLAN-LIST): its stored row only — the work center and process it was bound to,
/// its status and version, how many parent rolls it plans and their planned mass together, its declared target and
/// its creation, approval and (U2-a) cancellation times. No engine answer, no spec, no roll label and no order: the
/// plan read names its one order (URT-D1) and the order list answers the orders.
/// </summary>
public sealed record PlanSummaryViewV1(
    Guid PlanId, Guid WorkCenterId, string Process, string Status, long Version, int PlannedRollCount,
    string PlannedInputKg, TargetViewV1? Target, DateTimeOffset CreatedAtUtc, DateTimeOffset? ApprovedAtUtc,
    DateTimeOffset? CancelledAtUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Operation = null);

/// <summary>
/// One page of the company's plans, newest first. <see cref="NextCursor"/> null is the end; the cursor is opaque
/// and belongs to the company and to the plan list's ordering that produced it.
/// </summary>
public sealed record PlanListViewV1(IReadOnlyList<PlanSummaryViewV1> Plans, string? NextCursor);

/// <summary>
/// One order in the list: its stored facts only — the plan and work center it came from, its status and
/// version, how many parent rolls its snapshot plans and their planned mass together. No balance, no engine
/// answer and no roll label: a balance is the order read's answer roll by roll, and the label is Inventory's
/// read (ÜRÜN / T15), not this module's.
/// </summary>
public sealed record OrderSummaryViewV1(
    Guid OrderId, Guid PlanId, Guid WorkCenterId, string Process, string Status, long Version,
    int PlannedRollCount, string PlannedInputKg, TargetViewV1? Target, DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Operation = null);

/// <summary>
/// One page of the company's orders, newest first. <see cref="NextCursor"/> null is the end; the cursor is
/// opaque and belongs to the company and ordering that produced it.
/// </summary>
public sealed record OrderListViewV1(IReadOnlyList<OrderSummaryViewV1> Orders, string? NextCursor);

/// <summary>
/// One GDC-BAL/1 answer as the engine gave it: <c>Computed</c> with its unrounded value as lossless text, or
/// <c>Unavailable</c> naming every missing input, or <c>Refused</c> with its code. Never a guessed number.
/// </summary>
public sealed record EngineAnswerViewV1(string Outcome, string? Value, IReadOnlyList<string> MissingParameters,
    string? RefusalCode, string? RefusedParameter);

/// <summary>BAL-003 for one parent roll: the actual input, what the categories account for, and the signed difference.</summary>
public sealed record MassDifferenceViewV1(string ActualInputKg, string AccountedKg, string DifferenceKg, bool IsFullyAccounted);

/// <summary>
/// One parent roll through GDC-BAL/1 (master v3 §28.9). <see cref="Difference"/> is BAL-003 from the order's own facts.
/// <see cref="ScrapPercent"/> (BAL-004) and <see cref="ActualUnitKg"/> (BAL-006) are the engine's answer to the inputs
/// the order can supply without a decision — none: which classes are "fire" and on which base is Business's open
/// question, and the order records no piece count — so they answer <c>Unavailable</c>, naming the inputs.
/// </summary>
public sealed record RollMassBalanceViewV1(Guid ParentRollId, MassDifferenceViewV1 Difference,
    EngineAnswerViewV1 ScrapPercent, EngineAnswerViewV1 ActualUnitKg);

/// <summary>The order's mass balance, roll by roll, through the one calculator the close uses; the order's version it was read at.</summary>
public sealed record MassBalanceViewV1(Guid OrderId, long Version, string FormulaVersion, IReadOnlyList<RollMassBalanceViewV1> Rolls);

/// <summary>
/// SAT-D318 (owner decision of 2026-11-13): the public answer to "which operation, and where" on an input issue that
/// Inventory refused because it would take physical stock below zero. It names the refused movement kind and source
/// (Inventory's opaque names), the order and the issue fact, the parent label, its product and the stored location
/// (absent when the label holds no stock anywhere), the kilograms the issue asked for and the usable kilograms it could
/// have taken there, both as lossless invariant text.
/// <para>
/// The usable kilograms are shown with the requested ones (owner answer of 2026-11-13 on Issue #66, SINAN-CEVAP (8)
/// question 5: the message shows the kg on hand and the kg asked for together, so the user sees the gap and can ask for
/// a count). They are Inventory's free physical kilograms less other demands' active reservations, never negative and
/// always less than the requested kilograms. The reserved kilograms are deliberately not a member. Absent from every
/// other refusal, and from older servers.
/// </para>
/// </summary>
public sealed record ManufacturingStockShortfallViewV1(
    string MovementKind,
    string SourceKind,
    Guid SourceId,
    Guid? SourceLineId,
    Guid LabelId,
    Guid ProductId,
    Guid? LocationId,
    string RequestedKg,
    string AvailableKg);

/// <summary>How a command ended, before HTTP: the endpoint maps it and adds nothing of its own.</summary>
public enum ManufacturingApiStatus
{
    Created = 1,
    Ok = 2,
    Invalid = 3,
    Denied = 4,
    NotFound = 5,
    Conflict = 6,
    Unprocessable = 7,
    Unavailable = 8,
}

/// <summary>
/// One command's answer. <see cref="IsReplay"/> is true when this is a stored answer; an idempotency
/// replay (ADR-011 §4) also carries the first attempt's <see cref="OriginalCorrelationId"/>.
/// </summary>
public sealed record ManufacturingApiResult<T>(
    ManufacturingApiStatus Status, T? Resource, bool IsReplay, string? Code, string? Field = null,
    long? ExpectedVersion = null, long? CurrentVersion = null, string? OriginalCorrelationId = null)
    where T : class
{
    /// <summary>
    /// SAT-D318: set only on a fresh physical-stock refusal of an input issue. That refusal is not terminal, so it is
    /// never stored: the member is not serialized and a stored answer stays byte for byte what it was.
    /// </summary>
    [JsonIgnore]
    public ManufacturingStockShortfallViewV1? StockShortfall { get; init; }

    /// <summary>URT-D35: fresh refusal only; never persisted or replayed as an old owner measurement.</summary>
    [JsonIgnore]
    public ManufacturingPlanAllocationShortfallV1? PlanAllocationShortfall { get; init; }
}

/// <summary>Codes the command surface adds; everything else is the domain's, the store's or Settings'.</summary>
public static class ManufacturingApiCodes
{
    /// <summary>The request is malformed: a missing id, list or time, or a value outside its grammar.</summary>
    public const string RequestInvalid = "manufacturing_request_invalid";

    /// <summary>The server's actor or authority for this company is not (or no longer) there.</summary>
    public const string AuthorityDenied = "manufacturing_authority_denied";

    /// <summary>The selected party or company account changed after the user read its candidate version.</summary>
    public const string CommercialContextVersionConflict =
        "manufacturing_commercial_context_version_conflict";

    /// <summary>The exact party/account is inactive or has neither the customer nor tolling role.</summary>
    public const string CommercialContextIneligible =
        "manufacturing_commercial_context_ineligible";

    /// <summary>
    /// ADR-011 §3: the same <c>Idempotency-Key</c> for this command was used with another request or by
    /// another actor. The first attempt's answer is not disclosed.
    /// </summary>
    public const string IdempotencyConflict = "idempotency_conflict";
}

/// <summary>The versioned command names of the ADR-011 log: one key is one attempt per command.</summary>
public static class ManufacturingCommandNames
{
    public const string SavePlan = "manufacturing.plan.save.v1";
    public const string ApprovePlan = "manufacturing.plan.approve.v1";
    public const string RevisePlan = "manufacturing.plan.revise.v1";
    public const string RejectPlan = "manufacturing.plan.reject.v1";
    public const string CancelPlan = "manufacturing.plan.cancel.v1";
    public const string ChangePlanSalesOrderLink = "manufacturing.plan.sales-order-link.v1";
    public const string ChangePlanDueDate = "manufacturing.plan.due-date.v1";
    public const string ChangeOrderDueDate = "manufacturing.order.due-date.v1";
    public const string CreateOrder = "manufacturing.order.create.v1";
    public const string IssueInput = "manufacturing.input.issue.v1";
    public const string ReturnInput = "manufacturing.input.return.v1";

    /// <summary>F-009 D3 (API-25): corrects one output declaration with an append-only reversal.</summary>
    public const string CorrectOutput = "manufacturing.output.correct.v1";
    public const string DeclareOutput = "manufacturing.output.declare.v1";
    public const string DeclareOutputs = "manufacturing.outputs.declare.v1";
    public const string DeclareProcessLoss = "manufacturing.process-loss.declare.v1";
    public const string RecordWorkInProgress = "manufacturing.wip.record.v1";
    public const string CloseOrder = "manufacturing.order.close.v1";

    /// <summary>F-009 D5 (URT-D33/D34): cancels an order with no net effect and releases its plan.</summary>
    public const string CancelOrder = "manufacturing.order.cancel.v1";

    /// <summary>F-009 D5 (URT-D35/D39): the minimal re-approval of a plan released by an order cancel.</summary>
    public const string ReapprovePlan = "manufacturing.plan.reapprove.v1";
    public const string RecordScrapPrice = "manufacturing.scrap-price.record.v1";

    /// <summary>URT-D72: corrects a month's scrap price with a new version and a reason.</summary>
    public const string CorrectScrapPrice = "manufacturing.scrap-price.correct.v1";
}

/// <summary>
/// MFG-API: plan / order / fact commands and the order read, for the server-resolved company.
/// <list type="bullet">
/// <item><b>Company:</b> only the company context; no request carries a company, and a record of
/// another company is the store's "not found".</item>
/// <item><b>Idempotency (ADR-011):</b> every write is one command attempt in the module's own log,
/// unique per (company, command name, uppercase SHA-256 of the trimmed key); the raw key is never
/// stored. The request hash is the canonical payload's (path id included, kilograms normalized).
/// After the fresh authority check: the same key, request and actor answers the stored result with
/// <c>Idempotency-Replayed</c> and the first correlation; another request or actor is 409
/// <see cref="ManufacturingApiCodes.IdempotencyConflict"/> without disclosing anything. A success is
/// recorded in the same save as the business change and its audit event; a terminal not-found or
/// version conflict is recorded on its own (§7). Two attempts racing on one key leave one record;
/// the loser answers from it (§8).</item>
/// <item><b>R3 underneath:</b> the store still recognises the same plan / order / fact id with the
/// same content as the same record, whatever the key. That is the ledger's own identity; the key
/// log is the HTTP attempt's.</item>
/// <item><b>Mass (Ö2):</b> every kilogram is checked against the company's kilogram profile
/// (<see cref="ManufacturingMassVerifier"/>) before anything is written: facts at their own date,
/// plan masses at the server's date. A Settings refusal keeps its own code.</item>
/// <item><b>Authority (#276):</b> the endpoint's policy answers first; the permission is measured
/// fresh with <see cref="IErpAuthorityRevalidationService"/> before any stored answer is read and
/// again after the Settings read, and only a company-wide grant writes. Its role codes go into the
/// audit envelope.</item>
/// </list>
/// It decides no production, tolerance or permission policy.
/// </summary>
public sealed partial class ManufacturingCommandService(
    IManufacturingPlanStore plans,
    IManufacturingOrderStore orders,
    IManufacturingCommandLog commands,
    ManufacturingMassVerifier masses,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IInventoryParentRollValidationV1? parentRolls = null,
    IOrganizationWorkCenterPlanningReferenceV1? workCenters = null,
    IManufacturingInventoryInputIssuePortV1? inventoryInputIssues = null,
    IManufacturingInventoryReturnOutputPortV1? inventoryReturnsAndOutputs = null,
    IManufacturingPlanListStore? planList = null,
    IManufacturingPlanRevisionStore? planRevisions = null,
    ISettingsManufacturingToleranceProviderV1? manufacturingTolerances = null,
    IProductManufacturingTechnicalSnapshotV1? productTechnicalSnapshots = null,
    ICounterpartyManufacturingPartyAccountSourceV1? partyAccounts = null,
    IInventoryContextualParentRollReferencesV1? contextualParentRolls = null,
    ISettingsManufacturingParameterProviderV1? manufacturingParameters = null,
    IManufacturingPlanLifecycleStore? planLifecycle = null,
    IManufacturingPlanAllocationPortV1? planAllocations = null,
    IInventoryLabelDetailsV1? labelDetails = null,
    IManufacturingPlanSalesOrderLinkStore? planSalesOrderLinks = null,
    IManufacturingSalesOrderLineReferencePortV1? salesOrderLines = null,
    IManufacturingSubcontractServiceOrderPortV1? subcontractServiceOrders = null,
    IManufacturingClosedOrderListStore? closedOrders = null,
    IManufacturingPlanDueDateStore? planDueDates = null,
    IManufacturingMonthlyScrapPriceStore? scrapPrices = null,
    IManufacturingOrderDueDateStore? orderDueDates = null,
    IManufacturingScrapCostDistributionPortV1? costDistribution = null,
    IOrganizationWorkCenterPlanningReferenceV2? workCenterCalendars = null,
    IManufacturingProductionCostPortV2? productionCost = null,
    IManufacturingLabelLineageReadPortV1? labelLineage = null,
    IManufacturingWorkCenterQueueStore? workCenterQueues = null,
    IManufacturingInventoryOutputCorrectionPortV1? outputCorrections = null,
    IManufacturingOrderCancellationStore? orderCancellations = null,
    IManufacturingPlanReapprovalStore? planReapprovals = null,
    ISettingsWorkCenterCapacityProviderV1? workCenterCapacities = null,
    IInventoryFreeQuantityReadPortV1? freeQuantity = null,
    IInventoryLabelDispositionReadPortV1? inputDisposition = null,
    ISettingsManufacturingDueDateBufferProviderV1? companyDueDateBuffer = null,
    IManufacturingPlanPriorityStore? planPriorities = null,
    IManufacturingWorkCenterQueueOrderingStore? queueOrdering = null,
    IManufacturingOrderReopeningStoreV1? orderReopenings = null,
    IManufacturingReopeningAccountingPeriodStatusPortV1? accountingPeriods = null,
    IManufacturingOrderReopeningInventoryPortV1? reopeningInventory = null,
    IManufacturingCostGenerationStoreV1? costGenerations = null,
    IManufacturingClosedOrderCostRecognitionPortV1? costRecognition = null,
    IManufacturingScrapCostDistributionSourceV1? costSource = null,
    IManufacturingNonKgInputStoreV1? nonKgInputs = null,
    IManufacturingPaintSelectionSourceV1? paintSelections = null,
    IProductTheoreticalKilogramsPerUnitReadPortV1? productKilogramsPerPiece = null,
    IManufacturingSalesCancellationStoreV1? salesCancellations = null,
    IManufacturingShiftRecordStoreV1? shiftRecords = null)
{
    // These owner-provider codes stay inside the application result. The public endpoint continues to
    // collapse every unavailable answer to service_unavailable; the disposable MFG fixture may map the
    // closed values to one fixed phase marker while diagnosing its own seed.
    private const string CounterpartyProviderUnavailable = "counterparty_provider_unavailable";
    private const string ProductTechnicalSnapshotUnavailable =
        "product_manufacturing_technical_snapshot_unavailable";

    /// <summary>Any integer mantissa of this many digits fits a decimal's 96 bits, so such a text converts exactly.</summary>
    private const int ExactDecimalDigits = 28;

    /// <summary>The list page the caller gets without asking, and the one it cannot pass (the store's own bound).</summary>
    private const int DefaultPageSize = 50;

    private const int MaximumPageSize = 100;

    /// <summary>A cursor longer than any this surface produces is refused before it is decoded.</summary>
    private const int MaximumCursorLength = 512;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<ManufacturingApiResult<PlanViewV1>> SavePlanAsync(SavePlanRequestV1? request, string idempotencyKey,
        string permission, CancellationToken cancellationToken)
    {
        if (request is null || request.PlanId == Guid.Empty || request.WorkCenterId == Guid.Empty
            || request.Inputs is null || request.Inputs.Count == 0
            || request.Inputs.Any(input => input is null || input.ParentRollId == Guid.Empty))
        {
            return Task.FromResult(Invalid<PlanViewV1>("plan"));
        }

        var content = ParsePlanContent(request.Inputs, request.Target, request.SlittingSpec, request.CutToLengthSpec);
        if (content.InvalidField is { } invalidField)
        {
            return Task.FromResult(Invalid<PlanViewV1>(invalidField));
        }

        var lineSpeed = ParseLineSpeed(request.LineSpeedMetresPerMinute);
        if (lineSpeed.Invalid)
        {
            return Task.FromResult(Invalid<PlanViewV1>("lineSpeedMetresPerMinute"));
        }

        var processSpec = ParseProcessSpec(request.ProcessSpec);
        if (processSpec.Invalid)
        {
            return Task.FromResult(Invalid<PlanViewV1>(ProcessSpecField));
        }

        var inputs = content.Inputs!;
        var targetKg = content.TargetKg;
        var canonical = WithCanonicalProcessSpec(CanonicalSavePlan(request.PlanId, request.WorkCenterId, inputs,
            request.Target, targetKg, content.SlittingSpec, content.CutToLengthSpec, lineSpeed.Value), processSpec.Value);

        // U1-b: the draft's answer (returned AND recorded for replay) uses the profile in force today, read once below.
        PlanParameterSnapshotV1? saveParameters = null;
        return RunAsync<PlanViewV1>(permission, idempotencyKey, ManufacturingCommandNames.SavePlan, canonical,
            ManufacturingApiStatus.Created, async (metadata, actorId, companyId) =>
            {
                var process = await ResolveProcessAsync(
                    request.WorkCenterId, permission, companyId, actorId, cancellationToken);
                if (process.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(process.Refusal);
                }

                if (content.SlittingSpec is not null && process.Value != ManufacturingProcess.Slitting)
                {
                    return Invalid<PlanViewV1>("slittingSpec");
                }

                if (content.CutToLengthSpec is not null && process.Value != ManufacturingProcess.CutToLength)
                {
                    return Invalid<PlanViewV1>("cutToLengthSpec");
                }

                if (lineSpeed.Value is not null && !LineSpeedAllowed(process.Value))
                {
                    return Invalid<PlanViewV1>("lineSpeedMetresPerMinute");
                }

                if (!ProcessSpecAllowed(processSpec.Value, process.Value))
                {
                    return Invalid<PlanViewV1>(ProcessSpecField);
                }

                var verified = await VerifyPlanContentAsync(
                    inputs, targetKg, process.Value, permission, companyId, actorId, cancellationToken);
                if (verified.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(verified.Refusal);
                }

                var slittingSpec = await VerifySlittingSpecAsync(
                    content.SlittingSpec, cancellationToken);
                if (slittingSpec.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(slittingSpec.Refusal);
                }

                // U1-b: the parameter profile in force today, for the draft's calculation; Settings' refusals fail closed.
                var parameters = await ReadParameterProfileAsync(process.Value, request.WorkCenterId,
                    approval: false, cancellationToken);
                if (parameters.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(parameters.Refusal);
                }

                saveParameters = parameters.Snapshot;
                if (await VerifyPaintSelectionAsync(processSpec.Value, process.Value, permission, companyId, actorId, cancellationToken) is { } paintRefusal)
                    return Refusal<PlanViewV1>(paintRefusal);

                if (await FenceCapturedAsync<PlanViewV1>(permission, companyId, actorId, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                // Built behind the fence, so the domain's own refusals (a zero planned mass, a repeated
                // roll) map like every other refusal.
                var plan = new ProductionPlan(request.PlanId, companyId, request.WorkCenterId,
                    process.Value, PlannedInputs(verified.Inputs), Target(request.Target, verified.TargetMass),
                    BuildSlittingSpec(content.SlittingSpec, slittingSpec.WindingTarget),
                    BuildCutToLengthSpec(content.CutToLengthSpec), lineSpeed.Value, processSpec.Value);
                var outcome = await plans.SavePlanAsync(plan, metadata, cancellationToken);
                var stored = await plans.FindPlanAsync(plan.Id, cancellationToken);
                return stored is null
                    ? NotFoundResult<PlanViewV1>()
                    : new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Created,
                        PlanView(stored, parameters.Snapshot), outcome == ManufacturingWriteOutcome.Replayed, null);
            }, stored => PlanView((ProductionPlan)stored, saveParameters), cancellationToken);
    }

    /// <summary>
    /// MFG-PLAN-EDIT: the Draft edit of a stored plan (<c>POST /plans/{planId}/revision</c>). The new content is taken
    /// AS A WHOLE with the plan save's grammar and checks — the work center's process from Organization, every mass
    /// against the company's kilogram profile, every roll's exact label version revalidated by Inventory — plus a
    /// reason, at the version the caller read. The plan's own rules decide (<c>ProductionPlan.Revise</c>): only a
    /// Draft, never a plan with a slitting spec, never another process, never a change of nothing; a plan that already
    /// opened an order is refused as not a draft by the store. Fail-closed order: the stored answer for the key, then
    /// the stored plan's own state (not found, stale version, not a draft, spec) BEFORE any other owner is asked, then
    /// the owners, the fresh fence, and one save. ADR-011 as the approval: a success, a not-found and a stale version
    /// are the key's answer from then on; any other refusal is evaluated again on retry. It chooses no policy.
    /// </summary>
    public Task<ManufacturingApiResult<PlanViewV1>> RevisePlanAsync(Guid planId, RevisePlanRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken)
    {
        if (planId == Guid.Empty || request is null)
        {
            return Task.FromResult(Invalid<PlanViewV1>("plan"));
        }

        if (request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<PlanViewV1>("expectedVersion"));
        }

        if (request.WorkCenterId == Guid.Empty || request.Inputs is null || request.Inputs.Count == 0
            || request.Inputs.Any(input => input is null || input.ParentRollId == Guid.Empty))
        {
            return Task.FromResult(Invalid<PlanViewV1>("plan"));
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > ManufacturingStoreCodes.PlanRevisionReasonMaximumLength
            || reason.Any(char.IsControl))
        {
            return Task.FromResult(Invalid<PlanViewV1>("reason"));
        }

        var content = ParsePlanContent(request.Inputs, request.Target, slittingSpec: null, request.CutToLengthSpec);
        if (content.InvalidField is { } invalidField)
        {
            return Task.FromResult(Invalid<PlanViewV1>(invalidField));
        }

        var lineSpeed = ParseLineSpeed(request.LineSpeedMetresPerMinute);
        if (lineSpeed.Invalid)
        {
            return Task.FromResult(Invalid<PlanViewV1>("lineSpeedMetresPerMinute"));
        }

        var processSpec = ParseProcessSpec(request.ProcessSpec);
        if (processSpec.Invalid)
        {
            return Task.FromResult(Invalid<PlanViewV1>(ProcessSpecField));
        }

        var inputs = content.Inputs!;
        var targetKg = content.TargetKg;
        var canonicalInputs = CanonicalPlanInputs(inputs);
        var canonicalTarget = request.Target is null ? null : new { basis = request.Target.Basis, kg = Text(targetKg!.Value) };
        object canonical = content.CutToLengthSpec is null
            ? new
            {
                planId,
                expectedVersion = request.ExpectedVersion,
                workCenterId = request.WorkCenterId,
                inputs = canonicalInputs,
                target = canonicalTarget,
                reason,
            }
            : new
            {
                planId,
                expectedVersion = request.ExpectedVersion,
                workCenterId = request.WorkCenterId,
                inputs = canonicalInputs,
                target = canonicalTarget,
                reason,
                cutToLengthSpec = CanonicalCutToLengthSpec(content.CutToLengthSpec),
            };
        if (lineSpeed.Value is { } speed)
        {
            // U2-a (ADR-011 compatibility): only a supplied line speed joins the request hash.
            var node = JsonSerializer.SerializeToNode(canonical, Json)!.AsObject();
            node["lineSpeedMetresPerMinute"] = Text(speed);
            canonical = node;
        }

        canonical = WithCanonicalProcessSpec(canonical, processSpec.Value);

        // U1-b: the draft's answer (returned AND recorded for replay) uses the profile in force today, read once below.
        PlanParameterSnapshotV1? reviseParameters = null;
        return RunAsync<PlanViewV1>(permission, idempotencyKey, ManufacturingCommandNames.RevisePlan, canonical,
            ManufacturingApiStatus.Ok, async (metadata, actorId, companyId) =>
            {
                if (planRevisions is null)
                {
                    return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
                }

                // The stored plan answers first: an unknown plan, a stale version, an approved plan or a plan with a
                // slitting spec is refused before Organization, Settings or Inventory is asked.
                var current = await plans.FindPlanAsync(planId, cancellationToken);
                if (current is null)
                {
                    return NotFoundResult<PlanViewV1>();
                }

                current.RequireRevisable(request.ExpectedVersion);

                var process = await ResolveProcessAsync(
                    request.WorkCenterId, permission, companyId, actorId, cancellationToken);
                if (process.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(process.Refusal);
                }

                if (content.CutToLengthSpec is not null && process.Value != ManufacturingProcess.CutToLength)
                {
                    return Invalid<PlanViewV1>("cutToLengthSpec");
                }

                if (lineSpeed.Value is not null && !LineSpeedAllowed(process.Value))
                {
                    return Invalid<PlanViewV1>("lineSpeedMetresPerMinute");
                }

                if (!ProcessSpecAllowed(processSpec.Value, process.Value))
                {
                    return Invalid<PlanViewV1>(ProcessSpecField);
                }

                var verified = await VerifyPlanContentAsync(
                    inputs, targetKg, process.Value, permission, companyId, actorId, cancellationToken);
                if (verified.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(verified.Refusal);
                }

                var parameters = await ReadParameterProfileAsync(process.Value, request.WorkCenterId, approval: false,
                    cancellationToken);
                if (parameters.Refusal is not null)
                {
                    return Refusal<PlanViewV1>(parameters.Refusal);
                }

                if (current.RequiresReapproval && !PlanParameterSnapshotV1.SameSettingsAs(current.ParameterSnapshot,
                        parameters.Snapshot))
                    return new(ManufacturingApiStatus.Unprocessable, null, false, ManufacturingRuleCodes.PlanReapprovalSettingsChanged);
                if (current.RequiresReapproval && current.Spec is not null)
                {
                    var candidate = new ProductionPlan(current.Id, companyId, request.WorkCenterId, process.Value,
                        PlannedInputs(verified.Inputs), Target(request.Target, verified.TargetMass), current.Spec,
                        BuildCutToLengthSpec(content.CutToLengthSpec), lineSpeed.Value, processSpec.Value);
                    SlittingApprovalGate.Require(candidate, SlittingPlanParameters.FromCaptured(candidate.Inputs,
                        current.ParameterSnapshot, candidate.Inputs.ToDictionary(input => input.ParentRollId, _ => true)));
                }
                reviseParameters = parameters.Snapshot;
                if (await VerifyPaintSelectionAsync(processSpec.Value, process.Value, permission, companyId, actorId, cancellationToken) is { } paintRefusal)
                    return Refusal<PlanViewV1>(paintRefusal);

                // U5-b / API-36: a linked plan whose new inputs are customer-owned keeps the subcontract service order
                // rule of the link; the order is read again here, not trusted from the link time.
                if (current.SalesOrderLink is { } revisedLink
                    && await RefuseCustomerGoodsOrderAsync([.. PlannedInputs(verified.Inputs)], revisedLink, permission,
                        companyId, actorId, cancellationToken) is { } customerGoodsRefusal)
                {
                    return customerGoodsRefusal;
                }

                if (await FenceCapturedAsync<PlanViewV1>(permission, companyId, actorId, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                Task<ProductionPlan> Write(CancellationToken token) => planRevisions.RevisePlanContentAsync(planId,
                    request.ExpectedVersion, request.WorkCenterId, process.Value, [.. PlannedInputs(verified.Inputs)],
                    Target(request.Target, verified.TargetMass), BuildCutToLengthSpec(content.CutToLengthSpec),
                    lineSpeed.Value, reason, metadata, token, processSpec.Value);
                if (current.RequiresReapproval && planAllocations is null)
                    return new(ManufacturingApiStatus.Unavailable, null, false, ManufacturingPlanAllocationCodesV1.Incomplete);
                var revised = current.RequiresReapproval
                    ? await planAllocations!.WriteReleasedPlanAsync(planId, Write, metadata, cancellationToken)
                    : await Write(cancellationToken);
                return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Ok,
                    PlanView(revised, reviseParameters), false, null);
            }, stored => PlanView((ProductionPlan)stored, reviseParameters), cancellationToken);
    }

    /// <summary>
    /// MFG-PLAN-EDIT: the plan's history under the plan read's grant: revision 0 as created, then every recorded Draft
    /// edit, oldest first. Another company's plan is the same code-less 404 as an unknown id; without the revision
    /// port the answer is a retryable 503, never an empty history. It computes nothing and stores nothing.
    /// </summary>
    public async Task<ManufacturingApiResult<PlanRevisionListViewV1>> ListPlanRevisionsAsync(Guid planId,
        CancellationToken cancellationToken)
    {
        if (!HasContext() || ActorGuid() is not { } actorId)
        {
            return Denied<PlanRevisionListViewV1>();
        }

        if (planId == Guid.Empty)
        {
            return NotFoundResult<PlanRevisionListViewV1>();
        }

        if (planRevisions is null)
        {
            return new ManufacturingApiResult<PlanRevisionListViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }

        var companyId = companyContext.CompanyId;
        try
        {
            var revisions = await planRevisions.ListPlanRevisionsAsync(planId, cancellationToken);
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingPlansRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<PlanRevisionListViewV1>();
            }

            return revisions is null
                ? NotFoundResult<PlanRevisionListViewV1>()
                : new ManufacturingApiResult<PlanRevisionListViewV1>(ManufacturingApiStatus.Ok,
                    new PlanRevisionListViewV1(planId, [.. revisions.Select(PlanRevisionView)]), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingPlansRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<PlanRevisionListViewV1>();
            }

            return new ManufacturingApiResult<PlanRevisionListViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    /// <summary>
    /// The plan content's grammar, shared by the save and the revision in the save's order: the target basis, every
    /// planned kilogram, every roll's canonical label version, the target kilogram. The first invalid field is named.
    /// </summary>
    private sealed record ParsedPlanInput(
        Guid ParentRollId,
        string ExpectedLabelVersion,
        decimal Kg,
        PlanCommercialContextRequestV1? CommercialContext);

    private sealed record VerifiedPlanInput(
        Guid ParentRollId,
        Kilograms Mass,
        long ExpectedLabelVersion,
        PlanTechnicalParameterSnapshotV1 TechnicalSnapshot,
        PlanCommercialContextSnapshotV1? CommercialContext);

    private sealed record ParsedSlitLine(decimal BandWidthMm, int Count);

    private sealed record ParsedSlittingSpec(IReadOnlyList<ParsedSlitLine> Lines, decimal? WindingTargetKg,
        decimal? NetUsableWidthMm = null);

    private sealed record ParsedCutToLengthLine(Guid LineId, int Sequence, decimal LengthMm, int Count);

    private sealed record ParsedCutToLengthSpec(IReadOnlyList<ParsedCutToLengthLine> Lines);

    /// <summary>
    /// ADR-011 compatibility: the published plan command predates commercial context. A null context therefore keeps
    /// the exact old per-input JSON object; only a supplied context adds the new member to the immutable request hash.
    /// </summary>
    private static IEnumerable<object> CanonicalPlanInputs(IEnumerable<ParsedPlanInput> inputs) =>
        inputs.Select(input => input.CommercialContext is null
            ? (object)new
            {
                rollId = input.ParentRollId,
                expectedLabelVersion = input.ExpectedLabelVersion,
                kg = Text(input.Kg),
            }
            : new
            {
                rollId = input.ParentRollId,
                expectedLabelVersion = input.ExpectedLabelVersion,
                kg = Text(input.Kg),
                commercialContext = input.CommercialContext,
            });

    /// <summary>
    /// ADR-011 compatibility: a missing or explicit-null Slitting spec keeps the exact legacy request shape and hash.
    /// A supplied spec adds only its ordered canonical lines and optional canonical winding target.
    /// </summary>
    private static object CanonicalSavePlan(Guid planId, Guid workCenterId, IEnumerable<ParsedPlanInput> inputs,
        TargetRequestV1? target, decimal? targetKg, ParsedSlittingSpec? slittingSpec,
        ParsedCutToLengthSpec? cutToLengthSpec, decimal? lineSpeed)
    {
        // U2-a (ADR-011 compatibility): the net usable width and the plan-entered line speed join the request hash only
        // when supplied, so every request shape published before keeps its exact hash.
        var canonical = CanonicalSavePlanContent(planId, workCenterId, inputs, target, targetKg, slittingSpec,
            cutToLengthSpec);
        if (slittingSpec?.NetUsableWidthMm is null && lineSpeed is null)
        {
            return canonical;
        }

        var node = JsonSerializer.SerializeToNode(canonical, Json)!.AsObject();
        if (slittingSpec?.NetUsableWidthMm is { } netWidth)
        {
            node["slittingSpec"]!.AsObject()["netUsableWidthMm"] = Text(netWidth);
        }

        if (lineSpeed is { } speed)
        {
            node["lineSpeedMetresPerMinute"] = Text(speed);
        }

        return node;
    }

    private static object CanonicalSavePlanContent(Guid planId, Guid workCenterId, IEnumerable<ParsedPlanInput> inputs,
        TargetRequestV1? target, decimal? targetKg, ParsedSlittingSpec? slittingSpec,
        ParsedCutToLengthSpec? cutToLengthSpec)
    {
        var canonicalInputs = CanonicalPlanInputs(inputs);
        var canonicalTarget = target is null ? null : new { basis = target.Basis, kg = Text(targetKg!.Value) };
        if (slittingSpec is not null)
        {
            return new
            {
                planId,
                workCenterId,
                inputs = canonicalInputs,
                target = canonicalTarget,
                slittingSpec = new
                {
                    lines = slittingSpec.Lines.Select(line => new
                    {
                        bandWidthMm = Text(line.BandWidthMm),
                        count = line.Count,
                    }),
                    windingTargetKg = slittingSpec.WindingTargetKg is { } winding ? Text(winding) : null,
                },
            };
        }

        return cutToLengthSpec is null
            ? new { planId, workCenterId, inputs = canonicalInputs, target = canonicalTarget }
            : new
            {
                planId,
                workCenterId,
                inputs = canonicalInputs,
                target = canonicalTarget,
                cutToLengthSpec = CanonicalCutToLengthSpec(cutToLengthSpec),
            };
    }

    private static object CanonicalCutToLengthSpec(ParsedCutToLengthSpec spec) => new
    {
        lines = spec.Lines.Select(line => new
        {
            lineId = line.LineId,
            sequence = line.Sequence,
            lengthMm = Text(line.LengthMm),
            count = line.Count,
        }),
    };

    private static (List<ParsedPlanInput>? Inputs, decimal? TargetKg, ParsedSlittingSpec? SlittingSpec,
        ParsedCutToLengthSpec? CutToLengthSpec,
        string? InvalidField) ParsePlanContent(IReadOnlyList<PlannedInputRequestV1> requested, TargetRequestV1? target,
        SlittingSpecRequestV1? slittingSpec, CutToLengthSpecRequestV1? cutToLengthSpec)
    {
        if (slittingSpec is not null && cutToLengthSpec is not null)
        {
            return (null, null, null, null, "plan");
        }

        if (target is not null && ParseBasis(target.Basis) is null)
        {
            return (null, null, null, null, "target.basis");
        }

        var inputs = new List<ParsedPlanInput>();
        for (var index = 0; index < requested.Count; index++)
        {
            var input = requested[index];
            if (ParseKg(input.PlannedKg) is not { } kg)
            {
                return (null, null, null, null, "inputs.plannedKg");
            }

            if (!IsPositiveCanonicalInt64(input.ExpectedLabelVersion))
            {
                return (null, null, null, null, $"inputs[{index}].expectedLabelVersion");
            }

            if (input.CommercialContext is { } commercial)
            {
                if (commercial.PartyId == Guid.Empty)
                {
                    return (null, null, null, null, $"inputs[{index}].commercialContext.partyId");
                }

                if (commercial.CompanyPartyAccountId == Guid.Empty)
                {
                    return (null, null, null, null, $"inputs[{index}].commercialContext.companyPartyAccountId");
                }

                if (string.IsNullOrEmpty(commercial.PartyVersion))
                {
                    return (null, null, null, null, $"inputs[{index}].commercialContext.partyVersion");
                }

                if (string.IsNullOrEmpty(commercial.AccountVersion))
                {
                    return (null, null, null, null, $"inputs[{index}].commercialContext.accountVersion");
                }
            }

            inputs.Add(new ParsedPlanInput(input.ParentRollId, input.ExpectedLabelVersion!, kg,
                input.CommercialContext));
        }

        decimal? targetKg = null;
        if (target is not null)
        {
            if (ParseKg(target.Kg) is not { } kg)
            {
                return (null, null, null, null, "target.kg");
            }

            targetKg = kg;
        }

        ParsedSlittingSpec? parsedSpec = null;
        if (slittingSpec is not null)
        {
            if (slittingSpec.Lines is null)
            {
                return (null, null, null, null, "slittingSpec.lines");
            }

            var lines = new List<ParsedSlitLine>();
            for (var index = 0; index < slittingSpec.Lines.Count; index++)
            {
                var line = slittingSpec.Lines[index];
                if (line is null || ParsePositiveMillimetres(line.BandWidthMm) is not { } width)
                {
                    return (null, null, null, null, $"slittingSpec.lines[{index}].bandWidthMm");
                }

                if (line.Count <= 0)
                {
                    return (null, null, null, null, $"slittingSpec.lines[{index}].count");
                }

                lines.Add(new ParsedSlitLine(width, line.Count));
            }

            decimal? windingTargetKg = null;
            if (slittingSpec.WindingTargetKg is not null)
            {
                if (ParseKg(slittingSpec.WindingTargetKg) is not { } winding || winding <= 0m)
                {
                    return (null, null, null, null, "slittingSpec.windingTargetKg");
                }

                windingTargetKg = winding;
            }

            decimal? netUsableWidthMm = null;
            if (slittingSpec.NetUsableWidthMm is not null)
            {
                // U2-a: an Ö2 nominal millimetre like the band widths; its bound against the coil is the plan's rule.
                if (ParsePositiveMillimetres(slittingSpec.NetUsableWidthMm) is not { } netWidth)
                {
                    return (null, null, null, null, "slittingSpec.netUsableWidthMm");
                }

                netUsableWidthMm = netWidth;
            }

            parsedSpec = new ParsedSlittingSpec(lines, windingTargetKg, netUsableWidthMm);
        }

        ParsedCutToLengthSpec? parsedCutSpec = null;
        if (cutToLengthSpec is not null)
        {
            if (cutToLengthSpec.Lines is null || cutToLengthSpec.Lines.Count == 0)
            {
                return (null, null, null, null, "cutToLengthSpec.lines");
            }

            var lines = new List<ParsedCutToLengthLine>();
            var ids = new HashSet<Guid>();
            for (var index = 0; index < cutToLengthSpec.Lines.Count; index++)
            {
                var line = cutToLengthSpec.Lines[index];
                if (line is null || line.LineId == Guid.Empty)
                {
                    return (null, null, null, null, $"cutToLengthSpec.lines[{index}].lineId");
                }

                if (!ids.Add(line.LineId))
                {
                    return (null, null, null, null, $"cutToLengthSpec.lines[{index}].lineId");
                }

                if (ParsePositiveMillimetres(line.LengthMm) is not { } length)
                {
                    return (null, null, null, null, $"cutToLengthSpec.lines[{index}].lengthMm");
                }

                if (line.Count <= 0)
                {
                    return (null, null, null, null, $"cutToLengthSpec.lines[{index}].count");
                }

                lines.Add(new ParsedCutToLengthLine(line.LineId, line.Sequence, length, line.Count));
            }

            parsedCutSpec = new ParsedCutToLengthSpec(lines);
        }

        return (inputs, targetKg, parsedSpec, parsedCutSpec, null);
    }

    private async Task<(Kilograms? WindingTarget, ManufacturingApiResult<object>? Refusal)> VerifySlittingSpecAsync(
        ParsedSlittingSpec? spec, CancellationToken cancellationToken)
    {
        if (spec?.WindingTargetKg is not { } winding)
        {
            return (null, null);
        }

        var verified = await VerifyAsync(winding, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
            "slittingSpec.windingTargetKg", cancellationToken);
        return verified.Refusal is null
            ? (verified.Value, null)
            : (null, verified.Refusal);
    }

    private static SlittingSpec? BuildSlittingSpec(ParsedSlittingSpec? spec, Kilograms? windingTarget) => spec is null
        ? null
        : new SlittingSpec(spec.Lines.Select(line => new SlitLine(line.BandWidthMm, line.Count)), windingTarget,
            spec.NetUsableWidthMm);

    /// <summary>
    /// U2-a (URT-D9): the plan-entered line speed as lossless positive decimal text with at most the Settings value scale
    /// (<see cref="ProductionPlan.LineSpeedScale"/>); null when not supplied. <c>Invalid</c> is true for any other text.
    /// </summary>
    private static (decimal? Value, bool Invalid) ParseLineSpeed(string? text)
    {
        if (text is null)
        {
            return (null, false);
        }

        return ParseKg(text) is { } value && value > 0m && value.Scale <= ProductionPlan.LineSpeedScale
            ? (value, false)
            : (null, true);
    }

    /// <summary>U2-a: a plan-entered line speed belongs only to a Slitting or Tube / Profile plan.</summary>
    private static bool LineSpeedAllowed(ManufacturingProcess process) =>
        process is ManufacturingProcess.Slitting or ManufacturingProcess.TubeProfile;

    private static CutToLengthSpec? BuildCutToLengthSpec(ParsedCutToLengthSpec? spec) => spec is null
        ? null
        : new CutToLengthSpec(spec.Lines.Select(line =>
            new CutToLengthLine(line.LineId, line.Sequence, line.LengthMm, line.Count)));

    /// <summary>
    /// The owners' checks of a plan content, shared by the save and the revision in the save's order: each roll's mass
    /// against the company's kilogram profile (at the server's date) and its exact label version against Inventory,
    /// then the target mass. The first refusal is the answer; nothing is written.
    /// </summary>
    private async Task<(List<VerifiedPlanInput> Inputs, Kilograms? TargetMass,
        ManufacturingApiResult<object>? Refusal)> VerifyPlanContentAsync(
        List<ParsedPlanInput> inputs, decimal? targetKg, ManufacturingProcess process,
        string permission, Guid companyId, Guid actorId, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var planned = new List<VerifiedPlanInput>();
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var mass = await VerifyAsync(input.Kg, today, "inputs.plannedKg", cancellationToken);
            if (mass.Refusal is not null)
            {
                return (planned, null, mass.Refusal);
            }

            var commercial = await ReadCommercialContextAsync(
                input.CommercialContext, index, permission, companyId, actorId, cancellationToken);
            if (commercial.Refusal is not null)
            {
                return (planned, null, commercial.Refusal);
            }

            var reference = await ValidateParentRollAsync(input.ParentRollId, input.ExpectedLabelVersion,
                $"inputs[{index}].expectedLabelVersion", commercial.Snapshot,
                permission, companyId, actorId, cancellationToken);
            if (reference.Refusal is not null)
            {
                return (planned, null, reference.Refusal);
            }

            // AT-044 (URT-D37/URT-D111): a slitting draft/revision may use at most the label's current TOTAL physical
            // mass, across every position. This exact-version owner reference already includes blocked stock; do not
            // subtract reservations or apply the approval's separate Free/single-position allocation rule here.
            if (process == ManufacturingProcess.Slitting)
            {
                var physicalText = reference.Reference!.PhysicalKg;
                if (!decimal.TryParse(physicalText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                        out var physicalKg) || physicalKg < 0m
                    || physicalKg.ToString("0.###", CultureInfo.InvariantCulture) != physicalText)
                    return (planned, null, new(ManufacturingApiStatus.Unavailable, null, false, InventoryParentRollCodesV1.Unavailable));
                if (mass.Value.Value > physicalKg)
                    return (planned, null, new(ManufacturingApiStatus.Unprocessable, null, false,
                        ManufacturingRuleCodes.PlanLabelNotUsable, $"inputs[{index}].plannedKg"));
            }

            var technical = await ReadTechnicalSnapshotAsync(reference.Reference!, today,
                $"inputs[{index}].parentRollId", permission, companyId, actorId, cancellationToken);
            if (technical.Refusal is not null)
            {
                return (planned, null, technical.Refusal);
            }

            planned.Add(new VerifiedPlanInput(input.ParentRollId, mass.Value, long.Parse(input.ExpectedLabelVersion,
                NumberStyles.None, CultureInfo.InvariantCulture), technical.Snapshot!, commercial.Snapshot));
        }

        Kilograms? targetMass = null;
        if (targetKg is { } kg)
        {
            var mass = await VerifyAsync(kg, today, "target.kg", cancellationToken);
            if (mass.Refusal is not null)
            {
                return (planned, null, mass.Refusal);
            }

            targetMass = mass.Value;
        }

        return (planned, targetMass, null);
    }

    private static IEnumerable<PlannedInput> PlannedInputs(
        IEnumerable<VerifiedPlanInput> verified) =>
        verified.Select(input => new PlannedInput(input.ParentRollId, input.Mass, input.ExpectedLabelVersion,
            input.TechnicalSnapshot, input.CommercialContext));

    private static ProductionTarget? Target(TargetRequestV1? requested, Kilograms? mass) =>
        requested is not null && mass is { } value ? new ProductionTarget(ParseBasis(requested.Basis)!.Value, value) : null;

    public Task<ManufacturingApiResult<PlanViewV1>> ApprovePlanAsync(Guid planId, ApprovePlanRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken)
    {
        if (planId == Guid.Empty || request is null || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<PlanViewV1>("expectedVersion"));
        }

        return RunAsync<PlanViewV1>(permission, idempotencyKey, ManufacturingCommandNames.ApprovePlan,
            new { planId, expectedVersion = request.ExpectedVersion }, ManufacturingApiStatus.Ok,
            async (metadata, actor, companyId) =>
            {
                // U1-b (DEC-PRDCT-008, URT-D9): the Settings parameter profile of the plan's line is captured with the
                // approval. The stored state answers first: a missing, stale or non-draft plan never queries Settings.
                PlanParameterSnapshotV1? snapshot = null;
                IReadOnlyDictionary<Guid, bool>? labelUsable = null;
                IReadOnlyDictionary<Guid, long> labelVersions = new Dictionary<Guid, long>();
                // URT-D70: the approval compares the plan's termin with the server's Istanbul business day; a host that
                // cannot resolve the zone answers 503 and nothing is guessed (the domain reads the same day at the save).
                if (BusinessToday() is not { } businessToday)
                {
                    return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
                }

                var current = await plans.FindPlanAsync(planId, cancellationToken);
                if (current is { Status: PlanStatus.Draft } && current.Version == request.ExpectedVersion)
                {
                    // U2-d (URT-D2): the preparer of the current version is refused before Settings or Inventory is read;
                    // the store's domain decision refuses it again at the save.
                    if (current.IsPreparedBy(actor))
                    {
                        return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unprocessable, null, false,
                            ManufacturingRuleCodes.PlanSelfApproval);
                    }

                    // URT-D70: a termin before today is refused before Settings or Inventory is read (nothing is
                    // allocated for a plan that cannot be approved); the store's domain decision refuses it again.
                    if (current.RequestedDueDate is { } dueDate && dueDate < businessToday)
                    {
                        return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unprocessable, null, false,
                            ManufacturingRuleCodes.DueDateInPast);
                    }

                    // U5-b / API-36: a linked plan with customer-owned inputs is approved only while its order is still
                    // that customer's open, approved subcontract service order carrying the line (read now, not at link).
                    if (current.SalesOrderLink is { } approvalLink
                        && await RefuseCustomerGoodsOrderAsync(current.Inputs, approvalLink, permission, companyId, actor,
                            cancellationToken) is { } customerGoodsRefusal)
                    {
                        return customerGoodsRefusal;
                    }

                    var parameters = await ReadParameterProfileAsync(current.Process, current.WorkCenterId,
                        approval: true, cancellationToken);
                    if (parameters.Refusal is not null)
                    {
                        return Refusal<PlanViewV1>(parameters.Refusal);
                    }

                    if (await FenceCapturedAsync<PlanViewV1>(permission, companyId, actor, cancellationToken) is { } fenced)
                    {
                        return fenced;
                    }

                    snapshot = parameters.Snapshot;
                    // TAKIP-U3a (#1004): without the allocation port nothing can allocate the plan's inputs, so the
                    // approval refuses (503) before Inventory is read instead of approving unallocated (no fail-open).
                    if (planAllocations is null)
                    {
                        return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                            ManufacturingPlanAllocationCodesV1.Incomplete);
                    }

                    // U3-a (URT-D21, URT-D3): the plan's inputs are allocated with the approval, at the label version
                    // Inventory holds NOW (another plan's or a sale's allocation of the same label moves it).
                    var versions = await ReadCurrentLabelVersionsAsync(current, permission, companyId, actor,
                        cancellationToken);
                    if (versions.Refusal is not null)
                    {
                        return Refusal<PlanViewV1>(versions.Refusal);
                    }

                    labelVersions = versions.Versions!;

                    // U2-a: a plan with a slitting spec reads each parent roll's CURRENT label state from Inventory
                    // (the existing parent-roll read ports) for the gate's labelState; a blocked or unusable roll refuses.
                    if (current.Spec is not null)
                    {
                        var labels = await ReadLabelUsabilityAsync(current, permission, companyId, actor,
                            cancellationToken, labelVersions);
                        if (labels.Refusal is not null)
                        {
                            return Refusal<PlanViewV1>(labels.Refusal);
                        }

                        labelUsable = labels.Usable;
                    }

                }

                // TAKIP-U3a P3-1: without the port the store runs only when the stored state already refuses the
                // approval for good: a newer version than requested, or the requested version in a non-draft status
                // (every transition bumps the version). A missing plan or an older stored version could still become
                // the requested draft before the store's write, so it answers 503 like the draft itself (no
                // unallocated approval through a race, and no recorded not-found for a plan saved later).
                if (planAllocations is null && !(current is not null && (current.Version > request.ExpectedVersion
                    || (current.Version == request.ExpectedVersion && current.Status != PlanStatus.Draft))))
                {
                    return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        ManufacturingPlanAllocationCodesV1.Incomplete);
                }

                if (current is { Status: PlanStatus.Draft } && current.Version == request.ExpectedVersion
                    && await VerifyPaintSelectionAsync(current.ProcessSpec, current.Process, permission, companyId, actor, cancellationToken, approval: true) is { } paintRefusal)
                    return Refusal<PlanViewV1>(paintRefusal);

                var approvedAt = timeProvider.GetUtcNow();
                Task<ProductionPlan> Approve(CancellationToken token) => plans.ApprovePlanAsync(planId,
                    request.ExpectedVersion, actor, approvedAt, snapshot, labelUsable, metadata, token);
                // Without the port only a plan the stored state already refuses for good reaches the store here.
                var approved = planAllocations is null
                    ? await Approve(cancellationToken)
                    : await planAllocations.ApproveAndAllocateAsync(planId, labelVersions, Approve, metadata,
                        token => RequirePlanAllocationDecisionAuthorityAsync(permission, companyId, actor, token), cancellationToken);
                return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Ok, PlanView(approved), false, null);
            }, stored => PlanView((ProductionPlan)stored), cancellationToken);
    }

    public Task<ManufacturingApiResult<OrderViewV1>> CreateOrderAsync(CreateOrderRequestV1? request, string idempotencyKey,
        string permission, CancellationToken cancellationToken)
    {
        if (request is null || request.OrderId == Guid.Empty || request.PlanId == Guid.Empty)
        {
            return Task.FromResult(Invalid<OrderViewV1>("order"));
        }

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.CreateOrder,
            new { orderId = request.OrderId, planId = request.PlanId }, ManufacturingApiStatus.Created,
            async (metadata, _, _) =>
            {
                // URT-D70: the order opens only while the plan's termin is not before the server's Istanbul business day,
                // which the store reads; a host that cannot resolve the zone answers 503 and nothing is guessed.
                if (BusinessToday() is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
                }

                var outcome = await orders.CreateOrderAsync(request.OrderId, request.PlanId, metadata, cancellationToken);
                return await OrderResultAsync(request.OrderId, ManufacturingApiStatus.Created,
                    outcome == ManufacturingWriteOutcome.Replayed, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    public Task<ManufacturingApiResult<OrderViewV1>> IssueInventoryInputAsync(
        Guid orderId,
        IssueInventoryInputRequestV1? request,
        string idempotencyKey,
        string permission,
        CancellationToken cancellationToken)
    {
        if (request?.PieceCount is < 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("pieceCount"));
        }

        if (orderId == Guid.Empty || request is null || request.IssueId == Guid.Empty
            || request.ParentRollId == Guid.Empty || request.MovementId == Guid.Empty
            || request.MovementId == request.IssueId || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("fact"));
        }

        if (ParseKg(request.Kg) is not { } kg)
        {
            return Task.FromResult(Invalid<OrderViewV1>("kg"));
        }

        if (request.OccurredAtUtc is not { } occurredAt || occurredAt.Offset != TimeSpan.Zero)
        {
            return Task.FromResult(Invalid<OrderViewV1>("occurredAtUtc"));
        }

        object canonical = new
        {
            orderId,
            issueId = request.IssueId,
            expectedVersion = request.ExpectedVersion,
            parentLabelId = request.ParentRollId,
            movementId = request.MovementId,
            kg = Text(kg),
            occurredAtUtc = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        };

        // Preserve the exact kg-only command identity. Inventory owns counted-label validation and balances.
        if (request.PieceCount is { } pieceCount)
        {
            var node = JsonSerializer.SerializeToNode(canonical, Json)!.AsObject();
            node["pieceCount"] = pieceCount;
            canonical = node;
        }

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.IssueInput,
            canonical, ManufacturingApiStatus.Ok, async (metadata, _, _) =>
            {
                if (inventoryInputIssues is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        InventoryManufacturingRealizationCodesV1.Unavailable);
                }

                var mass = await VerifyAsync(kg, DateOnly.FromDateTime(occurredAt.UtcDateTime), "kg", cancellationToken);
                if (mass.Refusal is not null)
                {
                    return Refusal<OrderViewV1>(mass.Refusal);
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                var outcome = await inventoryInputIssues.IssueAsync(
                    new ManufacturingInventoryInputIssuePortCommandV1(
                        orderId, request.ExpectedVersion, request.IssueId, request.ParentRollId,
                        request.MovementId, mass.Value, occurredAt, request.PieceCount),
                    metadata, cancellationToken);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, outcome.IsReplay, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    public Task<ManufacturingApiResult<OrderViewV1>> ReturnInventoryInputAsync(
        Guid orderId,
        ReturnInventoryInputRequestV1? request,
        string idempotencyKey,
        string permission,
        CancellationToken cancellationToken)
    {
        if (request?.PieceCount is < 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("pieceCount"));
        }

        if (request?.SourceIssueMovementId == Guid.Empty)
            return Task.FromResult(Invalid<OrderViewV1>("sourceIssueMovementId"));
        if (orderId == Guid.Empty || request is null || request.ReturnId == Guid.Empty
            || request.ParentRollId == Guid.Empty || request.MovementId == Guid.Empty
            || request.MovementId == request.ReturnId || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("fact"));
        }

        if (!IsPositiveCanonicalInt64(request.ExpectedParentLabelVersion))
        {
            return Task.FromResult(Invalid<OrderViewV1>("expectedParentLabelVersion"));
        }

        if (ParseKg(request.Kg) is not { } kg)
        {
            return Task.FromResult(Invalid<OrderViewV1>("kg"));
        }

        if (request.OccurredAtUtc is not { } occurredAt || occurredAt.Offset != TimeSpan.Zero)
        {
            return Task.FromResult(Invalid<OrderViewV1>("occurredAtUtc"));
        }

        var expectedParentLabelVersion = long.Parse(
            request.ExpectedParentLabelVersion!, CultureInfo.InvariantCulture);
        object canonical = new
        {
            orderId,
            returnId = request.ReturnId,
            expectedVersion = request.ExpectedVersion,
            parentLabelId = request.ParentRollId,
            expectedParentLabelVersion,
            movementId = request.MovementId,
            kg = Text(kg),
            occurredAtUtc = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        };
        // SAT-D317 (2), ADR-011: legacy requests keep their exact canonical hash; an explicit trace is immutable input.
        if (request.SourceIssueMovementId is { } sourceIssueMovementId)
        {
            var node = JsonSerializer.SerializeToNode(canonical, Json)!.AsObject();
            node["sourceIssueMovementId"] = sourceIssueMovementId;
            canonical = node;
        }
        if (request.PieceCount is { } pieceCount)
        {
            var node = JsonSerializer.SerializeToNode(canonical, Json)!.AsObject();
            node["pieceCount"] = pieceCount;
            canonical = node;
        }

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.ReturnInput,
            canonical, ManufacturingApiStatus.Ok, async (metadata, _, _) =>
            {
                if (inventoryReturnsAndOutputs is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        InventoryManufacturingRealizationCodesV1.Unavailable);
                }

                var mass = await VerifyAsync(kg, DateOnly.FromDateTime(occurredAt.UtcDateTime), "kg", cancellationToken);
                if (mass.Refusal is not null)
                {
                    return Refusal<OrderViewV1>(mass.Refusal);
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                var outcome = await inventoryReturnsAndOutputs.ReturnAsync(
                    new ManufacturingInventoryInputReturnPortCommandV1(
                        orderId, request.ExpectedVersion, request.ReturnId, request.ParentRollId,
                        expectedParentLabelVersion, request.MovementId, mass.Value, occurredAt, request.SourceIssueMovementId,
                        request.PieceCount),
                    metadata, cancellationToken);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, outcome.IsReplay, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    /// <summary>
    /// F-009 D3 (API-25, URT-S2): corrects output declaration <paramref name="factId"/> of order
    /// <paramref name="orderId"/>. The request grammar and the Settings mass check run here; the order's expected version,
    /// the domain rules and Inventory's label fence are decided in one transaction by
    /// <see cref="IManufacturingInventoryOutputCorrectionPortV1"/>. No correction is written without that port.
    /// </summary>
    public Task<ManufacturingApiResult<OrderViewV1>> CorrectOutputAsync(
        Guid orderId,
        Guid factId,
        CorrectOutputRequestV1? request,
        string idempotencyKey,
        string permission,
        CancellationToken cancellationToken)
    {
        if (orderId == Guid.Empty || factId == Guid.Empty || request is null || request.ReversalId == Guid.Empty
            || request.LabelId == Guid.Empty || request.MovementId == Guid.Empty
            || request.MovementId == request.ReversalId || request.ReversalId == factId
            || request.MovementId == factId || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("fact"));
        }

        if (!IsPositiveCanonicalInt64(request.ExpectedLabelVersion))
        {
            return Task.FromResult(Invalid<OrderViewV1>("expectedLabelVersion"));
        }

        if (ParseKg(request.Kg) is not { } kg)
        {
            return Task.FromResult(Invalid<OrderViewV1>("kg"));
        }

        if (request.Reason?.Trim() is not { Length: > 0 } reason)
        {
            return Task.FromResult(Invalid<OrderViewV1>("reason"));
        }

        // AK-7 (URT-D112): a correction takes back zero or more whole pieces.
        if (request.PieceCount is < 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("pieceCount"));
        }

        if (request.OccurredAtUtc is not { } occurredAt || occurredAt.Offset != TimeSpan.Zero)
        {
            return Task.FromResult(Invalid<OrderViewV1>("occurredAtUtc"));
        }

        var expectedLabelVersion = long.Parse(request.ExpectedLabelVersion!, CultureInfo.InvariantCulture);
        var canonical = new
        {
            orderId,
            outputId = factId,
            reversalId = request.ReversalId,
            expectedVersion = request.ExpectedVersion,
            labelId = request.LabelId,
            expectedLabelVersion,
            movementId = request.MovementId,
            kg = Text(kg),
            reason,
            occurredAtUtc = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        };
        // AK-7: the piece count joins the request hash only when it was sent (an uncounted correction keeps its old hash).
        object canonicalRequest = request.PieceCount is { } sentPieceCount
            ? new { correction = canonical, pieceCount = sentPieceCount }
            : canonical;

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.CorrectOutput,
            canonicalRequest, ManufacturingApiStatus.Ok, async (metadata, _, _) =>
            {
                if (outputCorrections is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        InventoryManufacturingRealizationCodesV1.Unavailable);
                }

                var mass = await VerifyAsync(kg, DateOnly.FromDateTime(occurredAt.UtcDateTime), "kg", cancellationToken);
                if (mass.Refusal is not null)
                {
                    return Refusal<OrderViewV1>(mass.Refusal);
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                var outcome = await outputCorrections.CorrectOutputAsync(
                    new ManufacturingInventoryOutputCorrectionPortCommandV1(
                        orderId, request.ExpectedVersion, factId, request.ReversalId, request.LabelId,
                        expectedLabelVersion, request.MovementId, mass.Value, reason, occurredAt,
                        request.PieceCount is { } takenPieces ? new PieceCount(takenPieces) : null),
                    metadata, cancellationToken);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, outcome.IsReplay, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    /// <summary>
    /// Records the fact without any Inventory movement. No HTTP route calls this path: the host routes facts through
    /// the Inventory-staged commands above, so a fact and its stock movement commit together. It stays for the
    /// domain/persistence tests only (FZL-01); production code cannot reach it.
    /// </summary>
    internal Task<ManufacturingApiResult<OrderViewV1>> IssueInputAsync(Guid orderId, RecordFactRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken) =>
        RecordAsync(orderId, request, outputClass: null, idempotencyKey, permission, ManufacturingCommandNames.IssueInput,
            (fact, mass, at, metadata) => orders.IssueInputAsync(orderId, fact.ExpectedVersion, fact.FactId,
                fact.ParentRollId, mass, at, metadata, cancellationToken), cancellationToken);

    /// <summary>
    /// Records the fact without any Inventory movement. No HTTP route calls this path: the host routes facts through
    /// the Inventory-staged commands above, so a fact and its stock movement commit together. It stays for the
    /// domain/persistence tests only (FZL-01); production code cannot reach it.
    /// </summary>
    internal Task<ManufacturingApiResult<OrderViewV1>> ReturnUnusedInputAsync(Guid orderId, RecordFactRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken) =>
        RecordAsync(orderId, request, outputClass: null, idempotencyKey, permission, ManufacturingCommandNames.ReturnInput,
            (fact, mass, at, metadata) => orders.ReturnUnusedInputAsync(orderId, fact.ExpectedVersion, fact.FactId,
                fact.ParentRollId, mass, at, metadata, cancellationToken), cancellationToken);

    public Task<ManufacturingApiResult<OrderViewV1>> RecordWorkInProgressAsync(Guid orderId, RecordFactRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken) =>
        RecordAsync(orderId, request, outputClass: null, idempotencyKey, permission,
            ManufacturingCommandNames.RecordWorkInProgress,
            (fact, mass, at, metadata) => orders.RecordWorkInProgressAsync(orderId, fact.ExpectedVersion, fact.FactId,
                fact.ParentRollId, mass, at, metadata, cancellationToken), cancellationToken);

    public Task<ManufacturingApiResult<OrderViewV1>> DeclareInventoryOutputAsync(
        Guid orderId,
        DeclareInventoryOutputRequestV1? request,
        string idempotencyKey,
        string permission,
        CancellationToken cancellationToken)
    {
        var output = ReadOutput(orderId, request);
        if (output.InvalidField is { } invalid)
        {
            return Task.FromResult(Invalid<OrderViewV1>(invalid));
        }

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.DeclareOutput,
            output.CanonicalRequest!, ManufacturingApiStatus.Ok, async (metadata, _, _) =>
            {
                if (inventoryReturnsAndOutputs is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        InventoryManufacturingRealizationCodesV1.Unavailable);
                }

                var (refusal, command) = await output.VerifyAsync!(cancellationToken);
                if (refusal is not null)
                {
                    return refusal;
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                var outcome = await inventoryReturnsAndOutputs.DeclareOutputAsync(command!, metadata, cancellationToken);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, outcome.IsReplay, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    /// <summary>One read output: the field that is wrong, or its canonical request and the owners' check that yields the port command.</summary>
    private sealed record OutputRead(string? InvalidField, object? CanonicalRequest = null,
        Func<CancellationToken, Task<(ManufacturingApiResult<OrderViewV1>? Refusal, ManufacturingInventoryOutputPortCommandV1? Command)>>?
            VerifyAsync = null);

    private OutputRead ReadOutput(Guid orderId, DeclareInventoryOutputRequestV1? request)
    {
        if (orderId == Guid.Empty || request is null || request.OutputId == Guid.Empty
            || request.ParentRollId == Guid.Empty || request.ProductId == Guid.Empty
            || request.LotId == Guid.Empty || request.LabelId == Guid.Empty
            || request.OwnerId == Guid.Empty || request.CustodianId == Guid.Empty
            || request.LocationId == Guid.Empty || request.MovementId == Guid.Empty
            || request.MovementId == request.OutputId || request.ExpectedVersion <= 0)
        {
            return new("output");
        }

        if (!IsPositiveCanonicalInt64(request.ExpectedParentLabelVersion))
        {
            return new("expectedParentLabelVersion");
        }

        if (!IsPositiveCanonicalInt64(request.ExpectedProductVersion))
        {
            return new("expectedProductVersion");
        }

        if (!Enum.TryParse<OutputClass>(request.OutputClass, ignoreCase: false, out var outputClass)
            || !Enum.IsDefined(outputClass) || !IsName(request.OutputClass))
        {
            return new("outputClass");
        }

        // ProcessLoss is explicitly non-stock. It must never create an Inventory label or movement through this
        // stock-output command; RecordProcessLossAsync is the public fixed-class fact path.
        if (outputClass == OutputClass.ProcessLoss)
        {
            return new("outputClass");
        }

        // URT-S16 (BS-14, URT-D43): only a usable remnant takes an operator-chosen label classification, and only
        // Standard or SecondQuality. Refused before any read or write; the fixed mapping covers every other class.
        if (!ManufacturingOutputClassMappingV1.TryParseRemnantClassification(request.RemnantClassification,
                out var remnantClassification)
            || !ManufacturingOutputClassMappingV1.TryMap(outputClass, remnantClassification, out _))
        {
            return new("remnantClassification");
        }

        // URT-S21 (URT-D62): the output label code is optional. Sent, it is the output label's own code and must be a
        // usable code once trimmed; omitted, the host gives the next number of the company's Ayarlar output label format.
        var enteredLabelCode = request.LabelCode?.Trim();
        if (request.LabelCode is not null && !ProductionOutputLabelCodes.IsValidCode(enteredLabelCode))
        {
            return new("labelCode");
        }

        if (request.RequiredDocuments is null
            || request.RequiredDocuments.Any(document => string.IsNullOrWhiteSpace(document)))
        {
            return new("requiredDocuments");
        }

        if (request.OwnerKind is not ("Company" or "Counterparty"))
        {
            return new("ownerKind");
        }

        if (request.CustodianKind is not ("Company" or "Counterparty"))
        {
            return new("custodianKind");
        }

        if (request.InitialBlock is not ("Free" or "Blocked"))
        {
            return new("initialBlock");
        }

        if (ParseKg(request.Kg) is not { } kg)
        {
            return new("kg");
        }

        // AK-7 (URT-D112): a declared output counts at least one piece.
        if (request.PieceCount is <= 0)
        {
            return new("pieceCount");
        }

        // URT-D124: the measured width of a slit roll, optional.
        decimal? widthMm = null;
        if (request.WidthMm is { } sentWidth)
        {
            if (ParsePositiveMillimetres(sentWidth) is not { } measured)
            {
                return new("widthMm");
            }

            widthMm = measured;
        }

        if (request.OccurredAtUtc is not { } occurredAt || occurredAt.Offset != TimeSpan.Zero)
        {
            return new("occurredAtUtc");
        }

        var expectedParentLabelVersion = long.Parse(
            request.ExpectedParentLabelVersion!, CultureInfo.InvariantCulture);
        var canonical = new
        {
            orderId,
            outputId = request.OutputId,
            expectedVersion = request.ExpectedVersion,
            parentLabelId = request.ParentRollId,
            expectedParentLabelVersion,
            outputClass = outputClass.ToString(),
            productId = request.ProductId,
            expectedProductVersion = request.ExpectedProductVersion,
            lotId = request.LotId,
            labelId = request.LabelId,
            labelCode = enteredLabelCode,
            request.HeatNumber,
            request.CoilNumber,
            requiredDocuments = request.RequiredDocuments,
            request.OwnerKind,
            request.OwnerId,
            request.CustodianKind,
            request.CustodianId,
            request.LocationId,
            request.InitialBlock,
            request.MovementId,
            kg = Text(kg),
            occurredAtUtc = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        };
        // URT-S16: the remnant classification joins the request hash only when it was sent, so an output declared
        // without it keeps the request hash it had before the field existed.
        object canonicalRequest = remnantClassification is { } chosenRemnantClassification
            ? new { declaration = canonical, remnantClassification = chosenRemnantClassification.ToString() }
            : canonical;

        PlanOutputLineReference? outputLine = null;
        if (request.OutputLine is { } selectedLine)
        {
            try
            {
                if (!Enum.TryParse<PlanOutputLineKind>(selectedLine.Kind, ignoreCase: false, out var kind)
                    || !Enum.IsDefined(kind) || kind.ToString() != selectedLine.Kind)
                    return new("outputLine");
                outputLine = PlanOutputLineReference.FromStored(kind, selectedLine.SlitLineSequence, selectedLine.CutLineId);
            }
            catch (ArgumentException) { return new("outputLine"); }
            // Omitted on old commands: their canonical request and replay hashes remain unchanged.
            canonicalRequest = new { declaration = canonicalRequest, outputLine = selectedLine };
        }

        if (request.AccountClass is { } sentAccountClass)
        {
            if (!InventoryAccountClassV1.IsOutputClass(sentAccountClass) || request.OwnerKind != "Company" || outputClass == OutputClass.Scrap)
                return new("accountClass");
            canonicalRequest = new { declaration = canonicalRequest, accountClass = sentAccountClass };
        }

        // AK-7: the piece count joins the request hash only when it was sent (an uncounted output keeps its old hash).
        if (request.PieceCount is { } sentPieceCount)
        {
            canonicalRequest = new { declaration = canonicalRequest, pieceCount = sentPieceCount };
        }

        if (widthMm is { } sentMeasuredWidth)
        {
            canonicalRequest = new { declaration = canonicalRequest, widthMm = Text(sentMeasuredWidth) };
        }

        return new(null, canonicalRequest, async token =>
        {
            var mass = await VerifyAsync(kg, DateOnly.FromDateTime(occurredAt.UtcDateTime), "kg", token);
            if (mass.Refusal is not null)
            {
                return (Refusal<OrderViewV1>(mass.Refusal), null);
            }

            var pieces = await ReadOutputPiecesAsync(request.ProductId, request.PieceCount,
                DateOnly.FromDateTime(occurredAt.UtcDateTime), token);
            if (pieces.Refusal is not null)
            {
                return (pieces.Refusal, null);
            }

            return (null, new ManufacturingInventoryOutputPortCommandV1(
                orderId, request.ExpectedVersion, request.OutputId, request.ParentRollId,
                expectedParentLabelVersion, outputClass, request.ProductId, request.ExpectedProductVersion!,
                request.LotId, request.LabelId, enteredLabelCode, request.HeatNumber,
                request.CoilNumber, request.RequiredDocuments, request.OwnerKind, request.OwnerId,
                request.CustodianKind, request.CustodianId, request.LocationId, request.InitialBlock,
                request.MovementId, mass.Value, occurredAt, remnantClassification, outputLine, pieces.Pieces,
                request.AccountClass, widthMm));
        });
    }

    /// <summary>
    /// Records the fact without any Inventory movement. No HTTP route calls this path: the host routes facts through
    /// the Inventory-staged commands above, so a fact and its stock movement commit together. It stays for the
    /// domain/persistence tests only (FZL-01); production code cannot reach it.
    /// </summary>
    internal Task<ManufacturingApiResult<OrderViewV1>> DeclareOutputAsync(Guid orderId, DeclareOutputRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken)
    {
        if (request is null || !Enum.TryParse<OutputClass>(request.OutputClass, ignoreCase: false, out var outputClass)
            || !Enum.IsDefined(outputClass) || !IsName(request.OutputClass))
        {
            return Task.FromResult(Invalid<OrderViewV1>("outputClass"));
        }

        var fact = new RecordFactRequestV1(request.FactId, request.ExpectedVersion, request.ParentRollId, request.Kg,
            request.OccurredAtUtc);
        return RecordAsync(orderId, fact, outputClass, idempotencyKey, permission, ManufacturingCommandNames.DeclareOutput,
            (valid, mass, at, metadata) => orders.DeclareOutputAsync(orderId, valid.ExpectedVersion, valid.FactId,
                valid.ParentRollId, outputClass, mass, at, metadata, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Records declared non-stock process loss. The class is fixed by the server; the caller supplies only the same
    /// fact identity/version/roll/mass/time envelope as WIP. No Product, Inventory label, location or movement is
    /// accepted or created, and unexplained mass is never promoted into this fact.
    /// </summary>
    public Task<ManufacturingApiResult<OrderViewV1>> RecordProcessLossAsync(Guid orderId,
        RecordFactRequestV1? request, string idempotencyKey, string permission,
        CancellationToken cancellationToken) =>
        RecordAsync(orderId, request, OutputClass.ProcessLoss, idempotencyKey, permission,
            ManufacturingCommandNames.DeclareProcessLoss,
            (fact, mass, at, metadata) => orders.DeclareOutputAsync(orderId, fact.ExpectedVersion, fact.FactId,
                fact.ParentRollId, OutputClass.ProcessLoss, mass, at, metadata, cancellationToken), cancellationToken);

    /// <summary>
    /// Closes the order at the version the caller read. Settings supplies the exact company/line/process/date tolerance
    /// (URT-D6: the order's work center version, else the process version, else the version-0 catalog, URT-D23);
    /// Manufacturing persists it with its source and version and derives fire (Scrap + ProcessLoss) and net issued mass
    /// from its own facts. Output above input on any planned parent roll — on the order total for a process without a
    /// main roll input (URT-D49) — is refused
    /// (<see cref="ClosureAssessmentCodesV1.OutputExceedsInput"/>, URT-D41 (1)-(2), URT-D42 (1)-(2)): the tolerance does
    /// not apply in that direction and the refusal is answered before any approval step, with or without a reason.
    /// A roll's unexplained shortfall within the mass-balance tolerance is accepted as it is (URT-D5; never
    /// reclassified); outside it, or a fire percent above the maximum (URT-D7), the close requires the separate
    /// permission passed by the host and a reason bound to company/order/actor/order version/policy version.
    /// Without a known mass-balance tolerance a shortfall still requires an explicit fact.
    /// A closed order refuses a second close; the same key replays the first answer (ADR-011 §4), and a stale version
    /// is a recorded terminal conflict (§7).
    /// </summary>
    public Task<ManufacturingApiResult<OrderViewV1>> CloseOrderAsync(Guid orderId, CloseOrderRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken) =>
        CloseOrderAsync(orderId, request, idempotencyKey, permission, exceptionApprovalPermission: null,
            cancellationToken);

    /// <summary>The host-bound overload that names the dedicated exception permission without importing host policy.</summary>
    public Task<ManufacturingApiResult<OrderViewV1>> CloseOrderAsync(Guid orderId, CloseOrderRequestV1? request,
        string idempotencyKey, string permission, string? exceptionApprovalPermission,
        CancellationToken cancellationToken)
    {
        if (orderId == Guid.Empty || request is null || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("expectedVersion"));
        }

        var exceptionReason = request.ExceptionReason?.Trim();
        if (request.ExceptionReason is not null
            && (string.IsNullOrEmpty(exceptionReason)
                || exceptionReason.Length > ClosureExceptionApprovalV1.ReasonMaximumLength
                || exceptionReason.Any(char.IsControl)))
        {
            return Task.FromResult(Invalid<OrderViewV1>("exceptionReason"));
        }

        // The published normal-close command predates exception approval. Its canonical payload omitted the
        // optional member, so an absent reason must keep that exact hash for immutable ADR-011 replay.
        object canonicalRequest = exceptionReason is null
            ? new { orderId, expectedVersion = request.ExpectedVersion }
            : new { orderId, expectedVersion = request.ExpectedVersion, exceptionReason };

        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.CloseOrder,
            canonicalRequest, ManufacturingApiStatus.Ok,
            async (metadata, actor, companyId) =>
            {
                var current = await orders.FindOrderAsync(orderId, cancellationToken);
                if (current is null)
                {
                    return NotFoundResult<OrderViewV1>();
                }

                // Stored state answers before another owner is asked: stale/closed never query Settings.
                current.RequireClosable(request.ExpectedVersion);
                if (manufacturingTolerances is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        "settings_provider_unavailable");
                }

                var closedAt = timeProvider.GetUtcNow().ToUniversalTime();
                var selectedForDate = DateOnly.FromDateTime(closedAt.UtcDateTime);
                var requestedProcess = current.Process.ToString();
                ManufacturingToleranceProfileV1 profile;
                try
                {
                    // URT-D6/D23: the order's own line first, then the process, then the version-0 catalog.
                    profile = await manufacturingTolerances.GetScopedManufacturingToleranceAsync(
                        requestedProcess, current.WorkCenterId, selectedForDate, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (SettingsPrerequisiteException exception)
                {
                    var status = exception.Code switch
                    {
                        "settings_access_denied" => ManufacturingApiStatus.Denied,
                        "settings_provider_unavailable" or "settings_profile_invalid" =>
                            ManufacturingApiStatus.Unavailable,
                        _ => ManufacturingApiStatus.Unprocessable,
                    };
                    return new ManufacturingApiResult<OrderViewV1>(status, null, false, exception.Code);
                }

                if (profile.CompanyId != current.CompanyId
                    || !string.Equals(profile.Process, requestedProcess, StringComparison.Ordinal)
                    || profile.WorkCenterId is { } line && line != current.WorkCenterId)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        ClosureAssessmentCodesV1.PolicyScopeMismatch);
                }

                var policy = new ClosureTolerancePolicySnapshotV1(
                    profile.CompanyId, profile.Profile.ProfileId, profile.Profile.Version, current.Process,
                    profile.MaximumFirePercent, profile.IsActive, profile.EffectiveFrom, profile.EffectiveThrough,
                    selectedForDate, profile.MassBalanceDifferenceTolerancePercent,
                    profile.Source == ManufacturingProfileSourcesV1.Catalog
                        ? ClosureTolerancePolicySnapshotV1.CatalogSource
                        : ClosureTolerancePolicySnapshotV1.SettingsSource,
                    profile.WorkCenterId);
                var assessment = current.AssessClosure(policy);
                if (assessment.Disposition is not (ClosureDispositionV1.Balanced
                    or ClosureDispositionV1.ApprovalRequired))
                {
                    var status = assessment.Disposition == ClosureDispositionV1.Unavailable
                        ? ManufacturingApiStatus.Unavailable
                        : ManufacturingApiStatus.Unprocessable;
                    return new ManufacturingApiResult<OrderViewV1>(status, null, false,
                        assessment.Code ?? ClosureAssessmentCodesV1.PolicyInvalid, assessment.RefusedParameter);
                }

                ClosureExceptionApprovalV1? approval = null;
                if (assessment.Disposition == ClosureDispositionV1.ApprovalRequired)
                {
                    if (exceptionReason is null)
                    {
                        return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unprocessable, null,
                            false, ClosureAssessmentCodesV1.ApprovalRequired);
                    }

                    if (string.IsNullOrWhiteSpace(exceptionApprovalPermission)
                        || await FenceAsync<OrderViewV1>(exceptionApprovalPermission, cancellationToken) is not null)
                    {
                        return Denied<OrderViewV1>();
                    }

                    approval = ClosureExceptionApprovalV1.Create(
                        current.CompanyId, current.Id, actor, exceptionReason, current.Version,
                        policy.PolicyId, policy.PolicyVersion, closedAt);
                }
                else if (exceptionReason is not null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unprocessable, null, false,
                        ClosureAssessmentCodesV1.ApprovalUnexpected);
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                if (approval is not null
                    && await FenceAsync<OrderViewV1>(exceptionApprovalPermission!, cancellationToken) is { } approvalFenced)
                {
                    return approvalFenced;
                }

                var persistenceAuthority = new ManufacturingPersistenceAuthorityFenceV1(companyId, actor,
                    token => RevalidateClosePersistenceAuthorityAsync(companyId, actor, permission,
                        approval is null ? null : exceptionApprovalPermission, token));
                async Task<bool> Close(CancellationToken token)
                {
                    await orders.CloseOrderWithPolicyAsync(orderId, request.ExpectedVersion, actor, closedAt, policy,
                        approval, persistenceAuthority, metadata, token);
                    return true;
                }

                // U3-a (URT-D21): the plan's allocation remainder is released with the order's closure.
                // TAKIP-U3a (#1004): without the allocation port nothing can release it, so the closure refuses (503)
                // before the order store runs instead of closing without releasing (no fail-open).
                if (planAllocations is null)
                {
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        ManufacturingPlanAllocationCodesV1.Incomplete);
                }

                _ = await planAllocations.WriteAndReleaseAsync(current.PlanId,
                    ManufacturingPlanAllocationReleaseReasonV1.OrderClosed, Close, metadata, cancellationToken);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, isReplay: false, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken,
            storedAnswerPermission: exceptionReason is null ? null : exceptionApprovalPermission ?? string.Empty);
    }

    /// <summary>
    /// One page of the company's orders, newest first, from the stored rows: another company's order is not
    /// in any page, and the same read permission as the order read is required. <paramref name="status"/> is
    /// an <c>OrderStatus</c> name or null (every status); <paramref name="cursor"/> is the previous page's,
    /// and a cursor of another company, another ordering or no grammar is a 400 on <c>cursor</c>, never a
    /// silent first page. It computes nothing and stores nothing.
    /// </summary>
    public async Task<ManufacturingApiResult<OrderListViewV1>> ListOrdersAsync(int? pageSize, string? cursor,
        string? status, CancellationToken cancellationToken)
    {
        if (!HasContext())
        {
            return Denied<OrderListViewV1>();
        }

        var size = pageSize ?? DefaultPageSize;
        if (size is < 1 or > MaximumPageSize)
        {
            return Invalid<OrderListViewV1>("pageSize");
        }

        if (cursor is { Length: 0 or > MaximumCursorLength })
        {
            return Invalid<OrderListViewV1>("cursor");
        }

        OrderStatus? requested = null;
        if (status is not null)
        {
            if (ParseStatus(status) is not { } parsed)
            {
                return Invalid<OrderListViewV1>("status");
            }

            requested = parsed;
        }

        try
        {
            var page = await orders.ListOrdersAsync(size, cursor, requested, cancellationToken);
            return new ManufacturingApiResult<OrderListViewV1>(ManufacturingApiStatus.Ok,
                new OrderListViewV1([.. page.Orders.Select(OrderSummaryView)], page.NextCursor), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ListCursorInvalid)
        {
            return Invalid<OrderListViewV1>("cursor");
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            return new ManufacturingApiResult<OrderListViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    /// <summary>
    /// One page of the company's plans, newest first (MFG-PLAN-LIST), the order list's rules: the stored rows only,
    /// another company's plan in no page, and the same read permission as the plan read (the endpoint's policy).
    /// <paramref name="status"/> is a <c>PlanStatus</c> name (<c>Draft</c> / <c>Approved</c>) or null (every status);
    /// <paramref name="cursor"/> is the previous page's, and a cursor of another company, another ordering (an
    /// order-list cursor included) or no grammar is a 400 on <c>cursor</c>, never a silent first page. Without the
    /// plan-list port the answer is a retryable 503, never an empty page. It computes nothing and stores nothing.
    /// </summary>
    public async Task<ManufacturingApiResult<PlanListViewV1>> ListPlansAsync(int? pageSize, string? cursor,
        string? status, CancellationToken cancellationToken)
    {
        if (!HasContext())
        {
            return Denied<PlanListViewV1>();
        }

        var size = pageSize ?? DefaultPageSize;
        if (size is < 1 or > MaximumPageSize)
        {
            return Invalid<PlanListViewV1>("pageSize");
        }

        if (cursor is { Length: 0 or > MaximumCursorLength })
        {
            return Invalid<PlanListViewV1>("cursor");
        }

        PlanStatus? requested = null;
        if (status is not null)
        {
            if (ParsePlanStatus(status) is not { } parsed)
            {
                return Invalid<PlanListViewV1>("status");
            }

            requested = parsed;
        }

        if (planList is null)
        {
            return new ManufacturingApiResult<PlanListViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }

        try
        {
            var page = await planList.ListPlansAsync(size, cursor, requested, cancellationToken);
            return new ManufacturingApiResult<PlanListViewV1>(ManufacturingApiStatus.Ok,
                new PlanListViewV1([.. page.Plans.Select(PlanSummaryView)], page.NextCursor), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ListCursorInvalid)
        {
            return Invalid<PlanListViewV1>("cursor");
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            return new ManufacturingApiResult<PlanListViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    /// <summary>
    /// The company's order rebuilt from its stored facts; another company's order is not found. A read
    /// that still meets concurrent commits after the store's own re-reads is a retryable consistency
    /// failure (503), not a command conflict: 409 belongs to commands (FİNANS #313 INFO-4).
    /// </summary>
    public async Task<ManufacturingApiResult<OrderViewV1>> GetOrderAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (!HasContext() || ActorGuid() is not { } actorId)
        {
            return Denied<OrderViewV1>();
        }

        if (orderId == Guid.Empty)
        {
            return NotFoundResult<OrderViewV1>();
        }

        var companyId = companyContext.CompanyId;
        try
        {
            var order = await orders.FindOrderAsync(orderId, cancellationToken);
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingOrdersRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<OrderViewV1>();
            }

            return order is null
                ? NotFoundResult<OrderViewV1>()
                : new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Ok, OrderView(order), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingOrdersRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<OrderViewV1>();
            }

            return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    /// <summary>
    /// K4.4: one plan, read back. Until this, a plan could be CREATED and APPROVED but never read again —
    /// there was no plan read at any layer above the store, so "reopen a plan" was not a missing screen but
    /// a missing ANSWER. This is what makes a created plan reachable a second time.
    ///
    /// <para>
    /// It invents no reading: <c>FindPlanAsync</c> already existed on the plan store, and the projection is
    /// the SAME <see cref="PlanView"/> the create and approve answers return — so a reopened plan and a
    /// just-created one are identical in shape by construction, rather than by two projections kept in step
    /// by hand. Another company's plan is NOT FOUND, never forbidden: a 403 would confirm the row exists,
    /// which is the order read's rule here too.
    /// </para>
    /// <para>
    /// The 503-not-409 split is <see cref="GetOrderAsync"/>'s and deliberate: a read that still meets
    /// concurrent commits after the store's own re-reads is a retryable consistency failure, and 409 belongs
    /// to commands (FİNANS #313 INFO-4).
    /// </para>
    /// </summary>
    public async Task<ManufacturingApiResult<PlanViewV1>> GetPlanAsync(Guid planId, CancellationToken cancellationToken)
    {
        if (!HasContext() || ActorGuid() is not { } actorId)
        {
            return Denied<PlanViewV1>();
        }

        if (planId == Guid.Empty)
        {
            return NotFoundResult<PlanViewV1>();
        }

        var companyId = companyContext.CompanyId;
        try
        {
            var plan = await plans.FindPlanAsync(planId, cancellationToken);
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingPlansRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<PlanViewV1>();
            }

            if (plan is null)
            {
                return NotFoundResult<PlanViewV1>();
            }

            // A draft's calculation uses the profile in force today; a read never fails on Settings (unknown instead).
            var live = plan.ApprovedAtUtc is null ? await ReadLiveParameterProfileAsync(plan, cancellationToken) : null;
            return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Ok, PlanView(plan, live), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingPlansRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<PlanViewV1>();
            }

            return new ManufacturingApiResult<PlanViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    /// <summary>
    /// The order's GDC-BAL/1 read (BAL slice 2): the same company context, read permission and not-found /
    /// retryable-503 answers as <see cref="GetOrderAsync"/>, because it is the same order read through the one
    /// calculator the close uses. It computes; it stores nothing.
    /// </summary>
    public async Task<ManufacturingApiResult<MassBalanceViewV1>> GetMassBalanceAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (!HasContext() || ActorGuid() is not { } actorId)
        {
            return Denied<MassBalanceViewV1>();
        }

        if (orderId == Guid.Empty)
        {
            return NotFoundResult<MassBalanceViewV1>();
        }

        var companyId = companyContext.CompanyId;
        try
        {
            var order = await orders.FindOrderAsync(orderId, cancellationToken);
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingOrdersRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<MassBalanceViewV1>();
            }

            return order is null
                ? NotFoundResult<MassBalanceViewV1>()
                : new ManufacturingApiResult<MassBalanceViewV1>(ManufacturingApiStatus.Ok, MassBalanceView(order), false, null);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            var scope = await authority.RevalidatePermissionScopeAsync(
                ErpPermissions.ManufacturingOrdersRead, companyId, cancellationToken);
            if (!scope.IsGranted || !HasCapturedContext(companyId, actorId))
            {
                return Denied<MassBalanceViewV1>();
            }

            return new ManufacturingApiResult<MassBalanceViewV1>(ManufacturingApiStatus.Unavailable, null, false, null);
        }
    }

    private Task<ManufacturingApiResult<OrderViewV1>> RecordAsync(Guid orderId, RecordFactRequestV1? request,
        OutputClass? outputClass, string idempotencyKey, string permission, string commandName,
        Func<RecordFactRequestV1, Kilograms, DateTimeOffset, ManufacturingCommandMetadata, Task<ManufacturingWriteOutcome>> record,
        CancellationToken cancellationToken)
    {
        if (orderId == Guid.Empty || request is null || request.FactId == Guid.Empty || request.ParentRollId == Guid.Empty
            || request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid<OrderViewV1>("fact"));
        }

        if (ParseKg(request.Kg) is not { } kg)
        {
            return Task.FromResult(Invalid<OrderViewV1>("kg"));
        }

        if (request.OccurredAtUtc is not { } occurredAt || occurredAt.Offset != TimeSpan.Zero)
        {
            return Task.FromResult(Invalid<OrderViewV1>("occurredAtUtc"));
        }

        var canonical = new
        {
            orderId,
            factId = request.FactId,
            expectedVersion = request.ExpectedVersion,
            rollId = request.ParentRollId,
            kg = Text(kg),
            occurredAtUtc = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            outputClass = outputClass?.ToString(),
        };

        return RunAsync<OrderViewV1>(permission, idempotencyKey, commandName, canonical, ManufacturingApiStatus.Ok,
            async (metadata, _, _) =>
            {
                var mass = await VerifyAsync(kg, DateOnly.FromDateTime(occurredAt.UtcDateTime), "kg", cancellationToken);
                if (mass.Refusal is not null)
                {
                    return Refusal<OrderViewV1>(mass.Refusal);
                }

                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced)
                {
                    return fenced;
                }

                var outcome = await record(request, mass.Value, occurredAt, metadata);
                return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok,
                    outcome == ManufacturingWriteOutcome.Replayed, cancellationToken);
            }, stored => OrderView((ProductionOrder)stored), cancellationToken);
    }

    /// <summary>
    /// One ADR-011 command attempt. In order: the context and a fresh company-wide grant; the stored
    /// answer for this (command, key), if any; the write, whose success is recorded in its own save;
    /// the recording of a terminal refusal; and the race on one key. Nothing is written before the
    /// fence and nothing after a non-terminal refusal.
    /// </summary>
    private async Task<ManufacturingApiResult<T>> RunAsync<T>(string permission, string idempotencyKey, string commandName,
        object canonicalRequest, ManufacturingApiStatus successStatus,
        Func<ManufacturingCommandMetadata, Guid, Guid, Task<ManufacturingApiResult<T>>> write, Func<object, T> view,
        CancellationToken cancellationToken, string? storedAnswerPermission = null, bool abortOnConcurrentChange = false, bool replayOnly = false,
        Func<string?, string?>? refusedField = null)
        where T : class
    {
        if (!HasContext() || ActorGuid() is not { } actor)
        {
            return Denied<T>();
        }

        var companyId = companyContext.CompanyId;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !HasCapturedContext(companyId, actor))
        {
            return Denied<T>();
        }

        var actorId = currentUser.UserId!;
        var keyHash = Sha256(idempotencyKey.Trim());
        var requestHash = Sha256(commandName + "|" + JsonSerializer.Serialize(canonicalRequest, Json));

        async Task<ManufacturingApiResult<T>> AnswerStoredAsync(ManufacturingCommandRecord stored)
        {
            // The immutable answer may be released only while the original command grant and captured request
            // identity still hold. Every ordinary and concurrent-winner replay passes through this helper.
            if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } fenced)
            {
                return fenced;
            }

            // A reasoned close is still a privileged exception when its immutable answer is replayed or won by a
            // concurrent attempt. Re-measure that dedicated grant after finding the record, against the company and
            // actor captured above, in addition to the original command grant measured above.
            if (storedAnswerPermission is not null)
            {
                if (string.IsNullOrWhiteSpace(storedAnswerPermission) || !HasCapturedContext(companyId, actor))
                {
                    return Denied<T>();
                }

                var storedAnswerScope = await authority.RevalidatePermissionScopeAsync(
                    storedAnswerPermission, companyId, cancellationToken);
                if (!storedAnswerScope.IsGranted || !storedAnswerScope.IsCompanyWide
                    || !HasCapturedContext(companyId, actor))
                {
                    return Denied<T>();
                }
            }

            return Answer<T>(stored, actorId, requestHash);
        }

        // §4/§3: a stored answer for this command and key, after the fence and before any other read.
        if (await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } prior)
        {
            return await AnswerStoredAsync(prior);
        }

        // A failed owned decision may inspect a winning receipt after rollback, but never retry a
        // mutation or create a new terminal receipt when that one bounded lookup finds no winner.
        if (replayOnly)
        {
            if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } noReplayFenced)
                return noReplayFenced;
            return new ManufacturingApiResult<T>(ManufacturingApiStatus.Conflict, null, false,
                ManufacturingStoreCodes.ConcurrentChange);
        }

        if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } preWriteFenced)
        {
            return preWriteFenced;
        }

        ManufacturingApiResult<T>? completed = null;
        ManufacturingCommandRecord Complete(object stored)
        {
            completed = new ManufacturingApiResult<T>(successStatus, view(stored), false, null);
            return Record(commandName, keyHash, actorId, requestHash, completed);
        }

        var metadata = new ManufacturingCommandMetadata(actorId, permission,
            [.. scope.RoleCodes.Order(StringComparer.Ordinal)], correlation.CorrelationId, correlation.CausationId,
            idempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent, Complete);
        ManufacturingApiResult<T> result;
        try
        {
            result = await write(metadata, actor, companyId);
        }
        catch (ManufacturingInventoryRealizationPortException exception)
        {
            result = exception.Status == ManufacturingApiStatus.NotFound
                ? NotFoundResult<T>()
                : new ManufacturingApiResult<T>(exception.Status, null, false, exception.Code,
                    exception.Field, exception.ExpectedVersion, exception.CurrentVersion)
                {
                    StockShortfall = StockShortfallView(exception.StockShortfall),
                    PlanAllocationShortfall = commandName is ManufacturingCommandNames.ApprovePlan or ManufacturingCommandNames.ReapprovePlan
                        && exception.PlanAllocationShortfall?.CompanyId == companyId ? exception.PlanAllocationShortfall : null,
                };
        }
        catch (ManufacturingVersionConflictException exception)
        {
            result = new ManufacturingApiResult<T>(ManufacturingApiStatus.Conflict, null, false,
                ManufacturingRuleCodes.VersionConflict, null, exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (ManufacturingRuleException exception)
        {
            // U2-b / API-16: a moved sales order link is a conflict (read again), not a rule of the request; F-010a
            // (URT-D29): a moved termin likewise (URT-D66: the order's termin as well); URT-S13: a month whose scrap price is
            // already recorded likewise.
            result = new ManufacturingApiResult<T>(
                exception.Code is ManufacturingRuleCodes.PlanSalesOrderLinkChanged
                    or ManufacturingRuleCodes.PlanDueDateChanged
                    or ManufacturingRuleCodes.OrderDueDateChanged
                    or ManufacturingRuleCodes.ScrapPriceAlreadyRecorded
                    ? ManufacturingApiStatus.Conflict
                    : ManufacturingApiStatus.Unprocessable, null, false, exception.Code);
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange && !abortOnConcurrentChange)
        {
            // §8: the same key's other attempt may have won; then its record is the answer.
            if (await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner)
            {
                return await AnswerStoredAsync(winner);
            }

            if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } noWinnerFenced)
            {
                return noWinnerFenced;
            }

            return new ManufacturingApiResult<T>(ManufacturingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (ManufacturingStoreException exception) when (abortOnConcurrentChange
            && exception.Code == ManufacturingStoreCodes.ConcurrentChange)
        {
            // A guarded decision must roll back before inspecting another writer's receipt.
            throw;
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.AuthorityDenied)
        {
            result = Denied<T>();
        }
        catch (ManufacturingStoreException exception)
        {
            result = new ManufacturingApiResult<T>(exception.Code switch
            {
                ManufacturingStoreCodes.PlanNotFound or ManufacturingStoreCodes.OrderNotFound
                    or ManufacturingStoreCodes.ScrapPriceNotFound => ManufacturingApiStatus.NotFound,
                ManufacturingStoreCodes.CompanyContextMismatch => ManufacturingApiStatus.Denied,
                ManufacturingStoreCodes.PlanIdConflict or ManufacturingStoreCodes.OrderIdConflict
                    or ManufacturingStoreCodes.FactIdConflict => ManufacturingApiStatus.Conflict,
                _ => ManufacturingApiStatus.Unprocessable,
            }, null, false, exception.Code);
            if (result.Status == ManufacturingApiStatus.NotFound)
            {
                // A not-found answer names no code: the same answer as for any unknown id.
                result = NotFoundResult<T>();
            }
        }
        catch (ArgumentException exception)
        {
            // A caller error the domain names (for example a zero mass where a positive one is needed).
            var parameter = exception.ParamName ?? "request";
            return Invalid<T>(refusedField is null ? parameter : refusedField(parameter)!);
        }

        // Named before the refusal is recorded, so a replayed refusal names the same row. The order's own version is the request's, not a row's.
        if (refusedField is not null && result.Code != ManufacturingRuleCodes.VersionConflict
            && (result.Status is ManufacturingApiStatus.Invalid or ManufacturingApiStatus.Conflict or ManufacturingApiStatus.Unprocessable))
        {
            result = result with { Field = refusedField(result.Field) };
        }

        if (completed is not null && result.Status == successStatus)
        {
            // The success was recorded in the business save (§6). A record built for a save that then
            // failed was never stored, so that attempt falls through like any other refusal.
            return result;
        }

        // §7: a terminal not-found or version conflict, and a success the ledger already held (R3: the
        // same id and content under a new key), are this key's answer from now on. Anything else
        // (validation, Settings, rules, a lost race without a winner) is not recorded.
        var terminal = result.Status == ManufacturingApiStatus.NotFound
            || (result.Status == ManufacturingApiStatus.Conflict && result.Code == ManufacturingRuleCodes.VersionConflict)
            || (result.Status == ManufacturingApiStatus.Conflict
                && result.Code == InventoryParentRollCodesV1.VersionConflict)
            || (result.Status == ManufacturingApiStatus.Conflict
                && result.Code == InventoryManufacturingRealizationCodesV1.LabelVersionConflict)
            || result.Status == successStatus;
        if (!terminal)
        {
            // §8, one exit whatever the refusal: another attempt of this key may have committed while
            // this one ran (its rule, version or read then saw the winner's state). Its record is the
            // answer; only without one does this refusal stand.
            if (result.Status is ManufacturingApiStatus.Invalid or ManufacturingApiStatus.Denied
                or ManufacturingApiStatus.Unavailable)
            {
                return result;
            }

            if (await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner)
            {
                return await AnswerStoredAsync(winner);
            }

            if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } refusalFenced)
            {
                return refusalFenced;
            }

            return result;
        }

        try
        {
            await commands.RecordCommandAsync(Record(commandName, keyHash, actorId, requestHash, result), cancellationToken);
            return result;
        }
        catch (ManufacturingStoreException exception) when (exception.Code == ManufacturingStoreCodes.ConcurrentChange && !abortOnConcurrentChange)
        {
            if (await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner)
            {
                return await AnswerStoredAsync(winner);
            }

            if (await FenceCapturedAsync<T>(permission, companyId, actor, cancellationToken) is { } terminalFenced)
            {
                return terminalFenced;
            }

            return result;
        }
    }

    /// <summary>§3/§4: the stored answer for the same request and actor; otherwise a conflict that discloses nothing.</summary>
    private static ManufacturingApiResult<T> Answer<T>(ManufacturingCommandRecord prior, string actorId, string requestHash)
        where T : class
    {
        if (!string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new ManufacturingApiResult<T>(ManufacturingApiStatus.Conflict, null, false,
                ManufacturingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<ManufacturingApiResult<T>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı üretim komutu sonucu okunamadı.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }

    private ManufacturingCommandRecord Record<T>(string commandName, string keyHash, string actorId, string requestHash,
        ManufacturingApiResult<T> result)
        where T : class =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    /// <summary>The fresh authority fence after an owner's await (#276): still granted, company-wide, same context.</summary>
    private async Task<ManufacturingApiResult<T>?> FenceAsync<T>(string permission, CancellationToken cancellationToken)
        where T : class
    {
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyContext.CompanyId, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide && HasContext() ? null : Denied<T>();
    }

    /// <summary>A fresh fence for the exact company and actor captured before an external owner await.</summary>
    private async Task<ManufacturingApiResult<T>?> FenceCapturedAsync<T>(string permission, Guid companyId,
        Guid actorId, CancellationToken cancellationToken)
        where T : class
    {
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide && HasCapturedContext(companyId, actorId)
            ? null
            : Denied<T>();
    }

    /// <summary>
    /// Final policy-close authority measured for the company and actor captured by <see cref="RunAsync{T}"/>.
    /// Each await is followed by the same-context check; an exception close must retain both grants.
    /// </summary>
    private async Task<bool> RevalidateClosePersistenceAuthorityAsync(Guid companyId, Guid actorId,
        string closePermission, string? exceptionApprovalPermission, CancellationToken cancellationToken)
    {
        if (!HasCapturedContext(companyId, actorId))
        {
            return false;
        }

        var closeScope = await authority.RevalidatePermissionScopeAsync(
            closePermission, companyId, cancellationToken);
        if (!closeScope.IsGranted || !closeScope.IsCompanyWide || !HasCapturedContext(companyId, actorId))
        {
            return false;
        }

        if (exceptionApprovalPermission is not null)
        {
            var exceptionScope = await authority.RevalidatePermissionScopeAsync(
                exceptionApprovalPermission, companyId, cancellationToken);
            if (!exceptionScope.IsGranted || !exceptionScope.IsCompanyWide
                || !HasCapturedContext(companyId, actorId))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<(Kilograms Value, ManufacturingApiResult<object>? Refusal)> VerifyAsync(decimal value, DateOnly effectiveOn,
        string field, CancellationToken cancellationToken)
    {
        if (!HasContext())
        {
            return (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Denied, null, false,
                ManufacturingApiCodes.AuthorityDenied));
        }

        var verification = await masses.VerifyAsync(companyContext.CompanyId, value, effectiveOn, cancellationToken);
        if (verification.Mass is { } verified)
        {
            // Ö2 on the TEXT, as Settings' ExactPositiveDecimalV1 counts it (FİNANS #353 INFO-1, coordinator ruling:
            // consistency with the platform contract, not a new policy): every written decimal is a decimal, trailing
            // zeros included, so "1.5000" claims a precision the profile does not allow and is refused. The value
            // came from ParseKg, which converts only texts a decimal holds exactly, so its Scale is the text's.
            // Settings still answers first (its refusals keep their precedence); zero stays a valid reading.
            return value.Scale > verified.Scale
                ? (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unprocessable, null, false,
                    ManufacturingMassCodes.ScaleExceeded, field))
                : (verified.Mass, null);
        }

        var status = verification.Code switch
        {
            "settings_access_denied" => ManufacturingApiStatus.Denied,
            "settings_provider_unavailable" or "settings_profile_invalid" => ManufacturingApiStatus.Unavailable,
            _ => ManufacturingApiStatus.Unprocessable,
        };
        return (default, new ManufacturingApiResult<object>(status, null, false, verification.Code, field));
    }

    /// <summary>
    /// Resolves the exact authorized Counterparty party/account after the command's stored-answer lookup. The
    /// caller's opaque versions are compared ordinally with the owner answer and then captured unchanged. A
    /// malformed positive owner answer fails closed; Manufacturing neither repairs nor reinterprets it.
    /// </summary>
    private async Task<(PlanCommercialContextSnapshotV1? Snapshot, ManufacturingApiResult<object>? Refusal)>
        ReadCommercialContextAsync(PlanCommercialContextRequestV1? requested, int inputIndex, string permission,
            Guid companyId, Guid actorId, CancellationToken cancellationToken)
    {
        if (requested is null)
        {
            return (null, null);
        }

        if (partyAccounts is null)
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                CounterpartyProviderUnavailable));
        }

        CounterpartyManufacturingPartyAccountAnswerV1 answer;
        try
        {
            answer = await partyAccounts.GetAuthorizedAsync(
                requested.PartyId, requested.CompanyPartyAccountId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                CounterpartyProviderUnavailable));
        }

        if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } ownerFenced)
        {
            return (null, ownerFenced);
        }

        if (answer.Outcome == CounterpartyManufacturingPartyAccountOutcomeV1.Denied)
        {
            return (null, Denied<object>());
        }

        if (answer.Outcome == CounterpartyManufacturingPartyAccountOutcomeV1.NotFound)
        {
            return (null, NotFoundResult<object>());
        }

        if (answer.Outcome != CounterpartyManufacturingPartyAccountOutcomeV1.Found
            || answer.Account is not { } account
            || account.PartyId != requested.PartyId
            || account.CompanyAccountId != requested.CompanyPartyAccountId
            || account.CompanyId != companyId
            || string.IsNullOrEmpty(account.PartyVersion)
            || string.IsNullOrEmpty(account.AccountVersion))
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                CounterpartyProviderUnavailable));
        }

        if (!string.Equals(account.PartyVersion, requested.PartyVersion, StringComparison.Ordinal))
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Conflict, null, false,
                ManufacturingApiCodes.CommercialContextVersionConflict,
                $"inputs[{inputIndex}].commercialContext.partyVersion"));
        }

        if (!string.Equals(account.AccountVersion, requested.AccountVersion, StringComparison.Ordinal))
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Conflict, null, false,
                ManufacturingApiCodes.CommercialContextVersionConflict,
                $"inputs[{inputIndex}].commercialContext.accountVersion"));
        }

        if (!account.PartyIsActive || !account.AccountIsActive
            || (!account.HasCustomerRole && !account.HasTollingRole))
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unprocessable, null, false,
                ManufacturingApiCodes.CommercialContextIneligible,
                $"inputs[{inputIndex}].commercialContext"));
        }

        return (new PlanCommercialContextSnapshotV1(
            account.PartyId,
            account.CompanyAccountId,
            account.PartyVersion,
            account.AccountVersion), null);
    }

    /// <summary>
    /// Revalidates Inventory's exact label/version after this command's stored-answer lookup. Company-owned input
    /// keeps the existing validator. A commercial input uses the already-authorized party as owner and this company
    /// as custodian; Inventory still owns the exact stored position and draft-selectability decision.
    /// </summary>
    private async Task<(InventoryParentRollReferenceV1? Reference, ManufacturingApiResult<object>? Refusal)>
        ValidateParentRollAsync(Guid labelId,
        string expectedLabelVersion, string expectedVersionField, PlanCommercialContextSnapshotV1? commercialContext,
        string permission, Guid companyId, Guid actorId, CancellationToken cancellationToken)
    {
        if ((commercialContext is null && parentRolls is null)
            || (commercialContext is not null && contextualParentRolls is null))
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                InventoryParentRollCodesV1.Unavailable));
        }

        try
        {
            var reference = commercialContext is null
                ? await parentRolls!.ValidateAsync(
                    new InventoryParentRollSelectionV1(labelId, expectedLabelVersion), cancellationToken)
                : await contextualParentRolls!.ValidateAsync(
                    new InventoryContextualParentRollSelectionV1(
                        labelId,
                        expectedLabelVersion,
                        new InventoryParentRollPositionContextV1(
                            StockPartyKind.Counterparty,
                            commercialContext.PartyId,
                            StockPartyKind.Company,
                            companyId)),
                    cancellationToken);
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return reference.CompanyId == companyId
                   && reference.LabelId == labelId
                   && string.Equals(reference.LabelVersion, expectedLabelVersion, StringComparison.Ordinal)
                   && reference.ProductId != Guid.Empty
                   && !string.IsNullOrWhiteSpace(reference.ProductVersion)
                   && reference.DraftSelectable
                   && reference.DraftRefusalCode is null
                   && reference.ProductionUseRequiresRevalidation
                ? (reference, null)
                : (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                    InventoryParentRollCodesV1.Unavailable));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InventoryParentRollException exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, exception switch
            {
                { StatusCode: 400, Code: InventoryParentRollCodesV1.InvalidVersion } =>
                    Invalid<object>(expectedVersionField),
                { StatusCode: 401 or 403 } => Denied<object>(),
                { StatusCode: 404 } => NotFoundResult<object>(),
                { StatusCode: 409, Code: InventoryParentRollCodesV1.VersionConflict
                    or InventoryParentRollCodesV1.ReadConflict } =>
                    new ManufacturingApiResult<object>(ManufacturingApiStatus.Conflict, null, false, exception.Code),
                { StatusCode: 422, Code: InventoryParentRollCodesV1.ContextRequired
                    or InventoryParentRollCodesV1.NoPhysicalPosition } =>
                    new ManufacturingApiResult<object>(ManufacturingApiStatus.Unprocessable, null, false, exception.Code),
                { StatusCode: 503, Code: InventoryParentRollCodesV1.Unavailable } =>
                    new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false, exception.Code),
                _ => new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                    InventoryParentRollCodesV1.Unavailable),
            });
        }
        catch (Exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                InventoryParentRollCodesV1.Unavailable));
        }
    }

    /// <summary>
    /// Copies Product's positive answer for the exact Inventory-bound Product version. Product field
    /// errors are the existing product-ineligible 422 on this parent-roll selection; denials disclose
    /// no owner detail, and absent or malformed positive answers fail closed as unavailable.
    /// </summary>
    private async Task<(PlanTechnicalParameterSnapshotV1? Snapshot, ManufacturingApiResult<object>? Refusal)>
        ReadTechnicalSnapshotAsync(InventoryParentRollReferenceV1 reference, DateOnly effectiveOn, string field,
            string permission, Guid companyId, Guid actorId, CancellationToken cancellationToken)
    {
        if (productTechnicalSnapshots is null)
        {
            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                ProductTechnicalSnapshotUnavailable));
        }

        try
        {
            var answer = await productTechnicalSnapshots.ReadAsync(
                new ProductManufacturingTechnicalSnapshotSelectionV1(
                    reference.ProductId, reference.ProductVersion, effectiveOn), cancellationToken);
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            if (answer.Errors.Count > 0)
            {
                return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unprocessable, null, false,
                    InventoryOpeningCodesV1.ProductIneligible, field));
            }

            if (answer.Snapshot is not { } snapshot
                || snapshot.ProductId != reference.ProductId
                || !string.Equals(snapshot.ProductVersion, reference.ProductVersion, StringComparison.Ordinal)
                || snapshot.UnitKg.CompanyId != companyId
                || snapshot.EffectiveOn != effectiveOn)
            {
                return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                    ProductTechnicalSnapshotUnavailable));
            }

            return (new PlanTechnicalParameterSnapshotV1(
                snapshot.ProductId,
                snapshot.ProductVersion,
                snapshot.Family.FamilyId,
                snapshot.Family.FamilyCode,
                snapshot.Family.SourceRevision,
                snapshot.Template.TemplateId,
                snapshot.Template.TemplateVersion,
                snapshot.Template.TemplateCode,
                snapshot.Template.SourceRevision,
                snapshot.UnitKg.CompanyId,
                snapshot.UnitKg.UnitId,
                snapshot.UnitKg.UnitCode,
                snapshot.UnitKg.ProfileId,
                snapshot.UnitKg.ProfileVersion,
                snapshot.EffectiveOn,
                snapshot.ThicknessMm,
                snapshot.WidthMm,
                snapshot.LengthMm), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ProductOperationException exception) when (exception.StatusCode is 401 or 403)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, Denied<object>());
        }
        catch (ProductOperationException exception) when (exception.StatusCode == 503)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                exception.Code));
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                exception.Code));
        }
        catch (Exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (null, fenced);
            }

            return (null, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false,
                ProductTechnicalSnapshotUnavailable));
        }
    }

    /// <summary>
    /// Resolves the selected Organization work center after the stored-answer lookup. Only the five exact
    /// Organization kind names locked by DEC-PRDCT-001 enter Manufacturing's persisted process contract.
    /// No client process, active-state policy, tolerance or default is introduced. Missing/foreign is the
    /// existing work-center refusal, while an absent, failed, unsupported or malformed owner source is unavailable.
    /// </summary>
    private async Task<(ManufacturingProcess Value, ManufacturingApiResult<object>? Refusal)> ResolveProcessAsync(
        Guid workCenterId,
        string permission, Guid companyId, Guid actorId, CancellationToken cancellationToken)
    {
        if (workCenters is null)
        {
            return (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false, null));
        }

        try
        {
            var reference = await workCenters.ReadAsync(companyId, workCenterId, cancellationToken);
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (default, fenced);
            }

            if (reference is null)
            {
                return (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unprocessable, null, false,
                    ManufacturingStoreCodes.WorkCenterNotFound));
            }

            var process = reference.WorkCenterId == workCenterId
                ? reference.Kind switch
                {
                    "Slitting" => ManufacturingProcess.Slitting,
                    "ColdRolling" => ManufacturingProcess.ColdRolling,
                    "TubeProfile" => ManufacturingProcess.TubeProfile,
                    "Paint" => ManufacturingProcess.Paint,
                    "CutToLength" => ManufacturingProcess.CutToLength,
                    _ => (ManufacturingProcess?)null,
                }
                : null;
            return process is { } value
                ? (value, null)
                : (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false, null));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            if (await FenceCapturedAsync<object>(permission, companyId, actorId, cancellationToken) is { } fenced)
            {
                return (default, fenced);
            }

            return (default, new ManufacturingApiResult<object>(ManufacturingApiStatus.Unavailable, null, false, null));
        }
    }

    private async Task<ManufacturingApiResult<OrderViewV1>> OrderResultAsync(Guid orderId, ManufacturingApiStatus status,
        bool isReplay, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(orderId, cancellationToken);
        return order is null
            ? NotFoundResult<OrderViewV1>()
            : new ManufacturingApiResult<OrderViewV1>(status, OrderView(order), isReplay, null);
    }

    private bool HasContext() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty && currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId) && currentUser.CanAccessCompany(companyContext.CompanyId)
        && correlation.IsResolved;

    private bool HasCapturedContext(Guid companyId, Guid actorId) =>
        HasContext() && companyContext.CompanyId == companyId && ActorGuid() == actorId;

    private Guid? ActorGuid() => Guid.TryParse(currentUser.UserId, out var actor) && actor != Guid.Empty ? actor : null;

    /// <summary>
    /// Plain non-negative decimal text only; its scale is Settings' question, not the grammar's. The text is
    /// measured BEFORE it is converted: <see cref="decimal.TryParse(string, NumberStyles, IFormatProvider, out decimal)"/>
    /// rounds digits beyond what a decimal holds (28–29 significant), so a text such as
    /// <c>100000000000000.000000000000001</c> would silently become a whole number and pass Ö2. A text with more
    /// significant digits than <see cref="ExactDecimalDigits"/> (trailing fractional zeros are not digits) cannot
    /// be held exactly and is invalid, never rounded (FİNANS #350 P2-1 sweep). Every such text carries far more
    /// than Ö2's three decimals, so no valid mass is lost; every text within the bound converts exactly and keeps
    /// its scale for the Settings check.
    /// </summary>
    private static decimal? ParseKg(string? text) =>
        text is not null && KilogramText().IsMatch(text) && SignificantDigits(text) <= ExactDecimalDigits
        && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static decimal? ParsePositiveMillimetres(string? text) =>
        ParseKg(text) is { } value && value > 0m && value.Scale <= SlitLine.MillimetreScale ? value : null;

    private static bool IsPositiveCanonicalInt64(string? text) =>
        text is not null
        && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && value > 0
        && string.Equals(value.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);

    /// <summary>The integer part's digits (none for "0") plus the fraction's without its trailing zeros; the grammar is already checked.</summary>
    private static int SignificantDigits(string text)
    {
        var point = text.IndexOf('.', StringComparison.Ordinal);
        var integer = point < 0 ? text : text[..point];
        var fraction = point < 0 ? string.Empty : text[(point + 1)..].TrimEnd('0');
        return (integer == "0" ? 0 : integer.Length) + fraction.Length;
    }

    private static OrderStatus? ParseStatus(string? text) =>
        Enum.TryParse<OrderStatus>(text, ignoreCase: false, out var status) && Enum.IsDefined(status) && IsName(text)
            ? status
            : null;

    private static PlanStatus? ParsePlanStatus(string? text) =>
        Enum.TryParse<PlanStatus>(text, ignoreCase: false, out var status) && Enum.IsDefined(status) && IsName(text)
            ? status
            : null;

    private static TargetBasis? ParseBasis(string? text) =>
        Enum.TryParse<TargetBasis>(text, ignoreCase: false, out var basis) && Enum.IsDefined(basis) && IsName(text)
            ? basis
            : null;

    /// <summary>Only the enum's own name: no number, no other spelling.</summary>
    private static bool IsName(string? text) => text is not null && EnumName().IsMatch(text);

    /// <summary>ADR-011 §2: the uppercase hex SHA-256 of the UTF-8 text.</summary>
    internal static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The plan as text. Its calculation uses the parameter profile captured at approval; a draft (which has none) uses
    /// <paramref name="liveParameters"/>, the profile in force today when the caller read one (DEC-PRDCT-008: an approved
    /// plan is never recalculated with a newer profile).
    /// </summary>
    internal static PlanViewV1 PlanView(ProductionPlan plan, PlanParameterSnapshotV1? liveParameters = null) => new(
        plan.Id, plan.CompanyId, plan.WorkCenterId, plan.Process.ToString(), plan.Status.ToString(), plan.Version,
        [.. plan.Inputs.Select(input => new PlannedInputViewV1(input.ParentRollId, Text(input.PlannedMass.Value),
            TechnicalSnapshotView(input.TechnicalSnapshot), CommercialContextView(input.CommercialContext)))],
        plan.Target is { } target ? new TargetViewV1(target.Basis.ToString(), Text(target.Mass.Value)) : null,
        plan.ApprovedByUserId, plan.ApprovedAtUtc,
        // U2-a: a plan that was approved (also when cancelled later) is calculated from its captured profile only.
        PlanPreviewView(plan.WorkCenterId, ProductionPlanCalculatorV1.Calculate(plan,
            PlanCalculationParameters.FromCapturedSnapshots(plan.Inputs,
                plan.ApprovedAtUtc is not null ? plan.ParameterSnapshot : liveParameters))),
        plan.Spec is { } spec ? new SlittingSpecViewV1(
            [.. spec.Lines.Select(line => new SlitLineViewV1(Text(line.BandWidthMm), line.Count))],
            spec.WindingTargetKg is { } winding ? Text(winding.Value) : null,
            spec.NetUsableWidthMm is { } netWidth ? Text(netWidth) : null) : null,
        CutSpecView(plan.CutToLengthSpec),
        ParameterSnapshotView(plan.ParameterSnapshot),
        plan.LineSpeedMetresPerMinute is { } lineSpeed ? Text(lineSpeed) : null,
        plan.OrderId,
        [.. plan.Rejections.Select(rejection => new PlanRejectionViewV1(rejection.Number, rejection.Reason,
            rejection.RejectedByUserId, rejection.RejectedAtUtc, rejection.PlanVersion))],
        plan.Cancellation is { } cancellation
            ? new PlanCancellationViewV1(cancellation.Reason, cancellation.CancelledByUserId, cancellation.CancelledAtUtc)
            : null,
        ProcessSpecView(plan.ProcessSpec),
        plan.PreparedBy,
        plan.SalesOrderLink is { } salesLink
            ? new PlanSalesOrderLinkViewV1(salesLink.SalesOrderId, salesLink.SalesOrderLineId, salesLink.CustomerPartyId,
                salesLink.CustomerAccountId, salesLink.ProductId, salesLink.LineRevision, salesLink.LinkedBy,
                salesLink.LinkedAtUtc)
            : null,
        plan.SalesOrderLinkRevision,
        plan.RequestedDueDate,
        plan.DueDateRevision, plan.RequiresReapproval,
        [.. plan.Reapprovals.Select(reapproval => new PlanReapprovalViewV1(reapproval.Number,
            reapproval.ReapprovedByUserId, reapproval.ReapprovedAtUtc, reapproval.PlanVersion))],
        OperationName(plan.Spec?.IsEdgeTrim == true));

    private static PlanParameterSnapshotViewV1? ParameterSnapshotView(PlanParameterSnapshotV1? snapshot) =>
        snapshot is null
            ? null
            : new PlanParameterSnapshotViewV1(snapshot.ProfileId, snapshot.ProfileVersion, snapshot.Source,
                snapshot.WorkCenterId, snapshot.EffectiveFrom, snapshot.EffectiveThrough, snapshot.SelectedForDate,
                [.. snapshot.Values.Select(value => new PlanParameterValueViewV1(value.Key, value.Unit,
                    value.Number is { } number ? Text(number) : null, value.Choice, value.Source))]);

    private static CutToLengthSpecViewV1? CutSpecView(CutToLengthSpec? spec) => spec is null
        ? null
        : new CutToLengthSpecViewV1([.. spec.Lines.Select(line =>
            new CutToLengthLineViewV1(line.LineId, line.Sequence, Text(line.LengthMm), line.Count))]);

    private static CapturedPlanTechnicalSnapshotViewV1? TechnicalSnapshotView(
        PlanTechnicalParameterSnapshotV1? snapshot) => snapshot is null ? null : new(
        snapshot.ProductId,
        snapshot.ProductVersion,
        new(snapshot.FamilyId, snapshot.FamilyCode, snapshot.FamilySourceRevision),
        new(snapshot.TemplateId, snapshot.TemplateVersion, snapshot.TemplateCode, snapshot.TemplateSourceRevision),
        Text(snapshot.ThicknessMm),
        Text(snapshot.WidthMm),
        snapshot.LengthMm is { } lengthMm ? Text(lengthMm) : null,
        new(snapshot.KilogramUnitCompanyId, snapshot.KilogramUnitId, snapshot.KilogramUnitCode,
            snapshot.KilogramProfileId, snapshot.KilogramProfileVersion),
        snapshot.EffectiveOn);

    private static CapturedPlanCommercialContextViewV1? CommercialContextView(
        PlanCommercialContextSnapshotV1? snapshot) => snapshot is null ? null : new(
        snapshot.PartyId,
        snapshot.CompanyPartyAccountId,
        snapshot.PartyVersion,
        snapshot.AccountVersion);

    /// <summary>MFG-PLAN-EDIT: one history entry as text, with the same lossless kilogram text as the plan read.</summary>
    internal static PlanRevisionViewV1 PlanRevisionView(ManufacturingPlanRevision revision) => new(
        revision.Revision, revision.PlanVersion, revision.WorkCenterId,
        [.. revision.Inputs.Select(input => new PlanRevisionInputViewV1(input.ParentRollId, Text(input.PlannedMass.Value),
            input.ExpectedLabelVersion?.ToString(CultureInfo.InvariantCulture),
            CommercialContextView(input.CommercialContext), TechnicalSnapshotView(input.TechnicalSnapshot)))],
        revision.Target is { } target ? new TargetViewV1(target.Basis.ToString(), Text(target.Mass.Value)) : null,
        revision.Reason, revision.RevisedBy, revision.RecordedAtUtc, CutSpecView(revision.CutToLengthSpec),
        revision.LineSpeedMetresPerMinute is { } lineSpeed ? Text(lineSpeed) : null,
        ProcessSpecView(revision.ProcessSpec));

    /// <summary>The stored plan summary as text: the same lossless kilogram text as every other mass here.</summary>
    internal static PlanSummaryViewV1 PlanSummaryView(ManufacturingPlanSummary summary) => new(
        summary.PlanId, summary.WorkCenterId, summary.Process.ToString(), summary.Status.ToString(), summary.Version,
        summary.PlannedRollCount, Text(summary.PlannedInputMass.Value),
        summary is { TargetBasis: { } basis, TargetMass: { } targetMass }
            ? new TargetViewV1(basis.ToString(), Text(targetMass.Value))
            : null,
        summary.CreatedAtUtc, summary.ApprovedAtUtc, summary.CancelledAtUtc, OperationName(summary.IsEdgeTrim));

    private static string? OperationName(bool isEdgeTrim) => isEdgeTrim ? ManufacturingOperationNamesV1.EdgeTrim : null;

    /// <summary>The stored summary as text: the same lossless kilogram text as every other mass here.</summary>
    internal static OrderSummaryViewV1 OrderSummaryView(ManufacturingOrderSummary summary) => new(
        summary.OrderId, summary.PlanId, summary.WorkCenterId, summary.Process.ToString(), summary.Status.ToString(),
        summary.Version, summary.PlannedRollCount, Text(summary.PlannedInputMass.Value),
        summary is { TargetBasis: { } basis, TargetMass: { } targetMass }
            ? new TargetViewV1(basis.ToString(), Text(targetMass.Value))
            : null,
        summary.CreatedAtUtc, summary.ClosedAtUtc, OperationName(summary.IsEdgeTrim));

    internal static OrderViewV1 OrderView(ProductionOrder order)
    {
        var remaining = order.RemainingTargetOf();
        return new OrderViewV1(
            order.Id, order.CompanyId, order.PlanId, order.WorkCenterId, order.Process.ToString(), order.Status.ToString(),
            order.Version,
            order.Target is { } target ? new TargetViewV1(target.Basis.ToString(), Text(target.Mass.Value)) : null,
            remaining.IsAvailable
                ? new RemainingTargetViewV1(remaining.Basis!.Value.ToString(), Text(remaining.Target!.Value.Value),
                    Text(remaining.Achieved!.Value.Value), Text(remaining.Remaining!.Value))
                : new RemainingTargetViewV1(null, null, null, null),
            [.. order.PlannedInputs.Select(input =>
            {
                var balance = order.BalanceOf(input.ParentRollId);
                return new RollBalanceViewV1(input.ParentRollId, Text(input.PlannedMass.Value), Text(balance.Issued.Value),
                    Text(balance.Returned.Value), Text(balance.NetIssued.Value),
                    Enum.GetValues<OutputClass>().ToDictionary(outputClass => outputClass.ToString(),
                        outputClass => Text(balance.OutputOf(outputClass).Value), StringComparer.Ordinal),
                    Text(balance.WorkInProgress.Value), Text(balance.Unexplained), balance.IsFullyAccounted,
                    CommercialContextView(input.CommercialContext));
            })],
            nameof(CostStatus.NotCalculated), order.ClosedByUserId, order.ClosedAtUtc,
            order.DueDate, order.DueDateRevision, order.PlanDueDate, order.DueDateDiffersFromPlan,
            order.CancellationReason, order.CancelledByUserId, order.CancelledAtUtc,
            [.. order.PlannedOutputLines.Append(PlanOutputLineReference.ClassLine).Select(line =>
                new ManufacturingOutputLineReferenceV1(line.Kind.ToString(), line.SlitLineSequence, line.CutLineId))],
            [.. order.Reopenings.Select(reopening => new OrderReopeningViewV1(reopening.ClosedOrderVersion,
                reopening.ClosedByUserId, reopening.ClosedAtUtc, reopening.ReopenedOrderVersion,
                reopening.ReopenedByUserId, reopening.ReopenedAtUtc, reopening.Reason))],
            OutputPieceViews(order),
            OperationName(order.Slitting?.IsEdgeTrim == true),
            OutputWidthViews(order));
    }

    /// <summary>
    /// URT-D124: the rolls of a slitting order with the widths they were planned and measured at. An edge trim always lists its
    /// rolls, so a roll nobody measured is seen; another slitting order lists them once one is measured.
    /// </summary>
    internal static IReadOnlyList<OutputWidthViewV1>? OutputWidthViews(ProductionOrder order)
    {
        var rolls = order.Outputs.Where(output => output.Class is not (OutputClass.Scrap or OutputClass.ProcessLoss)).ToList();
        if (rolls.Count == 0 || (order.Slitting?.IsEdgeTrim != true && rolls.All(output => output.WidthMm is null)))
        {
            return null;
        }

        return
        [
            .. rolls.Select(output =>
            {
                var planned = order.Slitting?.PlannedWidthOf(output.OutputLine);
                decimal? parent = order.Slitting?.ParentWidthsMm.TryGetValue(output.ParentRollId, out var width) == true ? width : null;
                return new OutputWidthViewV1(output.OutputId, output.ParentRollId, output.Class.ToString(),
                    Text(order.NetMassOf(output.OutputId).Value), Millimetres(parent), Millimetres(planned),
                    Millimetres(output.WidthMm), Millimetres(output.WidthMm - planned));
            }),
        ];

        static string? Millimetres(decimal? value) => value is { } millimetres ? Text(millimetres) : null;
    }

    /// <summary>
    /// GDC-BAL/1 per planned parent roll. BAL-003 is the roll's own <see cref="MassBalance.Reconciliation"/> (the
    /// close's calculation). BAL-004 and BAL-006 are asked with what the order can supply without a decision —
    /// nothing — so the engine answers <c>Unavailable</c> and names the inputs; no definition of "fire", base mass
    /// or piece count is chosen here (BAL-004: Business, #66 5744055923; BAL-006: the count-producing slices).
    /// </summary>
    internal static MassBalanceViewV1 MassBalanceView(ProductionOrder order) =>
        new(order.Id, order.Version, MassBalanceEngineV1.FormulaVersion,
        [
            .. order.PlannedInputs.Select(input =>
            {
                var balance = order.BalanceOf(input.ParentRollId);
                var difference = balance.Reconciliation;
                return new RollMassBalanceViewV1(input.ParentRollId,
                    new MassDifferenceViewV1(Text(balance.NetIssued.Value), Text(difference.AccountedKg),
                        Text(difference.DifferenceKg), difference.IsFullyAccounted),
                    Answer(MassBalanceEngineV1.ScrapPercent(new ScrapPercentInputV1(null, null)), result => result.FirePercent),
                    Answer(MassBalanceEngineV1.ActualUnitMass(new ActualUnitMassInputV1(null, null)), result => result.ActualUnitKg));
            }),
        ]);

    private static EngineAnswerViewV1 Answer<T>(EngineResult<T> result, Func<T, decimal> value)
        where T : class =>
        new(result.Outcome.ToString(), result.Value is { } computed ? Text(value(computed)) : null,
            result.MissingParameters, result.RefusalCode, result.RefusedParameter);

    /// <summary>Lossless invariant text without trailing zeros: 5.00 and 5 are both "5".</summary>
    internal static string Text(decimal value) =>
        (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// SAT-D318: the disclosed part of the port's shortfall: the identities, the requested kilograms and Inventory's
    /// usable kilograms (SINAN-CEVAP (8) question 5). The free physical and reserved kilograms stop here; the view has
    /// no member for them.
    /// </summary>
    internal static ManufacturingStockShortfallViewV1? StockShortfallView(ManufacturingInventoryStockShortfallV1? shortfall) =>
        shortfall is null
            ? null
            : new ManufacturingStockShortfallViewV1(shortfall.MovementKind, shortfall.SourceKind, shortfall.SourceId,
                shortfall.SourceLineId, shortfall.LabelId, shortfall.ProductId, shortfall.LocationId,
                Text(shortfall.RequestedKg.Value), Text(shortfall.AvailableKg.Value));

    private static ManufacturingApiResult<T> Invalid<T>(string field) where T : class =>
        new(ManufacturingApiStatus.Invalid, null, false, ManufacturingApiCodes.RequestInvalid, field);

    private static ManufacturingApiResult<T> Denied<T>() where T : class =>
        new(ManufacturingApiStatus.Denied, null, false, ManufacturingApiCodes.AuthorityDenied);

    private static ManufacturingApiResult<T> NotFoundResult<T>() where T : class =>
        new(ManufacturingApiStatus.NotFound, null, false, null);

    private static ManufacturingApiResult<T> Refusal<T>(ManufacturingApiResult<object> refusal) where T : class =>
        new(refusal.Status, null, false, refusal.Code, refusal.Field);

    /// <summary>A non-negative decimal in plain notation: no sign, exponent, grouping or spaces.</summary>
    [GeneratedRegex(@"^(0|[1-9][0-9]{0,17})(\.[0-9]{1,20})?$", RegexOptions.CultureInvariant)]
    private static partial Regex KilogramText();

    [GeneratedRegex(@"^[A-Z][A-Za-z]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EnumName();
}
