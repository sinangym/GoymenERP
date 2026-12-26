using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// Who asked, under which permission and in which conversation — the ADR-009 audit envelope of one
/// draft write, the same shape Inventory and Accounting use. Every value comes from the caller's
/// server-side context (the HTTP slice); this module never makes one up. The company is not here:
/// it is always the server-resolved company context, and a draft of any other company is refused.
/// <see cref="IdempotencyKey"/> is the client's <c>Idempotency-Key</c> (R3): with
/// <see cref="SalesDraftRequestHash"/> it is the replay identity of a create.
/// </summary>
public sealed record SalesDraftWriteEnvelope(
    string ActorId,
    string PermissionCode,
    IReadOnlyCollection<string> RoleCodes,
    string CorrelationId,
    string? CausationId,
    string IdempotencyKey,
    string SourceChannel,
    string? ClientIpAddress = null,
    string? UserAgent = null);

/// <summary>What a draft write did: a new record (201), or the same accepted attempt again with no second effect (200, replay).</summary>
public enum SalesDraftWriteOutcome
{
    Recorded = 1,
    Replayed = 2,
}

/// <summary>The versioned command names the Sales attempt record is keyed by (ADR-011 §2).</summary>
public static class SalesDraftCommands
{
    /// <summary>The create of an order draft (#257 POST /api/v1/sales/drafts).</summary>
    public const string CreateV1 = "sales.order-draft.create.v1";

    /// <summary>SALES-A1: POST /api/v1/sales/drafts/{id}/submission — Preparing/Rejected → PendingApproval.</summary>
    public const string SubmitV1 = "sales.order-draft.submit.v1";

    /// <summary>SALES-A1: POST /api/v1/sales/drafts/{id}/approval — PendingApproval → Approved.</summary>
    public const string ApproveV1 = "sales.order-draft.approve.v1";

    /// <summary>SALES-A1: POST /api/v1/sales/drafts/{id}/rejection — PendingApproval → Rejected.</summary>
    public const string RejectV1 = "sales.order-draft.reject.v1";

    /// <summary>Q9: POST /api/v1/sales/drafts/{id}/customer-acceptance.</summary>
    public const string RecordCustomerAcceptanceV1 = "sales.order-draft.customer-acceptance.record.v1";

    /// <summary>SAT-D115: POST /api/v1/sales/drafts/{id}/customer-rejection — the customer rejected the current approved revision.</summary>
    public const string RecordCustomerRejectionV1 = "sales.order-draft.customer-rejection.record.v1";

    /// <summary>K3 Head B: POST /api/v1/sales/drafts/{id}/commercial-revision — the commercial fields of every line replaced; an approved draft is archived and advances a revision.</summary>
    public const string ReviseCommercialV1 = "sales.order-draft.revise-commercial.v1";
    public const string ReviseSubcontractTaxV1 = "sales.order-draft.subcontract-tax-revise.v1";

    /// <summary>Reasoned maker-checker approval of every current below-floor commercial snapshot.</summary>
    public const string ApprovePriceFloorExceptionsV1 = "sales.order-draft.approve-price-floor-exceptions.v1";

    /// <summary>SAT-D2 / API-12: reasoned maker-checker approval of every current over-limit discount (POST …/{id}/discount-exception-approval).</summary>
    public const string ApproveDiscountExceptionsV1 = "sales.order-draft.approve-discount-exceptions.v1";

    /// <summary>D2 (Sinan 5749046401): POST /api/v1/sales/drafts/{id}/withdrawal — Preparing/PendingApproval/Rejected → Withdrawn (terminal; nothing deleted).</summary>
    public const string WithdrawV1 = "sales.order-draft.withdraw.v1";

    /// <summary>
    /// C9: POST /api/v1/sales/drafts/{id}/revision-withdrawal — the preparer withdraws their own pending
    /// revision of an approved order; the last approved content comes back Approved (the revision counter is not moved back).
    /// </summary>
    public const string WithdrawRevisionV1 = "sales.order-draft.revision-withdraw.v1";

    /// <summary>DEC-SAL-003: the delivery-schedule update (dates only, no re-approval, audited).</summary>
    public const string RescheduleDeliveryV1 = "sales.order-draft.reschedule-delivery.v1";

    /// <summary>DEC-SAL-002: POST /api/v1/sales/drafts/{id}/quantity-revision — the ordered quantity of every line replaced with a reason; an approved draft is archived and advances a revision.</summary>
    public const string ReviseQuantityV1 = "sales.order-draft.revise-quantity.v1";

    /// <summary>
    /// SAT-D167 (EK24): POST /api/v1/sales/drafts/{id}/line-revision — lines added, unshipped lines removed (passive) or given another
    /// product (a removal replaced by an added line), with a reason; an approved draft is archived and advances a revision.
    /// </summary>
    public const string ReviseLinesV1 = "sales.order-draft.revise-lines.v1";

    /// <summary>API-04 (DEC-SAL-002, DEC-SAL-008): POST /api/v1/sales/drafts/{id}/header-revision — the header (customer, currency, due terms, sales owner, delivery references) replaced with a reason; an approved draft is archived and advances a revision.</summary>
    public const string ReviseHeaderV1 = "sales.order-draft.revise-header.v1";

    /// <summary>DEC-SAL-005: POST /api/v1/sales/drafts/{id}/cancellation — an approved order's lifecycle Draft → Cancelled after its impact preview.</summary>
    public const string CancelV1 = "sales.order-draft.cancel.v1";

    /// <summary>No 30 / SAT-D12: POST /api/v1/sales/drafts/{id}/force-close — an approved order's lifecycle Draft → Closed after its impact preview.</summary>
    public const string ForceCloseV1 = "sales.order-draft.force-close.v1";

