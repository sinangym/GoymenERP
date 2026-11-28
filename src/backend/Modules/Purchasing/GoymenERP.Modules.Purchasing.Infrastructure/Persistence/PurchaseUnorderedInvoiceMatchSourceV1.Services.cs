using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseUnorderedInvoiceMatchSourceV1
{
    public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch>> ReadServicesAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> selections, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default)
    {
        RequireTransaction(invoice.CompanyId); await requireStillAuthorized(token);
        if (profiles is null) throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
        if (selections.Count == 0) throw Failure();
        var result = new List<PurchaseInvoiceAcceptedUnorderedServiceMatch>();
        foreach (var selection in selections)
        {
            var row = await db.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId && x.ControlId == selection.ControlId, token);
            await Fence();
            if (row is null) throw Failure();
            var control = PurchaseUnorderedServiceControlServiceV1.Restore(row);
            if (control.Request.Decision != PurchaseUnorderedCommercialDecisionV1.Accepted) throw Failure();
            var sourceRow = await db.UnorderedAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId
                && x.AcceptanceId == row.AcceptanceId && x.AcceptanceLineId == row.AcceptanceLineId, token);
            await Fence();
            if (sourceRow is null) throw Failure();
            var occurrence = PurchaseUnorderedAcceptanceStoreV1.Restore(sourceRow);
            var source = occurrence.Source;
            var day = source.Declaration?.BusinessDate ?? throw Failure();
            var unit = await profiles.GetUnitProfileAsync(source.UnitId, day, token); await Fence();
            var current = new PurchaseUnorderedServiceControlFactsV1(occurrence, unit, control.Facts.Quantity);
            PurchaseUnorderedServiceControlRulesV1.ValidateFacts(current, control.Request.Subject);
            if (JsonSerializer.Serialize(current, PurchasingJson.Options) != JsonSerializer.Serialize(control.Facts, PurchasingJson.Options)
                || source.Subject is not PurchaseUnorderedServiceSubjectV1 service
                || !PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(source.AcceptedQuantity, out var accepted)) throw Failure();
            var line = invoice.Lines.SingleOrDefault(x => x.Id == selection.InvoiceLineId);
            if (line is null || line.ServiceTypeId != service.ServiceTypeId || line.UnitId != source.UnitId
                || source.SupplierPartyId != invoice.SupplierPartyId || source.CompanyAccountId != invoice.CompanyAccountId
                || !PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(selection.Quantity, out var share) || share > accepted) throw Failure();
            result.Add(new(invoice.CompanyId, invoice.Id, invoice.Version, selection.InvoiceLineId, source.AcceptanceId,
                source.AcceptanceLineId, source.Version, sourceRow.RecordHash, service.ServiceTypeId, service.ServiceTypeVersion,
                source.UnitId, unit.Profile.ProfileId, unit.Profile.Version, unit.IsKilogram ? Math.Min(3, unit.Scale) : unit.Scale,
                accepted, share, row.ControlId, row.RecordHash, control.ControlledBy, occurrence.RecordedBy));
        }
        await Fence(); return result;
        async Task Fence() { await requireStillAuthorized(token); RequireTransaction(invoice.CompanyId); }
    }
}
