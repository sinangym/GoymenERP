using System.Text.Json.Serialization;
using GoymenERP.Modules.Inventory.Domain;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// The Inventory permission names this module asks the central catalogue about (INV-OPEN-1 part 2).
/// Registering a name and granting it are not this module's: an unregistered name answers 503, and the
/// grant is a human decision (decision A: one narrow authorized user, #66 5738113623 §2).
/// </summary>
public static class InventoryPermissionManifestV1
{
    /// <summary>Record — and read back — an opening count. Company-wide.</summary>
    public const string OpeningStockRecord = "inventory.opening-stock.record";

    /// <summary>Create and explicitly release a physical stock allocation. Company-wide.</summary>
    public const string PhysicalAllocationWrite = "inventory.physical-allocation.write";

    /// <summary>F017-b2 / STK-S17 spec §6: read future supply allocations; registered only, company-wide.</summary>
    public const string FutureAllocationRead = "inventory.future-allocation.read";

    /// <summary>F017-b2 / KLN-D26: create or release future allocations; registered only, company-wide.</summary>
    public const string FutureAllocationWrite = "inventory.future-allocation.write";

    /// <summary>
    /// Record one same-company label split or merge (R19, DEC-LBL-002/003). Company-wide. The literal is the
    /// owner's technical mapping, confirmed by the coordinator (technical names are not Sinan's to pick,
    /// #66/5808295853 and #66/5811361336). Who holds it is the user's decision of 2026-09-27: only a disposable
    /// R19 browser test actor in the per-run database, no real user and no seeded role; the real-user mapping
    /// stays with the persona card #66/5802952566. A separate Inventory-owned name follows #66/5806047097 by
    /// ANALOGY only: that ruling decided the STK/T11 physical-allocation command, not split/merge authority.
    /// Registration and classification (company-wide, not Critical) are the central writer's.
    /// </summary>
    public const string LabelTransformationRecord = "inventory.label-transformation.record";

    /// <summary>
    /// ST-05 / AT-037: record one physical count of one stocked label with its mandatory reason (DEC-STK-007
    /// "sebep ve yetki"). Company-wide. Recording changes no stock; a difference waits for
    /// <see cref="StockCountApprove"/>. The literal is the owner's technical mapping (technical names are not
    /// Sinan's to pick, #66/5808295853 and #66/5811361336); registration, classification and every grant are the
    /// central writer's and the user's.
    /// </summary>
    public const string StockCountRecord = "inventory.stock-count.record";

    /// <summary>
    /// ST-05 / AT-037: approve (post) or reject one recorded count difference. Company-wide. A separate name from
    /// <see cref="StockCountRecord"/> because the difference is not final without an approval (AT-037) and the
    /// adjuster and the approver may be different people (Master v3 §12.2). Registration and grants are central.
    /// </summary>
    public const string StockCountApprove = "inventory.stock-count.approve";

    /// <summary>
    /// AI-D45: disclose the moving-average purchase cost (the "maliyet görme izni"). Company-wide. Registered only; every
    /// grant is the user's. Read first by the <c>inventory.average-cost.v1</c> AI tool (CONFIDENTIAL).
    /// </summary>
    public const string AverageCostRead = "inventory.average-cost.read";

    /// <summary>
    /// ST-02 scrap write-off: record that part or all of one stocked label is scrap, with its mandatory reason.
    /// Company-wide. Recording changes no stock; the scrap waits for <see cref="StockScrapApprove"/>. The literal is
    /// the owner's technical mapping, by analogy with <see cref="StockCountRecord"/>; registration, classification
    /// and every grant are the central writer's and the user's.
    /// </summary>
    public const string StockScrapRecord = "inventory.stock-scrap.record";

    /// <summary>
    /// ST-02 scrap write-off: approve (post) or reject one recorded scrap. Company-wide. A separate name from
    /// <see cref="StockScrapRecord"/> so the recorder and the approver can be different people (fail-closed
    /// maker≠checker while the scrap approval authority is undecided). Registration and grants are central.
    /// </summary>
    public const string StockScrapApprove = "inventory.stock-scrap.approve";

    /// <summary>
    /// INV-R20: plan, dispatch and accept a same-company two-leg stock transfer. One technical write name mirrors the
    /// transfer aggregate; registration/classification and every grant remain central/user-owned.
    /// </summary>
    public const string StockTransferWrite = "inventory.stock-transfer.write";

