using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-031 (ALS-D140, ALS-D141, ALS-D136): the lines of one order are decided one by one, on the fences every Purchasing command uses.
/// The company's setting decides whether they are: while it is off the whole order has one approval as before (ALS-D129) and both commands
/// here are refused; while it is on the whole-order approval is refused instead. The setting is read again inside the write, so a change
/// between the two never lets a decision through under the older one.
/// <para>
/// Who: a stock line under <c>purchasing.orders.approve</c>; a department line under its own name; the general manager's and the second
/// manager's steps under the investment name; which person, <see cref="PurchaseOrderLineApproverRuleV1"/> says. Refusals that depend on the setting are not recorded under the key, so the same
/// key succeeds once the setting is corrected; those that depend on the order's version are terminal.
/// </para>
/// </summary>
public sealed partial class PurchasingService
{
    public async Task<PurchaseOrderResponse> ClassifyOrderLineAsync(Guid orderId, Guid lineId, ClassifyPurchaseOrderLineRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.CreatePermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.CreatePermission, orderId, cancellationToken);
        var kind = ParseChoice<PurchaseOrderLineApprovalKind>(request.Kind);
        var expectedVersion = ParseVersion(request.ExpectedVersion);
        return await LineApprovalAsync(scope, bindings.CreatePermission, orderId, lineId, request, metadata, PurchasingCommands.OrderLineClassifyV1,
            new PurchasingMutationAudit("purchasing.purchase-order.line-classified.v1", "ClassifyLine", "Satınalma siparişi satırının türü seçildi"),
            (order, policy, _, now) =>
            {
                if (request.DepartmentId is { } department) RequireResponsible(policy, department);
                order.ClassifyLine(expectedVersion, lineId, kind, request.DepartmentId, scope.ActorId.Trim(), now);
            }, readsKilograms: false, expectedVersion, cancellationToken);
    }

    public async Task<PurchaseOrderResponse> DecideOrderLineAsync(Guid orderId, Guid lineId, DecidePurchaseOrderLineRequest request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = ParseChoice<PurchaseOrderLineApprovalKind>(request.Kind);
        var step = ParseChoice<PurchaseOrderLineApprovalStep>(request.Step);
        var permission = LineDecisionPermission(kind, step);
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        var expectedVersion = ParseVersion(request.ExpectedVersion);
        var actor = scope.ActorId.Trim();
        return await LineApprovalAsync(scope, permission, orderId, lineId, request, metadata, PurchasingCommands.OrderLineDecideV1,
            request.Approved
                ? new PurchasingMutationAudit("purchasing.purchase-order.line-decided.v1", "ApproveLine", "Satınalma siparişi satırı onaylandı")
                : new PurchasingMutationAudit("purchasing.purchase-order.line-decided.v1", "RejectLine", "Satınalma siparişi satırı reddedildi"),
            (order, policy, kilograms, now) =>
            {
                RequireLineApprover(order, lineId, kind, step, policy, actor, expectedVersion);
                order.DecideLine(expectedVersion, lineId, step, request.Approved, actor, request.Reason, now, policy.Limits,
                    SettingsCurrencyIdentitiesV1.TurkishLira, kilograms);
            }, readsKilograms: true, expectedVersion, cancellationToken);
    }

    public async Task<PurchaseOrderLineApprovalsView> GetOrderLineApprovalsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
        var stored = await GuardedAsync(scope, bindings.ReadPermission, () => store.FindOrderWithServiceLinesAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        var policy = await GuardedAsync(scope, bindings.ReadPermission, () => ReadLineApprovalPolicyAsync(scope, cancellationToken), cancellationToken);
        var order = stored.Order;
        // While the order has one approval and everybody who may give it prepared or priced a line, its lines say why it waits.
        var nobody = !policy.Enabled && order is { Status: PurchaseOrderStatus.Draft, Rejection: null, PreparedBy: not null }
            && await NoOtherOrderApproverAsync(scope, bindings.ReadPermission, order.Authors(), cancellationToken);
        return new(scope.CompanyId, order.Id, Text(order.Version), policy.Enabled,
            [.. order.ApprovalLines()
                .Where(line => policy.Enabled || nobody || order.LineDecisionHistory.Any(item => item.LineId == line.Id))
                .Select(line => LineView(order, line, policy))
                .Select(line => nobody && line.Status == "Approved" ? line with { Status = "Waiting", BlockedBy = PurchasingProblemCodesV1.OrderLineNoOtherApprover } : line)], PurchaseOrderLineWorkStepV1.ReadyToComplete(order, policy),
            policy.Enabled ? [.. (policy.DepartmentNames ?? new Dictionary<Guid, string>()).Select(item => new PurchaseApprovalDepartmentView(item.Key, item.Value))
                .OrderBy(item => item.Name, StringComparer.Ordinal).ThenBy(item => item.DepartmentId)] : null);
    }

    /// <summary>
    /// AG-031: "Onaylarım" completes a decided order without naming its service orders, so they are the versions whose lines were decided
    /// up to <paramref name="expectedVersion"/>. A retry finds the same ones, because recorded decisions do not change. Null: not such an order.
    /// </summary>
    private async Task<IReadOnlyList<PurchaseMixedOrderApprovalSelectionV1>?> ReadDecidedServicesAsync(Scope scope, Guid orderId, long expectedVersion,
        CancellationToken cancellationToken)
    {
        if (lineApprovalPolicies is null) return null;
        var policy = await ReadLineApprovalPolicyAsync(scope, cancellationToken);
        if (!policy.Enabled) return null;
        var stored = await GuardedAsync(scope, bindings.ApprovePermission, () => store.FindOrderWithServiceLinesAsync(orderId, cancellationToken), cancellationToken);
        if (stored?.Order is not { ServiceMemberships.Count: > 0 } order
            || (order.Status == PurchaseOrderStatus.Draft && !PurchaseOrderLineWorkStepV1.ReadyToComplete(order, policy))) return null;
        var lines = order.ApprovalLines();
        var selected = new List<PurchaseMixedOrderApprovalSelectionV1>();
        var reopenedAt = order.ServicePriceRevisions.Select(item => item.OrderVersionAfter).Concat(order.SupplierRevisions.Select(item => item.OrderVersionAfter))
            .Where(version => version <= expectedVersion).DefaultIfEmpty().Max();
        foreach (var member in order.ServiceMemberships)
        {
            // A document an earlier approval dropped whole gets no decision in this round; it is selected as it stands.
            var seen = order.LineDecisionHistory.LastOrDefault(item => item.OrderVersionAfter > reopenedAt && item.OrderVersionAfter <= expectedVersion
                    && item.Service?.ServiceOrderId == member.ServiceOrderId)?.Service
                ?? lines.FirstOrDefault(line => line.IsDropped && line.Service?.ServiceOrderId == member.ServiceOrderId)?.Service;
            // ALS-D165: a document whose lines all kept their approvals got no decision in this round; it is the version of the completion.
            var version = seen?.ServiceOrderVersion ?? (order.Approval is { } completed ? order.ServiceOrderVersionAt(member.ServiceOrderId, completed.ApprovedAtUtc)
                : lines.FirstOrDefault(line => line.Service?.ServiceOrderId == member.ServiceOrderId)?.Service!.ServiceOrderVersion);
            if (version is not { } known) return null;
            selected.Add(new(member.ServiceOrderId, known.ToString(CultureInfo.InvariantCulture),
                [.. lines.Where(line => line.Service?.ServiceOrderId == member.ServiceOrderId).Select(line => line.Id)]));
        }

        return selected;
    }

    /// <summary>
    /// ALS-D129 is replaced, not joined: while the lines are decided one by one nobody approves the order over their approvers.
    /// ALS-D164: an order with bound service orders (<paramref name="mixed"/>) is completed with this same approval once
    /// every line is decided, so that its documents and its receipt are written in one save.
    /// </summary>
    private async Task RequireWholeOrderApprovalAsync(Scope scope, CancellationToken cancellationToken, PurchaseOrder? mixed = null)
    {
        var policy = await ReadLineApprovalPolicyAsync(scope, cancellationToken);
        if (!policy.Enabled)
        {
            // The order's one approval is then every line's approval, whatever was decided while the lines had their own.
            mixed?.RequireNotOneOfItsAuthors(scope.ActorId.Trim());
            return;
        }

        if (mixed is not null && PurchaseOrderLineWorkStepV1.ReadyToComplete(mixed, policy)) return;
        throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineApprovalRequired,
            [new("lines", mixed is null ? "line_approval_enabled" : "lines_undecided")]);
    }

    /// <summary>ASSUMPTION-ALSD165-1: an author's refusal says so when nobody else may approve either. Not terminal: a new approver may come.</summary>
    private async Task RequireAnotherOrderApproverAsync(Scope scope, string? permission, IReadOnlyList<string> authors, CancellationToken cancellationToken)
    {
        if (await NoOtherOrderApproverAsync(scope, permission, authors, cancellationToken))
            throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineNoOtherApprover, [new("preparedBy", "no_other_approver")]);
    }

    private async Task<bool> NoOtherOrderApproverAsync(Scope scope, string? permission, IReadOnlyList<string> authors, CancellationToken cancellationToken)
    {
        if (orderApprovers is null || authors.Count == 0) return false;
        IReadOnlyCollection<string>? people;
        try { people = await orderApprovers.ListAsync(scope.CompanyId, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is not UnauthorizedAccessException) { people = null; }
        await RequireStillAsync(scope, permission, cancellationToken);
        return people is not null && people.All(person => authors.Contains(person, StringComparer.Ordinal));
    }

    private async Task<PurchaseOrderLineApprovalPolicyV1> ReadLineApprovalPolicyAsync(Scope scope, CancellationToken cancellationToken)
    {
        // Not wired by the host: the company has no such setting, so the order keeps its one approval.
        if (lineApprovalPolicies is null) return PurchaseOrderLineApprovalPolicyV1.Disabled(scope.CompanyId);
        PurchaseOrderLineApprovalPolicyV1? policy;
        try
        {
            policy = await lineApprovalPolicies.ReadAsync(scope.CompanyId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is not UnauthorizedAccessException)
        {
            throw new PurchasingServiceException(503, PurchasingProblemCodesV1.OrderLineApprovalPolicyUnavailable);
        }

        return policy is not null && policy.CompanyId == scope.CompanyId
            ? policy
            : throw new PurchasingServiceException(503, PurchasingProblemCodesV1.OrderLineApprovalPolicyUnavailable);
    }

    private string? LineDecisionPermission(PurchaseOrderLineApprovalKind kind, PurchaseOrderLineApprovalStep step) => (kind, step) switch
    {
        (PurchaseOrderLineApprovalKind.Stock, PurchaseOrderLineApprovalStep.Owner) => bindings.ApprovePermission,
        (PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalStep.Owner) => bindings.LineApproveDepartmentPermission,
        (PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalStep.GeneralManager)
            or (PurchaseOrderLineApprovalKind.Investment, PurchaseOrderLineApprovalStep.GeneralManager or PurchaseOrderLineApprovalStep.SecondManager)
            => bindings.LineApproveInvestmentPermission,
        _ => throw new PurchasingServiceException(400, "validation_failed"),
    };

    private static void RequireLineApprover(PurchaseOrder order, Guid lineId, PurchaseOrderLineApprovalKind kind, PurchaseOrderLineApprovalStep step,
        PurchaseOrderLineApprovalPolicyV1 policy, string actor, long expectedVersion)
    {
        // A stale version, a missing line and a technical line are the domain's own refusals.
        if (order.Version != expectedVersion || order.FindApprovalLine(lineId) is not { } line) return;
        var actual = PurchaseOrderLineWorkStepV1.KindOf(line);
        if (actual is null) return;
        if (actual != kind)
            throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalStepMismatch, "Satırın türü onaylayanın gördüğü tür değil.");
        var answer = PurchaseOrderLineApproverRuleV1.Of(order, line, step, policy, actor);
        if (answer.UndefinedField is { } field) throw ApproverUndefined(field);
        if (PurchaseOrderLineApproverRuleV1.NobodyLeft(order, line, step, policy))
            throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineNoOtherApprover, [new("preparedBy", "no_other_approver")]);
        if (!answer.MayDecide) throw new PurchasingServiceException(403, "forbidden");
    }

    private static string RequireResponsible(PurchaseOrderLineApprovalPolicyV1 policy, Guid departmentId) =>
        policy.DepartmentResponsibles.TryGetValue(departmentId, out var responsible) && !string.IsNullOrWhiteSpace(responsible)
            ? responsible
            : throw ApproverUndefined("departmentId");

    private static PurchasingServiceException ApproverUndefined(string field) =>
        new(409, PurchasingProblemCodesV1.OrderLineApproverUndefined, [new(field, "not_defined")]);

    private static T ParseChoice<T>(string? text) where T : struct, Enum
    {
        try { return PurchaseOrderLineApprovalJsonV1.Parse<T>(text); }
        catch (JsonException) { throw new PurchasingServiceException(400, "validation_failed"); }
    }

    private static PurchaseOrderLineApprovalView LineView(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy)
    {
        var current = order.DecisionsOn(line);
        string? next = null, blocked = null;
        var status = line.IsDropped || order.IsRejected(line) ? "Rejected" : "Approved";
        if (order.Status == PurchaseOrderStatus.Draft && policy.Enabled && status == "Approved")
        {
            try
            {
                var step = order.NextLineApprovalStep(line.Id, policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira);
                next = step?.ToString();
                // The first step can wait although the line cannot be finished: its missing limit is shown before anyone decides.
                if (line.IsService && policy.Limits is null) blocked = PurchasingRuleCodes.LineApprovalLimitMissing;
                else if (step is { } waiting && PurchaseOrderLineApproverRuleV1.Of(order, line, waiting, policy, string.Empty) is { UndefinedField: not null })
                    blocked = PurchasingProblemCodesV1.OrderLineApproverUndefined;
                else if (step is { } known && PurchaseOrderLineApproverRuleV1.NobodyLeft(order, line, known, policy))
                    blocked = PurchasingProblemCodesV1.OrderLineNoOtherApprover;
            }
            catch (PurchasingRuleException exception)
            {
                blocked = exception.Code;
            }

            // ALS-D160: nobody independent being left is a wait with its reason, not a setting or a line to correct.
            status = blocked is not null and not PurchasingProblemCodesV1.OrderLineNoOtherApprover ? "Blocked" : next is not null ? "Waiting" : "Approved";
        }

        return new(line.Id, PurchaseOrderLineWorkStepV1.KindOf(line)?.ToString(), line.DepartmentId, status, next, blocked,
            [.. order.LineDecisionHistory.Where(item => item.LineId == line.Id).Select(item => new PurchaseOrderLineDecisionView(
                Text(item.OrderVersionAfter), item.Step.ToString(), item.Approved, item.DecidedBy, item.DecidedAtUtc, item.Reason, current.Contains(item), item.Service?.WholeDocument == true))],
            line.Service?.ServiceOrderId);
    }

    private static string Text(long version) => version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<PurchaseOrderResponse> LineApprovalAsync(Scope scope, string? permission, Guid orderId, Guid lineId, object wire,
        PurchasingCommandMetadata metadata, string commandName, PurchasingMutationAudit audit,
        Action<PurchaseOrder, PurchaseOrderLineApprovalPolicyV1, IReadOnlyDictionary<Guid, PurchaseOrderLineTheoreticalKilograms>, DateTimeOffset> transition,
        bool readsKilograms, long expectedVersion, CancellationToken cancellationToken)
    {
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        // The line is part of the address, so the same key on another line is another request.
        var requestHash = PurchasingRequestHash.Compute(commandName, orderId, new { lineId, request = wire });
        var envelope = Envelope(scope, metadata, permission!);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null) return ReplayedOrder(replay, disclosure);
        if (orderId == Guid.Empty || lineId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");

        var policy = await GuardedAsync(scope, permission, () => ReadLineApprovalPolicyAsync(scope, cancellationToken), cancellationToken);
        if (!policy.Enabled)
            throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineApprovalDisabled, [new("lines", "line_approval_disabled")]);
        var kilograms = readsKilograms
            ? await ReadTheoreticalKilogramsAsync(scope, orderId, expectedVersion, cancellationToken, permission)
            : new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>();
        await RequireStillAsync(scope, permission, cancellationToken);
        PurchasingOrderStoreResult? result;
        try
        {
            result = commandName == PurchasingCommands.OrderLineDecideV1
                ? await store.MutateOrderGuardedAsync(envelope, requestHash, commandName, orderId,
                    (order, now) => transition(order, policy, kilograms, now), audit, FenceAsync, cancellationToken)
                : await store.MutateOrderAsync(envelope, requestHash, commandName, orderId,
                    (order, now) => transition(order, policy, kilograms, now), audit, cancellationToken);
        }
        catch (PurchasingVersionConflictException)
        {
            return await RefusedAsync(PurchasingProblemCodesV1.VersionConflict, "expectedVersion", "version_conflict");
        }
        catch (PurchasingRuleException exception)
        {
            switch (exception.Code)
            {
                case PurchasingRuleCodes.LineNotFound:
                    throw new PurchasingServiceException(404, "not_found");
                case PurchasingRuleCodes.OrderNotDraft:
                    return await RefusedAsync(PurchasingProblemCodesV1.OrderState, "status", exception.Code);
                case PurchasingRuleCodes.OrderRejected:
                    return await RefusedAsync(PurchasingProblemCodesV1.OrderRejected, "status", exception.Code);
                case PurchasingRuleCodes.OrderExchangeRateRequired:
                    return await RefusedAsync(PurchasingProblemCodesV1.OrderExchangeRateRequired, "exchangeRate", exception.Code);
                case PurchasingRuleCodes.OrderSameActor or PurchasingRuleCodes.OrderMakerUnknown or PurchasingRuleCodes.OrderNotPreparer
                    or PurchasingRuleCodes.LineApprovalSameActor:
                    // The wire codes are the rule codes' own texts (pinned by the contract test).
                    return await RefusedAsync(exception.Code, "actor", exception.Code);
                case PurchasingRuleCodes.LineApprovalStepMismatch or PurchasingRuleCodes.LineAlreadyDecided:
                    return await RefusedAsync(exception.Code, "step", exception.Code);
                case PurchasingRuleCodes.LineServiceStarted:
                    throw new PurchasingServiceException(409, exception.Code, [new("lineId", exception.Code)]);
                case PurchasingRuleCodes.LineApprovalKindRequired:
                    throw new PurchasingServiceException(409, exception.Code, [new("kind", exception.Code)]);
                case PurchasingRuleCodes.LineApprovalLimitMissing or PurchasingRuleCodes.LineApprovalAmountUnknown:
                    throw new PurchasingServiceException(409, exception.Code, [new("limit", exception.Code)]);
                case PurchasingRuleCodes.LineApprovalKindInvalid:
                    throw new PurchasingServiceException(422, exception.Code, [new("kind", exception.Code)]);
                case PurchasingRuleCodes.OrderRejectionReasonRequired or PurchasingRuleCodes.OrderRejectionReasonTooLong:
                    throw new PurchasingServiceException(422, exception.Code, [new("reason", exception.Code)]);
                case PurchasingRuleCodes.TheoreticalKilogramsMissing:
                    throw new PurchasingServiceException(422, PurchasingProblemCodesV1.TheoreticalKilogramsMissing, [new("lines", exception.Code)]);
                default:
                    throw new PurchasingServiceException(422, "validation_failed", [new("order", exception.Code)]);
            }
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code is PurchasingStoreCodes.SourceRequestNotApproved or PurchasingStoreCodes.RequestLineOverSourced)
        {
            // The last decision approves the order, under the request rules of every approval.
            var code = exception.Code == PurchasingStoreCodes.SourceRequestNotApproved
                ? PurchasingProblemCodesV1.RequestState
                : PurchasingProblemCodesV1.RequestLineOverSourced;
            return await TerminalAsync(scope, permission, envelope, requestHash, commandName,
                new PurchasingTerminalRefusal(409, code, exception.Errors.Count > 0 ? exception.Errors : [new("lines", exception.Code)]),
                replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedOrder(won, disclosure);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new PurchasingServiceException(404, "not_found")
            : OrderResponse(result.Order, result.Outcome == PurchasingWriteOutcome.Replayed, result.OriginalCorrelationId, disclosure);

        async Task FenceAsync(CancellationToken token)
        {
            await RequireStillAsync(scope, permission, token);
            var current = await ReadLineApprovalPolicyAsync(scope, token);
            if (current.Version != policy.Version || current.Enabled != policy.Enabled)
                throw new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange, [new("policy", "line_approval_policy_changed")]);
        }

        Task<PurchaseOrderResponse> RefusedAsync(string code, string field, string fieldCode) =>
            TerminalAsync(scope, permission, envelope, requestHash, commandName, new PurchasingTerminalRefusal(409, code, [new(field, fieldCode)]),
                replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
    }
}
