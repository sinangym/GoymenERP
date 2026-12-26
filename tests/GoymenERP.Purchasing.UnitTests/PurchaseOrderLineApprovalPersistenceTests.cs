using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-031: the line approval history table, its forward-fix Down and the rebuild that replays every step through the domain.</summary>
public sealed class PurchaseOrderLineApprovalPersistenceTests
{
    private static readonly Guid Company = Guid.Parse("91000000-0000-4000-8000-000000000001");
    private static readonly Guid Unit = Guid.Parse("95000000-0000-4000-8000-000000000001");
    private static readonly Guid Functional = Guid.Parse("98000000-0000-4000-8000-000000000001");
    private static readonly Guid Department = Guid.Parse("99000000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly PurchaseOrderLineApprovalLimits Limits = new(1000m, 5000m);
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Purchasing = "SENTETIK-satinalma";
    private const string Responsible = "SENTETIK-bolum";

    [Fact]
    public void The_history_table_and_its_forward_fix_Down_match_the_runtime_model()
    {
        var company = new CompanyContext();
        company.Set(Company);
        using var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
        Assert.False(db.Database.HasPendingModelChanges());
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderLineApprovalEventRow))!;
        Assert.Equal(PurchasingDbContext.LineApprovalEventCheck,
            Assert.Single(entity.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderLineApprovalEvents_Event").Sql);
        Assert.Equal(PurchasingDbContext.LineApprovalDepartmentCheck,
            Assert.Single(entity.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderLineApprovalEvents_Department").Sql);
        Assert.NotEmpty(entity.GetDeclaredQueryFilters());

        var migration = new AddPurchaseOrderLineApprovals();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52667", guard, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());

        entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderServiceLineApprovalEventRow))!;
        Assert.Equal(PurchasingDbContext.ServiceLineApprovalCheck,
            Assert.Single(entity.GetCheckConstraints(), check => check.Name == "CK_PurchaseOrderServiceLineApprovalEvents_Service").Sql);
        Assert.NotEmpty(entity.GetDeclaredQueryFilters());
        var service = new AddPurchaseOrderServiceLineApprovals();
        Assert.Empty(service.UpOperations.OfType<SqlOperation>());
        guard = Assert.IsType<SqlOperation>(service.DownOperations[0]).Sql;
        Assert.Contains("THROW 52684", guard, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Single(service.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_rebuild_replays_the_choice_and_the_decisions_and_drops_the_rejected_line_again()
    {
        var (order, goods, expense) = Draft();
        var steps = new List<PurchaseOrderLineApprovalStepRow>();
        Step(order, steps, item => item.ClassifyLine(item.Version, expense, PurchaseOrderLineApprovalKind.Department, Department, Preparer, At));
        Step(order, steps, item => Decide(item, goods, Purchasing, true));
        Step(order, steps, item => Decide(item, expense, Responsible, false));

        var restored = Restore(order, steps);

        Assert.Equal((PurchaseOrderStatus.Approved, order.Version, Purchasing), (restored.Status, restored.Version, restored.Approval!.ApprovedBy));
        Assert.True(restored.Lines.Single(line => line.Id == expense).IsDropped);
        Assert.Equal(order.LineDecisionHistory, restored.LineDecisionHistory);
        Assert.Equal(order.LineClassifications, restored.LineClassifications);
    }

    [Fact]
    public void The_rebuild_replays_an_order_returned_by_its_last_line_decision_and_the_round_after_it()
    {
        var (order, goods, expense) = Draft();
        var steps = new List<PurchaseOrderLineApprovalStepRow>();
        Step(order, steps, item => item.ClassifyLine(item.Version, expense, PurchaseOrderLineApprovalKind.Department, Department, Preparer, At));
        Step(order, steps, item => Decide(item, goods, Purchasing, false));
        Step(order, steps, item => Decide(item, expense, Responsible, false));

        Assert.Equal(order.Rejection, Restore(order, steps).Rejection);

        order.Resubmit(order.Version, Preparer, At);
        Step(order, steps, item => Decide(item, goods, Purchasing, true));
        var restored = Restore(order, steps);
        Assert.Equal((PurchaseOrderStatus.Draft, order.Version, 1), (restored.Status, restored.Version, restored.LineDecisions.Count));
    }

    [Fact]
    public void The_rebuild_replays_a_line_approval_followed_by_a_supplier_revision()
    {
        var (order, goods, expense) = Draft();
        var steps = new List<PurchaseOrderLineApprovalStepRow>();
        Step(order, steps, item => item.ClassifyLine(item.Version, expense, PurchaseOrderLineApprovalKind.Department, Department, Preparer, At));
        Step(order, steps, item => Decide(item, expense, Responsible, false));
        Step(order, steps, item => Decide(item, goods, Purchasing, true));
        order.ReviseSupplier(order.Version, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, Preparer, "SENTETIK", At);
        Assert.Equal(PurchaseOrderStatus.Draft, Restore(order, steps).Status);

        order.SetSupplierRevisionPrice(order.Version, goods, new PurchaseOrderLinePrice(2m, Unit), Preparer, At);
        Step(order, steps, item => Decide(item, goods, Purchasing, true));

        var restored = Restore(order, steps);
        Assert.Equal((PurchaseOrderStatus.Approved, order.Version, 2), (restored.Status, restored.Version, restored.Lines.Count));
    }

    [Fact]
    public void A_missing_or_changed_step_fails_the_rebuild()
    {
        var (order, goods, expense) = Draft();
        var steps = new List<PurchaseOrderLineApprovalStepRow>();
        Step(order, steps, item => item.ClassifyLine(item.Version, expense, PurchaseOrderLineApprovalKind.Department, Department, Preparer, At));
        Step(order, steps, item => Decide(item, goods, Purchasing, true));
        Step(order, steps, item => Decide(item, expense, Responsible, true));

        Assert.ThrowsAny<Exception>(() => Restore(order, []));
        Assert.ThrowsAny<Exception>(() => Restore(order, [steps[0], steps[2]]));
        steps[1].RecordedBy = Responsible;
        steps[2].Approved = false;
        steps[2].Reason = "SENTETIK";
        Assert.ThrowsAny<Exception>(() => Restore(order, steps));
    }

    private static (PurchaseOrder Order, Guid Goods, Guid Expense) Draft()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Guid.NewGuid(),
            PurchaseOrderMoney.Of(Functional, "TRY", Guid.NewGuid(), 1, 2), At, Preparer);
        var price = new PurchaseOrderLinePrice(5m, Unit);
        var goods = order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(10m, QuantityUnit.Kilogram), null, price, At).Id;
        var expense = order.AddLine(2, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(4m, QuantityUnit.Kilogram), null, price, true, At).Id;
        return (order, goods, expense);
    }

    private static void Decide(PurchaseOrder order, Guid line, string actor, bool approved) => order.DecideLine(order.Version, line,
        PurchaseOrderLineApprovalStep.Owner, approved, actor, approved ? null : "SENTETIK", At, Limits, Functional,
        new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());

    private static void Step(PurchaseOrder order, List<PurchaseOrderLineApprovalStepRow> steps, Action<PurchaseOrder> action)
    {
        action(order);
        steps.Add(PurchaseOrderLineApprovalStepRow.Of(order, "SENTETIK-correlation"));
    }

    private static PurchaseOrder Restore(PurchaseOrder order, IReadOnlyList<PurchaseOrderLineApprovalStepRow> steps) => PurchasingStore.RestoreOrder(
        new PurchaseOrderRow
        {
            Id = order.Id, CompanyId = Company, SupplierPartyId = order.SupplierPartyId, CompanyAccountId = Guid.NewGuid(),
            Status = (int)order.Status, Version = order.Version, EffectiveOn = new DateOnly(2026, 12, 23), CreatedAtUtc = At,
            UpdatedAtUtc = order.UpdatedAtUtc, CreatedBy = Preparer, CorrelationId = "SENTETIK-correlation",
            ApprovedBy = order.Approval?.ApprovedBy, ApprovedAtUtc = order.Approval?.ApprovedAtUtc,
            RejectedBy = order.Rejection?.RejectedBy, RejectedAtUtc = order.Rejection?.RejectedAtUtc, RejectionReason = order.Rejection?.Reason,
            ApprovalReturnHistoryJson = PurchaseOrderApprovalReturnHistory.Write(order),
            CurrentPreparedBy = order.SupplierRevision > 0 ? order.PreparedBy : null,
            SupplierRevisionHistoryJson = order.SupplierRevision > 0 ? PurchaseSupplierRevisionHistory.Write(order) : null,
            CurrencyId = order.Money!.CurrencyId, CurrencyCode = order.Money.CurrencyCode, MoneyProfileId = order.Money.ProfileId,
            MoneyProfileVersion = order.Money.ProfileVersion, MoneyScale = order.Money.Scale, UnitPriceScale = order.Money.UnitPriceScale,
        },
        [.. order.Lines.Select((line, index) => new PurchaseOrderLineRow
        {
            CompanyId = Company, OrderId = order.Id, LineNo = index + 1, LineId = line.Id, Kind = (int)line.Kind, ProductId = line.ProductId,
            ProductVersion = "product-v1", UnitId = line.UnitId, UnitIsKilogram = true, IsService = line.IsService, Ordered = line.Quantity.Value,
            Cancelled = line.CancelledQuantity.Value, UnitPrice = line.Price?.UnitPrice, PriceUnitId = line.Price?.PriceUnitId,
        })], lineApprovals: steps);
}
