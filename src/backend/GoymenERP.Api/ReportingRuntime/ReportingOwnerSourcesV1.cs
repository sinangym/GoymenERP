using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.ReportingRuntime;

/// <summary>
/// WP14: the host adapters that answer the report centre's source ports through each OWNER's own read port. Reporting never
/// references an owner module; Inventory and Accounting never reference Reporting. A context or company mismatch is Denied;
/// an owner failure is Unavailable; nothing is defaulted.
/// </summary>
internal sealed class ReportingInventoryStockAgingSourceV1(IInventoryStockAgingReadPortV1 owner, ICompanyContext company)
    : IReportingStockAgingSourceV1
{
    public async Task<ReportingStockAgingSourcePageV1> ReadAsync(Guid companyId, int page, int pageSize, Guid? productId, Guid? locationId,
        CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        var answer = await owner.ReadAsync(new InventoryStockAgingQueryV1(companyId, page, pageSize, productId, locationId), cancellationToken);
        var outcome = answer.Outcome switch
        {
            InventoryStockAgingOutcomeV1.Found => ReportingSourceOutcomeV1.Found,
            InventoryStockAgingOutcomeV1.Denied => ReportingSourceOutcomeV1.Denied,
            _ => ReportingSourceOutcomeV1.Unavailable,
        };
        return new(outcome, answer.CompanyId, outcome == ReportingSourceOutcomeV1.Found
            ? answer.Items.Select(item => new ReportingStockAgingSourceRowV1(item.LabelId, item.LabelCode, item.ProductId, item.LocationId,
                item.HeatNumber, item.CoilNumber, item.PhysicalKg, item.EntryAtUtc, item.EntryInherited)).ToArray()
            : [], outcome == ReportingSourceOutcomeV1.Found && answer.HasMore,
            outcome == ReportingSourceOutcomeV1.Found ? answer.BaseUnitPositionsNotAged : 0);
    }
}

/// <summary>
/// Recall / traceability through Inventory's label trace (STK-S33). The trace measures its own label-detail permissions; its
/// 404 (missing or another company's label) is NotFound, its 401/403 Denied, anything else Unavailable.
/// </summary>
internal sealed class ReportingInventoryRecallSourceV1(IInventoryLabelTraceV1 owner, ICompanyContext company) : IReportingRecallSourceV1
{
    public async Task<ReportingRecallSourceV1> ReadAsync(Guid companyId, Guid labelId, bool forward, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false, []);
        InventoryLabelTraceV1 trace;
        try
        {
            trace = await owner.ReadAsync(labelId, forward ? InventoryLabelTraceDirectionV1.Forward : InventoryLabelTraceDirectionV1.Backward,
                cancellationToken);
        }
        catch (InventoryLabelTraceException exception)
        {
            var outcome = exception.StatusCode switch
            {
                404 => ReportingSourceOutcomeV1.NotFound,
                401 or 403 => ReportingSourceOutcomeV1.Denied,
                _ => ReportingSourceOutcomeV1.Unavailable,
            };
            return new(outcome, companyId, [], false, []);
        }

        var codes = trace.Labels.GroupBy(label => label.LabelId).ToDictionary(group => group.Key, group => group.First().Code);
        var parties = trace.Parties.GroupBy(party => party.PartyId).ToDictionary(group => group.Key, group => group.First());
        var rows = new List<ReportingRecallSourceRowV1>(trace.Events.Count);
        foreach (var item in trace.Events)
        {
            // An event on a label the walk did not list is a malformed owner answer, never a guessed code.
            if (!codes.TryGetValue(item.LabelId, out var code)) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false, []);
            InventoryLabelTracePartyV1? party = item.PartyId is { } partyId && parties.TryGetValue(partyId, out var found) ? found : null;
            rows.Add(new ReportingRecallSourceRowV1(item.LabelId, code, item.Step, item.OccurredAtUtc, item.QuantityKg, party?.Role, party?.Code,
                party is null ? null : party.TradeName ?? party.LegalName, item.SourceKind, item.SourceId));
        }

        return new(ReportingSourceOutcomeV1.Found, companyId, rows, trace.WindowFull,
        [
            new("productionStatus", trace.ProductionStatus), new("partyStatus", trace.PartyStatus), new("partyNameStatus", trace.PartyNameStatus),
        ]);
    }
}

/// <summary>Mizan for the auditor package: Accounting's own trial balance service (its journal-read authority applies too).</summary>
internal sealed class ReportingAccountingTrialBalanceSourceV1(AccountingTrialBalanceServiceV1 owner, ICompanyContext company)
    : IReportingTrialBalanceSourceV1
{
    public async Task<ReportingTrialBalanceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], null);
        var result = await owner.ReadWithReceiptAsync(new TrialBalanceRequestV1(from, to), cancellationToken);
        if (result.Status != AccountingApiStatus.Ok || result.Resource is not { } evidence)
        {
            return new(result.Status == AccountingApiStatus.Denied ? ReportingSourceOutcomeV1.Denied : ReportingSourceOutcomeV1.Unavailable,
                companyId, [], null);
        }

        if (evidence.Receipt.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], null);
        return new(ReportingSourceOutcomeV1.Found, companyId, evidence.Report.Lines.Select(line => new ReportingTrialBalanceSourceRowV1(
            line.AccountId, line.CurrencyId, line.Debit, line.Credit, line.BalanceSide, line.Balance)).ToArray(), evidence.Receipt.SourceVersion);
    }
}

