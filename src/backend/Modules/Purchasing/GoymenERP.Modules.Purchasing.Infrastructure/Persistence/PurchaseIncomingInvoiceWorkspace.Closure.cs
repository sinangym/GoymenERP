using System.Globalization;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseIncomingInvoiceWorkspace
{
    /// <summary>
    /// ALS-D157: the returns the closing command would take for this invoice, by the same sources. Advisory: the command reads them again
    /// under the orders' locks. A return that is used up, or whose goods another invoice billed, is not offered; one of an order the person
    /// does not see is not named (ROL-D60).
    /// </summary>
    public async Task<PurchaseInvoiceClosureOptionPageV1> ClosureOptionsAsync(Guid invoiceId, int pageIndex, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken); ValidatePage(pageIndex);
        await RequireVisibleInvoiceAsync(scope, invoiceId, cancellationToken);
        return await records.ReadVisibleAsync(scope.CompanyId, scope.Actor, visibility => ClosureOptionsAsync(scope, invoiceId, pageIndex, visibility, cancellationToken), cancellationToken);
    }

    private async Task<PurchaseInvoiceClosureOptionPageV1> ClosureOptionsAsync((Guid CompanyId, string Actor) scope, Guid invoiceId, int pageIndex,
        RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        var snapshot = await workflow.ReadAsync(invoiceId, cancellationToken); await FenceAsync(scope, cancellationToken);
        if (snapshot.CompanyId != scope.CompanyId || snapshot.Id != invoiceId) throw Unavailable();
        var goods = snapshot.Lines.Where(line => line.ServiceTypeId is null && line.LinePurpose is not ("expense" or "service"))
            .Select(line => (line.ProductId, line.UnitId)).ToHashSet();
        // An invoice that waits for a corrected one may still close here, when the rest of its goods went back too.
        var waiting = snapshot.Status == PurchaseIncomingInvoiceStatus.AwaitingCorrection;
        if ((snapshot.Status != PurchaseIncomingInvoiceStatus.Recorded && !waiting) || goods.Count == 0) return Page(false, []);
        var products = goods.Select(item => item.ProductId).Distinct().ToArray();
        var rows = await GuardReadAsync(scope, () => (from step in context.ReceiptAdjustments.AsNoTracking()
            join accepted in context.Acceptances.AsNoTracking() on step.AcceptanceId equals accepted.AcceptanceId
            join order in context.Orders.AsNoTracking().VisibleTo(visibility) on step.OrderId equals order.Id
            join line in context.OrderLines.AsNoTracking() on new { step.OrderId, step.LineId } equals new { line.OrderId, line.LineId }
            where step.IsSupplierReturn && order.SupplierPartyId == snapshot.SupplierPartyId && order.CompanyAccountId == snapshot.CompanyAccountId
                && order.CurrencyId == snapshot.CurrencyId && products.Contains(line.ProductId)
            let undone = context.ReceiptAdjustments.Where(other => other.AcceptanceId == step.AcceptanceId).Sum(other => (decimal?)other.UndoQuantity) ?? 0m
            let billed = context.InvoiceReceiptBindings.Where(other => other.AcceptanceId == step.AcceptanceId).Sum(other => (decimal?)other.Quantity) ?? 0m
            where billed <= accepted.Quantity - undone
            orderby step.RecordedAtUtc, step.AdjustmentId
            select new { step.CompanyId, step.OrderId, order.DocumentNumber, line.LineNo, step.AcceptanceId, AcceptedAtUtc = accepted.RecordedAtUtc,
                step.AdjustmentId, ReturnedAtUtc = step.RecordedAtUtc, line.ProductId, line.UnitId, step.UndoQuantity }).ToArrayAsync(cancellationToken), cancellationToken);
        if (rows.Any(row => row.CompanyId != scope.CompanyId)) throw Unavailable();
        rows = [.. rows.Where(row => goods.Contains((row.ProductId, row.UnitId)))];
        var receipts = rows.Select(row => row.AcceptanceId).Distinct().ToArray();
        var sources = (await GuardReadAsync(scope, () => PurchaseReturnedGoodsSource.ReadAsync(context, receipts, cancellationToken), cancellationToken))
            .ToDictionary(item => item.ReturnId, item => item.Uninvoiced);
        var uses = await GuardReadAsync(scope, () => PurchaseInvoiceClosureUses.ReadAsync(context, scope.CompanyId, [snapshot.SupplierPartyId], cancellationToken), cancellationToken);
        await FenceAsync(scope, cancellationToken);
        var open = rows.Select(row => (Row: row, Open: sources.GetValueOrDefault(row.AdjustmentId) is { } uninvoiced
                ? uninvoiced - PurchaseInvoiceClosureUses.Taken(uses, row.AdjustmentId, waiting ? snapshot.Id : null) : (decimal?)null))
            .Where(item => item.Open is null or > 0m).Skip(pageIndex * PageSize).Take(PageSize + 1).ToArray();
        return Page(open.Length > PageSize, [.. open.Take(PageSize).Select(item => new PurchaseInvoiceClosureOptionV1(item.Row.OrderId, item.Row.DocumentNumber,
            item.Row.LineNo, item.Row.AcceptanceId, item.Row.AcceptedAtUtc, item.Row.AdjustmentId, item.Row.ReturnedAtUtc, item.Row.ProductId, item.Row.UnitId,
            PurchaseAcceptanceParticipantContractV1.FormatQuantity(item.Open ?? item.Row.UndoQuantity),
            item.Open is null ? PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown : null))]);

        PurchaseInvoiceClosureOptionPageV1 Page(bool hasNext, IReadOnlyList<PurchaseInvoiceClosureOptionV1> items) =>
            new(invoiceId, snapshot.Version.ToString(CultureInfo.InvariantCulture), pageIndex, hasNext, items);
    }
}
