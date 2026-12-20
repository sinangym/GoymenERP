using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.FinanceRuntime;

/// <summary>
/// İP-15 (Sinan #1189 7874130749) host composition of the expense claim: the Organization employee list and the Document
/// Vault receipt adapted to Finance's consumer ports. Finance never reads another module's tables.
/// </summary>
public static class FinanceExpenseClaimHostV1
{
    public static IServiceCollection AddFinanceExpenseClaimsV1(this IServiceCollection services)
    {
        services.AddScoped<IFinanceExpenseClaimEmployeePortV1, OrganizationFinanceExpenseClaimEmployeePortV1>();
        services.AddScoped<IFinanceExpenseClaimReceiptPortV1, DocumentsFinanceExpenseClaimReceiptPortV1>();
        services.AddScoped<IFinanceExpenseClaimServiceV1>(provider => new FinanceExpenseClaimServiceV1(
            provider.GetRequiredService<FinanceDbContext>(), provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(), provider.GetRequiredService<FinancePermissionPort>(),
            provider.GetRequiredService<IFinanceExpenseClaimEmployeePortV1>(),
            provider.GetRequiredService<IFinanceExpenseClaimReceiptPortV1>(),
            provider.GetRequiredService<IFinanceExpenseItemCatalog>(),
            provider.GetRequiredService<ISettingsCostCenterReaderV1>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            Currencies, provider.GetRequiredService<IAuditEventCollector>(),
            provider.GetRequiredService<ICorrelationContext>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>()));
        return services;
    }

    /// <summary>The Settings money currencies (a profile is still required per currency, operation and date).</summary>
    public static IReadOnlyList<FinanceExpenseClaimChoiceV1> Currencies { get; } = MoneyProfileAuthoringCatalogV1.Currencies
        .Select(currency => new FinanceExpenseClaimChoiceV1(currency.CurrencyId, currency.Code, currency.DisplayLabel)).ToArray();
}

/// <summary>The Organization employee reader adapted to Finance (the reader applies the company/actor check itself).</summary>
public sealed class OrganizationFinanceExpenseClaimEmployeePortV1(IOrganizationEmployeeReaderV1 reader)
    : IFinanceExpenseClaimEmployeePortV1
{
    public async Task<FinanceExpenseClaimEmployeeAnswerV1> GetAsync(Guid companyId, Guid employeeId,
        CancellationToken cancellationToken) => Map(await Guard(() => reader.GetAsync(companyId, employeeId, cancellationToken)));

    public async Task<FinanceExpenseClaimEmployeeAnswerV1> FindByUserAsync(Guid companyId, Guid userId,
        CancellationToken cancellationToken) => Map(await Guard(() => reader.FindByUserAsync(companyId, userId, cancellationToken)));

    public async Task<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?> ListActiveAsync(Guid companyId,
        CancellationToken cancellationToken)
    {
        try
        {
            var list = await reader.ListActiveAsync(companyId, cancellationToken);
            return list?.Select(Of).ToArray();
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static async Task<OrganizationEmployeeLookupV1> Guard(Func<Task<OrganizationEmployeeLookupV1>> read)
    {
        try { return await read(); }
        catch (UnauthorizedAccessException) { return new(OrganizationEmployeeLookupOutcomeV1.Unavailable, null); }
    }

    private static FinanceExpenseClaimEmployeeAnswerV1 Map(OrganizationEmployeeLookupV1 lookup) => lookup switch
    {
        { Outcome: OrganizationEmployeeLookupOutcomeV1.Found, Employee: { } employee } =>
            new(FinanceExpenseClaimEmployeeOutcomeV1.Found, Of(employee)),
        { Outcome: OrganizationEmployeeLookupOutcomeV1.Inactive, Employee: { } employee } =>
            new(FinanceExpenseClaimEmployeeOutcomeV1.Inactive, Of(employee)),
        { Outcome: OrganizationEmployeeLookupOutcomeV1.NotFound } => new(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null),
        _ => new(FinanceExpenseClaimEmployeeOutcomeV1.Unavailable, null),
    };

    private static FinanceExpenseClaimEmployeeV1 Of(OrganizationEmployeeV1 employee) =>
        new(employee.Id, employee.Code, employee.Name, employee.UserId, employee.Active);
}

/// <summary>
/// The receipt is a clean, downloadable version of a document whose vault owner is THIS claim (<c>finance.expense-claim</c>)
/// in the context company, with the exact hash; read through the actor's own vault authority.
/// </summary>
public sealed class DocumentsFinanceExpenseClaimReceiptPortV1(IDocumentService documents, ICompanyContext company,
    ICurrentUser user) : IFinanceExpenseClaimReceiptPortV1
{
    public async Task<ReadOutcome> CheckAsync(FinanceContext context, Guid claimId, FinanceExpenseClaimReceiptV1 receipt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same()) return ReadOutcome.Denied;
        if (claimId == Guid.Empty || receipt.DocumentId == Guid.Empty || receipt.VersionNo is < 1 or int.MaxValue)
            return ReadOutcome.NotFound;
        try
        {
            var result = await documents.ListVersionsAsync(receipt.DocumentId, 1,
                checked(receipt.VersionNo + 1).ToString(CultureInfo.InvariantCulture), cancellationToken);
            if (!Same()) return ReadOutcome.Denied;
            if (result.DocumentId != receipt.DocumentId || result.Versions is not { Count: 1 }) return ReadOutcome.NotFound;
            var version = result.Versions[0];
            return version.Id == receipt.DocumentId && version.CompanyId == context.CompanyId
                && version.VersionNo == receipt.VersionNo && version.Downloadable
                && string.Equals(version.Sha256, receipt.Sha256, StringComparison.OrdinalIgnoreCase)
                && version.OwnerKind == DocumentOwnerLinkKindsV1.FinanceExpenseClaim && version.OwnerId == claimId
                ? ReadOutcome.Found : ReadOutcome.NotFound;
        }
        catch (DocumentServiceException exception)
        { return exception.Status switch { 401 or 403 => ReadOutcome.Denied, 404 => ReadOutcome.NotFound, _ => ReadOutcome.Unavailable }; }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { return ReadOutcome.Unavailable; }

        bool Same() => company.IsResolved && company.CompanyId == context.CompanyId && user.IsAuthenticated
            && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
    }
}
