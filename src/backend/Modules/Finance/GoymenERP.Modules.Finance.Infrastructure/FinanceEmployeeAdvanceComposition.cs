using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 3b-2: composes the employee advance ledger with the Settings document number owner, the same way the expense
/// payment receives it (the reservation adapter is Finance-internal). Without the Settings owner the adapter answers
/// unavailable, so a cash record fails closed.
/// </summary>
public static class FinanceEmployeeAdvanceComposition
{
    public static FinanceEmployeeAdvanceServiceV1 Create(IServiceProvider provider)
    {
        var database = provider.GetRequiredService<FinanceDbContext>();
        return new FinanceEmployeeAdvanceServiceV1(database, provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(), provider.GetRequiredService<FinancePermissionPort>(),
            provider.GetRequiredService<IFinanceExpenseClaimEmployeePortV1>(), provider.GetRequiredService<IFinanceExpenseClaimCurrencyPortV1>(),
            provider.GetRequiredService<ISettingsEmployeeAdvancePolicyProviderV1>(), provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(), provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(), provider.GetRequiredService<ICorrelationContext>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(database, provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            provider.GetRequiredService<ISettingsCostCenterReaderV1>(), provider.GetService<IFinanceBankTransactionEvidenceV1>());
    }
}
