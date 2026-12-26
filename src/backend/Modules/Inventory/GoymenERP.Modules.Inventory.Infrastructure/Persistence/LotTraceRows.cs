using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>ALS-D174: one state of a received lot; the last version counts and no version is ever changed.</summary>
internal sealed class LotTraceRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid LotId { get; set; }
    public long Version { get; set; }
    public string? OriginCountryCode { get; set; }
    public string? DeclaredQuality { get; set; }
    public string? TraceHold { get; set; }

    /// <summary>The labels this hold took out of free stock, and which its end frees; goods blocked for another reason are not among them.</summary>
    public string HeldLabelIdsJson { get; set; } = "[]";

    /// <summary>A release by somebody else, not a change of the facts.</summary>
    public bool IsRelease { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>The reservations of the purchase line that wait until the lot of this acceptance is free.</summary>
internal sealed class LotTraceReservationRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid AcceptanceId { get; set; }
    public Guid LotId { get; set; }
    public string RequestJson { get; set; } = "{}";
    public DateTimeOffset RecordedAtUtc { get; set; }
    public DateTimeOffset? LinkedAtUtc { get; set; }
}

public sealed partial class InventoryDbContext
{
    internal const string LotTraceCheck = "[Version] >= 1 AND ([OriginCountryCode] IS NULL OR [OriginCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]') "
        + "AND ([DeclaredQuality] IS NULL OR LEN(LTRIM(RTRIM([DeclaredQuality]))) > 0) "
        + "AND (([TraceHold] IS NULL AND (([OriginCountryCode] IS NULL AND [DeclaredQuality] IS NULL) OR ([OriginCountryCode] IS NOT NULL AND [DeclaredQuality] IS NOT NULL))) "
        + "OR [TraceHold] = N'DocumentsPending' OR ([TraceHold] = N'QualityControlPending' AND [OriginCountryCode] IS NOT NULL AND [DeclaredQuality] IS NOT NULL)) "
        + "AND ISJSON([HeldLabelIdsJson], ARRAY) = 1 AND ([TraceHold] IS NOT NULL OR [HeldLabelIdsJson] = N'[]') AND ([IsRelease] = 0 OR [TraceHold] IS NULL) "
        + "AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0";

    internal const string LotTraceReservationCheck = "ISJSON([RequestJson], OBJECT) = 1 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 "
        + "AND ([LinkedAtUtc] IS NULL OR [LinkedAtUtc] >= [RecordedAtUtc])";

    internal DbSet<LotTraceRow> LotTraces => Set<LotTraceRow>();
    internal DbSet<LotTraceReservationRow> LotTraceReservations => Set<LotTraceReservationRow>();

    private void ConfigureLotTraces(ModelBuilder modelBuilder)
    {
        var trace = modelBuilder.Entity<LotTraceRow>();
        trace.ToTable("LotTraces", Schema, table => table.HasCheckConstraint("CK_LotTraces_Values", LotTraceCheck));
        trace.HasKey(row => new { row.CompanyId, row.LotId, row.Version });
        trace.Property(row => row.Version).ValueGeneratedNever();
        trace.Property(row => row.OriginCountryCode).HasMaxLength(2);
        trace.Property(row => row.DeclaredQuality).HasMaxLength(InventoryLotTraceV1.MaximumQualityLength);
        trace.Property(row => row.TraceHold).HasMaxLength(32);
        trace.Property(row => row.Reason).HasMaxLength(InventoryLotTraceV1.MaximumReasonLength);
        trace.Property(row => row.RecordedBy).HasMaxLength(128);
        trace.Property(row => row.CorrelationId).HasMaxLength(128);
        trace.HasOne<LotRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.LotId }).HasPrincipalKey(lot => new { lot.CompanyId, lot.Id })
            .OnDelete(DeleteBehavior.Restrict);
        trace.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var reservation = modelBuilder.Entity<LotTraceReservationRow>();
        reservation.ToTable("LotTraceReservations", Schema, table => table.HasCheckConstraint("CK_LotTraceReservations_Values", LotTraceReservationCheck));
        reservation.HasKey(row => new { row.CompanyId, row.AcceptanceId });
        reservation.HasIndex(row => new { row.CompanyId, row.LotId });
        reservation.HasOne<LotRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.LotId }).HasPrincipalKey(lot => new { lot.CompanyId, lot.Id })
            .OnDelete(DeleteBehavior.Restrict);
        reservation.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
