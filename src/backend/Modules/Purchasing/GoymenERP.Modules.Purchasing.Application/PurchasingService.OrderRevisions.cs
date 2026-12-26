using System.Globalization;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D9 with ALS-D18 and kural: an approved order gets its missing price, another price, certificate request or exchange rate by a proposal under <c>purchasing.orders.revise</c> and
/// another person's approval under <c>purchasing.orders.approve</c>. The approved revision stays in force in between and nothing waits for it
/// but the invoice. Both need the price-read permission: nobody proposes or approves a price they may not see.
/// </summary>
public sealed partial class PurchasingService : IPurchaseOrderRevisionServiceV1
{
    private IPurchaseOrderRevisionStoreV1 OrderRevisions => store as IPurchaseOrderRevisionStoreV1 ?? throw new PurchasingServiceException(503, "service_unavailable");

    public async Task<PurchaseOrderRevisionsViewV1> GetOrderRevisionsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
        return await OrderRevisionsViewAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
    }

    public Task<PurchaseOrderRevisionResponseV1> RequestOrderRevisionAsync(Guid orderId, RequestPurchaseOrderRevisionV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OrderRevisionCommandAsync(orderId, PurchasingCommands.OrderRevisionRequestV1, bindings.RevisePermission, request, metadata, showsPrice: true,
            async (scope, envelope, hash, fence, token) =>
            {
                var current = await GuardedAsync(scope, bindings.RevisePermission, () => store.FindOrderAsync(orderId, token), token)
                    ?? throw new PurchasingServiceException(404, "not_found");
                if (current.Order.Money is not null && request.CurrencyId is not null)
                    throw new PurchasingServiceException(400, "validation_failed", [new("currencyId", "order_has_currency")]);
                var money = await ResolveOrderMoneyAsync(scope, request.CurrencyId, current.EffectiveOn, token, bindings.RevisePermission);
                // An order is not left in a foreign currency without a rate.
                if (money is not null && money.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira && request.ExchangeRate is null)
                    throw new PurchasingRuleException(PurchaseOrder.RevisionRateRequired, "Dövizli siparişin kuru da gerekir.");
                PurchaseOrderExchangeRate? rate = request.ExchangeRate is not { } named ? null
                    : TryParseExchangeRate(named.Rate, out var number) ? new(number, SettingsCurrencyIdentitiesV1.TurkishLira, PurchaseOrderExchangeRateKind.TcmbForexSelling,
                        named.RateDate, PurchaseOrderExchangeRateSource.Manual, null)
                    : throw new PurchasingRuleException(PurchasingRuleCodes.OrderExchangeRateInvalid, "Kur okunamadı.");
                var policy = await ReadLineApprovalPolicyAsync(scope, token);
                return await OrderRevisions.RequestOrderRevisionAsync(orderId, ParseVersion(request.ExpectedVersion), facts =>
                {
                    var order = facts.Parent.Order;
                    var plan = order.PlanRevision([.. request.Prices.Select((item, index) =>
                    {
                        var line = order.Lines.SingleOrDefault(candidate => candidate.Id == item.LineId)
                            ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı.");
                        return (item.LineId, RevisedPrice(item.Price, line.UnitId, $"prices[{index}].price"));
                    })], money, facts.InvoicedLineIds, request.Certificates?.Select(item => (item.LineId, item.CertificateRequest)).ToArray(), rate);
                    RequireOneRevisionApproval(order, plan, policy);
                    return plan;
                }, request.Reason, envelope, hash, fence, token);
            }, cancellationToken);
    }

    public Task<PurchaseOrderRevisionResponseV1> DecideOrderRevisionAsync(Guid orderId, Guid revisionId, DecidePurchaseOrderRevisionV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OrderRevisionCommandAsync(orderId, PurchasingCommands.OrderRevisionDecideV1, bindings.ApprovePermission, new { revisionId, request }, metadata,
            showsPrice: request.Approved, (scope, envelope, hash, fence, token) => OrderRevisions.DecideOrderRevisionAsync(orderId, revisionId, request, envelope, hash,
                async (order, plan, guarded) => RequireOneRevisionApproval(order, plan, await ReadLineApprovalPolicyAsync(scope, guarded)), fence, token), cancellationToken);
    }

    /// <summary>
    /// While lines are decided one by one a stock line has one approval, the one asked for here; an expense line's department and investment
    /// steps with their limits are not taken over by it (ALS-D136, ALS-D140), so neither its price nor the rate that turns it into lira is revised past
    /// them. The first rate of an order that had no currency moves no amount anybody decided.
    /// </summary>
    private static void RequireOneRevisionApproval(PurchaseOrder order, PurchaseOrderRevisionPlan plan, PurchaseOrderLineApprovalPolicyV1 policy)
    {
        if (policy.Enabled && (plan.Prices.Any(item => order.Lines.Any(line => line.Id == item.LineId && line.IsService)) || plan is { Rate: not null, Money: null } && order.RateMovesExpenseLine()))
            throw new PurchasingRuleException(PurchaseOrder.RevisionNeedsLineApproval, "Bölüm ya da yatırım onayı isteyen satırın fiyatı ve kuru bu yolla değişmez.");
    }

    private static PurchaseOrderLinePrice RevisedPrice(PurchaseOrderLinePriceRequest price, Guid unitId, string field)
    {
        return new(Money(price.UnitPrice), price.PriceUnitId ?? unitId, Percent(price.DiscountPercent, PurchasingRuleCodes.DiscountPercentOutOfRange),
            price.DiscountAmount is { } discount ? Money(discount) : null, Percent(price.DeferralPercent, PurchasingRuleCodes.DeferralPercentOutOfRange),
            price.DeferralAmount is { } deferral ? Money(deferral) : null);
        decimal Money(string text) => ReadPriceText(text, PurchaseOrderMoney.MaximumPriceScale, PurchasingRuleCodes.PriceScaleExceeded, field);
        decimal? Percent(string? text, string code) => text is null ? null : ReadPriceText(text, PurchaseOrderLinePrice.PercentScale, code, field);
    }

    private async Task<PurchaseOrderRevisionResponseV1> OrderRevisionCommandAsync(Guid orderId, string command, string? permission, object hashed,
        PurchasingCommandMetadata metadata, bool showsPrice, Func<Scope, PurchasingWriteEnvelope, string, Func<CancellationToken, Task>, CancellationToken,
            Task<PurchaseOrderRevisionWriteV1?>> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        var hash = PurchasingRequestHash.Compute(command, orderId, hashed);
        var envelope = Envelope(scope, metadata, permission!);
        PurchaseOrderRevisionWriteV1? written;
        try
        {
            written = await OrderRevisions.FindOrderRevisionStepAsync(envelope, hash, cancellationToken);
            if (written is null)
            {
                // A recorded refusal of this key is repeated; the steps themselves are found above.
                if (await FindReplayAsync(scope, permission, envelope, hash, command, cancellationToken) is { } earlier) ThrowIfRefusal(earlier);
                await FenceAsync(cancellationToken);
                written = await write(scope, envelope, hash, FenceAsync, cancellationToken);
            }
        }
        catch (PurchasingVersionConflictException) { return await RefusedAsync(PurchasingProblemCodesV1.VersionConflict, "expectedVersion", "version_conflict"); }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderNotApproved)
        { return await RefusedAsync(PurchasingProblemCodesV1.OrderState, "status", exception.Code); }
        // What the person can put right in the form, or the company in its settings, is not kept under the key.
        catch (PurchasingRuleException exception) when (exception.Code is PurchaseOrder.RevisionNothingChanged or PurchaseOrder.RevisionCurrencyRequired
            or PurchaseOrder.RevisionRateRequired or PurchaseOrder.RevisionNeedsLineApproval)
        { throw new PurchasingServiceException(422, exception.Code, [new("prices", exception.Code)]); }
        catch (PurchasingRuleException exception) when (exception.Code.StartsWith("purchasing_order_revision_", StringComparison.Ordinal))
        { return await RefusedAsync(exception.Code, "prices", exception.Code); }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderExchangeRateInvalid or PurchasingRuleCodes.OrderExchangeRateNotApplicable)
        {
            throw new PurchasingServiceException(422, exception.Code == PurchasingRuleCodes.OrderExchangeRateInvalid ? PurchasingProblemCodesV1.OrderExchangeRateInvalid
                : PurchasingProblemCodesV1.OrderExchangeRateNotApplicable, [new("exchangeRate", exception.Code)]);
        }
        catch (PurchasingRuleException exception) { throw new PurchasingServiceException(422, "validation_failed", [new("prices", exception.Code)]); }
        catch (PurchasingStoreException exception) { throw Store(exception); }

        if (written is null) throw new PurchasingServiceException(404, "not_found");
        return new(written.RevisionId, await OrderRevisionsViewAsync(scope, permission, orderId, cancellationToken), written.IsReplay, written.OriginalCorrelationId);

        async Task FenceAsync(CancellationToken token)
        {
            await RequireStillAsync(scope, permission, token);
            if (showsPrice && await DiscloseAsync(scope, token) != PurchasingPriceDisclosureV1.Visible) throw new PurchasingServiceException(403, "forbidden");
        }

        Task<PurchaseOrderRevisionResponseV1> RefusedAsync(string code, string field, string fieldCode) => TerminalAsync<PurchaseOrderRevisionResponseV1>(scope, permission,
            envelope, hash, command, new PurchasingTerminalRefusal(409, code, [new(field, fieldCode)]),
            _ => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange), cancellationToken);
    }

    private async Task<PurchaseOrderRevisionsViewV1> OrderRevisionsViewAsync(Scope scope, string? permission, Guid orderId, CancellationToken cancellationToken)
    {
        var facts = await GuardedAsync(scope, permission, () => OrderRevisions.ReadOrderRevisionsAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        var policy = await GuardedAsync(scope, permission, () => ReadLineApprovalPolicyAsync(scope, cancellationToken), cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken); var visible = disclosure == PurchasingPriceDisclosureV1.Visible;
        var revising = await MayAsync(bindings.RevisePermission); var approving = await MayAsync(bindings.ApprovePermission);
        await RequireStillAsync(scope, permission, cancellationToken);
        var order = facts.Parent.Order; var reader = scope.ActorId.Trim();
        var pending = facts.Revisions.Any(item => item.Approved is null);
        var lines = order.Lines.Select((line, index) => (Line: line, LineNo: index + 1)).ToArray();
        var revisable = lines.Where(item => order.IsRevisable(item.Line)).Select(item => new PurchaseOrderRevisableLineV1(item.Line.Id, item.LineNo, item.Line.ProductId,
            item.Line.UnitId, Text(item.Line.Quantity), Text(item.Line.AcceptedQuantity), item.Line.Price is null, visible ? PriceView(item.Line, order.Money) : null,
            facts.InvoicedLineIds.Contains(item.Line.Id) ? PurchaseOrderRevisionLineStatesV1.Invoiced
                : policy.Enabled && item.Line.IsService ? PurchaseOrderRevisionLineStatesV1.NeedsLineApproval : PurchaseOrderRevisionLineStatesV1.Open, order.IsCertificateRevisable(item.Line) ? item.Line.CertificateRequest : null)).ToArray();
        var foreign = order.Money is { } money && money.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira;
        var rateState = !foreign || revisable.Length == 0 ? PurchaseOrderRevisionRateStatesV1.NotApplicable
            : facts.InvoicedLineIds.Count > 0 ? PurchaseOrderRevisionRateStatesV1.Invoiced
            : policy.Enabled && order.RateMovesExpenseLine() ? PurchaseOrderRevisionRateStatesV1.NeedsLineApproval : PurchaseOrderRevisionRateStatesV1.Open;
        return new(order.Id, Text(order.Version), order.RevisionNo, disclosure, CurrencyView(order.Money), Rate(order.ExchangeRate), rateState,
            revising && visible && !pending && (rateState == PurchaseOrderRevisionRateStatesV1.Open
                || revisable.Any(line => line.State == PurchaseOrderRevisionLineStatesV1.Open || line.CertificateRequest is not null)), revisable, [.. facts.Revisions.Select(Item)]);

        static PurchaseOrderRevisionRateValueV1? Rate(PurchaseOrderExchangeRate? rate) => rate is null ? null : new(rate.Rate.ToString(CultureInfo.InvariantCulture), rate.RateDay);

        async Task<bool> MayAsync(string? name)
        {
            var measured = await authority.RevalidatePermissionScopeAsync(name!, scope.CompanyId, cancellationToken);
            return measured.IsGranted && measured.IsCompanyWide;
        }

        PurchaseOrderRevisionItemV1 Item(PurchaseOrderRevisionRecordV1 item)
        {
            var waiting = item.Approved is null; var changed = waiting && !order.StillRevises(item.Plan, facts.InvoicedLineIds);
            var number = waiting ? order.RevisionNo + 1 : order.OrderRevisions.SingleOrDefault(applied => applied.RevisionId == item.RevisionId)?.RevisionNo;
            var currency = item.Plan.Money?.ToMoney() ?? order.Money;
            return new(item.RevisionId, number, item.Approved switch { null => "Requested", true => "Approved", false => "Refused" }, currency?.CurrencyCode,
                [.. item.Plan.Prices.Select(price => (Price: price, Own: lines.Single(line => line.Line.Id == price.LineId))).Select(price =>
                    new PurchaseOrderRevisionPriceViewV1(price.Price.LineId, price.Own.LineNo, price.Price.PreviousPrice is null,
                        visible ? PriceView(price.Own.Line, price.Price.PreviousPrice, currency) : null, visible ? PriceView(price.Own.Line, price.Price.Price, currency) : null))],
                [.. (item.Plan.Certificates ?? []).Select(entry => new PurchaseOrderRevisionCertificateViewV1(entry.LineId, lines.Single(line => line.Line.Id == entry.LineId).LineNo,
                    entry.Previous, entry.Current))], item.Plan.Rate is { } rate ? new(Rate(rate.Previous), Rate(rate.Current)!) : null,
                item.Reason, item.RequestedAtUtc, item.DecisionReason, item.DecidedAtUtc, changed,
                approving && visible && waiting && !changed && IndependentPersonV1.MayDecide(reader, order.RevisionWorkers(item.Plan, item.RequestedBy)),
                approving && waiting);
        }
    }
}
