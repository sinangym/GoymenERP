using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D162: one appended step of the weight history of an invoice's share of a weighed receipt.</summary>
internal abstract class PurchaseInvoiceWeightStepRowBase : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public Guid AcceptanceId { get; set; }
    public int StepNo { get; set; }
    public int DecisionNo { get; set; }
    public int Kind { get; set; }
    public bool? SameWeight { get; set; }
    public decimal? DocumentKg { get; set; }
    public decimal? ScaleKg { get; set; }
    public decimal? LabelKg { get; set; }
    public int? Source { get; set; }
    public bool NeedsApproval { get; set; }
    public bool HasDifference { get; set; }
    public string? Reason { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }

    public PurchaseInvoiceWeightStep ToStep() => new(StepNo, DecisionNo, (PurchaseInvoiceWeightStepKind)Kind,
        SameWeight is { } same ? new(same, DocumentKg, ScaleKg, LabelKg, (PurchaseInvoiceWeightSource?)Source) : null, NeedsApproval, HasDifference,
        Reason, ActorId, RecordedAtUtc);
}

internal sealed class PurchaseInvoiceWeightStepRow : PurchaseInvoiceWeightStepRowBase;

/// <summary>The same history for a receipt without an order, whose share has its own binding table.</summary>
internal sealed class PurchaseInvoiceUnorderedWeightStepRow : PurchaseInvoiceWeightStepRowBase
{
    public Guid AcceptanceLineId { get; set; }
}

/// <summary>
/// ALS-D159: the same history for goods that left the receipt before the invoice without a recorded weight. The history belongs to the undo
/// step, whichever invoice it was entered on; the invoice columns say where.
/// </summary>
internal sealed class PurchaseReceiptAdjustmentWeightStepRow : PurchaseInvoiceWeightStepRowBase
{
    public Guid AdjustmentId { get; set; }
}

public sealed partial class PurchasingDbContext
{
    /// <summary>A return's weight is always a figure with its source, never the piece ratio.</summary>
    internal const string ReceiptAdjustmentWeightCheck = "[SameWeight] IS NULL OR ([SameWeight] = 0 AND [Source] IS NOT NULL)";

    /// <summary>An answer (1) names equal or different pieces and at most one source with its own figure; an approval (2) or a refusal (3) carries none.</summary>
    internal const string InvoiceWeightStepCheck = "[StepNo] >= 1 AND [DecisionNo] >= 1 AND LEN([ActorId]) > 0 AND (([Kind] = 1 AND [SameWeight] IS NOT NULL "
        + "AND ([DocumentKg] IS NULL OR [DocumentKg] > 0) AND ([ScaleKg] IS NULL OR [ScaleKg] > 0) AND ([LabelKg] IS NULL OR [LabelKg] > 0) "
        + "AND (([SameWeight] = 1 AND [Source] IS NULL) "
        + "OR ([SameWeight] = 0 AND [Source] IS NULL AND [NeedsApproval] = 0 AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL) "
        + "OR ([SameWeight] = 0 AND [NeedsApproval] = 1 AND [Source] IS NOT NULL AND (([Source] = 1 AND [DocumentKg] IS NOT NULL) "
        + "OR ([Source] = 2 AND [ScaleKg] IS NOT NULL) OR ([Source] = 3 AND [LabelKg] IS NOT NULL))))) "
        + "OR ([Kind] IN (2,3) AND [SameWeight] IS NULL AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL AND [Source] IS NULL "
        + "AND [NeedsApproval] = 0 AND [HasDifference] = 0)) "
        + "AND (([Kind] <> 3 AND [NeedsApproval] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0))";

    internal DbSet<PurchaseInvoiceWeightStepRow> InvoiceWeightSteps => Set<PurchaseInvoiceWeightStepRow>();
    internal DbSet<PurchaseInvoiceUnorderedWeightStepRow> InvoiceUnorderedWeightSteps => Set<PurchaseInvoiceUnorderedWeightStepRow>();

    internal DbSet<PurchaseReceiptAdjustmentWeightStepRow> ReceiptAdjustmentWeightSteps => Set<PurchaseReceiptAdjustmentWeightStepRow>();

    private void ConfigureInvoiceWeightShares(ModelBuilder modelBuilder)
    {
        var step = modelBuilder.Entity<PurchaseInvoiceWeightStepRow>();
        ConfigureInvoiceWeightSteps(step, "InvoiceWeightSteps");
        step.HasKey(row => new { row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId, row.StepNo });
        step.HasOne<PurchaseInvoiceReceiptBindingRow>().WithMany()
            .HasForeignKey(row => new { row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId }).OnDelete(DeleteBehavior.Restrict);

        var unordered = modelBuilder.Entity<PurchaseInvoiceUnorderedWeightStepRow>();
        ConfigureInvoiceWeightSteps(unordered, "InvoiceUnorderedWeightSteps");
        unordered.HasKey(row => new { row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId, row.AcceptanceLineId, row.StepNo });
        unordered.HasOne<PurchaseInvoiceUnorderedMaterialShareBindingRow>().WithMany().HasConstraintName("FK_InvoiceUnorderedWeightSteps_ShareBindings")
            .HasForeignKey(row => new { row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId, row.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);

        var returned = modelBuilder.Entity<PurchaseReceiptAdjustmentWeightStepRow>();
        ConfigureInvoiceWeightSteps(returned, "ReceiptAdjustmentWeightSteps");
        returned.ToTable(table => table.HasCheckConstraint("CK_ReceiptAdjustmentWeightSteps_Figure", ReceiptAdjustmentWeightCheck));
        returned.HasKey(row => new { row.CompanyId, row.AcceptanceId, row.AdjustmentId, row.StepNo });
        returned.HasOne<PurchaseInvoiceReceiptBindingRow>().WithMany().HasConstraintName("FK_ReceiptAdjustmentWeightSteps_Bindings")
            .HasForeignKey(row => new { row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId }).OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureInvoiceWeightSteps<T>(EntityTypeBuilder<T> step, string name) where T : PurchaseInvoiceWeightStepRowBase
    {
        step.ToTable(name, Schema, table => table.HasCheckConstraint("CK_" + name + "_Step", InvoiceWeightStepCheck));
        step.Property(row => row.StepNo).ValueGeneratedNever();
        step.Property(row => row.DocumentKg).HasPrecision(18, PurchaseInvoiceWeightLedger.WeightScale);
        step.Property(row => row.ScaleKg).HasPrecision(18, PurchaseInvoiceWeightLedger.WeightScale);
        step.Property(row => row.LabelKg).HasPrecision(18, PurchaseInvoiceWeightLedger.WeightScale);
        step.Property(row => row.Reason).HasMaxLength(PurchaseInvoiceWeightLedger.ReasonMaximumLength);
        step.Property(row => row.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.Property(row => row.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation);
        step.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }

    /// <summary>A step is never changed or deleted; a correction is another step.</summary>
    private void GuardInvoiceWeightSteps()
    {
        if (ChangeTracker.Entries<PurchaseInvoiceWeightStepRowBase>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Fatura kilo kaydı değiştirilemez; düzeltme yeni kayıttır.");
    }
}
