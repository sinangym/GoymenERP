using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Quantities;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// The order-draft use cases behind #257's three routes (Sales API slice; card #66 approved with
/// decisions 1–6). The route binds nothing but the server context; this service decides.
/// <list type="bullet">
/// <item><b>Authority</b> is a fresh measurement of the Sales permission through the central
/// <see cref="IErpAuthorityRevalidationService"/> (#276) before anything is read and again after
/// every awaited owner read; a granted, company-wide scope of the request's company and actor is
/// required. An unregistered name is a 503 setup problem, never a grant. Authority comes before
/// the replay is read (ADR-011 §5).</item>
/// <item><b>Replay (ADR-011 §2–§4, §7):</b> the stored attempt of (company, command, key hash)
/// answers first — the stored draft as <c>isReplay</c> with its first correlation, or the recorded
/// terminal refusal (the Product owner's <c>version_conflict</c>) again; another content or actor
/// is one 409.</item>
/// <item><b>Owners, in order:</b> Cari account (party + account + active + this company) →
/// the Cari contact information of that account when the request names a delivery address or a
/// contact (SALES-A2a: the reference must be an ACTIVE address / contact of the account at the
/// owner's version) → Settings money profile for <see cref="SalesMoneyOperations.OrderDraftV1"/> on
/// the business date → per line the Product eligibility (three unit bindings) → the order unit's
/// Settings profile. Nothing is cached, defaulted or copied from an example; each owner refusal is
/// its own answer.</item>
/// <item><b>Fail-closed contract deltas</b> (card decisions 2–3): a commercial field, or an owner
/// reference whose owner port does not exist yet (responsible, payment terms, source strategy,
/// package), is refused with 422, never stored unvalidated.</item>
/// <item><b>Domain decides</b> the draft; the store keeps what the domain accepted, one save with
/// the audit event.</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IActiveRoleCodeReader activeRoleCodes,
    ICorrelationContext correlation,
    ISalesPartyAccountPortV1 accounts,
    ISettingsPrerequisiteProvider settings,
    IProductSalesEligibilityV1? products,
    ISalesOrderDraftStore store,
    SalesDraftServiceBindings bindings,
    TimeProvider timeProvider,
    ISalesPartyContactInformationPortV1? contactInformation = null,
    ISalesOrderDeliveryReadPortV1? deliveries = null,
    ISalesOrderAllocationReadPortV1? allocations = null,
    ISalesOrderLoadingReadPortV1? loadings = null,
    IProductQuantityPriceReferenceReaderV2? priceReferences = null,
    ISalesOrderCustomerReturnReadPortV1? customerReturns = null,
    ISalesRequestStore? requests = null,
    ISalesQuoteStore? quotes = null,
    ISettingsSalesPolicyProviderV1? salesPolicies = null,
    ISalesDiscountLimitGroupSourceV1? discountLimitGroups = null,
    ISalesPartyRiskReadPortV1? partyRisk = null,
    ISettingsSalesQuotePolicyProviderV1? quotePolicies = null,
    ISalesUserDisplaySourceV1? userDisplays = null,
    ISalesOwnerCandidateSourceV1? salesOwners = null,
    ISalesReportReadStore? reports = null,
    ISalesPartyDisplaySourceV1? partyDisplays = null,
    ISettingsLineTaxResolverV1? lineTaxes = null,
    ISettingsTaxRateListReaderV1? rateLists = null,
    ISettingsExchangeRateResolverV1? exchangeRates = null,
    IProductItemTypeReaderV1? itemTypes = null,
    ISalesSubcontractOrderBindingReadPortV1? subcontractBindings = null,
    ISalesOrderOwnerAxesSourceV1? ownerAxes = null,
    IEnumerable<ISalesOrderLinkedSupplyReadPortV1>? linkedSupplies = null,
    IEnumerable<ISalesOrderLinkedSupplyRecorderV1>? linkedSupplyRecorders = null,
    ISalesInvoiceStore? invoiceRecords = null,
    ISalesInvoiceableShipmentReadPortV1? postedShares = null,
    ISalesOrderAllocationReadPortV2? allocationsV2 = null,
    ISalesOrderFutureAllocationReleaseParticipantV1? futureAllocationRelease = null,
    ISalesOrderPlannedQuantityReadPortV1? plannedQuantities = null,
    ISalesOrderFutureDemandReductionParticipantV1? futureDemandReduction = null,
    ISalesMarginCostReadPortV1? marginCosts = null,
    ISalesOrderInvoicedQuantityReadPortV1? invoicedQuantities = null,
    IProductTheoreticalKilogramsPerUnitReadPortV1? kilogramsPerUnitSource = null,
    ISalesPartyRiskReadPortV2? partyRiskV2 = null,
    ISalesOrderAllocationReadPortV3? readyAllocations = null,
    ISettingsUnitIdentityCatalogV1? unitIdentities = null,
    ISalesOrderCancellationProductionDecisionParticipantV1? productionDecisions = null) : ISalesDraftService, ISalesRequestService, ISalesQuoteService, ISalesReportService,
    ISalesOrderCustomerAcceptanceWithSignedApprovalV1
{
    private const int DefaultPageSize = 50;
    private const int MaximumPageSize = 100;
    private const int MaximumCursorLength = 8192;

    public async Task<SalesOrderDraftResponse> CreateDraftAsync(CreateSalesOrderDraftRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        // 1. Authority first (ADR-011 §5): nothing — not even the replay — is read before it.
        var scope = await RequireAsync(bindings.CreatePermission, cancellationToken);
        RequireCertificateRequests([.. request.Lines.Select(line => line.CertificateRequest)], "lines");

        // 1b. K3 (Sinan 5748258299): a line that carries a unit price, a price unit or a discount needs the
        // SEPARATE price-write permission of the same actor in the same company — the create permission
        // does not confer it. Asked only when a commercial field is present, still before anything is read
        // or recorded (a 403 is never a recorded terminal result), and re-measured after the awaited owner
        // reads like the create permission (#276).
        var priced = CommercialFields(request);
        // MOD-03 → Sales (SAT-D93): a line tax change moves the line's amounts, so it is fenced like a price.
        if (request.SubcontractService == true && request.Lines.Any(x => x.TaxOverride is not null))
            scope = await WithSubcontractTaxAuthorityAsync(scope, cancellationToken);
        else priced.AddRange(TaxChangeFields(request));
        if (priced.Count > 0)
        {
            await RequirePriceWriteAsync(scope, priced, cancellationToken);
        }

        // 2. Contract deltas the card fixed: fail-closed before any owner is asked.
        RefuseUnavailableOwnerReferences(request);

        var requestHash = SalesDraftRequestHash.Compute(request);
        var envelope = Envelope(scope, metadata);

        // 3. Replay (ADR-011 §4 / §7): the same key, content and actor answers what it answered before.
        var replay = await FindReplayAsync(scope, envelope, requestHash, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        return await CreateDraftCoreAsync(scope, request, envelope, requestHash, SalesDraftCommands.CreateV1, priced,
            build => store.StoreDraftAsync(envelope, requestHash, build, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Steps 4–5 of a create, shared by the draft create and (No 162) the quote conversion: the owners, each answered for this
    /// company and business date, the price fence again, the domain build and the ONE save through <paramref name="save"/>.
    /// Terminal refusals are recorded under <paramref name="commandName"/> (ADR-011 §7); a lost same-key race answers the
    /// winner (§8). The create's own behavior is unchanged: it calls this with its own command and store call.
    /// </summary>
    private async Task<SalesOrderDraftResponse> CreateDraftCoreAsync(Scope scope, CreateSalesOrderDraftRequest request,
        SalesDraftWriteEnvelope envelope, string requestHash, string commandName, IReadOnlyList<SalesDraftFieldError> priced,
        Func<Func<string, SalesOrderDraft>, Task<SalesDraftStoreResult>> save, CancellationToken cancellationToken)
    {
        // SAT-D71: the order's business date is never before the SERVER's business day (Europe/Istanbul) — the client's clock
        // decides nothing. Asked after the replay (a recorded answer stays the answer) and before any owner is read; not recorded.
        RequireOrderBusinessDate(request.BusinessDate);

        // SAT-D123 / SAT-D127: due terms entered by hand at create (optional; never defaulted) follow their own rules, asking no owner.
        SalesDueTerms? dueTerms;
        try
        {
            dueTerms = SalesDraftHeaderApiV1.ToDomain(request.DueTerms);
        }
        catch (SalesDueTermsException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new(DueTermsField(exception), exception.Code)]);
        }

        // 4. The owners, each answered for this company and business date. A stale product version
        // is recorded as the key's terminal result; if another caller of the same key wins that
        // record meanwhile, the winner's result is answered instead (ADR-011 §8; RaceWon).
        MoneyProfileSnapshot money;
        OwnerReferences references;
        CreateTax tax;
        // SAT-D175 (EK25): an incoming subcontract service ("fason") order; fixed here, never changed afterwards.
        var subcontract = request.SubcontractService == true;
        var lineInputs = new List<SalesDraftLineInput>(request.Lines.Count);
        try
        {
            await RequireAccountAsync(scope, request, cancellationToken);
            references = await ReadOwnerReferencesAsync(scope, request, envelope, requestHash, cancellationToken, commandName);
            money = await ReadMoneyProfileAsync(scope, request, cancellationToken);
            for (var index = 0; index < request.Lines.Count; index++)
            {
                lineInputs.Add(await ReadLineAsync(scope, request, money, index, envelope, requestHash, cancellationToken, commandName));
            }

            // MOD-03 → Sales (SAT-D93/D139/D140): the buyer tax and every line's tax from the Settings line tax port, after the
            // product owner confirmed each product (the port asks the Product owner for its item type).
            tax = await ResolveCreateTaxAsync(scope, bindings.CreatePermission, request, cancellationToken);
            lineInputs = [.. lineInputs.Select(input => input with { Tax = tax.Lines[input.LineId] })];

            if (subcontract)
            {
                // SAT-D176: only service lines (the Product owner's item type). SAT-D195: the price is typed per kg and is approved
                // by the order's internal approval — no price list is read and no discount check is made for these lines.
                lineInputs = await ConfirmServiceLinesAsync(scope, bindings.CreatePermission, lineInputs, cancellationToken);
            }
        }
        catch (RaceWon won)
        {
            return won.Response;
        }

        // SAT-D2 / SAT-D35: a create line carries no list-price reference, so a discount on it cannot be measured against the
        // list price and its check always requires approval; the creator's limit decides nothing and is read only if a line is
        // measurable (under the create fence, again after every read).
        var discountLimit = SalesDiscountLimit.Undefined;
        if (lineInputs.Any(input => input.Commercial is { } commercial && SalesOrderDraft.IsMeasurablyDiscounted(commercial)))
        {
            // SAT-D81: the limit of the day the order is entered (the server's business day), not of its business date.
            (discountLimit, scope) = await ResolveDiscountLimitAsync(scope, bindings.CreatePermission, DiscountLimitCheckDay(),
                cancellationToken);
        }

        if (priced.Count > 0)
        {
            // The price fence again after every awaited read, right before the single save (the last fence).
            await RequirePriceWriteAsync(scope, priced, cancellationToken);
        }

        // 5. The domain builds the draft on the store's document number; the store keeps one save.
        var header = new SalesDraftHeader(request.PartyId, request.CompanyAccountId, request.CurrencyId, request.BusinessDate,
            request.RequestedDeliveryDate, request.Note, DeliveryAddress: references.DeliveryAddress, Contact: references.Contact,
            DueTerms: dueTerms, BuyerTax: tax.Buyer, IsSubcontractService: subcontract);
        var now = timeProvider.GetUtcNow();
        SalesDraftStoreResult stored;
        try
        {
            stored = await save(documentNo =>
            {
                // Q9 cutover: only orders created after this deployment require customer acceptance.
                var draft = SalesOrderDraft.Create(Guid.NewGuid(), scope.CompanyId, documentNo, header, money, now,
                    customerAcceptanceRequired: true);
                // SAT-D541 (a): the kilogram identity (Settings unit contract) opens the kg-priced piece line.
                draft.UseKilogramUnit(GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Kilogram);
                foreach (var input in lineInputs)
                {
                    // SAT-D195: a subcontract service price carries no discount check (the order's internal approval decides it).
                    // B2c-2b (SINAN-CEVAP #1189 7567469098 (1)): a service (HZM) line has no discount-exception control.
                    draft.AddLine(draft.Version, input.Commercial is { } commercial && !subcontract && input.Product.StockUnit is not null
                        ? input with { Commercial = SalesOrderDraft.WithDiscountLimitCheck(commercial, discountLimit, scope.ActorId, now) }
                        : input, now);
                }

                // YOL-D259: an order carried over from the old system binds its old order and line numbers at creation.
                if (request.LegacyOrderNo is not null || request.Lines.Any(line => line.LegacyLineNo is not null))
                {
                    draft.BindLegacyOrder(draft.Version, request.LegacyOrderNo,
                        request.Lines.ToDictionary(line => line.LineId, line => line.LegacyLineNo));
                }

                return draft;
            });
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.SubcontractLineNotService)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("subcontractService", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.LegacyOrderNoInvalid)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("legacyOrderNo", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.LegacyLineNoInvalid)
        {
            var index = exception.LineId is { } legacyLine ? request.Lines.ToList().FindIndex(line => line.LineId == legacyLine) : -1;
            throw new SalesDraftServiceException(422, "validation_failed",
                [new(index < 0 ? "lines" : $"lines[{index}].legacyLineNo", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.PriceUnitNotOrderUnit && exception.LineId is { } lineId)
        {
            // SAT-D541: the line the guard is about, by its position on the new order (the request's, or the
            // converted quote's line order), on its price unit.
            var index = lineInputs.ToList().FindIndex(input => input.LineId == lineId);
            throw new SalesDraftServiceException(422, "validation_failed",
                [new(index < 0 ? "lines" : $"lines[{index}].priceUnitId", exception.Code)]);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("draft", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.LegacyOrderLineTaken)
        {
            // YOL-D259: the same key's winner holds the claim → its result; otherwise another open order holds the old line (409,
            // not recorded: cancelling that order or correcting the number changes the answer).
            var won = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, commandName, cancellationToken);
            if (won is not null)
            {
                return await ReplayedAsync(scope, won, cancellationToken);
            }

            throw new SalesDraftServiceException(409, SalesDraftStoreCodes.LegacyOrderLineTaken,
                [new("legacyOrderNo", SalesDraftStoreCodes.LegacyOrderLineTaken)]);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            // ADR-011 §8: the loser of a same-key race answers the winner's result, read afresh; only a
            // race that left nothing under this key (the number counter, a draft id) is the caller's
            // concurrent_change to retry.
            var won = await FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, commandName, cancellationToken);
            if (won is null)
            {
                throw Store(exception);
            }

            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        // The committed result is answered as it is. The authority was measured before anything was
        // read, after every awaited owner read and right before the single save (the last fence that
        // can still prevent the write); a fence after the commit could only hide a stored draft behind
        // a 403 — the caller would drop its key and create a second draft (S03, ORG #321 P3-1). The
        // next request of this key meets the fence again before the replay is read (ADR-011 §5).
        return Response(scope, stored.Draft, stored.Outcome == SalesDraftWriteOutcome.Replayed, stored.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>
    /// SAT-D71: an order opens today or later on the server's Europe/Istanbul business day; an earlier date is 422
    /// <c>validation_failed</c> with <c>businessDate</c> → <see cref="SalesDraftProblemCodesV1.BusinessDateBeforeBusinessDay"/>,
    /// and an unresolvable zone is 503 (never a UTC fallback).
    /// </summary>
    private void RequireOrderBusinessDate(DateOnly businessDate)
    {
        if (businessDate < ServerBusinessDay())
        {
            throw new SalesDraftServiceException(422, "validation_failed",
                [new("businessDate", SalesDraftProblemCodesV1.BusinessDateBeforeBusinessDay)]);
        }
    }

    /// <summary>
    /// The key's recorded result under the fence; the store's refusals keep their public meaning
    /// (another content or actor under the same key is 409 <c>same_key_payload_mismatch</c>, §3).
    /// </summary>
    private Task<SalesDraftReplay?> FindReplayAsync(Scope scope, SalesDraftWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken) =>
        FindReplayAsync(scope, bindings.CreatePermission, envelope, requestHash, SalesDraftCommands.CreateV1, cancellationToken);

    private async Task<SalesDraftReplay?> FindReplayAsync(Scope scope, string? permission, SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken)
    {
        try
        {
            return await GuardedAsync(scope, permission,
                () => store.FindReplayAsync(envelope, requestHash, cancellationToken, commandName), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }
    }

    /// <summary>
    /// ADR-011 §4 / §7: what the key answered before — a stored draft as the 201 replay, a recorded refusal as the same
    /// refusal. K3 P2: a replayed draft is disclosed under TODAY's price read, not the original answer's — the stored
    /// result is the same, what this caller may see of it is measured now.
    /// </summary>
    private async Task<SalesOrderDraftResponse> ReplayedAsync(Scope scope, SalesDraftReplay replay, CancellationToken cancellationToken)
    {
        if (replay.Refusal is { } refusal)
        {
            throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true,
                originalCorrelationId: replay.OriginalCorrelationId);
        }

        if (replay.Result is { } result)
        {
            return await ReplayedResultAsync(scope, result, replay.OriginalCorrelationId, cancellationToken);
        }

        return Response(scope, replay.Draft!, true, replay.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    private async Task<SalesOrderDraftResponse> ReplayedResultAsync(Scope scope, SalesDraftReplayResult result,
        string originalCorrelationId, CancellationToken cancellationToken)
    {
        var refreshed = await ReplayDisclosureAsync(scope, cancellationToken);
        var disclosure = refreshed.Disclosure;
        var detail = disclosure == SalesPriceDisclosure.Visible ? result.Visible : result.Withheld;
        return new SalesOrderDraftResponse(
            detail with { IsOwnDecisionRestricted = detail.IsOwnDraft },
            true,
            originalCorrelationId);
    }

    /// <summary>
    /// A persisted floor result keeps its original business response, but neither the non-price order data nor the current
    /// own-decision restriction crosses an identity/company drift. Persona is refreshed first; the price read is the final
    /// authority await. A stable caller without that separate read still receives the deliberate Withheld representation.
    /// </summary>
    private async Task<(SalesPriceDisclosure Disclosure, Scope Scope)> ReplayDisclosureAsync(Scope scope,
        CancellationToken cancellationToken)
    {
        var permission = bindings.PriceReadPermission;
        if (string.IsNullOrWhiteSpace(permission) || !ErpPermissions.IsKnown(permission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var currentRoleCodes = await activeRoleCodes.GetActiveRoleCodesAsync(scope.CompanyId, cancellationToken);
        if (!Matches(scope.CompanyId, scope.ActorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        var read = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        if (!Matches(scope.CompanyId, scope.ActorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return (read.IsGranted && read.IsCompanyWide ? SalesPriceDisclosure.Visible : SalesPriceDisclosure.Withheld,
            scope with { IsSalesSupport = currentRoleCodes.Contains(ErpPersonaRoleCodes.SalesSupport) });
    }

    /// <summary>Raised inside the owner reads when another caller of the same key stored a draft first; carries that draft's replay.</summary>
    private sealed class RaceWon(SalesOrderDraftResponse response) : Exception
    {
        public SalesOrderDraftResponse Response { get; } = response;
    }

    public async Task<SalesOrderDraftDetailView> GetDraftDetailAsync(Guid draftId, CancellationToken cancellationToken = default)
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
            var guarded = await GuardedWithScopeAsync(scope, bindings.ReadPermission,
                () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
            draft = guarded.Result;
            scope = guarded.Scope;
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        // Another company's draft is null under the tenant filter: 404, never 403 (#257).
        if (draft is null) throw new SalesDraftServiceException(404, "not_found");
        // hubvogal H-9: the draft READ (never a command answer) carries the per-unit quantity totals.
        return Detail(
            draft,
            await DiscloseAsync(scope, cancellationToken),
            IsOwn(scope, draft),
            IsPreparer(scope, draft)) with { QuantityTotals = QuantityTotals(draft) };
    }

    /// <summary>hubvogal H-9: the active lines summed per order unit, first appearance first; a unit is never converted (S-3).</summary>
    internal static IReadOnlyList<SalesOrderDraftQuantityTotalV1> QuantityTotals(SalesOrderDraft draft) =>
        [.. draft.Lines
            .GroupBy(line => line.OrderUnit.UnitId)
            .Select(group => new SalesOrderDraftQuantityTotalV1(group.Key, group.First().OrderUnit.UnitCode,
                group.First().OrderUnit.DimensionCode, group.First().OrderUnit.IsKilogram,
                group.Sum(line => line.Quantity.Value).ToString(CultureInfo.InvariantCulture)))];

    /// <summary>K3 Head B: the archived approved revisions of a draft, oldest first, under the draft read; another company's draft is 404.</summary>
    public async Task<SalesOrderDraftRevisionsResponse> GetDraftRevisionsAsync(Guid draftId, CancellationToken cancellationToken = default)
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
            draft = await GuardedAsync(scope, bindings.ReadPermission,
                () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (draft is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var disclosure = await DiscloseAsync(scope, cancellationToken);
        return new SalesOrderDraftRevisionsResponse([.. draft.ArchivedRevisions.Select(archived => Revision(archived, disclosure))]);
    }

    public async Task<SalesOrderDraftListResponse> GetDraftListAsync(SalesOrderDraftListQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        var pageSize = query.PageSize == 0 ? DefaultPageSize : query.PageSize;
        if (pageSize is < 1 or > MaximumPageSize || query.Cursor?.Length > MaximumCursorLength
            || (query.Cursor is not null && string.IsNullOrWhiteSpace(query.Cursor)))
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        // SALES-A1: an exact approval state name narrows the list; anything else is a shape error, never "all".
        InternalApprovalState? approvalState = null;
        if (query.ApprovalState is not null)
        {
            if (!Enum.TryParse<InternalApprovalState>(query.ApprovalState, ignoreCase: false, out var parsed) || !Enum.IsDefined(parsed)
                || !string.Equals(parsed.ToString(), query.ApprovalState, StringComparison.Ordinal))
            {
                throw new SalesDraftServiceException(400, "validation_failed", [new("approvalState", "validation_failed")]);
            }

            approvalState = parsed;
        }

        SalesDraftPage page;
        try
        {
            page = await VisibleListAsync(scope, visibility => GuardedAsync(scope, bindings.ReadPermission,
                () => store.ListDraftsAsync(pageSize, query.Cursor, visibility, cancellationToken, approvalState), cancellationToken),
                cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return new SalesOrderDraftListResponse([.. page.Items.Select(Summary)], page.NextCursor);
    }

    // ---- internal approval (SALES-A1) ------------------------------------------------------------

    public Task<SalesOrderDraftResponse> SubmitDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.SubmitV1, bindings.CreatePermission,
            (draft, actor, expected, now) =>
            {
                // Soru 11: a line without a unit price never goes to approval (the refusal names the line).
                if (RequiresLinePricesOnSubmission)
                {
                    draft.RequireLinePricesEntered();
                }

                draft.Submit(expected, actor, now);
            },
            new SalesDraftStateAudit("sales.order-draft.submitted.v1", "Submit", "Satış sipariş taslağı onaya gönderildi"),
            cancellationToken);

    public Task<SalesOrderDraftResponse> ApproveDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.ApproveV1, bindings.ApprovePermission,
            (draft, actor, expected, now) => draft.Approve(expected, actor, now),
            new SalesDraftStateAudit("sales.order-draft.approved.v1", "Approve", "Satış sipariş taslağı iç onay aldı"),
            cancellationToken);

    public Task<SalesOrderDraftResponse> RecordCustomerAcceptanceAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.RecordCustomerAcceptanceV1,
            bindings.CustomerAcceptancePermission,
            (draft, actor, expected, now) => draft.RecordCustomerAcceptance(expected, actor, now),
            new SalesDraftStateAudit("sales.order-draft.customer-acceptance-recorded.v1", "RecordCustomerAcceptance",
                "Satış siparişinin güncel revizyonu için müşteri kabulü kaydedildi"),
            cancellationToken);

    /// <summary>
    /// WP13 / SAT-D471: the SAME customer acceptance command (permission, persona and re-approval floor fences, expected version,
    /// idempotency, the accepted revision's demand reduction, attempt and audit), with the signed approval rows staged into the same
    /// save by <paramref name="stage"/>. A replay of the acceptance key stages nothing (the caller refuses it).
    /// </summary>
    public Task<SalesOrderDraftResponse> RecordCustomerAcceptanceWithAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, Func<SalesOrderDraft, DateTimeOffset, CancellationToken, Task> stage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return StateCommandAsync(draftId, request, metadata, SalesDraftCommands.RecordCustomerAcceptanceV1,
            bindings.CustomerAcceptancePermission,
            (draft, actor, expected, now) => draft.RecordCustomerAcceptance(expected, actor, now),
            new SalesDraftStateAudit("sales.order-draft.customer-acceptance-recorded.v1", "RecordCustomerAcceptance",
                "İmzalı sipariş sözleşmesiyle müşteri kabulü kaydedildi"),
            cancellationToken, stage);
    }

    /// <summary>
    /// SAT-D115 (EK14): records the customer's rejection of the current approved revision awaiting acceptance, with a required
    /// reason, under the customer-acceptance name (the same authority records the customer's answer either way). The order
    /// continues on the revision the customer last accepted; nothing is deleted.
    /// </summary>
    public Task<SalesOrderDraftResponse> RecordCustomerRejectionAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.RecordCustomerRejectionV1,
            bindings.CustomerAcceptancePermission,
            (draft, actor, expected, now) => draft.RecordCustomerRejection(expected, actor, request?.Reason, now),
            new SalesDraftStateAudit("sales.order-draft.customer-rejection-recorded.v1", "RecordCustomerRejection",
                "Satış siparişinin güncel revizyonu müşteri tarafından reddedildi (SAT-D115)"),
            cancellationToken);

    public Task<SalesOrderDraftResponse> RejectDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.RejectV1, bindings.ApprovePermission,
            (draft, actor, expected, now) => draft.Reject(expected, actor, request?.Reason, now),
            new SalesDraftStateAudit("sales.order-draft.rejected.v1", "Reject", "Satış sipariş taslağı iç onayda reddedildi"),
            cancellationToken);

    /// <summary>D2: under the CREATE name (whoever may prepare may take back their own) plus the creator fence; its own command, event and state.</summary>
    public Task<SalesOrderDraftResponse> WithdrawDraftAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        StateCommandAsync(draftId, request, metadata, SalesDraftCommands.WithdrawV1, bindings.CreatePermission,
            (draft, actor, expected, now) => draft.Withdraw(expected, actor, request?.Reason, now),
            new SalesDraftStateAudit("sales.order-draft.withdrawn.v1", "Withdraw", "Satış sipariş taslağı hazırlayan tarafından geri çekildi"),
            cancellationToken);

    /// <summary>
    /// One internal-approval command: the fence for <paramref name="permission"/> first (§5), the key's
    /// replay next (§4/§7: the stored record, or the recorded terminal refusal), then the fence again right
    /// before the single save, and the store's one save. The domain decides the transition; a stale
    /// version or a wrong state is the key's TERMINAL result (§7: recorded, then replayed); a lost race
    /// answers the winner (§8). Nothing is measured after the commit (S03). Another company's draft, or
    /// none, is 404, never 403.
    /// </summary>
    // ---- commercial revision (K3 Head B, Sinan 5748258299) ---------------------------------------

    /// <summary>
    /// Replaces every line's price, price unit and discount under the price-write permission (the command's
    /// own permission, so a missing grant is a plain 403). The same key with the same content and actor
    /// answers the stored result again (a replay is never the "no change" refusal: the key decides first);
    /// a stale version or a pending draft is the key's terminal 409 (recorded, replayed); a line refusal is
    /// a 422 on `lines[i].<field>` with the domain's code, where i is the line's index in THIS request.
    /// </summary>
    public async Task<SalesOrderDraftResponse> ReviseCommercialAsync(Guid draftId, SalesDraftCommercialRevisionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.PricePermission;
        var scope = await RequireAsync(permission, cancellationToken);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        const string commandName = SalesDraftCommands.ReviseCommercialV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // AT-018: a line naming a price list version gets the owner's price copied as its reference (read under the fence,
        // before the store's single save); a line without one keeps K3's three fields only.
        var resolved = await ResolvePriceReferencesAsync(scope, permission!, draftId, request, cancellationToken);
        scope = resolved.Scope;

        var inputs = request.Lines
            .Select(line => new LineCommercialInput(line.LineId, new CommercialDraftFields(line.UnitPrice, line.PriceUnitId, line.DiscountPercent,
                resolved.References.TryGetValue(line.LineId, out var reference) ? reference : null, line.DiscountAmount, line.SurchargePercent,
                line.SurchargeAmount)))
            .ToArray();

        // MOD-03 → Sales (SAT-D93/D97/D105): every line's tax re-resolved for this revision (a line's choice, or its current one).
        var taxes = await ResolveRevisionTaxAsync(scope, permission!, draftId, expectedVersion, request, cancellationToken);

        // SAT-D2 / SAT-D34 / SAT-D35 / SAT-D81: the reviser's discount limit on the day of the commercial revision (the
        // server's business day, not the draft's business date), read only when a line is discounted against its list-price
        // reference (only then does a limit decide anything).
        var discountLimit = SalesDiscountLimit.Undefined;
        if (inputs.Any(input => SalesOrderDraft.IsMeasurablyDiscounted(input.Commercial)))
        {
            (discountLimit, scope) = await ResolveDiscountLimitAsync(scope, permission, DiscountLimitCheckDay(), cancellationToken);
        }
        var audit = new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial",
            "Satış sipariş taslağının fiyat ve iskontosu revize edildi");

        SalesDraftStateResult? result;
        try
        {
            result = await store.ReviseDraftCommercialAsync(envelope, requestHash, commandName, draftId,
                (draft, now) =>
                {
                    // The taxes were resolved on the draft at the expected version; a draft that moved meanwhile is stale.
                    if (taxes is not null && draft.Version != taxes.DraftVersion)
                    {
                        throw new SalesVersionConflictException(expectedVersion, draft.Version);
                    }

                    return draft.ReviseCommercial(expectedVersion, inputs, scope.ActorId, now, discountLimit, taxes?.Lines);
                }, audit,
                async writeCancellationToken =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                    if (taxes?.RequiresSubcontractAuthority == true)
                        await RequireStillAsync(scope, bindings.ApprovePermission, writeCancellationToken);
                }, cancellationToken);
        }
        catch (SalesVersionConflictException exception)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict,
                [new("expectedVersion", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict,
                [new("approvalState", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new(RevisionField(request, exception), exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is null)
            {
                throw Store(exception);
            }

            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>
    /// Reasoned maker-checker approval of every current below-floor line. This command changes no price; it binds the
    /// approving actor and reason to the current immutable list/version/unit/net/floor snapshot and is invalidated by the
    /// next commercial revision. Its dedicated permission confers neither price write nor order approval.
    /// </summary>
    public Task<SalesOrderDraftResponse> ApprovePriceFloorExceptionsAsync(Guid draftId,
        SalesDraftPriceFloorExceptionApprovalRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default) => priceFloorApprovalSafety
        ? RunPriceFloorApprovalAsync(draftId, request, metadata, cancellationToken)
        : ApprovePriceFloorExceptionsCoreAsync(draftId, request, metadata, cancellationToken);

    private async Task<SalesOrderDraftResponse> ApprovePriceFloorExceptionsCoreAsync(Guid draftId,
        SalesDraftPriceFloorExceptionApprovalRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.PriceFloorExceptionApprovePermission;
        var scope = await RequireAsync(permission, cancellationToken);
        var expectedVersion = ValidatePriceFloorApprovalShape(request);
        var lines = request.Lines!;

        const string commandName = SalesDraftCommands.ApprovePriceFloorExceptionsV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var inputs = lines.Select(line => new LinePriceFloorExceptionApprovalInput(line!.LineId, line.Reason)).ToArray();
        var audit = new SalesDraftStateAudit("sales.order-draft.price-floor-exceptions-approved.v1", "ApprovePriceFloorExceptions",
            "Satış siparişi taban fiyat istisnaları farklı yetkili tarafından gerekçeli onaylandı");
        SalesDraftStateResult? result;
        try
        {
            result = await store.ReviseDraftCommercialAsync(envelope, requestHash, commandName, draftId,
                (draft, now) =>
                {
                    draft.ApprovePriceFloorExceptions(expectedVersion, inputs, scope.ActorId, now);
                    return null;
                }, audit, async writeCancellationToken =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                }, cancellationToken,
                draft => new SalesDraftReplayResult(
                    Detail(draft, SalesPriceDisclosure.Visible, IsOwn(scope, draft), IsPreparer(scope, draft)),
                    Detail(draft, SalesPriceDisclosure.Withheld, IsOwn(scope, draft), IsPreparer(scope, draft))));
        }
        catch (SalesVersionConflictException exception)
        {
            try
            {
                throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                    SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]), cancellationToken,
                    commandName, draftId);
            }
            catch (RaceWon won)
            {
                return won.Response;
            }
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            try
            {
                throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                    SalesDraftProblemCodesV1.StateConflict, [new("approvalState", exception.Code)]), cancellationToken,
                    commandName, draftId);
            }
            catch (RaceWon won)
            {
                return won.Response;
            }
        }
        catch (SalesRuleException exception)
        {
            var index = exception.LineId is { } lineId
                ? lines.ToList().FindIndex(line => line.LineId == lineId)
                : -1;
            var field = index < 0 ? "lines" : $"lines[{index}].reason";
            throw new SalesDraftServiceException(422, "validation_failed", [new(field, exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is null) throw Store(exception);
            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null) throw new SalesDraftServiceException(404, "not_found");
        return result.Outcome == SalesDraftWriteOutcome.Replayed && result.Result is { } replayed
            ? await ReplayedResultAsync(scope, replayed, result.OriginalCorrelationId, cancellationToken)
            : Response(scope, result.Draft, false, result.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>The field a revision refusal is answered on: the line's index in the request and the field its code is about, else the whole `lines` member.</summary>
    private static string RevisionField(SalesDraftCommercialRevisionRequest request, SalesRuleException exception)
    {
        var member = exception.Code switch
        {
            SalesRuleCodes.PriceScaleExceeded or SalesRuleCodes.PriceUnitPairing or SalesRuleCodes.PriceValueUnrepresentable
                or SalesRuleCodes.PriceCalculationOverflow => "unitPrice",
            SalesRuleCodes.PriceUnitUnsupported or SalesRuleCodes.PriceUnitNotOrderUnit => "priceUnitId",
            SalesRuleCodes.DiscountOutOfRange or SalesRuleCodes.DiscountWithoutPrice
                or SalesRuleCodes.DiscountPercentUnrepresentable => "discountPercent",
            // AT-018 / AT-021: the reference and the visible adjustments.
            SalesRuleCodes.PriceBelowFloor or SalesRuleCodes.AdjustmentWithoutPrice => "unitPrice",
            SalesRuleCodes.PriceReferenceMismatch => "priceReference",
            SalesRuleCodes.DiscountExceedsPrice or SalesRuleCodes.DiscountAmountUnrepresentable => "discountAmount",
            SalesRuleCodes.SurchargeOutOfRange or SalesRuleCodes.SurchargePercentUnrepresentable => "surchargePercent",
            SalesRuleCodes.SurchargeAmountUnrepresentable => "surchargeAmount",
            SalesRuleCodes.AdjustmentKindConflict or SalesRuleCodes.AdjustmentScaleExceeded => null,
            _ => null,
        };
        if (member is null || exception.LineId is not { } lineId)
        {
            return "lines";
        }

        var index = request.Lines.ToList().FindIndex(line => line.LineId == lineId);
        return index < 0 ? "lines" : $"lines[{index}].{member}";
    }

    // ---- delivery schedule (DEC-SAL-003) ---------------------------------------------------------

    /// <summary>
    /// DEC-SAL-003 (KILITLI): "termin güncellemesi planlama/sevkiyat rolündedir ve yeniden onay gerektirmez, ancak
    /// auditlidir." Moves the header's, every line's and every existing slice's requested delivery date under the
    /// command's OWN name (<c>sales.orders.delivery-schedule.write</c>; a missing grant is a plain 403, never recorded).
    /// The commercial revision's ordering, step for step: the fence (§5) → the expected version's shape → the key's
    /// replay (§4/§7) → the store reads the draft and runs the last fence right before the mutation → one save (the
    /// appended schedule, the header's version, the attempt, the audit event with the dates before and after). A stale
    /// version or a withdrawn draft is the key's TERMINAL 409 (recorded, replayed); a line/slice mismatch or a no-change
    /// update is a 422 on <c>lines</c> / <c>lines[i].slices</c>; a lost race answers the winner (§8). Nothing is measured
    /// after the commit (S03). The approval axis and the commercial revision do not move. SAT-D398/SAT-D400 (SINAN-CEVAP 33, replaces
    /// the SAT-D370 reading): the header and line termin may be changed by an actor holding EITHER the registered delivery-schedule name
    /// OR the order edit permission (the <see cref="SalesDraftServiceBindings.HeaderPermission"/> binding, <c>sales.orders.header.write</c>
    /// per EK15 36.6 — the exact code mapping is an author reading to be confirmed in K3 review). No new name, grant or role is opened.
    /// The name that granted the call is the one the envelope, the audit, the replay and every later fence use.
    /// </summary>
    public async Task<SalesOrderDraftResponse> RescheduleDeliveryAsync(Guid draftId, SalesDraftDeliveryScheduleRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var (scope, permission) = await RequireDeliveryScheduleAsync(cancellationToken);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        const string commandName = SalesDraftCommands.RescheduleDeliveryV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var inputs = request.Lines
            .Select(line => new LineScheduleInput(line.LineId, line.RequestedDeliveryDate,
                [.. line.Slices.Select(slice => new SliceScheduleInput(slice.SliceId, slice.RequestedDeliveryDate))]))
            .ToArray();
        var audit = new SalesDraftStateAudit("sales.order-draft.delivery-rescheduled.v1", "RescheduleDelivery",
            "Satış sipariş taslağının termin tarihleri güncellendi (DEC-SAL-003; yeniden onay gerekmez)");

        SalesDraftStateResult? result;
        try
        {
            result = await store.RescheduleDeliveryAsync(envelope, requestHash, commandName, draftId,
                (draft, now) => draft.RescheduleDelivery(expectedVersion, request.RequestedDeliveryDate, inputs, scope.ActorId, now), audit,
                async writeCancellationToken =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                }, cancellationToken);
        }
        catch (SalesVersionConflictException exception)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict,
                [new("expectedVersion", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict,
                [new("approvalState", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new(ScheduleField(request, exception), exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is null)
            {
                throw Store(exception);
            }

            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>
    /// SAT-D398/SAT-D400: the termin fence is an OR of two registered names. The delivery-schedule name is measured first; only a plain
    /// 403 on it falls through to the order edit name (a 401 or a 503 setup gap is answered as is). With no distinct edit binding the
    /// first refusal stands. Returns the scope and the name that granted it.
    /// </summary>
    private async Task<(Scope Scope, string? Permission)> RequireDeliveryScheduleAsync(CancellationToken cancellationToken)
    {
        var schedule = bindings.DeliverySchedulePermission;
        var edit = bindings.HeaderPermission;
        try
        {
            return (await RequireAsync(schedule, cancellationToken), schedule);
        }
        catch (SalesDraftServiceException exception) when (exception.Status == 403
            && !string.IsNullOrWhiteSpace(edit)
            && !string.Equals(edit, schedule, StringComparison.Ordinal))
        {
            return (await RequireAsync(edit, cancellationToken), edit);
        }
    }

    /// <summary>The field a schedule refusal is answered on: <c>lines[i].slices</c> for a line's slice mismatch (i = the line's index in THIS request), else <c>lines</c>.</summary>
    private static string ScheduleField(SalesDraftDeliveryScheduleRequest request, SalesRuleException exception)
    {
        if (exception.Code != SalesRuleCodes.ScheduleSlicesMismatch || exception.LineId is not { } lineId)
        {
            return "lines";
        }

        var index = request.Lines.ToList().FindIndex(line => line.LineId == lineId);
        return index < 0 ? "lines" : $"lines[{index}].slices";
    }

    /// <summary>DEC-SAL-003 ("auditlidir"): schedule 0 (as created) and every recorded change, oldest first, under the draft read; another company's draft is 404.</summary>
    public async Task<SalesOrderDraftDeliverySchedulesResponse> GetDraftDeliverySchedulesAsync(Guid draftId, CancellationToken cancellationToken = default)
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
            draft = await GuardedAsync(scope, bindings.ReadPermission,
                () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return draft is null
            ? throw new SalesDraftServiceException(404, "not_found")
            : new SalesOrderDraftDeliverySchedulesResponse([.. draft.DeliveryScheduleHistory.Select(ScheduleView)]);
    }

    private static SalesDraftDeliveryScheduleV1 ScheduleView(DeliveryScheduleSnapshot schedule) =>
        new(schedule.ScheduleNo, schedule.ChangedBy, schedule.ChangedAtUtc, schedule.RequestedDeliveryDate,
            [.. schedule.Lines.OrderBy(line => line.LineNo).Select(line => new SalesDraftLineScheduleViewV1(line.LineId, line.LineNo,
                line.RequestedDeliveryDate,
                [.. line.Slices.OrderBy(slice => slice.SliceNo)
                    .Select(slice => new SalesDraftSliceScheduleViewV1(slice.SliceId, slice.QuantityText, slice.RequestedDeliveryDate))]))]);

    private async Task<SalesOrderDraftResponse> StateCommandAsync(Guid draftId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, string commandName, string? permission,
        Action<SalesOrderDraft, string, long, DateTimeOffset> transition, SalesDraftStateAudit audit, CancellationToken cancellationToken,
        Func<SalesOrderDraft, DateTimeOffset, CancellationToken, Task>? stage = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var scope = await RequireAsync(permission, cancellationToken);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // D2 (Sinan 5749046401): the persona fences are AUTHORITY questions about THIS draft, so the draft is read first
        // and the fence is asked before the transition — the price-write fence's shape: a refusal is 403, never recorded,
        // code-less on the wire. YOL-D23 (2026-11-22, settled by Sinan on 2026-12-02) excludes the creator from
        // Approve/Reject in every persona; an authorized submitter or contributor is not excluded. Withdraw is the CREATOR's alone. A draft another company owns is
        // null under the tenant filter and stays a 404, never a 403.
        //
        // What this pre-read asks and what it does not confer (measured on main before D2, this file :458/:466/:482/:531):
        // a state command asked ONLY the command's name (`permission`) and RETURNED the full draft detail under it;
        // `bindings.ReadPermission` is asked by the three read operations alone. The pre-read asks the SAME name
        // (RequireStill after the read, inside GuardedAsync) and exposes nothing the command's response did not already
        // carry — neither a narrowing nor a widening; it only supplies the fence's input (CreatedBy). Two
        // facts keep that defensible and are deliberate, not defects: (a) a command returning its own result is not
        // browsing — the actor names one draft they may act on and cannot enumerate or open others; (b) the sensitive
        // field is fenced by a different name — every response-side path passes Disclosed(...), so the price travels as
        // Withheld unless the actor holds the price READ name (P2). Do not "fix" the response into a 403.
        SalesOrderDraft? current;
        try
        {
            current = await GuardedAsync(scope, permission, () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (current is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // proje kuralı P3: the self-decision fence is pure (no owner read), so it runs first as well — the preparer gets the 403
        // before any owner is asked and an owner's 409 never hides it. It is repeated after the last authority fence below.
        await RequirePersonaFenceAsync(scope, commandName, current, cancellationToken);

        // SAT-D111 / SAT-D112 (EK13 / EK14; K3-REVIEW-B P1-1): during a re-approval the submission and the approval measure
        // the CURRENT quantities against Logistics' loaded total again — a revision rejected and then resubmitted unchanged
        // must not be approved below what was loaded meanwhile under the restored cap.
        if (commandName is SalesDraftCommands.SubmitV1 or SalesDraftCommands.ApproveV1 or SalesDraftCommands.RecordCustomerAcceptanceV1)
        {
            await RequireReapprovalFloorAsync(scope, permission, current, expectedVersion, commandName, cancellationToken);
        }

        // API-04 (fail-closed): a pending customer or currency change is approved only while no owner record names the order.
        if (commandName == SalesDraftCommands.ApproveV1)
        {
            await RequireHeaderReapprovalClearAsync(scope, permission, current, expectedVersion, cancellationToken);
            // AG-110 C5: the requests and the bağlantı allocations on the lines must fit the revision (off until composed).
            await RequireRevisionRequestFitAsync(scope, permission, current, expectedVersion, commandName, cancellationToken);
        }

        // R11 (finding 1): with a required customer acceptance the approved revision comes into force only at the acceptance, so the
        // requests and allocations recorded meanwhile are measured again there (off until composed, like the approval's re-check).
        if (commandName == SalesDraftCommands.RecordCustomerAcceptanceV1)
        {
            await RequireRevisionRequestFitAsync(scope, permission, current, expectedVersion, commandName, cancellationToken);
        }

        // F-018 / plan S1 (FNS-D27(3)): a limit overrun (or an undecidable risk) is a warning only — it is recorded in the same
        // save as the transition and never refuses the command. A replay was answered above, so a retry records nothing twice; a
        // transition the domain will refuse (stale version, wrong state) asks no owner.
        var riskWarning = RiskWarningDue(commandName, current, expectedVersion)
            ? await OrderRiskWarningAsync(scope, permission, current, cancellationToken)
            : null;

        var approvalCosts = commandName == SalesDraftCommands.ApproveV1
            && current.Version == expectedVersion && current.ApprovalState == InternalApprovalState.PendingApproval
            ? await PrepareMarginCostsAsync(scope, permission, current, cancellationToken)
            : [];
        // SAT-D437 (AK-4): a piece line's theoretical kg/unit is read before the last fence and pinned in the same save; a piece
        // line without a figure refuses the approval here (409, not recorded). Kilogram lines are never read.
        var approvalKilogramsPerUnit = commandName == SalesDraftCommands.ApproveV1
            && current.Version == expectedVersion && current.ApprovalState == InternalApprovalState.PendingApproval
            ? await PrepareKilogramsPerUnitAsync(scope, permission, current, cancellationToken)
            : [];
        // SAT-D541 (a) / ASSUMPTION-SATD541-1: a kg-priced piece line is sent for approval only when its kg/piece source exists
        // (the same owner that pins it at the approval); the figure itself is pinned by the approval.
        if (commandName == SalesDraftCommands.SubmitV1 && current.Version == expectedVersion
            && current.ApprovalState is InternalApprovalState.Preparing or InternalApprovalState.Rejected
            && current.Lines.Any(current.IsKilogramPricedPiece))
        {
            await PrepareKilogramsPerUnitAsync(scope, permission, current, cancellationToken, kilogramPricedOnly: true);
        }

        // Repeated inside the native decision transaction as well; none after commit (ORG #321 P3-1).
        scope = await RequireStillAsync(scope, permission, cancellationToken);
        await RequirePersonaFenceAsync(scope, commandName, current, cancellationToken);
        async Task FreshDecisionFence(SalesOrderDraft actual, CancellationToken token)
        {
            scope = await RequireStillAsync(scope, permission, token); // Revalidates the active Work delegation when present.
            if (actual.Id != draftId || actual.CompanyId != scope.CompanyId) throw new SalesDraftServiceException(403, "forbidden");
            await RequirePersonaFenceAsync(scope, commandName, actual, token);
        }
        SalesDraftStateResult? result;
        try
        {
            Action<SalesOrderDraft, DateTimeOffset> mutate = (draft, now) =>
            {
                transition(draft, scope.ActorId, expectedVersion, now);
                if (approvalCosts.Count > 0)
                    draft.PinMarginCosts([.. approvalCosts.Select(cost => cost with { RecordedAtUtc = now.ToUniversalTime() })],
                        SettingsUnitIdentitiesV1.Kilogram);
                if (approvalKilogramsPerUnit.Count > 0)
                    draft.PinKilogramsPerUnit([.. approvalKilogramsPerUnit.Select(item => item with { RecordedAtUtc = now.ToUniversalTime() })]);
            };
            if (CompletesReducedRevision(current, expectedVersion, commandName))
            {
                Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task> within =
                    async (draft, previouslyAcceptedRevision, transaction, token) =>
                    {
                        scope = await RequireStillAsync(scope, permission, token);
                        var reductions = ReducedRevisionLines(draft, previouslyAcceptedRevision);
                        if (reductions.Count == 0) return;
                        if (futureDemandReduction is null)
                            throw new SalesFutureAllocationReleaseException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable, false);
                        var loading = await ReadLoadingAsync(scope, permission, draft, token)
                            ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
                        // B2c-3: a reduced service line is never accepted below what active invoices hold of it.
                        var serviceReductionIds = reductions.Where(reduction => reduction.Line.IsServiceLine)
                            .Select(reduction => reduction.Line.Id).ToArray();
                        IReadOnlyDictionary<Guid, decimal> invoiced;
                        try
                        {
                            invoiced = serviceReductionIds.Length == 0 ? new Dictionary<Guid, decimal>()
                                : await store.FindActiveServiceInvoicedQuantitiesAsync(serviceReductionIds, token);
                        }
                        catch (SalesDraftStoreException)
                        {
                            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.RevisionImpactUnavailable);
                        }
                        var lines = new List<SalesOrderFutureDemandReductionLineV1>(reductions.Count);
                        foreach (var reduction in reductions)
                        {
                            if (reduction.Line.IsServiceLine && reduction.NewQuantity < invoiced.GetValueOrDefault(reduction.Line.Id))
                                throw new SalesDraftServiceException(422, "validation_failed",
                                    [new("lines", SalesRuleCodes.RevisionBelowInvoiced)]);
                            var loaded = loading.GetValueOrDefault(reduction.Line.Id);
                            var shipped = loaded?.Shipped ?? 0m;
                            if (reduction.NewQuantity < shipped)
                                throw new SalesDraftServiceException(422, "validation_failed",
                                    [new("lines", SalesRuleCodes.RevisionBelowShipped)]);
                            if (reduction.NewQuantity < (loaded?.Loaded ?? 0m))
                                throw new SalesDraftServiceException(422, "validation_failed",
                                    [new("lines", SalesRuleCodes.RevisionBelowLoaded)]);
                            lines.Add(new(reduction.Line.Id, reduction.Line.Product.ProductId,
                                reduction.Line.Product.ProductVersion, reduction.Line.OrderUnit.UnitId,
                                Text(reduction.NewQuantity - shipped, reduction.Line.Quantity.Unit)));
                        }
                        await futureDemandReduction.ReduceForAcceptedRevisionAsync(transaction,
                            new SalesOrderFutureDemandReductionRequestV1(draft.Id, draft.Revision, lines,
                                SalesOrderFutureDemandReductionTextsV1.AcceptedRevision, envelope), token);
                        scope = await RequireStillAsync(scope, permission, token);
                    };
                result = commandName is SalesDraftCommands.ApproveV1 or SalesDraftCommands.RejectV1
                    ? await store.UpdateDraftDecisionWithFenceAsync(envelope, requestHash, commandName, draftId,
                        mutate, audit, FreshDecisionFence, within, cancellationToken, riskWarning)
                    : stage is null
                    ? await store.UpdateDraftStateWithTransactionAsync(envelope, requestHash, commandName, draftId,
                        mutate, audit, within, cancellationToken, riskWarning)
                    : await store.UpdateDraftStateStagedAsync(envelope, requestHash, commandName, draftId, mutate, audit, within,
                        stage, cancellationToken);
            }
            else
                result = commandName is SalesDraftCommands.ApproveV1 or SalesDraftCommands.RejectV1
                    ? await store.UpdateDraftDecisionWithFenceAsync(envelope, requestHash, commandName, draftId,
                        mutate, audit, FreshDecisionFence, cancellationToken: cancellationToken, riskWarning: riskWarning)
                    : stage is null
                    ? await store.UpdateDraftStateAsync(envelope, requestHash, commandName, draftId,
                        mutate, audit, cancellationToken, riskWarning)
                    : await store.UpdateDraftStateStagedAsync(envelope, requestHash, commandName, draftId, mutate, audit, null,
                        stage, cancellationToken);
        }
        catch (SalesFutureAllocationReleaseException exception) when (exception.Terminal)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(
                exception.Status is 409 or 422 ? exception.Status : 409, exception.Code,
                [new(FutureSupplyAllocationsField, exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesFutureAllocationReleaseException exception)
        {
            throw new SalesDraftServiceException(exception.Status is 409 or 503 ? exception.Status : 503,
                exception.Code, [new(FutureSupplyAllocationsField, exception.Code)]);
        }
        catch (SalesVersionConflictException exception)
        {
            // §7: the caller's expected version is stale — recorded under the key, replayed on retry.
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict,
                [new("expectedVersion", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            // §7: the transition is not allowed from the draft's state — terminal for this key too.
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict,
                [new("approvalState", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ApprovalReasonTooLong)
        {
            throw new SalesDraftServiceException(422, SalesDraftProblemCodesV1.ApprovalReasonTooLong, [new("reason", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.RevisionReasonRequired or SalesRuleCodes.RevisionReasonTooLong)
        {
            // SAT-D115: the customer rejection's required reason; not recorded (the same key may carry a reason next time).
            throw new SalesDraftServiceException(422, "validation_failed", [new("reason", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.PriceUnitNotOrderUnit)
        {
            // SAT-D541: a line priced in another unit than its order unit is never sent for approval; the refusal names
            // it by position. Not recorded: re-entering its price with a commercial revision changes the answer.
            var index = current?.Lines.ToList().FindIndex(line => line.Id == exception.LineId) ?? -1;
            throw new SalesDraftServiceException(422, "validation_failed",
                [new(index < 0 ? "lines" : $"lines[{index}].priceUnitId", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.DueTermsRequired)
        {
            // SAT-D123 (EK18): no approval without due terms; not recorded (entering them with a header revision changes the answer).
            throw new SalesDraftServiceException(422, "validation_failed", [new("dueTerms", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.LinePriceRequired)
        {
            // Soru 11: the priceless line, by its position on the order (the screen names it); not recorded — entering the price
            // with a commercial revision changes the answer and the same key may be retried.
            var index = current?.Lines.ToList().FindIndex(line => line.Id == exception.LineId) ?? -1;
            throw new SalesDraftServiceException(422, "validation_failed",
                [new(index < 0 ? "lines" : $"lines[{index}].unitPrice", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.QuoteRequestNotApproved)
        {
            // No 160 (belt and braces): the order's source quote covers a request that is no longer approved. Not recorded,
            // like the conversion's own refusal: the condition can change and the same key be retried.
            throw new SalesDraftServiceException(409, SalesQuoteProblemCodesV1.RequestNotApproved,
                [new("requestIds", SalesQuoteProblemCodesV1.RequestNotApproved)]);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("draft", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            // §8: a lost same-key race answers the winner, read afresh; a lost draft-version race (another
            // key moved the draft) is the caller's concurrent_change to retry with a fresh read.
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is null)
            {
                throw Store(exception);
            }

            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>
    /// YOL-D23 (2026-11-22) supersedes the older D2 persona exception for decisions: the stored creator cannot
    /// approve/reject in any persona and needs another approver. An authorized submitter or contributor decides
    /// (Sinan 2026-12-02, 5750987986 point 2). Withdraw remains creator-only.
    /// </summary>
    private static Task RequirePersonaFenceAsync(Scope scope, string commandName, SalesOrderDraft current, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (commandName)
        {
            case SalesDraftCommands.ApproveV1 or SalesDraftCommands.RejectV1
                when IsPreparer(scope, current):
                throw new SalesDraftServiceException(403, "forbidden");
            case SalesDraftCommands.WithdrawV1 when !IsOwn(scope, current):
                throw new SalesDraftServiceException(403, "forbidden");
            default:
                return Task.CompletedTask;
        }
    }

    // ---- authority ------------------------------------------------------------------------------

    /// <summary>
    /// The released authority of one call. <paramref name="IsSystemRead"/> marks the plan S2 shipment gate's company-scoped system
    /// read (<see cref="ISalesShipmentRiskGateSource"/>): no actor, role or Sales permission is part of it, and every later fence
    /// re-checks only that the server-resolved company is still the same. Only the gate's read creates such a scope; it never
    /// reaches a write.
    /// </summary>
    private sealed record Scope(
        Guid CompanyId,
        string ActorId,
        IReadOnlyCollection<string> RoleCodes,
        bool IsSalesSupport,
        bool IsSystemRead = false,
        bool RequiresSubcontractTaxAuthority = false);

    /// <summary>
    /// The fence: capture server identity/company, read the active persona, then make the permission
    /// measurement the final await and re-check the live binding before releasing a scope.
    /// </summary>
    private async Task<Scope> RequireAsync(string? permission, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            throw new SalesDraftServiceException(401, "unauthenticated");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty
            || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (string.IsNullOrWhiteSpace(permission) || !ErpPermissions.IsKnown(permission))
        {
            // A name the central catalogue does not know is a setup gap, reported as such (never a grant).
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var currentRoleCodes = await activeRoleCodes.GetActiveRoleCodesAsync(companyId, cancellationToken);
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return new Scope(
            companyId,
            actorId,
            [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            currentRoleCodes.Contains(ErpPersonaRoleCodes.SalesSupport));
    }

    private async Task<Scope> RequireStillAsync(Scope scope, string? permission, CancellationToken cancellationToken)
    {
        if (scope.IsSystemRead)
        {
            // Plan S2 system read: the consumer measured its own authority; here only the company must still be the same.
            if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyContext.CompanyId != scope.CompanyId)
            {
                throw new SalesDraftServiceException(403, "forbidden");
            }

            return scope;
        }

        var current = await RequireAsync(permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (scope.RequiresSubcontractTaxAuthority)
        {
            var approval = await RequireAsync(bindings.ApprovePermission, cancellationToken);
            if (approval.CompanyId != scope.CompanyId || approval.ActorId != scope.ActorId) throw new SalesDraftServiceException(403, "forbidden");
        }
        return current with { RequiresSubcontractTaxAuthority = scope.RequiresSubcontractTaxAuthority };
    }

    /// <summary>An awaited read is released only under the authority a success would need (the Product fence, #276).</summary>
    private async Task<T> GuardedAsync<T>(Scope scope, string? permission, Func<Task<T>> read, CancellationToken cancellationToken) =>
        (await GuardedWithScopeAsync(scope, permission, read, cancellationToken)).Result;

    private async Task<(T Result, Scope Scope)> GuardedWithScopeAsync<T>(Scope scope, string? permission, Func<Task<T>> read,
        CancellationToken cancellationToken)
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
        var current = await RequireStillAsync(scope, permission, cancellationToken);
        return (result, current);
    }

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId == companyId && currentUser.CanAccessCompany(companyId);

    private SalesDraftWriteEnvelope Envelope(Scope scope, SalesCommandMetadata metadata) =>
        Envelope(scope, metadata, bindings.CreatePermission!);

    private SalesDraftWriteEnvelope Envelope(Scope scope, SalesCommandMetadata metadata, string permission) =>
        new(scope.ActorId, permission, scope.RoleCodes, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

    // ---- contract deltas (card decisions 2 and 3) ---------------------------------------------

    // SALES-A2a: the delivery address and the contact have their owner port (the Cari contact information) and
    // are validated in ReadOwnerReferencesAsync; the other four still have none (T28, the Cari terms catalogue,
    // the Identity user list, the source module) and stay refused here, never stored unvalidated.
    private static void RefuseUnavailableOwnerReferences(CreateSalesOrderDraftRequest request)
    {
        var errors = new List<SalesDraftFieldError>();
        foreach (var (field, reference) in new (string, SalesDraftOwnerReferenceV1?)[]
                 {
                     ("responsible", request.Responsible), ("paymentTerms", request.PaymentTerms),
                     ("sourceStrategy", request.SourceStrategy), ("package", request.Package),
                 })
        {
            if (reference is not null)
            {
                errors.Add(new(field, SalesDraftProblemCodesV1.OwnerReferenceUnavailable));
            }
        }

        if (errors.Count > 0)
        {
            throw new SalesDraftServiceException(422, SalesDraftProblemCodesV1.OwnerReferenceUnavailable, errors);
        }
    }

    // ---- manual price and discount (K3, Sinan 5748258299) --------------------------------------

    /// <summary>Every commercial field the request carries, as the field errors a refusal would name.</summary>
    private static List<SalesDraftFieldError> CommercialFields(CreateSalesOrderDraftRequest request)
    {
        var fields = new List<SalesDraftFieldError>();
        for (var index = 0; index < request.Lines.Count; index++)
        {
            var line = request.Lines[index];
            if (line.UnitPrice is not null) fields.Add(new($"lines[{index}].unitPrice", SalesDraftProblemCodesV1.PriceWriteForbidden));
            if (line.PriceUnitId is not null) fields.Add(new($"lines[{index}].priceUnitId", SalesDraftProblemCodesV1.PriceWriteForbidden));
            if (line.DiscountPercent is not null) fields.Add(new($"lines[{index}].discountPercent", SalesDraftProblemCodesV1.PriceWriteForbidden));
        }

        return fields;
    }

    /// <summary>
    /// The separate price-write fence: the SAME actor in the SAME company as the create scope must hold
    /// the price permission now. Anything else — not granted, another actor, another company, a name the
    /// catalogue does not know (503, a setup gap) — refuses the whole request: nothing of a price is
    /// stored without it, and the create permission alone never confers it.
    /// </summary>
    private async Task RequirePriceWriteAsync(Scope scope, IReadOnlyList<SalesDraftFieldError> fields, CancellationToken cancellationToken)
    {
        try
        {
            await RequireStillAsync(scope, bindings.PricePermission, cancellationToken);
        }
        catch (SalesDraftServiceException exception) when (exception.Status == 403)
        {
            throw new SalesDraftServiceException(403, SalesDraftProblemCodesV1.PriceWriteForbidden, fields);
        }
    }

    // ---- owners ---------------------------------------------------------------------------------

    private Task RequireAccountAsync(Scope scope, CreateSalesOrderDraftRequest request, CancellationToken cancellationToken) =>
        RequireAccountAsync(scope, bindings.CreatePermission, request.PartyId, request.CompanyAccountId, cancellationToken);

    /// <summary>
    /// The Cari owner's answer for the customer (party + account of that party + this company + both active), measured under
    /// <paramref name="permission"/> — the draft's create name, or (API-20) the request's write name. The draft's rules, unchanged.
    /// </summary>
    private async Task RequireAccountAsync(Scope scope, string? permission, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        var answer = await GuardedAsync(scope, permission,
            () => accounts.GetAuthorizedAsync(partyId, companyAccountId, cancellationToken), cancellationToken);
        switch (answer.Outcome)
        {
            case SalesPartyAccountOutcomeV1.Found when answer.Account is { } account:
                if (account.PartyId != partyId || account.CompanyAccountId != companyAccountId)
                {
                    throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
                }

                if (account.CompanyId != scope.CompanyId)
                {
                    throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.AccountState,
                        [new("companyAccountId", "company_mismatch")]);
                }

                if (!account.PartyIsActive || !account.AccountIsActive)
                {
                    throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.AccountState,
                        [new("companyAccountId", "passive_company_account")]);
                }

                return;
            case SalesPartyAccountOutcomeV1.NotFound:
                throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.AccountState,
                    [new("partyId", "invalid_reference"), new("companyAccountId", "invalid_reference")]);
            case SalesPartyAccountOutcomeV1.Denied:
                throw new SalesDraftServiceException(403, "forbidden");
            default:
                throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CounterpartyProviderUnavailable);
        }
    }

    private sealed record OwnerReferences(OwnerReference? DeliveryAddress, OwnerReference? Contact);

    /// <summary>
    /// SALES-A2a (Business 5745076917 item 2): the delivery address and the contact are the Cari owner's
    /// operational address / contact of the draft's party account, read ONCE through
    /// <see cref="ISalesPartyContactInformationPortV1"/> after the account answered, under the same fence
    /// as every owner read. A reference the owner does not list, or lists inactive, is 422
    /// <see cref="SalesDraftProblemCodesV1.OwnerReferenceInvalid"/> (not recorded: the next attempt asks
    /// again); a reference at another version than the owner's is the terminal 409
    /// <see cref="SalesDraftProblemCodesV1.VersionConflict"/> of ADR-011 §7, recorded under the key like the
    /// Product owner's stale version. The draft stores the identity and the owner's version — never a copy of
    /// the address or the person. Without a reference the port is not asked; without a port a reference is 503.
    /// </summary>
    private async Task<OwnerReferences> ReadOwnerReferencesAsync(Scope scope, CreateSalesOrderDraftRequest request,
        SalesDraftWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken, string commandName = SalesDraftCommands.CreateV1)
    {
        if (request.DeliveryAddress is null && request.Contact is null)
        {
            return new OwnerReferences(null, null);
        }

        if (contactInformation is null)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CounterpartyProviderUnavailable);
        }

        return await ReadContactReferencesAsync(scope, bindings.CreatePermission, request.PartyId, request.CompanyAccountId,
            request.DeliveryAddress, request.Contact,
            refusal => TerminalAsync(scope, bindings.CreatePermission, envelope, requestHash, refusal, cancellationToken, commandName),
            cancellationToken);
    }

    /// <summary>
    /// The SALES-A2a contact-information read of one party account under <paramref name="permission"/>: each named reference must
    /// be an ACTIVE address / contact of that account at the owner's version (422 <c>owner_reference_invalid</c> otherwise; a
    /// stale version is the key's terminal 409 through <paramref name="terminal"/>). The create's rules, shared with the API-04
    /// header revision. The port must be composed (503 otherwise).
    /// </summary>
    private async Task<OwnerReferences> ReadContactReferencesAsync(Scope scope, string? permission, Guid partyId, Guid companyAccountId,
        SalesDraftOwnerReferenceV1? requestedAddress, SalesDraftOwnerReferenceV1? requestedContact,
        Func<SalesDraftTerminalRefusal, Task<SalesDraftServiceException>> terminal, CancellationToken cancellationToken)
    {
        if (contactInformation is null)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CounterpartyProviderUnavailable);
        }

        var answer = await GuardedAsync(scope, permission,
            () => contactInformation.GetContactInformationAsync(partyId, companyAccountId, cancellationToken), cancellationToken);
        SalesPartyContactInformationV1 information;
        switch (answer.Outcome)
        {
            case SalesPartyContactInformationOutcomeV1.Found when answer.Information is { } found:
                // The account read already bound the account to this company; an answer for another party, account or
                // company here is the provider contradicting itself, not the user's input: 503, never a user error.
                if (found.PartyId != partyId || found.CompanyAccountId != companyAccountId
                    || found.CompanyId != scope.CompanyId)
                {
                    throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
                }

                information = found;
                break;
            case SalesPartyContactInformationOutcomeV1.NotFound:
                throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.AccountState,
                    [new("partyId", "invalid_reference"), new("companyAccountId", "invalid_reference")]);
            case SalesPartyContactInformationOutcomeV1.Denied:
                throw new SalesDraftServiceException(403, "forbidden");
            default:
                throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CounterpartyProviderUnavailable);
        }

        var invalid = new List<SalesDraftFieldError>();
        var stale = new List<SalesDraftFieldError>();
        var deliveryAddress = Resolve("deliveryAddress", requestedAddress,
            information.Addresses.Select(address => (address.Id, address.Version, address.IsActive)), invalid, stale);
        var contact = Resolve("contact", requestedContact,
            information.Contacts.Select(person => (person.Id, person.Version, person.IsActive)), invalid, stale);
        if (invalid.Count > 0)
        {
            throw new SalesDraftServiceException(422, SalesDraftProblemCodesV1.OwnerReferenceInvalid, invalid);
        }

        if (stale.Count > 0)
        {
            throw await terminal(new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, stale));
        }

        return new OwnerReferences(deliveryAddress, contact);
    }

    /// <summary>One owner item the request named: listed and active → the stored reference; otherwise its field error.</summary>
    private static OwnerReference? Resolve(string field, SalesDraftOwnerReferenceV1? requested,
        IEnumerable<(Guid Id, string Version, bool IsActive)> owned, List<SalesDraftFieldError> invalid, List<SalesDraftFieldError> stale)
    {
        if (requested is null)
        {
            return null;
        }

        var matches = owned.Where(item => item.Id == requested.Id).ToArray();
        if (matches.Length > 1 || (matches.Length == 1 && (matches[0].Id == Guid.Empty || string.IsNullOrWhiteSpace(matches[0].Version))))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        if (matches.Length == 0 || !matches[0].IsActive)
        {
            invalid.Add(new(field, SalesDraftProblemCodesV1.OwnerReferenceInvalid));
            return null;
        }

        if (!string.Equals(matches[0].Version, requested.ExpectedVersion.Trim(), StringComparison.Ordinal))
        {
            stale.Add(new(field, SalesDraftProblemCodesV1.VersionConflict));
            return null;
        }

        // The owner's version text as the owner returned it (the comparison was ordinal, so they are equal).
        return new OwnerReference(requested.Id, matches[0].Version);
    }

    private Task<MoneyProfileSnapshot> ReadMoneyProfileAsync(Scope scope, CreateSalesOrderDraftRequest request,
        CancellationToken cancellationToken) =>
        ReadMoneyProfileAsync(scope, bindings.CreatePermission, request.CurrencyId, request.BusinessDate, cancellationToken);

    /// <summary>
    /// The Settings money profile of the currency on the business date for the ORDER operation, measured under
    /// <paramref name="permission"/> — the draft's create name, or (API-22) the quote's write name: a quote's prices become the
    /// order's (No 162), so they are checked against the order's profile. The draft's rules, unchanged.
    /// </summary>
    private async Task<MoneyProfileSnapshot> ReadMoneyProfileAsync(Scope scope, string? permission, Guid currencyId, DateOnly businessDate,
        CancellationToken cancellationToken)
    {
        MoneyProfileV1 profile;
        try
        {
            profile = await GuardedAsync(scope, permission,
                () => settings.GetMoneyProfileAsync(currencyId, SalesMoneyOperations.OrderDraftV1, businessDate,
                    cancellationToken), cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            throw Settings(exception, "currencyId", SettingsPrerequisiteCodesV1.MoneyProfileNotFound,
                SalesDraftProblemCodesV1.UnsupportedCurrency);
        }

        if (profile.CompanyId != scope.CompanyId || profile.CurrencyId != currencyId
            || !string.Equals(profile.Operation, SalesMoneyOperations.OrderDraftV1, StringComparison.Ordinal)
            || profile.Profile.ProfileId == Guid.Empty || profile.Profile.Version <= 0 || profile.Scale < 0)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        // Validity (active, in effect on the business date) is the domain's rule: sales_money_profile_not_in_effect.
        return new MoneyProfileSnapshot(profile.CompanyId, profile.CurrencyId, profile.Operation, profile.Profile.ProfileId,
            profile.Profile.Version.ToString(CultureInfo.InvariantCulture), businessDate, profile.IsActive,
            profile.EffectiveFrom, profile.EffectiveThrough, profile.Scale);
    }

    private async Task<SalesDraftLineInput> ReadLineAsync(Scope scope, CreateSalesOrderDraftRequest request, MoneyProfileSnapshot money,
        int index, SalesDraftWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken,
        string commandName = SalesDraftCommands.CreateV1)
    {
        var line = request.Lines[index];
        var (product, orderUnit) = await ReadProductUnitAsync(scope, bindings.CreatePermission, index, line.ProductId,
            line.ExpectedProductVersion, line.OrderUnitId, request.BusinessDate,
            refusal => TerminalAsync(scope, bindings.CreatePermission, envelope, requestHash, refusal, cancellationToken, commandName),
            cancellationToken);
        var slices = line.RequestedDeliverySlices?
            .Select(slice => new DeliverySliceInput(slice.SliceId, slice.OrderUnitId, slice.Quantity, Decimal(slice.Quantity),
                slice.RequestedDeliveryDate))
            .ToArray();
        return new SalesDraftLineInput(line.LineId, product, orderUnit, line.Quantity, Decimal(line.Quantity),
            line.RequestedDeliveryDate, line.Note, Commercial: Commercial(line, index, product, money), RequestedDeliverySlices: slices,
            CertificateRequest: line.CertificateRequest);
    }

    /// <summary>
    /// The Product owner's eligibility of one line (three unit bindings) and the Settings owner's profile of its order unit,
    /// both for this company on the business date and measured under <paramref name="permission"/> — the draft's create
    /// name, or (API-20) the request's write name. A stale product version is the key's terminal refusal through
    /// <paramref name="terminal"/> (ADR-011 §7). The draft's rules, unchanged; only the caller's line shape moved out.
    /// </summary>
    private async Task<(ProductSnapshot Product, UnitProfileSnapshot OrderUnit)> ReadProductUnitAsync(Scope scope, string? permission,
        int index, Guid productId, string expectedProductVersion, Guid orderUnitId, DateOnly businessDate,
        Func<SalesDraftTerminalRefusal, Task<SalesDraftServiceException>> terminal, CancellationToken cancellationToken)
    {
        var productField = $"lines[{index}].productId";
        var unitField = $"lines[{index}].orderUnitId";
        if (products is null)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ProductEligibilityUnavailable);
        }

        ProductSalesEligibilityV1 eligibility;
        try
        {
            eligibility = await GuardedAsync(scope, permission,
                () => products.EvaluateAsync(new ProductSalesSelectionV1(productId, expectedProductVersion, orderUnitId,
                    businessDate), cancellationToken), cancellationToken);
        }
        catch (ProductOperationException exception)
        {
            throw exception.StatusCode switch
            {
                401 => new SalesDraftServiceException(401, "unauthenticated"),
                403 => new SalesDraftServiceException(403, "forbidden"),
                409 => await terminal(
                    new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new(productField, exception.Code)])),
                400 or 404 or 422 => new SalesDraftServiceException(422, "unsupported_product", [new(productField, exception.Code)]),
                _ => new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ProductEligibilityUnavailable),
            };
        }
        catch (SettingsPrerequisiteException exception)
        {
            // B-31: the eligibility reads the line's unit profiles from the Settings owner and lets its refusal through;
            // the same answers the order unit's own profile read below gives, never an unmapped 500.
            throw Settings(exception, unitField, SettingsPrerequisiteCodesV1.UnitProfileNotFound, "unsupported_unit");
        }
        catch (InvalidOperationException)
        {
            // B-31: a product record the owner cannot restore is the owner being unavailable, not a server fault of Sales.
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ProductEligibilityUnavailable);
        }

        if (eligibility.Snapshot is not { } snapshot)
        {
            var errors = (eligibility.Errors ?? []).Select(error => new SalesDraftFieldError($"lines[{index}].{error.Field}", error.Code)).ToArray();
            if (errors.Length == 0)
            {
                throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
            }

            // A stale product version is the terminal refusal of ADR-011 §7: recorded and replayed under this key.
            if (errors.Any(error => error.Code == ProductApiV1.VersionConflict))
            {
                throw await terminal(new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, errors));
            }

            throw new SalesDraftServiceException(422, "unsupported_product", errors);
        }

        if (snapshot.ProductId != productId || snapshot.EffectiveOn != businessDate
            || string.IsNullOrWhiteSpace(snapshot.ProductVersion) || string.IsNullOrWhiteSpace(snapshot.Code)
            || string.IsNullOrWhiteSpace(snapshot.Name)
            // A service (HZM) product has no stock unit (SINAN-CEVAP 2026-12-09 on Issue #1189; KIM-D108): the owner's null
            // is kept as null and the line moves no stock; a stock unit the owner did name must be complete.
            || (snapshot.StockUnit is not null ? [snapshot.StockUnit, snapshot.SalesUnit, snapshot.OrderUnit]
                : new[] { snapshot.SalesUnit, snapshot.OrderUnit }).Any(unit =>
                unit is null || unit.CompanyId != scope.CompanyId || unit.UnitId == Guid.Empty || unit.ProfileId == Guid.Empty
                || string.IsNullOrWhiteSpace(unit.Version)))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        if (snapshot.OrderUnit.UnitId != orderUnitId)
        {
            throw new SalesDraftServiceException(422, "unsupported_unit", [new(unitField, "unsupported_unit")]);
        }

        UnitProfileV1 profile;
        try
        {
            profile = await GuardedAsync(scope, permission,
                () => settings.GetUnitProfileAsync(orderUnitId, businessDate, cancellationToken), cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            throw Settings(exception, unitField, SettingsPrerequisiteCodesV1.UnitProfileNotFound, "unsupported_unit");
        }

        if (profile.CompanyId != scope.CompanyId || profile.UnitId != orderUnitId
            || profile.Profile.ProfileId != snapshot.OrderUnit.ProfileId
            || profile.Profile.Version.ToString(CultureInfo.InvariantCulture) != snapshot.OrderUnit.Version
            || profile.Scale < 0 || string.IsNullOrWhiteSpace(profile.UnitCode) || string.IsNullOrWhiteSpace(profile.DimensionCode))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        // SAT-D443: only kilogram and the standard piece unit are sold in this train; metre (or any other dimension) is refused,
        // never counted as pieces. A service (HZM) line is entered in the card's own sales unit among kg, sefer, saat and adet
        // (SINAN-CEVAP 2026-12-09, Issue #1189 7564357876; SINAN-CEVAP 7568477609); the owner's order unit must then be that sales unit.
        var service = snapshot.StockUnit is null;
        if (service && (snapshot.SalesUnit.UnitId != snapshot.OrderUnit.UnitId || snapshot.SalesUnit.ProfileId != snapshot.OrderUnit.ProfileId
            || !string.Equals(snapshot.SalesUnit.Version, snapshot.OrderUnit.Version, StringComparison.Ordinal)))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        if (!SalesOrderUnitPolicy.IsApproved(profile, service))
        {
            throw new SalesDraftServiceException(422, "unsupported_unit", [new(unitField, "unsupported_unit")]);
        }

        var product = new ProductSnapshot(snapshot.ProductId, snapshot.ProductVersion, snapshot.Code, snapshot.Name, snapshot.EffectiveOn,
            snapshot.StockUnit is null ? null : Binding(snapshot.StockUnit), Binding(snapshot.SalesUnit), Binding(snapshot.OrderUnit));
        var orderUnit = new UnitProfileSnapshot(profile.CompanyId, profile.UnitId, profile.UnitCode, profile.DimensionCode,
            profile.Profile.ProfileId, profile.Profile.Version.ToString(CultureInfo.InvariantCulture), profile.IsKilogram,
            profile.Scale, Math.Min(profile.Scale, Quantity.AllowedScale(SalesOrderDraft.QuantityUnitOf(profile.IsKilogram, profile.DimensionCode))),
            profile.IsActive, profile.EffectiveFrom, profile.EffectiveThrough);
        return (product, orderUnit);
    }

    /// <summary>
    /// K3: the line's commercial fields as the domain takes them, checked here first so a refusal names the
    /// field (`lines[i].unitPrice` …) — the domain applies the same rules again on the draft (its word is
    /// final). Mathematical validity only: the price's decimals against the approved money profile's scale
    /// (Ö2, never rounded; zero is an explicit price), the price unit among the product owner's three unit
    /// bindings, the discount within 0..100 and never without a price. No threshold is invented (D5), and
    /// no amount is computed. Null stays null.
    /// </summary>
    private static CommercialDraftFields? Commercial(SalesOrderDraftLineRequest line, int index, ProductSnapshot product, MoneyProfileSnapshot money)
    {
        if (line.UnitPrice is null && line.PriceUnitId is null && line.DiscountPercent is null)
        {
            return null;
        }

        // The wire already required the pairing and the decimal shape (SalesDraftJson.ReadCreate).
        if (line.UnitPrice is { } price)
        {
            if (SalesOrderDraft.DecimalPlaces(price) > money.Scale)
            {
                throw new SalesDraftServiceException(422, "validation_failed", [new($"lines[{index}].unitPrice", SalesRuleCodes.PriceScaleExceeded)]);
            }

            var priceUnit = line.PriceUnitId!.Value;
            if (priceUnit != product.StockUnit?.UnitId && priceUnit != product.SalesUnit.UnitId && priceUnit != product.OrderUnit.UnitId)
            {
                throw new SalesDraftServiceException(422, "validation_failed", [new($"lines[{index}].priceUnitId", SalesRuleCodes.PriceUnitUnsupported)]);
            }
        }

        if (line.DiscountPercent is { } discount)
        {
            if (line.UnitPrice is null)
            {
                throw new SalesDraftServiceException(422, "validation_failed", [new($"lines[{index}].discountPercent", SalesRuleCodes.DiscountWithoutPrice)]);
            }

            if (!SalesOrderDraft.IsPercent(discount))
            {
                throw new SalesDraftServiceException(422, "validation_failed", [new($"lines[{index}].discountPercent", SalesRuleCodes.DiscountOutOfRange)]);
            }
        }

        return new CommercialDraftFields(line.UnitPrice, line.PriceUnitId, line.DiscountPercent);
    }

    private static UnitBindingSnapshot Binding(ProductSalesUnitProfileV1 unit) =>
        new(unit.CompanyId, unit.UnitId, unit.ProfileId, unit.Version);

    // decimal(18,3): at most 15 integer digits; a wider text is refused at the wire, never a provider exception at the save.
    private const int MaximumIntegerDigits = 15;

    /// <summary>
    /// The wire's plain decimal text as the domain's value — Ö2 "never rounded" (FİNANS #350 P2-1, the same pattern here): the
    /// text is validated lexically FIRST — digits and one inner '.', a non-zero digit, at most the kilogram cap of decimals
    /// (Settings' <see cref="ExactPositiveDecimalV1"/>, the Finance / Inventory shape; a count unit's tighter scale is the
    /// domain's <c>AppliedScale</c>) and at most 15 integer digits — and only the validated text is converted, so a text with
    /// more digits than a decimal holds can never round ("2.9999999999999999999999999999999" is refused; it never became 3 with
    /// the verbatim text kept beside it). <see cref="SalesDraftJson"/> checks the shape only.
    /// </summary>
    private static decimal Decimal(string text)
    {
        try
        {
            ExactPositiveDecimalV1.Parse(text, Quantity.KilogramScale);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_decimal_scale_exceeded")
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("quantity", SalesRuleCodes.QuantityScaleExceeded)]);
        }
        catch (SettingsPrerequisiteException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("quantity", "invalid_decimal_text")]);
        }

        var point = text.IndexOf('.', StringComparison.Ordinal);
        var integerPart = point < 0 ? text : text[..point];
        if (integerPart.TrimStart('0').Length > MaximumIntegerDigits)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("quantity", SalesDraftStoreCodes.ValueDoesNotFit)]);
        }

        // At most 18 significant digits by now: the conversion is exact.
        return decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// ADR-011 §7: a terminal refusal is recorded under the key before it is answered. If another
    /// caller of the same key took the record meanwhile (§8), the winner's result is answered: its
    /// refusal as a replay, its draft through <see cref="RaceWon"/>; a key left empty by the race
    /// answers this refusal unrecorded (the retry records or replays).
    /// </summary>
    private async Task<SalesDraftServiceException> TerminalAsync(Scope scope, string? permission, SalesDraftWriteEnvelope envelope, string requestHash,
        SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken, string commandName = SalesDraftCommands.CreateV1,
        Guid? draftId = null)
    {
        await RequireStillAsync(scope, permission, cancellationToken);
        try
        {
            await store.RecordRefusalAsync(envelope, requestHash, refusal, cancellationToken, commandName, draftId);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);

            if (won is not null)
            {
                if (won.Refusal is { } recorded)
                {
                    return new SalesDraftServiceException(recorded.Status, recorded.Code, recorded.Errors, isReplay: true,
                        originalCorrelationId: won.OriginalCorrelationId);
                }

                if (commandName is SalesDraftCommands.ApprovePriceFloorExceptionsV1 or SalesDraftCommands.ApproveDiscountExceptionsV1
                    && won.Result is { } result)
                {
                    throw new RaceWon(await ReplayedResultAsync(scope, result, won.OriginalCorrelationId, cancellationToken));
                }

                throw new RaceWon(Response(scope, won.Draft!, true, won.OriginalCorrelationId, await DiscloseAsync(scope, cancellationToken)));
            }
        }

        return new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors);
    }

    private static SalesDraftServiceException Settings(SettingsPrerequisiteException exception, string field,
        string notFoundCode, string notFoundAnswer) => exception.Code switch
    {
        "settings_access_denied" => new SalesDraftServiceException(403, "settings_access_denied"),
        _ when exception.Code == notFoundCode => new SalesDraftServiceException(422, notFoundAnswer, [new(field, notFoundAnswer)]),
        _ => new SalesDraftServiceException(503, "settings_provider_unavailable"),
    };

    private static SalesDraftServiceException Store(SalesDraftStoreException exception) => exception.Code switch
    {
        SalesDraftStoreCodes.SameKeyPayloadMismatch => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch, innerException: exception),
        SalesDraftStoreCodes.ConcurrentChange => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.ConcurrentChange, innerException: exception),
        SalesDraftStoreCodes.InvalidCursor => new SalesDraftServiceException(400, SalesDraftProblemCodesV1.InvalidCursor, innerException: exception),
        SalesDraftStoreCodes.CompanyContextMismatch => new SalesDraftServiceException(403, "forbidden", innerException: exception),
        SalesDraftStoreCodes.ValueDoesNotFit => new SalesDraftServiceException(422, "validation_failed", [new("draft", exception.Code)], innerException: exception),
        _ => new SalesDraftServiceException(503, "service_unavailable", innerException: exception),
    };

    // ---- mapping --------------------------------------------------------------------------------

    private static SalesOrderDraftResponse Response(Scope scope, SalesOrderDraft draft, bool isReplay, string originalCorrelationId, SalesPriceDisclosure disclosure) =>
        new(Detail(draft, disclosure, IsOwn(scope, draft), IsPreparer(scope, draft)), isReplay, originalCorrelationId);

    /// <summary>D2: the caller is the draft's stored creator — the one relationship the withdrawal fence and the screen's mirror share.</summary>
    private static bool IsOwn(Scope scope, SalesOrderDraft draft) =>
        draft.CreatedBy is not null && string.Equals(draft.CreatedBy, scope.ActorId, StringComparison.Ordinal);

    /// <summary>
    /// K3 P2: the price READ name is ASKED, never required — the operation's own permission was required before
    /// this. Unregistered → 503 (a setup gap, reported, never a grant — Head A's rule); granted company-wide for
    /// this actor in this company → the texts are disclosed; anything else → <see cref="SalesPriceDisclosure.Withheld"/>.
    /// Asked at the moment of answering, after every other fence, so the disclosure is the authority's freshest word.
    /// The WRITE name does not confer it (ASSUMPTION-SALESP-6, reversible by a grant, not by code).
    /// </summary>
    private async Task<SalesPriceDisclosure> DiscloseAsync(Scope scope, CancellationToken cancellationToken)
    {
        var permission = bindings.PriceReadPermission;
        if (string.IsNullOrWhiteSpace(permission) || !ErpPermissions.IsKnown(permission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var read = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        return read.IsGranted && read.IsCompanyWide && Matches(scope.CompanyId, scope.ActorId)
            ? SalesPriceDisclosure.Visible
            : SalesPriceDisclosure.Withheld;
    }

    private static SalesOrderDraftSummaryView Summary(SalesOrderDraft draft) =>
        new(draft.Id, draft.CompanyId, draft.DocumentNo, draft.Kind.ToString(), draft.State.ToString(),
            draft.Version.ToString(CultureInfo.InvariantCulture), SalesDraftApiV1.RevisionText(draft.Revision), draft.Header.PartyId,
            draft.Header.CompanyAccountId, draft.Header.CurrencyId, draft.Header.BusinessDate, draft.CreatedAtUtc, draft.Lines.Count,
            draft.ApprovalState.ToString(), CommercialStage(draft), ProductSnapshots(draft), draft.IsSubcontractService ? true : null,
            draft.LegacyReference?.OrderNo);

    private static IReadOnlyList<SalesOrderDraftProductSnapshotViewV1> ProductSnapshots(SalesOrderDraft draft) =>
        [.. draft.Lines
            .Select(line => new SalesOrderDraftProductSnapshotViewV1(
                line.Product.ProductId, line.Product.ProductVersion, line.Product.Code, line.Product.Name,
                line.OrderUnit.UnitId, line.OrderUnit.UnitCode))
            .Distinct()];

    private static SalesCommercialStageV1 CommercialStage(SalesOrderDraft draft) =>
        // SAT-D115: an order the customer accepted earlier stays an order after rejecting a newer revision (it goes on as accepted).
        draft.CustomerAcceptanceRequired && !draft.IsCustomerAccepted && draft.CustomerAcceptedFallback is null
            ? SalesCommercialStageV1.Quote
            : SalesCommercialStageV1.Order;

    /// <summary>Withheld ⇒ the three commercial fields are null BECAUSE of the marker; Visible ⇒ the texts as stored (null = unpriced).</summary>
    private static SalesOrderDraftDetailView Detail(
        SalesOrderDraft draft,
        SalesPriceDisclosure disclosure,
        bool isOwnDraft,
        bool isOwnDecisionRestricted) =>
        new(Summary(draft), draft.Header.RequestedDeliveryDate, draft.Header.Note,
            [.. draft.Lines.Select(line => new SalesOrderDraftLineDetail(line.Id, line.LineNo, line.Product.ProductId,
                line.Product.ProductVersion, line.Product.Code, line.Product.Name, line.OrderUnit.UnitId, line.QuantityText,
                Disclosed(disclosure, line.Commercial.UnitPrice), Disclosed(disclosure, line.Commercial.PriceUnitId), line.RequestedDeliveryDate, line.Note,
                line.RequestedDeliverySlices.Count == 0
                    ? null
                    : [.. line.RequestedDeliverySlices.Select(slice => new SalesDraftDeliverySliceV1(slice.SliceId, line.OrderUnit.UnitId,
                        slice.QuantityText, slice.RequestedDeliveryDate))],
                Disclosed(disclosure, line.Commercial.DiscountPercent), disclosure, line.OrderUnit.UnitCode,
                line.AddedInRevision is { } added ? SalesDraftApiV1.RevisionText(added) : null,
                KilogramsPerUnitText(draft, line.Id), KilogramsPerUnitConflict(draft, line.Id),
                draft.LegacyReference?.LineNos.GetValueOrDefault(line.Id), line.CertificateRequest))],
            Reference(draft.Header.DeliveryAddress), Reference(draft.Header.Contact), Reference(draft.Header.Responsible),
            Reference(draft.Header.PaymentTerms), Reference(draft.Header.SourceStrategy), Reference(draft.Header.Package),
            new SalesDraftApprovalV1(draft.Approval.SubmittedBy, draft.Approval.SubmittedAtUtc, draft.Approval.DecidedBy,
                draft.Approval.DecidedAtUtc, draft.Approval.RejectionReason),
            new SalesDraftCustomerAcceptanceV1(draft.CustomerAcceptanceRequired,
                draft.CustomerAcceptance is null ? null : SalesDraftApiV1.RevisionText(draft.CustomerAcceptance.Revision),
                draft.CustomerAcceptance?.AcceptedBy, draft.CustomerAcceptance?.AcceptedAtUtc, draft.IsCustomerAccepted,
                [.. draft.CustomerRejections.Select(rejection => new SalesDraftCustomerRejectionV1(
                    SalesDraftApiV1.RevisionText(rejection.Revision), rejection.RejectedBy, rejection.RejectedAtUtc, rejection.Reason))]),
            isOwnDraft, isOwnDecisionRestricted,
            draft.RemovedLines.Count == 0 ? null : [.. draft.RemovedLines.Select(line => new SalesOrderDraftRemovedLineV1(line.Id, line.LineNo,
                line.Product.ProductId, line.Product.Code, line.Product.Name, line.QuantityText, line.OrderUnit.UnitCode,
                SalesDraftApiV1.RevisionText(line.RemovedInRevision!.Value), line.ReplacedByLineId))]);

    private static SalesDraftRevisionV1 Revision(ApprovedRevisionSnapshot archived, SalesPriceDisclosure disclosure) =>
        new(SalesDraftApiV1.RevisionText(archived.Revision), archived.Approval.SubmittedBy, archived.Approval.SubmittedAtUtc,
            archived.Approval.DecidedBy, archived.Approval.DecidedAtUtc, archived.ArchivedAtUtc, archived.ArchivedBy,
            archived.MoneyProfileId, archived.MoneyProfileVersion, archived.MoneyScale,
            [.. archived.Lines.Select(line => new SalesDraftRevisionLineV1(line.LineId, line.LineNo, line.ProductId, line.ProductVersion,
                line.OrderUnitId, line.QuantityText, Disclosed(disclosure, line.Commercial.UnitPrice), Disclosed(disclosure, line.Commercial.PriceUnitId),
                Disclosed(disclosure, line.Commercial.DiscountPercent), disclosure, line.CertificateRequest))],
            archived.Reason);

    private static T? Disclosed<T>(SalesPriceDisclosure disclosure, T? value) =>
        disclosure == SalesPriceDisclosure.Visible ? value : default;

    private static SalesDraftOwnerReferenceV1? Reference(OwnerReference? reference) =>
        reference is null ? null : new SalesDraftOwnerReferenceV1(reference.Id, reference.ExpectedVersion);
}
