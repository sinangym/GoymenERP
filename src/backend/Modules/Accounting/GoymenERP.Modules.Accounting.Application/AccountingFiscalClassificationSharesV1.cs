using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

public static class AccountingFiscalClassificationContractV1
{
    public static bool Valid(RecordAccountingFiscalClassificationSharesV1? request) => request is not null
        && request.SourceId != Guid.Empty && request.SourceLineId != Guid.Empty && request.ExpectedAdmissionVersion > 0
        && request.ExpectedClassificationVersion >= 0 && request.ExpectedVoucherVersion is not <= 0 && long.TryParse(request.ExpectedSourceVersion,
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
        && version > 0 && request.ExpectedSourceVersion == version.ToString(System.Globalization.CultureInfo.InvariantCulture)
        && request.Shares is { Count: > 0 and <= 2 }
        && request.Shares.All(x => x is not null && x.Quantity > 0
            && x.Purpose is AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)
        && request.Shares.Select(x => x.Purpose).Distinct(StringComparer.Ordinal).Count() == request.Shares.Count;
}
public static class AccountingFiscalClassificationPermissionNamesV1
{
    public const string Manage = "accounting.fiscal-classifications.manage";
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingFiscalPurposeQuantityV1(string Purpose, decimal Quantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordAccountingFiscalClassificationSharesV1(Guid SourceId, Guid SourceLineId,
    string ExpectedSourceVersion, long ExpectedAdmissionVersion, long ExpectedClassificationVersion,
    IReadOnlyList<AccountingFiscalPurposeQuantityV1> Shares,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedVoucherVersion = null);
public sealed record AccountingFiscalClassificationRevisionV1(AccountingFiscalClassificationSourceV1 Source,
    long Version, IReadOnlyList<AccountingFiscalPurposeQuantityV1> Shares, string RecordedBy,
    DateTimeOffset RecordedAtUtc, string OriginalCorrelationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingFiscalEffectiveNetSnapshotV1? EffectiveNet = null);
public sealed record AccountingFiscalEffectiveNetLineV1(Guid AccountId, decimal Amount);
/// <summary>Frozen mapped replacement of only this source line's inventory debit. Original tax/payable rows remain native.</summary>
public sealed record AccountingFiscalEffectiveNetSnapshotV1(Guid VoucherId, long VoucherVersionBefore, long MappingVersion,
    int SourceLineNumber, decimal SourceNet, Guid CurrencyId, Guid MoneyProfileId, long MoneyProfileVersion, int MoneyScale,
    IReadOnlyList<AccountingFiscalEffectiveNetLineV1> Lines);
public sealed record AccountingFiscalClassificationWriteV1(AccountingFiscalClassificationRevisionV1 Revision,
    bool IsReplay, string OriginalCorrelationId);
public interface IAccountingFiscalClassificationSharesStoreV1
{
    Task<AccountingFiscalClassificationWorkspaceV1> WorkspaceAsync(int offset,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default)
        => throw new NotSupportedException("Classification workspace owner is unavailable.");
    Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid sourceDocumentId, Guid sourceLineId, CancellationToken token = default);
    Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default);
}

/// <summary>ALS-D132 adapter over exact owner ratios and Money. Cumulative rounded boundaries prevent negative
/// final residuals even when the net is smaller than the number of quantity shares. No tax, FX or inventory valuation.</summary>
public static class AccountingFiscalQuantityAllocationV1
{
    public static IReadOnlyList<decimal> Allocate(decimal totalNet, Guid currencyId, int scale,
        decimal sourceQuantity, IReadOnlyList<decimal> quantities)
    {
        if (totalNet < 0 || sourceQuantity <= 0 || quantities.Count == 0 || quantities.Any(q => q <= 0)
            || quantities.Sum() != sourceQuantity || !Money.TryOf(totalNet, currencyId, scale, out _))
            throw new ArgumentException("Exact source quantity and published money scale are required.");
        AccountingInventoryCostAmountsV1.TryRead(AccountingInventoryCostAmountsV1.FromDecimal(sourceQuantity), out var sourceN, out var sourceD);
        var cumulative = 0m; var previous = 0m; var result = new List<decimal>(quantities.Count);
        foreach (var quantity in quantities)
        {
            cumulative = checked(cumulative + quantity);
            var ratio = AccountingInventoryCostAmountsV1.Multiply(AccountingInventoryCostAmountsV1.FromDecimal(totalNet),
                AccountingInventoryCostAmountsV1.FromDecimal(cumulative));
            AccountingInventoryCostAmountsV1.TryRead(ratio, out var n, out var d);
            var boundary = cumulative == sourceQuantity ? totalNet : Money.Round(n * sourceD, d * sourceN, currencyId, scale).Amount;
            if (boundary < previous || boundary > totalNet) throw new ArgumentException("Allocation cannot conserve the frozen source.");
            result.Add(boundary - previous); previous = boundary;
        }
        return result.AsReadOnly();
    }
}

/// <summary>One native admission consumer. The original admission hash/source stays unchanged; only its unposted
/// inventory-purpose net line is split. Its revision proof is checked again inside the admission transaction.</summary>
public sealed class AccountingFiscalClassificationAdmissionV1(IAccountingFiscalClassificationSharesStoreV1 shares,
    ISettingsMoneyCandidateReader currencies, AccountingAmountScaleVerifier money)
{
    internal async Task<(AccountingSourceDocumentPlanV1 Plan, IReadOnlyDictionary<Guid, long> Versions)> ApplyAsync(
        AccountingSourceDocumentAdmissionRequestV1 request, AccountingSourceDocumentPlanV1 plan, CancellationToken token)
    {
        var versions = new Dictionary<Guid, long>();
        if (request.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice) return (plan, versions);
        var replacements = new Dictionary<int, IReadOnlyList<(string Purpose, decimal Amount)>>();
        foreach (var line in request.Lines.Where(x => x.QuantityProof is not null))
        {
            var proof = line.QuantityProof!;
            var revision = await shares.ReadAsync(request.SourceDocumentId, proof.SourceLineId, token);
            versions.Add(proof.SourceLineId, revision?.Version ?? 0);
            if (revision is null) continue;
            if (revision.Source.SourceDocumentId != request.SourceDocumentId || revision.Source.SourceId != request.InvoiceId
                || revision.Source.FinalizedVersion != request.FinalizedVersion || revision.Source.QuantityProof != proof
                || revision.Source.CurrentPurpose != line.LinePurpose || revision.Source.ItemType != line.ItemType
                || !AccountingSourceDocumentAmountsV1.TryParse(line.Net, out var net))
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Frozen classification source changed.");
            var candidate = MoneyCurrencyCandidatesV1.EnsureWellFormed(await currencies.GetMoneyCurrencyCandidatesAsync(token)).Where(x => x.Code == "TRY").ToArray();
            if (candidate.Length != 1) throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Functional money profile is unavailable.");
            var profile = await money.ReadProfileAsync(request.CompanyId, candidate[0].CurrencyId, request.DocumentDate, token);
            var amounts = AccountingFiscalQuantityAllocationV1.Allocate(net, candidate[0].CurrencyId, profile.Scale,
                proof.Quantity, revision.Shares.Select(x => x.Quantity).ToArray());
            replacements.Add(line.LineNumber, revision.Shares.Select((share, i) => (share.Purpose, amounts[i])).ToArray());
        }
        var changed = new List<AccountingSourceDocumentPlannedLineV1>();
        foreach (var line in plan.Lines)
        {
            if (line.MappingKey != AccountingPostingAccountMappingKeysV1.Inventory || line.SourceLineNumber is not { } number
                || !replacements.TryGetValue(number, out var allocated)) { changed.Add(line); continue; }
            foreach (var share in allocated.Where(x => x.Amount > 0)) changed.Add(line with { LinePurpose = share.Purpose, Amount = share.Amount });
        }
        if (changed.Sum(x => x.Side == AccountingSourceDocumentSidesV1.Debit ? x.Amount : -x.Amount) != 0)
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Classified voucher does not balance.");
        return (new(null, changed), versions);
    }
}
