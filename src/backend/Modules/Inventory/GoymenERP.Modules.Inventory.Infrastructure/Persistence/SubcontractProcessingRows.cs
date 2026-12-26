using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>URT-D127: one return of processed goods. Only its status moves, and who closed it.</summary>
internal sealed class SubcontractProcessingRow : IInventoryTenantRow
{
    public const string Pending = InventorySubcontractProcessingStatusesV1.Pending;

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SubcontractOrderId { get; set; }
    public Guid SubcontractorPartyId { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public DateOnly ReceivedOn { get; set; }
    public Guid LocationId { get; set; }
    public decimal InputKg { get; set; }
    public decimal OutputKg { get; set; }
    public decimal ScrapKg { get; set; }
    public decimal LossKg { get; set; }
    public string? LossReason { get; set; }
    public string Process { get; set; } = string.Empty;
    /// <summary>What the published profile allowed at the return, and which profile that was.</summary>
    public decimal TolerancePercent { get; set; }
    public string ToleranceSource { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public string? ClosingReason { get; set; }
}

/// <summary>One label that went in or came out; its movement, once there is one, has the same source line.</summary>
internal sealed class SubcontractProcessingLineRow : IInventoryTenantRow
{
    /// <summary><see cref="OutputClass"/> of material that went in.</summary>
    public const string Input = "Input";

    public Guid CompanyId { get; set; }
    /// <summary>The issue's or the output's own id, and the source line of its movement.</summary>
    public Guid LineId { get; set; }
    public Guid ProcessingId { get; set; }
    public int LineNumber { get; set; }
    public string OutputClass { get; set; } = string.Empty;
    public Guid LabelId { get; set; }
    public string LabelCode { get; set; } = string.Empty;
    public Guid ProductId { get; set; }
    public decimal QuantityKg { get; set; }
    public int? PieceCount { get; set; }
    public string? ProductVersion { get; set; }
    public string? HeatNumber { get; set; }
    public string? CoilNumber { get; set; }
    public string? AccountClass { get; set; }
    /// <summary>The card's own at the return; null for material that went in.</summary>
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
}

/// <summary>What a finalized supplier invoice charged for a subcontract order; written from the invoice, never changed.</summary>
internal sealed class SubcontractServiceInvoiceLineRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public Guid SubcontractOrderId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid SourceEventId { get; set; }
    public int LineNo { get; set; }
    public DateOnly InvoiceDate { get; set; }
    /// <summary>The whole line; how much of a shared line belongs to this order is not known.</summary>
    public decimal NetTl { get; set; }
    public bool IsShared { get; set; }
}

/// <summary>The part of an invoiced service that entered the cost of a return. The parts of a line are numbered from 1, so a line is linked once.</summary>
internal sealed class SubcontractProcessingServiceRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceLineId { get; set; }
    public Guid SubcontractOrderId { get; set; }
    public int PartNumber { get; set; }
    public Guid ProcessingId { get; set; }
    public decimal ShareTl { get; set; }
    public string LinkedBy { get; set; } = string.Empty;
    public DateTimeOffset LinkedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string SubcontractProcessingCheck =
        "[InputKg] = [OutputKg] + [ScrapKg] + [LossKg] AND [OutputKg] > 0 AND [ScrapKg] >= 0 AND [LossKg] >= 0 AND LEN([DocumentNumber]) > 0 "
        + "AND (([LossKg] = 0 AND [LossReason] IS NULL) OR ([LossKg] > 0 AND [LossReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LossReason]))) > 0)) "
        + "AND [TolerancePercent] >= 0 AND LEN([ToleranceSource]) > 0 AND LEN([Process]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 "
        + "AND (([Status] IN ('Pending','Recorded') AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosingReason] IS NULL) "
        + "OR ([Status] IN ('Recorded','Rejected','Reversed') AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL AND LEN(LTRIM(RTRIM([ClosingReason]))) > 0)) "
        // A loss above the tolerance is in the stock only after somebody approved it.
        + "AND ([Status] <> 'Recorded' OR [ClosedBy] IS NOT NULL OR [LossKg] * 100 <= [TolerancePercent] * [InputKg]) "
        // Approving a loss is somebody else's; taking back one's own record is not.
        + "AND ([Status] NOT IN ('Recorded','Rejected') OR [ClosedBy] IS NULL "
        + "OR [ClosedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)";

    internal const string SubcontractProcessingLineCheck =
        "[LineNumber] >= 1 AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) AND [OutputClass] IN ('Input','GoodProduct','SecondQuality','Scrap') "
        + "AND (([OutputClass] = 'Input' AND [ProductCode] IS NULL AND [ProductName] IS NULL AND [ProductVersion] IS NULL AND [AccountClass] IS NULL) OR ([OutputClass] <> 'Input' AND [ProductCode] IS NOT NULL AND [ProductName] IS NOT NULL AND [ProductVersion] IS NOT NULL)) "
        + "AND ([AccountClass] IS NULL OR ([OutputClass] <> 'Scrap' AND [AccountClass] IN ('SemiFinished','FinishedProduced')))";

