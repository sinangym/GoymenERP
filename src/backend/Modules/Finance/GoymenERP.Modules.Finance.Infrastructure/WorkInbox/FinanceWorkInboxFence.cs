using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31): the fence every Finance Work inbox source applies before and after its read. The server-resolved company
/// and the authenticated user must be the context's, the user must still reach the company, and the source's approver
/// permission must be granted company-wide as it stands now. Anything else is a refusal without items.
/// </summary>
internal sealed class FinanceWorkInboxFence(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority)
{
    /// <summary>The short reference the Finance screens show for an identity (first eight characters, lowercase).</summary>
    internal const int ShortReferenceLength = 8;

    /// <summary>Null when the caller may read; otherwise the outcome to return.</summary>
    public async Task<WorkInboxSourceResultV1?> CheckAsync(
        WorkInboxSourceContextV1 context,
        string permission,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return WorkInboxSourceResultV1.Denied();
        }

        try
        {
            var scope = await authority.RevalidatePermissionScopeAsync(permission, context.CompanyId, cancellationToken);
            return scope.IsGranted && scope.IsCompanyWide && SameContext(context) ? null : WorkInboxSourceResultV1.Denied();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return WorkInboxSourceResultV1.Unavailable();
        }
    }

    public bool SameContext(WorkInboxSourceContextV1 context) =>
        context.CompanyId != Guid.Empty
        && !string.IsNullOrWhiteSpace(context.UserId)
        && companyContext.IsResolved
        && companyContext.CompanyId == context.CompanyId
        && currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, context.UserId, StringComparison.Ordinal)
        && currentUser.CanAccessCompany(context.CompanyId);

    public static string ShortReference(Guid id) =>
        id.ToString("D", CultureInfo.InvariantCulture)[..ShortReferenceLength];

    public static string Link(string basePath, Guid id) =>
        basePath + "/" + id.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>
    /// An exactly representable Decimal for existing owner calculations. TryParse can succeed after losing significant
    /// digits; the retained exact Finance text must still equal its roundtrip, otherwise the caller stays unavailable.
    /// </summary>
    public static bool TryAmount(string? text, out decimal value)
    {
        value = default;
        if (!TryAmountText(text, out var exact)
            || !decimal.TryParse(exact, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var parsed)
            || !string.Equals(exact, WorkInboxRulesV1.Decimal(parsed), StringComparison.Ordinal))
            return false;
        value = parsed;
        return true;
    }

    /// <summary>Canonical retained evidence without a Decimal conversion, money calculation or inferred scale.</summary>
    public static bool TryAmountText(string? text, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrEmpty(text)) return false;
        var negative = text[0] == '-';
        var magnitude = text[0] is '-' or '+' ? text[1..] : text;
        if (!FinanceExactDecimalText.TryParseNonNegative(magnitude, out var amount)) return false;
        var canonical = amount.Text;
        if (canonical.IndexOf('.') >= 0) canonical = canonical.TrimEnd('0').TrimEnd('.');
        value = negative && !amount.IsZero ? "-" + canonical : canonical;
        if (WorkInboxRulesV1.IsValidDecimalText(value)) return true;
        value = string.Empty;
        return false;
    }

    /// <summary>
    /// WRK-03: the follow-up's company check (no user: the scheduler resolves the company). True only while the server-resolved
    /// company is <paramref name="companyId"/>.
    /// </summary>
    public bool SameCompany(Guid companyId) =>
        companyId != Guid.Empty && companyContext.IsResolved && companyContext.CompanyId == companyId;
}
