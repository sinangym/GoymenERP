using System.Globalization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// S5 API-32 — Fatura çekirdeği 1: a sales invoice DRAFT from approved shipment shares (SAT-D7: the ERP prepares and checks; the
/// official invoice is issued in the external program). The K3 skeleton: the write name (<c>sales.invoices.write</c>, SAT-D202)
/// and the price read are measured before anything is read, after every awaited owner read and right before the single save;
/// the replay comes before any owner is asked; one save writes the invoice, its lines, the attempt and the audit event.
/// <list type="bullet">
/// <item><b>Shares</b> — the Logistics owner's approved, not released dispatch-note lines of the customer
/// (<see cref="ISalesInvoiceableShipmentReadPortV1"/>), each WHOLE and at most once on an active invoice (AT-055, SAT-D94; the
/// store's unique active-share index decides a race).</item>
/// <item><b>Price basis</b> — the order's invoicing gate (SAT-D103/D114/D115/D121) must be <c>Open</c>; the line's commercial
/// fields and tax snapshot are the basis revision's (current, customer-accepted archive or last approved archive).</item>
/// <item><b>One invoice key</b> (SAT-D101) — one customer account, one currency (and money profile), one rate (SAT-D90/D170
/// resolved per shipment day, SAT-D172 written on the invoice), one due plan (SAT-D129: equal terms and equal dates).</item>
/// <item><b>Waits, never guesses</b> — a tax blocker (SAT-D135/D147), an exemption document dated after the shipment (SAT-D186),
/// a withholding line (the VUK 232 comparison is not decided), a missing price, rate or due date: 409 <c>invoice_not_ready</c>
/// with every reason; nothing is recorded under the key, so the same key asks again once the cause is gone.</item>
/// <item><b>Weighing difference</b> (SAT-S13) — each share's dispatch note must carry the Logistics weighing-difference record
/// (SAT-D389), not pending approval (SAT-D319 (6)), and pass at the scale kilograms (SAT-D322 (1)); see
/// <see cref="SalesDispatchWeighingInvoiceRule"/>.</item>
/// </list>
/// Amounts are <see cref="SalesInvoiceCalculator"/>'s only (SAT-D11/D75/D76, EK42 SAT-D223…D226).
/// </summary>
public sealed partial class SalesInvoiceService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation,
    ISalesInvoiceStore invoices,
    ISalesOrderDraftStore orders,
    ISettingsPrerequisiteProvider settings,
    TimeProvider timeProvider,
    ISalesInvoiceableShipmentReadPortV1? shipments = null,
    ISettingsExchangeRateResolverV1? exchangeRates = null,
    ISalesOfficialInvoiceReadPortV1? officialInvoices = null,
    SalesInvoiceMatchTolerancePolicy? matchTolerance = null,
    ISalesFinanceAdmissionPortV1? financeAdmission = null,
    ISalesInvoiceDiagnosticsV1? diagnostics = null,
    ISalesSubcontractServiceInvoiceStore? subcontractInvoices = null,
    ISalesSubcontractDeliveryWeighingReadPortV1? subcontractWeighings = null,
    ISalesDispatchWeighingDifferenceReadPortV1? weighingDifferences = null,
    ISalesSubcontractInvoiceLifecycleStoreV1? subcontractLifecycle = null,
    ISalesSubcontractInvoiceListStoreV1? subcontractInvoiceList = null,
    ISalesDocumentVisibilityStoreV1? documentVisibility = null,
    ISalesPartyCountryReadPortV1? partyCountry = null) : ISalesInvoiceService
{
    private const string WritePermission = SalesPermissionManifestV1.InvoicesWrite;
    private const string ReadPermission = SalesPermissionManifestV1.InvoicesRead;
    private const string DraftReadPermission = SalesPermissionManifestV1.DraftsRead;
    private const string ApprovePermission = SalesPermissionManifestV1.InvoicesApprove;
    private const string PriceReadPermission = SalesPermissionManifestV1.OrdersPriceRead;
    private const int MaximumCursorLength = 8192;

    public async Task<SalesInvoiceCommandResult> CreateInvoiceAsync(CreateSalesInvoiceRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(WritePermission, cancellationToken);
        await RequirePriceReadAsync(scope, cancellationToken);
        Validate(request);
        var requestHash = SalesInvoiceRequestHash.Compute(request);
        var envelope = new SalesDraftWriteEnvelope(scope.ActorId, WritePermission, scope.RoleCodes, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

        var replay = await StoreAsync(scope, () => invoices.FindInvoiceReplayAsync(envelope, requestHash, cancellationToken),
            cancellationToken);
        if (replay is not null)
        {
            return Result(replay, isReplay: true);
        }

        // B2c-3: a service line's due and rate day is the invoice preparation day — the server's business day of this create.
        var now = timeProvider.GetUtcNow();
        var businessDate = Day(now);
        var serviceRequests = request.ServiceLines ?? [];
        IReadOnlyDictionary<Guid, SalesInvoiceableShipmentV1> shares = request.Shares.Count == 0
            ? new Dictionary<Guid, SalesInvoiceableShipmentV1>()
            : await VisibleSharesAsync(scope, await ReadSharesAsync(scope, request, cancellationToken), cancellationToken);
        IReadOnlySet<Guid> invoiced = request.Shares.Count == 0
            ? new HashSet<Guid>()
            : await StoreAsync(scope,
                () => invoices.FindInvoicedShipmentsAsync([.. request.Shares.Select(share => share.ShipmentId)], cancellationToken),
                cancellationToken);
        var basisByOrder = await ReadOrdersAsync(scope, shares.Values.Select(share => share.SalesOrderId), cancellationToken);

        var reasons = new List<SalesDraftFieldError>();
        var prepared = new List<PreparedShare>(request.Shares.Count);
        for (var index = 0; index < request.Shares.Count; index++)
        {
            var field = string.Create(CultureInfo.InvariantCulture, $"shares[{index}]");
            if (!shares.TryGetValue(request.Shares[index].ShipmentId, out var share))
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.ShareNotInvoiceable));
                continue;
            }

            if (invoiced.Contains(share.ShipmentId))
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.ShareAlreadyInvoiced));
                continue;
            }

            if (Prepare(field, share, basisByOrder[share.SalesOrderId], reasons) is { } ready)
            {
                prepared.Add(ready);
            }
        }

        // B2c-3: the service lines, each against its order, its cap and what active invoices already hold.
        var services = await PrepareServiceLinesAsync(scope, request.CompanyAccountId, serviceRequests, businessDate, reasons,
            cancellationToken);

        // SAT-S13 (SAT-D389 / SAT-D405, SAT-D319 (6), SAT-D322 (1)): every note of a ready share waits on its weighing difference.
        var invoiceKilograms = await AddWeighingDifferenceWaitsAsync(scope, prepared, reasons, cancellationToken);

        var keyItems = prepared.Select(item => new InvoiceKeyItem(item.Field, item.ShipmentDate, item.Share.CustomerPartyId, item.Basis,
                item.DueDates, IsService: false))
            .Concat(services.Select(item => new InvoiceKeyItem(item.Field, businessDate, item.Basis.PartyId, item.Basis, item.DueDates,
                IsService: true)))
            .ToList();
        if (reasons.Count == 0)
        {
            RequireOneInvoiceKey(keyItems, businessDate, reasons);
        }

        if (reasons.Count > 0)
        {
            throw NotReady(reasons);
        }

        var first = keyItems[0];

        var rate = first.Basis.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            ? null
            : await ReadRateAsync(scope, first.Basis.CurrencyId, keyItems, businessDate, cancellationToken);

        var header = new SalesInvoiceHeader(first.PartyId, request.CompanyAccountId, first.Basis.CurrencyId,
            first.Basis.MoneyProfileId, first.Basis.MoneyProfileVersion, first.Basis.MoneyScale, businessDate, rate);
        var inputs = prepared.Select(item => ShareInput(item, invoiceKilograms[item.Share.ShipmentId],
            basisByOrder[item.Share.SalesOrderId])).Concat(services.Select(item => ServiceInput(item, businessDate))).ToList();
        var guards = services.Select(item => new SalesServiceLineInvoiceGuardV1(item.Order.Id, item.Order.Version, item.LineId,
            item.PreviouslyInvoiced, item.Cap, item.Quantity)).ToList();
        var invoiceId = Guid.NewGuid();

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        await RequirePriceReadAsync(scope, cancellationToken);
        SalesInvoiceStoreResult stored;
        try
        {
            stored = await invoices.StoreInvoiceAsync(envelope, requestHash, documentNo => SalesInvoice.Create(invoiceId, scope.CompanyId,
                documentNo, header, inputs, first.DueDates, first.Basis.DueTerms!, scope.ActorId, now,
                GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Kilogram), guards, cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.InvoiceServiceLineOverInvoiced)
        {
            // B2c-3: another invoice took the rest between the read and the save (the store re-checked under the counter).
            throw new SalesDraftServiceException(409, SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced,
                [new("serviceLines", SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced)]);
        }
        catch (SalesRuleException exception)
        {
            throw NotReady([new("shares", exception.Code switch
            {
                SalesRuleCodes.InvoiceTaxUnavailable => SalesInvoiceReasonCodesV1.TaxUnavailable,
                SalesRuleCodes.InvoiceAmountOutOfRange => SalesInvoiceReasonCodesV1.AmountOutOfRange,
                SalesRuleCodes.InvoiceDueDateMissing => SalesInvoiceReasonCodesV1.DueDatePending,
                _ => SalesInvoiceReasonCodesV1.LineUnpriced,
            })]);
        }
        catch (SalesDueTermsException exception) when (exception.Code == SalesDueTermsCodes.AmountNotSplittable)
        {
            throw NotReady([new("shares", SalesInvoiceReasonCodesV1.DueAmountNotSplittable)]);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            // ADR-011 §8: a racing caller of the same key answers the winner's invoice; another invoice that took a share first
            // leaves nothing under this key — 409 concurrent_change, and the retry names the share as already invoiced.
            var winner = await StoreAsync(scope, () => invoices.FindInvoiceReplayAsync(envelope, requestHash, cancellationToken),
                cancellationToken);
            return winner is not null ? Result(winner, isReplay: true) : throw Store(exception);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        // No fence after the commit (S03): the stored invoice is answered; the next request of the key meets the fence first.
        return Result(stored, stored.Outcome == SalesDraftWriteOutcome.Replayed);
    }

    public async Task<SalesInvoiceListResponse> GetInvoicesAsync(SalesInvoiceListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        // SAT-D238 (EK48): the list is open on the invoice read; the amounts are withheld here, in the backend, without the price read.
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (query.PageSize is < 1 or > SalesInvoiceApiV1.MaximumPageSize || query.Cursor is { Length: 0 or > MaximumCursorLength })
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var page = await StoreAsync(scope, () => invoices.ListInvoicesAsync(query.PageSize, query.Cursor, visibility, cancellationToken),
            cancellationToken, ReadPermission);
        await RequireSameVisibilityAsync(scope, visibility, cancellationToken);
        await RequireStillAsync(scope, ReadPermission, cancellationToken);
        var disclosure = await DisclosePriceAsync(scope, cancellationToken);
        // D list finding: the customers' names beside the page (null = shown by identity); the read permission is fenced after it.
        var parties = page.Items.Count == 0 ? null : await SalesListPartyDisplays.ReadAsync(partyDisplays, scope.CompanyId, scope.ActorId,
            page.Items.Select(invoice => invoice.Header.PartyId), cancellationToken);
        if (parties is not null) await RequireStillAsync(scope, ReadPermission, cancellationToken);
        return new SalesInvoiceListResponse([.. page.Items.Select(invoice => Summary(invoice, disclosure))], page.NextCursor, parties);
    }

    public async Task<SalesInvoiceDetailView> GetInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        await RequirePriceReadAsync(scope, cancellationToken);
        if (invoiceId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        await RequireVisibleInvoiceAsync(scope, ReadPermission, invoiceId, cancellationToken);
        var invoice = await StoreAsync(scope, () => invoices.FindInvoiceAsync(invoiceId, cancellationToken), cancellationToken,
            ReadPermission) ?? throw new SalesDraftServiceException(404, "not_found");
        await RequirePriceReadAsync(scope, cancellationToken);
        return View(invoice, isReplay: false);
    }

    public async Task<SalesDraftInvoicesResponse> GetDraftInvoicesAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(DraftReadPermission, cancellationToken);
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // Another company's draft is null under the tenant filter: 404, and no invoice is read for it.
        var draft = await StoreAsync(scope, () => orders.FindDraftAsync(draftId, cancellationToken), cancellationToken, DraftReadPermission);
        if (await VisibleOrderAsync(scope, draft, cancellationToken) is null || draft is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var page = await StoreAsync(scope,
            () => invoices.ListInvoicesOfOrderAsync(draft.Id, SalesInvoiceApiV1.MaximumDraftInvoices, cancellationToken),
            cancellationToken, DraftReadPermission);
        return new SalesDraftInvoicesResponse(
            [.. page.Items.Select(invoice => new SalesDraftInvoiceItemView(invoice.Id, invoice.DocumentNo, invoice.State.ToString(),
                invoice.Header.BusinessDate, invoice.Lines.Count(line => line.Share.SalesOrderId == draft.Id), invoice.Lines.Count,
                invoice.HoldsShares, invoice.CreatedAtUtc))],
            page.HasMore);
    }

    // ---- API-33: submit, approve, reject, cancel -------------------------------------------------------------------------

    public Task<SalesInvoiceCommandResult> SubmitInvoiceAsync(Guid invoiceId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideAsync(invoiceId, request, request?.ExpectedVersion, SalesInvoiceCommands.SubmitV1, WritePermission,
            SalesInvoiceStateHash.Compute(SalesInvoiceCommands.SubmitV1, invoiceId, request!), metadata,
            (target, actor, version, now) => target.Submit(version, actor, now),
            new SalesDraftStateAudit("sales.invoice.submitted.v1", "Submit", "Satış faturası onaya gönderildi"), cancellationToken);

    public Task<SalesInvoiceCommandResult> ApproveInvoiceAsync(Guid invoiceId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideAsync(invoiceId, request, request?.ExpectedVersion, SalesInvoiceCommands.ApproveV1, ApprovePermission,
            SalesInvoiceStateHash.Compute(SalesInvoiceCommands.ApproveV1, invoiceId, request!), metadata,
            (target, actor, version, now) => target.Approve(version, actor, now),
            new SalesDraftStateAudit("sales.invoice.approved.v1", "Approve", "Satış faturası onaylandı"), cancellationToken);

    public Task<SalesInvoiceCommandResult> RejectInvoiceAsync(Guid invoiceId, SalesDraftStateCommandRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideAsync(invoiceId, request, request?.ExpectedVersion, SalesInvoiceCommands.RejectV1, ApprovePermission,
            SalesInvoiceStateHash.Compute(SalesInvoiceCommands.RejectV1, invoiceId, request!), metadata,
            (target, actor, version, now) => target.Reject(version, actor, request!.Reason, now),
            new SalesDraftStateAudit("sales.invoice.rejected.v1", "Reject", "Satış faturası reddedildi"), cancellationToken);

    /// <summary>
    /// Sinan S2 (SAT-D96): the cancel never refuses because of payments. In this model only a draft or pending invoice cancels (no
    /// payment can be allocated to it yet, and Sales never writes Finance's allocation); the approved invoice's reverse record
    /// with the allocation-lift warning and its confirmation need Finance's port and are the next slice.
    /// </summary>
    public Task<SalesInvoiceCommandResult> CancelInvoiceAsync(Guid invoiceId, CancelSalesInvoiceRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideAsync(invoiceId, request is null ? null : new SalesDraftStateCommandRequest(request.ExpectedVersion, request.Reason),
            request?.ExpectedVersion, SalesInvoiceCommands.CancelV1, WritePermission,
            SalesInvoiceStateHash.Compute(invoiceId, request!), metadata,
            (target, actor, version, now) => target.Cancel(version, actor, request!.Reason, now),
            new SalesDraftStateAudit("sales.invoice.cancelled.v1", "Cancel", "Satış faturası iptal edildi"), cancellationToken);

    /// <summary>SAT-D540: no exception path, domestic delivery included; only the customer's country counts.</summary>
    private async Task RequireDomesticCustomerAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        var country = partyCountry is null
            ? SalesPartyCountryV1.Unreadable
            : await partyCountry.GetAsync(partyId, companyAccountId, cancellationToken);
        var code = country switch
        {
            SalesPartyCountryV1.Domestic => null,
            SalesPartyCountryV1.Foreign => SalesInvoiceProblemCodesV1.ExportCustomerBlocked,
            SalesPartyCountryV1.Missing => SalesInvoiceProblemCodesV1.CustomerCountryMissing,
            _ => SalesInvoiceProblemCodesV1.CustomerCountryUnreadable,
        };
        if (code is not null)
        {
            throw new SalesDraftServiceException(409, code, [new("partyId", code)]);
        }
    }

    private async Task<SalesInvoiceCommandResult> DecideAsync(Guid invoiceId, SalesDraftStateCommandRequest? request, string? expectedText,
        string commandName, string permission, string requestHash, SalesCommandMetadata metadata,
        Action<SalesInvoice, string, long, DateTimeOffset> decide, SalesDraftStateAudit audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        await RequirePriceReadAsync(scope, cancellationToken);
        if (!long.TryParse(expectedText, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        await RequireVisibleInvoiceAsync(scope, permission, invoiceId, cancellationToken);
        var envelope = new SalesDraftWriteEnvelope(scope.ActorId, permission, scope.RoleCodes, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
        var replay = await FindStateReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return Replayed(replay);
        }

        if (invoiceId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // The owner also measures this request's authority after its reads and after SaveChanges, before commit.
        await RequireStillAsync(scope, permission, cancellationToken);
        await RequirePriceReadAsync(scope, cancellationToken);
        if (commandName is SalesInvoiceCommands.SubmitV1 or SalesInvoiceCommands.ApproveV1
            && await StoreAsync(scope, () => invoices.FindInvoiceAsync(invoiceId, cancellationToken), cancellationToken, permission)
                is { } target)
        {
            // The customer of an invoice never changes, so reading it ahead of the guarded decision is safe.
            await RequireDomesticCustomerAsync(target.Header.PartyId, target.Header.CompanyAccountId, cancellationToken);
            await RequireStillAsync(scope, permission, cancellationToken);
        }

        SalesInvoiceStoreResult? result;
        try
        {
            result = await invoices.DecideInvoiceGuardedAsync(envelope, requestHash, commandName, invoiceId,
                (target, now) => decide(target, scope.ActorId, expectedVersion, now), audit, async token =>
                {
                    await RequireDecisionReleaseAsync(scope, permission, token);
                }, cancellationToken);
        }
        catch (SalesVersionConflictException exception)
        {
            // ADR-011 §7: the caller's expected version is stale: recorded under the key, replayed on retry.
            return await TerminalAsync(scope, permission, envelope, requestHash, commandName, invoiceId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            return await TerminalAsync(scope, permission, envelope, requestHash, commandName, invoiceId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict, [new("state", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.InvoiceSelfApproval)
        {
            // SAT-D88/D204: the approver is the preparer or the submitter; the same actor under the same key stays refused.
            return await TerminalAsync(scope, permission, envelope, requestHash, commandName, invoiceId,
                new SalesDraftTerminalRefusal(409, SalesInvoiceProblemCodesV1.SelfApproval, [new("actor", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ApprovalReasonTooLong)
        {
            throw new SalesDraftServiceException(422, exception.Code, [new("reason", exception.Code)]);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("request", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            // ADR-011 §8: a lost same-key race answers the winner; a lost version race is the caller's concurrent_change.
            var won = await FindStateReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : Replayed(won);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new SalesDraftServiceException(404, "not_found")
            : Result(result, result.Outcome == SalesDraftWriteOutcome.Replayed);
    }

    private async Task<SalesInvoiceReplay?> FindStateReplayAsync(Scope scope, string permission, SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, CancellationToken cancellationToken)
    {
        SalesInvoiceReplay? replay;
        try
        {
            replay = await invoices.FindInvoiceStateReplayAsync(envelope, requestHash, commandName, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            await RequireDecisionReleaseAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }

        await RequireDecisionReleaseAsync(scope, permission, cancellationToken);
        return replay;
    }

    /// <summary>ADR-011 §4/§7: the stored invoice as the replay, or the recorded refusal as the same refusal.</summary>
    private static SalesInvoiceCommandResult Replayed(SalesInvoiceReplay replay)
    {
        if (replay.Refusal is { } refusal)
        {
            throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true,
                originalCorrelationId: replay.OriginalCorrelationId);
        }

        return new SalesInvoiceCommandResult(View(replay.Invoice!, isReplay: true), true, replay.OriginalCorrelationId);
    }

    /// <summary>ADR-011 §7: the refusal is recorded under the key and then answered; a lost record race answers the winner.</summary>
    private async Task<SalesInvoiceCommandResult> TerminalAsync(Scope scope, string permission, SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid invoiceId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken)
    {
        await RequireStillAsync(scope, permission, cancellationToken);
        try
        {
            await invoices.RecordInvoiceRefusalAsync(envelope, requestHash, commandName, invoiceId, refusal, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindStateReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is not null)
            {
                return Replayed(won);
            }
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors);
    }

    // ---- validation and owners ------------------------------------------------------------------------------------------

    private static void Validate(CreateSalesInvoiceRequest request)
    {
        var errors = new List<SalesDraftFieldError>();
        if (request.CompanyAccountId == Guid.Empty)
        {
            errors.Add(new("companyAccountId", "required"));
        }

        var serviceCount = request.ServiceLines?.Count ?? 0;
        if (request.Shares is null || request.Shares.Count + serviceCount is 0 or > SalesInvoiceApiV1.MaximumShares)
        {
            errors.Add(new("shares", "count_out_of_range"));
        }
        else
        {
            var seen = new HashSet<Guid>();
            for (var index = 0; index < request.Shares.Count; index++)
            {
                if (request.Shares[index] is not { ShipmentId: var id } || id == Guid.Empty || !seen.Add(id))
                {
                    errors.Add(new(string.Create(CultureInfo.InvariantCulture, $"shares[{index}].shipmentId"), "invalid"));
                }
            }
        }

        ValidateServiceLines(request.ServiceLines, errors);
        if (errors.Count > 0)
        {
            throw new SalesDraftServiceException(400, "validation_failed", errors);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, SalesInvoiceableShipmentV1>> ReadSharesAsync(Scope scope,
        CreateSalesInvoiceRequest request, CancellationToken cancellationToken)
    {
        var owner = shipments ?? throw DispatchUnavailable();
        SalesInvoiceableShipmentAnswerV1? answer;
        try
        {
            answer = await owner.ReadInvoiceableShipmentsAsync(
                new SalesInvoiceableShipmentQueryV1(request.CompanyAccountId, SalesInvoiceApiV1.MaximumShares), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, WritePermission, cancellationToken);
            throw DispatchUnavailable();
        }

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        if (answer?.Outcome == SalesDispatchReadOutcomeV1.Denied)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (answer is null || answer.Outcome != SalesDispatchReadOutcomeV1.Found || answer.CompanyId != scope.CompanyId
            || answer.Shares is null || answer.Shares.Count > SalesInvoiceApiV1.MaximumShares)
        {
            throw DispatchUnavailable();
        }

        var byShipment = new Dictionary<Guid, SalesInvoiceableShipmentV1>();
        foreach (var share in answer.Shares)
        {
            // A share of another customer than asked, a duplicate shipment or an empty identity breaks the owner's contract.
            if (share is null || share.CompanyAccountId != request.CompanyAccountId || share.ShipmentId == Guid.Empty
                || share.SalesOrderId == Guid.Empty || share.SalesOrderLineId == Guid.Empty || share.Quantity <= 0m
                || string.IsNullOrWhiteSpace(share.SystemNumber) || share.SystemNumber.Length > SalesInvoice.MaximumDispatchNumberLength
                || !byShipment.TryAdd(share.ShipmentId, share))
            {
                throw DispatchUnavailable();
            }
        }

        return byShipment;
    }

    private async Task<IReadOnlyDictionary<Guid, SalesOrderDraft>> ReadOrdersAsync(Scope scope, IEnumerable<Guid> orderIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, SalesOrderDraft>();
        foreach (var orderId in orderIds.Distinct())
        {
            var order = await StoreAsync(scope, () => orders.FindDraftAsync(orderId, cancellationToken), cancellationToken);
            // The dispatch owner named an order this company's store does not hold: a malformed owner answer, never a guess.
            result[orderId] = order is not null && order.CompanyId == scope.CompanyId
                ? order
                : throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        return result;
    }

    /// <summary>One share against its order: lifecycle, invoicing gate, price basis line, tax waits, price and due plan.</summary>
    private static PreparedShare? Prepare(string field, SalesInvoiceableShipmentV1 share, SalesOrderDraft order,
        List<SalesDraftFieldError> reasons)
    {
        // SAT-D228 (EK43): a shipped but uninvoiced dispatch note of a CANCELLED order is invoiceable — the lifecycle is not a
        // gate here; only the invoicing gate below decides. The order itself stays cancelled.
        if (GateReason(order) is { } gateReason)
        {
            reasons.Add(new(field, gateReason));
            return null;
        }

        var basis = Basis(order);
        if (basis.PartyId != share.CustomerPartyId || basis.CompanyAccountId != share.CompanyAccountId)
        {
            reasons.Add(new(field, SalesInvoiceReasonCodesV1.CustomerMismatch));
            return null;
        }

        if (!basis.Lines.TryGetValue(share.SalesOrderLineId, out var line))
        {
            reasons.Add(new(field, SalesInvoiceReasonCodesV1.OrderLineNotInBasis));
            return null;
        }

        if (line.OrderUnitId != share.UnitId)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        var shipmentDate = Day(share.ShippedAtUtc);
        var before = reasons.Count;
        var dueDates = AddLineWaits(field, basis, line, order, shipmentDate, reasons);
        return reasons.Count == before ? new PreparedShare(field, share, shipmentDate, basis, line, dueDates) : null;
    }

    /// <summary>
    /// The waits of one priced line on its day (the shipment day of a share, B2c-3 the preparation day of a service line): price,
    /// tax blockers, an exemption document dated after the day (SAT-D186) and the due plan computed from that day (SAT-D54).
    /// </summary>
    private static IReadOnlyList<SalesDueDate> AddLineWaits(string field, InvoiceBasis basis, BasisLine line, SalesOrderDraft order,
        DateOnly shipmentDate, List<SalesDraftFieldError> reasons)
    {
        // SAT-D541 (a): a piece line priced per kilogram is priced (it is invoiced on the share's scale kg); any other unit pair waits.
        if (line.Commercial.UnitPrice is null || line.Commercial.PriceUnitId != line.OrderUnitId
            && line.Commercial.PriceUnitId != GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Kilogram)
        {
            reasons.Add(new(field, SalesInvoiceReasonCodesV1.LineUnpriced));
        }

        if (line.Tax is not { } tax)
        {
            reasons.Add(new(field, SalesInvoiceReasonCodesV1.TaxUnavailable));
        }
        else
        {
            reasons.AddRange(tax.InvoiceBlockers(basis.BuyerTax).Select(blocker => new SalesDraftFieldError(field, blocker)));
            // A withholding line is NOT held back here: the calculator computes it (SAT-D75/D224). The VUK 232 threshold (a
            // configurable value marked "mali musavir teyidi bekliyor") is evaluated at finalisation (PR4), never hard-coded here.
            if (tax.BuyerDocumentRequired && basis.BuyerTax?.DocumentDate is { } documentDate && documentDate > shipmentDate)
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.ExemptionDocumentAfterShipment));
            }
        }

        IReadOnlyList<SalesDueDate> dueDates = [];
        if (basis.DueTerms is null)
        {
            reasons.Add(new(field, SalesInvoiceReasonCodesV1.DueTermsMissing));
        }
        else
        {
            var due = SalesDueDateCalculator.Compute(basis.DueTerms, order.Header.BusinessDate, shipmentDate);
            if (!due.IsResolved)
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.DueDatePending));
            }

            dueDates = due.DueDates;
        }

        return dueDates;
    }

    /// <summary>The order's invoicing gate (SAT-D103/D114/D115/D121) as a reason; null when it is <c>Open</c>.</summary>
    private static string? GateReason(SalesOrderDraft order)
    {
        var (gate, _) = SalesDraftService.InvoicingGate(order);
        return gate == SalesDraftInvoicingGatesV1.Open
            ? null
            : gate switch
            {
                SalesDraftInvoicingGatesV1.AwaitingReapproval => SalesInvoiceReasonCodesV1.OrderAwaitingReapproval,
                SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance => SalesInvoiceReasonCodesV1.OrderAwaitingCustomerAcceptance,
                _ => SalesInvoiceReasonCodesV1.OrderNotApproved,
            };
    }

    /// <summary>
    /// SAT-D322 (1) / SAT-D434 / SAT-D435: a kg line is invoiced at the scale kilograms the weighing difference carried to its share
    /// (unchanged); a piece line at its shipped whole pieces × the piece price, the scale kg and the theoretical kg (pieces × the
    /// kg/unit pinned at approval, SAT-D437, 3 decimals away from zero per URN-D9) travelling as information only.
    /// </summary>
    private static SalesInvoiceShareInput ShareInput(PreparedShare item, decimal scaleKilograms, SalesOrderDraft order)
    {
        var share = item.Share;
        if (item.Line.IsKilogram)
            return new SalesInvoiceShareInput(Guid.NewGuid(), share.ShipmentId, share.DispatchNoteId, share.SystemNumber, share.NoteLineNo,
                item.ShipmentDate, share.SalesOrderId, share.SalesOrderLineId, item.Basis.Revision, share.ProductId, share.UnitId,
                scaleKilograms, scaleKilograms.ToString(CultureInfo.InvariantCulture), item.Line.Commercial, item.Line.Tax!);

        // SAT-D473: an order line approved without a kg/unit (the card gave none) is still invoiced as pieces × piece price with its
        // scale kg; its theoretical kg stays empty (never zero), so its theoretical kg price reads unavailable.
        var perUnit = order.KilogramsPerUnitOf(share.SalesOrderLineId)?.KilogramsPerUnit;
        var pieces = share.Quantity / 1.000000000000000000000000000m;
        decimal? theoretical = perUnit is { } figure
            ? decimal.Round(pieces * figure, SalesInvoice.KilogramInformationScale, MidpointRounding.AwayFromZero)
            : null;
        return new SalesInvoiceShareInput(Guid.NewGuid(), share.ShipmentId, share.DispatchNoteId, share.SystemNumber, share.NoteLineNo,
            item.ShipmentDate, share.SalesOrderId, share.SalesOrderLineId, item.Basis.Revision, share.ProductId, share.UnitId,
            pieces, pieces.ToString(CultureInfo.InvariantCulture), item.Line.Commercial, item.Line.Tax!, theoretical, scaleKilograms);
    }

    /// <summary>
    /// SAT-D101: one customer, one currency and money profile, one due plan (the same terms giving the same dates) for every share
    /// and service line. B2c-3 (SINAN-CEVAP #1189 7592231410 item 3): a service line's day is the preparation day; on a foreign
    /// currency invoice every shipment share beside a service line must have shipped on that day (USD:
    /// <c>usd_shipment_day_mismatch</c>, another currency: <c>rate_mismatch</c>); a TL invoice has no day condition.
    /// </summary>
    private static void RequireOneInvoiceKey(IReadOnlyList<InvoiceKeyItem> items, DateOnly preparationDay,
        List<SalesDraftFieldError> reasons)
    {
        var first = items[0];
        var foreignWithService = first.Basis.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira && items.Any(item => item.IsService);
        foreach (var item in items)
        {
            if (foreignWithService && !item.IsService && item.Day != preparationDay && item.Basis.CurrencyId == first.Basis.CurrencyId)
            {
                reasons.Add(new(item.Field, first.Basis.CurrencyId == SettingsCurrencyIdentitiesV1.UnitedStatesDollar
                    ? SalesInvoiceReasonCodesV1.UsdShipmentDayMismatch
                    : SalesInvoiceReasonCodesV1.RateMismatch));
            }
        }

        foreach (var item in items.Skip(1))
        {
            if (item.IsService && item.PartyId != first.PartyId)
            {
                reasons.Add(new(item.Field, SalesInvoiceReasonCodesV1.CustomerMismatch));
            }

            // 2026-11-17 user answer, #1189 6943483644 (GOV-D16) (agent relay): USD shipments on different
            // business days are invoiced separately even if both days resolve to an equal bulletin/rate.
            if (first.Basis.CurrencyId == SettingsCurrencyIdentitiesV1.UnitedStatesDollar
                && item.Basis.CurrencyId == first.Basis.CurrencyId && item.Day != first.Day
                && !reasons.Any(reason => reason.Field == item.Field && reason.Code == SalesInvoiceReasonCodesV1.UsdShipmentDayMismatch))
            {
                reasons.Add(new(item.Field, SalesInvoiceReasonCodesV1.UsdShipmentDayMismatch));
            }

            if (item.Basis.CurrencyId != first.Basis.CurrencyId)
            {
                reasons.Add(new(item.Field, SalesInvoiceReasonCodesV1.CurrencyMismatch));
            }
            else if (item.Basis.MoneyProfileId != first.Basis.MoneyProfileId || item.Basis.MoneyScale != first.Basis.MoneyScale
                || !string.Equals(item.Basis.MoneyProfileVersion, first.Basis.MoneyProfileVersion, StringComparison.Ordinal))
            {
                reasons.Add(new(item.Field, SalesInvoiceReasonCodesV1.MoneyProfileMismatch));
            }

            if (!SalesDueTerms.SameTerms(item.Basis.DueTerms, first.Basis.DueTerms)
                || !item.DueDates.Select(date => date.DueDate).SequenceEqual(first.DueDates.Select(date => date.DueDate)))
            {
                reasons.Add(new(item.Field, SalesInvoiceReasonCodesV1.DueDateMismatch));
            }
        }
    }

    /// <summary>
    /// SAT-D90 / SAT-D170: the rate of every shipment day, resolved by the Settings resolver; all must be resolved and name the
    /// same bulletin day and value (SAT-D101) — that one number is written on the invoice (SAT-D172). The functional scale is the
    /// Settings TRY money profile's (SAT-D223's "2 ondalık").
    /// </summary>
    private async Task<SalesInvoiceRateSnapshot> ReadRateAsync(Scope scope, Guid currencyId, IReadOnlyList<InvoiceKeyItem> prepared,
        DateOnly businessDate, CancellationToken cancellationToken)
    {
        var resolver = exchangeRates ?? throw NotReady([new("shares", SalesInvoiceReasonCodesV1.RateUnresolved)]);
        var resolved = new List<(DateOnly Day, DateOnly Bulletin, decimal Rate, string Field)>();
        var reasons = new List<SalesDraftFieldError>();
        foreach (var group in prepared.GroupBy(item => item.Day))
        {
            ExchangeRateResolutionV1? answer;
            try
            {
                answer = await resolver.ResolveAsync(group.Key, currencyId, SettingsCurrencyIdentitiesV1.TurkishLira, cancellationToken);
            }
            catch (SettingsPrerequisiteException exception) when (exception.Code == ExchangeRateProblemCodesV1.AccessDenied)
            {
                await RequireStillAsync(scope, WritePermission, cancellationToken);
                throw new SalesDraftServiceException(403, "forbidden");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await RequireStillAsync(scope, WritePermission, cancellationToken);
                answer = null;
            }

            await RequireStillAsync(scope, WritePermission, cancellationToken);
            // A resolved answer for another target than the functional currency breaks the owner's contract: fail-closed provider
            // error (503), never a rate quietly taken for TL.
            if (answer is { State: ExchangeRateResolutionStatesV1.Resolved } && answer.TargetCurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
            {
                throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
            }

            if (answer is { State: ExchangeRateResolutionStatesV1.Resolved, BulletinDate: { } bulletin, SellingRate: { } text }
                && answer.SourceCurrencyId == currencyId && answer.RateDay == group.Key
                && SalesLinePriceCalculator.TryParseExact(text, out var value) && value > 0m)
            {
                resolved.Add((group.Key, bulletin, value, group.First().Field));
            }
            else
            {
                reasons.AddRange(group.Select(item => new SalesDraftFieldError(item.Field, SalesInvoiceReasonCodesV1.RateUnresolved)));
            }
        }

        if (reasons.Count == 0)
        {
            var first = resolved[0];
            reasons.AddRange(resolved.Skip(1).Where(item => item.Bulletin != first.Bulletin || item.Rate != first.Rate)
                .Select(item => new SalesDraftFieldError(item.Field, SalesInvoiceReasonCodesV1.RateMismatch)));
        }

        if (reasons.Count > 0)
        {
            throw NotReady(reasons);
        }

        MoneyProfileV1 functional;
        try
        {
            functional = await settings.GetMoneyProfileAsync(SettingsCurrencyIdentitiesV1.TurkishLira, SalesMoneyOperations.OrderDraftV1,
                businessDate, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            await RequireStillAsync(scope, WritePermission, cancellationToken);
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        if (functional is null || functional.CompanyId != scope.CompanyId || functional.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
            || functional.Scale is < 0 or > Money.MaximumScale || !functional.IsActive)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        return new SalesInvoiceRateSnapshot(resolved[0].Rate, resolved[0].Day, resolved[0].Bulletin,
            SettingsCurrencyIdentitiesV1.TurkishLira, functional.Scale);
    }

    /// <summary>
    /// The price basis the gate opened (SAT-D103/D114/D115): the customer-accepted archive when the customer rejected the last
    /// approved revision; else the current revision when it is approved; else (a newer revision rejected internally) the last
    /// approved archive. Only called when the gate is <c>Open</c>, so exactly one applies.
    /// </summary>
    private static InvoiceBasis Basis(SalesOrderDraft order)
    {
        var archived = order.CustomerAcceptedFallback
            ?? (order.ApprovalState == InternalApprovalState.Approved ? null : order.ArchivedRevisions[^1]);
        if (archived is null)
        {
            return new InvoiceBasis(order.Revision, order.Header.PartyId, order.Header.CompanyAccountId, order.Header.CurrencyId,
                order.Money.ProfileId, order.Money.ProfileVersion, order.Money.Scale, order.Header.DueTerms, order.Header.BuyerTax,
                order.Lines.ToDictionary(line => line.Id, line => new BasisLine(line.OrderUnit.UnitId, line.Commercial, line.Tax,
                    line.OrderUnit.IsKilogram, line.Product.ProductId, line.Quantity.Value)));
        }

        var header = archived.Header
            ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        return new InvoiceBasis(archived.Revision, header.PartyId, header.CompanyAccountId, header.CurrencyId, archived.MoneyProfileId,
            archived.MoneyProfileVersion, archived.MoneyScale, header.DueTerms, header.BuyerTax,
            archived.Lines.ToDictionary(line => line.LineId, line => new BasisLine(line.OrderUnitId, line.Commercial, line.Tax,
                IsKilogramUnit(order, line.LineId, line.OrderUnitId), line.ProductId, ArchivedQuantity(line.QuantityText))));
    }

    // ---- mapping ------------------------------------------------------------------------------------------------------------

    private static SalesInvoiceDetailView View(SalesInvoice invoice, bool isReplay)
    {
        var header = invoice.Header;
        var scale = header.AmountScale;
        var functionalScale = header.Rate?.FunctionalScale ?? 0;
        var groups = invoice.Lines.GroupBy(line => line.VatPercent).Select(group =>
        {
            var lines = group.ToList();
            var amounts = SalesInvoiceCalculator.Sum([.. lines.Select(line => line.Amounts)], header.CurrencyId, scale);
            var functional = header.Rate is { } rate
                ? SalesInvoiceCalculator.Sum([.. lines.Select(line => line.Functional!.Amounts)], rate.FunctionalCurrencyId,
                    rate.FunctionalScale)
                : null;
            return new SalesInvoiceVatGroupView(Decimal(group.Key), lines.Count, Amounts(amounts, scale),
                functional is null ? null : Amounts(functional, functionalScale));
        }).ToList();
        return new SalesInvoiceDetailView(invoice.Id, invoice.DocumentNo, invoice.State.ToString(),
            invoice.Version.ToString(CultureInfo.InvariantCulture), header.BusinessDate, header.PartyId, header.CompanyAccountId,
            header.CurrencyId, scale,
            header.Rate is { } r ? new SalesInvoiceRateView(Decimal(r.Rate), r.RateDay, r.BulletinDate, r.FunctionalCurrencyId, r.FunctionalScale) : null,
            Amounts(invoice.Totals, scale),
            invoice.FunctionalTotals is { } totals ? Amounts(totals, functionalScale) : null,
            groups,
            [.. invoice.Instalments.Select(item => new SalesInvoiceInstalmentView(item.SequenceNo, item.DueDate, item.SharePercent,
                Text(item.Amount.Amount, scale)))],
            [.. invoice.Lines.Select(line => new SalesInvoiceLineView(line.Id, line.LineNo, line.Share.ShipmentId,
                line.Share.DispatchNoteId, line.Share.DispatchNoteNumber, line.Share.NoteLineNo, line.Share.ShipmentDate,
                line.Share.SalesOrderId, line.Share.SalesOrderLineId, SalesDraftApiV1.RevisionText(line.Share.PriceBasisRevision),
                line.Share.ProductId, line.Share.UnitId, line.Share.QuantityText, Decimal(line.NetUnitPrice), Decimal(line.VatPercent),
                line.WithholdingShare is { } share ? Decimal(share) : null, Amounts(line.Amounts, scale),
                line.Functional is { } f
                    ? new SalesInvoiceLineFunctionalView(Amounts(f.Amounts, functionalScale), [.. f.Adjusted.Select(type => type.ToString())],
                        f.NeedsReview)
                    : null,
                line.Share.TheoreticalKilograms is { } theoretical ? KilogramText(theoretical) : null,
                line.Share.ActualKilograms is { } actual ? KilogramText(actual) : null))],
            invoice.CreatedBy, invoice.CreatedAtUtc, DecisionView(invoice.Decision), PaymentAllocationWarning: null, IsReplay: isReplay,
            Match: MatchView(invoice.Match), Finalization: FinalizationView(invoice), KilogramPrices: KilogramPrices(invoice));
    }

    /// <summary>
    /// SAT-D436 / SAT-D439 (AK-5): an invoice with a piece line shows each line's theoretical and actual kg price and the document's
    /// (the shared calculator; document figures only while every line has that kg). Closed until the formula golden is in main.
    /// </summary>
    internal static SalesInvoiceKilogramPricesV1? KilogramPrices(SalesInvoice invoice) =>
        KilogramPrices(invoice, SalesDraftService.KilogramPriceGoldenAccepted);

    /// <summary>The same block with the AK-5 switch named, so the closed and the open path are both measured by tests.</summary>
    internal static SalesInvoiceKilogramPricesV1? KilogramPrices(SalesInvoice invoice, bool kilogramPriceOpen)
    {
        if (!invoice.Lines.Any(line => line.Share.CarriesKilogramInformation)) return null;
        if (!kilogramPriceOpen)
            return new SalesInvoiceKilogramPricesV1(SalesKilogramPriceStatesV1.FormulaGoldenPending);
        var lines = invoice.Lines.OrderBy(line => line.LineNo).Select(line =>
        {
            // A kg line's invoiced quantity is its scale kg, so its theoretical and actual kg are that quantity (TK4); a B2c-3 service
            // line weighs its quantity only in a kg unit.
            var theoretical = line.Share.KilogramsFor(actual: false);
            var actual = line.Share.KilogramsFor(actual: true);
            // A maturity surcharge is inside the invoice net and no pre-surcharge net is kept: such a line fails closed on its
            // kg figures and so does the document (K18 / N2), the same rule as the order read (SAT-D465 slice pending).
            var surcharged = HasMaturitySurcharge(line.Share.Commercial);
            return (line, amount: surcharged ? null : (decimal?)line.Amounts.Net.Amount, theoretical, actual);
        }).ToList();
        return new SalesInvoiceKilogramPricesV1(SalesKilogramPriceStatesV1.Computed,
            [.. lines.Select(item => new SalesInvoiceLineKilogramPricesV1(item.line.Id,
                SalesDraftService.View(SalesKilogramPriceCalculator.Line(item.amount, item.theoretical, SalesKilogramPriceState.TheoreticalKgUnavailable)),
                SalesDraftService.View(SalesKilogramPriceCalculator.Line(item.amount, item.actual, SalesKilogramPriceState.WeighedKgUnavailable))))],
            SalesDraftService.View(SalesKilogramPriceCalculator.Document([.. lines.Select(item => new SalesKilogramPriceLine(item.amount, item.theoretical))])),
            SalesDraftService.View(SalesKilogramPriceCalculator.Document([.. lines.Select(item => new SalesKilogramPriceLine(item.amount, item.actual))])));
    }

    private static bool HasMaturitySurcharge(CommercialDraftFields commercial) =>
        IsNonZero(commercial.SurchargePercent) || IsNonZero(commercial.SurchargeAmount);

    private static bool IsNonZero(string? text) =>
        text is not null && (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value != 0m);

    private static SalesInvoiceDecisionView? DecisionView(SalesInvoiceDecisionFacts facts) => facts == SalesInvoiceDecisionFacts.None
        ? null
        : new SalesInvoiceDecisionView(facts.SubmittedBy, facts.SubmittedAtUtc, facts.DecidedBy, facts.DecidedAtUtc, facts.DecisionReason,
            facts.CancelledBy, facts.CancelledAtUtc, facts.CancellationReason);

    private static SalesInvoiceCommandResult Result(SalesInvoiceStoreResult stored, bool isReplay) =>
        new(View(stored.Invoice, isReplay), isReplay, stored.OriginalCorrelationId);

    /// <summary>SAT-D238: a withheld row carries no amount at all (both null beside <c>Withheld</c>), never a zero.</summary>
    private static SalesInvoiceSummaryView Summary(SalesInvoice invoice, SalesPriceDisclosure disclosure)
    {
        var visible = disclosure == SalesPriceDisclosure.Visible;
        return new(invoice.Id, invoice.DocumentNo, invoice.State.ToString(),
            invoice.Version.ToString(CultureInfo.InvariantCulture), invoice.Header.BusinessDate, invoice.Header.PartyId,
            invoice.Header.CompanyAccountId, invoice.Header.CurrencyId,
            visible ? SalesPriceDisclosure.Visible : SalesPriceDisclosure.Withheld,
            visible ? Text(invoice.Totals.Payable.Amount, invoice.Header.AmountScale) : null,
            visible && invoice.FunctionalTotals is { } functional ? Text(functional.Payable.Amount, invoice.Header.Rate!.FunctionalScale) : null,
            invoice.Lines.Count, invoice.CreatedAtUtc);
    }

    private static SalesInvoiceAmountsView Amounts(SalesInvoiceAmountSet set, int scale) => new(Text(set.Net.Amount, scale),
        Text(set.Vat.Amount, scale), Text(set.Withholding.Amount, scale), Text(set.Gross.Amount, scale), Text(set.Payable.Amount, scale));

    private static string Text(decimal amount, int scale) =>
        amount.ToString("F" + scale.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Decimal(decimal value) => SalesLinePriceCalculator.Format(value);

    /// <summary>AK-4: kilogram information as normalised invariant text (trailing zeros dropped: 493.800 → 493.8).</summary>
    private static string KilogramText(decimal value) => (value / 1.000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    /// <summary>SAT-D10: the Europe/Istanbul day; without the zone nothing is guessed (503, never UTC).</summary>
    private static DateOnly Day(DateTimeOffset instant)
    {
        try
        {
            return SalesBusinessDay.DateOf(instant);
        }
        catch (SalesBusinessDayUnavailableException)
        {
            throw new SalesDraftServiceException(503, "service_unavailable");
        }
    }

    // ---- fences -------------------------------------------------------------------------------------------------------------

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            throw new SalesDraftServiceException(401, "unauthenticated");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var measured = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!measured.IsGranted || !measured.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return new Scope(companyId, actorId, [.. measured.RoleCodes.Order(StringComparer.Ordinal)]);
    }

    private async Task RequireStillAsync(Scope scope, string permission, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }

    // Invoice decisions require BOTH the operation grant and PriceRead. They are not a
    // redacted read path: measure the pair together after every owned decision/replay await.
    private async Task RequireDecisionReleaseAsync(Scope scope, string permission, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var batch = await authority.RevalidatePermissionScopesAsync([permission, PriceReadPermission], scope.CompanyId, token);
        token.ThrowIfCancellationRequested();
        if (!Matches(scope.CompanyId, scope.ActorId)) throw new SalesDraftServiceException(403, "forbidden");
        if (batch is { IsDenied: true } && batch.CompanyId == scope.CompanyId) throw new SalesDraftServiceException(403, "forbidden");
        if (batch is null || batch.IsDenied || batch.Snapshot is null || batch.CompanyId != scope.CompanyId || batch.ActorId != scope.ActorId
            || batch.Snapshot.PermissionScopes.Count != 2
            || !batch.Snapshot.PermissionScopes.TryGetValue(permission, out var operation)
            || !batch.Snapshot.PermissionScopes.TryGetValue(PriceReadPermission, out var price))
            throw new SalesDraftServiceException(503, "service_unavailable");
        if (!operation.IsGranted || !operation.IsCompanyWide || !price.IsGranted || !price.IsCompanyWide)
            throw new SalesDraftServiceException(403, "forbidden");
    }

    /// <summary>
    /// SAT-D238: the price read ASKED, never required — the operation's own name was required before this. Unregistered → 503 (a
    /// setup gap, never a grant); granted company-wide for this actor in this company → <c>Visible</c>; anything else →
    /// <c>Withheld</c>. Asked last, after every other fence, so the disclosure is the authority's freshest word.
    /// </summary>
    private async Task<SalesPriceDisclosure> DisclosePriceAsync(Scope scope, CancellationToken cancellationToken)
    {
        if (!ErpPermissions.IsKnown(PriceReadPermission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var read = await authority.RevalidatePermissionScopeAsync(PriceReadPermission, scope.CompanyId, cancellationToken);
        return read.IsGranted && read.IsCompanyWide && Matches(scope.CompanyId, scope.ActorId)
            ? SalesPriceDisclosure.Visible
            : SalesPriceDisclosure.Withheld;
    }

    /// <summary>The invoice is prices: the price read is REQUIRED (403 otherwise), measured for the same company and actor.</summary>
    private Task RequirePriceReadAsync(Scope scope, CancellationToken cancellationToken) =>
        RequireStillAsync(scope, PriceReadPermission, cancellationToken);

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId == companyId
        && currentUser.CanAccessCompany(companyId);

    /// <summary>A Sales store read under the fence: a store refusal is mapped; the fence is measured again after the await.</summary>
    private async Task<T> StoreAsync<T>(Scope scope, Func<Task<T>> read, CancellationToken cancellationToken,
        string permission = WritePermission)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (SalesDraftStoreException exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private static SalesDraftServiceException Store(SalesDraftStoreException exception) => exception.Code switch
    {
        SalesDraftStoreCodes.SameKeyPayloadMismatch => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch, innerException: exception),
        SalesDraftStoreCodes.ConcurrentChange => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.ConcurrentChange, innerException: exception),
        SalesDraftStoreCodes.InvalidCursor => new SalesDraftServiceException(400, SalesDraftProblemCodesV1.InvalidCursor, innerException: exception),
        SalesDraftStoreCodes.CompanyContextMismatch => new SalesDraftServiceException(403, "forbidden", innerException: exception),
        _ => new SalesDraftServiceException(503, "service_unavailable", innerException: exception),
    };

    private static SalesDraftServiceException NotReady(IReadOnlyList<SalesDraftFieldError> reasons) =>
        new(409, SalesInvoiceProblemCodesV1.InvoiceNotReady, reasons);

    private static SalesDraftServiceException DispatchUnavailable() =>
        new(503, SalesDispatchProblemCodesV1.DispatchProviderUnavailable);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);

    /// <summary>B2c-3: <see cref="Quantity"/> is the line's quantity in the basis revision (a service line's open-order cap).</summary>
    private sealed record BasisLine(Guid OrderUnitId, CommercialDraftFields Commercial, SalesLineTaxSnapshot? Tax, bool IsKilogram,
        Guid ProductId, decimal Quantity);

    /// <summary>An archived line's exact quantity text; an unreadable one is an invalid basis (fail-closed, nothing is invoiced).</summary>
    private static decimal ArchivedQuantity(string text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value > 0m
            ? value
            : throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);

    /// <summary>One share or service line as the SAT-D101 invoice key sees it: its day (shipment or preparation), customer and basis.</summary>
    private sealed record InvoiceKeyItem(string Field, DateOnly Day, Guid PartyId, InvoiceBasis Basis, IReadOnlyList<SalesDueDate> DueDates,
        bool IsService);

    /// <summary>
    /// AK-4: whether an archived basis line's unit is the kilogram — the order line's own Settings answer for that unit, else
    /// (the line's unit changed in a later revision) the Settings answer another line of the order holds for the SAME unit
    /// identity (the kind is the unit's, SalesOrderDraft refuses a profile whose kind and dimension disagree). K3 review: a unit
    /// no line of the order still answers is not guessed to be a piece unit (the invoice would bill pieces × price instead of the
    /// scale kg); the basis is unreadable and nothing is invoiced (fail-closed).
    /// </summary>
    internal static bool IsKilogramUnit(SalesOrderDraft order, Guid lineId, Guid unitId)
    {
        var known = order.Lines.Concat(order.RemovedLines).ToArray();
        if (known.FirstOrDefault(line => line.Id == lineId && line.OrderUnit.UnitId == unitId) is { } same)
            return same.OrderUnit.IsKilogram;
        var answers = known.Where(line => line.OrderUnit.UnitId == unitId).Select(line => line.OrderUnit.IsKilogram).Distinct().ToArray();
        return answers.Length == 1
            ? answers[0]
            : throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
    }

    private sealed record InvoiceBasis(int Revision, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId, Guid MoneyProfileId,
        string MoneyProfileVersion, int MoneyScale, SalesDueTerms? DueTerms, SalesBuyerTax? BuyerTax,
        IReadOnlyDictionary<Guid, BasisLine> Lines);

    private sealed record PreparedShare(string Field, SalesInvoiceableShipmentV1 Share, DateOnly ShipmentDate, InvoiceBasis Basis,
        BasisLine Line, IReadOnlyList<SalesDueDate> DueDates);
}
