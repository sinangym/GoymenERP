using System.Data.Common;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.PriceLists;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using GoymenERP.Modules.Work.Infrastructure.ApprovalFollowUp;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.WorkRuntime;

// A lifetime participant, not an authorization boolean. Dispose releases native read/range locks only
// after the independent owner command has completed commit/rollback AND disposal.
public interface IWorkDecisionDelegationLeaseV1 : IDisposable
{
    void RequireCurrent(CancellationToken token);
    void RequireOwnerCompleted(CancellationToken token);
}
public interface IWorkDecisionDelegationLeaseFactoryV1
{
    Task<IWorkDecisionDelegationLeaseV1> OpenAsync(Guid id, IWorkInboxSourceV1 source,
        WorkInboxItemV1 item, CancellationToken token);
}

public sealed class WorkDecisionDelegationLeaseFactoryV1(IConfiguration configuration, ICompanyContext company,
    ICurrentUser user, ICorrelationContext correlation, IOptions<WorkDelegationOptionsV1> options, TimeProvider clock,
    DbContext nativeOwner)
    : IWorkDecisionDelegationLeaseFactoryV1
{
    // Resolving the high-level host must not require SQL/options for nondelegated commands or synthetic owners.
    internal static IWorkDecisionDelegationLeaseFactoryV1 Deferred(IServiceProvider provider) => new DeferredFactory(provider);
    private static bool Supported(string kind) => kind is
        "finance.cash-account.v1"
        or "finance.cash-account-passivation.v1"
        or "finance.cash-account-reactivation.v1"
        or "finance.credit-account.v1"
        or "finance.bank-account.v1"
        or "finance.bank-account-iban-change.v1"
        or "finance.bank-credit-limit.v1"
        or "finance.party-credit-limit.v1"
        or "finance.opening-balance.v1"
        or "finance.opening-balance-reversal.v1"
        or "finance.credit-movement.v1"
        or "finance.expense-payment.v1"
        or "finance.manual-bank-payment.v1"
        or "finance.manual-bank-payment-reversal.v1"
        or "finance.manual-receipt-reversal.v1"
        or "finance.official-sales-invoice.v1"
        or "finance.official-invoice-import.v1"
        or "finance.cash-exchange-book-value.v1"
        or WorkDecisionHostV1.ProductPriceList
        or WorkDecisionHostV1.ProductPackageStandard
        or WorkDecisionHostV1.LogisticsDispatchNote
        or WorkDecisionHostV1.LogisticsPlanExcess
        or WorkDecisionHostV1.LogisticsWeighingDifference
        or WorkDecisionHostV1.LogisticsCustomerReturn
        or WorkDecisionHostV1.InventoryStockCount
        or WorkDecisionHostV1.InventoryStockScrap
        or WorkDecisionHostV1.ManufacturingPlan;
    private sealed class DeferredFactory(IServiceProvider provider) : IWorkDecisionDelegationLeaseFactoryV1
    {
        public Task<IWorkDecisionDelegationLeaseV1> OpenAsync(Guid id, IWorkInboxSourceV1 source, WorkInboxItemV1 item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Supported(item.Kind)) throw new WorkDecisionException(503);
            var configured = provider.GetService<IOptions<WorkDelegationOptionsV1>>();
            if (configured is null || !configured.Value.Enabled) throw new WorkDecisionException(503, WorkDelegationCodesV1.Disabled);
            var configuration = provider.GetService<IConfiguration>();
            var company = provider.GetService<ICompanyContext>();
            var user = provider.GetService<ICurrentUser>();
            var correlation = provider.GetService<ICorrelationContext>();
            var clock = provider.GetService<TimeProvider>();
            DbContext? owner;
            try
            {
                owner = IsProductOwner(item.Kind)
                    ? provider.GetService<ProductPriceListDbContext>()
                    : IsLogisticsOwner(item.Kind)
                        ? provider.GetService<LogisticsDbContext>()
                        : IsInventoryOwner(item.Kind)
                            ? provider.GetService<InventoryDbContext>()
                            : item.Kind == WorkDecisionHostV1.ManufacturingPlan
                                ? provider.GetService<ManufacturingDbContext>()
                                : provider.GetService<FinanceDbContext>();
            }
            catch (InvalidOperationException) { throw new WorkDecisionException(503); }
            if (configuration is null || company is null || user is null || correlation is null || clock is null || owner is null)
                throw new WorkDecisionException(503);
            return new WorkDecisionDelegationLeaseFactoryV1(configuration, company, user, correlation, configured, clock, owner)
                .OpenAsync(id, source, item, token);
        }
    }

    private static bool IsProductOwner(string kind) => kind is WorkDecisionHostV1.ProductPriceList or WorkDecisionHostV1.ProductPackageStandard;
    private static bool IsLogisticsOwner(string kind) => kind is WorkDecisionHostV1.LogisticsDispatchNote or WorkDecisionHostV1.LogisticsPlanExcess or WorkDecisionHostV1.LogisticsWeighingDifference or WorkDecisionHostV1.LogisticsCustomerReturn;
    private static bool IsInventoryOwner(string kind) => kind is WorkDecisionHostV1.InventoryStockCount or WorkDecisionHostV1.InventoryStockScrap;

    public async Task<IWorkDecisionDelegationLeaseV1> OpenAsync(Guid id, IWorkInboxSourceV1 source,
        WorkInboxItemV1 item, CancellationToken token)
    {
        // These owners do not write Identity/Work authority records. Other owners need their own
        // lock-compatibility proof; no unsupported selected-delegation command is dispatched.
        if (!Supported(item.Kind))
            throw new WorkDecisionException(503);
        if (!options.Value.Enabled) throw new WorkDecisionException(503, WorkDelegationCodesV1.Disabled);
        if (!(IsProductOwner(item.Kind) ? nativeOwner is ProductPriceListDbContext
                : IsLogisticsOwner(item.Kind) ? nativeOwner is LogisticsDbContext : IsInventoryOwner(item.Kind) ? nativeOwner is InventoryDbContext
                : item.Kind == WorkDecisionHostV1.ManufacturingPlan ? nativeOwner is ManufacturingDbContext : nativeOwner is FinanceDbContext)
            || !nativeOwner.Database.IsSqlServer() || nativeOwner.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || nativeOwner.ChangeTracker.HasChanges())
            throw new WorkDecisionException(503);
        var companyId = company.CompanyId;
        var actor = user.UserId;
        var correlationId = correlation.CorrelationId;
        var causationId = correlation.CausationId;
        if (!user.IsAuthenticated || !Guid.TryParse(actor, out var target) || target == Guid.Empty) throw new WorkDecisionException(401);
        void Context()
        {
            token.ThrowIfCancellationRequested();
            if (!options.Value.Enabled || !company.IsResolved || company.CompanyId != companyId || !user.IsAuthenticated
                || user.UserId != actor || !user.CanAccessCompany(companyId) || correlation.CorrelationId != correlationId
                || correlation.CausationId != causationId) throw new WorkDecisionException(403);
        }
        Context();
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        var connectionString = configuration["DB_CONNECTION_STRING"] ?? configuration.GetConnectionString("GoymenErp");
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(connectionString))
            throw new WorkDecisionException(503);
        WorkDelegationReadSessionV1 work;
        try { work = await WorkDelegationReadSessionV1.OpenAsync(connectionString, company, token); }
        catch (DbException) { throw new WorkDecisionException(503); }
        IdentityDecisionAuthorityReadSessionV1? identity = null;
        try
        {
            Context();
            var nativeConnection = nativeOwner.Database.GetDbConnection();
            if (!string.Equals(work.Connection.DataSource, nativeConnection.DataSource, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(work.Connection.Database, nativeConnection.Database, StringComparison.OrdinalIgnoreCase))
                throw new WorkDecisionException(503);
            var participant = await IdentityDecisionAuthorityReadSessionV1.EnlistAsync(work.Connection, work.Transaction, company, token);
            identity = participant;
            var row = await work.ReadAsync(id, item, target, source.ApproverPermission, clock, token);
            if (row is null) throw new WorkDecisionException(403);
            var proof = await participant.ReadAsync(row.DelegatorUserId, target, source.ApproverPermission, clock, token);
            Context();
            if (proof is null) throw new WorkDecisionException(503);
            if (proof.DelegatorHolder is null || proof.DelegateHolder is null
                || !proof.Delegator.AllowedCompanyIds.Contains(companyId) || !proof.Delegate.AllowedCompanyIds.Contains(companyId)
                || !proof.Delegator.PermissionScopes.TryGetValue(source.ApproverPermission, out var senderScope) || !senderScope.IsGranted
                || !proof.Delegate.PermissionScopes.TryGetValue(source.ApproverPermission, out var receiverScope) || !receiverScope.IsGranted)
                throw new WorkDecisionException(403);
            WorkPermissionHolderV1 Map(GoymenERP.Modules.Identity.Application.Contracts.PermissionHolderV1 holder) =>
                new WorkPermissionHolderV1(holder.UserId, holder.IsCompanyWide, holder.SiteIds.ToHashSet(), holder.LocationIds.ToHashSet(),
                    holder.WorkCenterIds.ToHashSet(), holder.IsGeneralManager,
                    holder.ModuleManagerScope is { } scope ? new WorkPermissionHolderScopeV1(scope.IsCompanyWide,
                        scope.SiteIds.ToHashSet(), scope.LocationIds.ToHashSet(), scope.WorkCenterIds.ToHashSet()) : null);
            (WorkPermissionHolderV1 Delegator, WorkPermissionHolderV1 Delegate) holders;
            try
            {
                holders = WorkDelegationServiceV1.ValidateHolders(source,
                    new WorkPermissionHoldersV1(true, [Map(proof.DelegatorHolder), Map(proof.DelegateHolder)]), row.DelegatorUserId, target);
            }
            catch (WorkDelegationException error) { throw new WorkDecisionException(error.Status == 422 ? 403 : error.Status, error.Code); }
            bool Covers(WorkPermissionHolderV1 holder) => holder.IsCompanyWide || source.AcceptsScopedApprovers
                && new WorkInboxGrantScopeV1(holder.SiteIds, holder.LocationIds, holder.WorkCenterIds).Covers(item.Scope);
            if (!Covers(holders.Delegator) || !Covers(holders.Delegate)) throw new WorkDecisionException(403);
            var lease = new NativeLease(work, participant, () =>
            {
                Context();
                try { work.RequireActive(); participant.RequireActive(); }
                catch (InvalidOperationException) { throw new WorkDecisionException(503); }
                var now = clock.GetUtcNow();
                if (now < row.StartsAtUtc || now >= row.EndsAtUtc || proof.ExpiresAtUtc is { } expires && now >= expires)
                    throw new WorkDecisionException(403);
            }, () =>
            {
                if (nativeOwner.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
                    || nativeOwner.ChangeTracker.HasChanges()) throw new WorkDecisionException(503);
            });
            lease.RequireCurrent(token);
            return lease;
        }
        catch (DbException)
        {
            try { identity?.Dispose(); } finally { work.Dispose(); }
            throw new WorkDecisionException(503);
        }
        catch
        {
            try { identity?.Dispose(); } finally { work.Dispose(); }
            throw;
        }
    }

    private sealed class NativeLease(WorkDelegationReadSessionV1 work, IdentityDecisionAuthorityReadSessionV1 identity,
        Action requireCurrent, Action requireOwnerCompleted) : IWorkDecisionDelegationLeaseV1
    {
        private bool disposed;
        public void RequireCurrent(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (disposed) throw new WorkDecisionException(503);
            requireCurrent();
        }
        public void RequireOwnerCompleted(CancellationToken token)
        {
            RequireCurrent(token);
            requireOwnerCompleted();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { identity.Dispose(); } finally { work.Dispose(); }
        }
    }
}
