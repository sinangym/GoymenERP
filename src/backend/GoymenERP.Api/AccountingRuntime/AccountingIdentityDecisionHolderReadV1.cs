using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Identity.Application.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// S9p lockout: Accounting's question "who holds this decision permission company-wide now" answered from Identity's existing
/// permission holder list (the port Work's approval follow-up uses). Only user ids reach Accounting, which publishes nothing of
/// them but the fixed <c>no_eligible_approver</c> code. Any refusal or an over-limit list is unavailable (null): no lockout code
/// is guessed. Scoped holders never decide a reversal (D11), so they are left out.
/// </summary>
internal sealed class AccountingIdentityDecisionHolderReadV1(IPermissionHolderListPortV1 identity) : IAccountingDecisionHolderReadV1
{
    public async Task<IReadOnlyList<Guid>?> CompanyWideHoldersAsync(Guid companyId, string permission,
        CancellationToken cancellationToken = default)
    {
        var answer = await identity.ListAsync(new PermissionHolderListRequestV1(companyId, permission), cancellationToken);
        return answer.Outcome != UserDirectoryOutcomeV1.Found
            ? null
            : [.. answer.Holders.Where(holder => holder.IsCompanyWide && holder.UserId != Guid.Empty).Select(holder => holder.UserId)];
    }
}

internal static class AccountingDecisionHolderReadHost
{
    public static IServiceCollection AddAccountingDecisionHolderRead(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAccountingDecisionHolderReadV1, AccountingIdentityDecisionHolderReadV1>();
        return services;
    }
}
