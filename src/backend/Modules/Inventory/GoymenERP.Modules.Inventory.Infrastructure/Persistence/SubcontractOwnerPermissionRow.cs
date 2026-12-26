using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Q06: one customer's permission to send its goods out on one subcontract order. Only the decision is written later, once.</summary>
internal sealed class SubcontractOwnerPermissionRow : IInventoryTenantRow
{
    public const int Pending = 1, Approved = 2, Rejected = 3;

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SubcontractOrderId { get; set; }
    public Guid OwnerPartyId { get; set; }
    public decimal QuantityKg { get; set; }
    public string? Document { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed partial class InventoryDbContext
{
    internal const string SubcontractOwnerPermissionValuesCheck =
        "[QuantityKg] > 0 AND ([Document] IS NULL OR LEN(LTRIM(RTRIM([Document]))) > 0) "
        + "AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    internal DbSet<SubcontractOwnerPermissionRow> SubcontractOwnerPermissions => Set<SubcontractOwnerPermissionRow>();

    private void ConfigureSubcontractOwnerPermissions(ModelBuilder modelBuilder)
    {
        var permission = modelBuilder.Entity<SubcontractOwnerPermissionRow>();
        permission.ToTable("SubcontractOwnerPermissions", Schema, table =>
        {
            table.HasCheckConstraint("CK_SubcontractOwnerPermissions_Values", SubcontractOwnerPermissionValuesCheck);
            // The same two-person rule as a short shipment weight: a decision has its person, time and reason, and is another person's.
            table.HasCheckConstraint("CK_SubcontractOwnerPermissions_Decision", ShipmentShortfallDecisionCheck);
        });
        permission.HasKey(row => new { row.CompanyId, row.Id });
        permission.Property(row => row.QuantityKg).HasPrecision(18, 3);
        permission.Property(row => row.Document).HasMaxLength(128);
        permission.Property(row => row.Reason).HasMaxLength(1000);
        permission.Property(row => row.RecordedBy).HasMaxLength(128);
        permission.Property(row => row.CorrelationId).HasMaxLength(128);
        permission.Property(row => row.DecidedBy).HasMaxLength(128);
        permission.Property(row => row.DecisionReason).HasMaxLength(1000);
        permission.Property(row => row.RowVersion).IsRowVersion();
        permission.HasIndex(row => new { row.CompanyId, row.SubcontractOrderId, row.OwnerPartyId });
        permission.HasIndex(row => new { row.CompanyId, row.Status, row.RecordedAtUtc });
        permission.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
