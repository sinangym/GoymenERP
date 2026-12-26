using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>The class an output label of production was given, once; never changed.</summary>
internal sealed class OutputAccountClassRow : IInventoryTenantRow
{
    public const string ProductCard = "ProductCard";
    public const string Recorder = "Recorder";
    public const string Later = "Later";

    public Guid CompanyId { get; set; }
    public Guid LabelId { get; set; }
    public string AccountClass { get; set; } = string.Empty;
    public string Basis { get; set; } = string.Empty;
    /// <summary>Only when it was given later.</summary>
    public string? Reason { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string OutputAccountClassCheck = "[AccountClass] IN ('SemiFinished','FinishedProduced') AND LEN([RecordedBy]) > 0 "
        + "AND LEN([CorrelationId]) > 0 AND (([Basis] IN ('ProductCard','Recorder') AND [Reason] IS NULL) "
        + "OR ([Basis] = 'Later' AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0))";

    internal DbSet<OutputAccountClassRow> OutputAccountClasses => Set<OutputAccountClassRow>();

    private void ConfigureOutputAccountClasses(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OutputAccountClassRow>();
        entity.ToTable("OutputAccountClasses", Schema, table => table.HasCheckConstraint("CK_OutputAccountClasses_Values", OutputAccountClassCheck));
        entity.HasKey(row => new { row.CompanyId, row.LabelId });
        entity.Property(row => row.AccountClass).HasMaxLength(32).IsUnicode(false);
        entity.Property(row => row.Basis).HasMaxLength(16).IsUnicode(false);
        entity.Property(row => row.Reason).HasMaxLength(InventoryOutputAccountClassApiV1.MaximumReasonLength);
        entity.Property(row => row.RecordedBy).HasMaxLength(128);
        entity.Property(row => row.CorrelationId).HasMaxLength(128);
        LabelOf(entity);
        entity.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