    /// <summary>
    /// KLN-D20 (B-22b): cancel a not-yet-accepted transfer dispatch with a reverse movement. A separate name from
    /// <see cref="StockTransferWrite"/>; registration/classification and every grant remain central/user-owned.
    /// </summary>
    public const string StockTransferCancel = "inventory.stock-transfer.cancel";

    /// <summary>
    /// KLN-D24 (B-22c): approve or reject a recorded receipt excess. A separate name from <see cref="StockTransferWrite"/>
    /// so the receiver and the approver can be different people (the service also refuses self-approval).
    /// Registration/classification and every grant remain central/user-owned. KLN-D92 persona (grant-time human gate,
    /// not a grant): Stok/Depo Müdürü and Genel Müdür.
    /// </summary>
    public const string StockTransferOverageApprove = "inventory.stock-transfer.overage-approve";

    /// <summary>
    /// KLN-D23 (c) (B-22c): record a loss request with an explanation for one pending transfer label. Moves no stock.
    /// Registration/classification and every grant remain central/user-owned. KLN-D92 persona (grant-time human gate,
    /// not a grant): Depo Sorumlusu. KLN-D97: the same name renews a rejected request.
    /// </summary>
    public const string StockTransferLossRecord = "inventory.stock-transfer.loss-record";

    /// <summary>
    /// KLN-D23 (c) (B-22c): approve (write off as a transit loss) or reject one recorded loss request. A separate name
    /// from <see cref="StockTransferLossRecord"/> (the service also refuses the requester's own decision).
    /// Registration/classification and every grant remain central/user-owned. KLN-D92 persona (grant-time human gate,
    /// not a grant): Stok/Depo Müdürü and Genel Müdür.
    /// </summary>
    public const string StockTransferLossApprove = "inventory.stock-transfer.loss-approve";

    /// <summary>
    /// SAT-D304 (1) / SAT-D372: submit the manually entered unit cost of one location's uncosted opening stock of one
    /// product. Changes no cost ledger. Registration/classification and every grant remain central/user-owned.
    /// </summary>
    public const string OpeningCostSubmit = "inventory.opening-cost.submit";

    /// <summary>
    /// SAT-D304 (1) / SAT-D372: approve (open the average-cost position) or reject one submitted opening cost. A
    /// separate name from <see cref="OpeningCostSubmit"/> (the service also refuses the submitter's own decision).
    /// Registration/classification and every grant remain central/user-owned.
    /// </summary>
    public const string OpeningCostApprove = "inventory.opening-cost.approve";

    /// <summary>
    /// P2-b (YOL-D51): approve or reject one submitted opening-count batch as a whole (hazırlayan ≠ onaylayan); approval
    /// records its counts. Registration/classification and every grant remain central/user-owned.
    /// </summary>
    public const string OpeningStockApprove = "inventory.opening-stock.approve";

    /// <summary>
    /// URT-D38 (AG-042): record the receipt of a customer's own goods. Company-wide. Registration/classification and every
    /// grant remain central/user-owned.
    /// </summary>
    public const string CustomerGoodsReceiptRecord = "inventory.customer-goods-receipt.record";

    /// <summary>
    /// URT-D38 (AG-042): undo one line of a customer goods receipt by its reverse movement. A separate name from
    /// <see cref="CustomerGoodsReceiptRecord"/> so the grant can differ; no second person is required by the service.
    /// </summary>
    public const string CustomerGoodsReceiptReverse = "inventory.customer-goods-receipt.reverse";
}

/// <summary>The opening count as the client sends it: one physical count sheet of one location.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OpeningCountRequestV1(
    [property: JsonRequired] Guid CountId,
    [property: JsonRequired] Guid LocationId,
    [property: JsonRequired] DateOnly CountedOn,
    [property: JsonRequired] string SheetReference,
    [property: JsonRequired] IReadOnlyList<OpeningCountLineRequestV1> Lines,
    OpeningCountPositionContextV1? PositionContext = null);

/// <summary>Strict string converter: integer enum aliases are not part of the public contract.</summary>
public sealed class InventoryOpeningPartyKindJsonConverterV1()
    : JsonStringEnumConverter<InventoryOpeningPartyKindV1>(namingPolicy: null, allowIntegerValues: false);

/// <summary>The only party kinds the public opening contract accepts, as names rather than integer aliases.</summary>
[JsonConverter(typeof(InventoryOpeningPartyKindJsonConverterV1))]
public enum InventoryOpeningPartyKindV1
{
    Company = 1,
    Counterparty = 2,
}

