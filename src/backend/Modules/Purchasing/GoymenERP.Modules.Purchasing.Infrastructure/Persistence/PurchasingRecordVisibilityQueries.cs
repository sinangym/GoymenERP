using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-006 / ROL-D60: the record separation as SQL conditions, applied before any page or count is taken. "All" adds no condition; an
/// own-only scope keeps the actor's records; anything else keeps nothing. The owners are those of <c>PurchasingRecordOwnersV1</c>.
/// </summary>
internal static class PurchasingRecordVisibilityQueries
{
    public static IQueryable<PurchaseOrderRow> VisibleTo(this IQueryable<PurchaseOrderRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId || row.CurrentPreparedBy == actorId);
    }

    public static IQueryable<PurchaseRequestRow> VisibleTo(this IQueryable<PurchaseRequestRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.CreatedBy == actorId);
    }

    /// <summary>
    /// An invoice is seen by whoever recorded it and by the owners of every order it bills (Q-14): accounting records, the
    /// representative follows. An invoice of several orders is seen whole. One that names no order yet is its recorder's.
    /// The recorder stands only in the first snapshot, and the orders of an invoice closed without a match only in its closure.
    /// </summary>
    public static IQueryable<PurchaseIncomingInvoiceRow> VisibleTo(this IQueryable<PurchaseIncomingInvoiceRow> rows, RecordVisibilityV1 visibility,
        PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        if (visibility.ActorId is not { } actorId) return rows.Where(_ => false);
        var recorder = PurchasingRecordGateV1.Property("recordedBy", actorId);
        var revisions = database.IncomingInvoiceRevisions.AsNoTracking();
        var orders = database.Orders.AsNoTracking().VisibleTo(visibility);
        var services = database.ServiceOrders.AsNoTracking().VisibleTo(visibility, database);
        var goods = database.InvoiceOrderBindings.AsNoTracking().Where(bound => orders.Any(order => order.Id == bound.OrderId));
        var receipts = database.InvoiceReceiptBindings.AsNoTracking().Where(bound => orders.Any(order => order.Id == bound.OrderId));
        var works = database.InvoiceServiceLineBindings.AsNoTracking().Where(bound => orders.Any(order => order.Id == bound.OrderId));
        var fason = database.ServiceInvoiceBindings.AsNoTracking().Where(bound => services.Any(order => order.OrderId == bound.OrderId));
        var costs = database.AdditionalCosts.AsNoTracking().Where(cost => orders.Any(order => order.Id == cost.OrderId)
            || services.Any(order => order.OrderId == cost.OrderId));
        var expenses = database.AdditionalCostInvoiceBindings.AsNoTracking().Where(bound => costs.Any(cost => cost.CostId == bound.CostId));
        var closures = revisions.Where(closed => (closed.Status == (int)PurchaseIncomingInvoiceStatus.Closed
                || closed.Status == (int)PurchaseIncomingInvoiceStatus.AwaitingCorrection)
            && orders.Any(order => closed.SnapshotJson.Contains("\"orderId\":\"" + order.Id.ToString() + "\"")));
        return rows.Where(row => revisions.Any(first => first.InvoiceId == row.InvoiceId && first.Version == 1 && first.SnapshotJson.Contains(recorder))
            || receipts.Any(bound => bound.InvoiceId == row.InvoiceId) || works.Any(bound => bound.InvoiceId == row.InvoiceId)
            || goods.Any(bound => bound.InvoiceId == row.InvoiceId) || fason.Any(bound => bound.InvoiceId == row.InvoiceId)
            || expenses.Any(bound => bound.InvoiceId == row.InvoiceId) || closures.Any(closed => closed.InvoiceId == row.InvoiceId));
    }

    /// <summary>A supplier return is seen by whoever recorded it and by the owners of its order (Q-14).</summary>
    public static IQueryable<PurchaseSupplierReturnRow> VisibleTo(this IQueryable<PurchaseSupplierReturnRow> rows, RecordVisibilityV1 visibility,
        PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        if (visibility.ActorId is not { } actorId) return rows.Where(_ => false);
        var orders = database.Orders.AsNoTracking().VisibleTo(visibility);
        return rows.Where(row => row.RequestedBy == actorId || orders.Any(order => order.Id == row.OrderId));
    }

    /// <summary>A supplier return invoice is seen by whoever prepared it and by the owners of the orders its returned goods came from (Q-14).</summary>
    public static IQueryable<PurchaseSupplierReturnInvoiceRow> VisibleTo(this IQueryable<PurchaseSupplierReturnInvoiceRow> rows, RecordVisibilityV1 visibility,
        PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        if (visibility.ActorId is not { } actorId) return rows.Where(_ => false);
        var orders = database.Orders.AsNoTracking().VisibleTo(visibility);
        var returns = database.SupplierReturns.AsNoTracking().Where(goods => orders.Any(order => order.Id == goods.OrderId));
        var shares = database.SupplierReturnInvoiceShares.AsNoTracking().Where(share => returns.Any(goods => goods.ReturnId == share.SupplierReturnId));
        return rows.Where(row => row.PreparedBy == actorId || shares.Any(share => share.ReturnInvoiceId == row.ReturnInvoiceId));
    }

    /// <summary>
    /// Who first prepared a service order and who prepared its current version stand in those two snapshots; the owners of a purchase order it
    /// belongs to see it too. The same rule as <see cref="PurchasingDocumentVisibilityStoreV1"/>: both gates answer alike.
    /// </summary>
    public static IQueryable<PurchaseServiceOrderRow> VisibleTo(this IQueryable<PurchaseServiceOrderRow> rows, RecordVisibilityV1 visibility,
        PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        if (visibility.ActorId is not { } actorId) return rows.Where(_ => false);
        var preparer = PurchasingRecordGateV1.Property("preparedBy", actorId);
        var revisions = database.ServiceOrderRevisions.AsNoTracking();
        var orders = database.Orders.AsNoTracking().VisibleTo(visibility);
        var members = database.OrderServiceMemberships.AsNoTracking()
            .Where(member => orders.Any(order => order.CompanyId == member.CompanyId && order.Id == member.OrderId));
        return rows.Where(row => revisions.Any(version => version.CompanyId == row.CompanyId && version.OrderId == row.OrderId
                && (version.Version == 1 || version.Version == row.Version) && version.SnapshotJson.Contains(preparer))
            || members.Any(member => member.CompanyId == row.CompanyId && member.ServiceOrderId == row.OrderId));
    }

    public static IQueryable<PurchaseInvoiceImportReservationRow> VisibleTo(this IQueryable<PurchaseInvoiceImportReservationRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.ActorId == actorId);
    }

    /// <summary>Who recorded a receipt without an order stands in its one accepted command.</summary>
    public static IQueryable<PurchaseUnorderedAcceptanceAttemptRow> VisibleTo(this IQueryable<PurchaseUnorderedAcceptanceAttemptRow> rows,
        RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.ActorId == actorId);
    }

    /// <summary>A service control is seen with the receipt it names, whoever decided it.</summary>
    public static IQueryable<PurchaseUnorderedServiceControlRow> VisibleTo(this IQueryable<PurchaseUnorderedServiceControlRow> rows,
        RecordVisibilityV1 visibility, PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        var receipts = database.UnorderedAcceptanceAttempts.AsNoTracking().VisibleTo(visibility);
        return rows.Where(row => receipts.Any(receipt => receipt.CompanyId == row.CompanyId && receipt.AcceptanceId == row.AcceptanceId));
    }

    /// <summary>A price review is seen with the receipt it names, whoever decided it.</summary>
    public static IQueryable<PurchaseUnorderedCommercialReviewRow> VisibleTo(this IQueryable<PurchaseUnorderedCommercialReviewRow> rows,
        RecordVisibilityV1 visibility, PurchasingDbContext database)
    {
        if (SeesAll(visibility)) return rows;
        var receipts = database.UnorderedAcceptanceAttempts.AsNoTracking().VisibleTo(visibility);
        return rows.Where(row => receipts.Any(receipt => receipt.CompanyId == row.CompanyId && receipt.AcceptanceId == row.AcceptanceId));
    }

    public static bool SeesAll(RecordVisibilityV1 visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Kind == RecordVisibilityKindV1.All;
    }
}