    /// <summary>SAT-D32: POST /api/v1/sales/drafts/{id}/close — a "kapanmaya hazır" order's lifecycle Draft → Closed on the user's action (no reason).</summary>
    public const string CloseV1 = "sales.order-draft.close.v1";

    /// <summary>SAT-D538: POST /api/v1/sales/drafts/{id}/cash-conversion — an approved credit order converted to cash for its not yet shipped part (reason required, no way back).</summary>
    public const string ConvertToCashV1 = "sales.order-draft.convert-to-cash.v1";

    /// <summary>SAT-D30 / SAT-D213: POST /api/v1/sales/drafts/{id}/over-delivery-approval — one line's approval-band over-delivery approved at its shipped total.</summary>
    public const string ApproveOverDeliveryV1 = "sales.order-draft.approve-over-delivery.v1";

    /// <summary>SAT-D17 / SAT-D168: closing one order line with a shortfall (append-only, one version step).</summary>
    public const string CloseLineV1 = "sales.order-draft.close-line.v1";

    /// <summary>SAT-D252..SAT-D255 / API-11: POST /api/v1/sales/drafts/{id}/source-plan — the listed lines' source plan recorded (append-only, one version step, no revision).</summary>
    public const string RecordSourcePlanV1 = "sales.order-draft.record-source-plan.v1";

    /// <summary>Partial delivery: POST /api/v1/sales/drafts/{id}/remainder-changes — a remainder cancel/revise is requested (nothing on the line moves).</summary>
    public const string RequestRemainderChangeV1 = "sales.order-draft.request-remainder-change.v1";

    /// <summary>Partial delivery: POST …/remainder-changes/{changeNo}/approval — the pending change is applied on the floor read afresh.</summary>
    public const string ApproveRemainderChangeV1 = "sales.order-draft.approve-remainder-change.v1";

    /// <summary>Partial delivery: POST …/remainder-changes/{changeNo}/rejection — the pending change is closed; nothing changes.</summary>
    public const string RejectRemainderChangeV1 = "sales.order-draft.reject-remainder-change.v1";

    public static bool IsRemainderCommand(string commandName) =>
        commandName is RequestRemainderChangeV1 or ApproveRemainderChangeV1 or RejectRemainderChangeV1;

    public static bool IsStateCommand(string commandName) =>
        commandName is SubmitV1 or ApproveV1 or RejectV1 or WithdrawV1 or RecordCustomerAcceptanceV1 or RecordCustomerRejectionV1;
}

/// <summary>The stable refusal codes of the Sales draft store, beside the domain's own rule codes.</summary>
public static class SalesDraftStoreCodes
{
    /// <summary>The draft's company is not the server-resolved company context (or there is none).</summary>
    public const string CompanyContextMismatch = "sales_company_context_mismatch";

    /// <summary>
    /// The same idempotency key was offered again with another request content OR by another actor
    /// (#257: 409 same-key different-payload; ADR-011 §3). One code for both, as the platform
    /// Idempotency module's single Conflict kind: the answer must not disclose that the key exists
    /// for someone else, nor anything of the stored result.
    /// </summary>
    public const string SameKeyPayloadMismatch = "sales_same_key_payload_mismatch";

    /// <summary>Another write took the same key, draft id or document number first; nothing of this write was stored, the same request may be retried.</summary>
    public const string ConcurrentChange = "sales_concurrent_change";

    /// <summary>YOL-D259: an old order line of this order is already bound to another open (not cancelled) order of the company.</summary>
    public const string LegacyOrderLineTaken = "sales_legacy_order_line_taken";

    /// <summary>A text does not fit its stored column; it is refused, never cut.</summary>
    public const string ValueDoesNotFit = "sales_value_does_not_fit";

    /// <summary>The list cursor is not this company's, not this ordering's, or malformed (#257: 400).</summary>
    public const string InvalidCursor = "sales_invalid_cursor";

    /// <summary>
    /// The write's own audit record could not be built (an internal envelope fault, never the caller's input); nothing was
    /// stored. Mapped like any other store failure (503), never to a field-less 400.
    /// </summary>
    public const string AuditRecordInvalid = "sales_audit_record_invalid";
}

/// <summary>A stored draft could not be written or read; <see cref="Code"/> says why. Nothing was stored.</summary>
public sealed class SalesDraftStoreException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
}

/// <summary>The stored draft, whether this call recorded it or found the same attempt already recorded, and the correlation of the first attempt.</summary>
public sealed record SalesDraftStoreResult(SalesOrderDraft Draft, SalesDraftWriteOutcome Outcome, string OriginalCorrelationId);

/// <summary>
/// A terminal refusal of a create (ADR-011 §7: the authorized <c>VersionConflict</c> / <c>NotFound</c>
/// kind), recorded under the attempt key so that the same key always answers the same result. The
/// status, the code and the field errors are exactly what the first attempt was answered.
/// </summary>
public sealed record SalesDraftTerminalRefusal(int Status, string Code, IReadOnlyList<SalesDraftFieldError> Errors);

/// <summary>What the attempt key already holds: the stored draft, or the recorded terminal refusal — never both.</summary>
public sealed record SalesDraftReplayResult(SalesOrderDraftDetailView Visible, SalesOrderDraftDetailView Withheld);

public sealed record SalesDraftReplay(SalesOrderDraft? Draft, SalesDraftTerminalRefusal? Refusal, string OriginalCorrelationId,
    SalesDraftReplayResult? Result = null);

/// <summary>One page of the company's drafts, newest first (createdAtUtc desc, id desc); <see cref="NextCursor"/> null is the end (#257).</summary>
public sealed record SalesDraftPage(IReadOnlyList<SalesOrderDraft> Items, string? NextCursor);

/// <summary>
/// The audit facts of one internal-approval command (SALES-A1, ADR-009): the versioned event type
/// (<c>sales.order-draft.submitted.v1</c> / <c>approved.v1</c> / <c>rejected.v1</c>), the audit
/// operation and the user-facing reason. Written by the store in the same save as the draft's
/// state, with the entity version before and after.
/// </summary>
public sealed record SalesDraftStateAudit(string EventType, string Operation, string Reason);

