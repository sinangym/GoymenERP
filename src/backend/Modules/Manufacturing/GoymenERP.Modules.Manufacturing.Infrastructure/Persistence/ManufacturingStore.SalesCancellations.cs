using System.Data;
using System.Data.Common;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

/// <summary>URT-D113: joins Sales's cancellation transaction with this module's own context; the caller commits or rolls back.</summary>
internal sealed class ManufacturingSalesCancellationParticipant(TimeProvider timeProvider, ISalesOrderLineSerializationLockBinderV1 salesLineLocks) : IManufacturingSalesCancellationParticipantV1
{
    public async Task<int> HoldLinkedProductionAsync(DbConnection connection, DbTransaction transaction, Guid companyId, Guid salesOrderId,
        IReadOnlyList<Guid> salesOrderLineIds, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(salesOrderLineIds);
        if (companyId == Guid.Empty || salesOrderId == Guid.Empty) throw new ArgumentException("Şirket ve sipariş kimliği boş olamaz.");
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
            throw new InvalidOperationException("Üretim, satış iptaline aynı açık bağlantının etkin işlemiyle katılır.");
        var lines = salesLineLocks.Bind(connection, transaction);
        foreach (var line in salesOrderLineIds.Distinct().Order()) await lines.AcquireAsync(line, cancellationToken);
        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        await using var context = new ManufacturingDbContext(new DbContextOptionsBuilder<ManufacturingDbContext>().UseSqlServer(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        await context.Database.UseTransactionAsync(transaction, cancellationToken);
        return await new ManufacturingStore(context, company, audit, timeProvider).HoldForCancelledSalesOrderAsync(salesOrderId, metadata, cancellationToken);
    }
}

public sealed partial class ManufacturingStore : IManufacturingSalesCancellationStoreV1
{
    /// <summary>
    /// Every open plan linked to the cancelled order starts to wait. The plan row, and the row of an open order that recorded nothing yet, are
    /// touched in the same save, so an approval, an order or a first issue racing this cancellation loses on the row's concurrency token.
    /// </summary>
    internal async Task<int> HoldForCancelledSalesOrderAsync(Guid salesOrderId, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        const int draft = (int)PlanStatus.Draft, approved = (int)PlanStatus.Approved, open = (int)OrderStatus.Open, closed = (int)OrderStatus.Closed;
        var plans = await dbContext.Plans.Where(plan => plan.SalesOrderId == salesOrderId && plan.SalesOrderLineId != null
                && (plan.Status == draft || plan.Status == approved)
                && !dbContext.Orders.Any(order => order.PlanId == plan.Id && order.Status == closed)
                && !dbContext.SalesCancellations.Any(waiting => waiting.PlanId == plan.Id && waiting.Decision == null))
            .OrderBy(plan => plan.Id).ToListAsync(cancellationToken);
        if (plans.Count == 0) return 0;
        var ids = plans.Select(plan => plan.Id).ToArray();
        var unstarted = await dbContext.Orders.Where(order => ids.Contains(order.PlanId) && order.Status == open
            && !dbContext.Facts.Any(fact => fact.OrderId == order.Id) && !dbContext.NonKgInputs.Any(fact => fact.OrderId == order.Id))
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var plan in plans)
        {
            var row = new SalesCancellationRow
            {
                CompanyId = companyId, Id = Guid.NewGuid(), PlanId = plan.Id, SalesOrderId = salesOrderId, SalesOrderLineId = plan.SalesOrderLineId!.Value,
                CancelledAtUtc = now, CancelledBy = metadata.ActorId.Trim(), CorrelationId = metadata.CorrelationId.Trim(),
            };
            dbContext.SalesCancellations.Add(row);
            plan.UpdatedAtUtc = now;
            dbContext.Entry(plan).Property(item => item.UpdatedAtUtc).IsModified = true;
            Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.sales-order-cancelled.v1", "AwaitDecision", plan.Version, plan.Version,
                "{}", JsonSerializer.Serialize(new { row.SalesOrderId, row.SalesOrderLineId, decision = (string?)null }, Json),
                "Satış siparişi iptal edildi; üretim planlayıcısının kararı bekleniyor (URT-D113)");
        }

        foreach (var order in unstarted)
        {
            order.UpdatedAtUtc = now;
            dbContext.Entry(order).Property(item => item.UpdatedAtUtc).IsModified = true;
        }

        await PersistChangesAsync(cancellationToken);
        return plans.Count;
    }

