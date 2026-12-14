using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// KLN-D130: the rejection mark columns, their checks, the forward-fix Down and the store rebuild that replays every rejection and
/// resubmission through the domain so the stored version and mark are the domain's again.
/// </summary>
public sealed class PurchaseOrderRejectionPersistenceTests
{
    private static readonly Guid Company = Guid.Parse("91000000-0000-4000-8000-000000000001");
    private static readonly Guid Order = Guid.Parse("92000000-0000-4000-8000-000000000001");
    private static readonly Guid Line = Guid.Parse("93000000-0000-4000-8000-000000000001");
    private static readonly Guid Product = Guid.Parse("94000000-0000-4000-8000-000000000001");
    private static readonly Guid Unit = Guid.Parse("95000000-0000-4000-8000-000000000001");
    private static readonly Guid Supplier = Guid.Parse("96000000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";

    [Fact]
    public void The_rejection_columns_checks_and_forward_fix_Down_match_the_runtime_model()
    {
        using var db = Database();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(["20261210132011_RecordInvoicedServiceQuantitiesOnClosureAndCancel", "20261214125451_AddPurchaseOrderRejection"],
            db.Database.GetMigrations().TakeLast(2));
        var orders = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderRow))!;
        Assert.All(new[]
            {
                nameof(PurchaseOrderRow.RejectedBy), nameof(PurchaseOrderRow.RejectedAtUtc), nameof(PurchaseOrderRow.RejectionReason),
                nameof(PurchaseOrderRow.ApprovalReturnHistoryJson),
            },
            name => Assert.True(orders.FindProperty(name)!.IsNullable));
        Assert.Equal(128, orders.FindProperty(nameof(PurchaseOrderRow.RejectedBy))!.GetMaxLength());
        Assert.Equal(PurchaseOrder.MaximumReasonLength, orders.FindProperty(nameof(PurchaseOrderRow.RejectionReason))!.GetMaxLength());
        Assert.Equal(PurchasingDbContext.OrderRejectionCheck,
            Assert.Single(orders.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrders_Rejection").Sql);
        Assert.Equal(PurchasingDbContext.OrderApprovalReturnHistoryCheck,
            Assert.Single(orders.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrders_ApprovalReturnHistory").Sql);
        // Maker-checker in the database: binary comparison against the current preparer, as the approval check.
        Assert.Contains("[RejectedBy] COLLATE Latin1_General_100_BIN2 <> COALESCE([CurrentPreparedBy], [CreatedBy]) COLLATE Latin1_General_100_BIN2",
            PurchasingDbContext.OrderRejectionCheck, StringComparison.Ordinal);
        Assert.Contains("[Status] = 1", PurchasingDbContext.OrderRejectionCheck, StringComparison.Ordinal);

        var migration = new AddPurchaseOrderRejection();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52557", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[PurchaseOrders] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Contains("[ApprovalReturnHistoryJson] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_rebuild_replays_a_rejection_and_the_restored_order_carries_the_mark_and_is_not_approvable()
    {
        var recorded = Draft();
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));

        var restored = PurchasingStore.RestoreOrder(Header(recorded), [OrderLine()]);

        Assert.Equal((PurchaseOrderStatus.Draft, 3L), (restored.Status, restored.Version));
        Assert.Equal(recorded.Rejection, restored.Rejection);
        Assert.Equal(recorded.ApprovalReturns, restored.ApprovalReturns);
        Assert.Equal(PurchasingRuleCodes.OrderRejected,
            Assert.Throws<PurchasingRuleException>(() => restored.Approve(3, Approver, At.AddHours(2))).Code);
    }

    [Fact]
    public void The_rebuild_replays_a_resubmission_and_the_restored_order_carries_no_mark()
    {
        var recorded = Draft();
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));
        recorded.Resubmit(3, Preparer, At.AddHours(2));

        var restored = PurchasingStore.RestoreOrder(Header(recorded), [OrderLine()]);

        Assert.Equal(4L, restored.Version);
        Assert.Null(restored.Rejection);
        Assert.Equal(2, restored.ApprovalReturns.Count);
    }

