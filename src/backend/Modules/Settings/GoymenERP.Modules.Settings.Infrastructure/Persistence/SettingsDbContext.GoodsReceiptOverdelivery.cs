using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

internal sealed class GoodsReceiptOverdeliveryPolicyRow
{
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid PolicyId { get; set; }
    public decimal WarningPercent { get; set; }
    public decimal ApprovalPercent { get; set; }
    public string PublishedBy { get; set; } = string.Empty;
    public DateTimeOffset PublishedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public sealed partial class SettingsDbContext
{
    internal const string GoodsReceiptOverdeliveryIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0";
    internal const string GoodsReceiptOverdeliveryValuesCheck = "[WarningPercent] >= 0 AND [WarningPercent] <= [ApprovalPercent] AND [ApprovalPercent] <= 100";
    internal const string GoodsReceiptOverdeliveryPublicationCheck =
        "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0";
    internal DbSet<GoodsReceiptOverdeliveryPolicyRow> GoodsReceiptOverdeliveryPolicies => Set<GoodsReceiptOverdeliveryPolicyRow>();

    private void ConfigureGoodsReceiptOverdeliveryPolicies(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<GoodsReceiptOverdeliveryPolicyRow>();
        row.ToTable("GoodsReceiptOverdeliveryPolicies", Schema, table =>
        {
            table.HasCheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Identity", GoodsReceiptOverdeliveryIdentityCheck);
            table.HasCheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Values", GoodsReceiptOverdeliveryValuesCheck);
            table.HasCheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Publication", GoodsReceiptOverdeliveryPublicationCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Version });
        row.HasIndex(x => new { x.CompanyId, x.PolicyId }).IsUnique();
        row.Property(x => x.WarningPercent).HasPrecision(9, 6);
        row.Property(x => x.ApprovalPercent).HasPrecision(9, 6);
        row.Property(x => x.PublishedBy).HasMaxLength(128);
        row.Property(x => x.Reason).HasMaxLength(4000);
        row.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
