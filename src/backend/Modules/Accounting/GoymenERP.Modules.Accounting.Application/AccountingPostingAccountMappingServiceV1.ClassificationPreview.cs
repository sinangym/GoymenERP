using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

public sealed partial class AccountingPostingAccountMappingServiceV1
{
    /// <summary>CLASSIFY-MIN read preparation through the existing Accounting-only mapping authority. Producers cannot
    /// select accounts. Actual mapping setup may be missing: then the preview explicitly needs Accounting review.</summary>
    public async Task<AccountingApiResult<AccountingFiscalClassificationPreviewV1>> PreviewClassificationAsync(
        AccountingFiscalClassificationPreviewRequestV1? request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null || request.SourceId == Guid.Empty || request.SourceLineId == Guid.Empty
            || !CanonicalVersion(request.ExpectedSourceVersion) || request.Quantity <= 0m
            || !AccountingPurchaseLinePurposesV1.IsKnown(request.TargetPurpose))
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        const string permission = AccountingPostingAccountMappingPermissionNamesV1.Read;
        if (!TryContext(out var company, out var actor)
            || !await AuthorizeCapturedAsync(permission, company, actor, cancellationToken)) return ClassificationDenied();
        var reader = classificationSources;
        var resolver = classificationMappings;
        if (reader is null || resolver is null) return ClassificationUnavailable();
        try
        {
            var source = await reader.ReadAsync(company, request.SourceId, request.SourceLineId, cancellationToken);
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken)) return ClassificationDenied();
            if (source is null || !ValidSource(source, company, request)) return ClassificationUnavailable();
            if (source.SourceVersion != request.ExpectedSourceVersion)
                return new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict);
            if (request.Quantity > source.SourceQuantity || decimal.Round(request.Quantity, source.QuantityScale) != request.Quantity)
                return new(AccountingApiStatus.Unprocessable, null, false, AccountingApiCodes.RequestInvalid, "quantity");

            // This previews an inventory-use reclassification. Services and direct expenses are not stock quantities.
            if (source.CurrentPurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)
                || request.TargetPurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale))
                return new(AccountingApiStatus.Unprocessable, null, false, AccountingApiCodes.RequestInvalid, "targetPurpose");
            var current = await Resolve(source.CurrentPurpose);
            var target = await Resolve(request.TargetPurpose);
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken)) return ClassificationDenied();
            // Source/mapping changes during the preview must not publish a mixed snapshot.
            var fresh = await reader.ReadAsync(company, request.SourceId, request.SourceLineId, cancellationToken);
            var freshCurrent = await Resolve(source.CurrentPurpose);
            var freshTarget = await Resolve(request.TargetPurpose);
            cancellationToken.ThrowIfCancellationRequested();
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken)) return ClassificationDenied();
            if (fresh != source || freshCurrent != current || freshTarget != target) return ClassificationUnavailable();
            var mapped = IsMapped(current) && IsMapped(target) && current.MappingVersion == target.MappingVersion;
            var state = mapped ? "MappedPreview" : "NeedsReview";
            // Missing mapping is configuration, never a fabricated 150/153 account or a monetary zero.
            var currentAccount = mapped ? current.AccountId : null;
            var targetAccount = mapped ? target.AccountId : null;
            var version = mapped ? current.MappingVersion : null;
            var hash = AccountingApiService.Sha256(JsonSerializer.Serialize(new
            {
                source, selectedQuantity = request.Quantity.ToString("0.############################", CultureInfo.InvariantCulture), request.TargetPurpose,
                current, target, state,
            }, Json));
            return new(AccountingApiStatus.Ok, new(company, source.SourceId, source.SourceLineId, source.SourceVersion,
                source.UnitId, source.UnitProfileId, source.UnitProfileVersion, source.QuantityScale, source.SourceQuantity, request.Quantity,
                source.CurrentPurpose, request.TargetPurpose, state, currentAccount, targetAccount, version, hash), false, null);

            Task<AccountingPostingAccountMappingResolutionV1> Resolve(string purpose) => resolver.ResolveAsync(
                company, AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, source.BusinessDate,
                AccountingPostingAccountMappingKeysV1.Inventory, itemType: source.ItemType, linePurpose: purpose,
                cancellationToken: cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return ClassificationUnavailable(); }
    }

    private static bool CanonicalVersion(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);
    private static bool ValidSource(AccountingFiscalClassificationSourceV1? source, Guid company,
        AccountingFiscalClassificationPreviewRequestV1 request) => source is not null && source.CompanyId == company
        && source.SourceId == request.SourceId && source.SourceLineId == request.SourceLineId
        && CanonicalVersion(source.SourceVersion) && source.UnitId != Guid.Empty && source.UnitProfileId != Guid.Empty
        && source.UnitProfileVersion > 0 && source.QuantityScale is >= 0 and <= 28 && source.SourceQuantity > 0m
        && decimal.Round(source.SourceQuantity, source.QuantityScale) == source.SourceQuantity && source.BusinessDate != default
        && !string.IsNullOrWhiteSpace(source.ItemType) && source.ItemType.Length <= 128 && source.ItemType == source.ItemType.Trim()
        && AccountingPurchaseLinePurposesV1.IsKnown(source.CurrentPurpose);
    private static bool IsMapped(AccountingPostingAccountMappingResolutionV1? answer) => answer is
        { Kind: AccountingPostingAccountMappingResolutionKindV1.Mapped, AccountId: { } id, MappingVersion: > 0 }
        && id != Guid.Empty && answer.UnavailableReason is null;
    private static AccountingApiResult<AccountingFiscalClassificationPreviewV1> ClassificationDenied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
    private static AccountingApiResult<AccountingFiscalClassificationPreviewV1> ClassificationUnavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);
}