    [Fact]
    public void The_rebuild_refuses_a_stored_mark_that_the_history_does_not_leave()
    {
        var recorded = Draft();
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));
        var withoutMark = Header(recorded);
        withoutMark.RejectedBy = null;
        withoutMark.RejectedAtUtc = null;
        withoutMark.RejectionReason = null;
        Assert.Throws<InvalidOperationException>(() => PurchasingStore.RestoreOrder(withoutMark, [OrderLine()]));

        var otherReason = Header(recorded);
        otherReason.RejectionReason = "baska";
        Assert.Throws<InvalidOperationException>(() => PurchasingStore.RestoreOrder(otherReason, [OrderLine()]));
    }

    [Fact]
    public void The_rebuild_replays_through_the_domain_so_a_history_where_the_preparer_rejected_is_refused()
    {
        var recorded = Draft();
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));
        var row = Header(recorded);
        row.ApprovalReturnHistoryJson = row.ApprovalReturnHistoryJson!.Replace(Approver, Preparer, StringComparison.Ordinal);
        row.RejectedBy = Preparer;

        Assert.Equal(PurchasingRuleCodes.OrderSameActor,
            Assert.Throws<PurchasingRuleException>(() => PurchasingStore.RestoreOrder(row, [OrderLine()])).Code);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"orderVersionAfter\":3,\"kind\":2,\"recordedBy\":\"SENTETIK-hazirlayan\",\"recordedAtUtc\":\"2026-12-14T10:00:00+00:00\",\"reason\":\"x\"}]")]
    [InlineData("[{\"orderVersionAfter\":3,\"kind\":1,\"recordedBy\":\"SENTETIK-onaylayan\",\"recordedAtUtc\":\"2026-12-14T10:00:00+00:00\",\"reason\":\" \"}]")]
    [InlineData("[{\"orderVersionAfter\":3,\"kind\":9,\"recordedBy\":\"SENTETIK-onaylayan\",\"recordedAtUtc\":\"2026-12-14T10:00:00+00:00\",\"reason\":\"x\"}]")]
    [InlineData("{}")]
    public void A_malformed_history_is_refused_never_read_as_no_rejection(string json)
    {
        var row = Header(Draft());
        row.Version = 3;
        row.ApprovalReturnHistoryJson = json;

        Assert.Throws<InvalidOperationException>(() => PurchasingStore.RestoreOrder(row, [OrderLine()]));
    }

    private static PurchaseOrder Draft()
    {
        var order = PurchaseOrder.Create(Order, Company, Supplier, At, Preparer);
        order.AddLine(1, Line, Product, Unit, Quantity.Of(10m, QuantityUnit.Kilogram), At);
        return order;
    }

    private static PurchaseOrderRow Header(PurchaseOrder order) => new()
    {
        Id = Order,
        CompanyId = Company,
        SupplierPartyId = Supplier,
        CompanyAccountId = Guid.Parse("97000000-0000-4000-8000-000000000001"),
        Status = (int)order.Status,
        Version = order.Version,
        EffectiveOn = new DateOnly(2026, 12, 14),
        CreatedAtUtc = At,
        UpdatedAtUtc = order.UpdatedAtUtc,
        CreatedBy = Preparer,
        CorrelationId = "SENTETIK-correlation",
        RejectedBy = order.Rejection?.RejectedBy,
        RejectedAtUtc = order.Rejection?.RejectedAtUtc,
        RejectionReason = order.Rejection?.Reason,
        ApprovalReturnHistoryJson = PurchaseOrderApprovalReturnHistory.Write(order),
    };

    private static PurchaseOrderLineRow OrderLine() => new()
    {
        CompanyId = Company,
        OrderId = Order,
        LineNo = 1,
        LineId = Line,
        Kind = (int)PurchaseOrderLineKind.General,
        ProductId = Product,
        ProductVersion = "product-v1",
        UnitId = Unit,
        UnitIsKilogram = true,
        Ordered = 10m,
    };

    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options,
            company);
    }
}
