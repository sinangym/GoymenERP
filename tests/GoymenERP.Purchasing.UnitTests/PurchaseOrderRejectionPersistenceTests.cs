using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Services;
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
        Assert.Equal(["20261210132011_RecordInvoicedServiceQuantitiesOnClosureAndCancel", "20261214125451_AddPurchaseOrderRejection", "20261222125825_AddGoodsReceiptOverdelivery", "20261222145746_AddSupplierReturnInvoices", "20261223050344_AddPurchaseOrderLineApprovals", "20261223092813_AddPurchaseOrderServiceLineApprovals", "20261223105749_AddPurchaseInvoiceClosure", "20261223182208_AddInvoiceWeightSteps", "20261223200245_AddReceiptAdjustmentWeights", "20261223234821_AddOrderJointClosures", "20261224011232_AddPurchaseInvoiceCorrection", "20261224015842_AddPurchaseCertificateRequests", "20261224041045_AddPurchaseReceiptCostClass", "20261224053406_AddOrderRevisions", "20261224084346_AddSupplierReturnShares"],
            db.Database.GetMigrations().TakeLast(15));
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

    [Fact]
    public void The_rebuild_replays_a_rejection_then_a_schedule_change_the_mark_is_cleared_and_the_history_kept()
    {
        // #1370 review P2-2 (a): KLN-D130 — any later version step clears the mark; the rejection stays in the history.
        var recorded = Draft();
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));
        var slice = new PurchaseOrderDeliverySliceInput(Guid.Parse("98000000-0000-4000-8000-000000000001"), Quantity.Of(10m, QuantityUnit.Kilogram),
            new DateOnly(2026, 12, 28));
        recorded.SetLineDeliverySchedule(3, Line, [slice], Preparer, At.AddHours(2));
        Assert.Null(recorded.Rejection);
        PurchaseOrderLineDeliverySliceRow[] slices =
        [
            new()
            {
                CompanyId = Company, OrderId = Order, LineId = Line, OrderVersionAfter = 4, SliceNo = 1, SliceId = slice.SliceId, Quantity = 10m,
                DeliveryDate = slice.DeliveryDate, RecordedBy = Preparer, RecordedAtUtc = At.AddHours(2), CorrelationId = "SENTETIK-correlation",
            },
        ];

        var restored = PurchasingStore.RestoreOrder(Header(recorded), [OrderLine()], deliverySlices: slices);

        Assert.Equal((PurchaseOrderStatus.Draft, 4L), (restored.Status, restored.Version));
        Assert.Null(restored.Rejection);
        Assert.Equal(recorded.ApprovalReturns, restored.ApprovalReturns);
        Assert.Equal(PurchaseOrderApprovalReturnKind.Rejected, Assert.Single(restored.ApprovalReturns).Kind);
        Assert.Equal(slice.SliceId, Assert.Single(restored.Lines[0].DeliverySchedule).SliceId);
        // Back in the approval inbox: the rebuilt order is approvable again.
        restored.Approve(4, Approver, At.AddHours(3));
        Assert.Equal(PurchaseOrderStatus.Approved, restored.Status);

        // A stored row that still carries the mark after the schedule step disagrees with the replayed history.
        var stale = Header(recorded);
        stale.RejectedBy = Approver;
        stale.RejectedAtUtc = At.AddHours(1);
        stale.RejectionReason = "SENTETIK gerekce";
        Assert.Throws<InvalidOperationException>(() => PurchasingStore.RestoreOrder(stale, [OrderLine()], deliverySlices: slices));
    }

    [Fact]
    public void The_rebuild_replays_a_rejection_then_a_rate_change_the_mark_is_cleared_and_the_history_kept()
    {
        // #1370 review P2-2 (a): the rate change on the Draft is a version step of its own and clears the mark on rebuild too.
        var functional = Guid.Parse("99000000-0000-4000-8000-000000000001");
        var money = PurchaseOrderMoney.Of(Guid.Parse("99000000-0000-4000-8000-000000000002"), "USD",
            Guid.Parse("99000000-0000-4000-8000-000000000003"), 1, 2, 4);
        var recorded = Draft(money);
        recorded.Reject(2, Approver, "SENTETIK gerekce", At.AddHours(1));
        var rate = new PurchaseOrderExchangeRate(34.5m, functional, PurchaseOrderExchangeRateKind.TcmbForexSelling, new DateOnly(2026, 12, 14),
            PurchaseOrderExchangeRateSource.Manual, null);
        recorded.SetExchangeRate(3, rate, Preparer, "SENTETIK kur", At.AddHours(2));
        Assert.Null(recorded.Rejection);
        PurchaseOrderExchangeRateChangeRow[] rates =
        [
            new()
            {
                CompanyId = Company, OrderId = Order, OrderVersionAfter = 4, Rate = rate.Rate, TargetCurrencyId = functional, Kind = (int)rate.Kind,
                RateDay = rate.RateDay, Source = (int)rate.Source, BulletinDate = null, Reason = "SENTETIK kur", RecordedBy = Preparer,
                RecordedAtUtc = At.AddHours(2), CorrelationId = "SENTETIK-correlation",
            },
        ];

        var restored = PurchasingStore.RestoreOrder(Header(recorded), [OrderLine()], exchangeRateChanges: rates);

        Assert.Equal((PurchaseOrderStatus.Draft, 4L, 34.5m), (restored.Status, restored.Version, restored.ExchangeRate!.Rate));
        Assert.Null(restored.Rejection);
        Assert.Equal(recorded.ApprovalReturns, restored.ApprovalReturns);
        restored.Approve(4, Approver, At.AddHours(3), functional);
        Assert.Equal(PurchaseOrderStatus.Approved, restored.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rebuild_replays_a_rejection_after_a_supplier_revision_reopened_an_approved_order(bool resubmitAndApprove)
    {
        // #1370 review P2-2 (b): the reopened Draft is rejected after its revision price; optionally resubmitted and approved again.
        const string reviser = "SENTETIK-revizyon-hazirlayan";
        const string rejecter = "SENTETIK-reddeden";
        var unit = Unit;
        var recorded = PurchaseOrder.Create(Order, Company, Supplier, PurchaseOrderMoney.Of(Guid.Parse("99000000-0000-4000-8000-000000000004"),
            "TRY", Guid.Parse("99000000-0000-4000-8000-000000000005"), 1, 2, 4), At, Preparer);
        recorded.AddLine(recorded.Version, Line, Product, unit, Quantity.Of(10m, QuantityUnit.Kilogram), null, new(12.5m, unit), At);
        recorded.Approve(recorded.Version, Approver, At.AddMinutes(1));
        recorded.ReviseSupplier(recorded.Version, Guid.Parse("96000000-0000-4000-8000-000000000002"), PurchaseOrderInvoiceHistory.None, reviser,
            "SENTETIK tedarikci", At.AddMinutes(2));
        recorded.SetSupplierRevisionPrice(recorded.Version, Line, new(18m, unit), reviser, At.AddMinutes(3));
        recorded.Reject(recorded.Version, rejecter, "SENTETIK fiyat teyidi", At.AddMinutes(4));
        Assert.Equal((PurchaseOrderStatus.Draft, 6L, rejecter), (recorded.Status, recorded.Version, recorded.Rejection!.RejectedBy));
        if (resubmitAndApprove)
        {
            recorded.Resubmit(recorded.Version, reviser, At.AddMinutes(5));
            recorded.Approve(recorded.Version, rejecter, At.AddMinutes(6));
        }

        var (row, lines) = RevisedSnapshot(recorded);
        var restored = PurchasingStore.RestoreOrder(row, lines);

        Assert.Equal((recorded.Version, recorded.Status, recorded.SupplierPartyId, recorded.PreparedBy, 1),
            (restored.Version, restored.Status, restored.SupplierPartyId, restored.PreparedBy, restored.SupplierRevision));
        Assert.Equal(recorded.Rejection, restored.Rejection);
        Assert.Equal(recorded.ApprovalReturns, restored.ApprovalReturns);
        Assert.Equal(18m, restored.Lines[0].Price!.UnitPrice);
        if (resubmitAndApprove)
        {
            Assert.Equal((PurchaseOrderStatus.Approved, rejecter), (restored.Status, restored.Approval!.ApprovedBy));
        }
        else
        {
            Assert.Equal(PurchasingRuleCodes.OrderRejected,
                Assert.Throws<PurchasingRuleException>(() => restored.Approve(restored.Version, Approver, At.AddMinutes(7))).Code);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rebuild_replays_a_rejection_on_a_mixed_order_after_its_service_membership(bool resubmit)
    {
        // #1370 review P2-2 (c): membership at v3, rejection at v4 (and the preparer's resubmission at v5).
        var f = MixedFixture();
        f.Order.Reject(3, Approver, "SENTETIK gerekce", At.AddHours(1));
        if (resubmit) f.Order.Resubmit(4, Preparer, At.AddHours(2));
        f.Header.Version = f.Order.Version;
        f.Header.UpdatedAtUtc = f.Order.UpdatedAtUtc;
        f.Header.RejectedBy = f.Order.Rejection?.RejectedBy;
        f.Header.RejectedAtUtc = f.Order.Rejection?.RejectedAtUtc;
        f.Header.RejectionReason = f.Order.Rejection?.Reason;
        f.Header.ApprovalReturnHistoryJson = PurchaseOrderApprovalReturnHistory.Write(f.Order);

        var restored = PurchasingStore.RestoreOrder(f.Header, [f.Line], serviceMemberships: f.Members, preparedServices: [f.Prepared]);

        Assert.Equal((PurchaseOrderStatus.Draft, resubmit ? 5L : 4L), (restored.Status, restored.Version));
        Assert.Equal(f.Order.Rejection, restored.Rejection);
        Assert.Equal(f.Order.ApprovalReturns, restored.ApprovalReturns);
        var member = Assert.Single(restored.ServiceMemberships);
        Assert.Equal((f.Service.OrderId, 1L), (member.ServiceOrderId, member.PreparedVersion));
        if (!resubmit)
        {
            // The mixed approval meets the mark on the rebuilt order before any service selection is measured.
            Assert.Equal(PurchasingRuleCodes.OrderRejected, Assert.Throws<PurchasingRuleException>(() => restored.ApproveSelectedServiceOrders(4,
                f.Header.CompanyAccountId, [f.Service], [], Approver, At.AddHours(3), Guid.NewGuid(),
                new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>())).Code);
        }
    }

    private sealed record MixedFacts(PurchaseOrder Order, PurchaseOrderRow Header, PurchaseOrderLineRow Line, PurchaseServiceOrderState Service,
        IReadOnlyList<PurchaseOrderServiceMembershipRow> Members, PurchaseServiceOrderRevisionRow Prepared);

    /// <summary>The service-membership Draft of <c>PurchaseOrderServiceMembershipPersistenceTests</c>: line at v2, membership at v3.</summary>
    private static MixedFacts MixedFixture()
    {
        var account = Guid.Parse("97000000-0000-4000-8000-000000000002");
        var currency = Guid.Parse("99000000-0000-4000-8000-000000000006");
        var money = PurchaseOrderMoney.Of(currency, "TRY", Guid.Parse("99000000-0000-4000-8000-000000000007"), 1, 2, 4);
        var order = PurchaseOrder.Create(Order, Company, Supplier, money, At, Preparer);
        order.AddLine(1, Line, Product, Unit, Quantity.Of(4m, QuantityUnit.Kilogram), At);
        var service = PurchaseServiceOrder.Create(new(Company, Guid.NewGuid(), 1, PurchaseServiceOrderKind.ServicePurchase,
            PurchaseServiceOrderStatus.Draft, Supplier, account, "1", "1", new(2026, 12, 14), "SENTETIK-hizmet-hazirlayan", null, At, At,
            new(currency, "TRY", money.ProfileId, 1, 2, 4),
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, "SENTETIK service", Guid.NewGuid(), "kg", Guid.NewGuid(), 1, 3, 4m, 2m, 0m)],
            [], [], [], "SENTETIK-SERVICE-1"));
        order.BindServiceOrders(2, account, [service], [new(service.OrderId, 1, service.Lines.Select(x => x.LineId).ToArray())], At.AddMinutes(1));
        var header = new PurchaseOrderRow
        {
            Id = Order, CompanyId = Company, SupplierPartyId = Supplier, CompanyAccountId = account, Status = (int)PurchaseOrderStatus.Draft,
            Version = 3, CreatedAtUtc = At, UpdatedAtUtc = At.AddMinutes(1), CreatedBy = Preparer, CorrelationId = "SENTETIK-correlation",
            CurrencyId = currency, CurrencyCode = "TRY", MoneyProfileId = money.ProfileId, MoneyProfileVersion = 1, MoneyScale = 2, UnitPriceScale = 4,
        };
        var line = new PurchaseOrderLineRow
        {
            CompanyId = Company, OrderId = Order, LineId = Line, LineNo = 1, ProductId = Product, UnitId = Unit, Kind = (int)PurchaseOrderLineKind.General,
            UnitIsKilogram = true, Ordered = 4m,
        };
        return new(order, header, line, service, PurchasingStore.ServiceMembershipRows(order), new()
        {
            CompanyId = Company, OrderId = service.OrderId, Version = 1, SnapshotJson = JsonSerializer.Serialize(service, PurchaseServiceOrderStoreV1.Json),
        });
    }

    /// <summary>The supplier-revision snapshot of <c>PurchaseSupplierRevisionPersistenceTests</c>, with the rejection columns.</summary>
    private static (PurchaseOrderRow, PurchaseOrderLineRow[]) RevisedSnapshot(PurchaseOrder order)
    {
        var row = new PurchaseOrderRow
        {
            CompanyId = order.CompanyId, Id = order.Id, SupplierPartyId = order.SupplierPartyId, CompanyAccountId = Guid.Parse("97000000-0000-4000-8000-000000000001"),
            CreatedAtUtc = At, UpdatedAtUtc = order.UpdatedAtUtc, CreatedBy = Preparer, CurrentPreparedBy = order.PreparedBy, Status = (int)order.Status,
            Version = order.Version, ApprovedBy = order.Approval?.ApprovedBy, ApprovedAtUtc = order.Approval?.ApprovedAtUtc, CorrelationId = "SENTETIK-correlation",
            CurrencyId = order.Money!.CurrencyId, CurrencyCode = order.Money.CurrencyCode, MoneyProfileId = order.Money.ProfileId,
            MoneyProfileVersion = order.Money.ProfileVersion, MoneyScale = order.Money.Scale, UnitPriceScale = order.Money.UnitPriceScale,
            SupplierRevisionHistoryJson = PurchaseSupplierRevisionHistory.Write(order),
            RejectedBy = order.Rejection?.RejectedBy, RejectedAtUtc = order.Rejection?.RejectedAtUtc, RejectionReason = order.Rejection?.Reason,
            ApprovalReturnHistoryJson = PurchaseOrderApprovalReturnHistory.Write(order),
        };
        return (row, order.Lines.Select((line, index) => new PurchaseOrderLineRow
        {
            CompanyId = order.CompanyId, OrderId = order.Id, LineId = line.Id, LineNo = index + 1, Kind = (int)line.Kind, ProductId = line.ProductId,
            ProductVersion = "1", UnitId = line.UnitId, UnitIsKilogram = true, Ordered = line.Quantity.Value, Accepted = line.AcceptedQuantity.Value,
            UnitPrice = line.Price?.UnitPrice, PriceUnitId = line.Price?.PriceUnitId, DiscountPercent = line.Price?.DiscountPercent,
            DiscountAmount = line.Price?.DiscountAmount, DeferralPercent = line.Price?.DeferralPercent, DeferralAmount = line.Price?.DeferralAmount,
        }).ToArray());
    }

    private static PurchaseOrder Draft(PurchaseOrderMoney? money = null)
    {
        var order = PurchaseOrder.Create(Order, Company, Supplier, money, At, Preparer);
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
        CurrencyId = order.Money?.CurrencyId,
        CurrencyCode = order.Money?.CurrencyCode,
        MoneyProfileId = order.Money?.ProfileId,
        MoneyProfileVersion = order.Money?.ProfileVersion,
        MoneyScale = order.Money?.Scale,
        UnitPriceScale = order.Money?.UnitPriceScale,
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
