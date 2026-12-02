using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

// Explicit synthetic lifetime participant extracted from WorkDecisionHostTests.
// It never proves native SQL authority locks or enables unsupported production owners.
internal sealed class SyntheticWorkDecisionDelegationLeaseFactoryV1(
    IWorkDelegationReaderV1 reader, Func<bool> isCurrent,
    Action<string>? observe = null, Action? requireOwnerCompleted = null) : IWorkDecisionDelegationLeaseFactoryV1
{
    public async Task<IWorkDecisionDelegationLeaseV1> OpenAsync(Guid id, IWorkInboxSourceV1 source,
        WorkInboxItemV1 item, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (await reader.FindForActorAsync(id, item, token) is null) throw new WorkDecisionException(403);
        observe?.Invoke("lease.open");
        return new Lease(isCurrent, observe, requireOwnerCompleted);
    }

    private sealed class Lease(Func<bool> isCurrent, Action<string>? observe, Action? requireOwnerCompleted)
        : IWorkDecisionDelegationLeaseV1
    {
        private bool disposed;
        public void RequireCurrent(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.False(disposed);
            if (!isCurrent()) throw new WorkDecisionException(403);
        }
        public void RequireOwnerCompleted(CancellationToken token)
        {
            RequireCurrent(token);
            requireOwnerCompleted?.Invoke();
        }
        public void Dispose()
        {
            Assert.False(disposed); disposed = true; observe?.Invoke("lease.dispose");
        }
    }
}