/// <summary>
/// YOL-D30: the company's open items of one direction through Finance's own authorized open-item read (its read and amount
/// authorities apply). Only Open items with a disclosed, positive outstanding amount are passed on; a redacted amount is Denied.
/// More than the technical bound sets WindowFull (the centre then refuses rather than show a cut sub-ledger).
/// </summary>
internal sealed class ReportingFinancePartyAgingSourceV1(IFinanceOpenItemReadServiceV1 owner, ICompanyContext company, ICurrentUser user,
    ICorrelationContext correlation) : IReportingPartyAgingSourceV1
{
    public async Task<ReportingPartyAgingSourceV1> ReadAsync(Guid companyId, bool receivable, CancellationToken cancellationToken = default)
        => await ReadCoreAsync(companyId, null, receivable, cancellationToken);

    public Task<ReportingPartyAgingSourceV1> ReadAsOfAsync(Guid companyId, DateOnly asOf, bool receivable,
        CancellationToken cancellationToken = default) => ReadCoreAsync(companyId, asOf, receivable, cancellationToken);

    private async Task<ReportingPartyAgingSourceV1> ReadCoreAsync(Guid companyId, DateOnly? asOf, bool receivable,
        CancellationToken cancellationToken)
    {
        if (!company.IsResolved || company.CompanyId != companyId || user.UserId is not { Length: > 0 } actor)
            return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        var context = new FinanceContext(companyId, actor, correlation.IsResolved ? correlation.CorrelationId : Guid.NewGuid().ToString("N"),
            correlation.IsResolved ? correlation.CausationId : null);
        var direction = receivable ? FinanceOpenItemDirectionV1.Receivable : FinanceOpenItemDirectionV1.Payable;
        var items = new List<ReportingPartyAgingItemV1>();
        var scanned = 0;
        string? cursor = null;
        do
        {
            var result = asOf is { } economicDate
                ? await owner.ListPositionsAsOfAuthorizedAsync(context, economicDate, direction, new SourceListRequest(cursor), cancellationToken)
                : await owner.ListAuthorizedAsync(context, new SourceListRequest(cursor), cancellationToken);
            if (result.Outcome != ReadOutcome.Found || result.Resource is not { } page)
                return new(result.Outcome == ReadOutcome.Denied ? ReportingSourceOutcomeV1.Denied : ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            if (page.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            foreach (var item in page.Items)
            {
                if (item.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                if (++scanned > IReportingPartyAgingSourceV1.MaximumItems) return new(ReportingSourceOutcomeV1.Found, companyId, items, true);
                if (item.Direction != direction) continue;
                if (item.Status is null || item.OutstandingAmount.Disclosure != AmountDisclosure.Visible || item.OutstandingAmount.Money is not { } money)
                    return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
                if (item.Status != FinanceOpenItemStatusV1.Open) continue;
                if (money.CurrencyId != item.CurrencyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                // P2-e3 (YOL-D115): the opening file's dishonoured cheque / protested note receivable is shown apart, and so
                // (SINAN-CEVAP 7655514554 item 2, YOL-D116) is the receivable an opening instrument re-opens on its dishonour.
                var dishonoured = item.SourceKind is FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable
                    or FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
                if (asOf is not null)
                {
                    if (item.HistoricalPositions is not { Count: > 0 } positions
                        || positions.Select(position => position.CompanyAccountId).Distinct().Count() != positions.Count)
                        return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                    foreach (var position in positions)
                    {
                        if (position.PartyId == Guid.Empty || position.CompanyAccountId == Guid.Empty
                            || position.OutstandingAmount.Disclosure != AmountDisclosure.Visible
                            || position.OutstandingAmount.Money is not { } value || value.CurrencyId != item.CurrencyId)
                            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                        if (items.Count >= IReportingPartyAgingSourceV1.MaximumItems)
                            return new(ReportingSourceOutcomeV1.Found, companyId, items, true);
                        items.Add(new(position.PartyId, position.CompanyAccountId, item.CurrencyId, item.DueOn, value.Amount, dishonoured));
                    }
                }
                else items.Add(new ReportingPartyAgingItemV1(item.PartyId, item.CompanyAccountId, item.CurrencyId, item.DueOn, money.Amount, dishonoured));
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);

        return new(ReportingSourceOutcomeV1.Found, companyId, items, false);
    }
}

/// <summary>
/// YOL-D29 OTIF: Sales names the promised lines (open and closed orders, approved quantity, order unit); Logistics names the dated
/// shipment shares of APPROVED dispatch notes per order line (the shipment date is the Europe/Istanbul business day of the
/// recorded shipment). Neither owner reads the other's tables; the join is here. A share in another unit, an answer for another
/// company or a shipment window the owner reports as cut is fail-closed (never a partial OTIF).
/// </summary>
internal sealed class ReportingSalesLogisticsOtifSourceV1(ISalesOrderPromiseReadPortV1 promises, IServiceProvider services, ICompanyContext company)
    : IReportingOtifSourceV1
{
    /// <summary>Technical bounds (not business thresholds).</summary>
    internal const int MaximumDraftPages = 100;
    internal const int ShipmentLimit = 5000;

    public async Task<ReportingOtifSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (services.GetService(typeof(ISalesInvoiceableShipmentReadPortV1)) is not ISalesInvoiceableShipmentReadPortV1 shipments)
            return new(ReportingSourceOutcomeV1.NotConnected, companyId, [], false);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Istanbul", out var zone))
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);

        if (page < 1 || pageSize < 1) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        var lines = new List<SalesOrderPromisedLineV1>();
        var seenLines = new HashSet<Guid>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        var unmeasured = 0;
        string? cursor = null;
        var pages = 0;
        do
        {
            if (++pages > MaximumDraftPages) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            var answer = await promises.ListPromisedLinesAsync(from, to, ISalesOrderPromiseReadPortV1.MaximumPageSize, cursor, cancellationToken);
            if (!company.IsResolved || company.CompanyId != companyId)
                return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
            if (answer.CompanyId != companyId || answer.Lines.Any(line => line.CompanyId != companyId
                    || line.LineId == Guid.Empty || !seenLines.Add(line.LineId)))
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            lines.AddRange(answer.Lines);
            if (answer.UnmeasuredLines < 0 || unmeasured > int.MaxValue - answer.UnmeasuredLines)
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            unmeasured += answer.UnmeasuredLines;
            cursor = answer.NextCursor;
            if (cursor is not null && !seenCursors.Add(cursor))
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        }
        while (cursor is not null);

        // Sales pages drafts newest first, not by promise day. Only a complete owner traversal
        // can be globally sorted before selecting an OTIF page; a prefix would repeat/omit rows.
        var ordered = lines.OrderBy(line => line.PromisedOn).ThenBy(line => line.DocumentNo, StringComparer.Ordinal)
            .ThenBy(line => line.LineNo).ThenBy(line => line.OrderId).ThenBy(line => line.LineId).ToArray();
        var offset = ((long)page - 1) * pageSize;
        SalesOrderPromisedLineV1[] slice = offset >= ordered.Length ? [] : ordered.Skip((int)offset).Take(pageSize).ToArray();
        var hasMore = ordered.Length > offset + pageSize;
        var byLine = new Dictionary<Guid, List<ReportingOtifShipmentV1>>();
        foreach (var chunk in slice.Select(line => line.OrderId).Distinct().Chunk(SalesInvoiceableShipmentQueryV1.MaximumOrderIds))
        {
            var answer = await shipments.ReadInvoiceableShipmentsAsync(new SalesInvoiceableShipmentQueryV1(null, ShipmentLimit, chunk), cancellationToken);
            if (!company.IsResolved || company.CompanyId != companyId)
                return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
            if (answer.Outcome == SalesDispatchReadOutcomeV1.Denied) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
            if (answer.Outcome != SalesDispatchReadOutcomeV1.Found || answer.CompanyId != companyId || answer.HasMore)
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            foreach (var share in answer.Shares.Where(share => chunk.Contains(share.SalesOrderId)))
            {
                if (!byLine.TryGetValue(share.SalesOrderLineId, out var list)) byLine[share.SalesOrderLineId] = list = [];
                list.Add(new ReportingOtifShipmentV1(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(share.ShippedAtUtc, zone).DateTime), share.Quantity)
                    { UnitId = share.UnitId });
            }
        }

        var result = new List<ReportingOtifSourceLineV1>(slice.Length);
        foreach (var line in slice)
        {
            var shares = byLine.TryGetValue(line.LineId, out var found) ? found : [];
            // A share recorded in another unit is never converted: the owner answer is not comparable.
            if (shares.Any(share => share.UnitId != line.UnitId)
                || !decimal.TryParse(line.Quantity, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture,
                    out var quantity))
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            result.Add(new ReportingOtifSourceLineV1(line.OrderId, line.DocumentNo, line.LineNo, line.PartyId, line.UnitCode, line.PromisedOn, quantity,
                shares));
        }

        return new(ReportingSourceOutcomeV1.Found, companyId, result, hasMore, unmeasured);
    }
}

/// <summary>
/// YOL-D31 intercompany: Counterparty names the linked parties (party â†” group company on the card, never a tax-number match);
/// Finance answers its sub-ledger items (any status) through its own authorized read. A link to the active company itself is not
/// an intercompany leg. The list is newest first; the read stops at the first item admitted before the period; more than the
/// technical bound sets WindowFull (the centre then refuses rather than show a cut dump).
/// </summary>
internal sealed class ReportingCounterpartyFinanceIntercompanySourceV1(ICounterpartyGroupCompanyLinkReadPortV1 links,
    IFinanceOpenItemReadServiceV1 openItems, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation)
    : IReportingIntercompanySourceV1
{
    internal const int MaximumScannedItems = 10000;

    public async Task<ReportingIntercompanySourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId || user.UserId is not { Length: > 0 } actor)
            return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Istanbul", out var zone))
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        var linked = (await links.ListLinksAsync(cancellationToken))
            .Where(link => link.GroupCompanyId != companyId)
            .GroupBy(link => link.PartyId)
            .ToDictionary(group => group.Key, group => group.First().GroupCompanyId);
        if (linked.Count == 0) return new(ReportingSourceOutcomeV1.Found, companyId, [], false);

        var context = new FinanceContext(companyId, actor, correlation.IsResolved ? correlation.CorrelationId : Guid.NewGuid().ToString("N"),
            correlation.IsResolved ? correlation.CausationId : null);
        var rows = new List<ReportingIntercompanySourceRowV1>();
        var scanned = 0;
        string? cursor = null;
        var reachedOlder = false;
        do
        {
            var result = await openItems.ListAuthorizedAsync(context, new SourceListRequest(cursor), cancellationToken);
            if (result.Outcome != ReadOutcome.Found || result.Resource is not { } listed)
                return new(result.Outcome == ReadOutcome.Denied ? ReportingSourceOutcomeV1.Denied : ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            if (listed.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            foreach (var item in listed.Items)
            {
                if (item.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                if (++scanned > MaximumScannedItems) return new(ReportingSourceOutcomeV1.Found, companyId, [], false, true);
                var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.CreatedAtUtc, zone).DateTime);
                if (day < from)
                {
                    reachedOlder = true;
                    break;
                }

                if (day > to || !linked.TryGetValue(item.PartyId, out var groupCompany)) continue;
                if (item.Status is not { } status || item.InitialAmount.Money is not { } initial || item.OutstandingAmount.Money is not { } outstanding
                    || item.InitialAmount.Disclosure != AmountDisclosure.Visible || item.OutstandingAmount.Disclosure != AmountDisclosure.Visible)
                    return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
                rows.Add(new ReportingIntercompanySourceRowV1(day, item.SourceKind, item.SourceId, item.PartyId, groupCompany,
                    item.Direction == FinanceOpenItemDirectionV1.Receivable ? "receivable" : "payable", item.CurrencyId, initial.Amount,
                    outstanding.Amount, status.ToString()));
            }

            cursor = listed.NextCursor;
        }
        while (cursor is not null && !reachedOlder);

        var ordered = rows.OrderBy(row => row.DocumentDate).ThenBy(row => row.SourceId).ToArray();
        var slice = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new(ReportingSourceOutcomeV1.Found, companyId, slice, ordered.Length > (long)page * pageSize);
    }
}

/// <summary>
/// KLN-D126 (#1189 7657376509 item 6): the read-only customer return report through Sales' own return read port. The port answers
/// the context company only; an answer for another company or an oversized page is fail-closed (the centre checks each row).
/// A host without the Sales port answers NotConnected (never an empty report).
/// </summary>
internal sealed class ReportingSalesCustomerReturnSourceV1(IServiceProvider services, ICompanyContext company) : IReportingCustomerReturnSourceV1
{
    public async Task<ReportingCustomerReturnSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (services.GetService(typeof(ISalesCustomerReturnReportReadPortV1)) is not ISalesCustomerReturnReportReadPortV1 owner)
            return new(ReportingSourceOutcomeV1.NotConnected, companyId, [], false);
        if (to < from || page is < 1 or > ISalesCustomerReturnReportReadPortV1.MaximumPage
            || pageSize is < 1 or > ISalesCustomerReturnReportReadPortV1.MaximumPageSize)
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        SalesCustomerReturnReportPageV1 answer;
        try
        {
            answer = await owner.ListByCustomerDocumentDateAsync(from, to, page, pageSize, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        }

        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (answer.CompanyId != companyId || answer.Items.Count > pageSize)
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        return new(ReportingSourceOutcomeV1.Found, companyId, answer.Items.Select(item => new ReportingCustomerReturnSourceRowV1(item.Id,
            item.CustomerDocumentNo, item.CustomerDocumentDate, item.OriginalDocumentNo, item.PartyId, item.State, item.CurrencyId,
            item.LineTotalAmount, item.IsShipmentLinked, item.NeedsReview, item.LineCount, item.CreatedAtUtc)).ToArray(), answer.HasMore);
    }
}

/// <summary>
/// YOL-D143: the party balance list. Counterparty names every party account of the company with its party's
/// code and name (its own account directory read); Finance sums each account with its own all-time summary rule and gives each
/// currency's TL figure with its own calculator. Neither owner reads the other's tables; the join is here. A company with more
/// accounts than <see cref="PartyBalanceListRules.MaximumAccounts"/> sets WindowFull (the centre refuses rather than show a cut
/// list); a context or company mismatch is Denied; an owner failure or an answer for another company or another account set is
/// Unavailable. A host without either owner port answers NotConnected (never an empty list).
/// </summary>
internal sealed class ReportingCounterpartyFinancePartyBalanceSourceV1(IServiceProvider services, ICompanyContext company)
    : IReportingPartyBalanceSourceV1
{
    public async Task<ReportingPartyBalanceSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (services.GetService(typeof(ICounterpartyCompanyAccountDirectoryReadPortV1)) is not ICounterpartyCompanyAccountDirectoryReadPortV1 directory
            || services.GetService(typeof(IFinancePartyBalanceListReadPortV1)) is not IFinancePartyBalanceListReadPortV1 balances)
            return new(ReportingSourceOutcomeV1.NotConnected, companyId, [], false);
        CounterpartyCompanyAccountDirectoryV1 accounts;
        try
        {
            accounts = await directory.ListAsync(PartyBalanceListRules.MaximumAccounts, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        }

        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (accounts.CompanyId != companyId || accounts.Items.Count > PartyBalanceListRules.MaximumAccounts
            || accounts.Items.Any(item => item.PartyId == Guid.Empty || item.CompanyAccountId == Guid.Empty
                || string.IsNullOrWhiteSpace(item.PartyCode) || string.IsNullOrWhiteSpace(item.LegalName))
            || accounts.Items.Select(item => item.CompanyAccountId).Distinct().Count() != accounts.Items.Count)
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
        if (accounts.HasMore) return new(ReportingSourceOutcomeV1.Found, companyId, [], true);

        var answer = await balances.SummarizeAsync(
            accounts.Items.Select(item => new FinancePartyAccountKeyV1(item.PartyId, item.CompanyAccountId)).ToArray(), cancellationToken);
        if (!company.IsResolved || company.CompanyId != companyId) return new(ReportingSourceOutcomeV1.Denied, companyId, [], false);
        if (answer.Outcome == FinancePartyBalanceListOutcomeV1.TooManyAccounts) return new(ReportingSourceOutcomeV1.Found, companyId, [], true);
        if (answer.Outcome != FinancePartyBalanceListOutcomeV1.Found || answer.CompanyId != companyId
            || answer.Accounts.Count != accounts.Items.Count)
            return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);

        var rows = new List<ReportingPartyBalanceSourceRowV1>(answer.Accounts.Count);
        for (var index = 0; index < answer.Accounts.Count; index++)
        {
            var account = answer.Accounts[index];
            var named = accounts.Items[index];
            // Finance answers every named account, in the order named, for the same party; anything else is not this list.
            if (account.CompanyAccountId != named.CompanyAccountId || account.PartyId != named.PartyId)
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            if (account.State == FinancePartyBalanceListAccountStateV1.TooManyFacts)
            {
                if (account.Currencies.Count != 0) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                rows.Add(new(named.PartyId, named.CompanyAccountId, named.PartyCode, named.LegalName, false, null, null, null, null, null, null,
                    null, null, null));
                continue;
            }

            if (account.State != FinancePartyBalanceListAccountStateV1.Calculated)
                return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
            if (account.Currencies.Count == 0)
            {
                // No recorded fact: the account is listed with zero.
                if (answer.ZeroTryEquivalent is not { } zero) return new(ReportingSourceOutcomeV1.Unavailable, companyId, [], false);
                rows.Add(Row(named, null, ZeroAmount, ZeroAmount, PartyLedgerBalanceSide.Zero, ZeroAmount, zero));
                continue;
            }

            foreach (var currency in account.Currencies)
                rows.Add(Row(named, currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.BalanceSide, currency.Balance,
                    currency.TryEquivalent));
        }

        return new(ReportingSourceOutcomeV1.Found, companyId, rows, false);
    }

    /// <summary>The zero of an account without facts (the ledger's own zero text).</summary>
    private const string ZeroAmount = "0";

    private static ReportingPartyBalanceSourceRowV1 Row(CounterpartyCompanyAccountDirectoryEntryV1 named, Guid? currencyId, string debit,
        string credit, PartyLedgerBalanceSide side, string balance, PartyTryEquivalentV1 equivalent) =>
        new(named.PartyId, named.CompanyAccountId, named.PartyCode, named.LegalName, true, currencyId, debit, credit, balance,
            side.ToString(),
            equivalent.State == PartyTryEquivalentState.Calculated ? equivalent.Amount?.Amount : null,
            equivalent.State == PartyTryEquivalentState.Calculated ? equivalent.Side?.ToString() : null,
            equivalent.State switch
            {
                PartyTryEquivalentState.Calculated => "Calculated",
                PartyTryEquivalentState.Unavailable => "Unavailable",
                // The centre measured the amount read; a withheld figure here is not this list's answer.
                _ => "Withheld",
            },
            equivalent.RateDay);
}