/// <summary>
/// What the store did for a state command: the draft after the transition (or the same stored
/// result again, <see cref="SalesDraftWriteOutcome.Replayed"/>) and the correlation of the attempt
/// that first recorded it. A replay answers the draft as it is NOW (the persisted record), marked
/// as a replay with its first correlation — the Counterparty / Manufacturing pattern.
/// </summary>
public sealed record SalesDraftStateResult(SalesOrderDraft Draft, SalesDraftWriteOutcome Outcome, string OriginalCorrelationId,
    SalesDraftReplayResult? Result = null);

/// <summary>
/// The persistent draft store of the server-resolved company (SALES-P2 implements it; SALES-P1
/// only declares it). One call is one save: the header, the lines with their owner snapshots, the
/// delivery slices, the attempt record and the audit event commit together or not at all.
/// <list type="bullet">
/// <item><b>Replay (ADR-011, R3):</b> (company, <see cref="SalesDraftCommands.CreateV1"/>, uppercase
/// SHA-256 of the trimmed idempotency key) is the attempt identity; the raw key is never stored. The
/// same key with the same <see cref="SalesDraftRequestHash"/> and the same actor answers the first
/// stored draft with <see cref="SalesDraftWriteOutcome.Replayed"/> and the original correlation;
/// another hash or another actor is <see cref="SalesDraftStoreCodes.SameKeyPayloadMismatch"/> — one
/// definite 409 that discloses nothing of the stored result nor that the key exists for someone else.
/// Authority is checked by the caller before the replay is read. A key of
/// another company is invisible: a company change is not a rollback (R3).</item>
/// <item><b>Document number:</b> assigned by the store on first commit through
/// <paramref name="build"/>, company-scoped and technical; not an official document (Ö8); no
/// gap-free guarantee is given.</item>
/// <item><b>Fail-closed:</b> the caller obtains every owner snapshot (Product eligibility, Settings
/// unit and money profiles, Cari account) BEFORE building the draft; a missing one is that
/// owner's refusal, never a stored draft. Today the approved Settings provider answers Unavailable
/// for money, so no real draft can be stored until it does.</item>
/// </list>
/// </summary>
public interface ISalesOrderDraftStore
{
    /// <summary>
    /// Stores a new draft, or answers the same attempt already stored. <paramref name="build"/>
    /// receives the document number the store assigns and returns the complete draft (it must be
    /// storable: at least one line).
    /// </summary>
    Task<SalesDraftStoreResult> StoreDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        Func<string, SalesOrderDraft> build, CancellationToken cancellationToken = default);

    /// <summary>
    /// ADR-011 §4/§7: what the attempt key already holds for this actor and content — the stored
    /// draft or the recorded terminal refusal — or null when the key is new. The same key with another
    /// content or another actor is <see cref="SalesDraftStoreCodes.SameKeyPayloadMismatch"/>. The
    /// caller checks authority before calling (§5) and reads no owner when a replay is found.
    /// <paramref name="commandName"/> is the attempt identity's command (<see cref="SalesDraftCommands"/>);
    /// the create by default.
    /// </summary>
    Task<SalesDraftReplay?> FindReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken = default, string commandName = SalesDraftCommands.CreateV1);

    /// <summary>
    /// ADR-011 §7: records a terminal refusal under the attempt key, so a retry with the same key,
    /// content and actor answers the same refusal instead of asking the owners again. A key already
    /// holding an attempt is <see cref="SalesDraftStoreCodes.ConcurrentChange"/> (the retry replays it).
    /// <paramref name="draftId"/> identifies the existing draft for a mutation refusal; create-time
    /// refusals leave it null.
    /// </summary>
    Task RecordRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, SalesDraftTerminalRefusal refusal,
        CancellationToken cancellationToken = default, string commandName = SalesDraftCommands.CreateV1, Guid? draftId = null);

    /// <summary>
    /// SALES-A1: one internal-approval transition of the company's stored draft in ONE save — the
    /// draft's approval state, facts and version, the attempt record under
    /// (<paramref name="commandName"/>, key hash) and the audit event commit together or not at all.
    /// The caller has already measured its authority; <paramref name="mutate"/> is the domain
    /// transition (it names the expected version and throws the rule refusal — the caller records
    /// terminal refusals itself, ADR-011 §7). Another company's draft, or none, is null (never 403).
    /// A same-key attempt already stored answers <see cref="SalesDraftWriteOutcome.Replayed"/> with the
    /// draft as it is now; another content or actor is <see cref="SalesDraftStoreCodes.SameKeyPayloadMismatch"/>;
    /// a lost race (attempt key, draft version) is <see cref="SalesDraftStoreCodes.ConcurrentChange"/>
    /// with nothing stored. F-018 / plan S1: a non-null <paramref name="riskWarning"/> appends the order's limit warning and its
    /// audit event (<see cref="SalesOrderRiskWarnings.RecordedEventType"/>, no amount) in the SAME save; a replay writes none.
    /// </summary>
    Task<SalesDraftStateResult?> UpdateDraftStateAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null);

    /// <summary>Native Approve/Reject with the caller's real fresh permission/persona fence on the restored draft,
    /// after owner reads before staging, and after Save before the store-owned transaction commits. An optional
    /// owner participant joins that SAME transaction. Unsupported stores fail closed; legacy commands are unchanged.</summary>
    Task<SalesDraftStateResult?> UpdateDraftDecisionWithFenceAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> freshDecisionFence,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null) =>
        throw new SalesDraftStoreException(SalesDraftProblemCodesV1.OwnerReferenceUnavailable, "Guarded decision is not supported.");

    /// <summary>KLN-D105: validates the domain transition first, then calls the owner participant inside this store's
    /// SQL transaction before the single save/commit. The old customer-accepted revision is captured before the transition
    /// replaces its acceptance fact. A refusal rolls back owner writes and leaves Sales unchanged; replay calls no participant.
    /// Unsupported stores fail closed. The callback runs before EF rows/audit/attempts are staged.</summary>
    Task<SalesDraftStateResult?> UpdateDraftStateWithTransactionAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate,
        SalesDraftStateAudit audit,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task> withinTransaction,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null) =>
        throw new SalesFutureAllocationReleaseException(503, "service_unavailable", terminal: false);

    /// <summary>
    /// WP13 / SAT-D471: the customer acceptance transition (only <see cref="SalesDraftCommands.RecordCustomerAcceptanceV1"/>) with the
    /// owner's own rows of the same act staged by <paramref name="stage"/> into the SAME save (and, with
    /// <paramref name="withinTransaction"/>, the same SQL transaction): the signed approval record is written together with the
    /// acceptance or not at all. <paramref name="stage"/> runs after the domain transition and the participant, before the save; a
    /// replayed acceptance key stages nothing. Not supported by a store without it (503, fail-closed).
    /// </summary>
    Task<SalesDraftStateResult?> UpdateDraftStateStagedAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction,
        Func<SalesOrderDraft, DateTimeOffset, CancellationToken, Task> stage, CancellationToken cancellationToken = default) =>
        throw new SalesDraftStoreException(SalesDraftProblemCodesV1.OwnerReferenceUnavailable, "Staged acceptance is not supported.");

    /// <summary>
    /// B2c-3: the quantity of each service order line among <paramref name="salesOrderLineIds"/> on ACTIVE invoice lines of this
    /// company — what an order close or cancel keeps as invoiced (the rest is closed). Absent lines hold nothing.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> FindActiveServiceInvoicedQuantitiesAsync(IReadOnlyCollection<Guid> salesOrderLineIds,
        CancellationToken cancellationToken = default) =>
        throw new SalesDraftStoreException(SalesDraftProblemCodesV1.OwnerReferenceUnavailable, "Service line invoicing is not supported.");

    /// <summary>
    /// B2c-3 (review P2-1): this company's open (neither cancelled nor closed) orders of <paramref name="companyAccountId"/> whose
    /// invoicing gate can be open (internally approved, or rejected with an approved archive), that are not subcontract (fason) orders and that hold at least
    /// one active service (HZM) line SQL cannot call fully invoiced (active invoiced sum below its current quantity, or an archived
    /// revision whose quantity text SQL does not compare) — newest first (created, id), at most <paramref name="limit"/>, after
    /// the opaque <paramref name="cursor"/> of the previous page (bound to the company and the account); <c>NextCursor</c> reaches
    /// the rest. The caller decides the gate, the basis revision and what is left to invoice.
    /// </summary>
    Task<SalesServiceLineOrderPage> ListServiceLineOrdersAsync(Guid companyAccountId, int limit, string? cursor, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        throw new SalesDraftStoreException(SalesDraftProblemCodesV1.OwnerReferenceUnavailable, "Service line orders are not supported.");

    /// <summary>
    /// F-018 / plan S1: the limit warnings recorded on the company's draft, newest first and at most
    /// <see cref="SalesDraftRiskWarningsApiV1.MaximumListed"/> + 1 (so the caller knows whether more exist; append-only, no
    /// amount). Another company's draft, or none, is null (never 403).
    /// </summary>
    Task<IReadOnlyList<SalesOrderRiskWarningRecord>?> ListDraftRiskWarningsAsync(Guid draftId, CancellationToken cancellationToken = default);

    /// <summary>The company's stored draft, or null (another company's draft is null too, never 403).</summary>
    /// <summary>
    /// K3 Head B: the commercial revision, one save — the same key rules as a state command (§3/§4/§7/§8);
    /// <paramref name="mutate"/> is the domain's <c>ReviseCommercial</c> and returns the archived approved
    /// snapshot when one was made. The store writes that snapshot's rows, the header (revision, approval
    /// axis, version) and every line's commercial columns together with the attempt record and the audit
    /// event, or nothing at all. <paramref name="beforeWrite"/> revalidates the caller's narrow
    /// authority after every awaited store read and before any domain, attempt or audit mutation.
    /// The command name must be <see cref="SalesDraftCommands.ReviseCommercialV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> ReviseDraftCommercialAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, SalesDraftReplayResult?>? replayResult = null);

    /// <summary>
    /// DEC-SAL-003: the delivery-schedule update, one save. The same key rules as a state command; the domain decides
    /// (expected version, state, every line and slice, the no-change refusal) and returns the recorded schedule, which
    /// is APPENDED (schedule rows) beside the header's version, the attempt record and the audit event with the dates
    /// before and after — or nothing at all. No existing line or slice row changes. <paramref name="beforeWrite"/> is
    /// the caller's last fence, run after the draft is read and before the mutation.
    /// </summary>
    Task<SalesDraftStateResult?> RescheduleDeliveryAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, DeliveryScheduleSnapshot> mutate, SalesDraftStateAudit audit,
        Func<CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default);

    /// <summary>
    /// DEC-SAL-005: the cancellation of an approved order, one save. The same key rules as a state command (§3/§4/§7/§8);
    /// <paramref name="beforeWrite"/> receives the draft as read (tracked header) and is the caller's last word before the
    /// mutation — its fences and the impact preview read afresh from the owners, answered as the snapshot to keep; any
    /// refusal it throws leaves nothing written. <paramref name="mutate"/> is the domain's <c>Cancel</c>. The store APPENDS the
    /// cancellation row (who, when, why, the revision, the version produced, the impact the user confirmed) and moves the
    /// header's lifecycle state and version together with the attempt record and the audit event — or nothing at all. No
    /// line, revision, schedule or approval column changes. The command name must be <see cref="SalesDraftCommands.CancelV1"/>.
    /// X1 (KLN-D28): when <paramref name="withinTransaction"/> is given, the store opens ONE transaction on its own connection after
    /// <paramref name="beforeWrite"/>, runs it (the owners' work that must commit with the cancellation, e.g. the release of the
    /// lines' future supply allocations), then the mutation and the save, and commits; any refusal rolls everything back. A store
    /// that cannot open such a transaction refuses (fail-closed) rather than cancelling without it.
    /// </summary>
    Task<SalesDraftStateResult?> CancelDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, CancellationImpactSnapshot, DateTimeOffset, CancellationFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task<CancellationImpactSnapshot>> beforeWrite,
        Func<SalesOrderDraft, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// No 30 / SAT-D12: the force-closure of an approved order, one save — the cancellation's key rules and shape (§3/§4/§7/§8).
    /// <paramref name="beforeWrite"/> receives the draft as read (tracked header) and is the caller's last word before the
    /// mutation — its fences, the domain's own preconditions and the impact read afresh from the owners, answered as the plan to
    /// keep (the confirmed impact and every line's shipped total); any refusal it throws leaves nothing written.
    /// <paramref name="mutate"/> is the domain's <c>ForceClose</c>. The store APPENDS the closure row (who, when, why, the
    /// revision, the version produced, the impact the user confirmed, every line's closed remainder) and moves the header's
    /// lifecycle state and version together with the attempt record and the audit event — or nothing at all. No line, revision,
    /// schedule or approval column changes. The command name must be <see cref="SalesDraftCommands.ForceCloseV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> ForceCloseDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, SalesForceClosurePlan, DateTimeOffset, ForceClosureFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task<SalesForceClosurePlan>> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, CancellationToken, Task>? withinTransaction = null);

    /// <summary>
    /// A11 (all three closures): <c>withinTransaction</c>, when given, runs after <c>beforeWrite</c> inside the command's own SQL
    /// transaction (opened only then) and stages the bound-share release with the decision's single save.
    /// SAT-D32: the user closure of a "kapanmaya hazır" order, one save — the force-closure's key rules and shape.
    /// <paramref name="beforeWrite"/> receives the draft as read (tracked header) and is the caller's last word before the
    /// mutation — its fences, the domain's own preconditions and the readiness recomputed from the owners; any refusal it throws
    /// leaves nothing written. <paramref name="mutate"/> is the domain's <c>CloseByUser</c>. The store APPENDS the user-closure
    /// row (who, when, the revision, the version produced) and moves the header's lifecycle state and version together with the
    /// attempt record and the audit event — or nothing at all. No line, revision, schedule or approval column changes. The
    /// command name must be <see cref="SalesDraftCommands.CloseV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> CloseDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, UserClosureFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, CancellationToken, Task>? withinTransaction = null);

    /// <summary>
    /// SAT-D538: converts an approved order to cash in one save — the conversion row (who, when, why, the revision, the version
    /// produced), the header's version, the attempt record and the audit event — or nothing at all. No line, revision, schedule,
    /// lifecycle or approval column changes. <paramref name="beforeWrite"/> runs the caller's fences, the domain's preconditions
    /// and the vehicle reading on the draft as read. The command name must be <see cref="SalesDraftCommands.ConvertToCashV1"/>.
    /// inceleme: a relational store opens the save's transaction FIRST and hands it to <paramref name="lockLines"/> (the
    /// F-017 sales order line locks of every line) before <paramref name="beforeWrite"/>, so the vehicle reading and the save
    /// are serialized with any path that takes the same line locks.
    /// </summary>
    Task<SalesDraftStateResult?> ConvertDraftToCashAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, CashConversionFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<System.Data.Common.DbConnection, System.Data.Common.DbTransaction, SalesOrderDraft, CancellationToken, Task>? lockLines = null);

    /// <summary>
    /// SAT-D30 / SAT-D213: one line's over-delivery approval, one save — the force-closure's key rules and shape (§3/§4/§7/§8).
    /// <paramref name="beforeWrite"/> receives the draft as read (tracked header) and is the caller's last word before the
    /// mutation — its fences, the domain's own preconditions, the shipped total and its shippers read afresh from the delivery
    /// owner and the line judged with the Settings tolerance, answered as the input to keep; any refusal it throws leaves nothing
    /// written. <paramref name="mutate"/> is the domain's <c>ApproveOverDelivery</c>. The store APPENDS the approval row (line,
    /// number, basis, measured quantity, approved shipped total, who, when, the version produced) and moves the header's version
    /// together with the attempt record and the audit event — or nothing at all. No line, revision, schedule, lifecycle or approval
    /// column changes. The command name must be <see cref="SalesDraftCommands.ApproveOverDeliveryV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> ApproveOverDeliveryAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, OverDeliveryApprovalInput, DateTimeOffset, OverDeliveryApprovalFacts> mutate,
        SalesDraftStateAudit audit, Func<SalesOrderDraft, CancellationToken, Task<OverDeliveryApprovalInput>> beforeWrite,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D17: one line's closure with a shortfall, one save — the over-delivery approval's key rules and shape.
    /// <paramref name="beforeWrite"/> receives the draft as read and is the caller's last word before the mutation (fences, the
    /// domain's own preconditions, the shipped total and its shippers read afresh from the delivery owner, the line judged as a
    /// closed line with the Settings tolerance), answered as the input to keep; any refusal it throws leaves nothing written.
    /// <paramref name="mutate"/> is the domain's <c>CloseLine</c>. The store APPENDS the closure row and moves the header's version
    /// together with the attempt record and the audit event — or nothing at all. No line, revision, schedule, lifecycle or approval
    /// column changes. The command name must be <see cref="SalesDraftCommands.CloseLineV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> CloseLineAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, LineClosureInput, DateTimeOffset, LineClosureFacts> mutate,
        SalesDraftStateAudit audit, Func<SalesOrderDraft, CancellationToken, Task<LineClosureInput>> beforeWrite,
        CancellationToken cancellationToken = default, Func<SalesOrderDraft, CancellationToken, Task>? withinTransaction = null);

    /// <summary>
    /// DEC-SAL-002: the quantity revision, one save — the commercial revision's key rules and shape (§3/§4/§7/§8).
    /// <paramref name="beforeWrite"/> receives the draft as read (tracked header and lines) and is the caller's last word before
    /// the mutation — its fences, the domain's own preconditions and the owners' links read afresh; any refusal it throws
    /// leaves nothing written. <paramref name="mutate"/> is the domain's <c>ReviseQuantities</c> and returns the archived
    /// approved snapshot (with its reason) when one was made. The store writes that snapshot's rows, the header (revision,
    /// approval axis, version) and every line's quantity columns together with the attempt record and the audit event, or
    /// nothing at all. No slice, schedule or commercial column changes. The command name must be
    /// <see cref="SalesDraftCommands.ReviseQuantityV1"/>.
    /// </summary>
    Task<SalesDraftStateResult?> ReviseDraftQuantityAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D167 (EK24): the line revision, one save — the quantity revision's key rules and shape (§3/§4/§7/§8). <paramref name="mutate"/>
    /// is the domain's <c>ReviseLines</c>; the store writes the archived snapshot's rows, the header axis, the removed lines'
    /// passivation and the added lines' rows, with the attempt and the audit, or nothing. No existing line value changes (checked).
    /// The command name must be <see cref="SalesDraftCommands.ReviseLinesV1"/>. (A default body refuses for older test doubles.)
    /// </summary>
    Task<SalesDraftStateResult?> ReviseDraftLinesAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu taslak deposu satır revizyonunu desteklemiyor.");

    /// <summary>
    /// API-04: the header revision, one save — the quantity revision's key rules and shape (§3/§4/§7/§8). <paramref name="beforeWrite"/>
    /// receives the draft as read and is the caller's last word before the mutation (fences, the domain's own preconditions, the
    /// owners read afresh) and returns what the mutation needs (e.g. the new currency's money profile); any refusal it throws
    /// leaves nothing written. <paramref name="mutate"/> is the domain's <c>ReviseHeader</c> and returns the archived approved
    /// snapshot (with its reason and header) when one was made. (A default body refuses for stores that predate API-04: test doubles only.) The store writes that snapshot's rows, the header's revision /
    /// approval axis / version and its revisable columns (customer, currency + money profile, delivery references, sales owner,
    /// due terms) together with the attempt record and the audit event, or nothing at all. No line, slice or schedule column
    /// changes. The command name must be <see cref="SalesDraftCommands.ReviseHeaderV1"/>. <paramref name="revisionReason"/> is the
    /// user's reason as the domain accepts it (SAT-D126: up to 4000 characters, trimmed): the audit "after" picture's
    /// <c>reason</c> (an unbounded JSON column); the audit event's own short <c>Reason</c> is <paramref name="audit"/>'s fixed text.
    /// </summary>
    Task<SalesDraftStateResult?> ReviseDraftHeaderAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, SalesHeaderRevisionInput, DateTimeOffset, ApprovedRevisionSnapshot?> mutate,
        SalesDraftStateAudit audit, string revisionReason, Func<SalesOrderDraft, CancellationToken, Task<SalesHeaderRevisionInput>> beforeWrite,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu taslak deposu başlık revizyonunu desteklemiyor.");

    /// <summary>
    /// Partial delivery (user decision 2026-09-30): one remainder change step, one save — the state command's key rules
    /// (§3/§4/§7/§8). <paramref name="beforeWrite"/> receives the draft as read (tracked header and lines) and is the caller's
    /// last word before the mutation — its fences, the domain's own preconditions and the owners' floor read afresh; any refusal
    /// it throws leaves nothing written. <paramref name="mutate"/> is the domain's request / approval / rejection and returns the
    /// change as recorded. The store APPENDS the request row (request) or the decision row (approval, rejection), writes an
    /// approved change's line quantity columns, the header's version, the attempt record and the audit event — or nothing at
    /// all. The approval axis, the revision, the slices and the commercial columns never move (checked). The command must be one
    /// of <see cref="SalesDraftCommands.IsRemainderCommand"/>.
    /// </summary>
    /// <remarks>S15 (AG-058, SAT-D314, KLN-D28): with <paramref name="withinTransaction"/> the
    /// owner's future-supply release runs in the SAME SQL transaction after the domain decided and before the single save — the
    /// remainder decision boundary's transaction when one is open (under a savepoint, so a refused release leaves no owner write
    /// behind even when the boundary commits the key's terminal answer), else the store's own. A refusal saves nothing.</remarks>
    Task<SalesDraftStateResult?> ChangeRemainderAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, RemainderChangeFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null);

    /// <summary>
    /// C9: the revision withdrawal in one save — the domain's restoration (<paramref name="mutate"/>), the header's approval axis,
    /// the restored line quantity/commercial/tax columns, the attempt and the audit event (the pending values in its before-state).
    /// <paramref name="beforeWrite"/> reads the owners' floors on the restored draft under the caller's fence. Default: not
    /// supported by a store that does not implement it (test doubles).
    /// </summary>
    Task<SalesDraftStateResult?> WithdrawPendingRevisionAsync(SalesDraftWriteEnvelope envelope, string requestHash, Guid draftId,
        Func<SalesOrderDraft, DateTimeOffset, RevisionWithdrawalFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu mağaza revizyon geri çekmeyi desteklemiyor.");

    Task<SalesOrderDraft?> FindDraftAsync(Guid draftId, CancellationToken cancellationToken = default);

    /// <summary>
    /// SAT-D252..SAT-D255 / API-11: the source plan save, one save — the line closure's key rules and shape.
    /// <paramref name="beforeWrite"/> receives the draft as read and is the caller's last word before the mutation (fences, the
    /// domain's own preconditions, the delivery, allocation and linked-supply owners read afresh, the linked-supply confirmation),
    /// answered as the plan to record and the linked items the audit names; any refusal it throws leaves nothing written.
    /// <paramref name="mutate"/> is the domain's <c>RecordSourcePlan</c>. The store APPENDS one plan row per listed line at the new
    /// version and moves the header's version together with the attempt record and the audit event — or nothing at all. No line,
    /// revision, schedule, lifecycle or approval column changes (checked). The command name must be
    /// <see cref="SalesDraftCommands.RecordSourcePlanV1"/>. (A default body refuses for older test doubles.)
    /// </summary>
    Task<SalesDraftStateResult?> RecordSourcePlanAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, SourcePlanInput, DateTimeOffset, SourcePlanFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task<SalesSourcePlanWriteInput>> beforeWrite,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu taslak deposu kaynak planını desteklemiyor.");

    /// <summary>
    /// API-11: the CURRENT recorded plan of each line of the draft (its row with the highest draft version), in line order;
    /// empty when none is recorded. Company-filtered like every read. (A default body refuses for older test doubles.)
    /// </summary>
    Task<IReadOnlyList<SourcePlanLineFacts>> FindSourcePlanAsync(Guid draftId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu taslak deposu kaynak planını desteklemiyor.");

    /// <summary>
    /// The company's drafts, newest first, by opaque company-bound cursor (#257: pageSize 1–100,
    /// default 50); <paramref name="approvalState"/> narrows to one internal approval state (SALES-A1).
    /// </summary>
    Task<SalesDraftPage> ListDraftsAsync(int pageSize, string? cursor, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default,
        InternalApprovalState? approvalState = null);

    /// <summary>
    /// SAT-D103 (EK13): the company's drafts whose lines physical shipping may act on — lifecycle
    /// <see cref="SalesDraftState.Draft"/> and either the current revision approved or an earlier approved revision archived
    /// (a revision awaiting re-approval, or rejected) — newest first, by the same opaque company-bound cursor as
    /// <see cref="ListDraftsAsync"/> (pageSize 1–100). Read-only; another company's drafts are invisible. The Sales line port
    /// decides per line what it answers.
    /// </summary>
    Task<SalesDraftPage> ListShippableDraftsAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default);

    /// <summary>
    /// MOD-01 / API-06: the company's orders of one customer account whose APPROVED commitment is still open — lifecycle
    /// <see cref="SalesDraftState.Draft"/> (neither cancelled nor closed) and either the current revision approved or an earlier
    /// approved revision archived (a revision awaiting re-approval) — oldest first, at most <paramref name="take"/> (the caller
    /// asks one more than it reads, to refuse rather than truncate). Read-only; another company's orders are invisible.
    /// </summary>
    Task<IReadOnlyList<SalesOrderDraft>> ListOpenApprovedOrdersAsync(Guid partyId, Guid companyAccountId, int take,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The canonical content of a create request for the replay identity (R3, #257): the request as
/// the strict wire shape serialises it, hashed. Two attempts are "the same" only when their line
/// identities, quantities text, dates, references and every optional field agree exactly; line
/// order matters, because the client keeps it across retries.
/// </summary>
public static class SalesDraftRequestHash
{
    public static string Compute(string commandName, Guid draftId, SalesSubcontractTaxRevisionV1 request) =>
        Hash(JsonSerializer.Serialize(new { command = commandName, draftId, request }, SalesDraftJson.Options));

    public static string Compute(CreateSalesOrderDraftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Hash(JsonSerializer.Serialize(request, SalesDraftJson.Options));
    }

    /// <summary>
    /// SALES-A1: the canonical content of a state command — the command name, the draft, the expected
    /// version and (for a rejection) the reason. The same key with another draft, version, command or
    /// reason is another content (one 409, ADR-011 §3).
    /// </summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftStateCommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(new { command = commandName, draftId, request.ExpectedVersion, request.Reason }, SalesDraftJson.Options));
    }

    /// <summary>K3 Head B: the canonical content of a commercial revision — the command, the draft, the expected version and every line's fields in the order given.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftCommercialRevisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        var lines = request.Lines?.Select(line => new CommercialRevisionLineHashV1(
            line.LineId, line.UnitPrice, line.PriceUnitId, line.DiscountPercent, line.PriceReference,
            line.DiscountAmount, line.SurchargePercent, line.SurchargeAmount, line.Tax)).ToArray();
        return Hash(JsonSerializer.Serialize(new { command = commandName, draftId, request.ExpectedVersion, lines }, SalesDraftJson.Options));
    }

    /// <summary>Price-floor approval replay identity: command, draft, expected version and every line/reason in request order.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftPriceFloorExceptionApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Lines }, SalesDraftJson.Options));
    }

    /// <summary>API-12 discount-exception approval replay identity: command, draft, expected version and every line/reason in request order.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftDiscountExceptionApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Lines }, SalesDraftJson.Options));
    }

    /// <summary>DEC-SAL-002: the canonical content of a quantity revision — the command, the draft, the expected version, the reason as sent and every line's quantity text in the order given.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftQuantityRevisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Reason, request.Lines }, SalesDraftJson.Options));
    }

    /// <summary>SAT-D167: the canonical content of a line revision — the command, the draft and every member as sent, in order.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftLineRevisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Reason, request.Added, request.Removed },
            SalesDraftJson.Options));
    }

    /// <summary>API-04: the canonical content of a header revision — the command, the draft and every member as sent, in order.</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftHeaderRevisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        // MOD-03 → Sales: the buyer tax joins the content only when given, so an attempt recorded before it keeps its hash.
        return request.BuyerTax is null
            ? Hash(JsonSerializer.Serialize(
                new
                {
                    command = commandName, draftId, request.ExpectedVersion, request.Reason, request.PartyId, request.CompanyAccountId,
                    request.CurrencyId, request.DeliveryAddress, request.Contact, request.SalesOwnerUserId, request.DueTerms,
                }, SalesDraftJson.Options))
            : Hash(JsonSerializer.Serialize(
                new
                {
                    command = commandName, draftId, request.ExpectedVersion, request.Reason, request.PartyId, request.CompanyAccountId,
                    request.CurrencyId, request.DeliveryAddress, request.Contact, request.SalesOwnerUserId, request.DueTerms,
                    buyerTax = request.BuyerTax,
                }, SalesDraftJson.Options));
    }

    /// <summary>DEC-SAL-003: the canonical content of a delivery-schedule update (command, draft, version, header date and every line's dates, in order).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftDeliveryScheduleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.RequestedDeliveryDate, request.Lines }, SalesDraftJson.Options));
    }

    /// <summary>DEC-SAL-005: the canonical content of a cancellation (command, draft, version, reason as sent, the preview token).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftCancelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Reason, request.ImpactToken }, SalesDraftJson.Options));
    }

    /// <summary>SAT-D32: the canonical content of a user closure (command, draft, version).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftCloseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(new { command = commandName, draftId, request.ExpectedVersion }, SalesDraftJson.Options));
    }

    /// <summary>SAT-D538: the canonical content of a conversion to cash (command, draft, version, reason as sent).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftCashConversionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(new { command = commandName, draftId, request.ExpectedVersion, request.Reason }, SalesDraftJson.Options));
    }

    /// <summary>No 30: the canonical content of a force-close (command, draft, version, reason as sent, the preview token).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftForceCloseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.Reason, request.ImpactToken }, SalesDraftJson.Options));
    }

    /// <summary>SAT-D30: the canonical content of an over-delivery approval (command, draft, version, line, shipped total as sent).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftOverDeliveryApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.LineId, request.Shipped }, SalesDraftJson.Options));
    }

    /// <summary>SAT-D17: the canonical content of a line closure (command, draft, version, line, shipped total as sent).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftLineClosureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.LineId, request.Shipped }, SalesDraftJson.Options));
    }

    /// <summary>
    /// API-11: the canonical content of a source plan save (command, draft, version, confirmation and every line's parts as sent,
    /// in the order given). Another confirmation or another part is another content.
    /// </summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftSourcePlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        var lines = request.Lines?.Select(line => line is null
            ? null
            : new { line.LineId, line.Production, line.Purchasing, line.Subcontract }).ToArray();
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.ConfirmLinkedSupply, lines }, SalesDraftJson.Options));
    }

    /// <summary>Partial delivery: the canonical content of a remainder change request (command, draft, version, line, kind, quantity text, reason as sent).</summary>
    public static string Compute(string commandName, Guid draftId, SalesDraftRemainderChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, request.ExpectedVersion, request.LineId, request.Kind, request.Quantity, request.Reason },
            SalesDraftJson.Options));
    }

    /// <summary>Partial delivery: the canonical content of a remainder decision (command, draft, change number, version, reason as sent).</summary>
    public static string Compute(string commandName, Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        return Hash(JsonSerializer.Serialize(
            new { command = commandName, draftId, changeNo, request.ExpectedVersion, request.Reason }, SalesDraftJson.Options));
    }

    private static string Hash(string canonical) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

    // The first four members are the predecessor ReviseCommercial wire in its exact order. The four extension members
    // participate when populated, but null extensions are omitted so an attempt recorded before the extension keeps the
    // same canonical bytes and hash. This is deliberately local to this command; global JSON defaults do not change.
    private sealed record CommercialRevisionLineHashV1(
        Guid LineId,
        string? UnitPrice,
        Guid? PriceUnitId,
        string? DiscountPercent,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        SalesDraftPriceReferenceRequestV1? PriceReference,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? DiscountAmount,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? SurchargePercent,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? SurchargeAmount,
        // MOD-03 → Sales: the line's tax choice, omitted when absent (the same rule as the extensions above).
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        SalesDraftLineTaxChoiceV1? Tax);
}

