using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;
public sealed partial class AccountingFiscalCorrectionStoreV1
{
    private sealed record OriginalPurpose(AccountingFiscalCorrectionOriginSelectionV1 Selection, decimal Quantity, decimal Net, Guid AccountId);
    private async Task<IReadOnlyList<OriginalPurpose>> SplitOrigins(AccountingSourceDocumentVoucherDraftRow voucher,
        AccountingFiscalClassificationSourceV1 source, CancellationToken token)
    {
        var versions = AccountingFiscalEffectiveVoucherLinesV1.ReadVersions(voucher.FiscalClassificationVersionsJson);
        if (!versions.TryGetValue(source.SourceLineId, out var version) || version == 0) return [];
        var row = await db.FiscalClassificationRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.SourceDocumentId == voucher.SourceDocumentId
            && x.SourceLineId == source.SourceLineId && x.Version == version, token) ?? throw Conflict();
        var revision = AccountingFiscalClassificationSharesStoreV1.Restore(row);
        if (revision.Source.SourceId != source.SourceId || revision.Source.FinalizedVersion != source.FinalizedVersion
            || revision.Source.QuantityProof != source.QuantityProof || revision.Source.SourceQuantity != source.SourceQuantity) throw Conflict();
        if (revision.Shares.Count != 2) return [];
        var journal = await db.Journals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == voucher.JournalId, token);
        if (journal is null || journal.CompanyId != Company() || journal.Kind != (int)JournalKind.Original
            || journal.SourceId != source.SourceDocumentId || voucher.CompanyId != Company() || voucher.Status != 2
            || voucher.Id != journal.Id || voucher.InvoiceId != source.SourceId || voucher.SourceDocumentId != source.SourceDocumentId
            || voucher.FinalizedVersion != source.FinalizedVersion || source.SourceLineNumber is not > 0) throw Conflict();
        var native = await db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.DraftId == voucher.Id).OrderBy(x => x.LineNumber).ToArrayAsync(token);
        var effective = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, voucher, native, token);
        var inventory = effective.Lines.Where(x => x.SourceLineNumber == source.SourceLineNumber && x.MappingKey == AccountingPostingAccountMappingKeysV1.Inventory).ToArray();
        if (inventory.Length == 0 || inventory.Any(x => x.Side != AccountingSourceDocumentSidesV1.Debit || x.Amount <= 0)) throw Conflict();
        var total = inventory.Sum(x => x.Amount);
        var profile = await money.ReadProfileAsync(Company(), journal.CurrencyId, source.BusinessDate, token);
        if (revision.EffectiveNet is { } frozen && (frozen.CurrencyId != journal.CurrencyId || frozen.SourceNet != total
            || frozen.MoneyProfileId != profile.Profile.ProfileId || frozen.MoneyProfileVersion != profile.Profile.Version || frozen.MoneyScale != profile.Scale)) throw Conflict();
        // Both native producers retain canonical share order and omit only zero-money rows; never infer an account from its name or a current mapping.
        var amounts = AccountingFiscalQuantityAllocationV1.Allocate(total, journal.CurrencyId, profile.Scale, source.SourceQuantity, revision.Shares.Select(x => x.Quantity).ToArray());
        if (inventory.Length != amounts.Count(x => x > 0)) throw Conflict();
        var result = new List<OriginalPurpose>(); var positive = 0;
        for (var i = 0; i < revision.Shares.Count; i++)
        {
            if (amounts[i] == 0) continue;
            var actual = inventory[positive++];
            if (actual.Amount != amounts[i] || actual.AccountId == Guid.Empty) throw Conflict();
            if (revision.EffectiveNet is { } proof && (proof.Lines.Count != inventory.Length
                || proof.Lines[positive - 1].AccountId != actual.AccountId || proof.Lines[positive - 1].Amount != actual.Amount)) throw Conflict();
            var purpose = revision.Shares[i];
            var digest = Hash(JsonSerializer.Serialize(new { source.CompanyId, source.SourceDocumentId, source.SourceId, source.SourceLineId,
                source.FinalizedVersion, revision.Version, row.RecordHash, voucher.MappingVersion, journal.Id, journal.CurrencyId,
                profile.Profile, profile.Scale, purpose.Purpose, purpose.Quantity, net = actual.Amount, actual.AccountId,
                vector = inventory.Select(x => new { x.AccountId, x.Amount }).ToArray() }, Json));
            result.Add(new(new(version.ToString(CultureInfo.InvariantCulture), purpose.Purpose, digest), purpose.Quantity, actual.Amount, actual.AccountId));
        }
        return result.AsReadOnly();
    }
}
