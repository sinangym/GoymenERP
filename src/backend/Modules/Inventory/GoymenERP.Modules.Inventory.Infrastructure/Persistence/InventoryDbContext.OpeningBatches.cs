using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, DEC-MIG-001): one opening-count file submitted as a hash-bound batch and decided by
/// a separate approver. Status 1 = submitted, 2 = approved (its counts recorded through the opening-count core), 3 =
/// rejected. Append-only apart from the single decision; nothing is deleted.
/// </summary>
internal sealed class InventoryOpeningBatchRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Status { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public decimal TotalKg { get; set; }
    public DateOnly CountedOn { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    /// The opening-count core's refusal code when applying an approved batch stopped (a race after the approval's own
    /// re-validation); cleared when a later attempt completes. Only an approved batch carries it.
    /// </summary>
    public string? ApplyFailureCode { get; set; }
}

/// <summary>
/// One counted piece of an opening batch with its source identity (DEC-MIG-001) and the identities the opening count will
/// record: the count, label and lot ids are derived from the batch and line so a resumed apply reuses them.
/// </summary>
internal sealed class InventoryOpeningBatchLineRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public Guid CountId { get; set; }
    public Guid LabelId { get; set; }
    public string LabelCode { get; set; } = string.Empty;
    public Guid LotId { get; set; }
    public string? HeatNumber { get; set; }
    public string? CoilNumber { get; set; }
    public Guid ProductId { get; set; }
    public string ProductVersion { get; set; } = string.Empty;
    public decimal QuantityKg { get; set; }

    /// <summary>KIM-D90/KIM-D100 (B5): the file's Mikro stock code, the Mikro reconciliation and opening-cost key; never a card.</summary>
    public string? MikroStockCode { get; set; }

    /// <summary>KIM-D128 (B5): the counted pieces of a long product's label; null = not counted in pieces.</summary>
    public int? PieceCount { get; set; }

    /// <summary>YOL-D82 (B5): the kilograms are theoretical (the label was not weighed); <see cref="Note"/> says so.</summary>
    public bool TheoreticalWeight { get; set; }

    /// <summary>YOL-D82 (B5): the owner of stock the company does not own (tolling/consignment); null = the company.</summary>
    public Guid? OwnerPartyId { get; set; }

    /// <summary>The owner's account in this company; present exactly when <see cref="OwnerPartyId"/> is.</summary>
    public Guid? OwnerCompanyAccountId { get; set; }

    /// <summary>URT-D128: the accounting class of our own goods; 0 when the file does not say.</summary>
    public int CostClass { get; set; }

    /// <summary>YOL-D82 (B5): the counter's note (theoretical weight, an external statement difference, …).</summary>
    public string? Note { get; set; }

    /// <summary>
    /// Set when the batch is rejected, or when an approver excludes the pending line from an approved batch with a reason
    /// (YOL-D55): the line no longer holds its source record or label code, so the corrected file can carry the same source
    /// identities again (design "Ortak akış" step 2), and an approved batch never records it. Other lines hold both.
    /// </summary>
    public bool Released { get; set; }
}

public sealed partial class InventoryDbContext
{
    internal const string OpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [TotalKg] > 0 "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    /// <summary>
    /// B5: pieces are positive; the owner's party and account come together and are never empty; an unweighed label carries
    /// its note (YOL-D82); texts are never blank.
    /// </summary>
    internal const string OpeningBatchLineCountFactsCheck =
        "([PieceCount] IS NULL OR [PieceCount] > 0) "
        + "AND (([OwnerPartyId] IS NULL AND [OwnerCompanyAccountId] IS NULL) "
        + "OR ([OwnerPartyId] IS NOT NULL AND [OwnerCompanyAccountId] IS NOT NULL "
        + "AND [OwnerPartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OwnerCompanyAccountId] <> '00000000-0000-0000-0000-000000000000')) "
        + "AND ([TheoreticalWeight] = 0 OR LEN([Note]) > 0) "
        + "AND ([Note] IS NULL OR LEN([Note]) > 0) AND ([MikroStockCode] IS NULL OR LEN([MikroStockCode]) > 0)";

    internal DbSet<InventoryOpeningBatchRow> OpeningBatches => Set<InventoryOpeningBatchRow>();
    internal DbSet<InventoryOpeningBatchLineRow> OpeningBatchLines => Set<InventoryOpeningBatchLineRow>();

    private void ConfigureOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<InventoryOpeningBatchRow>();
        batch.ToTable("OpeningBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpeningBatches_State", OpeningBatchStateCheck);
            table.HasCheckConstraint("CK_OpeningBatches_Text",
                "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        batch.HasKey(x => new { x.CompanyId, x.Id });
        batch.Property(x => x.Id).ValueGeneratedNever();
        batch.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        batch.Property(x => x.ContentSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        batch.Property(x => x.TotalKg).HasPrecision(18, 3);
        batch.Property(x => x.SubmittedBy).HasMaxLength(128).IsRequired();
        batch.Property(x => x.DecidedBy).HasMaxLength(128);
        batch.Property(x => x.DecisionReason).HasMaxLength(1000);
        batch.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        batch.Property(x => x.ApplyFailureCode).HasMaxLength(64).IsUnicode(false);
        batch.Property(x => x.Version).IsConcurrencyToken();
        batch.HasIndex(x => new { x.CompanyId, x.ContentSha256 });
        batch.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = model.Entity<InventoryOpeningBatchLineRow>();
        line.ToTable("OpeningBatchLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningBatchLines_Identity",
                "[LineNumber] > 0 AND [CountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LabelId] <> '00000000-0000-0000-0000-000000000000' AND [LotId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [QuantityKg] > 0");
            table.HasCheckConstraint("CK_OpeningBatchLines_Text",
                "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([LabelCode]) > 0 AND LEN([ProductVersion]) > 0");
            table.HasCheckConstraint("CK_OpeningBatchLines_CountFacts", OpeningBatchLineCountFactsCheck);
            table.HasCheckConstraint("CK_OpeningBatchLines_CostClass", InventoryCostClasses.Check + " AND ([CostClass] = 0 OR [OwnerPartyId] IS NULL)");
        });
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").IsRequired();
        line.Property(x => x.SourceId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        line.Property(x => x.LabelCode).HasMaxLength(64).IsRequired();
        line.Property(x => x.HeatNumber).HasMaxLength(64);
        line.Property(x => x.CoilNumber).HasMaxLength(64);
        line.Property(x => x.ProductVersion).HasMaxLength(32).IsUnicode(false).IsRequired();
        line.Property(x => x.QuantityKg).HasPrecision(18, 3);
        line.Property(x => x.MikroStockCode).HasMaxLength(64);
        line.Property(x => x.Note).HasMaxLength(500);
        line.Property(x => x.CostClass).HasDefaultValue(InventoryCostClasses.NotChosen).ValueGeneratedNever();
        // DEC-MIG-001: a source record enters a company once, whichever waiting or approved batch carries it; a rejected
        // batch's lines are released so the corrected file can carry the same identities. A label code is held the same way.
        line.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_OpeningBatchLines_ActiveSource");
        line.HasIndex(x => new { x.CompanyId, x.LabelCode }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_OpeningBatchLines_ActiveLabelCode");
        line.HasIndex(x => new { x.CompanyId, x.LabelId }).IsUnique();
        line.HasOne<InventoryOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(line);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
