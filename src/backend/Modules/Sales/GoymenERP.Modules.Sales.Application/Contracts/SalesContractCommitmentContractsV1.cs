using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.SalesContracts;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// AG-079 / AG-108 — bağlantı (SAT-D524, SAT-D28, KLN-D143; K-04 of 19 Dec 2026). The bağlantı quantity (e.g. 100 t) is tracked on
// the sales contract record as a separate Sales record; an order line is bound to it with a quantity (the product determination of
// that share); the bound total never exceeds the bağlantı (server refusal + SQL check); every allocation keeps its id and appends
// revisions, only the last counts and only the difference moves the remaining. No stock, no money, no new module (KLN-D143).
//
// ASSUMPTION-AG079-1 (reversible, NEEDS-SINAN for separate names): the commitment and its allocations are written under the existing
// `sales.contracts.write` and read under `sales.contracts.read`; no new permission name or grant is introduced here.

/// <summary>The versioned command names the commitment attempt record is keyed by (ADR-011 §2).</summary>
public static class SalesContractCommitmentCommands
{
    /// <summary>POST /api/v1/sales/contracts/{id}/commitment — record the bağlantı quantity.</summary>
    public const string RecordV1 = "sales.contract.commitment.record.v1";

    /// <summary>POST /api/v1/sales/contracts/{id}/commitment/allocations — bind an order line.</summary>
    public const string BindV1 = "sales.contract.commitment.bind.v1";

    /// <summary>POST /api/v1/sales/contracts/{id}/commitment/allocations/{allocationId}/revisions — a new revision.</summary>
    public const string ReviseV1 = "sales.contract.commitment.revise.v1";

    /// <summary>POST /api/v1/sales/contracts/{id}/commitment/allocations/{allocationId}/withdrawal — withdraw (reason).</summary>
    public const string WithdrawV1 = "sales.contract.commitment.withdraw.v1";

    /// <summary>R6: POST .../commitment/increases — propose raising the bağlantı (commercial revision proposal).</summary>
    public const string ProposeIncreaseV1 = "sales.contract.commitment.increase-propose.v1";

    /// <summary>R6: POST .../commitment/increases/{proposalId}/approval.</summary>
    public const string ApproveIncreaseV1 = "sales.contract.commitment.increase-approve.v1";

    /// <summary>R6: POST .../commitment/increases/{proposalId}/rejection (a reason).</summary>
    public const string RejectIncreaseV1 = "sales.contract.commitment.increase-reject.v1";

    public static bool IsCommitmentCommand(string? name) => name is RecordV1 or BindV1 or ReviseV1 or WithdrawV1
        or ProposeIncreaseV1 or ApproveIncreaseV1 or RejectIncreaseV1;
}

/// <summary>Routes and technical bounds (not policies).</summary>
public static class SalesContractCommitmentApiV1
{
    public const string CommitmentPath = "/api/v1/sales/contracts/{id}/commitment";
    public const string AllocationsPath = "/api/v1/sales/contracts/{id}/commitment/allocations";
    public const string AllocationRevisionsPath = "/api/v1/sales/contracts/{id}/commitment/allocations/{allocationId}/revisions";
    public const string AllocationWithdrawalPath = "/api/v1/sales/contracts/{id}/commitment/allocations/{allocationId}/withdrawal";

    public const string IncreasesPath = "/api/v1/sales/contracts/{id}/commitment/increases";
    public const string IncreaseApprovalPath = "/api/v1/sales/contracts/{id}/commitment/increases/{proposalId}/approval";
    public const string IncreaseRejectionPath = "/api/v1/sales/contracts/{id}/commitment/increases/{proposalId}/rejection";

    /// <summary>
    /// R6 — the permission name for deciding a bağlantı increase. Registered, granted to no role: without a grant the
    /// approval/rejection answers 403. Which role of the sales approval chain holds it is NEEDS-SINAN (no role is guessed;
    /// grants are a human gate).
    /// </summary>
    public const string IncreaseApprovePermission = SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove;

    /// <summary>"Bağlantı kalan" report: every commitment of the company with its committed, bound and remaining quantity.</summary>
    public const string RemainingReportPath = "/api/v1/sales/contract-commitments";

    public const int CreatedStatus = 201;

    public const int CommandStatus = 200;

    /// <summary>Technical bound (not a policy): the most commitments the report lists (newest contract first).</summary>
    public const int MaximumListed = 200;

