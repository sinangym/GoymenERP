using System.Reflection;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// AG-006: the shared gate as if its name were catalogued (a known name stands in for it), with synthetic owners: who prepared each
/// instruction, from which order it is, and who sees which order. The Manager alone holds the "all" name. SENTETIK / NOT_ENV.
/// </summary>
internal sealed class LogisticsVisibilityTestGate : IErpAuthorityRevalidationService, ILogisticsRecordOwnerReadV1, ISalesDocumentVisibilityStoreV1,
    IPurchasingDocumentVisibilityStoreV1
{
    public const string AllRecords = ErpPermissions.OrganizationSitesRead;
    public const string Manager = "SENTETIK-manager";

    public HashSet<string> Holders { get; } = [Manager];
    public Dictionary<Guid, LogisticsRecordOwnerV1> Instructions { get; } = [];
    public Dictionary<Guid, Guid> InstructionOf { get; } = [];
    public HashSet<(string Actor, Guid Order)> Orders { get; } = [];
    public string Actor { get; set; } = "";
    public int OwnerReads { get; private set; }
    public int Measures { get; private set; }
    public Action<int>? AfterMeasure { get; set; }
    public bool Fails { get; set; }

    public LogisticsRecordVisibilityV1 Gate(bool withOwners = true) => Bound(withOwners
        ? new LogisticsRecordVisibilityV1(this, this, this, this) : new LogisticsRecordVisibilityV1(this));

    public static LogisticsRecordVisibilityV1 Bound(LogisticsRecordVisibilityV1 gate)
    {
        typeof(LogisticsRecordVisibilityV1).GetProperty("RecordsAllReadPermission", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gate, AllRecords);
        return gate;
    }

    public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
    {
        Assert.Equal(AllRecords, permission);
        var answer = Holders.Contains(Actor) ? PermissionScope.Denied with { IsGranted = true, IsCompanyWide = true } : PermissionScope.Denied;
        AfterMeasure?.Invoke(++Measures);
        return Task.FromResult(answer);
    }

    public Task<IReadOnlyDictionary<Guid, LogisticsRecordOwnerV1>> InstructionOwnersAsync(IReadOnlyCollection<Guid> instructionIds,
        CancellationToken cancellationToken = default)
    {
        OwnerReads++;
        if (Fails) throw new InvalidOperationException("SENTETIK owner outage");
        return Task.FromResult<IReadOnlyDictionary<Guid, LogisticsRecordOwnerV1>>(
            Instructions.Where(pair => instructionIds.Contains(pair.Key)).ToDictionary());
    }

    public Task<Guid?> InstructionOfDispatchNoteAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default) => Of(dispatchNoteId);
    public Task<Guid?> InstructionOfPlanExcessAsync(Guid exceptionId, CancellationToken cancellationToken = default) => Of(exceptionId);
    public Task<Guid?> InstructionOfWeighingDifferenceAsync(Guid recordId, CancellationToken cancellationToken = default) => Of(recordId);

    Task<IReadOnlySet<Guid>> ISalesDocumentVisibilityStoreV1.VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken) => Seen(orderIds, visibility);
    Task<IReadOnlySet<Guid>> IPurchasingDocumentVisibilityStoreV1.VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken) => Seen(orderIds, visibility);

    public Task<IReadOnlyList<Guid>> ListVisibleOrderIdsAsync(RecordVisibilityV1 visibility, int take, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlySet<Guid>> VisibleInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlySet<Guid>> VisibleSubcontractInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlySet<Guid>> VisibleCustomerReturnsAsync(IReadOnlyCollection<Guid> customerReturnIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlySet<Guid>> VisibleServiceOrdersAsync(IReadOnlyCollection<Guid> serviceOrderIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlySet<Guid>> VisibleIncomingInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    private Task<Guid?> Of(Guid id) => Task.FromResult(InstructionOf.TryGetValue(id, out var instruction) ? instruction : (Guid?)null);

    private Task<IReadOnlySet<Guid>> Seen(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility)
    {
        // The owner modules are asked as an own-only actor, whatever the actor holds in them.
        Assert.Equal(RecordVisibilityKindV1.Own, visibility.Kind);
        return Task.FromResult<IReadOnlySet<Guid>>(ids.Where(id => Orders.Any(pair => pair.Order == id && visibility.Sees(pair.Actor))).ToHashSet());
    }
}
