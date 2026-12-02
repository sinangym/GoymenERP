using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>Narrow current-user write authority. No role assignments, posting-mapping mutation or journal approval.</summary>
public sealed partial class AccountingFiscalClassificationServiceV1(IAccountingFiscalClassificationSharesStoreV1 store,
    ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation)
{
    private sealed class Denied : Exception { }
    public async Task<AccountingApiResult<AccountingFiscalClassificationWriteV1>> RecordAsync(
        RecordAccountingFiscalClassificationSharesV1 request, string key, CancellationToken token = default)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.IsAuthenticated
            || !Guid.TryParse(user.UserId, out var actor) || actor == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        var companyId = company.CompanyId; var actorId = user.UserId;
        if (!AccountingFiscalClassificationContractV1.Valid(request) || string.IsNullOrWhiteSpace(key) || key.Length > 128 || key != key.Trim() || key.Any(char.IsControl) || key.Contains(',')
            || !correlation.IsResolved || string.IsNullOrWhiteSpace(correlation.CorrelationId))
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        async Task Fence(CancellationToken ct)
        {
            var measured = await authority.RevalidatePermissionScopeAsync(AccountingFiscalClassificationPermissionNamesV1.Manage, companyId, ct);
            ct.ThrowIfCancellationRequested();
            if (measured is not { IsGranted: true, IsCompanyWide: true } || !company.IsResolved || company.CompanyId != companyId
                || !user.IsAuthenticated || user.UserId != actorId || !user.CanAccessCompany(companyId)) throw new Denied();
        }
        try
        {
            await Fence(token);
            var measured = await authority.RevalidatePermissionScopeAsync(AccountingFiscalClassificationPermissionNamesV1.Manage, companyId, token);
            await Fence(token);
            if (measured is not { IsGranted: true, IsCompanyWide: true }) throw new Denied();
            var metadata = new AccountingCommandMetadata(actorId, AccountingFiscalClassificationPermissionNamesV1.Manage,
                measured.RoleCodes.Order(StringComparer.Ordinal).ToArray(), correlation.CorrelationId, correlation.CausationId,
                key, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
            var receipt = await store.RecordAsync(request, metadata, Fence, token);
            // A release fence can fail after commit; the client must preserve its original request/key on denial.
            await Fence(token);
            return new(AccountingApiStatus.Ok, receipt, receipt.IsReplay, null, OriginalCorrelationId: receipt.OriginalCorrelationId);
        }
        catch (Denied) { return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied); }
        catch (AccountingStoreException error)
        { return new(AccountingApiStatus.Conflict, null, false, error.Code); }
    }
}
