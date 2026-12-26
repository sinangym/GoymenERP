using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D167: one appended step of a proposal to close goods and the service bought for them together.</summary>
internal sealed class PurchaseOrderJointClosureStepRow : IPurchasingTenantRow
{
    internal const int Requested = 1;
    internal const int Approved = 2;
    internal const int Refused = 3;

    public Guid CompanyId { get; set; }
    public Guid ClosureId { get; set; }
    public int StepNo { get; set; }
    public Guid OrderId { get; set; }
    public int Kind { get; set; }

    /// <summary>The picked lines with their balances (<see cref="PurchaseJointClosurePlan"/>); only the proposal carries it.</summary>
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
    /// <summary>Step 1 is the proposal with its lines and its reason; step 2 is the approval, or the refusal with a reason.</summary>
    internal const string JointClosureStepCheck =
        "([StepNo] = 1 AND [Kind] = 1 AND [PlanJson] IS NOT NULL AND ISJSON([PlanJson]) = 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0 AND [RequestedBy] IS NULL) "
        + "OR ([StepNo] = 2 AND [Kind] IN (2, 3) AND [PlanJson] IS NULL AND [RequestedBy] IS NOT NULL AND LEN([RequestedBy]) > 0 "
        + "AND ([Kind] = 3 OR [ActorId] COLLATE " + IdentityCollation + " <> [RequestedBy] COLLATE " + IdentityCollation + ") "
        + "AND ([Kind] = 2 OR [Reason] IS NOT NULL) AND ([Reason] IS NULL OR LEN([Reason]) > 0))";

    internal const string JointClosureIdentityCheck = "[ClosureId] <> " + EmptyGuid
        + " AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64";

    internal DbSet<PurchaseOrderJointClosureStepRow> JointClosureSteps => Set<PurchaseOrderJointClosureStepRow>();

    private void ConfigureJointClosures(ModelBuilder modelBuilder)
    {
        var step = modelBuilder.Entity<PurchaseOrderJointClosureStepRow>();
        step.ToTable("OrderJointClosureSteps", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderJointClosureSteps_Step", JointClosureStepCheck);
            table.HasCheckConstraint("CK_OrderJointClosureSteps_Identity", JointClosureIdentityCheck);
        });
        step.HasKey(row => new { row.CompanyId, row.ClosureId, row.StepNo });
        step.Property(row => row.StepNo).ValueGeneratedNever();
        step.Property(row => row.Reason).HasMaxLength(PurchaseJointClosure.ReasonMaximumLength);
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

    /// <summary>A step is never changed or deleted; a refused proposal is followed by a new one.</summary>
    private void GuardJointClosureSteps()
    {
        if (ChangeTracker.Entries<PurchaseOrderJointClosureStepRow>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Ortak kapatma kaydı değiştirilemez; yeni karar yeni kayıttır.");
    }
}
