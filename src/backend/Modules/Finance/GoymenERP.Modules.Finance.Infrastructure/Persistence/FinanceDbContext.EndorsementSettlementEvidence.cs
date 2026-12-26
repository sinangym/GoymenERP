using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FNS-D276: one Finance review opened by a revoked endorsement settlement (EndorsementSettled → Bounced / Protested), in
/// the revocation's own save. It records what of the verified right was already used (not reversed, not deleted) and what
/// disappeared, the reason, the actor and the time. Append-only in this slice (only Open; closing it is a later slice).
/// </summary>
internal sealed class CustomerInstrumentSettlementReviewRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InstrumentId { get; set; }

    /// <summary>The revocation step's instrument version (its movement).</summary>
    public long InstrumentVersion { get; set; }

    public Guid CurrencyId { get; set; }
    public string UsedAmountText { get; set; } = string.Empty;
    public string UnusedAmountText { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateOnly RevokedOn { get; set; }
    public int Status { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class FinanceDbContext
{
    internal DbSet<CustomerInstrumentSettlementReviewRow> CustomerInstrumentSettlementReviews =>
        Set<CustomerInstrumentSettlementReviewRow>();

    /// <summary>
    /// FNS-D276 (AddEndorsementSettlementEvidence): the evidence of an endorsee's collection is carried only by the
    /// settlement step (Endorsed 7 → EndorsementSettled 8), complete (closed kind 1-3, reference, its reuse key, document
    /// date on or before the step's date; a description for kind 3) or not at all. An earlier settlement has none (not
    /// verified); every other step has none.
    /// </summary>
    internal const string CustomerInstrumentMovementEvidenceCheck =
        "([EvidenceKind] IS NULL AND [EvidenceReference] IS NULL AND [EvidenceReferenceKey] IS NULL "
        + "AND [EvidenceDocumentOn] IS NULL AND [EvidenceDescription] IS NULL) OR "
        + "(ISNULL([FromStatus], 0) = 7 AND [ToStatus] = 8 AND [EvidenceKind] IN (1, 2, 3) "
        + "AND [EvidenceReference] IS NOT NULL AND LEN([EvidenceReference]) > 0 "
        + "AND [EvidenceReferenceKey] IS NOT NULL AND LEN([EvidenceReferenceKey]) > 2 "
        + "AND [EvidenceDocumentOn] IS NOT NULL AND [EvidenceDocumentOn] <= [OccurredOn] "
        + "AND ([EvidenceKind] <> 3 OR ([EvidenceDescription] IS NOT NULL AND LEN([EvidenceDescription]) > 0)))";

    /// <summary>FNS-D276: one document verifies at most one settlement in a company (the reuse index's filter).</summary>
    internal const string CustomerInstrumentMovementEvidenceFilter = "[EvidenceReferenceKey] IS NOT NULL";

    /// <summary>
    /// FNS-D276: exactly the PARTY steps name the endorsee — the endorsement (1 → 7), the dishonour of an endorsed
    /// instrument (7 → 4 / 5) and the revoked settlement (8 → 4 / 5) — and every other step names none.
    /// </summary>
    internal const string CustomerInstrumentMovementRevocationEndorseeCheck =
        "(((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) IN (7, 8) AND [ToStatus] IN (4, 5))) "
        + "AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL "
        + "AND [EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "(NOT ((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) IN (7, 8) AND [ToStatus] IN (4, 5))) "
        + "AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL)";

    /// <summary>FNS-D276: a non-negative exact decimal text (the used and the unused part may be zero).</summary>
    internal const string CustomerInstrumentSettlementReviewAmountCheck =
        "LEN([UsedAmountText]) > 0 AND [UsedAmountText] NOT LIKE '%[^0-9.]%' AND [UsedAmountText] NOT LIKE '%.%.%' "
        + "AND [UsedAmountText] NOT LIKE '.%' AND [UsedAmountText] NOT LIKE '%.' "
        + "AND LEN([UnusedAmountText]) > 0 AND [UnusedAmountText] NOT LIKE '%[^0-9.]%' AND [UnusedAmountText] NOT LIKE '%.%.%' "
        + "AND [UnusedAmountText] NOT LIKE '.%' AND [UnusedAmountText] NOT LIKE '%.'";

    /// <summary>FNS-D276: the review statuses of this slice (1 Open).</summary>
    internal const string CustomerInstrumentSettlementReviewStatusCheck = "[Status] IN (1)";

    private static void ConfigureCustomerInstrumentMovementEvidence(
        Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<CustomerInstrumentMovementRow> entity)
    {
        entity.Property(x => x.EvidenceReference).HasMaxLength(128);
        entity.Property(x => x.EvidenceReferenceKey).HasMaxLength(140).UseCollation(IdentityCollation);
        entity.Property(x => x.EvidenceDocumentOn).HasColumnType("date");
        entity.Property(x => x.EvidenceDescription).HasMaxLength(500);
        // FNS-D276: the same document (company, kind and normalized reference) verifies one settlement only.
        entity.HasIndex(x => new { x.CompanyId, x.EvidenceReferenceKey }, "UX_CustomerInstrumentMovements_Evidence")
            .IsUnique().HasFilter(CustomerInstrumentMovementEvidenceFilter);
        // FNS-D276: one revoked settlement per instrument.
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId }, "UX_CustomerInstrumentMovements_SettlementRevocation")
            .IsUnique().HasFilter("[FromStatus] = 8 AND [ToStatus] IN (4, 5)");
    }

    private void ConfigureCustomerInstrumentSettlementReviews(ModelBuilder model)
    {
        var entity = model.Entity<CustomerInstrumentSettlementReviewRow>();
        entity.ToTable("CustomerInstrumentSettlementReviews", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstrumentSettlementReviews_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentVersion] >= 2");
            table.HasCheckConstraint("CK_CustomerInstrumentSettlementReviews_Text",
                "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [RevokedOn] > '0001-01-01'");
            table.HasCheckConstraint("CK_CustomerInstrumentSettlementReviews_Amount",
                CustomerInstrumentSettlementReviewAmountCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentSettlementReviews_Status",
                CustomerInstrumentSettlementReviewStatusCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.UsedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.UnusedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        entity.Property(x => x.RevokedOn).HasColumnType("date");
        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        // One review per revoked instrument (an instrument is revoked at most once).
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId }, "UX_CustomerInstrumentSettlementReviews_Instrument")
            .IsUnique();
        // The list's order: newest first.
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.RecordedAtUtc });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<CustomerInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
