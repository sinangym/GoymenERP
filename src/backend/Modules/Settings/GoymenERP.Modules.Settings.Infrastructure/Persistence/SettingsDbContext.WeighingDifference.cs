using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

internal sealed class WeighingDifferencePolicyRow
{
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid PolicyId { get; set; }
    public decimal ExcessApprovalRatePercent { get; set; }
    public string PublishedBy { get; set; } = string.Empty;
    public DateTimeOffset PublishedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public sealed partial class SettingsDbContext
{
    internal const string WeighingDifferenceIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0";
    internal const string WeighingDifferenceValuesCheck = "[ExcessApprovalRatePercent] > 0 AND [ExcessApprovalRatePercent] <= 100";
    internal const string WeighingDifferencePublicationCheck =
        "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0";
    internal DbSet<WeighingDifferencePolicyRow> WeighingDifferencePolicies => Set<WeighingDifferencePolicyRow>();

    private void ConfigureWeighingDifferencePolicies(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<WeighingDifferencePolicyRow>();
        row.ToTable("WeighingDifferencePolicies", Schema, table =>
        {
            table.HasCheckConstraint("CK_WeighingDifferencePolicies_Identity", WeighingDifferenceIdentityCheck);
            table.HasCheckConstraint("CK_WeighingDifferencePolicies_Values", WeighingDifferenceValuesCheck);
            table.HasCheckConstraint("CK_WeighingDifferencePolicies_Publication", WeighingDifferencePublicationCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Version });
        row.HasIndex(x => new { x.CompanyId, x.PolicyId }).IsUnique();
        row.Property(x => x.ExcessApprovalRatePercent).HasPrecision(7, 4);
        row.Property(x => x.PublishedBy).HasMaxLength(128);
        row.Property(x => x.Reason).HasMaxLength(4000);
        row.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
