using System.Globalization;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Domain.Quantities;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): a service (HZM) order line needs no dispatch note — after
/// the order's approval it is invoiced directly, with the quantity the user chooses:
/// <list type="number">
/// <item>its due date and rate day are the invoice preparation day (the server's business day of the create), SAT-D54/D170 unchanged;</item>
/// <item>the quantity is at most ordered (in the revision the invoice's price basis uses, never an unapproved or rejected
/// quantity) − cancelled − closed − already on active invoices (else 409
/// <c>service_line_over_invoiced</c>, not recorded);</item>
/// <item>it may share an invoice with the customer's shipment shares under the SAT-D101 key (on a foreign-currency invoice only with
/// shares shipped on the preparation day);</item>
/// <item>an order close or cancel keeps the invoiced part and closes only the rest (the store records it);</item>
/// <item>a rejected or cancelled invoice releases the quantity like a shipment share.</item>
/// </list>
/// </summary>
public sealed partial class SalesInvoiceService
{
    private static void ValidateServiceLines(IReadOnlyList<SalesInvoiceServiceLineRequest>? lines, List<SalesDraftFieldError> errors)
    {
        if (lines is null)
        {
            return;
        }

        var seen = new HashSet<(Guid, Guid)>();
        for (var index = 0; index < lines.Count; index++)
        {
            var field = string.Create(CultureInfo.InvariantCulture, $"serviceLines[{index}]");
            if (lines[index] is not { } line || line.SalesOrderId == Guid.Empty || line.SalesOrderLineId == Guid.Empty
                || !seen.Add((line.SalesOrderId, line.SalesOrderLineId)))
            {
                errors.Add(new(field + ".salesOrderLineId", "invalid"));
                continue;
            }

            if (ParseServiceQuantity(line.Quantity) is null)
            {
                errors.Add(new(field + ".quantity", "invalid"));
            }
        }
    }

    /// <summary>Plain exact decimal text, positive, at most the kg scale (3 decimals); the unit's own scale is checked on the line.</summary>
    private static decimal? ParseServiceQuantity(string? text) =>
        text is { Length: > 0 and <= 32 } && SalesLinePriceCalculator.TryParseExact(text, out var value) && value > 0m
        && decimal.Round(value, Quantity<SalesQuantityRefusals>.AllowedScale(QuantityUnit.Kilogram)) == value
            ? value
            : null;

