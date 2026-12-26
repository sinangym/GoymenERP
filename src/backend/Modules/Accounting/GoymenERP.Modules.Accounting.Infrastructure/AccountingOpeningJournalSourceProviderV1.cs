using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// Q-19 Şekil B: the opening journal's draft source. It is the ACTIVE approved package's own
/// <see cref="AccountingOpeningJournalV1.SourceKind"/> row (açılış partisi kimliği = <c>sourceId</c>, mizan kaynağı sürümü =
/// <c>sourceVersion</c>), exactly one per source id and currency (ACL-3: one journal per currency). It supplies the approved
/// rule only: the person enters every line and amount; no account, counter account, scope, rate or amount is supplied or
/// defaulted here. Without such a row the source is unavailable and no opening draft can be prepared.
/// </summary>
public sealed class AccountingOpeningJournalSourceProviderV1(
    IAccountingOpeningJournalSourceCatalogV1 catalog,
    ICompanyContext companyContext,
    ICurrentUser currentUser) : INormalJournalDraftServerSourceProviderV1
{
    public async Task<NormalJournalDraftServerSourceV1?> ResolveAsync(Guid companyId, Guid sourceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || sourceId == Guid.Empty || !Current(companyId, out var actor))
        {
            return null;
        }

        var bindings = (await catalog.ListOpeningBindingsAsync(companyId, cancellationToken))
            .Where(binding => binding.SourceId == sourceId).ToArray();
        if (bindings is not [var binding] || binding.Rule.Mirror.CompanyId != companyId
            || !AccountingOpeningJournalV1.IsOpeningPurpose(binding.Rule.PostingPurpose)
            || !Current(companyId, out var after) || after != actor)
        {
            return null;
        }

        return new NormalJournalDraftServerSourceV1(binding.Rule,
            AccountingOpeningJournalCurrencyPolicyV1.JournalCurrencyOf(binding), binding.SourceVersion, binding.OwnerProfileId,
            binding.OwnerProfileVersion);
    }

    private bool Current(Guid companyId, out string actor)
    {
        actor = currentUser.UserId ?? string.Empty;
        return companyContext.IsResolved && companyContext.CompanyId == companyId && currentUser.IsAuthenticated
            && currentUser.CanAccessCompany(companyId) && Guid.TryParse(actor, out var id) && id != Guid.Empty;
    }
}
