using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

public sealed partial class ProductDbContext
{
    public DbSet<ProductPurposeProfileRow> PurposeProfiles => Set<ProductPurposeProfileRow>();
    public DbSet<ProductPurposeWorkCenterRow> PurposeWorkCenters => Set<ProductPurposeWorkCenterRow>();
    public DbSet<ProductPurposeProposalRow> PurposeProposals => Set<ProductPurposeProposalRow>();
    public DbSet<ProductPurposeProposalWorkCenterRow> PurposeProposalWorkCenters => Set<ProductPurposeProposalWorkCenterRow>();

    private static void ConfigurePurposeProfiles(ModelBuilder model)
    {
        var row = model.Entity<ProductPurposeProfileRow>();
        row.ToTable("PurposeProfiles", "product", table =>
        {
            table.HasCheckConstraint("CK_PurposeProfiles_Identity", "[ProductId] <> '00000000-0000-0000-0000-000000000000' AND [OriginCompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ActorId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PurposeProfiles_Version", "[Version] >= 1 AND [RecordedProductVersion] >= 1");
            // The purpose-vs-roles rule reads the card's roles; the decision command enforces it at approval time.
            table.HasCheckConstraint("CK_PurposeProfiles_PurchasePurpose", "[DefaultPurchasePurpose] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_PurposeProfiles_Provenance", "LEN([AuthorityRevision]) > 0 AND LEN([Reason]) > 0 AND LEN([CorrelationId]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
        });
        row.HasKey(x => new { x.ProductId, x.Version });
        row.Property(x => x.ProductId).ValueGeneratedNever();
        row.Property(x => x.AuthorityRevision).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        row.Property(x => x.Reason).HasMaxLength(1000);
        row.Property(x => x.CorrelationId).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        row.HasOne<ProductRow>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        row.HasIndex(x => x.ProposalId).IsUnique();
        row.HasOne<ProductPurposeProposalRow>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);

        var center = model.Entity<ProductPurposeWorkCenterRow>();
        center.ToTable("PurposeWorkCenters", "product", table =>
            table.HasCheckConstraint("CK_PurposeWorkCenters_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'"));
        center.HasKey(x => new { x.ProductId, x.Version, x.CompanyId, x.WorkCenterId });
        center.HasOne<ProductPurposeProfileRow>().WithMany().HasForeignKey(x => new { x.ProductId, x.Version })
            .OnDelete(DeleteBehavior.Restrict);

        // ProductionInput → Production; the resale flag (with Purchasable ∧ Sellable) → Trade (ProductPurchaseClassesV1.Allowed).
        const string Purpose = "[DefaultPurchasePurpose] = 3 OR ([DefaultPurchasePurpose] = 1 AND [ProductionInput] = 1) OR ([DefaultPurchasePurpose] = 2 AND [BoughtForResale] = 1)";
        var proposal = model.Entity<ProductPurposeProposalRow>();
        proposal.ToTable("PurposeProposals", "product", table =>
        {
            table.HasCheckConstraint("CK_PurposeProposals_Identity", "[ProposalId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [ProposedInCompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposedBy] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_PurposeProposals_Version", "[ExpectedProfileVersion] >= 0 AND [RecordedProductVersion] >= 1");
            table.HasCheckConstraint("CK_PurposeProposals_Attributes", "[Purchasable] = 1 OR [Sellable] = 1 OR [ProductionInput] = 1 OR [ProductionOutput] = 1 OR [CustomerGoodsProcessing] = 1 OR [BoughtForResale] = 1");
            table.HasCheckConstraint("CK_PurposeProposals_Resale", "[BoughtForResale] = 0 OR ([Purchasable] = 1 AND [Sellable] = 1)");
            table.HasCheckConstraint("CK_PurposeProposals_PurchasePurpose", Purpose);
            table.HasCheckConstraint("CK_PurposeProposals_Provenance", "LEN([ProposalAuthorityRevision]) > 0 AND LEN([Reason]) > 0 AND LEN([ProposalCorrelationId]) > 0 AND DATEPART(TZOFFSET,[ProposedAtUtc]) = 0");
            // Preparer != approver is enforced by the database as well as by the command.
            table.HasCheckConstraint("CK_PurposeProposals_Decision", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedInCompanyId] IS NULL AND [DecisionAuthorityRevision] IS NULL AND [DecisionReason] IS NULL AND [DecisionCorrelationId] IS NULL AND [DecidedAtUtc] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedBy] <> [ProposedBy] AND [DecidedBy] <> '00000000-0000-0000-0000-000000000000' AND [DecidedInCompanyId] IS NOT NULL AND [DecidedInCompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([DecisionAuthorityRevision]) > 0 AND LEN([DecisionReason]) > 0 AND LEN([DecisionCorrelationId]) > 0 AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0)");
        });
        proposal.HasKey(x => x.ProposalId);
        proposal.Property(x => x.ProposalId).ValueGeneratedNever();
        proposal.Property(x => x.ProposalAuthorityRevision).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        proposal.Property(x => x.DecisionAuthorityRevision).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        proposal.Property(x => x.ProposalCorrelationId).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        proposal.Property(x => x.DecisionCorrelationId).HasMaxLength(128).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        proposal.Property(x => x.Reason).HasMaxLength(1000);
        proposal.Property(x => x.DecisionReason).HasMaxLength(1000);
        proposal.HasIndex(x => x.ProductId).IsUnique().HasFilter("[Status] = 1").HasDatabaseName("UX_PurposeProposals_OnePending");
        proposal.HasOne<ProductRow>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);

        var proposalCenter = model.Entity<ProductPurposeProposalWorkCenterRow>();
        proposalCenter.ToTable("PurposeProposalWorkCenters", "product", table =>
            table.HasCheckConstraint("CK_PurposeProposalWorkCenters_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'"));
        proposalCenter.HasKey(x => new { x.ProposalId, x.CompanyId, x.WorkCenterId });
        proposalCenter.HasOne<ProductPurposeProposalRow>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
    }

    internal Task<int> FlushPurposeEnlistedAsync(ProductPurposeProfileParticipant participant, CancellationToken token)
    {
        participant.ValidateFlush(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess: true, token);
    }
}