    private async Task<IReadOnlyList<PreparedServiceLine>> PrepareServiceLinesAsync(Scope scope, Guid companyAccountId,
        IReadOnlyList<SalesInvoiceServiceLineRequest> requests, DateOnly preparationDay, List<SalesDraftFieldError> reasons,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var serviceOrders = new Dictionary<Guid, SalesOrderDraft?>();
        foreach (var orderId in requests.Select(item => item.SalesOrderId).Distinct())
        {
            var order = await StoreAsync(scope, () => orders.FindDraftAsync(orderId, cancellationToken), cancellationToken);
            serviceOrders[orderId] = order is not null && order.CompanyId == scope.CompanyId
                ? await VisibleOrderAsync(scope, order, cancellationToken)
                : null;
        }

        var invoicedByLine = await StoreAsync(scope,
            () => invoices.FindActiveServiceInvoicedQuantitiesAsync([.. requests.Select(item => item.SalesOrderLineId)], cancellationToken),
            cancellationToken);

        var prepared = new List<PreparedServiceLine>(requests.Count);
        var overInvoiced = new List<SalesDraftFieldError>();
        for (var index = 0; index < requests.Count; index++)
        {
            var field = string.Create(CultureInfo.InvariantCulture, $"serviceLines[{index}]");
            var request = requests[index];
            // Review A P1-2: a subcontract (fason, SAT-D175) order is invoiced only through the subcontract invoice path (LOJ-D12:
            // after the delivery weighing, its own lines); its service lines are never invoiced here.
            if (serviceOrders[request.SalesOrderId] is not { IsSubcontractService: false } order)
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.ServiceLineNotInvoiceable));
                continue;
            }

            if (GateReason(order) is { } gateReason)
            {
                reasons.Add(new(field, gateReason));
                continue;
            }

            var basis = Basis(order);
            if (basis.CompanyAccountId != companyAccountId)
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.CustomerMismatch));
                continue;
            }

            var current = order.Lines.FirstOrDefault(line => line.Id == request.SalesOrderLineId);
            if (current is null || !basis.Lines.TryGetValue(current.Id, out var line) || line.OrderUnitId != current.OrderUnit.UnitId
                || order.ServiceLineInvoiceCap(current.Id, line.Quantity) is not { } cap)
            {
                reasons.Add(new(field, SalesInvoiceReasonCodesV1.ServiceLineNotInvoiceable));
                continue;
            }

            var quantity = ParseServiceQuantity(request.Quantity)!.Value;
            if (decimal.Round(quantity, Math.Min(current.OrderUnit.Scale, Quantity<SalesQuantityRefusals>.AllowedScale(current.Quantity.Unit))) != quantity)
            {
                throw new SalesDraftServiceException(400, "validation_failed", [new(field + ".quantity", "invalid")]);
            }

            var previously = invoicedByLine.TryGetValue(current.Id, out var held) ? held : 0m;
            if (quantity > cap - previously)
            {
                overInvoiced.Add(new(field + ".quantity", SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced));
                continue;
            }

            var before = reasons.Count;
            var dueDates = AddLineWaits(field, basis, line, order, preparationDay, reasons);
            if (reasons.Count == before)
            {
                prepared.Add(new PreparedServiceLine(field, order, current.Id, basis, line, quantity, previously, cap, dueDates));
            }
        }

        if (overInvoiced.Count > 0)
        {
            throw new SalesDraftServiceException(409, SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced, overInvoiced);
        }

        return prepared;
    }

    private static SalesInvoiceShareInput ServiceInput(PreparedServiceLine item, DateOnly preparationDay) =>
        SalesInvoiceShareInput.ServiceLine(Guid.NewGuid(), preparationDay, item.Order.Id, item.LineId, item.Basis.Revision,
            item.Line.ProductId, item.Line.OrderUnitId, item.Line.IsKilogram, item.Quantity,
            (item.Quantity / 1.000000000000000000000000000m).ToString(CultureInfo.InvariantCulture), item.Line.Commercial, item.Line.Tax!);

    public async Task<SalesInvoiceServiceLineCandidatesResponse> GetServiceLineCandidatesAsync(Guid companyAccountId, string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (companyAccountId == Guid.Empty)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("companyAccountId", "required")]);
        }

        if (cursor is { Length: 0 or > MaximumCursorLength })
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("cursor", "invalid")]);
        }

        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var page = await StoreAsync(scope,
            () => orders.ListServiceLineOrdersAsync(companyAccountId, SalesInvoiceApiV1.MaximumServiceLineCandidateOrders, cursor,
                visibility, cancellationToken),
            cancellationToken, ReadPermission);
        await RequireSameVisibilityAsync(scope, visibility, cancellationToken);
        var candidates = page.Items.Where(order => order.CompanyId == scope.CompanyId && !order.IsSubcontractService
            && GateReason(order) is null && Basis(order).CompanyAccountId == companyAccountId).ToList();
        var lineIds = candidates.SelectMany(order => order.ServiceLines.Select(line => line.Id)).ToList();
        var invoicedByLine = lineIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await StoreAsync(scope, () => invoices.FindActiveServiceInvoicedQuantitiesAsync(lineIds, cancellationToken),
                cancellationToken, ReadPermission);
        var items = new List<SalesInvoiceServiceLineCandidateView>();
        foreach (var order in candidates)
        {
            var basis = Basis(order);
            foreach (var line in order.ServiceLines.OrderBy(line => line.LineNo))
            {
                if (!basis.Lines.TryGetValue(line.Id, out var basisLine) || basisLine.OrderUnitId != line.OrderUnit.UnitId
                    || order.ServiceLineInvoiceCap(line.Id, basisLine.Quantity) is not { } cap)
                {
                    continue;
                }

                var invoicedQuantity = invoicedByLine.TryGetValue(line.Id, out var held) ? held : 0m;
                var remaining = cap - invoicedQuantity;
                if (remaining <= 0m)
                {
                    continue;
                }

                items.Add(new SalesInvoiceServiceLineCandidateView(order.Id, order.DocumentNo, line.Id, line.LineNo,
                    line.Product.ProductId, line.Product.Code, line.Product.Name, line.OrderUnit.UnitId, line.OrderUnit.UnitCode,
                    QuantityText(basisLine.Quantity), QuantityText(invoicedQuantity), QuantityText(remaining)));
            }
        }

        await RequireStillAsync(scope, ReadPermission, cancellationToken);
        return new SalesInvoiceServiceLineCandidatesResponse(items, page.NextCursor);
    }

    private static string QuantityText(decimal value) => (value / 1.000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    private sealed record PreparedServiceLine(string Field, SalesOrderDraft Order, Guid LineId, InvoiceBasis Basis, BasisLine Line,
        decimal Quantity, decimal PreviouslyInvoiced, decimal Cap, IReadOnlyList<SalesDueDate> DueDates);
}