/// <summary>
/// API-11: what the source plan's <c>beforeWrite</c> answers — the plan to record (derived locked and stock parts, entered
/// non-stock parts, the confirmation) and the open linked supply items the confirmation covered (SAT-D254: audited).
/// </summary>
public sealed record SalesSourcePlanWriteInput(SourcePlanInput Plan, IReadOnlyList<SalesSourcePlanLinkedItem> LinkedSupply);

/// <summary>One open linked supply item a source plan confirmation covered (the audit's picture; nothing else is derived from it).</summary>
public sealed record SalesSourcePlanLinkedItem(string Kind, string DocumentType, Guid SupplyId, Guid? SupplyLineId, Guid? OrderLineId);

/// <summary>
/// F-018 / plan S1 (ASSUMPTION-SAT-RISK-1): one recorded limit warning of an order — the command that recorded it, the order's
/// revision and its version after that command, who and when (UTC and business day), the outcome, the category and the risk read
/// contract. No amount.
/// </summary>
public sealed record SalesOrderRiskWarningRecord(
    int Revision,
    long DraftVersion,
    string Command,
    SalesOrderRiskWarningOutcome Outcome,
    SalesOrderRiskWarningCategory Category,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    DateOnly CheckBusinessDay,
    string RiskSourceContract);

/// <summary>B2c-3: one page of the orders holding service lines of one customer account; <c>NextCursor</c> null on the last page.</summary>
public sealed record SalesServiceLineOrderPage(IReadOnlyList<SalesOrderDraft> Items, string? NextCursor);
