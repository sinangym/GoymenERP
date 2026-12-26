using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: the company's admitted Sales and Purchasing invoices with at least one open item that is not cancelled — the
/// admissions a cut-off date judges — with the earliest and latest document date their receipts stored (an invoice without
/// one is counted but not in the range) and, for a new cut-off day, the other dated records on or before it
/// (<see cref="FinanceOpeningCutoffDatedRecords"/>). Read only; any failure, or a company that is not the resolved one, answers
/// <c>Known = false</c>.
/// </summary>
internal sealed class FinanceOpeningCutoffDependentAcceptanceReadPort(FinanceDbContext dbContext, ICompanyContext companyContext)
    : IFinanceOpeningCutoffDependentAcceptanceReadPortV1
{
    internal static readonly FinanceCutoffDependentAcceptancesV1 Unknown = new(false, 0, null, null);

    public async Task<FinanceCutoffDependentAcceptancesV1> ReadAsync(Guid companyId, DateOnly? newCutoff, CancellationToken ct = default)
    {
        try
        {
            if (companyId == Guid.Empty || !companyContext.IsResolved || companyContext.CompanyId != companyId) return Unknown;
            // One SQL statement: the live invoice open items joined with their admission receipts, grouped per invoice
            // (SourceKind, SourceId) to the invoice's stored document date (MIN skips NULL: a dateless receipt gives none), then
            // counted with the MIN / MAX of those dates — an invoice without a date is counted but is not in the range.
            var perInvoice =
                from item in dbContext.OpenItems.AsNoTracking()
                where item.CompanyId == companyId && item.Status != FinanceOpenItemStatuses.Cancelled
                    && (item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                        || item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment)
                join receipt in dbContext.OpenItemSourceBatches.AsNoTracking().Where(row => row.CompanyId == companyId)
                    on item.SourceBatchId equals receipt.Id into receipts
                from receipt in receipts.DefaultIfEmpty()
                group (DateOnly?)receipt.DocumentDate by new { item.SourceKind, item.SourceId } into invoice
                select new { DocumentDate = invoice.Min() };
            var summary = await perInvoice
                .GroupBy(_ => 1)
                .Select(all => new { Count = all.Count(), Earliest = all.Min(row => row.DocumentDate), Latest = all.Max(row => row.DocumentDate) })
                .SingleOrDefaultAsync(ct);
            var (records, earliestRecord, latestRecord) = newCutoff is { } day
                ? await FinanceOpeningCutoffDatedRecords.ReadAsync(dbContext, companyId, day, ct)
                : (0, null, null);
            var openings = newCutoff is null ? 0 : await FinanceOpeningCutoffDatedRecords.ApprovedOpeningsAsync(dbContext, companyId, ct);
            if (companyContext.CompanyId != companyId) return Unknown;
            return new FinanceCutoffDependentAcceptancesV1(true, summary?.Count ?? 0, summary?.Earliest, summary?.Latest,
                records, earliestRecord, openings, latestRecord);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unknown;
        }
    }
}