    /// <summary>Technical bound: the most orders one release check reads.</summary>
    public const int MaximumOrdersChecked = 200;
}

/// <summary>The stable problem codes of the bağlantı besides the shared draft codes.</summary>
public static class SalesContractCommitmentProblemCodesV1
{
    /// <summary>422 (recorded under the key): the bind/revision would exceed the bağlantı; a separate commercial revision is needed.</summary>
    public const string Exceeded = SalesRuleCodes.ContractCommitmentExceeded;

    /// <summary>422: a quantity is not positive or has more decimals than the unit allows (never rounded).</summary>
    public const string QuantityInvalid = SalesRuleCodes.ContractCommitmentQuantityInvalid;

    /// <summary>422: the order is not of the contract's customer.</summary>
    public const string CustomerMismatch = SalesRuleCodes.ContractCommitmentCustomerMismatch;

    /// <summary>409: the line is already bound (a changed quantity is a revision of its allocation).</summary>
    public const string LineAlreadyBound = SalesRuleCodes.ContractCommitmentLineAlreadyBound;

    /// <summary>409: the contract already carries a bağlantı quantity.</summary>
    public const string AlreadyRecorded = SalesRuleCodes.ContractCommitmentAlreadyRecorded;

    /// <summary>409: the contract carries no bağlantı quantity yet.</summary>
    public const string Missing = SalesRuleCodes.ContractCommitmentMissing;

    /// <summary>422: the bound quantity is above the order line's quantity.</summary>
    public const string AboveLine = SalesRuleCodes.ContractAllocationAboveLine;

    /// <summary>
    /// 422 (R7): a determination increase without an independent commercial approval — the order line's approved quantity must cover
    /// it and the order's approver must be someone else (order revision first). The separate determination approval step is not built
    /// (proposed permission <c>sales.contracts.allocation.increase.approve</c>).
    /// </summary>
    public const string NeedsIndependentApproval = SalesRuleCodes.ContractAllocationNeedsIndependentApproval;

    /// <summary>422: the revision carries the current quantity again.</summary>
    public const string Unchanged = SalesRuleCodes.ContractAllocationUnchanged;

    /// <summary>
    /// 409 (R6, not recorded): the increase approval could not re-check an owner (shipment, allocations, business date); the error's
    /// field names which. No approval on an unread picture.
    /// </summary>
    public const string IncreaseRecheckUnavailable = "sales_contract_increase_recheck_unavailable";

    /// <summary>422: the line's order unit is not the bağlantı's unit (never converted).</summary>
    public const string UnitMismatch = SalesRuleCodes.UnitMismatch;
}

/// <summary>Record the bağlantı: the order unit (Settings unit id) and the quantity as decimal text.</summary>
public sealed record RecordSalesContractCommitmentRequest(Guid UnitId, string Quantity);

/// <summary>Bind an order line: the commitment's expected version, the order and line, and the quantity as decimal text.</summary>
public sealed record BindSalesContractAllocationRequest(string ExpectedVersion, Guid OrderId, Guid OrderLineId, string Quantity);

/// <summary>A new revision of an allocation: the commitment's expected version, the new total quantity and an optional reason.</summary>
public sealed record ReviseSalesContractAllocationRequest(string ExpectedVersion, string Quantity, string? Reason = null);

/// <summary>R6: propose a new (higher) bağlantı quantity at the commitment's expected version, with an optional reason.</summary>
public sealed record ProposeSalesContractCommitmentIncreaseRequest(string ExpectedVersion, string Quantity, string? Reason = null);

/// <summary>R6: one increase proposal as read.</summary>
public sealed record SalesContractIncreaseProposalView(Guid ProposalId, int ProposalNo, string FromQuantity, string ToQuantity,
    string State, string ProposedBy, DateTimeOffset ProposedAtUtc, string? Reason, string? DecidedBy, DateTimeOffset? DecidedAtUtc,
    string? DecisionReason);

/// <summary>Withdraw an allocation: the commitment's expected version and a required reason.</summary>
public sealed record WithdrawSalesContractAllocationRequest(string ExpectedVersion, string Reason);

/// <summary>One revision as read (quantities as exact invariant text).</summary>
public sealed record SalesContractAllocationRevisionView(
    int Revision,
    string Quantity,
    string Delta,
    string Change,
    Guid ProductId,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason);