/// <summary>
/// YOL-D144: "Hazır stok" through Inventory's own ready-stock read (the stock-position screen's capture and
/// component rule for kilogram labels, base-unit labels in their own unit; no authority there — the report centre measures the screen's two reads before and after). The company is
/// checked before and after the owner call; an answer for another company or a label of another company is Unavailable; more
/// labels than the owner's bound is TooManyLabels (refused, never cut). A host without the Inventory port answers NotConnected.
/// AG-038 (DEC-STK-001, URT-D22): every row keeps its owner and Inventory's own/third-party mark; own and third-party cards stay
/// apart. A <c>Counterparty</c> owner is named by Counterparty's authorized display read (the actor's party read, measured there),
/// with the company checked before and after each batch: a denied read or an owner Counterparty does not present leaves only the
/// owner's kind and id (never a guessed name); a failing read is Unavailable. Another group company as owner is shown by kind and id.
/// </summary>
internal sealed class ReportingInventoryReadyStockSourceV1(IServiceProvider services, ICompanyContext company, ICurrentUser user,
    ILogger<ReportingInventoryReadyStockSourceV1>? logger = null)
    : IReportingReadyStockSourceV1
{
    /// <summary>The Counterparty display read's own batch bound.</summary>
    internal const int PartyBatchSize = 100;

    /// <summary>Inventory's wire owner kind of a customer / fason / emanet owner (<c>StockPartyKind.Counterparty</c>).</summary>
    private const string CounterpartyOwner = "Counterparty";

    public async Task<ReportingReadyStockSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        if (services.GetService(typeof(IInventoryReadyStockReportReadPortV1)) is not IInventoryReadyStockReportReadPortV1 owner)
            return Empty(ReportingSourceOutcomeV1.NotConnected, companyId);
        var answer = await owner.ReadAsync(companyId, cancellationToken);
        if (!company.IsResolved || company.CompanyId != companyId) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (answer.Outcome)
        {
            case InventoryReadyStockReportOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case InventoryReadyStockReportOutcomeV1.TooManyLabels when answer.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], null, [], [], null, [], true);
            case InventoryReadyStockReportOutcomeV1.Found when answer.CompanyId == companyId && answer.Totals is not null
                && answer.BaseUnitLabels is not null && answer.BaseUnitTotals is not null
                && answer.ThirdPartyTotals is not null && answer.ThirdPartyBaseUnitTotals is not null
                && answer.Labels.All(label => label.Position.CompanyId == companyId)
                && answer.BaseUnitLabels.All(label => label.CompanyId == companyId):
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        // URT-D22: customer goods held for a sales order are a broken stored record. The report lists them with their free quantity
        // not calculable (never a 503 for everyone); the record is logged for the owner to correct (ids only, no personal data).
        var salesOnThirdParty = answer.Labels.Where(label => label.Ownership != InventoryReadyStockOwnershipsV1.Own
                && label.Allocations.Any(allocation => allocation.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine))
            .Select(label => label.Position.LabelId)
            .Concat(answer.BaseUnitLabels.Where(label => label.Ownership != InventoryReadyStockOwnershipsV1.Own
                    && label.Allocations.Any(allocation => allocation.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine))
                .Select(label => label.LabelId))
            .ToArray();
        if (salesOnThirdParty.Length > 0)
            logger?.LogWarning("Ready stock: {Count} third-party label(s) of company {CompanyId} hold a sales order allocation (URT-D22); "
                + "their free quantity is reported as not calculable. Labels: {LabelIds}", salesOnThirdParty.Length, companyId,
                string.Join(",", salesOnThirdParty.Take(20).Select(id => id.ToString("D"))));

        // AG-038: the Counterparty owners as Counterparty presents them now (both code and name, or neither).
        const string counterparty = CounterpartyOwner;
        var partyIds = answer.Labels.Where(label => label.Position.OwnerKind == counterparty).Select(label => label.Position.OwnerId)
            .Concat(answer.BaseUnitLabels.Where(label => label.OwnerKind == counterparty).Select(label => label.OwnerId))
            .Where(id => id != Guid.Empty).Distinct().ToArray();
        var names = new Dictionary<Guid, CounterpartyPartyDisplayV1>();
        if (partyIds.Length > 0 && user.IsAuthenticated && !string.IsNullOrWhiteSpace(user.UserId)
            && services.GetService(typeof(ICounterpartyPartyDisplayBatchReadServiceV1)) is ICounterpartyPartyDisplayBatchReadServiceV1 parties)
        {
            foreach (var batch in partyIds.Chunk(PartyBatchSize))
            {
                var display = await parties.ReadAuthorizedAsync(new CounterpartyPartyDisplayBatchReadRequestV1(companyId, user.UserId, batch),
                    cancellationToken);
                if (!company.IsResolved || company.CompanyId != companyId) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
                // The actor may not read parties: the owners stay kind and id only (the stock itself is the screen's read).
                if (display.Outcome == CounterpartyPartyDisplayBatchReadOutcomeV1.Denied)
                {
                    names.Clear();
                    break;
                }

                if (display.Outcome != CounterpartyPartyDisplayBatchReadOutcomeV1.Found || display.Items is null
                    || display.Items.Any(item => item is null || !batch.Contains(item.PartyId) || string.IsNullOrWhiteSpace(item.Code)
                        || string.IsNullOrWhiteSpace(item.LegalName) || !names.TryAdd(item.PartyId, item)))
                    return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
            }
        }

        string? Code(string kind, Guid id) => kind == counterparty && names.TryGetValue(id, out var party) ? party.Code : null;
        string? Name(string kind, Guid id) => kind == counterparty && names.TryGetValue(id, out var party) ? party.LegalName : null;
        var totals = answer.Totals!;
        return new(ReportingSourceOutcomeV1.Found, companyId, answer.Labels.Select(label => new ReportingReadyStockSourceLabelV1(
                label.Position.LabelId, label.Position.LabelCode, label.Position.ProductId, label.Position.LocationId, label.Position.PhysicalKg,
                label.Position.BlockedPhysicalKg, label.Position.ActiveAllocationKg, label.Position.AvailableKg, label.PieceState,
                label.PhysicalPieces, label.BlockedPieces, label.AllocatedPieces, label.AvailablePieces,
                label.Allocations.Select(allocation => new ReportingReadyStockSourceAllocationV1(allocation.AllocationId, allocation.RemainingKg,
                    allocation.RemainingPieces, allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId)).ToArray(),
                label.Position.OwnerKind, label.Position.OwnerId, label.Ownership, Code(label.Position.OwnerKind, label.Position.OwnerId),
                Name(label.Position.OwnerKind, label.Position.OwnerId)))
            .ToArray(),
            Totals(totals),
            answer.BaseUnitLabels.Select(label => new ReportingReadyStockSourceBaseUnitLabelV1(label.LabelId, label.LabelCode, label.ProductId,
                label.LocationId, label.UnitId, label.UnitCode, label.Physical, label.Blocked, label.Allocated, label.Available,
                label.Allocations.Select(allocation => new ReportingReadyStockSourceBaseUnitAllocationV1(allocation.AllocationId,
                    allocation.RemainingQuantity, allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId)).ToArray(),
                label.OwnerKind, label.OwnerId, label.Ownership, Code(label.OwnerKind, label.OwnerId), Name(label.OwnerKind, label.OwnerId))).ToArray(),
            UnitTotals(answer.BaseUnitTotals),
            Totals(answer.ThirdPartyTotals!),
            UnitTotals(answer.ThirdPartyBaseUnitTotals),
            false);
    }

    private static ReportingReadyStockTotalsV1 Totals(InventoryReadyStockTotalsV1 totals) =>
        new(totals.PhysicalKg, totals.BlockedKg, totals.AllocatedKg, totals.AvailableKg, totals.PieceTrackedLabels,
            totals.PieceIncompleteLabels, totals.PhysicalPieces, totals.BlockedPieces, totals.AllocatedPieces, totals.AvailablePieces);

    private static ReportingReadyStockBaseUnitTotalsV1[] UnitTotals(IReadOnlyList<InventoryReadyStockBaseUnitTotalsV1> units) =>
        units.Select(unit => new ReportingReadyStockBaseUnitTotalsV1(unit.UnitId, unit.UnitCode, unit.Labels, unit.Physical,
            unit.Blocked, unit.Allocated, unit.Available)).ToArray();

    private static ReportingReadyStockSourceV1 Empty(ReportingSourceOutcomeV1 outcome, Guid companyId) =>
        new(outcome, companyId, [], null, [], [], null, [], false);
}

