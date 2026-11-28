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
        if (selections.Count == 0) throw Failure();
        var result = new List<PurchaseInvoiceAcceptedUnorderedServiceMatch>();
        foreach (var selection in selections)
        {
            var trusted = await ReadServiceControlAsync(invoice.CompanyId, selection.ControlId, requireStillAuthorized, token);
            var record = trusted.Record; var current = record.Facts; var occurrence = current.Occurrence;
            var source = occurrence.Source; var unit = current.UnitProfile;
            if (source.Subject is not PurchaseUnorderedServiceSubjectV1 service) throw Failure();
            var line = invoice.Lines.SingleOrDefault(x => x.Id == selection.InvoiceLineId);
            if (line is null || line.ServiceTypeId != service.ServiceTypeId || line.UnitId != source.UnitId
                || source.SupplierPartyId != invoice.SupplierPartyId || source.CompanyAccountId != invoice.CompanyAccountId
                || !PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(selection.Quantity, out var share) || share > current.Quantity) throw Failure();
            result.Add(new(invoice.CompanyId, invoice.Id, invoice.Version, selection.InvoiceLineId, source.AcceptanceId,
                source.AcceptanceLineId, source.Version, trusted.AcceptanceHash, service.ServiceTypeId, service.ServiceTypeVersion,
                source.UnitId, unit.Profile.ProfileId, unit.Profile.Version, unit.IsKilogram ? Math.Min(3, unit.Scale) : unit.Scale,
                current.Quantity, share, selection.ControlId, trusted.ControlHash, record.ControlledBy, occurrence.RecordedBy));
        }
        await requireStillAuthorized(token); RequireTransaction(invoice.CompanyId); return result;
    }

    private async Task<TrustedServiceControl> ReadServiceControlAsync(Guid companyId, Guid id,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token)
    {
        RequireTransaction(companyId); await Fence();
        if (profiles is null) throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
        var row = await db.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.ControlId == id, token); await Fence();
        if (row is null) throw Failure();
        var control = PurchaseUnorderedServiceControlServiceV1.Restore(row);
        if (control.Request.Decision != PurchaseUnorderedCommercialDecisionV1.Accepted) throw Failure();
        var sourceRow = await db.UnorderedAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId
            && x.AcceptanceId == row.AcceptanceId && x.AcceptanceLineId == row.AcceptanceLineId, token); await Fence();
        if (sourceRow is null) throw Failure();
        var occurrence = PurchaseUnorderedAcceptanceStoreV1.Restore(sourceRow); var source = occurrence.Source;
        var day = source.Declaration?.BusinessDate ?? throw Failure();
        var unit = await profiles.GetUnitProfileAsync(source.UnitId, day, token); await Fence();
        var current = new PurchaseUnorderedServiceControlFactsV1(occurrence, unit, control.Facts.Quantity);
        try { PurchaseUnorderedServiceControlRulesV1.ValidateFacts(current, control.Request.Subject); }
        catch (PurchasingServiceException error) when (error.Status != 403)
        { throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable"); }
        if (JsonSerializer.Serialize(current, PurchasingJson.Options) != JsonSerializer.Serialize(control.Facts, PurchasingJson.Options)) throw Failure();
        return new(control, row.RecordHash, sourceRow.RecordHash);
        async Task Fence() { await requireStillAuthorized(token); RequireTransaction(companyId); }
    }
    private sealed record TrustedServiceControl(PurchaseUnorderedServiceControlRecordV1 Record, string ControlHash, string AcceptanceHash);
}
