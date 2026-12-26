using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D170: one appended step of a claim about which part of a supplier return was invoiced goods.</summary>
internal sealed class PurchaseReturnShareStepRow : IPurchasingTenantRow
{
    internal const int Requested = 1;
    internal const int Approved = 2;
    internal const int Refused = 3;

    public Guid CompanyId { get; set; }
    public Guid ClaimId { get; set; }
    public int StepNo { get; set; }
    public Guid OrderId { get; set; }
    public Guid SupplierReturnId { get; set; }
    public int Kind { get; set; }

    /// <summary>The two parts and their documents (<see cref="PurchaseReturnShareClaim"/>); only the request carries them.</summary>
    public string? ClaimJson { get; set; }
    public string? Reason { get; set; }

    /// <summary>On a decision: who wrote it, so that the table itself refuses an approval by the same person.</summary>
    public string? RequestedBy { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
}

public sealed partial class PurchasingDbContext
{
    /// <summary>Step 1 is the claim with its reason; step 2 is the approval, or the refusal with a reason.</summary>
    internal const string ReturnShareStepCheck =
        "([StepNo] = 1 AND [Kind] = 1 AND [ClaimJson] IS NOT NULL AND ISJSON([ClaimJson]) = 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0 AND [RequestedBy] IS NULL) "
        + "OR ([StepNo] = 2 AND [Kind] IN (2, 3) AND [ClaimJson] IS NULL AND [RequestedBy] IS NOT NULL AND LEN([RequestedBy]) > 0 "
        + "AND ([Kind] = 3 OR [ActorId] COLLATE " + IdentityCollation + " <> [RequestedBy] COLLATE " + IdentityCollation + ") "
        + "AND ([Kind] = 2 OR [Reason] IS NOT NULL) AND ([Reason] IS NULL OR LEN([Reason]) > 0))";

    internal const string ReturnShareIdentityCheck = "[ClaimId] <> " + EmptyGuid + " AND [SupplierReturnId] <> " + EmptyGuid
        + " AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64";

    internal DbSet<PurchaseReturnShareStepRow> ReturnShareSteps => Set<PurchaseReturnShareStepRow>();

    private void ConfigureReturnShares(ModelBuilder modelBuilder)
    {
        var step = modelBuilder.Entity<PurchaseReturnShareStepRow>();
        step.ToTable("SupplierReturnShareSteps", Schema, table =>
        {
            table.HasCheckConstraint("CK_SupplierReturnShareSteps_Step", ReturnShareStepCheck);
            table.HasCheckConstraint("CK_SupplierReturnShareSteps_Identity", ReturnShareIdentityCheck);
        });
        step.HasKey(row => new { row.CompanyId, row.ClaimId, row.StepNo });
        step.Property(row => row.StepNo).ValueGeneratedNever();
        step.Property(row => row.Reason).HasMaxLength(PurchaseReturnShares.ReasonMaximumLength);
        step.Property(row => row.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.RequestedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        step.Property(row => row.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        step.HasIndex(row => new { row.CompanyId, row.IdempotencyKeyHash }).IsUnique();
        step.HasIndex(row => new { row.CompanyId, row.OrderId });
        step.HasIndex(row => new { row.CompanyId, row.SupplierReturnId });
        step.HasOne<PurchaseOrderRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.OrderId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        step.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }

    /// <summary>A step is never changed or deleted: another answer is another claim.</summary>
    private void GuardReturnShares()
    {
        if (ChangeTracker.Entries<PurchaseReturnShareStepRow>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("İade payı kaydı değiştirilemez; yeni karar yeni kayıttır.");
    }
}
