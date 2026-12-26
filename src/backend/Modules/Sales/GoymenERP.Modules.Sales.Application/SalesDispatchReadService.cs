using System.Globalization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// API-30 (S-07 "Sevkiyat / İrsaliyeler") and API-31 (S-08 "Faturaya Hazır") — Satış hazırlık planı v1 §3.3, MOD-06; SAT-D7
/// (manual first version: ERP prepares, the official document is issued elsewhere), DEC-SAL-006 read by SAT-D101 / SAT-D102
/// (grouping key) and SAT-D90 (rate of the shipment day), AT-025 (sales
/// and purchase documents never mix), AT-055 (a shipment is on one note). Read-only in every module.
/// <list type="bullet">
/// <item><b>Fences</b>: the route's own name (API-30 <c>sales.drafts.read</c>, API-31 <c>sales.invoices.read</c>) is measured
/// fresh — granted, company-wide, this company and actor — before anything is read, after every awaited owner read and before the
/// answer is built. The owner ports carry no authority.</item>
/// <item><b>Owners</b>: the Logistics dispatch owner (<see cref="ISalesDispatchNoteReadPortV1"/>,
/// <see cref="ISalesInvoiceableShipmentReadPortV1"/>) answers the notes and shares from its own tables; Sales composes each share's
/// order reference from its OWN store (<see cref="ISalesOrderDispatchReferenceReader"/>); the Cari owner presents the customer
/// (<see cref="ISalesPartyDisplaySourceV1"/>). No module reads another's tables.</item>
/// <item><b>Fail-closed</b>: an owner that is not composed, refuses, throws or answers for another company is 503 (never an empty
/// list); a share whose order, line, customer or unit does not match the Sales order is a malformed owner answer (503); a foreign
/// or broken cursor is 400.</item>
/// <item><b>No money</b>: no price, amount, tax or total is read or computed here. The order totals calculator (API-03) is not on
/// main; when it is, amounts are added from it under <c>sales.orders.price.read</c> — never computed by the screen.</item>
/// </list>
/// </summary>
public sealed partial class SalesDispatchReadService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    SalesDispatchReadBindings bindings,
    ISalesOrderDispatchReferenceReader orders,
    ISalesPartyDisplaySourceV1? partyDisplays = null,
    ISalesDispatchNoteReadPortV1? dispatchNotes = null,
    ISalesInvoiceableShipmentReadPortV1? invoiceableShipments = null,
    ISettingsExchangeRateResolverV1? exchangeRates = null,
    ISalesDispatchWeighingDifferenceReadPortV1? weighingDifferences = null,
    // AG-062: the Sales store's own order and invoice reads. Absent: no due date or invoice type is resolved (fail-closed).
    ISalesOrderDraftStore? draftStore = null,
    ISalesInvoiceStore? invoiceStore = null,
    ISalesDocumentVisibilityStoreV1? documentVisibility = null)
    : ISalesDispatchReadService, ISalesDispatchWeighingDifferenceReadService
{
    private const int MaximumCursorLength = 8192;

    /// <summary>The Cari owner's batch bound (its own maximum).</summary>
    private const int MaximumPartyBatch = 100;

    public async Task<SalesDispatchListResponse> GetDispatchesAsync(SalesDispatchListQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var permission = bindings.DispatchReadPermission;
        var scope = await RequireScopeAsync(permission, cancellationToken);
        if (query.PageSize is < 1 or > SalesDispatchApiV1.MaximumPageSize || query.Cursor is { Length: 0 or > MaximumCursorLength })
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        SalesDispatchNoteStateV1? state = null;
        if (query.State is not null)
        {
            if (!Enum.TryParse<SalesDispatchNoteStateView>(query.State, ignoreCase: false, out var parsed)
                || !Enum.IsDefined(parsed) || parsed.ToString() != query.State)
            {
                throw new SalesDraftServiceException(400, "validation_failed");
            }

            state = (SalesDispatchNoteStateV1)(int)parsed;
        }

        // AG-006: the owner pages its own notes and knows no Sales owner, so the page is narrowed here. A page may hold fewer notes than
        // asked; pages without a visible note are skipped up to a bound, and the owner's cursor always reaches the rest.
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var answer = await ReadNotePageAsync(scope, permission, new SalesDispatchNotePageQueryV1(query.PageSize, query.Cursor, state),
            cancellationToken);
        var notes = await VisibleNotesAsync(scope, permission, answer.Notes, visibility, cancellationToken);
        for (var skipped = 1; notes.Count == 0 && answer.NextCursor is not null && skipped < MaximumSkippedPages; skipped++)
        {
            answer = await ReadNotePageAsync(scope, permission, new SalesDispatchNotePageQueryV1(query.PageSize, answer.NextCursor, state),
                cancellationToken);
            notes = await VisibleNotesAsync(scope, permission, answer.Notes, visibility, cancellationToken);
        }

        await RequireSameVisibilityAsync(scope, visibility, cancellationToken);
        if (notes.Count == 0)
        {
            return new SalesDispatchListResponse([], answer.NextCursor);
        }

        var references = await ReadOrderReferencesAsync(scope, permission,
            notes.SelectMany(note => note.Lines).Select(line => line.SalesOrderId), cancellationToken);
        var customers = await ReadCustomersAsync(scope, permission, notes.Select(note => note.CustomerPartyId), cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);

        var items = new List<SalesDispatchSummaryView>(notes.Count);
        foreach (var note in notes)
        {
            var noteState = (SalesDispatchNoteStateView)(int)note.State;
            if (!Enum.IsDefined(noteState) || note.DispatchNoteId == Guid.Empty || note.InstructionId == Guid.Empty
                || noteState == SalesDispatchNoteStateView.Approved && (string.IsNullOrWhiteSpace(note.SystemNumber) || note.ApprovedAtUtc is null)
                || noteState == SalesDispatchNoteStateView.Cancelled && note.CancelledAtUtc is null)
            {
                throw ReferenceInvalid();
            }

            var lines = note.Lines.Select(line =>
            {
                var (order, orderLine, quantity) = MatchShare(references, note.CustomerPartyId, note.CompanyAccountId, line.SalesOrderId,
                    line.SalesOrderLineId, line.ProductId, line.UnitId, line.Quantity);
                return new SalesDispatchLineView(line.LineNo, order.OrderId, order.DocumentNo, orderLine.LineId, orderLine.LineNo,
                    line.ShipmentId, line.ShippedAtUtc, orderLine.ProductId, orderLine.ProductCode, orderLine.ProductName, orderLine.OrderUnitId,
                    orderLine.OrderUnitCode, quantity);
            }).ToArray();
            items.Add(new SalesDispatchSummaryView(note.DispatchNoteId, scope.CompanyId, note.InstructionId, noteState, note.SystemNumber,
                note.EDispatchNumber, Customer(customers, note.CustomerPartyId, note.CompanyAccountId), note.CreatedAtUtc,
                note.ApprovedAtUtc, note.CancelledAtUtc, SalesInvoicedStateView.NoSource, lines));
        }

        return new SalesDispatchListResponse(items, answer.NextCursor);
    }

    /// <summary>
    /// SAT-S13 (EK1 SAT-D343; SAT-D319 (6); SAT-D389 / SAT-D405): one dispatch note's weighing-difference summary from the Logistics
    /// owner (STK-S24) under the API-30 read name, measured before and after the owner read. The owner's totals are shown verbatim
    /// (Ö2 kilogram texts, never rounded to fit); the invoice wait is <see cref="SalesDispatchWeighingInvoiceRule"/>, the same rule the
    /// invoice gate applies. Not composed, refusing, failing, foreign or inconsistent: 503, never a zero.
    /// </summary>
    public async Task<SalesDispatchWeighingDifferenceView> GetWeighingDifferenceAsync(Guid dispatchNoteId,
        CancellationToken cancellationToken = default)
    {
        var permission = bindings.DispatchReadPermission;
        var scope = await RequireScopeAsync(permission, cancellationToken);
        if (dispatchNoteId == Guid.Empty)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        await RequireVisibleNoteAsync(scope, permission, dispatchNoteId, cancellationToken);
        var owner = weighingDifferences ?? throw WeighingDifferenceUnavailable();
        SalesDispatchWeighingDifferenceReadV1? answer;
        try
        {
            answer = await owner.ReadAsync(scope.CompanyId, dispatchNoteId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw WeighingDifferenceUnavailable();
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (answer is null || answer.CompanyId != scope.CompanyId || answer.DispatchNoteId != dispatchNoteId)
        {
            throw WeighingDifferenceUnavailable();
        }

        switch (answer.Status)
        {
            case SalesDispatchWeighingDifferenceStatusV1.NotRecorded when answer.Value is null:
                return new SalesDispatchWeighingDifferenceView(dispatchNoteId, scope.CompanyId, SalesDispatchWeighingDifferenceStateView.NotRecorded,
                    null, null, null, null, null, null, null, null, SaleMayProceed: false, SalesDispatchWeighingInvoiceRule.Wait(answer), null);
            case SalesDispatchWeighingDifferenceStatusV1.Recorded when answer.Value is { } value:
                return new SalesDispatchWeighingDifferenceView(dispatchNoteId, scope.CompanyId, SalesDispatchWeighingDifferenceStateView.Recorded,
                    value.RecordId, KilogramText(value.TheoreticalKg), KilogramText(value.ScaleKg), KilogramText(value.DifferenceKg),
                    KilogramText(value.TotalExcessKg), value.BandLevel, value.Decision, value.State, value.SaleMayProceed,
                    SalesDispatchWeighingInvoiceRule.Wait(answer), value.Version);
            default:
                throw WeighingDifferenceUnavailable();
        }
    }

    /// <summary>A signed owner kilogram as an Ö2 text (≤ 3 decimals); one outside the scale is a malformed owner answer (503).</summary>
    private static string KilogramText(decimal value)
    {
        try
        {
            var magnitude = Quantity.Of(Math.Abs(value), QuantityUnit.Kilogram).Value;
            return (value < 0m ? -magnitude : magnitude).ToString(CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            throw WeighingDifferenceUnavailable();
        }
    }

    public async Task<SalesInvoiceCandidatesResponse> GetInvoiceCandidatesAsync(SalesInvoiceCandidateQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var permission = bindings.InvoiceCandidateReadPermission;
        var scope = await RequireScopeAsync(permission, cancellationToken);
        if (query.CompanyAccountId == Guid.Empty)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        var owner = invoiceableShipments ?? throw DispatchUnavailable();
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        SalesInvoiceableShipmentAnswerV1? answer;
        try
        {
            answer = await SalesVisibleShipmentsV1.ReadAsync(owner, documentVisibility, visibility, query.CompanyAccountId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw DispatchUnavailable();
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (answer is null)
        {
            throw DispatchUnavailable();
        }

        if (answer.Outcome == SalesDispatchReadOutcomeV1.Denied)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (answer.Outcome != SalesDispatchReadOutcomeV1.Found || answer.CompanyId != scope.CompanyId || answer.Shares is null
            || answer.Shares.Count > SalesDispatchApiV1.MaximumCandidateShares || answer.InvoicedState != SalesInvoicedStateSourceV1.NoSource
            || answer.Shares.Any(share => share is null
                || query.CompanyAccountId is { } account && share.CompanyAccountId != account))
        {
            throw DispatchUnavailable();
        }

        // AG-006: a share of an order the actor does not see is no candidate of theirs.
        var visibleOrders = await VisibleOrdersAsync(scope, permission, answer.Shares.Select(share => share.SalesOrderId), visibility,
            cancellationToken);
        await RequireSameVisibilityAsync(scope, visibility, cancellationToken);
        answer = answer with { Shares = [.. answer.Shares.Where(share => visibleOrders.Contains(share.SalesOrderId))] };
        // AG-062: a share an active invoice already holds is not offered again (share_already_invoiced stays the command's fence).
        // Without a readable invoice store nobody can say a share is free: it stays listed, but nothing about it is resolved.
        var candidates = answer.Shares;
        var invoicedStateRead = false;
        if (invoiceStore is not null && candidates.Count > 0)
        {
            var invoiced = await ReadOwnStoreAsync(scope, permission,
                () => invoiceStore.FindInvoicedShipmentsAsync([.. answer.Shares.Select(share => share.ShipmentId)], cancellationToken),
                cancellationToken);
            if (invoiced is not null)
            {
                invoicedStateRead = true;
                candidates = [.. candidates.Where(share => !invoiced.Contains(share.ShipmentId))];
            }
        }

        if (candidates.Count == 0)
        {
            return new SalesInvoiceCandidatesResponse([], answer.HasMore, SalesInvoicedStateView.NoSource);
        }

        // AT-055: one shipment is one share; the owner's single-link rule is checked again rather than trusted blindly.
        if (answer.Shares.Select(share => share.ShipmentId).Distinct().Count() != answer.Shares.Count
            || answer.Shares.Any(share => share.DispatchNoteId == Guid.Empty || share.ShipmentId == Guid.Empty
                || string.IsNullOrWhiteSpace(share.SystemNumber) || share.NoteLineNo < 1))
        {
            throw ReferenceInvalid();
        }

        var references = await ReadOrderReferencesAsync(scope, permission, candidates.Select(share => share.SalesOrderId),
            cancellationToken);
        var customers = await ReadCustomersAsync(scope, permission, candidates.Select(share => share.CustomerPartyId), cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);

        var orderFacts = invoicedStateRead
            ? await ReadCandidateOrdersAsync(scope, permission, candidates.Select(share => share.SalesOrderId), cancellationToken)
            : null;

        // SAT-D101 (DEC-SAL-006 as Sinan reads it): one candidate per (company, customer account, currency, rate day/value, due
        // date, invoice type) — the largest compatible group per customer (SAT-D87). The customer covers the e-Fatura / e-Arşiv
        // status (SAT-D102). A part without a source never merges what it might separate: an unresolved rate value keeps the
        // shipment days apart, a missing due date makes the group "vade eksik" (not invoiceable).
        var rates = await InvoiceRatesAsync(scope, permission, candidates
            .Select(share => (references.TryGetValue(share.SalesOrderId, out var reference) ? reference.CurrencyId : Guid.Empty,
                BusinessDateOf(share.ShippedAtUtc))), cancellationToken);
        // The key record shows one due date (the first of the plan); two shares merge only when API-32 would accept them together:
        // same terms, every date and money profile, and for USD the same shipment day (GOV-D16).
        var groups = new List<(SalesInvoiceGroupKeyView Key, SalesInvoiceCandidateKeyFacts Facts, DateOnly? UsdDay,
            List<(SalesInvoiceableShipmentV1 Share, SalesInvoiceCandidateShareView View, bool Kilogram)> Shares)>();
        foreach (var share in candidates)
        {
            var (order, orderLine, quantity) = MatchShare(references, share.CustomerPartyId, share.CompanyAccountId, share.SalesOrderId,
                share.SalesOrderLineId, share.ProductId, share.UnitId, share.Quantity);
            var shipmentDate = BusinessDateOf(share.ShippedAtUtc);
            var facts = orderFacts is null
                ? SalesInvoiceCandidateKeyFacts.Unresolved
                : SalesInvoiceService.CandidateKeyFacts(share, orderFacts[share.SalesOrderId]);
            var key = new SalesInvoiceGroupKeyView(scope.CompanyId, order.PartyId, order.CompanyAccountId, order.CurrencyId,
                InvoiceRate(rates, order.CurrencyId, shipmentDate), facts.DueDates.Count == 0 ? null : facts.DueDates[0].DueDate,
                facts.InvoiceType, facts.DueDates.Count > 1 ? facts.DueDates.Count : null);
            DateOnly? usdDay = order.CurrencyId == SettingsCurrencyIdentitiesV1.UnitedStatesDollar ? shipmentDate : null;
            var view = new SalesInvoiceCandidateShareView(share.DispatchNoteId, share.SystemNumber, share.EDispatchNumber,
                share.ApprovedAtUtc, share.NoteLineNo, share.ShipmentId, share.ShippedAtUtc, shipmentDate, order.OrderId, order.DocumentNo,
                orderLine.LineId, orderLine.LineNo, orderLine.ProductId, orderLine.ProductCode, orderLine.ProductName, orderLine.OrderUnitId,
                orderLine.OrderUnitCode, quantity, SalesInvoicedStateView.NoSource);
            var position = groups.FindIndex(group => group.Key == key && group.UsdDay == usdDay && group.Facts.SameInvoice(facts));
            if (position < 0)
            {
                position = groups.Count;
                groups.Add((key, facts, usdDay, []));
            }

            groups[position].Shares.Add((share, view, orderLine.OrderUnitIsKilogram));
        }

        return new SalesInvoiceCandidatesResponse(
            [.. groups.Select(group => Group(group.Key, group.Shares, customers))],
            answer.HasMore,
            SalesInvoicedStateView.NoSource);
    }

    /// <summary>AG-062: the orders of the shares, read once each; null without a readable store (nothing is resolved).</summary>
    private async Task<IReadOnlyDictionary<Guid, SalesOrderDraft>?> ReadCandidateOrdersAsync(ReadScope scope, string? permission,
        IEnumerable<Guid> orderIds, CancellationToken cancellationToken)
    {
        if (draftStore is null)
        {
            return null;
        }

        var result = new Dictionary<Guid, SalesOrderDraft>();
        foreach (var orderId in orderIds.Distinct())
        {
            var order = await ReadOwnStoreAsync(scope, permission, () => draftStore.FindDraftAsync(orderId, cancellationToken),
                cancellationToken);
            if (order is null)
            {
                return null;
            }

            result[orderId] = order.CompanyId == scope.CompanyId
                ? order
                : throw ReferenceInvalid();
        }

        return result;
    }

    /// <summary>Null = the store could not be read; the caller shows "unresolved", never a guess.</summary>
    private async Task<T?> ReadOwnStoreAsync<T>(ReadScope scope, string? permission, Func<Task<T>> read,
        CancellationToken cancellationToken) where T : class?
    {
        T? result;
        try
        {
            result = await read();
        }
        catch (SalesDraftStoreException)
        {
            result = null;
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private static SalesInvoiceCandidateGroupView Group(SalesInvoiceGroupKeyView key,
        List<(SalesInvoiceableShipmentV1 Share, SalesInvoiceCandidateShareView View, bool Kilogram)> shares,
        IReadOnlyDictionary<Guid, SalesPartyDisplayV1> customers)
    {
        var dueDateMissing = key.DueDate is null;
        var unresolved = new List<SalesInvoiceGroupKeyPart>(2);
        if (key.ExchangeRate.State == SalesInvoiceRateStateView.Unresolved)
        {
            unresolved.Add(SalesInvoiceGroupKeyPart.ExchangeRate);
        }

        if (key.InvoiceType is null)
        {
            unresolved.Add(SalesInvoiceGroupKeyPart.InvoiceType);
        }

        var totals = shares
            .GroupBy(item => item.Share.UnitId)
            .OrderBy(unit => unit.Min(item => item.Share.ApprovedAtUtc))
            .ThenBy(unit => unit.Key)
            .Select(unit =>
            {
                decimal sum;
                try
                {
                    sum = unit.Sum(item => item.Share.Quantity);
                }
                catch (OverflowException)
                {
                    throw ReferenceInvalid();
                }

                // One unit id is one Settings unit of one dimension (checked per share against its order line).
                return new SalesInvoiceQuantityTotalView(unit.Key, unit.First().View.UnitCode, QuantityText(sum, unit.First().Kilogram));
            })
            .ToArray();

        return new SalesInvoiceCandidateGroupView(key, Customer(customers, key.PartyId, key.CompanyAccountId), dueDateMissing, unresolved,
            Invoiceable: !dueDateMissing && unresolved.Count == 0,
            shares.Select(item => item.Share.DispatchNoteId).Distinct().Count(),
            totals,
            [.. shares.Select(item => item.View)]);
    }

    /// <summary>
    /// SAT-D90 / SAT-D101 (b) / SAT-D170: the invoice rate of every (currency, shipment day) the shares need, from the Settings
    /// rate-day port (the one calculator: the business day before the shipment day, the arife rule, fail-closed). Asked once per
    /// distinct pair, then the read's authority is measured again. Without a port every foreign pair is unresolved with
    /// <c>settings_provider_unavailable</c>; a failing port the same; "kur bulunamadı/belirlenemedi" keeps the port's own code.
    /// </summary>
    private async Task<IReadOnlyDictionary<(Guid Currency, DateOnly Day), SalesInvoiceGroupRateView>> InvoiceRatesAsync(ReadScope scope,
        string? permission, IEnumerable<(Guid Currency, DateOnly Day)> pairs, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(Guid Currency, DateOnly Day), SalesInvoiceGroupRateView>();
        var needed = pairs.Where(pair => pair.Currency != Guid.Empty && pair.Currency != SettingsCurrencyIdentitiesV1.TurkishLira)
            .Distinct().ToArray();
        if (needed.Length == 0 || exchangeRates is null)
        {
            return result;
        }

        foreach (var (currency, day) in needed)
        {
            SalesInvoiceGroupRateView view;
            try
            {
                var resolution = await exchangeRates.ResolveAsync(day, currency, SettingsCurrencyIdentitiesV1.TurkishLira, cancellationToken);
                view = resolution is { State: ExchangeRateResolutionStatesV1.Resolved, BulletinDate: { } bulletinDate, SellingRate: { } rate }
                       && resolution.SourceCurrencyId == currency && resolution.RateDay == day
                       && resolution.TargetCurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                    ? new SalesInvoiceGroupRateView(SalesInvoiceRateStateView.Resolved, null, bulletinDate, rate, null)
                    : new SalesInvoiceGroupRateView(SalesInvoiceRateStateView.Unresolved, day, null, null,
                        resolution.Code ?? ExchangeRateProblemCodesV1.ProviderUnavailable);
            }
            catch (SettingsPrerequisiteException exception) when (exception.Code == ExchangeRateProblemCodesV1.AccessDenied)
            {
                throw new SalesDraftServiceException(403, "forbidden");
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
            {
                view = new SalesInvoiceGroupRateView(SalesInvoiceRateStateView.Unresolved, day, null, null,
                    ExchangeRateProblemCodesV1.ProviderUnavailable);
            }

            result[(currency, day)] = view;
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    /// <summary>
    /// The share's invoice rate: none for a Turkish-lira order; otherwise the port's answer for (currency, shipment day), resolved
    /// groups by its bulletin day and value, unresolved keeps the shipment day (never merging two shipment days whose rate days
    /// are unknown).
    /// </summary>
    private static SalesInvoiceGroupRateView InvoiceRate(
        IReadOnlyDictionary<(Guid Currency, DateOnly Day), SalesInvoiceGroupRateView> rates, Guid currencyId, DateOnly shipmentDate) =>
        currencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            ? new SalesInvoiceGroupRateView(SalesInvoiceRateStateView.NotApplicable, null, null, null, null)
            : rates.TryGetValue((currencyId, shipmentDate), out var rate)
                ? rate
                : new SalesInvoiceGroupRateView(SalesInvoiceRateStateView.Unresolved, shipmentDate, null, null,
                    ExchangeRateProblemCodesV1.ProviderUnavailable);

    /// <summary>SAT-D10: the Europe/Istanbul calendar day of an instant; without the zone nothing is guessed (503, never UTC).</summary>
    private static DateOnly BusinessDateOf(DateTimeOffset instant)
    {
        var zone = BusinessZone.Value ?? throw new SalesDraftServiceException(503, "service_unavailable");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
    }

    private const string BusinessTimeZoneId = "Europe/Istanbul";

    private static readonly Lazy<TimeZoneInfo?> BusinessZone = new(() =>
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(BusinessTimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Matches one owner share to the Sales order it names: the order must be this company's, the note's customer must be the
    /// order's customer, the line must be the order's, the product the line's and the unit the line's order unit; the quantity must
    /// be a positive Ö2 quantity of that unit. Anything else is a malformed owner answer (503) — the screen shows no number rather
    /// than a wrong one.
    /// </summary>
    private static (SalesOrderDispatchReference Order, SalesOrderDispatchLineReference Line, string Quantity) MatchShare(
        IReadOnlyDictionary<Guid, SalesOrderDispatchReference> references, Guid partyId, Guid companyAccountId, Guid orderId,
        Guid orderLineId, Guid productId, Guid unitId, decimal quantity)
    {
        if (!references.TryGetValue(orderId, out var order) || order.PartyId != partyId || order.CompanyAccountId != companyAccountId)
        {
            throw ReferenceInvalid();
        }

        var line = order.Lines.SingleOrDefault(candidate => candidate.LineId == orderLineId);
        if (line is null || line.ProductId != productId || line.OrderUnitId != unitId || quantity <= 0m)
        {
            throw ReferenceInvalid();
        }

        return (order, line, QuantityText(quantity, line.OrderUnitIsKilogram));
    }

    private static string QuantityText(decimal value, bool kilogram)
    {
        try
        {
            // Ö2 in the line's own dimension: kilograms ≤ 3 decimals, pieces whole — never rounded to fit.
            return Quantity.Of(value, kilogram ? QuantityUnit.Kilogram : QuantityUnit.Piece).Value.ToString(CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            throw ReferenceInvalid();
        }
    }

    private async Task<IReadOnlyDictionary<Guid, SalesOrderDispatchReference>> ReadOrderReferencesAsync(ReadScope scope,
        string? permission, IEnumerable<Guid> orderIds, CancellationToken cancellationToken)
    {
        var ids = orderIds.Distinct().ToArray();
        if (ids.Any(id => id == Guid.Empty))
        {
            throw ReferenceInvalid();
        }

        IReadOnlyList<SalesOrderDispatchReference> answer;
        try
        {
            answer = await orders.ReadOrderReferencesAsync(ids, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        var byId = new Dictionary<Guid, SalesOrderDispatchReference>();
        foreach (var reference in answer ?? [])
        {
            if (reference is null || reference.CompanyId != scope.CompanyId || reference.Lines is null || !byId.TryAdd(reference.OrderId, reference))
            {
                throw ReferenceInvalid();
            }
        }

        return byId;
    }

    private async Task<IReadOnlyDictionary<Guid, SalesPartyDisplayV1>> ReadCustomersAsync(ReadScope scope, string? permission,
        IEnumerable<Guid> partyIds, CancellationToken cancellationToken)
    {
        var ids = partyIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, SalesPartyDisplayV1>();
        }

        if (ids.Any(id => id == Guid.Empty))
        {
            throw ReferenceInvalid();
        }

        var source = partyDisplays ?? throw CounterpartyUnavailable();
        var byId = new Dictionary<Guid, SalesPartyDisplayV1>();
        foreach (var batch in ids.Chunk(MaximumPartyBatch))
        {
            SalesPartyDisplayBatchAnswerV1? answer;
            try
            {
                answer = await source.GetAuthorizedBatchAsync(new SalesPartyDisplayBatchRequestV1(scope.CompanyId, scope.ActorId, batch),
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await RequireStillAsync(scope, permission, cancellationToken);
                throw CounterpartyUnavailable();
            }

            await RequireStillAsync(scope, permission, cancellationToken);
            if (answer?.Outcome == SalesPartyDisplayBatchOutcomeV1.Denied)
            {
                throw new SalesDraftServiceException(403, "forbidden");
            }

            if (answer is null || answer.Outcome != SalesPartyDisplayBatchOutcomeV1.Success || answer.Items is null
                || answer.Items.Count != batch.Length)
            {
                throw CounterpartyUnavailable();
            }

            var requested = batch.ToHashSet();
            foreach (var item in answer.Items)
            {
                if (item is null || !requested.Contains(item.PartyId) || string.IsNullOrWhiteSpace(item.Code)
                    || string.IsNullOrWhiteSpace(item.LegalName) || item.TradeName is not null && string.IsNullOrWhiteSpace(item.TradeName)
                    || !byId.TryAdd(item.PartyId, item))
                {
                    throw CounterpartyUnavailable();
                }
            }
        }

        return byId;
    }

    private static SalesDispatchCustomerView Customer(IReadOnlyDictionary<Guid, SalesPartyDisplayV1> customers, Guid partyId,
        Guid companyAccountId)
    {
        if (!customers.TryGetValue(partyId, out var display))
        {
            throw CounterpartyUnavailable();
        }

        return new SalesDispatchCustomerView(partyId, companyAccountId, display.Code, display.LegalName, display.TradeName);
    }

    private async Task<ReadScope> RequireScopeAsync(string? permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var measured = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!measured.IsGranted || !measured.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return new ReadScope(companyId, actorId);
    }

    private async Task RequireStillAsync(ReadScope expected, string? permission, CancellationToken cancellationToken)
    {
        var current = await RequireScopeAsync(permission, cancellationToken);
        if (current != expected)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId == companyId
        && currentUser.CanAccessCompany(companyId);

    private static SalesDraftServiceException DispatchUnavailable() =>
        new(503, SalesDispatchProblemCodesV1.DispatchProviderUnavailable);

    private static SalesDraftServiceException WeighingDifferenceUnavailable() =>
        new(503, SalesDispatchProblemCodesV1.WeighingDifferenceProviderUnavailable);

    private static SalesDraftServiceException ReferenceInvalid() =>
        new(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);

    private static SalesDraftServiceException CounterpartyUnavailable() =>
        new(503, SalesDraftProblemCodesV1.CounterpartyProviderUnavailable);

    private sealed record ReadScope(Guid CompanyId, string ActorId);
}
