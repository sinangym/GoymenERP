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
            && x.DocumentKind == AccountingSourceDocumentKindsV1.PurchaseInvoice
            && !db.Journals.Any(j => j.CompanyId == captured && j.SourceId == x.SourceDocumentId)
            && !db.SourceInvoiceCancellations.Any(c => c.CompanyId == captured && c.SourceDocumentId == x.SourceDocumentId)
            && ((x.Status == 1 && x.VoucherDraftId == null)
                || (x.Status == 2 && x.VoucherDraftId != null && db.SourceDocumentVoucherDrafts.Any(v => v.CompanyId == captured
                    && v.Id == x.VoucherDraftId && v.SourceDocumentId == x.SourceDocumentId && v.Status == 1 && v.JournalId == null))))
            .OrderBy(x => x.SourceDocumentId).Skip(offset).Take(21).ToArrayAsync(token);
        await freshAuthorityFence(token);
        var result = new List<AccountingFiscalClassificationWorkspaceLineV1>();
        foreach (var admission in admissions.Take(20))
        {
            var lines = await sources.ReadLinesAsync(captured, admission.InvoiceId, token);
            await freshAuthorityFence(token);
            if (lines is null || lines.Select(x => x.SourceLineId).Distinct().Count() != lines.Count) throw Conflict();
            var posting = lines.FirstOrDefault()?.PostingState;
            foreach (var source in lines)
            {
                if (source.CompanyId != captured || source.SourceId != admission.InvoiceId || source.SourceDocumentId != admission.SourceDocumentId
                    || source.FinalizedVersion != admission.FinalizedVersion || source.QuantityProof is not { } proof || !proof.IsValid()
                    || proof.SourceLineId != source.SourceLineId || proof.Quantity != source.SourceQuantity || proof.UnitId != source.UnitId
                    || proof.UnitProfileId != source.UnitProfileId || proof.UnitProfileVersion != source.UnitProfileVersion || proof.QuantityScale != source.QuantityScale
                    || source.PostingState is not { } state || state != posting || state.AdmissionVersion != admission.Version
                    || (state.State == "AdmissionWaiting" ? admission.Status != 1 || admission.VoucherDraftId is not null
                            || state.VoucherId is not null || state.VoucherVersion is not null
                        : state.State != "AwaitingPosting" || admission.Status != 2 || source.SourceLineNumber is not > 0
                            || state.VoucherId is not { } voucher || voucher == Guid.Empty || admission.VoucherDraftId != voucher
                            || state.VoucherVersion is not > 0 || state.JournalId is not null)
                    || source.SourceQuantity <= 0 || source.QuantityScale is < 0 or > 28) throw Conflict();
                var revision = await ReadAsync(admission.SourceDocumentId, source.SourceLineId, token);
                if (revision is not null && !HasSameImmutableSource(revision.Source, source)) throw Conflict();
                var fresh = await sources.ReadAsync(captured, source.SourceId, source.SourceLineId, token);
                var latest = await ReadAsync(admission.SourceDocumentId, source.SourceLineId, token);
                if (fresh != source || latest?.Version != revision?.Version) throw Conflict();
                var shares = revision?.Shares ?? [new(source.CurrentPurpose, source.SourceQuantity)];
                result.Add(new(source.SourceId, source.SourceLineId, source.SourceVersion, Text(admission.Version), Text(revision?.Version ?? 0),
                    source.UnitId, source.UnitProfileId, Text(source.UnitProfileVersion), source.QuantityScale, Quantity(source.SourceQuantity),
                    state.State, shares.Select(x => new AccountingFiscalClassificationWorkspaceShareV1(x.Purpose, Quantity(x.Quantity))).ToArray(),
                    source.SourceInvoiceNumber, source.SourceLineNumber, state.VoucherId, state.VoucherVersion is { } version ? Text(version) : null));
            }
            var current = await db.SourceDocumentAdmissions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == captured
                && x.SourceDocumentId == admission.SourceDocumentId, token);
            if (current is null || current.Version != admission.Version || current.Status != admission.Status
                || current.VoucherDraftId != admission.VoucherDraftId) throw Conflict();
            if (posting is { State: "AwaitingPosting", VoucherId: { } voucherId, VoucherVersion: { } voucherVersion })
            {
                var currentVoucher = await db.SourceDocumentVoucherDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == captured
                    && x.Id == voucherId, token);
                if (currentVoucher is null || currentVoucher.SourceDocumentId != admission.SourceDocumentId || currentVoucher.Status != 1
                    || currentVoucher.JournalId is not null || currentVoucher.Version != voucherVersion) throw Conflict();
            }
        }
        await freshAuthorityFence(token);
        if (Company() != captured) throw Conflict();
        if (admissions.Length > 20 && offset >= 10000) throw Conflict();
        return new(captured, result.AsReadOnly(), admissions.Length > 20 ? offset + 20 : null);
    }
    // Native Purchasing Restore permits only one FinanceAcknowledgement after finalization. Operational
    // source CAS advances, while the exact finalized identity/quantity binding remains immutable.
    internal static bool HasSameImmutableSource(AccountingFiscalClassificationSourceV1 retained, AccountingFiscalClassificationSourceV1 current)
    {
        if (retained.CompanyId != current.CompanyId || retained.SourceId != current.SourceId || retained.SourceLineId != current.SourceLineId
            || retained.SourceDocumentId != current.SourceDocumentId || retained.FinalizedVersion != current.FinalizedVersion
            || current.FinalizedVersion is not > 0 || retained.BusinessDate != current.BusinessDate
            || retained.ItemType != current.ItemType || retained.CurrentPurpose != current.CurrentPurpose
            || retained.UnitId != current.UnitId || retained.UnitProfileId != current.UnitProfileId || retained.UnitProfileVersion != current.UnitProfileVersion
            || retained.QuantityScale != current.QuantityScale || retained.SourceQuantity != current.SourceQuantity
            || retained.QuantityProof is null || retained.QuantityProof != current.QuantityProof
            || retained.SourceLineNumber is not null && retained.SourceLineNumber != current.SourceLineNumber
            || retained.SourceInvoiceNumber is not null && retained.SourceInvoiceNumber != current.SourceInvoiceNumber) return false;
        static bool Version(string value, out long number) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
            && value == number.ToString(CultureInfo.InvariantCulture);
        if (!Version(retained.SourceVersion, out var before) || !Version(current.SourceVersion, out var after)) return false;
        var finalized = current.FinalizedVersion.Value;
        return before >= finalized && after >= before && after - finalized <= 1;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Quantity(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
