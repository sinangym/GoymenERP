using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>LOJ-D31: one version of a dispatch note's vehicle, driver and carrier; appended, never changed.</summary>
internal sealed class DispatchNoteTransportRow : ILogisticsTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InstructionId { get; set; }
    public Guid DispatchNoteId { get; set; }
    public long Version { get; set; }
    public string? VehiclePlate { get; set; }
    public string? TrailerPlate { get; set; }
    public string? CarrierName { get; set; }
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
    public string? DriverNationalId { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class LogisticsDbContext
{
    internal const string DispatchTransportContentCheck = "[VehiclePlate] IS NOT NULL OR [TrailerPlate] IS NOT NULL OR [CarrierName] IS NOT NULL "
        + "OR [DriverName] IS NOT NULL OR [DriverPhone] IS NOT NULL OR [DriverNationalId] IS NOT NULL";

    internal const string DispatchTransportIdentityCheck = "[Version] >= 1 AND LEN([RecordedBy]) > 0 "
        + "AND ([DriverNationalId] IS NULL OR (LEN([DriverNationalId]) = 11 AND [DriverNationalId] NOT LIKE '%[^0-9]%'))";

    internal DbSet<DispatchNoteTransportRow> DispatchNoteTransports => Set<DispatchNoteTransportRow>();

    private void ConfigureDispatchTransports(ModelBuilder modelBuilder)
    {
        var item = modelBuilder.Entity<DispatchNoteTransportRow>();
        item.ToTable("DispatchNoteTransports", Schema, table =>
        {
            table.HasCheckConstraint("CK_DispatchNoteTransports_Content", DispatchTransportContentCheck);
            table.HasCheckConstraint("CK_DispatchNoteTransports_Identity", DispatchTransportIdentityCheck);
        });
        item.HasKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId, x.Version });
        item.Property(x => x.VehiclePlate).HasMaxLength(DispatchNoteTransport.PlateMaximumLength).IsUnicode(false);
        item.Property(x => x.TrailerPlate).HasMaxLength(DispatchNoteTransport.PlateMaximumLength).IsUnicode(false);
        item.Property(x => x.CarrierName).HasMaxLength(DispatchNoteTransport.NameMaximumLength);
        item.Property(x => x.DriverName).HasMaxLength(DispatchNoteTransport.NameMaximumLength);
        item.Property(x => x.DriverPhone).HasMaxLength(DispatchNoteTransport.PhoneMaximumLength).IsUnicode(false);
        item.Property(x => x.DriverNationalId).HasMaxLength(DispatchNoteTransport.NationalIdLength).IsUnicode(false);
        item.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        item.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        item.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        item.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        item.HasIndex(x => new { x.CompanyId, x.KeyHash }).IsUnique().HasDatabaseName("UX_DispatchNoteTransports_Key");
        item.HasOne<DispatchNoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId }).OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
