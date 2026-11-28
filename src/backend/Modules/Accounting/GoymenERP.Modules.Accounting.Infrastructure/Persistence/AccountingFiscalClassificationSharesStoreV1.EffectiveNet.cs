using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingFiscalClassificationSharesStoreV1
{
    private async Task<AccountingFiscalEffectiveNetSnapshotV1> PrepareEffectiveNetAsync(
        AccountingFiscalClassificationSourceV1 source, RecordAccountingFiscalClassificationSharesV1 request,
        CancellationToken token)
    {
        try { return await PrepareEffectiveNetCoreAsync(source, request, token); }
        catch (AccountingAmountScaleException) { throw Conflict(); }
        catch (SettingsPrerequisiteException) { throw Conflict(); }
        catch (ArgumentException) { throw Conflict(); }
        catch (OverflowException) { throw Conflict(); }
    }

    private async Task<AccountingFiscalEffectiveNetSnapshotV1> PrepareEffectiveNetCoreAsync(
        AccountingFiscalClassificationSourceV1 source, RecordAccountingFiscalClassificationSharesV1 request, CancellationToken token)
    {
        if (fiscalMappings is null || fiscalCurrencies is null || fiscalMoney is null
            || source.SourceLineNumber is not > 0 || source.PostingState is not { VoucherId: { } voucherId, VoucherVersion: { } version }
            || request.ExpectedVoucherVersion != version) throw Conflict();
        var voucher = await db.SourceDocumentVoucherDrafts.SingleOrDefaultAsync(x => x.Id == voucherId, token);
        if (voucher is null || voucher.Version != version || voucher.Status != 1 || voucher.JournalId is not null
            || voucher.ApprovedBy is not null || voucher.ApprovedAtUtc is not null
            || voucher.SourceDocumentId != source.SourceDocumentId || voucher.InvoiceId != source.SourceId
            || voucher.FinalizedVersion != source.FinalizedVersion || voucher.DocumentDate != source.BusinessDate
            || voucher.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice) throw Conflict();
        var nativeLines = await db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.DraftId == voucherId)
            .OrderBy(x => x.LineNumber).ToListAsync(token);
        // Bind to the producer's actual LineNo, never infer a quantity or functional amount from the invoice currency.
        var netLines = nativeLines.Where(x => x.SourceLineNumber == source.SourceLineNumber
            && x.MappingKey == AccountingPostingAccountMappingKeysV1.Inventory).ToArray();
        if (netLines.Length == 0 || netLines.Any(x => x.Side != AccountingSourceDocumentSidesV1.Debit || x.Amount <= 0)) throw Conflict();
        var net = netLines.Sum(x => x.Amount);
        var currentEffective = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, voucher, nativeLines, token);
        var currency = MoneyCurrencyCandidatesV1.EnsureWellFormed(await fiscalCurrencies.GetMoneyCurrencyCandidatesAsync(token))
            .Where(x => x.Code == "TRY").ToArray();
        if (currency.Length != 1) throw Conflict();
        var profile = await fiscalMoney.ReadProfileAsync(Company(), currency[0].CurrencyId, voucher.DocumentDate, token);
        var amounts = AccountingFiscalQuantityAllocationV1.Allocate(net, currency[0].CurrencyId, profile.Scale,
            source.SourceQuantity, request.Shares.Select(x => x.Quantity).ToArray());
        var lines = new List<AccountingFiscalEffectiveNetLineV1>();
        for (var i = 0; i < request.Shares.Count; i++)
        {
            if (amounts[i] == 0) continue; // The quantity share remains; native journals never receive a zero-money row.
            var mapped = await fiscalMappings.ResolveAsync(Company(), AccountingPostingAccountMappingPurposesV1.PurchaseInvoice,
                voucher.DocumentDate, AccountingPostingAccountMappingKeysV1.Inventory, source.ItemType,
                request.Shares[i].Purpose, isExport: null, vatRateCode: null, cancellationToken: token);
            if (mapped.Kind != AccountingPostingAccountMappingResolutionKindV1.Mapped || mapped.AccountId is not { } account
                || account == Guid.Empty || mapped.MappingVersion != voucher.MappingVersion) throw Conflict();
            lines.Add(new(account, amounts[i]));
        }
        var snapshot = new AccountingFiscalEffectiveNetSnapshotV1(voucherId, version, voucher.MappingVersion,
            source.SourceLineNumber.Value, net, currency[0].CurrencyId, profile.Profile.ProfileId,
            profile.Profile.Version, profile.Scale, Array.AsReadOnly(lines.ToArray()));
        var versions = AccountingFiscalEffectiveVoucherLinesV1.ReadVersions(voucher.FiscalClassificationVersionsJson);
        // The frozen base voucher consumes any waiting revision; an effective revision replaces that source line only.
        if (versions.TryGetValue(source.SourceLineId, out var consumed) && consumed > request.ExpectedClassificationVersion) throw Conflict();
        versions[source.SourceLineId] = checked(request.ExpectedClassificationVersion + 1);
        voucher.FiscalClassificationVersionsJson = JsonSerializer.Serialize(versions.OrderBy(x => x.Key)
            .ToDictionary(x => x.Key, x => x.Value), Json);
        voucher.Version = checked(version + 1);
        voucher.UpdatedAtUtc = clock.GetUtcNow();
        // Validate the full composed voucher before persisting the new revision or advancing its native CAS token.
        AccountingFiscalEffectiveVoucherLinesV1.ValidateReplacement(currentEffective.Lines, snapshot);
        return snapshot;
    }

    private static bool ValidEffective(AccountingFiscalClassificationRevisionV1 record)
    {
        var value = record.EffectiveNet;
        return value is not null && value.VoucherId != Guid.Empty && value.VoucherVersionBefore > 0
            && record.Source.PostingState is { } state && value.VoucherId == state.VoucherId
            && value.VoucherVersionBefore == state.VoucherVersion
            && value.MappingVersion > 0 && value.SourceLineNumber > 0 && value.SourceLineNumber == record.Source.SourceLineNumber
            && value.SourceNet > 0 && value.CurrencyId != Guid.Empty && value.MoneyProfileId != Guid.Empty
            && value.MoneyProfileVersion > 0 && value.MoneyScale is >= 0 and <= GoymenERP.BuildingBlocks.Monetary.Money.MaximumScale
            && value.Lines is { Count: > 0 and <= 2 }
            && value.Lines.All(x => x is not null && x.AccountId != Guid.Empty && x.Amount > 0
                && decimal.Round(x.Amount, value.MoneyScale) == x.Amount)
            && value.Lines.Sum(x => x.Amount) == value.SourceNet;
    }
}