    internal DbSet<SubcontractProcessingRow> SubcontractProcessings => Set<SubcontractProcessingRow>();
    internal DbSet<SubcontractProcessingLineRow> SubcontractProcessingLines => Set<SubcontractProcessingLineRow>();
    internal DbSet<SubcontractServiceInvoiceLineRow> SubcontractServiceInvoiceLines => Set<SubcontractServiceInvoiceLineRow>();
    internal DbSet<SubcontractProcessingServiceRow> SubcontractProcessingServices => Set<SubcontractProcessingServiceRow>();

    private void ConfigureSubcontractProcessings(ModelBuilder modelBuilder)
    {
        var processing = modelBuilder.Entity<SubcontractProcessingRow>();
        processing.ToTable("SubcontractProcessings", Schema, table => table.HasCheckConstraint("CK_SubcontractProcessings_Values", SubcontractProcessingCheck));
        processing.HasKey(row => row.Id);
        processing.HasAlternateKey(row => new { row.CompanyId, row.Id });
        // The same return is not recorded twice, whoever records it.
        processing.HasIndex(row => new { row.CompanyId, row.SubcontractOrderId, row.DocumentNumber }).IsUnique()
            .HasFilter("[Status] IN ('Pending','Recorded')");
        processing.Property(row => row.Process).HasMaxLength(32).IsUnicode(false);
        processing.Property(row => row.TolerancePercent).HasPrecision(9, 4);
        processing.Property(row => row.ToleranceSource).HasMaxLength(128);
        processing.Property(row => row.Status).HasMaxLength(16).IsUnicode(false).IsConcurrencyToken();
        processing.Property(row => row.ClosedBy).HasMaxLength(128);
        processing.Property(row => row.ClosingReason).HasMaxLength(InventorySubcontractProcessingApiV1.MaximumReasonLength);
        processing.Property(row => row.DocumentNumber).HasMaxLength(InventorySubcontractProcessingApiV1.MaximumDocumentNumberLength);
        processing.Property(row => row.InputKg).HasPrecision(18, 3);
        processing.Property(row => row.OutputKg).HasPrecision(18, 3);
        processing.Property(row => row.ScrapKg).HasPrecision(18, 3);
        processing.Property(row => row.LossKg).HasPrecision(18, 3);
        processing.Property(row => row.LossReason).HasMaxLength(InventorySubcontractProcessingApiV1.MaximumReasonLength);
        processing.Property(row => row.RecordedBy).HasMaxLength(128);
        processing.Property(row => row.CorrelationId).HasMaxLength(128);
        processing.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<SubcontractProcessingLineRow>();
        line.ToTable("SubcontractProcessingLines", Schema, table => table.HasCheckConstraint("CK_SubcontractProcessingLines_Values", SubcontractProcessingLineCheck));
        line.HasKey(row => new { row.CompanyId, row.LineId });
        line.HasIndex(row => new { row.CompanyId, row.ProcessingId, row.LineNumber }).IsUnique();
        line.Property(row => row.OutputClass).HasMaxLength(16).IsUnicode(false);
        line.Property(row => row.QuantityKg).HasPrecision(18, 3);
        line.Property(row => row.ProductCode).HasMaxLength(256);
        line.Property(row => row.ProductName).HasMaxLength(512);
        // An output that waits for approval has no label yet, so there is no foreign key.
        line.HasIndex(row => new { row.CompanyId, row.LabelId });
        line.Property(row => row.LabelCode).HasMaxLength(64);
        line.Property(row => row.ProductVersion).HasMaxLength(128);
        line.Property(row => row.HeatNumber).HasMaxLength(64);
        line.Property(row => row.CoilNumber).HasMaxLength(64);
        line.Property(row => row.AccountClass).HasMaxLength(32).IsUnicode(false);
        line.HasOne<SubcontractProcessingRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ProcessingId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var invoice = modelBuilder.Entity<SubcontractServiceInvoiceLineRow>();
        invoice.ToTable("SubcontractServiceInvoiceLines", Schema, table => table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_Values", "[NetTl] >= 0 AND [LineNo] >= 1"));
        invoice.HasKey(row => new { row.CompanyId, row.InvoiceLineId, row.SubcontractOrderId });
        invoice.HasIndex(row => new { row.CompanyId, row.SubcontractOrderId });
        invoice.HasIndex(row => new { row.CompanyId, row.InvoiceId });
        invoice.Property(row => row.NetTl).HasPrecision(28, 8);
        invoice.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var service = modelBuilder.Entity<SubcontractProcessingServiceRow>();
        service.ToTable("SubcontractProcessingServices", Schema, table => table.HasCheckConstraint("CK_SubcontractProcessingServices_Values",
            "[PartNumber] >= 1 AND [ShareTl] >= 0 AND LEN([LinkedBy]) > 0 AND LEN([CorrelationId]) > 0"));
        service.HasKey(row => new { row.CompanyId, row.InvoiceLineId, row.PartNumber });
        service.Property(row => row.ShareTl).HasPrecision(18, 2);
        service.HasIndex(row => new { row.CompanyId, row.ProcessingId });
        service.Property(row => row.LinkedBy).HasMaxLength(128);
        service.Property(row => row.CorrelationId).HasMaxLength(128);
        service.HasOne<SubcontractProcessingRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ProcessingId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        service.HasOne<SubcontractServiceInvoiceLineRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.InvoiceLineId, row.SubcontractOrderId })
            .HasPrincipalKey(row => new { row.CompanyId, row.InvoiceLineId, row.SubcontractOrderId }).OnDelete(DeleteBehavior.Restrict);
        service.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
