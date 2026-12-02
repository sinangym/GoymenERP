using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;
public sealed partial class AccountingFiscalCorrectionStoreV1
{
    public Task<AccountingFiscalCorrectionExternalFollowUpPageV1> ExternalFollowUpsAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(fence, async () => {
            if (offset is < 0 or > 10000) throw Conflict();
            var rows = await db.FiscalCorrections.AsNoTracking().Where(x => x.Status == 2).OrderBy(x => x.Id).Skip(offset).Take(21).ToArrayAsync(token);
            var result = new List<AccountingFiscalCorrectionExternalFollowUpV1>();
            foreach (var row in rows.Take(20))
            {
                var record = Restore(row); await fence(token);
                if (record.CorrectionJournalId is not { } correction || record.DecidedAtUtc is not { } since
                    || !await db.Journals.AnyAsync(x => x.Id == correction && x.LinkedJournalId == row.SourceJournalId
                        && x.CorrectionId == row.Id && x.Kind == (int)JournalKind.Correction, token)) throw Conflict();
                result.Add(new(row.Id, row.SourceJournalId, correction, row.Id.ToString("D")[..8], since,
                    AccountingFiscalCorrectionRulesV1.ExternalPending, "/muhasebe/mali-siniflandirma?duzeltme=" + row.Id.ToString("D")));
            }
            return new AccountingFiscalCorrectionExternalFollowUpPageV1(result.AsReadOnly(), rows.Length > 20 ? offset + 20 : null);
        }, token);
    public Task<AccountingFiscalCorrectionCandidatesV1> CandidatesAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(fence, async () => {
            if (offset is < 0 or > 10000) throw Conflict();
            var captured = Company();
            var rows = await db.SourceDocumentAdmissions.AsNoTracking().Where(x => x.Status == 2 && x.VoucherDraftId != null
                && x.DocumentKind == AccountingSourceDocumentKindsV1.PurchaseInvoice
                && db.SourceDocumentVoucherDrafts.Any(v => v.Id == x.VoucherDraftId && v.Status == 2 && v.JournalId == v.Id)
                && !db.SourceInvoiceCancellations.Any(c => c.SourceDocumentId == x.SourceDocumentId))
                .OrderBy(x => x.SourceDocumentId).Skip(offset).Take(21).ToArrayAsync(token);
            var result = new List<AccountingFiscalCorrectionCandidateV1>();
            foreach (var row in rows.Take(20))
            {
                var lines = await sources.ReadLinesAsync(captured, row.InvoiceId, token); await fence(token);
                if (lines is null || lines.Select(x => x.SourceLineId).Distinct().Count() != lines.Count) throw Conflict();
                foreach (var source in lines)
                {
                    if (source.CompanyId != captured || source.SourceId != row.InvoiceId || source.SourceDocumentId != row.SourceDocumentId
                        || source.FinalizedVersion != row.FinalizedVersion || source.PostingState is not { State: "Posted", JournalId: { } journal }
                        || source.QuantityProof is not { } proof || !proof.IsValid() || proof.Quantity != source.SourceQuantity
                        || proof.SourceLineId != source.SourceLineId || source.SourceLineNumber is not > 0) throw Conflict();
                    if (source.CurrentPurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)) continue;
                    var voucher = await db.SourceDocumentVoucherDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == row.VoucherDraftId, token) ?? throw Conflict();
                    var actualPurpose = await EffectivePurpose(voucher, source, token);
                    // A verified split exposes separate explicitly bound original purposes, never an inferred aggregate origin.
                    if (actualPurpose is null)
                    {
                        foreach (var origin in await SplitOrigins(voucher, source, token))
                            result.Add(new(source.SourceId, source.SourceLineId, source.SourceVersion, journal, source.SourceInvoiceNumber,
                                source.SourceLineNumber.Value, origin.Quantity.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture),
                                source.UnitId, origin.Selection.Purpose, origin.Selection));
                        continue;
                    }
                    result.Add(new(source.SourceId, source.SourceLineId, source.SourceVersion, journal, source.SourceInvoiceNumber,
                        source.SourceLineNumber.Value, source.SourceQuantity.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture), source.UnitId, actualPurpose));
                }
            }
            await fence(token); if (Company() != captured) throw Conflict();
            return new AccountingFiscalCorrectionCandidatesV1(result.AsReadOnly(), rows.Length > 20 ? offset + 20 : null);
        }, token);
    private async Task<string?> EffectivePurpose(AccountingSourceDocumentVoucherDraftRow voucher, AccountingFiscalClassificationSourceV1 source, CancellationToken token)
    {
        var versions = AccountingFiscalEffectiveVoucherLinesV1.ReadVersions(voucher.FiscalClassificationVersionsJson);
        if (!versions.TryGetValue(source.SourceLineId, out var version) || version == 0) return source.CurrentPurpose;
        var row = await db.FiscalClassificationRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.SourceDocumentId == voucher.SourceDocumentId
            && x.SourceLineId == source.SourceLineId && x.Version == version, token) ?? throw Conflict();
        var revision = AccountingFiscalClassificationSharesStoreV1.Restore(row);
        if (revision.Source.SourceId != source.SourceId || revision.Source.FinalizedVersion != source.FinalizedVersion
            || revision.Source.SourceQuantity != source.SourceQuantity) throw Conflict();
        // Restore already verifies the immutable revision hash, canonical distinct purposes and exact quantity sum.
        // Unknown/corrupt proof still throws; a genuine split requires an explicitly selected original purpose.
        if (revision.Shares.Count != 1) return null;
        if (revision.Shares[0].Quantity != source.SourceQuantity) throw Conflict();
        return revision.Shares[0].Purpose;
    }
    private async Task<AccountingFiscalCorrectionSourceV1> Source(AccountingFiscalCorrectionSelectionV1 selection, CancellationToken token, Guid? pendingProposalId = null)
    {
        if (!AccountingFiscalCorrectionRulesV1.Valid(selection)) throw Conflict();
        var captured = Company();
        var source = pendingProposalId is { } proposal
            ? sources is IAccountingFiscalCorrectionDecisionSourceReaderV1 decision ? await decision.ReadForPendingCorrectionAsync(captured, proposal, token) : null
            : await sources.ReadAsync(captured, selection.SourceId, selection.SourceLineId, token);
        if (source is null || source.CompanyId != captured || source.SourceVersion != selection.ExpectedSourceVersion
            || source.SourceId != selection.SourceId || source.SourceLineId != selection.SourceLineId
            || source.PostingState is not { State: "Posted", JournalId: { } journalId, VoucherId: { } voucherId } state
            || source.SourceDocumentId is not { } documentId || source.FinalizedVersion is not > 0 || source.SourceLineNumber is not > 0
            || source.QuantityProof is not { } quantity || !quantity.IsValid() || quantity.SourceLineId != source.SourceLineId
            || quantity.Quantity != source.SourceQuantity || quantity.UnitId != source.UnitId || quantity.UnitProfileId != source.UnitProfileId
            || quantity.UnitProfileVersion != source.UnitProfileVersion || quantity.QuantityScale != source.QuantityScale
            || source.SourceQuantity <= 0 || selection.Quantity > source.SourceQuantity
            || decimal.Round(selection.Quantity, source.QuantityScale) != selection.Quantity
            || source.CurrentPurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)
            ) throw Conflict();
        // These actual source keys and the correction-claim range are held in this same Serializable transaction.
        var admission = await db.SourceDocumentAdmissions.AsNoTracking().SingleOrDefaultAsync(x => x.SourceDocumentId == documentId, token);
        var voucher = await db.SourceDocumentVoucherDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == voucherId, token);
        var journal = await db.Journals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == journalId, token);
        if (admission is null || admission.CompanyId != captured || admission.Status != 2 || admission.InvoiceId != source.SourceId
            || admission.FinalizedVersion != source.FinalizedVersion || admission.Version != state.AdmissionVersion
            || admission.VoucherDraftId != voucherId || voucher is null || voucher.CompanyId != captured
            || voucher.Id != journalId || voucher.Status != 2 || voucher.JournalId != journalId || voucher.Version != state.VoucherVersion
            || voucher.SourceDocumentId != documentId || voucher.InvoiceId != source.SourceId || voucher.FinalizedVersion != source.FinalizedVersion
            || voucher.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice || voucher.DocumentDate != source.BusinessDate
            || journal is null || journal.CompanyId != captured || journal.Kind != (int)JournalKind.Original || journal.SourceId != documentId
            || journal.PostingPurpose != AccountingSourceDocumentPostingPurposesV1.InvoiceSource
            || await db.SourceInvoiceCancellations.AnyAsync(x => x.SourceDocumentId == documentId, token)
            || await db.Journals.AnyAsync(x => x.LinkedJournalId == journalId && x.Kind == (int)JournalKind.Reversal, token)) throw Conflict();
        var native = await db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.DraftId == voucherId).OrderBy(x => x.LineNumber).ToListAsync(token);
        var effective = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, voucher, native, token);
        var inventory = effective.Lines.Where(x => x.SourceLineNumber == source.SourceLineNumber
            && x.MappingKey == AccountingPostingAccountMappingKeysV1.Inventory).ToArray();
        if (inventory.Length == 0 || inventory.Any(x => x.Side != AccountingSourceDocumentSidesV1.Debit || x.Amount <= 0)) throw Conflict();
        var origins = await SplitOrigins(voucher, source, token);
        var origin = selection.Origin is null ? null : origins.SingleOrDefault(x => x.Selection == selection.Origin);
        if (selection.Origin is not null && origin is null || selection.Origin is null && (origins.Count != 0 || inventory.Length != 1)) throw Conflict();
        var currentPurpose = origin?.Selection.Purpose ?? await EffectivePurpose(voucher, source, token);
        if (currentPurpose is null || currentPurpose == selection.TargetPurpose) throw Conflict();
        var originalAccount = origin?.AccountId ?? inventory[0].AccountId;
        var sourceNet = inventory.Sum(x => x.Amount);
        var posted = await db.JournalLines.AsNoTracking().Where(x => x.JournalId == journalId).ToListAsync(token);
        var expectedTotals = effective.Lines.GroupBy(x => x.AccountId).OrderBy(x => x.Key).Select(x => new {
            account = x.Key, debit = x.Where(y => y.Side == AccountingSourceDocumentSidesV1.Debit).Sum(y => y.Amount),
            credit = x.Where(y => y.Side == AccountingSourceDocumentSidesV1.Credit).Sum(y => y.Amount) }).ToArray();
        var actualTotals = posted.GroupBy(x => x.AccountId).OrderBy(x => x.Key).Select(x => new { account = x.Key, debit = x.Sum(y => y.Debit), credit = x.Sum(y => y.Credit) }).ToArray();
        // Compare the exact typed account/debit/credit values. SQL decimal(38,18) retains trailing scale,
        // including a zero credit/debit, whereas Sum over the empty source side returns scale-zero 0m.
        // JSON bytes distinguish those equal decimals; no monetary tolerance or rounding belongs here.
        if (!expectedTotals.SequenceEqual(actualTotals)) throw Conflict();
        var mapped = await mappings.ResolveAsync(captured, AccountingPostingAccountMappingPurposesV1.PurchaseInvoice,
            source.BusinessDate, AccountingPostingAccountMappingKeysV1.Inventory, source.ItemType, selection.TargetPurpose,
            isExport: null, vatRateCode: null, cancellationToken: token);
        if (mapped.Kind != AccountingPostingAccountMappingResolutionKindV1.Mapped || mapped.AccountId is not { } target
            || target == Guid.Empty || mapped.MappingVersion is not > 0 || target == originalAccount) throw Conflict();
        var profile = await money.ReadProfileAsync(captured, journal.CurrencyId, source.BusinessDate, token);
        var all = await db.FiscalCorrections.AsNoTracking().Where(x => x.SourceJournalId == journalId && x.Status == 2).OrderBy(x => x.Id).ToListAsync(token);
        var restored = all.Select(Restore).ToArray();
        var actualCorrections = await db.Journals.AsNoTracking().Where(x => x.LinkedJournalId == journalId && x.Kind == (int)JournalKind.Correction).Select(x => x.Id).ToListAsync(token);
        if (!actualCorrections.Order().SequenceEqual(restored.Select(x => x.CorrectionJournalId!.Value).Order())) throw Conflict();
        var prior = restored.Where(x => x.Source.SourceLineId == source.SourceLineId).ToArray();
        if (prior.Any(x => x.Source.SourceQuantity != source.SourceQuantity || x.Source.SourceNet != sourceNet
            || x.Source.CurrencyId != journal.CurrencyId || x.Source.SourceDocumentId != documentId || x.Source.FinalizedVersion != source.FinalizedVersion
            || x.Source.SourceDate != source.BusinessDate || x.Source.SourceLineNumber != source.SourceLineNumber
            || x.Source.MoneyProfileId != profile.Profile.ProfileId || x.Source.MoneyProfileVersion != profile.Profile.Version || x.Source.MoneyScale != profile.Scale
            || x.Source.QuantityScale != source.QuantityScale || x.Source.UnitId != source.UnitId || x.Source.UnitProfileId != source.UnitProfileId || x.Source.UnitProfileVersion != source.UnitProfileVersion)) throw Conflict();
        foreach (var previous in prior)
        {
            if (previous.Source.Origin is { } bound)
            {
                var retainedOrigin = origins.SingleOrDefault(x => x.Selection == bound.Selection);
                if (retainedOrigin is null || retainedOrigin.Quantity != bound.Quantity || retainedOrigin.Net != bound.Net
                    || retainedOrigin.AccountId != previous.Source.CurrentAccountId || bound.Selection.Purpose != previous.Source.CurrentPurpose) throw Conflict();
            }
            else if (origins.Count != 0 || previous.Source.CurrentAccountId != originalAccount || previous.Source.CurrentPurpose != currentPurpose) throw Conflict();
        }
        var priorQuantity = prior.Sum(x => x.Source.SelectedQuantity); var priorValue = prior.Sum(x => x.Source.SelectedValue);
        var own = origin is null ? prior : prior.Where(x => x.Source.Origin?.Selection == origin.Selection).ToArray();
        var ownQuantity = own.Sum(x => x.Source.SelectedQuantity); var ownValue = own.Sum(x => x.Source.SelectedValue);
        var value = AccountingFiscalCorrectionRulesV1.NextValue(origin?.Net ?? sourceNet, journal.CurrencyId, profile.Scale,
            origin?.Quantity ?? source.SourceQuantity, ownQuantity, ownValue, selection.Quantity);
        if (value <= 0 || value + priorValue > sourceNet || selection.Quantity + priorQuantity > source.SourceQuantity) throw Conflict();
        var snapshot = new AccountingFiscalCorrectionSourceV1(captured, source.SourceId, documentId, source.SourceLineId,
            source.SourceVersion, source.BusinessDate, source.FinalizedVersion.Value, journalId, voucher.Version, source.SourceLineNumber.Value, source.SourceQuantity, sourceNet,
            journal.CurrencyId, profile.Profile.ProfileId, profile.Profile.Version, profile.Scale, source.UnitId, source.UnitProfileId, source.UnitProfileVersion,
            source.QuantityScale, currentPurpose, selection.TargetPurpose, originalAccount, target, mapped.MappingVersion.Value,
            priorQuantity, priorValue, selection.Quantity, value, "",
            origin is null ? null : new(origin.Selection, origin.Quantity, origin.Net, ownQuantity, ownValue));
        if (Company() != captured) throw Conflict();
        return snapshot with { PreparationVersion = Hash(JsonSerializer.Serialize(new { snapshot, admission.RequestHash,
            originalPostingRule = journal.PostingRuleVersion, approvedCorrectionIds = prior.Select(x => x.ProposalId).Order().ToArray() }, Json)) };
    }
}
