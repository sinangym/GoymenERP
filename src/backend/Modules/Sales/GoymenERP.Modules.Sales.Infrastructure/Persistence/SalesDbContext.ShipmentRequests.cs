using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-109 (DEC-SAL-003, K-04): one order line's shipment request ledger (<c>sales.ShipmentRequestLedgers</c>). Only the requested
/// total, the version (the optimistic token) and the update time move.
/// </summary>
internal sealed class ShipmentRequestLedgerRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderLineId { get; set; }
    public Guid OrderId { get; set; }
    public Guid UnitId { get; set; }
    public decimal RequestedQuantity { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>AG-109: one revision of one shipment request (<c>sales.ShipmentRequestRevisions</c>), APPEND-ONLY.</summary>
internal sealed class ShipmentRequestRevisionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid RequestId { get; set; }
    public int Revision { get; set; }
    public int Sequence { get; set; }
    public Guid OrderId { get; set; }
    public Guid OrderLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Delta { get; set; }
    public DateOnly RequestedDate { get; set; }
    public string? DeliveryAddress { get; set; }
    public int Change { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string? Reason { get; set; }
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>S29 rule (e): the line's shipped total when the request was first recorded (line unit).</summary>
    public decimal ShippedBefore { get; set; }
}

/// <summary>AG-109 (ADR-011 §2–§8): the shipment request commands' own attempt records (append-only).</summary>
internal sealed class ShipmentRequestAttemptRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public int Outcome { get; set; }
    public Guid OrderLineId { get; set; }
    public string? RefusalJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class SalesDbContext
{
    internal const string ShipmentRequestLedgerQuantityConstraint = "[RequestedQuantity] >= 0 AND [Version] >= 1";

    internal const string ShipmentRequestRevisionFactsConstraint =
        "[Revision] >= 1 AND [Sequence] >= 1 AND [Quantity] >= 0 AND [Change] IN (1, 2, 3) "
        + "AND (([Revision] = 1 AND [Change] = 1 AND [Quantity] > 0 AND [Delta] = [Quantity]) OR ([Revision] > 1 AND [Change] <> 1)) "
        + "AND ([DeliveryAddress] IS NULL OR LEN([DeliveryAddress]) > 0) AND ([Reason] IS NULL OR LEN([Reason]) > 0) "
        + "AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [ShippedBefore] >= 0";

    internal const string ShipmentRequestAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesShipmentRequestCommands.RequestV1 + "', N'" + SalesShipmentRequestCommands.ReviseV1 + "', N'"
        + SalesShipmentRequestCommands.WithdrawRemainderV1 + "')";

    internal const string ShipmentRequestAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [RefusalJson] IS NULL) OR ([Outcome] = 2 AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    internal DbSet<ShipmentRequestLedgerRow> ShipmentRequestLedgers => Set<ShipmentRequestLedgerRow>();

    internal DbSet<ShipmentRequestRevisionRow> ShipmentRequestRevisions => Set<ShipmentRequestRevisionRow>();

    internal DbSet<ShipmentRequestAttemptRow> ShipmentRequestAttempts => Set<ShipmentRequestAttemptRow>();

    private void ConfigureShipmentRequests(ModelBuilder modelBuilder)
    {
        var ledger = modelBuilder.Entity<ShipmentRequestLedgerRow>();
        ledger.ToTable("ShipmentRequestLedgers", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRequestLedgers_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ShipmentRequestLedgers_Quantity", ShipmentRequestLedgerQuantityConstraint);
            table.HasCheckConstraint("CK_ShipmentRequestLedgers_Text", "LEN([CorrelationId]) > 0");
        });
        ledger.HasKey(x => new { x.CompanyId, x.OrderLineId });
        ledger.Property(x => x.RequestedQuantity).HasPrecision(18, SalesShipmentRequestLedger.MaximumQuantityScale);
        ledger.Property(x => x.Version).IsConcurrencyToken();
        ledger.Property(x => x.RowVersion).IsRowVersion();
        ledger.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        ledger.HasIndex(x => new { x.CompanyId, x.OrderId }).HasDatabaseName("IX_ShipmentRequestLedgers_Order");
        ledger.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        ledger.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        ledger.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var revision = modelBuilder.Entity<ShipmentRequestRevisionRow>();
        revision.ToTable("ShipmentRequestRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRequestRevisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [RequestId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ShipmentRequestRevisions_Facts", ShipmentRequestRevisionFactsConstraint);
        });
        revision.HasKey(x => new { x.CompanyId, x.RequestId, x.Revision });
        revision.Property(x => x.Quantity).HasPrecision(18, SalesShipmentRequestLedger.MaximumQuantityScale);
        revision.Property(x => x.Delta).HasPrecision(18, SalesShipmentRequestLedger.MaximumQuantityScale);
        revision.Property(x => x.ShippedBefore).HasPrecision(18, SalesShipmentRequestLedger.MaximumQuantityScale);
        revision.Property(x => x.RequestedDate).HasColumnType("date");
        revision.Property(x => x.DeliveryAddress).HasMaxLength(SalesShipmentRequestLedger.MaximumAddressLength);
        revision.Property(x => x.RecordedBy).HasMaxLength(SalesShipmentRequestLedger.MaximumActorLength).IsRequired();
        revision.Property(x => x.Reason).HasMaxLength(SalesShipmentRequestLedger.MaximumReasonLength);
        revision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        revision.HasIndex(x => new { x.CompanyId, x.OrderLineId, x.Sequence }).IsUnique()
            .HasDatabaseName("UX_ShipmentRequestRevisions_Sequence");
        revision.HasIndex(x => new { x.CompanyId, x.OrderId }).HasDatabaseName("IX_ShipmentRequestRevisions_Order");
        revision.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<ShipmentRequestLedgerRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OrderLineId })
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<ShipmentRequestAttemptRow>();
        attempt.ToTable("ShipmentRequestAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRequestAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_ShipmentRequestAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_ShipmentRequestAttempts_Command", ShipmentRequestAttemptCommandConstraint);
            table.HasCheckConstraint("CK_ShipmentRequestAttempts_Outcome", ShipmentRequestAttemptOutcomeConstraint);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