/// <summary>
/// YOL-D143 / S-22 (H-8, E-31): "Sevkiyat raporu". Sales answers every open order line with its own API-41 open-order computation
/// (ordered = accepted, shipped, remaining; unmeasured lines with their reason); the allocation owner (Inventory, through the
/// Sales-declared <see cref="ISalesOrderAllocationReadPortV3"/>) answers the active physical allocations of each order line in their
/// own unit, each unit named by Settings
/// (<see cref="ISettingsUnitIdentityCatalogV1"/>); Counterparty names the customers (its authorized display read, under the actor's
/// party read). Neither owner reads the other's tables; the join is here, by order and line. The company is checked before and after
/// every owner call (a change is Denied). S17: "Hazır
/// miktar tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." — an order with piece or metre
/// allocations is answered in those units beside its kilograms, never converted or added. An order the allocation owner refuses, or
/// whose unit Settings does not know, leaves only that order's lines "Unreadable" — never zero. Any other malformed answer, an
/// answer for another company or order, or a failing unit catalogue is Unavailable; more lines than Sales reads in one run is
/// TooManyLines (refused, never cut). A host without an owner port or the unit catalogue answers NotConnected. The shared rules are
/// <see cref="SalesOrderReadyAllocationV1"/>, which the order's own shipment status uses too.
/// </summary>
internal sealed class ReportingSalesShipmentSourceV1(IServiceProvider services, ICompanyContext company, ICurrentUser user)
    : IReportingShipmentSourceV1
{
    /// <summary>The Counterparty display read's own batch bound.</summary>
    internal const int PartyBatchSize = 100;

    public async Task<ReportingShipmentSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        if (services.GetService(typeof(ISalesShipmentReportReadPortV1)) is not ISalesShipmentReportReadPortV1 sales
            || services.GetService(typeof(ISalesOrderAllocationReadPortV3)) is not ISalesOrderAllocationReadPortV3 allocations
            || services.GetService(typeof(ISettingsUnitIdentityCatalogV1)) is not ISettingsUnitIdentityCatalogV1 units
            || services.GetService(typeof(ICounterpartyPartyDisplayBatchReadServiceV1)) is not ICounterpartyPartyDisplayBatchReadServiceV1 parties)
            return Empty(ReportingSourceOutcomeV1.NotConnected, companyId);
        var actor = user.UserId;
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(actor)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);

        var answer = await sales.ReadAsync(companyId, cancellationToken);
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (answer.Outcome)
        {
            case SalesShipmentReportOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case SalesShipmentReportOutcomeV1.TooManyLines or SalesShipmentReportOutcomeV1.TooManyOrders when answer.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], true);
            case SalesShipmentReportOutcomeV1.Found when answer.CompanyId == companyId && answer.Groups is not null
                && answer.Groups.Sum(group => (group?.Lines?.Count ?? 0) + (group?.Unmeasured?.Count ?? 0)) <= SalesShipmentReportRulesV1.MaximumLines:
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        if (answer.Groups.Any(group => group is null || group.Lines is null || group.Unmeasured is null || group.PartyId == Guid.Empty
                || group.Lines.Any(line => line is null) || group.Unmeasured.Any(line => line is null)))
            return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);

        // The customers as Counterparty presents them now (the actor's party read is measured there, before and after).
        var names = new Dictionary<Guid, CounterpartyPartyDisplayV1>();
        foreach (var batch in answer.Groups.Select(group => group.PartyId).Distinct().Chunk(PartyBatchSize))
        {
            var display = await parties.ReadAuthorizedAsync(new CounterpartyPartyDisplayBatchReadRequestV1(companyId, actor, batch), cancellationToken);
            if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            if (display.Outcome == CounterpartyPartyDisplayBatchReadOutcomeV1.Denied) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            if (display.Outcome != CounterpartyPartyDisplayBatchReadOutcomeV1.Found || display.Items is null || display.Items.Count != batch.Length
                || display.Items.Any(item => item is null || !batch.Contains(item.PartyId) || !names.TryAdd(item.PartyId, item)))
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        // The active physical allocations of each listed order, per line and unit (one owner read per order, as the order screen
        // reads it), each unit named by Settings.
        var listed = answer.Groups.SelectMany(group => group.Lines.Select(line => (line.OrderId, line.LineId))
            .Concat(group.Unmeasured.Select(line => (line.OrderId, line.LineId)))).ToArray();
        var ready = new Dictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<SalesOrderReadyQuantityV1>>?>();
        foreach (var orderId in listed.Select(line => line.OrderId).Distinct())
        {
            SalesOrderAllocationReadAnswerV3 held;
            try
            {
                held = await allocations.ReadOrderAllocationsAsync(orderId, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // The owner cannot state this order's allocations per line and unit: unknown, not zero.
                if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
                ready[orderId] = null;
                continue;
            }

            if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            // The order screen's shipment status validates the same answer with the same shared rule.
            if (SalesOrderReadyAllocationV1.Validate(held, companyId, orderId) is not { } lines)
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
            try
            {
                // Null: Settings does not know one of the units — that order's lines are Unreadable (never a guessed code).
                ready[orderId] = await SalesOrderReadyAllocationV1.NameAsync(lines, units, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
            }
        }

        var rows = new List<ReportingShipmentSourceLineV1>(listed.Length);
        foreach (var group in answer.Groups)
        {
            var customer = names[group.PartyId];
            foreach (var line in group.Lines)
            {
                var (state, quantities) = Ready(ready[line.OrderId], line.LineId);
                rows.Add(new(line.OrderId, line.DocumentNo, line.BusinessDate, line.RequestedDeliveryDate, group.PartyId, group.CompanyAccountId,
                    customer.Code, customer.LegalName, line.LineId, line.LineNo, group.ProductId, group.ProductCode, group.ProductName,
                    group.UnitCode, Measured, line.ApprovedQuantity, line.ShippedQuantity, line.RemainingQuantity, line.AwaitingAcceptanceQuantity,
                    line.CompletedWithinTolerance, state, quantities));
            }

            foreach (var line in group.Unmeasured)
            {
                var (state, quantities) = Ready(ready[line.OrderId], line.LineId);
                rows.Add(new(line.OrderId, line.DocumentNo, null, null, group.PartyId, group.CompanyAccountId, customer.Code,
                    customer.LegalName, line.LineId, line.LineNo, group.ProductId, group.ProductCode, group.ProductName, group.UnitCode,
                    line.Reason.ToString(), null, null, null, null, false, state, quantities));
            }
        }

        return new(ReportingSourceOutcomeV1.Found, companyId, rows, false);
    }

    private const string Measured = "Measured";

    private static (string State, IReadOnlyList<ReportingShipmentReadyQuantityV1>? Ready) Ready(
        IReadOnlyDictionary<Guid, IReadOnlyList<SalesOrderReadyQuantityV1>>? order, Guid lineId)
    {
        var (state, quantities) = SalesOrderReadyAllocationV1.Line(order, lineId);
        return (state, quantities?.Select(quantity => new ReportingShipmentReadyQuantityV1(quantity.UnitCode, quantity.IsKilogram,
            quantity.Quantity, quantity.Count)).ToArray());
    }

    private bool Current(Guid companyId) => company.IsResolved && company.CompanyId == companyId;

    private static ReportingShipmentSourceV1 Empty(ReportingSourceOutcomeV1 outcome, Guid companyId) => new(outcome, companyId, [], false);
}

/// <summary>
/// YOL-D143 / S-22 (E-31): "İrsaliye satış/alış/fark". Logistics answers the issued sales dispatch-note lines (approved, not
/// cancelled notes) whose approval time falls in the period; Purchasing answers the goods receipt shares by their receipt time
/// and the receipt corrections recorded in the period; #1189
/// 7874171352: Logistics also answers its approved customer returns by their approval time and Purchasing its recorded supplier
/// returns by their recording time (each in its own unit; a supplier return without a quantity in its line's unit carries its
/// recorded kilograms instead, decision); Settings
/// names each unit (code) — the KG, Adet and Metre identities always, any other recorded unit as itself. The business period is the
/// Europe/Istanbul days [from, to]: the owners are asked for the instants from the first day's local midnight to the midnight after
/// the last day, and each fact carries its own business day. Neither owner reads the other's tables; nothing is converted or summed
/// here (the report centre sums per unit). The company is checked before and after every owner call (a change is Denied); an owner
/// answer for another company, an unknown unit or a failure is Unavailable; more facts than an owner reads in one run is
/// TooManyLines (refused, never cut). A host without an owner port answers NotConnected.
/// </summary>
internal sealed class ReportingLogisticsPurchasingDispatchSourceV1(IServiceProvider services, ICompanyContext company) : IReportingDispatchDifferenceSourceV1
{
    internal const string BusinessTimeZoneId = "Europe/Istanbul";
    private const string NumberFormat = "0.############################";

    public async Task<ReportingDispatchDifferenceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        if (services.GetService(typeof(ILogisticsDispatchPeriodQuantityReadPortV1)) is not ILogisticsDispatchPeriodQuantityReadPortV1 dispatches
            || services.GetService(typeof(IPurchaseGoodsReceiptPeriodQuantityReadPortV1)) is not IPurchaseGoodsReceiptPeriodQuantityReadPortV1 receipts
            || services.GetService(typeof(ISettingsUnitIdentityCatalogV1)) is not ISettingsUnitIdentityCatalogV1 catalog)
            return Empty(ReportingSourceOutcomeV1.NotConnected, companyId);
        if (to < from || !TimeZoneInfo.TryFindSystemTimeZoneById(BusinessTimeZoneId, out var zone))
            return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        var fromUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
        var toUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);

        var sales = await dispatches.ReadAsync(companyId, fromUtc, toUtc, cancellationToken);
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (sales.Outcome)
        {
            case LogisticsDispatchPeriodQuantityOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines when sales.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], [], true);
            case LogisticsDispatchPeriodQuantityOutcomeV1.Found when sales.CompanyId == companyId && sales.Lines is not null
                && sales.Lines.All(line => line is not null && line.ApprovedAtUtc >= fromUtc && line.ApprovedAtUtc < toUtc):
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        var purchases = await receipts.ReadAsync(companyId, fromUtc, toUtc, cancellationToken);
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (purchases.Outcome)
        {
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines when purchases.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], [], true);
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found when purchases.CompanyId == companyId && purchases.Lines is not null
                && purchases.Lines.All(line => line is not null && line.OccurredAtUtc >= fromUtc && line.OccurredAtUtc < toUtc):
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        var customerReturns = await dispatches.ReadApprovedCustomerReturnsAsync(companyId, fromUtc, toUtc, cancellationToken);
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (customerReturns.Outcome)
        {
            case LogisticsDispatchPeriodQuantityOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines when customerReturns.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], [], true);
            case LogisticsDispatchPeriodQuantityOutcomeV1.Found when customerReturns.CompanyId == companyId && customerReturns.Lines is not null
                && customerReturns.Lines.All(line => line is not null && line.ApprovedAtUtc >= fromUtc && line.ApprovedAtUtc < toUtc):
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        var supplierReturns = await receipts.ReadRecordedSupplierReturnsAsync(companyId, fromUtc, toUtc, cancellationToken);
        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        switch (supplierReturns.Outcome)
        {
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied:
                return Empty(ReportingSourceOutcomeV1.Denied, companyId);
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines when supplierReturns.CompanyId == companyId:
                return new(ReportingSourceOutcomeV1.Found, companyId, [], [], true);
            case PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found when supplierReturns.CompanyId == companyId && supplierReturns.Lines is not null
                && supplierReturns.Lines.All(line => line is not null && line.RecordedAtUtc >= fromUtc && line.RecordedAtUtc < toUtc):
                break;
            default:
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
        }

        var facts = new List<ReportingDispatchDifferenceFactV1>(sales.Lines.Count + purchases.Lines.Count + customerReturns.Lines.Count
            + supplierReturns.Lines.Count);
        facts.AddRange(sales.Lines.Select(line => new ReportingDispatchDifferenceFactV1("Sales", line.DispatchNoteId, line.LineNo,
            ReportingServiceDay(line.ApprovedAtUtc, zone), line.UnitId, Text(line.Quantity), line.QuantityKg is { } kg ? Text(kg) : null)));
        foreach (var line in purchases.Lines)
        {
            var side = line.Kind switch
            {
                PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted => "PurchaseAccepted",
                PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected => "PurchaseCorrected",
                _ => null,
            };
            if (side is null) return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
            facts.Add(new ReportingDispatchDifferenceFactV1(side, line.FactId, 1, ReportingServiceDay(line.OccurredAtUtc, zone), line.UnitId,
                Text(line.Quantity), line.QuantityKg is { } kg ? Text(kg) : null));
        }

        facts.AddRange(customerReturns.Lines.Select(line => new ReportingDispatchDifferenceFactV1("CustomerReturn", line.CustomerReturnId, 1,
            ReportingServiceDay(line.ApprovedAtUtc, zone), line.UnitId, Text(line.Quantity), null)));
        facts.AddRange(supplierReturns.Lines.Select(line => new ReportingDispatchDifferenceFactV1("SupplierReturn", line.ReturnId, 1,
            ReportingServiceDay(line.RecordedAtUtc, zone), line.UnitId, line.Quantity is { } quantity ? Text(quantity) : null,
            // decision: a return without a quantity in its line's unit is shown by its recorded kilograms (never converted).
            line.Quantity is null ? Text(line.QuantityKg) : null)));

        // The named units always, then every other unit a fact was recorded in; Settings names each (an unknown unit fails closed).
        var named = new Dictionary<Guid, string>
        {
            [SettingsUnitIdentitiesV1.Kilogram] = "Kilogram", [SettingsUnitIdentitiesV1.Piece] = "Piece", [SettingsUnitIdentitiesV1.Metre] = "Metre",
        };
        var unitIds = named.Keys.Concat(facts.Select(fact => fact.UnitId).Distinct().Where(unitId => !named.ContainsKey(unitId))).ToArray();
        var units = new List<ReportingDispatchDifferenceUnitV1>(unitIds.Length);
        foreach (var unitId in unitIds)
        {
            var identity = await catalog.ReadAsync(unitId, cancellationToken);
            if (identity is null || identity.UnitId != unitId || string.IsNullOrWhiteSpace(identity.Code))
                return Empty(ReportingSourceOutcomeV1.Unavailable, companyId);
            units.Add(new ReportingDispatchDifferenceUnitV1(unitId, identity.Code, named.TryGetValue(unitId, out var kind) ? kind : "Other"));
        }

        if (!Current(companyId)) return Empty(ReportingSourceOutcomeV1.Denied, companyId);
        return new(ReportingSourceOutcomeV1.Found, companyId, units, facts, false);
    }

    private static DateOnly ReportingServiceDay(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static string Text(decimal value) => value.ToString(NumberFormat, System.Globalization.CultureInfo.InvariantCulture);

    private bool Current(Guid companyId) => company.IsResolved && company.CompanyId == companyId;

    private static ReportingDispatchDifferenceSourceV1 Empty(ReportingSourceOutcomeV1 outcome, Guid companyId) => new(outcome, companyId, [], [], false);
}

