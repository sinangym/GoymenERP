using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    private async Task<Action> PrepareUnorderedServiceInvoiceBindingsAsync(PurchaseIncomingInvoice invoice, CancellationToken token, bool mixed = false)
    {
        if (dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable
            || invoice.Matches.Count != 0 || invoice.AdditionalCosts.Count != 0 || invoice.Policy is not null
            || (!mixed && invoice.UnorderedMatches.Count != 0) || invoice.UnorderedServiceMatches.Count == 0) throw InvalidUnorderedBinding();
        var bindings = new List<PurchaseInvoiceUnorderedServiceBindingRow>();
        foreach (var match in invoice.UnorderedServiceMatches)
        {
            var row = await dbContext.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId && x.ControlId == match.ControlId, token);
            if (row is null || row.RecordHash != match.ControlSha256) throw InvalidUnorderedBinding();
            var record = PurchaseUnorderedServiceControlServiceV1.Restore(row); var facts = record.Facts;
            var occurrenceRow = await dbContext.UnorderedAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == invoice.CompanyId
                && x.AcceptanceId == match.AcceptanceId && x.AcceptanceLineId == match.AcceptanceLineId, token);
            if (occurrenceRow is null || occurrenceRow.RecordHash != match.AcceptanceSha256) throw InvalidUnorderedBinding();
            var occurrence = PurchaseUnorderedAcceptanceStoreV1.Restore(occurrenceRow);
            if (record.Request.Decision != PurchaseUnorderedCommercialDecisionV1.Accepted || record.ControlledBy != match.ControlledBy
                || facts.Occurrence.Source.CompanyId != invoice.CompanyId || match.SourceInvoiceVersion != invoice.Version - 1
                || facts.Quantity != match.AcceptedQuantity || occurrence.Source.Version != match.AcceptanceVersion
                || occurrence.Source.Subject is not PurchaseUnorderedServiceSubjectV1 service || service.ServiceTypeId != match.ServiceTypeId
                || service.ServiceTypeVersion != match.ServiceTypeVersion || occurrence.Source.UnitId != match.UnitId
                || !PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(occurrence.Source.AcceptedQuantity, out var accepted)
                || accepted != match.AcceptedQuantity || occurrence.UnitProfile.ProfileId != match.UnitProfileId
                || occurrence.UnitProfile.Version != match.UnitProfileVersion || occurrence.RecordedBy != match.AcceptanceRecordedBy
                || facts.UnitProfile.Profile != occurrence.UnitProfile || (facts.UnitProfile.IsKilogram ? Math.Min(3, facts.UnitProfile.Scale) : facts.UnitProfile.Scale) != match.QuantityScale
                || occurrence.Source.SupplierPartyId != invoice.SupplierPartyId || occurrence.Source.CompanyAccountId != invoice.CompanyAccountId
                || facts.Occurrence != occurrence && System.Text.Json.JsonSerializer.Serialize(facts.Occurrence, PurchasingJson.Options)
                    != System.Text.Json.JsonSerializer.Serialize(occurrence, PurchasingJson.Options)) throw InvalidUnorderedBinding();
            bindings.Add(new() { CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                SourceInvoiceVersion = match.SourceInvoiceVersion, AcceptanceId = match.AcceptanceId,
                AcceptanceLineId = match.AcceptanceLineId, AcceptanceVersion = match.AcceptanceVersion,
                ControlId = match.ControlId, ControlSha256 = match.ControlSha256, Quantity = match.Quantity });
        }
        // The indexed SERIALIZABLE range holds until native invoice CAS/revision/receipt/audit commit.
        // Two different invoices cannot both consume the same remaining share; SQL deadlock follows the native retry path.
        foreach (var group in invoice.UnorderedServiceMatches.GroupBy(x => (x.AcceptanceId, x.AcceptanceLineId)))
        {
            var key = group.Key;
            var prior = await dbContext.Set<PurchaseInvoiceUnorderedServiceBindingRow>().AsNoTracking()
                .Where(x => x.CompanyId == invoice.CompanyId && x.AcceptanceId == key.AcceptanceId && x.AcceptanceLineId == key.AcceptanceLineId)
                .SumAsync(x => (decimal?)x.Quantity, token) ?? 0m;
            if (prior < 0 || checked(prior + group.Sum(x => x.Quantity)) > group.First().AcceptedQuantity) throw InvalidUnorderedBinding();
        }
        return () => dbContext.Set<PurchaseInvoiceUnorderedServiceBindingRow>().AddRange(bindings);
    }

    private async Task RequireRetainedUnorderedServiceBindingsAsync(PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (invoice.UnorderedServiceMatches.Count == 0) return;
        var rows = await dbContext.Set<PurchaseInvoiceUnorderedServiceBindingRow>().AsNoTracking()
            .Where(x => x.CompanyId == invoice.CompanyId && x.InvoiceId == invoice.Id).ToArrayAsync(token);
        if (rows.Length != invoice.UnorderedServiceMatches.Count) throw InvalidUnorderedBinding();
        foreach (var match in invoice.UnorderedServiceMatches)
        {
            var row = rows.SingleOrDefault(x => x.InvoiceLineId == match.InvoiceLineId && x.AcceptanceId == match.AcceptanceId
                && x.AcceptanceLineId == match.AcceptanceLineId);
            if (row is null || row.SourceInvoiceVersion != match.SourceInvoiceVersion || row.AcceptanceVersion != match.AcceptanceVersion
                || row.ControlId != match.ControlId || row.ControlSha256 != match.ControlSha256 || row.Quantity != match.Quantity) throw InvalidUnorderedBinding();
        }
    }
}