/// <summary>One allocation (its last revision counts) and its whole history.</summary>
public sealed record SalesContractAllocationView(
    Guid AllocationId,
    Guid OrderId,
    Guid OrderLineId,
    Guid ProductId,
    int Revision,
    string Quantity,
    bool IsActive,
    IReadOnlyList<SalesContractAllocationRevisionView> Revisions);

/// <summary>
/// The bağlantı of one contract (AG-110 decision, 19 Dec 2026: "bağlantı kalanı" is never used alone). T =
/// <see cref="CommittedQuantity"/>, Ü = <see cref="AllocatedQuantity"/> (approved net product determination), S =
/// <see cref="ShippedQuantity"/> (net definite shipment of the bound lines). <see cref="ProductUndeterminedQuantity"/> = T−Ü,
/// <see cref="DeterminedNotShippedQuantity"/> = Ü−S, <see cref="NotShippedQuantity"/> = T−S. The S figures are null when the
/// delivery owner did not answer (never zero). <see cref="OpenShipmentRequestQuantity"/> is shown separately and is never subtracted
/// again. Quantities are exact invariant text in the commitment's unit.
/// </summary>
public sealed record SalesContractCommitmentView(
    Guid ContractId,
    int ContractNo,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid UnitId,
    string CommittedQuantity,
    string AllocatedQuantity,
    string ProductUndeterminedQuantity,
    string? ShippedQuantity,
    string? DeterminedNotShippedQuantity,
    string? NotShippedQuantity,
    string? OpenShipmentRequestQuantity,
    string Version,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<SalesContractAllocationView> Allocations,
    IReadOnlyList<SalesContractIncreaseProposalView> IncreaseProposals,
    // AG-049: the four mutually exclusive buckets and the over-shipment (see SalesQuantityBucketsV1).
    SalesQuantityBucketsV1? QuantityBuckets = null);

public sealed record SalesContractCommitmentListResponse(IReadOnlyList<SalesContractCommitmentView> Items);

public sealed record SalesContractCommitmentCommandResult(SalesContractCommitmentView Commitment, bool IsReplay,
    string OriginalCorrelationId);

/// <summary>The strict readers: unknown members, a null body, an empty id or malformed decimal/version text is a 400.</summary>
public static class SalesContractCommitmentJson
{
    public static RecordSalesContractCommitmentRequest ReadRecord(string json)
    {
        var request = JsonSerializer.Deserialize<RecordSalesContractCommitmentRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        if (request.UnitId == Guid.Empty || request.Quantity is null)
        {
            throw new JsonException("Invalid commitment.");
        }

        _ = SalesContractJson.ParseDecimal(request.Quantity, positive: true);
        return request;
    }

    public static BindSalesContractAllocationRequest ReadBind(string json)
    {
        var request = JsonSerializer.Deserialize<BindSalesContractAllocationRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion);
        if (request.OrderId == Guid.Empty || request.OrderLineId == Guid.Empty || request.Quantity is null)
        {
            throw new JsonException("Invalid allocation.");
        }

        _ = SalesContractJson.ParseDecimal(request.Quantity, positive: true);
        return request;
    }

    public static ReviseSalesContractAllocationRequest ReadRevise(string json)
    {
        var request = JsonSerializer.Deserialize<ReviseSalesContractAllocationRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion);
        if (request.Quantity is null || request.Reason?.Length > SalesContractCommitment.MaximumReasonLength)
        {
            throw new JsonException("Invalid revision.");
        }

        _ = SalesContractJson.ParseDecimal(request.Quantity, positive: true);
        return request;
    }

    public static ProposeSalesContractCommitmentIncreaseRequest ReadProposeIncrease(string json)
    {
        var request = JsonSerializer.Deserialize<ProposeSalesContractCommitmentIncreaseRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion);
        if (request.Quantity is null || request.Reason?.Length > SalesContractCommitment.MaximumReasonLength)
        {
            throw new JsonException("Invalid increase.");
        }

        _ = SalesContractJson.ParseDecimal(request.Quantity, positive: true);
        return request;
    }

    public static WithdrawSalesContractAllocationRequest ReadWithdraw(string json)
    {
        var request = JsonSerializer.Deserialize<WithdrawSalesContractAllocationRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion);
        if (request.Reason is null || request.Reason.Length > SalesContractCommitment.MaximumReasonLength)
        {
            throw new JsonException("Invalid withdrawal.");
        }

        return request;
    }

    public static long ParseVersion(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 1
            ? value
            : throw new JsonException("Invalid expected version.");

    private static void RequireVersion(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 19 || !Regex.IsMatch(text, "\\A[1-9][0-9]*\\z"))
        {
            throw new JsonException("Invalid expected version.");
        }
    }

    /// <summary>An exact quantity as invariant text without trailing zeros (never rounded).</summary>
    public static string Text(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>The canonical contents of the commands for the replay identity (ADR-011 §3).</summary>
public static class SalesContractCommitmentHash
{
    public static string Compute(string commandName, Guid contractId, Guid? allocationId, object request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            command = commandName,
            contractId,
            allocationId,
            request,
        }, SalesDraftJson.Options)))).ToLowerInvariant();
    }
}