    public async Task<ManufacturingUndecidedSalesCancellationsV1> ReadUndecidedSalesCancellationsAsync(Guid? planId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        const int open = (int)OrderStatus.Open, limit = ManufacturingUndecidedSalesCancellationsV1.MaximumItems;
        var rows = await (from waiting in dbContext.SalesCancellations.AsNoTracking()
                          where waiting.Decision == null && (planId == null || waiting.PlanId == planId)
                          join order in dbContext.Orders.AsNoTracking().Where(order => order.Status == open)
                              on new { waiting.CompanyId, waiting.PlanId } equals new { order.CompanyId, order.PlanId } into orders
                          from order in orders.DefaultIfEmpty()
                          orderby waiting.CancelledAtUtc, waiting.Id
                          select new
                          {
                              waiting.PlanId, OrderId = order == null ? (Guid?)null : order.Id, waiting.SalesOrderId, waiting.SalesOrderLineId, waiting.CancelledAtUtc,
                              Started = order != null && (dbContext.Facts.Any(fact => fact.OrderId == order.Id) || dbContext.NonKgInputs.Any(fact => fact.OrderId == order.Id)),
                          }).Take(limit + 1).ToListAsync(cancellationToken);
        return new([.. rows.Take(limit).Select(row => new ManufacturingUndecidedSalesCancellationV1(row.PlanId, row.OrderId, row.Started, row.SalesOrderId,
            row.SalesOrderLineId, row.CancelledAtUtc))], rows.Count > limit);
    }

    /// <summary>A step that would start production is refused while the plan's cancelled sales order waits for a decision.</summary>
    private async Task RequireSalesCancellationDecidedAsync(Guid planId, CancellationToken cancellationToken)
    {
        if (await dbContext.SalesCancellations.AsNoTracking().AnyAsync(row => row.PlanId == planId && row.Decision == null, cancellationToken))
            throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanSalesCancellationUndecided,
                "Planın satış siparişi iptal edildi; başlamamış üretim planlayıcının kararını bekler.");
    }

    /// <summary>The first fact of an order is its start; an order that recorded one goes on.</summary>
    private async Task RequireStartAllowedAsync(OrderRow order, CancellationToken cancellationToken)
    {
        if (await dbContext.Facts.AsNoTracking().AnyAsync(fact => fact.OrderId == order.Id, cancellationToken)
            || await dbContext.NonKgInputs.AsNoTracking().AnyAsync(fact => fact.OrderId == order.Id, cancellationToken)) return;
        await RequireSalesCancellationDecidedAsync(order.PlanId, cancellationToken);
    }

    /// <summary>Records the decision a plan command carries, in that command's own save; nothing when the plan does not wait.</summary>
    private async Task SettleSalesCancellationAsync(Guid planId, ManufacturingSalesCancellationDecisionV1 decision, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (await dbContext.SalesCancellations.SingleOrDefaultAsync(row => row.PlanId == planId && row.Decision == null, cancellationToken) is not { } waiting) return;
        waiting.Decision = (int)decision;
        waiting.DecidedAtUtc = timeProvider.GetUtcNow();
        waiting.DecidedBy = metadata.ActorId.Trim();
        Audit(metadata, waiting.CompanyId, PlanEntityType, planId, "manufacturing.plan.sales-cancellation-decided.v1", "Decide", null, null,
            JsonSerializer.Serialize(new { waiting.SalesOrderId, waiting.SalesOrderLineId, decision = (string?)null }, Json),
            JsonSerializer.Serialize(new { waiting.SalesOrderId, waiting.SalesOrderLineId, decision = decision.ToString() }, Json),
            "İptal edilen satış siparişinin üretimi için planlayıcı kararı (URT-D113)");
    }
}
