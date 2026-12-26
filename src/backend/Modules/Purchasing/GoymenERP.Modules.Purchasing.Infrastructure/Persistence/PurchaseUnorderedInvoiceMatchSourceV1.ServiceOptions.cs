using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseUnorderedInvoiceMatchSourceV1
{
    public async Task<PurchaseUnorderedServiceInvoiceMatchOptionsV1> ReadServiceOptionsAsync(Guid invoiceId, long expectedVersion, int pageIndex,
        RecordVisibilityV1 visibility, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default)
    {
        await requireStillAuthorized(token); var companyId = company.CompanyId;
        if (!company.IsResolved || companyId == Guid.Empty || !db.Database.IsRelational() || db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || db.ChangeTracker.HasChanges()) throw UnavailableOptions();
        if (invoiceId == Guid.Empty || expectedVersion < 1 || pageIndex < 0 || pageIndex > int.MaxValue / OptionsPageSize)
            throw new PurchasingServiceException(400, "validation_failed");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            await Fence();
            var revision = await db.IncomingInvoiceRevisions.AsNoTracking().Where(x => x.CompanyId == companyId && x.InvoiceId == invoiceId)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token); await Fence();
            if (revision is null) throw new PurchasingServiceException(404, "not_found");
            var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(revision.SnapshotJson, PurchasingJson.Options) ?? throw UnavailableOptions();
            var invoice = snapshot.Restore();
            if (invoice.CompanyId != companyId || invoice.Id != invoiceId || invoice.Version != revision.Version || (int)invoice.Status != revision.Status) throw UnavailableOptions();
            if (invoice.Version != expectedVersion) throw new PurchasingServiceException(409, PurchasingProblemCodesV1.VersionConflict);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded)
            { await Fence(); await tx.CommitAsync(token); await requireStillAuthorized(token); return new(invoiceId, Text(invoice.Version), pageIndex, false, []); }
            var rows = await db.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking().Where(x => x.CompanyId == companyId)
                .VisibleTo(visibility, db).OrderBy(x => x.ControlId).Skip(pageIndex * OptionsPageSize).Take(OptionsPageSize + 1).ToArrayAsync(token); await Fence();
            var options = new List<PurchaseUnorderedServiceInvoiceMatchOptionV1>();
            foreach (var row in rows.Take(OptionsPageSize))
            {
                var retained = PurchaseUnorderedServiceControlServiceV1.Restore(row);
                if (retained.Request.Decision == PurchaseUnorderedCommercialDecisionV1.Refused) continue;
                var source = retained.Facts.Occurrence.Source;
                if (source.SupplierPartyId != invoice.SupplierPartyId || source.CompanyAccountId != invoice.CompanyAccountId
                    || source.Subject is not PurchaseUnorderedServiceSubjectV1 service) continue;
                var eligible = invoice.Lines.Where(x => x.ItemType == "Service" && x.LinePurpose == "service" && x.ServiceTypeId == service.ServiceTypeId
                    && x.UnitId == source.UnitId && x.ProductId == Guid.Empty && x.ExpenseTypeId is null).Select(x => x.Id).ToArray();
                if (eligible.Length == 0) continue;
                var trusted = await ReadServiceControlAsync(companyId, row.ControlId, requireStillAuthorized, token);
                var facts = trusted.Record.Facts; var unit = facts.UnitProfile;
                var claimed = await db.Set<PurchaseInvoiceUnorderedServiceBindingRow>().AsNoTracking()
                    .Where(x => x.CompanyId == companyId && x.AcceptanceId == source.AcceptanceId && x.AcceptanceLineId == source.AcceptanceLineId)
                    .SumAsync(x => (decimal?)x.Quantity, token) ?? 0m; await Fence();
                if (claimed < 0 || claimed > facts.Quantity) throw UnavailableOptions();
                if (claimed == facts.Quantity) continue;
                options.Add(new(row.ControlId, source.AcceptanceId, source.AcceptanceLineId, Text(source.Version), service.ServiceTypeId,
                    service.ServiceTypeVersion, source.UnitId, unit.Profile.ProfileId, Text(unit.Profile.Version),
                    unit.IsKilogram ? Math.Min(3, unit.Scale) : unit.Scale,
                    // Canonical quantity text, as the source was recorded; the stored decimal scale is not part of the wire.
                    PurchaseAcceptanceParticipantContractV1.FormatQuantity(facts.Quantity),
                    PurchaseAcceptanceParticipantContractV1.FormatQuantity(facts.Quantity - claimed), eligible));
            }
            await Fence(); await tx.CommitAsync(token); await requireStillAuthorized(token);
            return new(invoiceId, Text(invoice.Version), pageIndex, rows.Length > OptionsPageSize, options);
        }
        catch (PurchasingRuleException) { await requireStillAuthorized(token); throw UnavailableOptions(); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        { await requireStillAuthorized(token); throw UnavailableOptions(); }
        async Task Fence() { await requireStillAuthorized(token); RequireTransaction(companyId); }
    }
}
