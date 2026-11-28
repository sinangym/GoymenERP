using System.Globalization;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingFiscalClassificationSharesStoreV1
{
    public async Task<AccountingFiscalClassificationWorkspaceV1> WorkspaceAsync(int offset,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default)
    {
        if (offset is < 0 or > 10000) throw Conflict();
        var captured = Company();
        await freshAuthorityFence(token);
        var admissions = await db.SourceDocumentAdmissions.AsNoTracking().Where(x => x.CompanyId == captured
            && x.DocumentKind == AccountingSourceDocumentKindsV1.PurchaseInvoice && x.Status == 1 && x.VoucherDraftId == null)
            .OrderBy(x => x.SourceDocumentId).Skip(offset).Take(21).ToArrayAsync(token);
        await freshAuthorityFence(token);
        var result = new List<AccountingFiscalClassificationWorkspaceLineV1>();
        foreach (var admission in admissions.Take(20))
        {
            var lines = await sources.ReadLinesAsync(captured, admission.InvoiceId, token);
            await freshAuthorityFence(token);
            if (lines is null || lines.Select(x => x.SourceLineId).Distinct().Count() != lines.Count) throw Conflict();
            foreach (var source in lines)
            {
                if (source.CompanyId != captured || source.SourceId != admission.InvoiceId || source.SourceDocumentId != admission.SourceDocumentId
                    || source.FinalizedVersion != admission.FinalizedVersion || source.QuantityProof is not { } proof || !proof.IsValid()
                    || proof.SourceLineId != source.SourceLineId || proof.Quantity != source.SourceQuantity || proof.UnitId != source.UnitId
                    || proof.UnitProfileId != source.UnitProfileId || proof.UnitProfileVersion != source.UnitProfileVersion || proof.QuantityScale != source.QuantityScale
                    || source.PostingState is not { State: "AdmissionWaiting" } state || state.AdmissionVersion != admission.Version
                    || source.SourceQuantity <= 0 || source.QuantityScale is < 0 or > 28) throw Conflict();
                var revision = await ReadAsync(admission.SourceDocumentId, source.SourceLineId, token);
                if (revision is not null && (revision.Source.SourceVersion != source.SourceVersion
                    || revision.Source.QuantityProof != source.QuantityProof)) throw Conflict();
                var fresh = await sources.ReadAsync(captured, source.SourceId, source.SourceLineId, token);
                var latest = await ReadAsync(admission.SourceDocumentId, source.SourceLineId, token);
                if (fresh != source || latest?.Version != revision?.Version) throw Conflict();
                var shares = revision?.Shares ?? [new(source.CurrentPurpose, source.SourceQuantity)];
                result.Add(new(source.SourceId, source.SourceLineId, source.SourceVersion, Text(admission.Version), Text(revision?.Version ?? 0),
                    source.UnitId, source.UnitProfileId, Text(source.UnitProfileVersion), source.QuantityScale, Quantity(source.SourceQuantity),
                    "AdmissionWaiting", shares.Select(x => new AccountingFiscalClassificationWorkspaceShareV1(x.Purpose, Quantity(x.Quantity))).ToArray(),
                    source.SourceInvoiceNumber, source.SourceLineNumber));
            }
            var current = await db.SourceDocumentAdmissions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == captured
                && x.SourceDocumentId == admission.SourceDocumentId, token);
            if (current is null || current.Version != admission.Version || current.Status != 1 || current.VoucherDraftId is not null) throw Conflict();
        }
        await freshAuthorityFence(token);
        if (Company() != captured) throw Conflict();
        if (admissions.Length > 20 && offset >= 10000) throw Conflict();
        return new(captured, result.AsReadOnly(), admissions.Length > 20 ? offset + 20 : null);
    }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Quantity(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
