using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-006 / ROL-D60: the record separation as SQL conditions, applied before any page, count, group or sum is taken. "All" adds no
/// condition; an own-only scope keeps the actor's records; anything else keeps nothing.
/// </summary>
internal static class SalesRecordVisibilityQueries
{
    public static IQueryable<DraftRow> VisibleTo(this IQueryable<DraftRow> rows, RecordVisibilityV1 visibility)
    {
        if (SeesAll(visibility))
        {
            return rows;
        }

        var actorId = visibility.ActorId;
        var ownerUserId = SalesRecordOwnersV1.OwnerUserId(visibility);
        return actorId is null
            ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId || (ownerUserId != null && row.SalesOwnerUserId == ownerUserId));
    }

    public static IQueryable<QuoteRow> VisibleTo(this IQueryable<QuoteRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.CreatedBy == actorId);
    }

    public static IQueryable<RequestRow> VisibleTo(this IQueryable<RequestRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.CreatedBy == actorId);
    }

    public static IQueryable<ContractRow> VisibleTo(this IQueryable<ContractRow> rows, RecordVisibilityV1 visibility)
    {
        var actorId = visibility.ActorId;
        return SeesAll(visibility) ? rows : actorId is null ? rows.Where(_ => false) : rows.Where(row => row.CreatedBy == actorId);
    }

    /// <summary>Q-14: an invoice is its preparer's and also belongs to whoever sees an order one of its lines (released ones too) is on.</summary>
    public static IQueryable<InvoiceRow> VisibleTo(this IQueryable<InvoiceRow> rows, SalesDbContext dbContext, RecordVisibilityV1 visibility)
    {
        if (SeesAll(visibility))
        {
            return rows;
        }

        var actorId = visibility.ActorId;
        var orders = dbContext.Drafts.VisibleTo(visibility);
        return actorId is null
            ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId || dbContext.InvoiceLines.Any(line => line.CompanyId == row.CompanyId
                && line.InvoiceId == row.Id && orders.Any(order => order.CompanyId == line.CompanyId && order.Id == line.SalesOrderId)));
    }

    /// <summary>Q-14: a subcontract invoice is made from exactly one order.</summary>
    public static IQueryable<SubcontractServiceInvoiceRow> VisibleTo(this IQueryable<SubcontractServiceInvoiceRow> rows,
        SalesDbContext dbContext, RecordVisibilityV1 visibility)
    {
        if (SeesAll(visibility))
        {
            return rows;
        }

        var actorId = visibility.ActorId;
        var orders = dbContext.Drafts.VisibleTo(visibility);
        return actorId is null
            ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId
                || orders.Any(order => order.CompanyId == row.CompanyId && order.Id == row.SalesOrderId));
    }

    /// <summary>Q-14: a customer return follows the orders of its original invoice; who prepared that invoice adds nothing.</summary>
    public static IQueryable<CustomerReturnRow> VisibleTo(this IQueryable<CustomerReturnRow> rows, SalesDbContext dbContext,
        RecordVisibilityV1 visibility)
    {
        if (SeesAll(visibility))
        {
            return rows;
        }

        var actorId = visibility.ActorId;
        var orders = dbContext.Drafts.VisibleTo(visibility);
        return actorId is null
            ? rows.Where(_ => false)
            : rows.Where(row => row.CreatedBy == actorId || dbContext.InvoiceLines.Any(line => line.CompanyId == row.CompanyId
                && line.InvoiceId == row.OriginalInvoiceId
                && orders.Any(order => order.CompanyId == line.CompanyId && order.Id == line.SalesOrderId)));
    }

    private static bool SeesAll(RecordVisibilityV1 visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return visibility.Kind == RecordVisibilityKindV1.All;
    }
}