/// <summary>
/// Optional physical ownership for the whole count. Absence keeps the historical Company/Company opening.
/// A Counterparty owner is accepted only with its company account; the custodian remains the context company.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OpeningCountPositionContextV1(
    [property: JsonRequired] InventoryOpeningPartyKindV1 OwnerKind,
    [property: JsonRequired] Guid OwnerId,
    Guid? OwnerCompanyPartyAccountId,
    [property: JsonRequired] InventoryOpeningPartyKindV1 CustodianKind,
    [property: JsonRequired] Guid CustodianId);

/// <summary>
/// One counted piece: its new label (id + printed code), its lot (heat/coil null = unknown), the product
/// card version the counter read (Product's stock eligibility is asked for exactly that version) and the
/// counted kilograms as a lossless decimal string.
/// </summary>
/// <param name="CostClass">URT-D128: what our own goods are, Trade, Production, SemiFinished or FinishedProduced; without it their cost waits.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OpeningCountLineRequestV1(
    [property: JsonRequired] Guid LineId,
    [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string LabelCode,
    [property: JsonRequired] Guid LotId,
    string? HeatNumber,
    string? CoilNumber,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] string ProductVersion,
    [property: JsonRequired] string QuantityKg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CostClass = null);

/// <summary>A stored opening count as read back.</summary>
public sealed record OpeningCountViewV1(
    Guid CountId,
    Guid CompanyId,
    Guid LocationId,
    DateOnly CountedOn,
    string SheetReference,
    IReadOnlyList<OpeningCountLineViewV1> Lines);

