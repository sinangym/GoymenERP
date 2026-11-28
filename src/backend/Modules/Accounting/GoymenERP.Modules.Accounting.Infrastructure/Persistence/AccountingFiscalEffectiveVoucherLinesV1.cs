using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Read-only composition over native immutable base lines and the voucher's exact retained revision pointers.
/// Neither historical line rows nor source invoice amounts are rewritten.</summary>
internal static class AccountingFiscalEffectiveVoucherLinesV1
{
    internal sealed record Result(IReadOnlyList<AccountingSourceDocumentVoucherDraftLineRow> Lines,
        IReadOnlyList<AccountingFiscalEffectiveNetSnapshotV1> Snapshots);

    internal static Dictionary<Guid, long> ReadVersions(string? json)
    {
        if (json is null) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Refuse();
            var result = new Dictionary<Guid, long>();
            foreach (var field in doc.RootElement.EnumerateObject())
                if (!Guid.TryParseExact(field.Name, "D", out var id) || id == Guid.Empty
                    || field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt64(out var version)
                    || version < 0 || !result.TryAdd(id, version)) throw Refuse();
            return result;
        }
        catch (JsonException) { throw Refuse(); }
    }

    internal static async Task<Result> ReadAsync(AccountingDbContext db, AccountingSourceDocumentVoucherDraftRow voucher,
        IReadOnlyList<AccountingSourceDocumentVoucherDraftLineRow> originals, CancellationToken token)
    {
        var versions = ReadVersions(voucher.FiscalClassificationVersionsJson);
        var replacements = new Dictionary<int, AccountingFiscalEffectiveNetSnapshotV1>();
        foreach (var (lineId, version) in versions.Where(x => x.Value > 0))
        {
            var stored = await db.FiscalClassificationRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == voucher.CompanyId
                && x.SourceDocumentId == voucher.SourceDocumentId && x.SourceLineId == lineId && x.Version == version, token)
                ?? throw Refuse();
            var revision = AccountingFiscalClassificationSharesStoreV1.Restore(stored);
            if (revision.Source.SourceId != voucher.InvoiceId || revision.Source.FinalizedVersion != voucher.FinalizedVersion)
                throw Refuse();
            // A waiting revision was consumed when the native base lines were created; it is not applied twice.
            if (revision.EffectiveNet is not { } snapshot) continue;
            if (voucher.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice || snapshot.VoucherId != voucher.Id
                || snapshot.MappingVersion != voucher.MappingVersion || snapshot.VoucherVersionBefore >= voucher.Version
                || !replacements.TryAdd(snapshot.SourceLineNumber, snapshot)) throw Refuse();
        }
        if (replacements.Count == 0) return new(originals, []); // Preserve legacy/native views without an effective revision.
        var composed = originals.OrderBy(x => x.LineNumber).ToList();
        foreach (var replacement in replacements.Values.OrderBy(x => x.SourceLineNumber))
            composed = Replace(composed, replacement);
        RequireBalanced(composed);
        // Presentation and native posting use one deterministic order; originals retain their stored numbers.
        var numbered = composed.Select((line, index) => Copy(line, index + 1)).ToArray();
        return new(Array.AsReadOnly(numbered), Array.AsReadOnly(replacements.Values.ToArray()));
    }

    internal static void ValidateReplacement(IReadOnlyList<AccountingSourceDocumentVoucherDraftLineRow> originals,
        AccountingFiscalEffectiveNetSnapshotV1 snapshot) => RequireBalanced(Replace(originals, snapshot));

    private static void RequireBalanced(IReadOnlyList<AccountingSourceDocumentVoucherDraftLineRow> lines)
    {
        if (lines.Count == 0 || lines.Any(x => x.Amount <= 0 || x.Side is not (AccountingSourceDocumentSidesV1.Debit or AccountingSourceDocumentSidesV1.Credit))
            || lines.Sum(x => x.Side == AccountingSourceDocumentSidesV1.Debit ? x.Amount : -x.Amount) != 0) throw Refuse();
    }

    private static List<AccountingSourceDocumentVoucherDraftLineRow> Replace(
        IReadOnlyList<AccountingSourceDocumentVoucherDraftLineRow> originals, AccountingFiscalEffectiveNetSnapshotV1 snapshot)
    {
        var selected = originals.Where(x => x.SourceLineNumber == snapshot.SourceLineNumber
            && x.MappingKey == AccountingPostingAccountMappingKeysV1.Inventory).ToArray();
        if (selected.Length == 0 || selected.Any(x => x.Side != AccountingSourceDocumentSidesV1.Debit || x.Amount <= 0)
            || selected.Sum(x => x.Amount) != snapshot.SourceNet || snapshot.Lines.Sum(x => x.Amount) != snapshot.SourceNet)
            throw Refuse();
        var result = new List<AccountingSourceDocumentVoucherDraftLineRow>();
        var replaced = false;
        foreach (var line in originals)
        {
            if (line.SourceLineNumber != snapshot.SourceLineNumber || line.MappingKey != AccountingPostingAccountMappingKeysV1.Inventory)
            { result.Add(line); continue; }
            if (replaced) continue;
            replaced = true;
            result.AddRange(snapshot.Lines.Select(x => new AccountingSourceDocumentVoucherDraftLineRow
            {
                CompanyId = line.CompanyId, DraftId = line.DraftId, LineNumber = line.LineNumber,
                MappingKey = line.MappingKey, Side = line.Side, AccountId = x.AccountId, Amount = x.Amount,
                SourceLineNumber = line.SourceLineNumber, VatRateCode = line.VatRateCode,
            }));
        }
        return result;
    }

    private static AccountingSourceDocumentVoucherDraftLineRow Copy(AccountingSourceDocumentVoucherDraftLineRow line, int number) => new()
    {
        CompanyId = line.CompanyId, DraftId = line.DraftId, LineNumber = number, MappingKey = line.MappingKey,
        Side = line.Side, AccountId = line.AccountId, Amount = line.Amount, SourceLineNumber = line.SourceLineNumber, VatRateCode = line.VatRateCode,
    };
    private static AccountingStoreException Refuse() => new(AccountingStoreCodes.ConcurrentChange,
        "Retained fiscal classification does not match the native voucher.");
}
