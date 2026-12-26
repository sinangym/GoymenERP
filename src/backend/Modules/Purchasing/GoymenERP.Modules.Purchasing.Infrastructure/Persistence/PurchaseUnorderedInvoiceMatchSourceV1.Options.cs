using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseUnorderedInvoiceMatchSourceV1
{
    private const int OptionsPageSize = PurchaseUnorderedInvoiceMatchContractV1.OptionsPageSize;
    public async Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadOptionsAsync(Guid invoiceId, long expectedVersion, int pageIndex,
        RecordVisibilityV1 visibility, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default)
    {
        await requireStillAuthorized(token);
        var companyId = company.CompanyId;
        if (!company.IsResolved || companyId == Guid.Empty || !db.Database.IsRelational()
            || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges()) throw UnavailableOptions();
        if (invoiceId == Guid.Empty || expectedVersion < 1 || pageIndex < 0 || pageIndex > int.MaxValue / OptionsPageSize)
            throw new PurchasingServiceException(400, "validation_failed");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            await requireStillAuthorized(token); RequireTransaction(companyId);
            var revision = await db.IncomingInvoiceRevisions.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.InvoiceId == invoiceId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
            await requireStillAuthorized(token); RequireTransaction(companyId);
            if (revision is null) throw new PurchasingServiceException(404, "not_found");
            var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(revision.SnapshotJson, PurchasingJson.Options)
                ?? throw UnavailableOptions();
            var invoice = snapshot.Restore();
            if (invoice.CompanyId != companyId || invoice.Id != invoiceId || invoice.Version != revision.Version
                || (int)invoice.Status != revision.Status) throw UnavailableOptions();
            if (invoice.Version != expectedVersion) throw new PurchasingServiceException(409, PurchasingProblemCodesV1.VersionConflict);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded)
            {
                await requireStillAuthorized(token); await tx.CommitAsync(token); await requireStillAuthorized(token);
                return new(invoiceId, Text(invoice.Version), pageIndex, false, []);
            }
            var rows = await db.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.InvoiceId == invoiceId && x.InvoiceVersion == expectedVersion
                    && !db.Set<PurchaseInvoiceUnorderedReceiptBindingRow>().Any(claim => claim.CompanyId == companyId
                        && claim.AcceptanceId == x.AcceptanceId && claim.AcceptanceLineId == x.AcceptanceLineId))
                .VisibleTo(visibility, db).OrderBy(x => x.ReviewId).Skip(pageIndex * OptionsPageSize).Take(OptionsPageSize + 1).ToArrayAsync(token);
            await requireStillAuthorized(token); RequireTransaction(companyId);
            var options = new List<PurchaseUnorderedInvoiceMatchOptionV1>();
            foreach (var row in rows.Take(OptionsPageSize))
            {
                var review = PurchaseUnorderedCommercialReviewServiceV1.Restore(row);
                if (review.Request.Decision == PurchaseUnorderedCommercialDecisionV1.Refused) continue;
                var source = await ReadAcceptedAsync(invoice, row, requireStillAuthorized, token);
                var partial = await db.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AsNoTracking()
                    .Where(x => x.CompanyId == companyId && x.AcceptanceId == source.AcceptanceId && x.AcceptanceLineId == source.AcceptanceLineId)
                    .SumAsync(x => (decimal?)x.Quantity, token) ?? 0m;
                await requireStillAuthorized(token); RequireTransaction(companyId);
                if (partial < 0) throw UnavailableOptions();
                if (source.AcceptedQuantity is { } accepted ? source.Quantity > accepted - partial : partial != 0) continue;
                options.Add(new(source.ReviewId, source.InvoiceLineId, source.AcceptanceId, source.AcceptanceLineId,
                    Text(source.AcceptanceVersion), source.ReceiptId, source.ProductId, source.UnitId,
                    source.UnitProfileId, Text(source.UnitProfileVersion), Text(source.Quantity), source.CurrencyId,
                    Amounts(source.Amounts, invoice.MoneyScale), source.FunctionalAmounts is { } functional
                        ? Amounts(functional, invoice.FunctionalScale) : null, source.AcceptedQuantity is { } total ? Text(total) : null));
            }
            await requireStillAuthorized(token); RequireTransaction(companyId);
            await tx.CommitAsync(token); await requireStillAuthorized(token);
            return new(invoiceId, Text(invoice.Version), pageIndex, rows.Length > OptionsPageSize, options);
        }
        catch (PurchasingRuleException) { await requireStillAuthorized(token); throw UnavailableOptions(); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        { await requireStillAuthorized(token); throw UnavailableOptions(); }
    }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    private static PurchaseInvoiceAmountsViewV1 Amounts(PurchaseInvoiceAmounts amounts, int scale) => new(
        amounts.Net.ToString("F" + scale, CultureInfo.InvariantCulture), amounts.Vat.ToString("F" + scale, CultureInfo.InvariantCulture),
        amounts.Withholding.ToString("F" + scale, CultureInfo.InvariantCulture), amounts.Payable.ToString("F" + scale, CultureInfo.InvariantCulture));
    private static PurchasingServiceException UnavailableOptions() => new(503, "service_unavailable");
}
