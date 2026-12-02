using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The production native delegation lease factory for a manual Work host rig. YOL-D46 (Sinan 2026-12-02): a kind with
/// no native lease proof is refused (503) at the factory's first check, before any owner read or effect, so no
/// connection configuration is consulted for it.
/// </summary>
internal static class ProductionWorkDelegationLeasesV1
{
    public static IWorkDecisionDelegationLeaseFactoryV1 For(ICompanyContext company, ICurrentUser user,
        ICorrelationContext correlation, DbContext nativeOwner) =>
        new WorkDecisionDelegationLeaseFactoryV1(new ConfigurationBuilder().Build(), company, user, correlation,
            Options.Create(new WorkDelegationOptionsV1 { Enabled = true }), TimeProvider.System, nativeOwner);
}
