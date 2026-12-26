using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Reads Purchasing's actual invoice/receipt owners only. Candidate quantities are advisory, never a reservation.</summary>
public sealed partial class PurchaseIncomingInvoiceWorkspace(PurchasingDbContext context, ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IPurchaseIncomingInvoiceWorkflowV1 workflow, IPurchasingRecordGateV1? records = null) : IPurchaseIncomingInvoiceWorkspaceV1
{
    private const int PageSize = 25;

    /// <summary>AG-006: the composition root binds the same name as the order service.</summary>
    internal string? RecordsAllReadPermission { get; init; } = PurchasingServiceBindings.ProposedRecordsAllRead;

    private async Task<RecordVisibilityV1> VisibilityAsync((Guid CompanyId, string Actor) scope, CancellationToken token)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.CompanyId, scope.Actor, token);
        return company.IsResolved && company.CompanyId == scope.CompanyId && user.UserId == scope.Actor ? visibility : throw Forbidden();
    }

    /// <summary>AG-006: a page read under a scope that changed meanwhile is never released.</summary>
    private async Task StillSeesAsync((Guid CompanyId, string Actor) scope, RecordVisibilityV1 visibility, CancellationToken token)
    { if (await VisibilityAsync(scope, token) != visibility) throw Forbidden(); }

    public async Task<PurchaseIncomingInvoicePageV1> ListAsync(string? officialNumber, int pageIndex, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        ValidatePage(pageIndex);
        var number = officialNumber?.Trim();
        if (number is { Length: > 128 } || number?.Any(char.IsControl) == true) throw Invalid();
        var query = context.IncomingInvoices.AsNoTracking();
        if (!string.IsNullOrEmpty(number)) query = query.Where(row => row.OfficialNumber.Contains(number));
        return await PageAsync(scope, query, pageIndex, cancellationToken);
    }

    public async Task<PurchaseIncomingInvoicePageV1> ListFinancePendingAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        ValidatePage(pageIndex);
        return await PageAsync(scope, context.IncomingInvoices.AsNoTracking().Where(row => context.IncomingInvoiceRevisions.Any(revision =>
            revision.CompanyId == row.CompanyId && revision.InvoiceId == row.InvoiceId && revision.Status == (int)PurchaseIncomingInvoiceStatus.FinancePending
            && !context.IncomingInvoiceRevisions.Any(later => later.CompanyId == row.CompanyId && later.InvoiceId == row.InvoiceId
                && later.Version > revision.Version))), pageIndex, cancellationToken);
    }

    private async Task<PurchaseIncomingInvoicePageV1> PageAsync((Guid CompanyId, string Actor) scope, IQueryable<PurchaseIncomingInvoiceRow> query, int pageIndex,
        CancellationToken cancellationToken)
    {
        // AG-006: every list of invoices, the one waiting for Finance too, holds only the records this person may see.
        var visibility = await VisibilityAsync(scope, cancellationToken);
        if (!PurchasingRecordVisibilityQueries.SeesAll(visibility))
        {
            var visible = (await GuardReadAsync(scope, () => new PurchasingDocumentVisibilityStoreV1(context)
                .InvoicesAsync(null, visibility, cancellationToken), cancellationToken)).ToArray();
            query = query.Where(row => visible.Contains(row.InvoiceId));
        }

        var ids = await GuardReadAsync(scope, () => query.OrderBy(row => row.OfficialNumber).ThenBy(row => row.InvoiceId)
            .Skip(pageIndex * PageSize).Take(PageSize + 1).Select(row => row.InvoiceId).ToArrayAsync(cancellationToken), cancellationToken);
        await FenceAsync(scope, cancellationToken);
        var items = new List<PurchaseIncomingInvoiceViewV1>();
        foreach (var id in ids.Take(PageSize))
        {
            var snapshot = await workflow.ReadAsync(id, cancellationToken);
            await FenceAsync(scope, cancellationToken);
            if (snapshot.CompanyId != scope.CompanyId || snapshot.Id != id) throw Unavailable();
            items.Add(PurchaseIncomingInvoiceWireV1.View(snapshot));
        }
        await StillSeesAsync(scope, visibility, cancellationToken);
        return new PurchaseIncomingInvoicePageV1(pageIndex, ids.Length > PageSize, items);
    }

    public async Task<PurchaseInvoiceReceiptCandidatePageV1> CandidatesAsync(Guid invoiceId, Guid invoiceLineId, int pageIndex,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        ValidatePage(pageIndex);
        var snapshot = await workflow.ReadAsync(invoiceId, cancellationToken);
        await FenceAsync(scope, cancellationToken);
        if (snapshot.CompanyId != scope.CompanyId || snapshot.Id != invoiceId) throw Unavailable();
        var line = snapshot.Lines.SingleOrDefault(item => item.Id == invoiceLineId)
            ?? throw new PurchasingServiceException(404, "not_found");
        if (snapshot.Status != PurchaseIncomingInvoiceStatus.Recorded)
            return new PurchaseInvoiceReceiptCandidatePageV1(invoiceId, invoiceLineId, snapshot.Version.ToString(CultureInfo.InvariantCulture), pageIndex, false, []);
        if (line.ServiceTypeId is not null) return await ServiceCandidatesAsync(scope, snapshot, line, pageIndex, cancellationToken);
        // Only the orders this actor sees are offered: the match refuses the others like receipts that are not there.
        var visibility = await VisibilityAsync(scope, cancellationToken);
        var query = from accepted in context.Acceptances.AsNoTracking()
                    join order in context.Orders.AsNoTracking().VisibleTo(visibility) on accepted.OrderId equals order.Id
                    join sourceLine in context.OrderLines.AsNoTracking()
                        on new { accepted.OrderId, accepted.LineId } equals new { sourceLine.OrderId, sourceLine.LineId }
                    where order.SupplierPartyId == snapshot.SupplierPartyId && order.CompanyAccountId == snapshot.CompanyAccountId
                        && (order.CurrencyId == null || order.CurrencyId == snapshot.CurrencyId) && sourceLine.ProductId == line.ProductId && sourceLine.UnitId == line.UnitId
                    let undone = context.ReceiptAdjustments.Where(row => row.AcceptanceId == accepted.AcceptanceId)
                        .Sum(row => (decimal?)row.UndoQuantity) ?? 0m
                    let billed = context.InvoiceReceiptBindings.Where(row => row.AcceptanceId == accepted.AcceptanceId)
                        .Sum(row => (decimal?)row.Quantity) ?? 0m
                    let available = accepted.Quantity - undone - billed
                    // ALS-D18: a technical slice is priced on its general line.
                    let priced = context.OrderLines.Any(row => row.OrderId == accepted.OrderId && row.UnitPrice != null
                        && (row.LineId == sourceLine.LineId || row.LineId == sourceLine.ParentLineId))
                    let returned = context.ReceiptAdjustments.Any(row => row.AcceptanceId == accepted.AcceptanceId && row.IsSupplierReturn)
                    where available > 0m || (returned && accepted.Quantity > billed)
                    orderby accepted.RecordedAtUtc, accepted.AcceptanceId
                    select new { accepted.CompanyId, accepted.OrderId, order.DocumentNumber, sourceLine.LineId, sourceLine.LineNo,
                        accepted.AcceptanceId, accepted.RecordedAtUtc, sourceLine.ProductId, sourceLine.UnitId, Available = available, Returned = returned, Priced = priced };
        var rows = await GuardReadAsync(scope, () => query.Skip(pageIndex * PageSize).Take(PageSize + 1).ToArrayAsync(cancellationToken), cancellationToken);
        // A return of invoiced goods leaves the goods that stayed to be invoiced; one that does not say so is shown with its reason.
        var receipts = rows.Where(row => row.Returned).Select(row => row.AcceptanceId).ToArray();
        var returns = (await GuardReadAsync(scope, () => PurchaseReturnedGoodsSource.ReadAsync(context, receipts, cancellationToken), cancellationToken))
            .ToLookup(item => item.AcceptanceId);
        await FenceAsync(scope, cancellationToken);
        if (rows.Any(row => row.CompanyId != scope.CompanyId || row.Available > PurchaseIncomingInvoice.MaximumStoredQuantity
            || row.OrderId == Guid.Empty || row.LineId == Guid.Empty || row.AcceptanceId == Guid.Empty || row.LineNo < 1)) throw Unavailable();
        await StillSeesAsync(scope, visibility, cancellationToken);
        return new PurchaseInvoiceReceiptCandidatePageV1(invoiceId, invoiceLineId, snapshot.Version.ToString(CultureInfo.InvariantCulture), pageIndex, rows.Length > PageSize,
            rows.Take(PageSize).Select(row =>
            {
                var open = row.Available + returns[row.AcceptanceId].Sum(item => item.Invoiced ?? 0m);
                var most = open + returns[row.AcceptanceId].Sum(item => item.Uninvoiced is null ? item.Quantity : 0m);
                return (Row: row, Quantity: open > 0m ? open : most, Blocked: open <= 0m);
            }).Where(item => item.Quantity > 0m).Select(item => new PurchaseInvoiceReceiptCandidateV1(item.Row.OrderId, item.Row.DocumentNumber,
                item.Row.LineId, item.Row.LineNo, item.Row.AcceptanceId, item.Row.RecordedAtUtc, item.Row.ProductId, item.Row.UnitId,
                PurchaseAcceptanceParticipantContractV1.FormatQuantity(item.Quantity),
                BlockedCode: item.Blocked ? PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown : item.Row.Priced ? null : PurchaseIncomingInvoice.OrderPricePending)).ToArray());
    }

    private async Task<(Guid CompanyId, string Actor)> RequireAsync(CancellationToken token)
    {
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw new PurchasingServiceException(401, "unauthenticated");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Forbidden();
        var companyId = company.CompanyId; var actor = user.UserId;
        foreach (var permission in new[] { PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead })
        {
            var measured = await authority.RevalidatePermissionScopeAsync(permission, companyId, token);
            if (!measured.IsGranted || !measured.IsCompanyWide || !company.IsResolved || company.CompanyId != companyId
                || !user.IsAuthenticated || user.UserId != actor || !user.CanAccessCompany(companyId)) throw Forbidden();
        }
        return (companyId, actor);
    }
    private async Task FenceAsync((Guid CompanyId, string Actor) scope, CancellationToken token)
    { if (await RequireAsync(token) != scope) throw Forbidden(); }
    private async Task<T> GuardReadAsync<T>((Guid CompanyId, string Actor) scope, Func<Task<T>> read, CancellationToken token)
    {
        try { return await read(); }
        catch (Exception exception) when (exception is not OperationCanceledException and not PurchasingServiceException)
        { await FenceAsync(scope, token); throw Unavailable(); }
    }
    private static void ValidatePage(int pageIndex) { if (pageIndex < 0 || pageIndex > int.MaxValue / PageSize) throw Invalid(); }
    private static PurchasingServiceException Invalid() => new PurchasingServiceException(400, "validation_failed");
    private static PurchasingServiceException Forbidden() => new PurchasingServiceException(403, "forbidden");
    private static PurchasingServiceException Unavailable() => new PurchasingServiceException(503, "service_unavailable");
}
