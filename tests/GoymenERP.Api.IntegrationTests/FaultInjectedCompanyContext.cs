using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Api.IntegrationTests;

// Test-only fault injection. The production request context remains write-once.
internal sealed class FaultInjectedCompanyContext : ICompanyContext
{
    public bool IsResolved => CompanyId != Guid.Empty;
    public Guid CompanyId { get; private set; }
    public void Set(Guid companyId) => CompanyId = companyId;
}