public static class ReportingRuntimeServiceCollectionExtensions
{
    /// <summary>
    /// WP14: the report centre with its connected owner sources: stock aging and recall (Inventory), mizan (Accounting),
    /// receivable/payable aging (Finance), OTIF (Sales Ã— Logistics), the intercompany dump (Counterparty links Ã— Finance), the
    /// customer returns (Sales, KLN-D126), the party balance list (Counterparty accounts Ã— Finance, YOL-D143), the ready stock
    /// (Inventory, YOL-D144), the shipment report (Sales x Inventory allocations x Counterparty names, YOL-D143) and the dispatch
    /// sales/purchase/difference matrix (Logistics dispatch notes and customer returns x Purchasing goods receipts and supplier
    /// returns x Settings units, YOL-D143).
    /// </summary>
    public static IServiceCollection AddReportingRuntimeV1(this IServiceCollection services)
    {
        services.AddScoped<IReportingStockAgingSourceV1, ReportingInventoryStockAgingSourceV1>();
        services.AddScoped<IReportingRecallSourceV1, ReportingInventoryRecallSourceV1>();
        services.AddScoped<IReportingTrialBalanceSourceV1, ReportingAccountingTrialBalanceSourceV1>();
        services.AddScoped<IReportingPartyAgingSourceV1, ReportingFinancePartyAgingSourceV1>();
        services.AddScoped<IReportingOtifSourceV1, ReportingSalesLogisticsOtifSourceV1>();
        services.AddScoped<IReportingIntercompanySourceV1, ReportingCounterpartyFinanceIntercompanySourceV1>();
        services.AddScoped<IReportingCustomerReturnSourceV1, ReportingSalesCustomerReturnSourceV1>();
        services.AddScoped<IReportingPartyBalanceSourceV1, ReportingCounterpartyFinancePartyBalanceSourceV1>();
        services.AddScoped<IReportingReadyStockSourceV1, ReportingInventoryReadyStockSourceV1>();
        services.AddScoped<IReportingShipmentSourceV1, ReportingSalesShipmentSourceV1>();
        services.AddScoped<IReportingDispatchDifferenceSourceV1, ReportingLogisticsPurchasingDispatchSourceV1>();
        return services;
    }
}
