using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D9: one appended step of a proposal to revise an approved order.</summary>
internal sealed class PurchaseOrderRevisionStepRow : IPurchasingTenantRow
{
    internal const int Requested = 1;
    internal const int Approved = 2;
    internal const int Refused = 3;

    public Guid CompanyId { get; set; }
    public Guid RevisionId { get; set; }
    public int StepNo { get; set; }
    public Guid OrderId { get; set; }
    public int Kind { get; set; }

    /// <summary>What changes, with the values it replaces (<see cref="PurchaseOrderRevisionPlan"/>); only the proposal carries it.</summary>
    public string? PlanJson { get; set; }
    public string? Reason { get; set; }

    /// <summary>On a decision: who proposed, so that the table itself refuses an approval by the same person.</summary>
    public string? RequestedBy { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
}

public sealed partial class PurchasingDbContext
{
    /// <summary>Step 1 is the proposal with its changes and its reason; step 2 is the approval, or the refusal with a reason.</summary>
    internal const string OrderRevisionStepCheck =
        "([StepNo] = 1 AND [Kind] = 1 AND [PlanJson] IS NOT NULL AND ISJSON([PlanJson]) = 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0 AND [RequestedBy] IS NULL) "
        + "OR ([StepNo] = 2 AND [Kind] IN (2, 3) AND [PlanJson] IS NULL AND [RequestedBy] IS NOT NULL AND LEN([RequestedBy]) > 0 "
        + "AND ([Kind] = 3 OR [ActorId] COLLATE " + IdentityCollation + " <> [RequestedBy] COLLATE " + IdentityCollation + ") "
        + "AND ([Kind] = 2 OR [Reason] IS NOT NULL) AND ([Reason] IS NULL OR LEN([Reason]) > 0))";

    internal const string OrderRevisionIdentityCheck = "[RevisionId] <> " + EmptyGuid
        + " AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64";

    internal const string OrderRevisionHistoryCheck = "[RevisionHistoryJson] IS NULL OR ISJSON([RevisionHistoryJson]) = 1";

    internal DbSet<PurchaseOrderRevisionStepRow> OrderRevisionSteps => Set<PurchaseOrderRevisionStepRow>();

    private void ConfigureOrderRevisions(ModelBuilder modelBuilder)
    {
        var order = modelBuilder.Entity<PurchaseOrderRow>();
        order.Property(row => row.RevisionHistoryJson).HasColumnType("nvarchar(max)");
        order.ToTable("PurchaseOrders", Schema, table => table.HasCheckConstraint("CK_PurchaseOrders_RevisionHistory", OrderRevisionHistoryCheck));
        var step = modelBuilder.Entity<PurchaseOrderRevisionStepRow>();
        step.ToTable("OrderRevisionSteps", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderRevisionSteps_Step", OrderRevisionStepCheck);
            table.HasCheckConstraint("CK_OrderRevisionSteps_Identity", OrderRevisionIdentityCheck);
        });
        step.HasKey(row => new { row.CompanyId, row.RevisionId, row.StepNo });
        step.Property(row => row.StepNo).ValueGeneratedNever();
        step.Property(row => row.Reason).HasMaxLength(PurchaseOrder.RevisionReasonMaximumLength);
        step.Property(row => row.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.RequestedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        step.Property(row => row.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        step.HasIndex(row => new { row.CompanyId, row.IdempotencyKeyHash }).IsUnique();
        step.HasIndex(row => new { row.CompanyId, row.OrderId });
        step.HasOne<PurchaseOrderRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.OrderId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        step.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }

    /// <summary>A step is never changed or deleted. An approved revision is only added, one per command, and it alone moves a line's price or
    /// certificate request or gives an order without a currency its first one.</summary>
    private void GuardOrderRevisions()
    {
        if (ChangeTracker.Entries<PurchaseOrderRevisionStepRow>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Sipariş revizyonu kaydı değiştirilemez; yeni karar yeni kayıttır.");
        foreach (var entry in ChangeTracker.Entries<PurchaseOrderRow>().Where(item => item.State == EntityState.Modified))
        {
            var original = (PurchaseOrderRow)entry.OriginalValues.ToObject(); var current = entry.Entity;
            var before = PurchaseOrderRevisionHistory.Read(original); var after = PurchaseOrderRevisionHistory.Read(current);
            if (after.Length - before.Length is < 0 or > 1 || !before.Select(PurchaseOrderRevisionHistory.Text).SequenceEqual(after.Take(before.Length).Select(PurchaseOrderRevisionHistory.Text)))
                throw new InvalidOperationException("Sipariş revizyon geçmişi değiştirilemez; komut tek kayıt ekler.");
            var added = after.Length > before.Length ? after[^1] : null;
            if (added is not null && (added.OrderVersionAfter != current.Version || current.Version != original.Version + 1 || current.Status != original.Status
                || current.ApprovedBy != original.ApprovedBy))
                throw new InvalidOperationException("Sipariş revizyonu sipariş sürümüyle uyuşmuyor.");
            var moneyMoved = original.CurrencyId != current.CurrencyId || original.CurrencyCode != current.CurrencyCode || original.MoneyProfileId != current.MoneyProfileId
                || original.MoneyProfileVersion != current.MoneyProfileVersion || original.MoneyScale != current.MoneyScale || original.UnitPriceScale != current.UnitPriceScale;
            if (moneyMoved && (original.CurrencyId is not null || added?.Plan.Money is not { } money || money.CurrencyId != current.CurrencyId
                || money.CurrencyCode != current.CurrencyCode || money.ProfileId != current.MoneyProfileId || money.ProfileVersion != current.MoneyProfileVersion
                || money.Scale != current.MoneyScale || money.UnitPriceScale != current.UnitPriceScale))
                throw new InvalidOperationException("Siparişin para birimi yalnız fiyat veren ilk revizyonla ve bir kez yazılır.");
        }

        foreach (var entry in ChangeTracker.Entries<PurchaseOrderLineRow>().Where(item => item.State == EntityState.Modified))
        {
            var original = (PurchaseOrderLineRow)entry.OriginalValues.ToObject(); var current = entry.Entity;
            if (original.CertificateRequest == current.CertificateRequest && original.CertificateFromRequest == current.CertificateFromRequest) continue;
            var parent = ChangeTracker.Entries<PurchaseOrderRow>().SingleOrDefault(item => item.State == EntityState.Modified
                && item.Entity.CompanyId == current.CompanyId && item.Entity.Id == current.OrderId)?.Entity;
            var revised = parent is null ? null : PurchaseOrderRevisionHistory.Read(parent).SingleOrDefault(item => item.OrderVersionAfter == parent.Version)?.Plan.Certificates?
                .SingleOrDefault(item => item.LineId == (current.ParentLineId ?? current.LineId));
            if (revised is null || revised.Previous != original.CertificateRequest || revised.PreviousFromRequest != original.CertificateFromRequest
                || revised.Current != current.CertificateRequest || current.CertificateFromRequest)
                throw new InvalidOperationException("Satırın sertifika talebi yalnız onaylanan revizyonla değişir.");
        }
    }
}
