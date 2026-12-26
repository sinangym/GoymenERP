using System.Globalization;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Requests;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// The purchasing use cases (PUR-4a). The route binds nothing but the server context; this service
/// decides, the Sales draft service's way:
/// <list type="bullet">
/// <item><b>Authority</b>: a fresh central measurement of the Purchasing name (#276) before anything is
/// read (ADR-011 §5), after every awaited owner read, and right before the single save; none after the
/// commit (S03).</item>
/// <item><b>Replay</b> (§2–§4, §7): the attempt of (company, command, key hash) answers first.</item>
/// <item><b>Owners, in order</b> (an order): the Cari supplier account (party + account, active, this
/// company, Supplier role) → the APPROVED source request of this company (A1-1, ALS-D2/ALS-D16), whose lines a bound line must
/// match (product, unit) → per line the Product owner's purchase eligibility (fail-closed 503 until the
/// Product owner publishes it, ÜRÜN #288 P3-3) → the Settings kilogram profile through
/// <see cref="PurchaseUnitVerifier"/> (Ö2 scale, never rounded). This is the first command handler, so the
/// verifier-before-line contract becomes an invariant here (README PUR-3 dependency_wait).</item>
/// <item><b>Terminal refusals</b> (§7): a stale version, a wrong state, a stale product version and the
/// Σ-shares rule at approval (Sinan #66 5738113623 §1) are recorded under the key and replayed.</item>
/// <item><b>Not here</b>: nothing physical (receipt, kantar, stock-in are PUR-4b + Inventory T09), no tax, exchange
/// rate or totals (later A2a slices; the A2a-1 line price is <c>PurchasingService.Pricing.cs</c>), no approval policy (§8),
/// no re-approval after a breakdown (§8).</item>
/// </list>
/// </summary>
public sealed partial class PurchasingService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation,
    IPurchasingPartyAccountPortV1 accounts,
    IProductPurchaseEligibilityPortV1? products,
    PurchaseUnitVerifier units,
    IPurchasingStore store,
    PurchasingServiceBindings bindings,
    TimeProvider timeProvider,
    IPurchaseGoodsReceiptTransactionV1? goodsReceipts = null,
    IPurchaseGoodsReceiptReadsV1? receiptReads = null,
    ISettingsPrerequisiteProvider? moneyProfiles = null,
    ISettingsMoneyCandidateReaderV2? currencyCandidates = null,
    ISettingsLineTaxResolverV1? lineTaxes = null,
    IPurchaseRequestSalesSourcePortV1? salesSources = null,
    IPurchaseGoodsReceiptBatchStore? batchStore = null,
    IPurchaseGoodsReceiptBatchTransactionV1? batchTransactions = null,
    IPurchaseGoodsReceiptPolicyReadPortV1? receiptPolicy = null,
    IPurchaseLabelCodeRegisterReadPortV1? labelRegister = null,
    ISettingsExchangeRateResolverV1? exchangeRates = null,
    IPurchaseFutureAllocationLinkParticipantV1? allocationLinks = null,
    IPurchaseSupplierReturnStore? returnStore = null,
    IPurchaseSupplierReturnTransactionV1? returnTransactions = null,
    IPurchaseSupplierReturnInvoiceCostReadPortV1? returnInvoiceCosts = null,
    PurchaseSupplierReturnPolicyV1? returnPolicy = null,
    IPurchaseReceiptReversalTransactionV1? receiptReversals = null,
    IPurchaseReceiptReversalBatchTransactionV1? receiptReversalBatches = null,
    IPurchaseSupplierReturnCostSourceReadPortV1? returnCostSources = null,
    IPurchaseTheoreticalKilogramsPerUnitPortV1? theoreticalKilograms = null,
    IPurchaseSupplierReturnLineageReadPortV1? returnLineage = null,
    IPurchaseServiceOrderApprovalPreparationV1? serviceApprovalPreparation = null,
    ISettingsGoodsReceiptOverdeliveryPolicyProviderV1? overdeliveryPolicies = null,
    IPurchaseProductPieceUnitPortV1? productPieceUnits = null,
    IPurchaseOrderLineApprovalPolicyPortV1? lineApprovalPolicies = null,
    IPurchaseOrderApproverListPortV1? orderApprovers = null,
    IPurchaseUnreturnedMaterialReadPortV1? unreturnedMaterials = null) : IPurchasingService, IPurchasingOrderRecordReadSourceV1,
    IPurchaseGoodsReceiptServiceV1, IPurchaseGoodsReceiptQuantityComparisonServiceV1, IPurchaseGoodsReceiptBatchServiceV1,
    IPurchaseSupplierReturnServiceV1, IPurchaseReceiptReversalServiceV1, IPurchaseReceiptReversalBatchServiceV1
{
    private const int DefaultPageSize = 50;
    private const int MaximumPageSize = 100;
    private const int MaximumCursorLength = 8192;
    private const int MaximumProductVersionLength = 64;
    // decimal(18,3): at most 15 integer digits; a wider text is refused at the wire, never a provider exception at the save (FİNANS #350 P3-2).
    private const int MaximumIntegerDigits = 15;

    // ---- requests -------------------------------------------------------------------------------

    public async Task<PurchaseRequestResponse> CreateRequestAsync(CreatePurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var scope = await RequireAsync(bindings.CreatePermission, cancellationToken);
        var requestHash = PurchasingRequestHash.Compute(PurchasingCommands.RequestCreateV1, request);
        var envelope = Envelope(scope, metadata, bindings.CreatePermission!);
        var replay = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestCreateV1, cancellationToken);
        if (replay is not null)
        {
            return ReplayedRequest(replay);
        }

        await RequireOpenLineSourcesAsync(request, cancellationToken);
        var lines = new List<(PurchaseRequestLineRequest Line, string ProductVersion, Quantity Quantity)>(request.Lines.Count);
        try
        {
            for (var index = 0; index < request.Lines.Count; index++)
            {
                var line = request.Lines[index];
                var (productVersion, isService) = await ReadProductAsync(scope, envelope, requestHash, PurchasingCommands.RequestCreateV1, line.ProductId,
                    line.ExpectedProductVersion, line.UnitId, request.EffectiveOn, index, cancellationToken);
                var quantity = await VerifyUnitAsync(scope, bindings.CreatePermission, line.UnitId, line.Quantity, request.EffectiveOn, $"lines[{index}]",
                    cancellationToken, isService);
                lines.Add((line, productVersion, quantity));
            }
        }
        catch (ReplayWinnerException winner)
        {
            return ReplayedRequest(winner.Replay);
        }

        // The last fence that can still prevent the write; none after the commit.
        await RequireStillAsync(scope, bindings.CreatePermission, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var versions = lines.ToDictionary(item => item.Line.LineId, item => item.ProductVersion);
        PurchasingRequestStoreResult stored;
        try
        {
            stored = await store.StoreRequestAsync(envelope, requestHash, request.EffectiveOn, () =>
            {
                // A1-1: the creator is the request's preparer, the first maker of hazırlayan ≠ onaylayan (ALS-D2).
                var purchaseRequest = PurchaseRequest.Create(Guid.NewGuid(), scope.CompanyId, scope.ActorId.Trim(), now);
                foreach (var (line, _, quantity) in lines)
                {
                    purchaseRequest.AddLine(purchaseRequest.Version, line.LineId, line.ProductId, line.UnitId, quantity, now, SourceOf(line.Source, salesLineVerified: true),
                        line.CertificateRequest ?? MaterialCertificateRequestsV1.NotSpecified);
                }

                return purchaseRequest;
            }, versions, cancellationToken);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new("request", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestCreateV1, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedRequest(won);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return RequestResponse(stored.Request, stored.Outcome == PurchasingWriteOutcome.Replayed, stored.OriginalCorrelationId);
    }

    public async Task<PurchaseRequestResponse> SubmitRequestAsync(Guid requestId, SubmitPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.CreatePermission, cancellationToken);
        await RequireVisibleRequestAsync(scope, bindings.CreatePermission, requestId, cancellationToken);
        var expectedVersion = ParseVersion(request.ExpectedVersion);
        var requestHash = PurchasingRequestHash.Compute(PurchasingCommands.RequestSubmitV1, requestId, request);
        var envelope = Envelope(scope, metadata, bindings.CreatePermission!);
        var replay = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestSubmitV1, cancellationToken);
        if (replay is not null)
        {
            return ReplayedRequest(replay);
        }

        if (requestId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        await RequireStillAsync(scope, bindings.CreatePermission, cancellationToken);
        var submitter = scope.ActorId.Trim();
        PurchasingRequestStoreResult? result;
        try
        {
            // A1-1: the submitter is the second maker of hazırlayan ≠ onaylayan (ALS-D2).
            result = await store.MutateRequestAsync(envelope, requestHash, PurchasingCommands.RequestSubmitV1, requestId,
                (purchaseRequest, _, now) => purchaseRequest.Submit(expectedVersion, submitter, now),
                new PurchasingMutationAudit("purchasing.purchase-request.submitted.v1", "Submit", "Satınalma talebi gönderildi"), cancellationToken);
        }
        catch (PurchasingVersionConflictException)
        {
            return await TerminalAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestSubmitV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.VersionConflict, [new("expectedVersion", "version_conflict")]), ReplayedRequest, cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.RequestNotDraft)
        {
            return await TerminalAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestSubmitV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.RequestNotDraft, [new("status", exception.Code)]), ReplayedRequest, cancellationToken);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new("request", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.RequestSubmitV1, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedRequest(won);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new PurchasingServiceException(404, "not_found")
            : RequestResponse(result.Request, result.Outcome == PurchasingWriteOutcome.Replayed, result.OriginalCorrelationId);
    }

    public async Task<PurchaseRequestDetailView> GetRequestDetailAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleRequestAsync(scope, bindings.ReadPermission, requestId, cancellationToken);
        if (requestId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        StoredPurchaseRequest? stored;
        try
        {
            stored = await GuardedAsync(scope, bindings.ReadPermission, () => store.FindRequestAsync(requestId, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return stored is null ? throw new PurchasingServiceException(404, "not_found") : RequestDetail(stored);
    }

    public async Task<PurchaseRequestListResponse> GetRequestListAsync(PurchaseRequestListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        var pageSize = RequirePage(query.PageSize, query.Cursor);
        var status = ParseStatus<PurchaseRequestStatus>(query.Status);
        PurchasingRequestPage page;
        try
        {
            page = await GuardedAsync(scope, bindings.ReadPermission, () => VisibleListAsync(scope,
                visibility => store.ListRequestsAsync(pageSize, query.Cursor, visibility, status, cancellationToken), cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return new PurchaseRequestListResponse([.. page.Items.Select(RequestSummary)], page.NextCursor);
    }

    // ---- orders ---------------------------------------------------------------------------------

    public async Task<PurchaseOrderResponse> CreateOrderAsync(CreatePurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var scope = await RequireAsync(bindings.CreatePermission, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        var requestHash = PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, request);
        var envelope = Envelope(scope, metadata, bindings.CreatePermission!);
        var replay = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.OrderCreateV1, cancellationToken);
        if (replay is not null)
        {
            return ReplayedOrder(replay, disclosure);
        }

        // ALS-D172: a forgotten price is refused, a price that is said to come later is not. After the replay: an older order keeps its answer.
        var unsaid = request.Lines.Select((line, index) => (line, index)).Where(pair => pair.line.Price is null != (pair.line.PriceLater is true))
            .Select(pair => new PurchasingFieldError($"lines[{pair.index}].price",
                pair.line.Price is null ? PurchasingRuleCodes.PriceRequired : PurchasingRuleCodes.PriceLaterWithPrice)).ToArray();
        if (unsaid.Length > 0) throw new PurchasingServiceException(422, "validation_failed", unsaid);

        // A2a-1 (TEK-01): a priced line needs the order's currency; refused before any owner is asked.
        var unpricedCurrency = request.CurrencyId is null
            ? request.Lines.Select((line, index) => (line, index)).Where(pair => pair.line.Price is not null)
                .Select(pair => new PurchasingFieldError($"lines[{pair.index}].price", PurchasingRuleCodes.PriceCurrencyRequired)).ToArray()
            : [];
        if (unpricedCurrency.Length > 0)
        {
            throw new PurchasingServiceException(422, "validation_failed", unpricedCurrency);
        }

        var prices = request.Lines.Select(PriceOf).ToArray();
        await RequireSupplierAsync(scope, bindings.CreatePermission, request.SupplierPartyId, request.CompanyAccountId, cancellationToken);
        var source = request.SourceRequestId is { } sourceRequestId
            ? await ReadSourceRequestAsync(scope, request, sourceRequestId, cancellationToken)
            : null;
        var money = await ResolveOrderMoneyAsync(scope, request.CurrencyId, request.EffectiveOn, cancellationToken);
        var lines = new List<(PurchaseOrderLineRequest Line, string ProductVersion, Quantity Quantity, PurchaseOrderLinePrice? Price, bool IsService)>(request.Lines.Count);
        try
        {
            for (var index = 0; index < request.Lines.Count; index++)
            {
                var line = request.Lines[index];
                var (productVersion, isService) = await ReadProductAsync(scope, envelope, requestHash, PurchasingCommands.OrderCreateV1, line.ProductId,
                    line.ExpectedProductVersion, line.UnitId, request.EffectiveOn, index, cancellationToken);
                var quantity = await VerifyUnitAsync(scope, bindings.CreatePermission, line.UnitId, line.Quantity, request.EffectiveOn, $"lines[{index}]",
                    cancellationToken, isService);
                lines.Add((line, productVersion, quantity, prices[index], isService));
            }
        }
        catch (ReplayWinnerException winner)
        {
            return ReplayedOrder(winner.Replay, disclosure);
        }

        // ALC-SC33 (FNS-D79): a foreign-currency order opens with the automatic default rate of its creation business day — the
        // Settings resolver's answer (SAT-D54/D170); without an answer the order opens without a rate and waits for one before approval.
        var now = timeProvider.GetUtcNow();
        var defaultRate = money is { } orderMoney && orderMoney.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
            ? await ReadDefaultExchangeRateAsync(scope, bindings.CreatePermission, orderMoney.CurrencyId, BusinessDateOf(now), cancellationToken)
            : null;
        await RequireStillAsync(scope, bindings.CreatePermission, cancellationToken);
        var versions = lines.ToDictionary(item => item.Line.LineId, item => item.ProductVersion);
        PurchasingOrderStoreResult stored;
        try
        {
            stored = await store.StoreOrderAsync(envelope, requestHash, request.CompanyAccountId, request.EffectiveOn, () =>
            {
                var order = source is { } sourced
                    ? PurchaseOrder.CreateForRequest(Guid.NewGuid(), scope.CompanyId, request.SupplierPartyId, sourced.Request.Id, money, now, scope.ActorId.Trim())
                    : PurchaseOrder.Create(Guid.NewGuid(), scope.CompanyId, request.SupplierPartyId, money, now, scope.ActorId.Trim());
                if (defaultRate is not null)
                {
                    order.AssignDefaultExchangeRate(defaultRate, scope.ActorId.Trim(), now);
                }

                for (var index = 0; index < lines.Count; index++)
                {
                    var (line, _, quantity, price, isService) = lines[index];
                    try
                    {
                        var asked = line.CertificateRequest is null
                            ? source?.Request.Lines.SingleOrDefault(item => item.Id == line.SourceRequestLineId)?.CertificateRequest : null;
                        order.AddLine(order.Version, line.LineId, line.ProductId, line.UnitId, quantity, line.SourceRequestLineId, price, isService, now,
                            line.CertificateRequest ?? asked ?? MaterialCertificateRequestsV1.NotSpecified,
                            certificateFromRequest: asked is not null and not MaterialCertificateRequestsV1.NotSpecified);
                    }
                    catch (PurchasingRuleException exception) when (price is not null && IsPriceRule(exception.Code))
                    {
                        throw new PurchasingServiceException(422, "validation_failed", [new($"lines[{index}].price", exception.Code)]);
                    }
                }

                return order;
            }, versions, cancellationToken);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new("order", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, PurchasingCommands.OrderCreateV1, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedOrder(won, disclosure);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return OrderResponse(stored.Order, stored.Outcome == PurchasingWriteOutcome.Replayed, stored.OriginalCorrelationId, disclosure);
    }

    public async Task<PurchaseOrderResponse> ApproveOrderAsync(Guid orderId, ApprovePurchaseOrderRequest request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.MixedServices is not null) return await ApproveMixedOrderAsync(orderId, request, metadata, cancellationToken);
        var scope = await RequireAsync(bindings.ApprovePermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ApprovePermission, orderId, cancellationToken);
        var expectedVersion = ParseVersion(request.ExpectedVersion);
        if (await ReadDecidedServicesAsync(scope, orderId, expectedVersion, cancellationToken) is { } decided)
            return await ApproveMixedOrderAsync(orderId, request with { MixedServices = decided }, metadata, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        var requestHash = PurchasingRequestHash.Compute(PurchasingCommands.OrderApproveV1, orderId, request);
        var envelope = Envelope(scope, metadata, bindings.ApprovePermission!);
        var replay = await FindReplayAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1, cancellationToken);
        if (replay is not null)
        {
            return ReplayedOrder(replay, disclosure);
        }

        if (orderId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        await GuardedAsync(scope, bindings.ApprovePermission, async () => { await RequireWholeOrderApprovalAsync(scope, cancellationToken); return true; }, cancellationToken);
        var kilograms = await ReadTheoreticalKilogramsAsync(scope, orderId, expectedVersion, cancellationToken);
        await RequireStillAsync(scope, bindings.ApprovePermission, cancellationToken);
        var actor = scope.ActorId.Trim();
        PurchasingOrderStoreResult? result;
        IReadOnlyList<string> authors = [];
        try
        {
            result = await store.MutateOrderGuardedAsync(envelope, requestHash, PurchasingCommands.OrderApproveV1, orderId,
                (order, now) =>
                {
                    if (order.Version == expectedVersion)
                    {
                        authors = order.Authors();
                        order.RequireNotOneOfItsAuthors(actor);
                    }

                    order.Approve(expectedVersion, actor, now, SettingsCurrencyIdentitiesV1.TurkishLira, kilograms);
                },
                new PurchasingMutationAudit("purchasing.purchase-order.approved.v1", "Approve", "Satınalma siparişi onaylandı"),
                async token =>
                {
                    await RequireStillAsync(scope, bindings.ApprovePermission, token);
                    await RequireWholeOrderApprovalAsync(scope, token);
                }, cancellationToken);
        }
        catch (PurchasingVersionConflictException)
        {
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.VersionConflict, [new("expectedVersion", "version_conflict")]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.OrderNotDraft)
        {
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.OrderState, [new("status", exception.Code)]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.OrderRejected)
        {
            // KLN-D130: a rejected order is not approved until its preparer changes or resubmits it; terminal for this key (§7).
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.OrderRejected, [new("status", exception.Code)]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.OrderExchangeRateRequired)
        {
            // ALC-SC33 (FNS-D80): a foreign-currency order is approved only with its rate; terminal for this key (§7).
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.OrderExchangeRateRequired, [new("exchangeRate", exception.Code)]),
                replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code is PurchasingRuleCodes.OrderSameActor or PurchasingRuleCodes.OrderMakerUnknown)
        {
            // A2a-5a (ALS-D3): hazırlayan ≠ onaylayan; terminal for this key, as the request decisions are.
            if (exception.Code == PurchasingRuleCodes.OrderSameActor)
                await RequireAnotherOrderApproverAsync(scope, bindings.ApprovePermission, authors, cancellationToken);
            var code = exception.Code == PurchasingRuleCodes.OrderSameActor
                ? PurchasingProblemCodesV1.OrderSameActor
                : PurchasingProblemCodesV1.OrderMakerUnknown;
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, code, [new("actor", exception.Code)]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.TheoreticalKilogramsMissing)
        {
            // AK-3 (SAT-D437, fail-closed): not terminal — the card can get a kilogram source and the same key retried.
            throw new PurchasingServiceException(422, PurchasingProblemCodesV1.TheoreticalKilogramsMissing,
                [new("lines", PurchasingRuleCodes.TheoreticalKilogramsMissing)]);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new("order", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.SourceRequestNotApproved)
        {
            // A1-1 (ALS-D2, fail-closed): the source request is no longer (or not yet) APPROVED; terminal for this key (§7).
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.RequestState,
                    exception.Errors.Count > 0 ? exception.Errors : [new("sourceRequestId", "not_approved")]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.RequestLineOverSourced)
        {
            // Sinan 5738113623 §1: the shares of a request line never exceed its need; terminal for this key (§7).
            return await TerminalAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1,
                new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.RequestLineOverSourced,
                    exception.Errors.Count > 0 ? exception.Errors : [new("lines", exception.Code)]), replayed => ReplayedOrder(replayed, disclosure), cancellationToken);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, bindings.ApprovePermission, envelope, requestHash, PurchasingCommands.OrderApproveV1, cancellationToken);
            return won is null ? throw Store(exception) : ReplayedOrder(won, disclosure);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new PurchasingServiceException(404, "not_found")
            : OrderResponse(result.Order, result.Outcome == PurchasingWriteOutcome.Replayed, result.OriginalCorrelationId, disclosure);
    }

    public async Task<PurchaseOrderDetailView> GetOrderDetailAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        if (orderId == Guid.Empty)
        {
            throw new PurchasingServiceException(404, "not_found");
        }

        StoredPurchaseOrder? stored;
        try
        {
            stored = await GuardedAsync(scope, bindings.ReadPermission, () => store.FindOrderAsync(orderId, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        if (stored is null) throw new PurchasingServiceException(404, "not_found");
        var visible = string.Equals(disclosure, PurchasingPriceDisclosureV1.Visible, StringComparison.Ordinal);
        var detail = OrderDetail(await WithInvoiceSharesAsync(scope, stored, visible, cancellationToken), disclosure);
        // hubvogal H-12: the order READ (never a command answer) carries the per-unit totals and the receipt badge.
        return detail with { Order = WithReceipt(detail.Order, stored.Order) };
    }

    public async Task<PurchaseOrderListResponse> GetOrderListAsync(PurchaseOrderListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        var pageSize = RequirePage(query.PageSize, query.Cursor);
        var status = ParseStatus<PurchaseOrderStatus>(query.Status);
        if (query.SupplierPartyId == Guid.Empty)
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }

        var disclosure = await DiscloseAsync(scope, cancellationToken);
        PurchasingOrderPage page;
        try
        {
            page = await GuardedAsync(scope, bindings.ReadPermission,
                () => VisibleListAsync(scope, visibility => store.ListOrdersAsync(pageSize, query.Cursor, visibility, status, query.SupplierPartyId,
                    cancellationToken), cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        // A2a-2 (plan A2a-2 "listede fiyat bekliyor"; PRS-02): each item says whether a general line has no price, only to a holder of
        // the price read; otherwise the flag is not written.
        var visible = string.Equals(disclosure, PurchasingPriceDisclosureV1.Visible, StringComparison.Ordinal);
        return new PurchaseOrderListResponse([.. page.Items.Select(stored => WithReceipt(OrderSummary(stored), stored.Order) with
        {
            PricePending = visible ? HasUnpricedGeneralLine(stored.Order) : null,
        })], page.NextCursor);
    }

    // ---- owners ---------------------------------------------------------------------------------

    private async Task RequireSupplierAsync(Scope scope, string? permission, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        var answer = await GuardedAsync(scope, permission, () => accounts.GetAuthorizedAsync(partyId, companyAccountId, cancellationToken), cancellationToken);
        switch (answer.Outcome)
        {
            case PurchasingPartyAccountOutcomeV1.Found when answer.Account is { } account:
                if (account.PartyId != partyId || account.CompanyAccountId != companyAccountId)
                {
                    throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid);
                }

                if (account.CompanyId != scope.CompanyId)
                {
                    throw new PurchasingServiceException(409, PurchasingProblemCodesV1.AccountState, [new("companyAccountId", "company_mismatch")]);
                }

                if (!account.PartyIsActive || !account.AccountIsActive)
                {
                    throw new PurchasingServiceException(409, PurchasingProblemCodesV1.AccountState, [new("companyAccountId", "passive_company_account")]);
                }

                if (!account.AccountHasSupplierRole)
                {
                    throw new PurchasingServiceException(409, PurchasingProblemCodesV1.AccountState, [new("companyAccountId", "not_supplier")]);
                }

                return;
            case PurchasingPartyAccountOutcomeV1.NotFound:
                throw new PurchasingServiceException(409, PurchasingProblemCodesV1.AccountState,
                    [new("supplierPartyId", "invalid_reference"), new("companyAccountId", "invalid_reference")]);
            case PurchasingPartyAccountOutcomeV1.Denied:
                throw new PurchasingServiceException(403, "forbidden");
            default:
                throw new PurchasingServiceException(503, PurchasingProblemCodesV1.CounterpartyProviderUnavailable);
        }
    }

    /// <summary>
    /// Only an APPROVED request of this company is a need to source (A1-1: ALS-D2 "sipariş yalnız onaylı talepten açılır",
    /// ALS-D16); a bound line keeps the request line's product and unit (multi-sourcing splits quantity, nothing else).
    /// </summary>
    private async Task<StoredPurchaseRequest> ReadSourceRequestAsync(Scope scope, CreatePurchaseOrderRequest request, Guid sourceRequestId,
        CancellationToken cancellationToken)
    {
        StoredPurchaseRequest? stored;
        try
        {
            stored = await GuardedAsync(scope, bindings.CreatePermission, () => FindVisibleRequestAsync(scope, sourceRequestId, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        if (stored is null)
        {
            throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestState, [new("sourceRequestId", "invalid_reference")]);
        }

        if (stored.Request.CompanyId != scope.CompanyId)
        {
            throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid);
        }

        if (stored.Request.Status != PurchaseRequestStatus.Approved)
        {
            throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestState,
                [new("sourceRequestId", "not_approved"), new("sourceRequestStatus", stored.Request.Status.ToString())]);
        }

        var errors = new List<PurchasingFieldError>();
        for (var index = 0; index < request.Lines.Count; index++)
        {
            var line = request.Lines[index];
            if (line.SourceRequestLineId is not { } sourceLineId)
            {
                continue;
            }

            var requestLine = stored.Request.Lines.FirstOrDefault(candidate => candidate.Id == sourceLineId);
            if (requestLine is null)
            {
                errors.Add(new($"lines[{index}].sourceRequestLineId", "invalid_reference"));
                continue;
            }

            if (requestLine.ProductId != line.ProductId)
            {
                errors.Add(new($"lines[{index}].productId", "source_line_mismatch"));
            }

            if (requestLine.UnitId != line.UnitId)
            {
                errors.Add(new($"lines[{index}].unitId", "source_line_mismatch"));
            }
        }

        return errors.Count == 0 ? stored : throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestState, errors);
    }

    /// <summary>The Product owner's answer for one line; a stale product version is the terminal refusal of ADR-011 §7 (the Sales shape).</summary>
    private async Task<(string Version, bool IsService)> ReadProductAsync(Scope scope, PurchasingWriteEnvelope envelope, string requestHash, string commandName, Guid productId,
        string expectedProductVersion, Guid unitId, DateOnly effectiveOn, int index, CancellationToken cancellationToken)
    {
        if (products is null)
        {
            // ÜRÜN #288 P3-3: purchase eligibility is not published; fail-closed, exactly as Sales before IProductSalesEligibilityV1.
            throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ProductEligibilityUnavailable);
        }

        ProductPurchaseEligibilityAnswerV1 answer;
        try
        {
            answer = await GuardedAsync(scope, bindings.CreatePermission,
                () => products.EvaluateAsync(new ProductPurchaseSelectionV1(productId, expectedProductVersion, unitId, effectiveOn), cancellationToken),
                cancellationToken);
        }
        catch (PurchasingServiceException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ProductEligibilityUnavailable);
        }

        switch (answer.Outcome)
        {
            case ProductPurchaseEligibilityOutcomeV1.Eligible:
                if (string.IsNullOrWhiteSpace(answer.ProductVersion) || answer.ProductVersion.Length > MaximumProductVersionLength
                    || !string.Equals(answer.ProductVersion, answer.ProductVersion.Trim(), StringComparison.Ordinal))
                {
                    throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid);
                }

                return (answer.ProductVersion, answer.IsService);
            case ProductPurchaseEligibilityOutcomeV1.Refused:
                var errors = (answer.Errors ?? []).Where(error => error is not null && !string.IsNullOrWhiteSpace(error.Field) && !string.IsNullOrWhiteSpace(error.Code))
                    .Select(error => new PurchasingFieldError($"lines[{index}].{error.Field}", error.Code)).ToArray();
                if (errors.Length == 0)
                {
                    throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid);
                }

                if (errors.Any(error => error.Code == "version_conflict"))
                {
                    return await TerminalAsync<(string, bool)>(scope, bindings.CreatePermission, envelope, requestHash, commandName,
                        new PurchasingTerminalRefusal(409, PurchasingProblemCodesV1.VersionConflict, errors),
                        replay => throw new ReplayWinnerException(replay), cancellationToken);
                }

                throw new PurchasingServiceException(422, PurchasingProblemCodesV1.UnsupportedProduct, errors);
            case ProductPurchaseEligibilityOutcomeV1.Denied:
                throw new PurchasingServiceException(403, "forbidden");
            default:
                throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ProductEligibilityUnavailable);
        }
    }

    private async Task<Quantity> VerifyUnitAsync(Scope scope, string? permission, Guid unitId, string quantityText, DateOnly effectiveOn,
        string field, CancellationToken cancellationToken, bool service = false)
    {
        var value = ReadQuantityText(quantityText, field);
        var verification = await GuardedAsync(scope, permission, () => units.VerifyAsync(scope.CompanyId, unitId, value, effectiveOn, service, cancellationToken),
            cancellationToken);
        if (verification.Unit is { } unit)
        {
            if (unit.UnitId != unitId)
            {
                throw new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid);
            }

            return unit.Quantity;
        }

        throw verification.Code switch
        {
            "settings_access_denied" => new PurchasingServiceException(403, "forbidden"),
            "settings_provider_unavailable" => new PurchasingServiceException(503, "settings_provider_unavailable"),
            "settings_profile_invalid" => new PurchasingServiceException(503, PurchasingProblemCodesV1.ReferenceProviderInvalid),
            _ => new PurchasingServiceException(422, PurchasingProblemCodesV1.UnsupportedUnit,
                [new($"{field}.unitId", verification.Code ?? PurchasingProblemCodesV1.UnsupportedUnit)]),
        };
    }

    /// <summary>
    /// Ö2 "never rounded" (FİNANS #350 P2-1, the same pattern here): the text is validated lexically FIRST — digits and one inner '.',
    /// a non-zero digit, at most the kilogram cap of decimals (Settings' <see cref="ExactPositiveDecimalV1"/>, the Finance / Inventory
    /// shape) and at most 15 integer digits (the column) — and only the validated text is converted, so a text with more digits than a
    /// decimal holds can never round ("2.9999999999999999999999999999999" is refused, it never becomes 3). The owner's profile scale
    /// (≤ 3) is then measured by the verifier on the exact value.
    /// </summary>
    private static decimal ReadQuantityText(string quantityText, string field)
    {
        try
        {
            ExactPositiveDecimalV1.Parse(quantityText, Quantity.KilogramScale);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_decimal_scale_exceeded")
        {
            throw new PurchasingServiceException(422, PurchasingProblemCodesV1.UnsupportedUnit, [new($"{field}.unitId", PurchaseUnitCodes.QuantityScaleExceeded)]);
        }
        catch (SettingsPrerequisiteException)
        {
            throw new PurchasingServiceException(400, "validation_failed", [new($"{field}.quantity", "invalid_decimal_text")]);
        }

        var point = quantityText.IndexOf('.', StringComparison.Ordinal);
        var integerPart = point < 0 ? quantityText : quantityText[..point];
        if (integerPart.TrimStart('0').Length > MaximumIntegerDigits)
        {
            throw new PurchasingServiceException(422, "validation_failed", [new($"{field}.quantity", PurchasingStoreCodes.ValueDoesNotFit)]);
        }

        // At most 18 significant digits by now: the conversion is exact.
        return decimal.Parse(quantityText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    // ---- replay / terminal ----------------------------------------------------------------------

    private async Task<PurchasingReplay?> FindReplayAsync(Scope scope, string? permission, PurchasingWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken)
    {
        try
        {
            return await GuardedAsync(scope, permission, () => store.FindReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }
    }

    private static PurchaseRequestResponse ReplayedRequest(PurchasingReplay replay)
    {
        ThrowIfRefusal(replay);
        return replay.Request is { } request
            ? RequestResponse(request, isReplay: true, replay.OriginalCorrelationId)
            : throw new PurchasingServiceException(503, "service_unavailable");
    }

    private static PurchaseOrderResponse ReplayedOrder(PurchasingReplay replay, string disclosure)
    {
        ThrowIfRefusal(replay);
        return replay.Order is { } order
            ? OrderResponse(order, isReplay: true, replay.OriginalCorrelationId, disclosure)
            : throw new PurchasingServiceException(503, "service_unavailable");
    }

    private static void ThrowIfRefusal(PurchasingReplay replay)
    {
        if (replay.Refusal is { } refusal)
        {
            throw new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true, originalCorrelationId: replay.OriginalCorrelationId, detail: refusal.Detail);
        }
    }

    /// <summary>
    /// §7: after a fresh measurement of the original command authority, the terminal refusal is recorded before it is answered.
    /// §8: if the same key was taken meanwhile, the guarded winner read and its post-read authority fence decide whether its refusal
    /// or stored record may be returned through <paramref name="winner"/> as a replay (FİNANS #350 P3-1, the same pattern here: never
    /// <c>concurrent_change</c> for an authorized loser that lands on a terminal path after the winner committed).
    /// </summary>
    private async Task<TResponse> TerminalAsync<TResponse>(Scope scope, string? permission, PurchasingWriteEnvelope envelope,
        string requestHash, string commandName, PurchasingTerminalRefusal refusal, Func<PurchasingReplay, TResponse> winner,
        CancellationToken cancellationToken)
    {
        await RequireStillAsync(scope, permission, cancellationToken);
        try
        {
            await store.RecordRefusalAsync(envelope, requestHash, commandName, refusal, cancellationToken);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);

            if (won?.Refusal is { } recorded)
            {
                throw new PurchasingServiceException(recorded.Status, recorded.Code, recorded.Errors, isReplay: true,
                    originalCorrelationId: won.OriginalCorrelationId);
            }

            if (won is { Request: not null } or { Order: not null })
            {
                return winner(won);
            }
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        throw new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, detail: refusal.Detail);
    }

    /// <summary>A create's stale-product-version refusal lost the key to a winner that stored the record (§8): the create answers that record as a replay.</summary>
    private sealed class ReplayWinnerException(PurchasingReplay replay) : Exception("§8 winner")
    {
        public PurchasingReplay Replay { get; } = replay;
    }

    private static PurchasingServiceException Store(PurchasingStoreException exception) => exception.Code switch
    {
        PurchasingStoreCodes.SameKeyPayloadMismatch => new PurchasingServiceException(409, PurchasingProblemCodesV1.SameKeyPayloadMismatch),
        PurchasingStoreCodes.ConcurrentChange => new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange),
        PurchasingStoreCodes.DocumentNumberFormatMissing => new PurchasingServiceException(409, PurchasingProblemCodesV1.DocumentNumberFormatMissing),
        PurchasingStoreCodes.LineBusy => new PurchasingServiceException(409, PurchasingProblemCodesV1.LineBusy),
        PurchasingStoreCodes.RequestLineOverSourced => new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestLineOverSourced, exception.Errors),
        PurchasingStoreCodes.SourceRequestNotApproved => new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestState, exception.Errors),
        PurchasingStoreCodes.InvalidCursor => new PurchasingServiceException(400, PurchasingProblemCodesV1.InvalidCursor),
        PurchasingStoreCodes.CompanyContextMismatch => new PurchasingServiceException(403, "forbidden"),
        PurchasingStoreCodes.ValueDoesNotFit => new PurchasingServiceException(422, "validation_failed", [new("record", exception.Code)]),
        _ => new PurchasingServiceException(503, "service_unavailable"),
    };

    // ---- authority ------------------------------------------------------------------------------

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);

    private async Task<Scope> RequireAsync(string? permission, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            throw new PurchasingServiceException(401, "unauthenticated");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new PurchasingServiceException(403, "forbidden");
        }

        if (string.IsNullOrWhiteSpace(permission) || !ErpPermissions.IsKnown(permission))
        {
            throw new PurchasingServiceException(503, PurchasingProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new PurchasingServiceException(403, "forbidden");
        }

        return new Scope(companyId, actorId, [.. scope.RoleCodes.Order(StringComparer.Ordinal)]);
    }

    private async Task RequireStillAsync(Scope scope, string? permission, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw new PurchasingServiceException(403, "forbidden");
        }
    }

    private async Task<T> GuardedAsync<T>(Scope scope, string? permission, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId == companyId && currentUser.CanAccessCompany(companyId);

    private PurchasingWriteEnvelope Envelope(Scope scope, PurchasingCommandMetadata metadata, string permission) =>
        new(scope.ActorId, permission, scope.RoleCodes, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey,
            correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

    // ---- parsing --------------------------------------------------------------------------------

    private static long ParseVersion(string expectedVersionText)
    {
        if (!long.TryParse(expectedVersionText, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new PurchasingServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        return expectedVersion;
    }

    private static int RequirePage(int requested, string? cursor)
    {
        var pageSize = requested == 0 ? DefaultPageSize : requested;
        if (pageSize is < 1 or > MaximumPageSize || cursor?.Length > MaximumCursorLength || (cursor is not null && string.IsNullOrWhiteSpace(cursor)))
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }

        return pageSize;
    }

    private static TStatus? ParseStatus<TStatus>(string? text) where TStatus : struct, Enum
    {
        if (text is null)
        {
            return null;
        }

        if (!Enum.TryParse<TStatus>(text, ignoreCase: false, out var parsed) || !Enum.IsDefined(parsed)
            || !string.Equals(parsed.ToString(), text, StringComparison.Ordinal))
        {
            throw new PurchasingServiceException(400, "validation_failed", [new("status", "validation_failed")]);
        }

        return parsed;
    }

    // ---- mapping --------------------------------------------------------------------------------

    /// <summary>
    /// A1-2 (plan API-02): the wire source as the domain's (null = manual). The shape was read by <see cref="PurchasingJson"/>;
    /// a kind it did not admit is an <see cref="ArgumentException"/> (400), never a default.
    /// </summary>
    private static PurchaseRequestLineSource? SourceOf(PurchaseRequestLineSourceRequest? source, bool salesLineVerified = false) =>
        source is null
            ? null
            : PurchaseRequestSourceKindsV1.TryParse(source.Kind, out var kind)
                ? PurchaseRequestLineSource.ForNewLine(kind, source.DocumentId, source.DocumentLineId, salesLineVerified)
                : throw new ArgumentException("Talep satırı kaynağı tanımlı değil.", nameof(source));

    /// <summary>
    /// A1-2b / A4b (SAT-D219, SAT-D220; fail-closed): a Sales-sourced NEW line is read through <see cref="IPurchaseRequestSalesSourcePortV1"/>
    /// (Sales's approved-line port) before any product read and before anything is recorded. Not Approved / NotFound is a 422
    /// <c>validation_failed</c> with <c>lines[i].source</c> = the stable refusal code; no adapter wired, or the owner could not answer, is
    /// fail-closed (no adapter: 422 <see cref="PurchasingRuleCodes.RequestSourceSalesUnavailable"/>; owner failure: 503
    /// <see cref="PurchaseRequestSalesSourceCodesV1.Unavailable"/>). A refusal records no attempt (the same key may be retried).
    /// Stock, Production and manual lines pass untouched.
    /// </summary>
    private async Task RequireOpenLineSourcesAsync(CreatePurchaseRequestRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<PurchasingFieldError>();
        for (var index = 0; index < request.Lines.Count; index++)
        {
            if (request.Lines[index].Source is not { } source
                || !PurchaseRequestSourceKindsV1.TryParse(source.Kind, out var kind)
                || PurchaseRequestLineSource.IsOpenForNewLines(kind))
            {
                continue;
            }

            if (salesSources is null)
            {
                errors.Add(new($"lines[{index}].source", PurchasingRuleCodes.RequestSourceSalesUnavailable));
                continue;
            }

            var outcome = await salesSources.CheckSalesOrderLineAsync(source.DocumentId, source.DocumentLineId, cancellationToken);
            switch (outcome)
            {
                case PurchaseRequestSalesSourceOutcomeV1.Approved:
                    break;
                case PurchaseRequestSalesSourceOutcomeV1.NotApproved or PurchaseRequestSalesSourceOutcomeV1.NotFound:
                    errors.Add(new($"lines[{index}].source", PurchaseRequestSalesSourceCodesV1.CodeOf(outcome)!));
                    break;
                default:
                    throw new PurchasingServiceException(503, PurchaseRequestSalesSourceCodesV1.Unavailable);
            }
        }

        if (errors.Count > 0)
        {
            throw new PurchasingServiceException(422, "validation_failed", errors);
        }
    }

    private static PurchaseRequestLineSourceView? SourceView(PurchaseRequestLineSource? source) =>
        source is null ? null : new PurchaseRequestLineSourceView(PurchaseRequestSourceKindsV1.Name(source.Kind), source.DocumentId, source.DocumentLineId);

    private static string Text(Quantity quantity) => quantity.Value.ToString(CultureInfo.InvariantCulture);

    private static string VersionOf(IReadOnlyDictionary<Guid, string> versions, Guid lineId) =>
        versions.TryGetValue(lineId, out var version) ? version : string.Empty;

    private static PurchaseRequestResponse RequestResponse(StoredPurchaseRequest stored, bool isReplay, string originalCorrelationId) =>
        new(RequestDetail(stored), isReplay, originalCorrelationId);

    private static PurchaseRequestSummaryView RequestSummary(StoredPurchaseRequest stored)
    {
        var request = stored.Request;
        return new PurchaseRequestSummaryView(request.Id, request.CompanyId, request.Status.ToString(), request.Version.ToString(CultureInfo.InvariantCulture),
            stored.EffectiveOn, request.CreatedAtUtc, request.UpdatedAtUtc, request.Lines.Count)
        {
            SourceKinds = PurchaseRequestSourceKindsV1.Distinct(request.Lines.Select(line => line.Source)),
        };
    }

    private static PurchaseRequestDetailView RequestDetail(StoredPurchaseRequest stored) =>
        new(RequestSummary(stored),
            [.. stored.Request.Lines.Select((line, index) => new PurchaseRequestLineView(line.Id, index + 1, line.ProductId,
                VersionOf(stored.ProductVersionsByLineId, line.Id), line.UnitId, Text(line.Quantity))
            {
                Source = SourceView(line.Source),
                CertificateRequest = line.CertificateRequest,
            })])
        {
            Approval = Decision(stored.Request.Approval),
            Rejection = Decision(stored.Request.Rejection),
            Withdrawal = Decision(stored.Request.Withdrawal),
            PreparedBy = stored.Request.PreparedBy,
            SubmittedBy = stored.Request.SubmittedBy,
        };

    private static PurchaseRequestDecisionView? Decision(PurchaseRequestDecision? decision) =>
        decision is null ? null : new PurchaseRequestDecisionView(decision.DecidedBy, decision.DecidedAtUtc, decision.Reason);

    private static PurchaseOrderResponse OrderResponse(StoredPurchaseOrder stored, bool isReplay, string originalCorrelationId, string disclosure) =>
        new(OrderDetail(stored, disclosure), isReplay, originalCorrelationId);

    /// <summary>A2a-1: the rule codes a line's price is refused with (answered on <c>lines[i].price</c>).</summary>
    private static bool IsPriceRule(string code) => code is PurchasingRuleCodes.PriceCurrencyRequired or PurchasingRuleCodes.PriceNegative
        or PurchasingRuleCodes.PriceScaleExceeded or PurchasingRuleCodes.PriceUnitConversionUnavailable or PurchasingRuleCodes.DiscountKindConflict
        or PurchasingRuleCodes.DiscountPercentOutOfRange or PurchasingRuleCodes.DiscountExceedsPrice or PurchasingRuleCodes.PriceOutOfRange
        or PurchasingRuleCodes.DeferralKindConflict or PurchasingRuleCodes.DeferralOnZeroPrice or PurchasingRuleCodes.DeferralPercentOutOfRange
        or PurchasingRuleCodes.DeferralAmountNegative;

    /// <summary>ALS-D18: "fiyat bekliyor" — a general line has no price (a technical line is never priced).</summary>
    private static bool HasUnpricedGeneralLine(PurchaseOrder order) =>
        order.Lines.Any(line => line.Kind == PurchaseOrderLineKind.General && line.Price is null);

    /// <summary>hubvogal H-12: the order's per-unit quantity totals and receipt badge (list item and order READ only).</summary>
    private static PurchaseOrderSummaryView WithReceipt(PurchaseOrderSummaryView summary, PurchaseOrder order) => summary with
    {
        QuantityTotals = PurchaseOrderReceiptViews.QuantityTotals(order),
        ReceiptState = PurchaseOrderReceiptViews.ReceiptState(order),
    };

    private static PurchaseOrderSummaryView OrderSummary(StoredPurchaseOrder stored)
    {
        var order = stored.Order;
        return new PurchaseOrderSummaryView(order.Id, order.CompanyId, order.Status.ToString(), order.Version.ToString(CultureInfo.InvariantCulture),
            order.SupplierPartyId, stored.CompanyAccountId, order.SourceRequestId, stored.EffectiveOn, order.CreatedAtUtc, order.UpdatedAtUtc, order.Lines.Count) { DocumentNumber = stored.DocumentNumber };
    }

    /// <summary>
    /// The order as the caller may see it. A2a-1 (PRS-02): with <paramref name="disclosure"/> <c>Withheld</c> every line's price and
    /// the "fiyat bekliyor" flag are null; the currency is not a price and stays.
    /// </summary>
    private static PurchaseOrderDetailView OrderDetail(StoredPurchaseOrder stored, string disclosure)
    {
        var visible = string.Equals(disclosure, PurchasingPriceDisclosureV1.Visible, StringComparison.Ordinal);
        return new(OrderSummary(stored),
            [.. stored.Order.Lines.Select((line, index) => new PurchaseOrderLineView(line.Id, index + 1, line.Kind.ToString(), line.ParentLineId,
                line.SourceRequestLineId, line.ProductId, VersionOf(stored.ProductVersionsByLineId, line.Id), line.UnitId, Text(line.Quantity),
                Text(line.TechnicalQuantity), Text(line.CommittedQuantity), Text(line.AcceptedQuantity), Text(line.RemainingQuantity))
            {
                Cancelled = Text(line.CancelledQuantity),
                Closed = Text(line.ClosedQuantity),
                Closure = line.Closure is { } closure
                    ? new PurchaseOrderLineClosureView(closure.ClosedBy, closure.ClosedAtUtc, closure.Reason)
                    : null,
                CertificateRequest = line.CertificateRequest,
                CertificateFromRequest = line.CertificateFromRequest,
                Price = visible ? PriceView(line, stored.Order.Money) : null,
                KgPrice = visible && PurchaseKgPriceGoldenAccepted ? LineKgPriceView(stored, line) : null,
                Realization = visible && PurchaseKgPriceGoldenAccepted
                    ? PurchaseOrderKgPriceViews.LineRealization(stored.Order, line, stored.InvoiceShares) : null,
                DeliverySchedule = [.. line.DeliverySchedule.Select(slice =>
                    new PurchaseOrderDeliverySliceView(slice.SliceId, slice.SliceNo, Text(slice.Quantity), slice.DeliveryDate))],
            })])
        {
            PriceDisclosure = visible ? PurchasingPriceDisclosureV1.Visible : PurchasingPriceDisclosureV1.Withheld,
            Currency = CurrencyView(stored.Order.Money),
            PricePending = visible ? HasUnpricedGeneralLine(stored.Order) : null,
            KgPrice = visible && PurchaseKgPriceGoldenAccepted ? DocumentKgPriceView(stored) : null,
            Realization = visible && PurchaseKgPriceGoldenAccepted
                ? PurchaseOrderKgPriceViews.DocumentRealization(stored.Order, stored.InvoiceShares) : null,
            Acceptances = [.. stored.Order.Acceptances.Select(acceptance => new PurchaseOrderAcceptanceHistoryView(
                acceptance.AcceptanceId, acceptance.LineId, Text(acceptance.Quantity), acceptance.RecordedAtUtc)
                { CertificateRequest = stored.Order.CertificateWasRevised(acceptance.LineId) ? acceptance.CertificateRequest : null })],
            Cancellation = stored.Order.Cancellation is { } cancellation
                ? new PurchaseOrderCancellationView(cancellation.CancelledBy, cancellation.CancelledAtUtc, cancellation.Reason)
                : null,
            // KLN-D130: the last rejection while the Draft carries its mark.
            Rejection = stored.Order.Rejection is { } rejection
                ? new PurchaseOrderRejectionView(rejection.RejectedBy, rejection.RejectedAtUtc, rejection.Reason)
                : null,
        };
    }
}
