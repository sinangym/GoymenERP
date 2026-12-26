using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Quantities;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// Partial delivery (user decision 2026-09-30, binding): "on a partially delivered order line the delivered part is kept; the
/// remaining (undelivered) quantity can be cancelled or its quantity revised, and this requires approval." AT-024 ("Kısmi
/// teslimat sipariş kalanını doğru tutar"), DEC-SAL-002 (a quantity change needs approval), DEC-SAL-005 (the effect is read
/// from the owners, never assumed).
/// <list type="bullet">
/// <item><b>Two people, two names:</b> the request under the quantity-write name (<c>sales.orders.quantity.write</c>), the
/// approval / rejection under the approve name (<c>sales.orders.approve</c>) with D2's persona fence (a Satış Destek actor
/// does not decide a change on their own draft or their own request). No new permission name is introduced.</item>
/// <item><b>The floor</b> is the delivery owner's RECORDED totals of the line — Logistics' loading read
/// (<see cref="ISalesOrderLoadingReadPortV1"/>: loaded ≥ shipped ≥ delivered in the order unit) — read afresh at the request
/// AND at the approval: a line is never reduced below what is delivered or already loaded. An owner that is not composed or
/// cannot answer is 503 (nothing changes on an unread floor).</item>
/// <item><b>Allocations</b> (SAT-D314): an allocation never refuses the request or the decision.
/// An approved reduction releases, in the SAME SQL transaction, the future-supply allocation the line no longer needs (open =
/// new quantity − shipped); a release the owner refuses (a physical allocation: PhysicalReleaseUnavailable) or cannot make
/// leaves the approval undone. <c>sales_remainder_blocked</c> is no longer answered here.</item>
/// <item><b>Bound bağlantı share</b>: the line never goes below shipped + open shipment requests
/// (409 <c>sales_revision_conflicts_requests</c>); a share above the new quantity is lowered to it by the approval in the same
/// transaction, after the future-supply release and under the same savepoint (see <c>SalesDraftService.RemainderRequestFit</c>).</item>
/// <item><b>Ordering</b> (the quantity revision's): fence → version shape → the key's replay (§4/§7; asks no owner) → the
/// store reads the draft → fence → the domain's own preconditions (a stale, wrong-state or duplicate command asks no owner) →
/// each owner (fence after each) → blockers → last fence → ONE save. Nothing is measured after the commit (S03). A replay
/// (same key, content, actor) answers the stored result again: no second request, decision, quantity or audit.</item>
/// <item><b>No stock or money effect</b>: only the line's ordered quantity (and remainder state) moves; the Sales line port then
/// answers the capped quantity and Logistics refuses to load beyond it. Residual race (declared): no transaction spans Sales and
/// Logistics — a load committed between the floor read and the save is not seen by this save; Logistics' own cap then refuses
/// any further load above the approved quantity.</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService
{
    public async Task<SalesOrderDraftResponse> RequestRemainderChangeAsync(Guid draftId, SalesDraftRemainderChangeRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.QuantityPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        var expectedVersion = ExpectedVersion(request.ExpectedVersion);
        var kind = request.Kind switch
        {
            SalesRemainderChangeNamesV1.Cancel when request.Quantity is null => RemainderChangeKind.Cancel,
            SalesRemainderChangeNamesV1.Revise when request.Quantity is not null => RemainderChangeKind.Revise,
            _ => throw new SalesDraftServiceException(400, "validation_failed", [new("kind", "validation_failed")]),
        };

        const string commandName = SalesDraftCommands.RequestRemainderChangeV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            // The same key, content and actor: the stored request again — no owner is asked, nothing is requested twice.
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        decimal? quantity = request.Quantity is null ? null : RemainderQuantity(request.Quantity);
        var audit = new SalesDraftStateAudit("sales.order-draft.remainder-change-requested.v1", "RequestRemainderChange",
            "Kısmi teslim edilen satırın kalanı için iptal/revizyon onaya sunuldu (teslim edilen kısım korunur)");
        RemainderFloor? floor = null;

        SalesDraftStateResult? result;
        try
        {
            result = await store.ChangeRemainderAsync(envelope, requestHash, commandName, draftId,
                (draft, now) => draft.RequestRemainderChange(expectedVersion, request.LineId, kind, request.Quantity, quantity, request.Reason,
                    floor!, scope.ActorId, now), audit,
                async (draft, writeCancellationToken) =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                    // The domain's own preconditions first: a stale, unapproved, cancelled or duplicate request asks no owner.
                    draft.RequireRemainderChangeable(expectedVersion, request.LineId, request.Reason);
                    var line = draft.Lines.Single(candidate => candidate.Id == request.LineId);
                    (floor, var shipped) = await ReadRemainderFloorAsync(scope, permission, draft, line, writeCancellationToken);
                    // S29: the floor refuses; S31: a bound share above the new quantity does not (the approval releases it).
                    _ = await RequireRemainderRequestFitAsync(scope, permission, draft, line,
                        kind == RemainderChangeKind.Cancel ? floor.Loaded : quantity!.Value, shipped, writeCancellationToken);
                    // S15 / SAT-D314: an allocation never refuses the request; the approval releases what the line no longer needs.
                    // The last fence that can still prevent the write; none after the commit (ORG #321 P3-1).
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                }, cancellationToken);
        }
        catch (Exception exception) when (exception is not SalesDraftServiceException && IsRemainderRefusal(exception))
        {
            throw await RemainderRefusalAsync(scope, permission, envelope, requestHash, commandName, draftId, exception, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new SalesDraftServiceException(404, "not_found")
            : Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId,
                await DiscloseAsync(scope, cancellationToken));
    }

    public Task<SalesOrderDraftResponse> ApproveRemainderChangeAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideRemainderChangeAsync(draftId, changeNo, request, metadata, approving: true, cancellationToken);

    public Task<SalesOrderDraftResponse> RejectRemainderChangeAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideRemainderChangeAsync(draftId, changeNo, request, metadata, approving: false, cancellationToken);

    /// <summary>
    /// The decision on THE pending change under the approve name. An approval re-reads the floor (and, for a reduction, the
    /// allocations) and applies the change on it; a rejection asks no owner. D2's persona fence: a Satış Destek actor does not
    /// decide on their own draft or their own request (403, never recorded).
    /// </summary>
    private Task<SalesOrderDraftResponse> DecideRemainderChangeAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, bool approving, CancellationToken cancellationToken) => remainderDecisionSafety
        ? RunRemainderDecisionAsync(draftId, changeNo, request, metadata, approving, cancellationToken)
        : DecideRemainderChangeCoreAsync(draftId, changeNo, request, metadata, approving, cancellationToken);

    private async Task<SalesOrderDraftResponse> DecideRemainderChangeCoreAsync(Guid draftId, int changeNo, SalesDraftRemainderDecisionRequest request,
        SalesCommandMetadata metadata, bool approving, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.ApprovePermission;
        var scope = await RequireAsync(permission, cancellationToken);
        var expectedVersion = ExpectedVersion(request.ExpectedVersion);
        if (approving && request.Reason is not null)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("reason", "validation_failed")]);
        }

        var commandName = approving ? SalesDraftCommands.ApproveRemainderChangeV1 : SalesDraftCommands.RejectRemainderChangeV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, changeNo, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            // The same key, content and actor: the stored decision again — nothing is applied twice.
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty || changeNo < 1)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var audit = approving
            ? new SalesDraftStateAudit("sales.order-draft.remainder-change-approved.v1", "ApproveRemainderChange",
                "Satır kalanı değişikliği onaylandı; teslim edilen/yüklenen kısım korundu, satır miktarı güncellendi")
            : new SalesDraftStateAudit("sales.order-draft.remainder-change-rejected.v1", "RejectRemainderChange",
                "Satır kalanı değişikliği reddedildi; satır değişmedi");
        RemainderFloor? floor = null;
        decimal? quantityBefore = null;
        SalesRemainderShareRelease? share = null;

        SalesDraftStateResult? result;
        try
        {
            result = await store.ChangeRemainderAsync(envelope, requestHash, commandName, draftId,
                (draft, now) => approving
                    ? draft.ApproveRemainderChange(expectedVersion, changeNo, floor!, scope.ActorId, now)
                    : draft.RejectRemainderChange(expectedVersion, changeNo, scope.ActorId, request.Reason, now),
                audit,
                async (draft, writeCancellationToken) =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                    var pending = draft.RequireRemainderDecidable(expectedVersion, changeNo, approving);
                    if (scope.IsSalesSupport && (IsOwn(scope, draft)
                        || string.Equals(pending.Request.RequestedBy, scope.ActorId, StringComparison.Ordinal)))
                    {
                        throw new SalesDraftServiceException(403, "forbidden");
                    }

                    if (approving)
                    {
                        var line = draft.Lines.Single(candidate => candidate.Id == pending.Request.LineId);
                        (floor, var shipped) = await ReadRemainderFloorAsync(scope, permission, draft, line, writeCancellationToken);
                        var target = pending.Request.Kind == RemainderChangeKind.Cancel ? floor.Loaded : pending.Request.RequestedQuantity!.Value;
                        share = await RequireRemainderRequestFitAsync(scope, permission, draft, line, target, shipped,
                            writeCancellationToken);
                        quantityBefore = line.Quantity.Value;
                    }

                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                }, cancellationToken,
                approving ? async (draft, transaction, token) =>
                {
                    // S15 then S31, both under the decision boundary's savepoint: either fails → nothing released, nothing approved.
                    await ReleaseRemainderDemandAsync(scope, permission, envelope, draft, changeNo, quantityBefore!.Value, floor!, transaction,
                        token);
                    await ReleaseRemainderShareAsync(scope, permission, envelope, draft, changeNo, share, token);
                } : null);
        }
        catch (SalesFutureAllocationReleaseException exception) when (exception.Terminal)
        {
            // S15 / SAT-D315 (5): the owner's terminal refusal (e.g. a physical allocation it cannot release yet:
            // PhysicalReleaseUnavailable) is the key's recorded answer; the approval is not completed and nothing is released.
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(
                exception.Status is 409 or 422 ? exception.Status : 409, exception.Code,
                [new(FutureSupplyAllocationsField, exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesFutureAllocationReleaseException exception)
        {
            // An owner that cannot answer now: nothing is decided, released or recorded; the same key asks again.
            throw new SalesDraftServiceException(exception.Status is 409 or 503 ? exception.Status : 503,
                exception.Code, [new(FutureSupplyAllocationsField, exception.Code)]);
        }
        catch (Exception exception) when (exception is not SalesDraftServiceException && IsRemainderRefusal(exception))
        {
            throw await RemainderRefusalAsync(scope, permission, envelope, requestHash, commandName, draftId, exception, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new SalesDraftServiceException(404, "not_found")
            : Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId,
                await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>
    /// The lines' remainder facts and every recorded change under the draft read. The floor is read afresh from the delivery
    /// owner for the screen; an owner that cannot answer leaves the numbers null ("Unreadable"), never 0 — the commands read it
    /// again and refuse on an unread floor.
    /// </summary>
    public async Task<SalesOrderDraftRemainderChangesResponse> GetRemainderChangesAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        SalesOrderDraft? draft;
        try
        {
            draft = await GuardedAsync(scope, bindings.ReadPermission, () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (draft is null)
        {
            // Another company's draft is null under the tenant filter: 404, and its owner is never asked.
            throw new SalesDraftServiceException(404, "not_found");
        }

        var loading = await ReadLoadingAsync(scope, bindings.ReadPermission, draft, cancellationToken);
        var lines = draft.Lines.OrderBy(line => line.LineNo).Select(line =>
        {
            var recorded = loading is null ? null : loading.GetValueOrDefault(line.Id) ?? new LineLoading(0, 0m, 0m, 0m, 0m);
            return new SalesDraftRemainderLineV1(line.Id, line.LineNo, line.OrderUnit.UnitId, line.QuantityText, RemainderName(line.Remainder),
                recorded is null ? null : Text(recorded.Loaded, line.Quantity.Unit),
                recorded is null ? null : Text(recorded.Shipped, line.Quantity.Unit),
                recorded is null ? null : Text(recorded.Delivered, line.Quantity.Unit),
                recorded is null ? null : Text(recorded.Loaded, line.Quantity.Unit));
        }).ToArray();
        var items = draft.RemainderChanges.Select(change => RemainderChangeView(draft, change)).ToArray();
        return new SalesOrderDraftRemainderChangesResponse(draft.Version.ToString(CultureInfo.InvariantCulture),
            loading is null ? SalesRemainderChangeNamesV1.Unreadable : SalesRemainderChangeNamesV1.Readable, lines, items);
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    private static long ExpectedVersion(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version >= 1
            ? version
            : throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);

    /// <summary>The revised quantity text as the domain's exact value (the create's Ö2 lexical rule), refused on <c>quantity</c>.</summary>
    private static decimal RemainderQuantity(string text) => Decimal(text);

    /// <summary>
    /// The delivery owner's recorded totals of <paramref name="line"/> in its order unit (Logistics' loading read; absent =
    /// nothing recorded = 0), released only under the command's name. Not composed, failing or malformed: 503, never an
    /// assumed zero.
    /// </summary>
    private async Task<(RemainderFloor Floor, GoymenERP.Modules.Sales.Domain.ShipmentRequests.SalesLineShipped Shipped)>
        ReadRemainderFloorAsync(Scope scope, string? permission, SalesOrderDraft draft, SalesOrderDraftLine line,
        CancellationToken cancellationToken)
    {
        var loading = await ReadLoadingAsync(scope, permission, draft, cancellationToken)
            ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RemainderFloorUnavailable);
        var recorded = loading.GetValueOrDefault(line.Id) ?? new LineLoading(0, 0m, 0m, 0m, 0m);
        // S29 recorded link: the request fit measures the floor with the shipments linked to each request.
        return (new RemainderFloor(recorded.Loaded, recorded.Shipped, recorded.Delivered), recorded.Linked);
    }

    /// <summary>
    /// S15 (kural; AG-058-41, SAT-D314/D315, KLN-D28 (4), KLN-D65): an approved REDUCTION of a line's remainder
    /// releases, in the same SQL transaction as the decision, the future-supply allocation the line no longer needs. The line's
    /// new open demand is its new quantity − shipped (the decision's floor): 100 kg with 40 shipped and 60 allocated, reduced to
    /// 80 → open 40, 20 released; the whole remainder cancelled (new quantity = loaded = 40) → open 0, 60 released. The owner
    /// (the host participant, the accepted revision's same <see cref="ISalesOrderFutureDemandReductionParticipantV1"/>) releases
    /// the excess latest supply first and a physical allocation only last (SAT-D315); a physical release it cannot make yet is
    /// its terminal PhysicalReleaseUnavailable. An increase asks no owner. An owner that is not composed refuses the approval
    /// (503, fail-closed: an allocation that cannot be released never lets the approval complete).
    /// </summary>
    private async Task ReleaseRemainderDemandAsync(Scope scope, string? permission, SalesDraftWriteEnvelope envelope, SalesOrderDraft draft,
        int changeNo, decimal quantityBefore, RemainderFloor floor, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var change = draft.RemainderChanges.Single(candidate => candidate.Request.ChangeNo == changeNo);
        var line = draft.Lines.Single(candidate => candidate.Id == change.Request.LineId);
        var quantity = line.Quantity.Value;
        if (quantity >= quantityBefore)
        {
            return;
        }

        if (futureDemandReduction is null)
        {
            throw new SalesFutureAllocationReleaseException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable, false);
        }

        scope = await RequireStillAsync(scope, permission, cancellationToken);
        var open = quantity - floor.Shipped;
        if (open < 0m)
        {
            throw new InvalidOperationException("Kalan onayı sevk edilenin altına inemez; açık talep eksi olamaz.");
        }

        await futureDemandReduction.ReduceForAcceptedRevisionAsync(transaction, new SalesOrderFutureDemandReductionRequestV1(draft.Id,
            draft.Revision, [new(line.Id, line.Product.ProductId, line.Product.ProductVersion, line.OrderUnit.UnitId,
                Text(open, line.Quantity.Unit))], SalesOrderFutureDemandReductionTextsV1.RemainderChangeApproved, envelope), cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
    }

    private static bool IsRemainderRefusal(Exception exception) =>
        exception is SalesVersionConflictException or SalesRuleException or ArgumentException;

    /// <summary>
    /// The answer to a refusal: a stale version and a wrong state are the key's TERMINAL 409s (recorded,
    /// replayed); a rule is a 422 on its field (not recorded: the floor may move); a malformed input is 400.
    /// </summary>
    private async Task<SalesDraftServiceException> RemainderRefusalAsync(Scope scope, string? permission, SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Exception exception, CancellationToken cancellationToken) => exception switch
    {
        SalesVersionConflictException conflict => await TerminalAsync(scope, permission, envelope, requestHash,
            new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", conflict.Code)]),
            cancellationToken, commandName, draftId),
        SalesRuleException { Code: SalesRuleCodes.StateConflict } rule => await TerminalAsync(scope, permission, envelope, requestHash,
            new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict, [new("remainder", rule.Code)]),
            cancellationToken, commandName, draftId),
        SalesRuleException { Code: SalesRuleCodes.ApprovalReasonTooLong } rule =>
            new SalesDraftServiceException(422, SalesDraftProblemCodesV1.ApprovalReasonTooLong, [new("reason", rule.Code)]),
        SalesRuleException rule => new SalesDraftServiceException(422, "validation_failed", [new(RemainderField(rule.Code), rule.Code)]),
        _ => new SalesDraftServiceException(400, "validation_failed"),
    };

    private static string RemainderField(string code) => code switch
    {
        SalesRuleCodes.RevisionReasonRequired or SalesRuleCodes.RevisionReasonTooLong => "reason",
        SalesRuleCodes.RemainderLineUnknown or SalesRuleCodes.RemainderNotStarted or SalesRuleCodes.RemainderNone => "lineId",
        _ => "quantity",
    };

    private static string RemainderName(LineRemainderState state) => state switch
    {
        LineRemainderState.Revised => SalesRemainderChangeNamesV1.Revised,
        LineRemainderState.Cancelled => SalesRemainderChangeNamesV1.Cancelled,
        _ => SalesRemainderChangeNamesV1.Open,
    };

    private static SalesDraftRemainderChangeV1 RemainderChangeView(SalesOrderDraft draft, RemainderChangeFacts change)
    {
        var request = change.Request;
        var decision = change.Decision;
        var unit = draft.Lines.Single(line => line.Id == request.LineId).Quantity.Unit;
        return new SalesDraftRemainderChangeV1(request.ChangeNo, SalesDraftApiV1.RevisionText(request.Revision), request.LineId, request.LineNo,
            request.Kind == RemainderChangeKind.Cancel ? SalesRemainderChangeNamesV1.Cancel : SalesRemainderChangeNamesV1.Revise,
            change.State switch
            {
                RemainderChangeState.Approved => SalesRemainderChangeNamesV1.Approved,
                RemainderChangeState.Rejected => SalesRemainderChangeNamesV1.Rejected,
                _ => SalesRemainderChangeNamesV1.Pending,
            },
            request.OrderedQuantityText, request.RequestedQuantityText, request.Reason, request.RequestedBy, request.RequestedAtUtc,
            Text(request.Floor.Loaded, unit), Text(request.Floor.Shipped, unit), Text(request.Floor.Delivered, unit),
            decision?.DecidedBy, decision?.DecidedAtUtc, decision?.Reason, decision?.ResultQuantityText,
            decision?.Floor is { } decided ? Text(decided.Loaded, unit) : null);
    }
}