/// <summary>What the store did for a commitment command.</summary>
public sealed record SalesContractCommitmentStoreResult(SalesContractCommitment Commitment, SalesDraftWriteOutcome Outcome,
    string OriginalCorrelationId);

/// <summary>What a commitment command key already holds: the stored commitment or the recorded terminal refusal, never both.</summary>
public sealed record SalesContractCommitmentReplay(SalesContractCommitment? Commitment, SalesDraftTerminalRefusal? Refusal,
    string OriginalCorrelationId);

/// <summary>
/// The commitment half of the Sales store (ADR-011 §2–§8, in its own attempt table): one save writes the commitment ledger (its
/// allocated total and version), the appended allocation revisions, the attempt and the audit event. The ledger's version is the
/// optimistic token, so two concurrent binds of one contract never both commit; the SQL check keeps allocated ≤ committed.
/// </summary>
public interface ISalesContractCommitmentStore
{
    Task<SalesContractCommitmentReplay?> FindCommitmentReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken = default);

    /// <summary>Records a new commitment (the contract must exist here and carry none yet).</summary>
    Task<SalesContractCommitmentStoreResult> StoreCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        SalesContractCommitment commitment, SalesDraftStateAudit audit, CancellationToken cancellationToken = default);

    /// <summary>
    /// One allocation command on the stored commitment of <paramref name="contractId"/>: <paramref name="mutate"/> is the domain's
    /// change (releases first, then the bind/revise/withdraw); a refusal writes nothing. Null when the contract has no commitment.
    /// </summary>
    /// <remarks>R11 (finding 2): a bind or revision of a line passes the target order's <paramref name="orderFence"/> (see
    /// <see cref="SalesOrderVersionFence"/>); the increase commands pass none.</remarks>
    Task<SalesContractCommitmentStoreResult?> ChangeCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid contractId, Action<SalesContractCommitment, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        SalesOrderVersionFence? orderFence = null, CancellationToken cancellationToken = default,
        IReadOnlyList<SalesShipmentRequestLedgerFence>? requestFences = null);

    Task RecordCommitmentRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName, Guid contractId,
        SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default);

    Task<SalesContractCommitment?> FindCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default);

    /// <summary>R6: the last allocation revision quantity of <paramref name="orderLineId"/> (its determined product), or null when unbound.</summary>
    Task<decimal?> FindLineDeterminationAsync(Guid orderLineId, CancellationToken cancellationToken = default);

    /// <summary>The company's commitments, newest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<SalesContractCommitment>> ListCommitmentsAsync(int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// S31 = a: inside an approved remainder reduction's OPEN SQL transaction (the same store, the same save),
    /// lowers the line's bound bağlantı share to the line's new quantity. Takes the sales order line lock in that transaction,
    /// re-reads the line's request ledger and determination against <paramref name="release"/>'s fences (a change in between is
    /// the store's concurrent change), appends one Released revision with the ledger's version step and the commitment audit event,
    /// and STAGES them: the remainder decision's single save writes them with the decision, or nothing is written. No attempt row
    /// of its own: the remainder approval's key is the replay, so the same key never releases twice.
    /// </summary>
    Task ReleaseShareWithinRemainderAsync(SalesDraftWriteEnvelope envelope, SalesRemainderShareRelease release,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// A11 = a: inside an order cancellation's or closure's OPEN SQL transaction, lowers every bound
    /// bağlantı share of <paramref name="release"/>'s lines to what the line keeps — 0 on a cancellation, the definitely shipped
    /// quantity on a closure. Takes the sales order line locks in ascending line order (the S31 lock order), re-reads each line's
    /// last allocation under its lock and, on a closure, the shipped quantity (a shipment recorded since the command read it is the
    /// store's concurrent change), appends one Released revision per line and one version step per commitment with its audit event,
    /// and STAGES them: the command's single save writes them with the decision, or nothing is written. A line without a share
    /// above what it keeps changes nothing. No attempt row of its own: the command's key is the replay.
    /// </summary>
    Task ReleaseSharesOnOrderEndAsync(SalesDraftWriteEnvelope envelope, SalesOrderEndShareRelease release,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bu bağlantı deposu sipariş sonu pay bırakmayı desteklemiyor.");
}

/// <summary>A11: why an order's bound shares go back to their bağlantı in the same transaction.</summary>
public enum SalesOrderEndKind
{
    /// <summary>The order was cancelled: every line keeps nothing.</summary>
    Cancelled = 1,

    /// <summary>The order or the line was closed (user, force or line closure): a line keeps what was definitely shipped.</summary>
    Closed = 2,
}

/// <summary>A11: one line and the share it keeps (line unit, the bağlantı's unit as bound).</summary>
public sealed record SalesOrderEndLineShare(Guid OrderLineId, decimal Kept);

/// <summary>
/// A11: the lines of one order whose bound shares go back. <see cref="ShippedAgainAsync"/> (closures only) reads the lines' shipped
/// quantities again after the line locks are held; a line whose shipped quantity differs from its <see cref="SalesOrderEndLineShare.Kept"/>
/// (or is unknown) refuses as a concurrent change.
/// </summary>
public sealed record SalesOrderEndShareRelease(Guid OrderId, SalesOrderEndKind Kind, IReadOnlyList<SalesOrderEndLineShare> Lines,
    Func<CancellationToken, Task<IReadOnlyDictionary<Guid, decimal?>>>? ShippedAgainAsync = null);

/// <summary>
/// S31 = a: what an approved remainder reduction releases of the line's bound share. <see cref="NewQuantity"/> is the line's approved
/// quantity (the share kept); <see cref="Determination"/> and <see cref="LedgerVersion"/> are what the service read (the fences);
/// <see cref="Requested"/> is the S29 floor's request total the service measured (≤ <see cref="NewQuantity"/>).
/// </summary>
/// <para>A13: <see cref="Shipped"/> is the shipped quantity the floor was measured with and how to read it again; the store reads it
/// again AFTER it holds the line lock, and a different or unknown answer is its concurrent change (nothing released).</para>
public sealed record SalesRemainderShareRelease(Guid OrderId, Guid OrderLineId, decimal NewQuantity, decimal Determination,
    decimal Requested, long? LedgerVersion, SalesShippedFence? Shipped = null);

/// <summary>
/// AG-079 / AG-108: record the bağlantı of a contract, bind order lines to it, revise or withdraw an allocation, and read the
/// "bağlantı kalan". Company, actor and authority are the server's and measured afresh before anything is read, after every awaited
/// read and right before the single save.
/// </summary>
public interface ISalesContractCommitmentService
{
    Task<SalesContractCommitmentCommandResult> RecordCommitmentAsync(Guid contractId, RecordSalesContractCommitmentRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesContractCommitmentCommandResult> BindAllocationAsync(Guid contractId, BindSalesContractAllocationRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesContractCommitmentCommandResult> ReviseAllocationAsync(Guid contractId, Guid allocationId,
        ReviseSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesContractCommitmentCommandResult> WithdrawAllocationAsync(Guid contractId, Guid allocationId,
        WithdrawSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>R6: propose raising the bağlantı; the ceiling stays until the approval.</summary>
    Task<SalesContractCommitmentCommandResult> ProposeIncreaseAsync(Guid contractId, ProposeSalesContractCommitmentIncreaseRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>R6: approve the pending increase (never by its proposer); only the difference is applied, once.</summary>
    Task<SalesContractCommitmentCommandResult> ApproveIncreaseAsync(Guid contractId, Guid proposalId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>R6: reject the pending increase with a reason; the bağlantı keeps its quantity.</summary>
    Task<SalesContractCommitmentCommandResult> RejectIncreaseAsync(Guid contractId, Guid proposalId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesContractCommitmentView> GetCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default);

    Task<SalesContractCommitmentListResponse> GetRemainingReportAsync(CancellationToken cancellationToken = default);
}