public sealed record OpeningCountLineViewV1(
    Guid LineId,
    Guid LabelId,
    string LabelCode,
    Guid LotId,
    string? HeatNumber,
    string? CoilNumber,
    Guid ProductId,
    string QuantityKg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

/// <summary>A successful record: the count, whether it was a replay, and the correlation of its first recording.</summary>
public sealed record OpeningCountResultV1(OpeningCountViewV1 Count, bool IsReplay, string OriginalCorrelationId);

/// <summary>One refused field.</summary>
public sealed record InventoryFieldIssueV1(string Field, string Code);

/// <summary>
/// A refused opening-count command: <see cref="Status"/> is the HTTP status the host answers with,
/// <see cref="Code"/> the stable problem code, <see cref="Issues"/> the per-field (per-line) reasons.
/// Nothing was written.
/// </summary>
public sealed class InventoryOpeningServiceException(int status, string code, IReadOnlyList<InventoryFieldIssueV1>? issues = null,
    bool isReplay = false, string? originalCorrelationId = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<InventoryFieldIssueV1> Issues { get; } = issues ?? [];
    public bool IsReplay { get; } = isReplay;
    public string? OriginalCorrelationId { get; } = originalCorrelationId;
}

/// <summary>
/// Configuration section <c>Inventory:OpeningCounts</c> of the single opening-count route. The route writes stock without a
/// second person's approval, so it is closed by default: <see cref="SingleEntryEnabled"/> is <c>false</c> unless the server is
/// configured otherwise, and a section that cannot be read keeps it closed. Switching it on is a separate human decision
/// (a concrete user decision, never an agent's); the approved file path (<c>opening-batches</c>) is not affected by it.
/// Gerekçe: T07=A tekil stok açılışı için değişti; karar dosyası henüz yok. The
/// new decision wants a preparer and a different approver on the single route too; until the period check and the second
/// person's approval are verified on the server the route stays closed.
/// </summary>
public sealed class InventoryOpeningCountOptions
{
    public const string SectionName = "Inventory:OpeningCounts";

    /// <summary>Whether <c>POST /api/v1/inventory/opening-counts</c> may record. Off by default; turning it on is a human gate.</summary>
    public bool SingleEntryEnabled { get; set; }
}

/// <summary>The problem codes of the opening-count routes beside the store's and the domain's own codes.</summary>
public static class InventoryOpeningCodesV1
{
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string ValidationFailed = "validation_failed";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string PermissionUnregistered = "inventory_permission_unregistered";
    public const string LocationNotFound = "inventory_location_not_found";
    public const string LocationInactive = "inventory_location_inactive";
    public const string LocationExternal = "inventory_location_external";
    public const string LocationUnavailable = "inventory_location_unavailable";
    public const string ProductIneligible = "inventory_product_ineligible";
    public const string ProductEligibilityUnavailable = "inventory_product_eligibility_unavailable";
    public const string OwnerContextInvalid = "inventory_owner_context_invalid";
    public const string OwnerAccountIneligible = "inventory_owner_account_ineligible";
    public const string OwnerAccountUnavailable = "inventory_owner_account_unavailable";
    public const string NotFound = "not_found";
    public const string ProductVersionInvalid = "product_version_invalid";
    public const string QuantityInvalid = "quantity_invalid";

    /// <summary>
    /// YOL-D268: a kg text of the shape "12.500" is refused, never read as 12.5 or 12500
    /// (<see cref="GoymenERP.BuildingBlocks.Quantities.DecimalEntryText.AmbiguousHint"/>).
    /// </summary>
    public const string QuantityAmbiguous = "quantity_ambiguous";

    /// <summary>
    /// YOL-D268: the command takes the canonical text; a decimal comma ("12,5") is refused
    /// (<see cref="GoymenERP.BuildingBlocks.Quantities.DecimalEntryText.CommandCommaHint"/>).
    /// </summary>
    public const string QuantityDecimalComma = "quantity_decimal_comma";

    /// <summary>KIM-D128 (B5): a counted piece number that is not a positive whole number.</summary>
    public const string PieceCountInvalid = "piece_count_invalid";
    /// <summary>URT-D128: not one of the four accounting classes, or given for goods that are not ours.</summary>
    public const string CostClassInvalid = "cost_class_invalid";

    /// <summary>AG-020 (KIM-D66, KIM-D128): a new label of a family counted in pieces came without its piece count.</summary>
    public const string PieceCountRequired = "piece_count_required";
    public const string IdempotencyKeyInvalid = "idempotency_key_invalid";

    /// <summary>
    /// The single-entry route (<c>POST /api/v1/inventory/opening-counts</c>) is closed by the server setting
    /// <see cref="InventoryOpeningCountOptions.SingleEntryEnabled"/> (off by default). The refusal is configuration, not record
    /// state: it is not recorded under the key and nothing is written. Opening stock goes through the approved file path.
    /// </summary>
    public const string SingleEntryDisabled = "inventory_opening_single_entry_disabled";

    /// <summary>
    /// The company's opening period (Settings, <see cref="IInventoryOpeningPeriodReaderV1"/>) is recorded as closed:
    /// no opening stock or opening cost is written. Not recorded under the key (opening the period lets the same key record).
    /// </summary>
    public const string PeriodClosed = "inventory_opening_period_closed";

    /// <summary>
    /// The opening period could not be read, or no period is recorded in Settings ("Dönem kaydı girilmemiş"), as Finance
    /// answers it (fail-closed): nothing is written; answered 503.
    /// </summary>
    public const string PeriodUnavailable = "inventory_opening_period_unavailable";

    /// <summary>
    /// The CLOSED problem codes of the record route, per HTTP status (the OpenAPI lists exactly these). The
    /// service answers nothing outside them: an unmapped store or domain code is an internal fault (500), never
    /// a guessed 4xx. 401/403/404/503 are answered by the host as platform problems; their codes are listed for
    /// the logs and the tests.
    /// </summary>
    public static IReadOnlySet<string> Status400Codes { get; } = Set(ValidationFailed);

    public static IReadOnlySet<string> Status409Codes { get; } = Set(IdempotencyConflict, InventoryStoreCodes.ConcurrentChange,
        InventoryStoreCodes.OpeningConflict, InventoryStoreCodes.LabelConflict, InventoryStoreCodes.LabelCodeTaken,
        InventoryStoreCodes.LotConflict, InventoryRuleCodes.LabelAlreadyInStock, InventoryStoreCodes.DuplicateSource,
        InventoryStoreCodes.MovementIdConflict, SingleEntryDisabled, PeriodClosed);

    public static IReadOnlySet<string> Status422Codes { get; } = Set(LocationNotFound, LocationInactive, LocationExternal,
        ProductIneligible, OwnerAccountIneligible);

    public static IReadOnlySet<string> Status503Codes { get; } = Set(PermissionUnregistered, LocationUnavailable, PeriodUnavailable,
        ProductEligibilityUnavailable, OwnerAccountUnavailable, InventoryScaleCodes.ProfileUnusable, "settings_provider_unavailable",
        "settings_unit_profile_not_found", "settings_profile_invalid", "settings_access_denied", "settings_decimal_invalid",
        "settings_decimal_scale_exceeded");

    /// <summary>
    /// The codes of a 400's <c>errors[]</c>. The per-line Product codes of a 422 (<c>lines[i].*</c>) are
    /// Product's own and not listed here.
    /// </summary>
    public static IReadOnlySet<string> IssueCodes { get; } = Set(IdempotencyKeyInvalid, InventoryStoreCodes.ValueDoesNotFit,
        InventoryRuleCodes.InvalidOpeningCount, ProductVersionInvalid, QuantityInvalid, QuantityAmbiguous, QuantityDecimalComma,
        OwnerContextInvalid,
        InventoryRuleCodes.QuantityNotPositive,
        InventoryRuleCodes.KilogramPrecisionExceeded, InventoryScaleCodes.ScaleExceeded, InventoryRuleCodes.LabelCompanyMismatch,
        InventoryRuleCodes.MissingReference, InventoryRuleCodes.InvalidLabelOperation);

    private static IReadOnlySet<string> Set(params string[] codes) => codes.ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// What Organization says about one location of the company, read by the host's adapter through Organization's
/// company-scoped module read — never a user-authorized read, so a caller's missing Organization grant cannot look
/// like a missing location. Only <see cref="Active"/> is opened; every other answer is refused with its own code.
/// Inactive is the location's OWN state (no site cascade is decided anywhere). When several apply, the adapter
/// answers the first of <see cref="NotFound"/>, <see cref="External"/>, <see cref="Inactive"/>: what the place is
/// before its state, since reactivating an external location would not open it (T07 = A: the company's own location).
/// </summary>
public enum InventoryLocationStatus
{
    NotFound = 0,
    Active = 1,
    Inactive = 2,

    /// <summary>
    /// An external location (a supplier's or fason party's yard; Organization's <c>IsExternal</c>,
    /// SINAN_KARARLARI_2026-08-31 §3): its custodian is another party, so an opening — whose owner and custodian
    /// are the company itself — is not recorded there (DEC-STK-001).
    /// </summary>
    External = 3,
}

/// <summary>
/// The location port of the opening command: the current state of one location of the company, as
/// Organization holds it now. An implementation that cannot answer throws; it never guesses "active".
/// </summary>
public interface IInventoryLocationStatusPort
{
    Task<InventoryLocationStatus> ReadAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken);
}

/// <summary>
/// Product's stock answer for one counted product at one card version and date. <c>TracksPieces</c> (AG-020; KIM-D66, KIM-D128):
/// the product's family is counted in kilograms and pieces, so a new label of it is refused without its piece count.
/// </summary>
public sealed record InventoryProductStockAnswer(bool IsEligible, IReadOnlyList<InventoryFieldIssueV1> Issues,
    string? ProductCode = null, string? ProductName = null, bool TracksPieces = false);

/// <summary>
/// The product port of the opening command: whether a product, at the card version the counter read, may
/// be stocked on the counted-on date (Product's <c>IProductStockEligibilityV1</c> through the host's
/// adapter). Unavailable owners throw <see cref="InventoryOpeningServiceException"/> 503; a refused
/// product is an answer, never an exception.
/// </summary>
public interface IInventoryProductStockPort
{
    Task<InventoryProductStockAnswer> EvaluateAsync(Guid productId, string productVersion, DateOnly effectiveOn,
        CancellationToken cancellationToken);
}

public enum InventoryOpeningOwnerAccountOutcomeV1
{
    Unavailable = 0,
    Denied = 1,
    NotFound = 2,
    Found = 3,
}

public sealed record InventoryOpeningOwnerAccountV1(
    Guid PartyId,
    Guid CompanyPartyAccountId,
    Guid CompanyId,
    bool PartyIsActive,
    bool AccountIsActive,
    bool HasCustomerRole,
    string PartyVersion,
    string AccountVersion,
    bool HasSupplierRole = false);

public sealed record InventoryOpeningOwnerAccountAnswerV1(
    InventoryOpeningOwnerAccountOutcomeV1 Outcome,
    InventoryOpeningOwnerAccountV1? Account);

/// <summary>Inventory-owned validation seam; the API host adapts the existing authorized Counterparty source.</summary>
public interface IInventoryOpeningOwnerAccountPortV1
{
    Task<InventoryOpeningOwnerAccountAnswerV1> GetAuthorizedAsync(
        Guid partyId,
        Guid companyPartyAccountId,
        CancellationToken cancellationToken);
}

/// <summary>The opening-count command surface (INV-OPEN-1 part 2).</summary>
public interface IInventoryOpeningCommandService
{
    /// <summary>Records an opening count under ADR-011 (Idempotency-Key). Throws <see cref="InventoryOpeningServiceException"/> on refusal.</summary>
    Task<OpeningCountResultV1> RecordAsync(OpeningCountRequestV1 request, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken);

    /// <summary>A stored count of the company, or 404 <see cref="InventoryOpeningCodesV1.NotFound"/>.</summary>
    Task<OpeningCountViewV1> ReadAsync(Guid countId, CancellationToken cancellationToken);
}
