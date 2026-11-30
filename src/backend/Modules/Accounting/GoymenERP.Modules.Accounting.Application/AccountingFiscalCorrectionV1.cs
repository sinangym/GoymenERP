using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingFiscalCorrectionSelectionV1(Guid SourceId, Guid SourceLineId, string ExpectedSourceVersion,
    decimal Quantity, string TargetPurpose,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingFiscalCorrectionOriginSelectionV1? Origin = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingFiscalCorrectionOriginSelectionV1(string ClassificationVersion, string Purpose, string ProofDigest);
public sealed record AccountingFiscalCorrectionOriginProofV1(AccountingFiscalCorrectionOriginSelectionV1 Selection,
    decimal Quantity, decimal Net, decimal PreviouslyCorrectedQuantity, decimal PreviouslyCorrectedValue);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProposeAccountingFiscalCorrectionV1(Guid ProposalId, AccountingFiscalCorrectionSelectionV1 Selection,
    string ExpectedPreparationVersion, Guid PeriodId, DateOnly AccountingDate, string Reason);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideAccountingFiscalCorrectionV1(long ExpectedVersion, bool Approve, string Reason);
/// <summary>Immutable original posted quantity/value, never current average or a stock revaluation.</summary>
public sealed record AccountingFiscalCorrectionSourceV1(Guid CompanyId, Guid SourceId, Guid SourceDocumentId, Guid SourceLineId,
    string SourceVersion, DateOnly SourceDate, long FinalizedVersion, Guid JournalId, long VoucherVersion, int SourceLineNumber, decimal SourceQuantity, decimal SourceNet,
    Guid CurrencyId, Guid MoneyProfileId, long MoneyProfileVersion, int MoneyScale, Guid UnitId, Guid UnitProfileId,
    long UnitProfileVersion, int QuantityScale, string CurrentPurpose, string TargetPurpose, Guid CurrentAccountId,
    Guid TargetAccountId, long TargetMappingVersion, decimal PreviouslyCorrectedQuantity, decimal PreviouslyCorrectedValue,
    decimal SelectedQuantity, decimal SelectedValue, string PreparationVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingFiscalCorrectionOriginProofV1? Origin = null);
public sealed record AccountingFiscalCorrectionViewV1(Guid ProposalId, long Version, string Status,
    AccountingFiscalCorrectionSourceV1 Source, Guid PeriodId, DateOnly AccountingDate, string Reason,
    string PreparedBy, DateTimeOffset PreparedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc,
    string? DecisionReason, Guid? CorrectionJournalId, string ExternalReconciliationState, string OriginalCorrelationId);
public sealed record AccountingFiscalCorrectionWriteV1(AccountingFiscalCorrectionViewV1 Proposal, bool IsReplay, string OriginalCorrelationId);
public sealed record AccountingFiscalCorrectionCandidateV1(Guid SourceId, Guid SourceLineId, string SourceVersion, Guid JournalId,
    string? InvoiceNumber, int SourceLineNumber, string SourceQuantity, Guid UnitId, string CurrentPurpose,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingFiscalCorrectionOriginSelectionV1? Origin = null);
public sealed record AccountingFiscalCorrectionCandidatesV1(IReadOnlyList<AccountingFiscalCorrectionCandidateV1> Items, int? NextOffset);
public sealed record AccountingFiscalCorrectionExternalFollowUpV1(Guid ProposalId, Guid SourceJournalId, Guid CorrectionJournalId,
    string SourceReference, DateTimeOffset WaitingSinceUtc, string State, string Link);
public sealed record AccountingFiscalCorrectionExternalFollowUpPageV1(IReadOnlyList<AccountingFiscalCorrectionExternalFollowUpV1> Items, int? NextOffset);
public sealed record AccountingFiscalCorrectionPageV1(IReadOnlyList<AccountingFiscalCorrectionViewV1> Items, int? NextOffset);
public interface IAccountingFiscalCorrectionStoreV1
{
    Task<AccountingFiscalCorrectionExternalFollowUpPageV1> ExternalFollowUpsAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionCandidatesV1> CandidatesAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionSourceV1> PreviewAsync(AccountingFiscalCorrectionSelectionV1 selection,
        Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionViewV1?> ReadAsync(Guid proposalId, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionPageV1> PendingAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionWriteV1> ProposeAsync(ProposeAccountingFiscalCorrectionV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingFiscalCorrectionWriteV1> DecideAsync(Guid proposalId, DecideAccountingFiscalCorrectionV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
}
public static class AccountingFiscalCorrectionRulesV1
{
    public const string PreparePermission = AccountingFiscalClassificationPermissionNamesV1.Manage;
    public const string ApprovePermission = ErpPermissions.AccountingNormalJournalDraftApprove;
    public const string ProposeCommand = "accounting.fiscal-correction.propose.v1";
    public const string DecideCommand = "accounting.fiscal-correction.decide.v1";
    public const string ExternalPending = "ExternalProofPending";
    public static bool Valid(AccountingFiscalCorrectionSelectionV1? selection) => selection is not null
        && selection.SourceId != Guid.Empty && selection.SourceLineId != Guid.Empty && selection.Quantity > 0
        && long.TryParse(selection.ExpectedSourceVersion, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var version) && version > 0
        && version.ToString(System.Globalization.CultureInfo.InvariantCulture) == selection.ExpectedSourceVersion
        && selection.TargetPurpose is Contracts.AccountingPurchaseLinePurposesV1.ProductionInput or Contracts.AccountingPurchaseLinePurposesV1.Resale
        && (selection.Origin is null || ValidOrigin(selection.Origin) && selection.Origin.Purpose != selection.TargetPurpose);
    public static bool ValidOrigin(AccountingFiscalCorrectionOriginSelectionV1? origin) => origin is not null
        && long.TryParse(origin.ClassificationVersion, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
        && version > 0 && origin.ClassificationVersion == version.ToString(System.Globalization.CultureInfo.InvariantCulture)
        && origin.Purpose is Contracts.AccountingPurchaseLinePurposesV1.ProductionInput or Contracts.AccountingPurchaseLinePurposesV1.Resale
        && origin.ProofDigest is { Length: 64 } && origin.ProofDigest.All(x => x is >= '0' and <= '9' or >= 'a' and <= 'f');
    /// <summary>ALS-D134 cumulative boundaries reuse the native quantity allocation and approved currency rounding.
    /// Previous amount must be exactly the previously approved boundary; no recalculation of historical effects.</summary>
    public static decimal NextValue(decimal sourceNet, Guid currencyId, int scale, decimal sourceQuantity,
        decimal priorQuantity, decimal priorValue, decimal selectedQuantity)
    {
        if (sourceQuantity <= 0 || priorQuantity < 0 || priorValue < 0 || selectedQuantity <= 0
            || priorQuantity + selectedQuantity > sourceQuantity) throw new ArgumentException("Source quantity exceeded.");
        var quantities = new List<decimal>(); if (priorQuantity > 0) quantities.Add(priorQuantity);
        quantities.Add(selectedQuantity); var remaining = sourceQuantity - priorQuantity - selectedQuantity;
        if (remaining > 0) quantities.Add(remaining);
        var values = AccountingFiscalQuantityAllocationV1.Allocate(sourceNet, currencyId, scale, sourceQuantity, quantities);
        if ((priorQuantity > 0 ? values[0] : 0m) != priorValue) throw new ArgumentException("Retained value does not match its original source boundary.");
        return values[priorQuantity > 0 ? 1 : 0];
    }
}
/// <summary>Human-only native correction owner. Ordinary journal self-approval exceptions never apply to this family.</summary>
public sealed class AccountingFiscalCorrectionServiceV1(IAccountingFiscalCorrectionStoreV1 store, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation)
{
    private sealed class Denied : Exception { }
    private sealed class Missing : Exception { }
    public Task<AccountingApiResult<AccountingFiscalCorrectionExternalFollowUpPageV1>> ExternalFollowUpsAsync(int offset, CancellationToken token = default) =>
        Read(AccountingFiscalCorrectionRulesV1.PreparePermission, fence => store.ExternalFollowUpsAsync(offset, fence, token), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionCandidatesV1>> CandidatesAsync(int offset, CancellationToken token = default) =>
        Read(AccountingFiscalCorrectionRulesV1.PreparePermission, fence => store.CandidatesAsync(offset, fence, token), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionSourceV1>> PreviewAsync(AccountingFiscalCorrectionSelectionV1 request,
        CancellationToken token = default) => Read(AccountingFiscalCorrectionRulesV1.PreparePermission, fence => store.PreviewAsync(request, fence, token), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionViewV1>> ReadAsync(Guid id, CancellationToken token = default) =>
        Read(AccountingFiscalCorrectionRulesV1.ApprovePermission, async fence => await store.ReadAsync(id, fence, token) ?? throw new Missing(), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionPageV1>> PendingAsync(int offset = 0, CancellationToken token = default) =>
        Read(AccountingFiscalCorrectionRulesV1.ApprovePermission, fence => store.PendingAsync(offset, fence, token), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionWriteV1>> ProposeAsync(ProposeAccountingFiscalCorrectionV1 request,
        string key, CancellationToken token = default) => Write(AccountingFiscalCorrectionRulesV1.PreparePermission, key,
            (metadata, fence) => store.ProposeAsync(request, metadata, fence, token), token);
    public Task<AccountingApiResult<AccountingFiscalCorrectionWriteV1>> DecideAsync(Guid id, DecideAccountingFiscalCorrectionV1 request,
        string key, CancellationToken token = default) => Write(AccountingFiscalCorrectionRulesV1.ApprovePermission, key,
            (metadata, fence) => store.DecideAsync(id, request, metadata, fence, token), token,
            requireAccountingManager: request is { Approve: true });
    private static bool Allows(PermissionScope? scope, bool requireAccountingManager) =>
        scope is { IsGranted: true, IsCompanyWide: true }
        && (!requireAccountingManager || scope.RoleCodes is not null
            && scope.RoleCodes.Any(role => string.Equals(role, ErpPersonaRoleCodes.AccountingManager, StringComparison.Ordinal)));
    private async Task<AccountingApiResult<T>> Read<T>(string permission, Func<Func<CancellationToken, Task>, Task<T>> run,
        CancellationToken token, bool requireAccountingManager = false) where T : class
    {
        var companyId = company.CompanyId; var actor = user.UserId;
        async Task Fence(CancellationToken ct) { var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, ct);
            ct.ThrowIfCancellationRequested(); if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId
                || !user.IsAuthenticated || user.UserId != actor || !Guid.TryParse(actor, out var id) || id == Guid.Empty
                || !user.CanAccessCompany(companyId) || !Allows(scope, requireAccountingManager)) throw new Denied(); }
        try { await Fence(token); var result = await run(Fence); await Fence(token); return new(AccountingApiStatus.Ok, result, false, null); }
        catch (Denied) { return new(AccountingApiStatus.Denied, default, false, AccountingApiCodes.AuthorityDenied); }
        catch (Missing) { return new(AccountingApiStatus.NotFound, default, false, null); }
        catch (AccountingStoreException error) { return new(AccountingApiStatus.Conflict, default, false, error.Code); }
        catch (ArgumentException) { return new(AccountingApiStatus.Invalid, default, false, AccountingApiCodes.RequestInvalid); }
        catch (GoymenERP.Modules.Accounting.Domain.AccountingDomainException error) { return new(AccountingApiStatus.Unprocessable, default, false, error.Code); }
        catch (AccountingAmountScaleException error) { return new(AccountingApiStatus.Unprocessable, default, false, error.Code); }
    }
    private async Task<AccountingApiResult<AccountingFiscalCorrectionWriteV1>> Write(string permission, string key,
        Func<AccountingCommandMetadata, Func<CancellationToken, Task>, Task<AccountingFiscalCorrectionWriteV1>> run,
        CancellationToken token, bool requireAccountingManager = false)
    {
        var result = await Read(permission, async fence => {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || key != key.Trim() || key.Any(char.IsControl) || key.Contains(',')
                || !correlation.IsResolved || string.IsNullOrWhiteSpace(correlation.CorrelationId)) throw new ArgumentException("Native command metadata required.");
            var scope = await authority.RevalidatePermissionScopeAsync(permission, company.CompanyId, token);
            // ROL-D26 / ALS-D134: an approval needs current Identity-owned MUHM evidence,
            // including retries. Audit metadata alone never establishes this authority.
            if (requireAccountingManager && !Allows(scope, true)) throw new Denied();
            await fence(token);
            return await run(new(user.UserId!, permission, scope.RoleCodes.Order(StringComparer.Ordinal).ToArray(), correlation.CorrelationId,
                correlation.CausationId, key, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent), fence);
        }, token, requireAccountingManager);
        return result.Resource is { } resource ? result with { IsReplay = resource.IsReplay, OriginalCorrelationId = resource.OriginalCorrelationId } : result;
    }
}

/// <summary>Accounting-owned proof of one actual still-pending correction. This is not a public source selector.</summary>
public sealed record AccountingFiscalCorrectionPendingSourceProofV1(Guid CompanyId, Guid ProposalId, Guid SourceId,
    Guid SourceLineId, string ExpectedSourceVersion, string PreparationVersion);
public interface IAccountingFiscalCorrectionPendingSourceReadV1
{
    Task<AccountingFiscalCorrectionPendingSourceProofV1?> ReadPendingSourceAsync(Guid companyId, Guid proposalId, CancellationToken token = default);
}
public interface IAccountingFiscalCorrectionDecisionSourceReaderV1
{
    Task<Contracts.AccountingFiscalClassificationSourceV1?> ReadForPendingCorrectionAsync(Guid companyId, Guid proposalId, CancellationToken token = default);
}
