using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Idempotency.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

public sealed partial class CounterpartyDbContext(
    DbContextOptions<CounterpartyDbContext> options,
    ICompanyContext companyContext)
    : DbContext(options)
{
    /// <summary>KIM-D114: an account's roles combine Customer (1), Supplier (2) and Tolling (4) only.</summary>
    internal const string CompanyPartyAccountRolesCheck = "[Roles] BETWEEN 0 AND 7";

    /// <summary>The account roles check as it stood before KIM-D114 (the Service flag 8 allowed).</summary>
    internal const string CompanyPartyAccountRolesWithServiceCheck = "[Roles] BETWEEN 0 AND 15";

    /// <summary>EK-18 #76: a merged party points at another party and is passive for good.</summary>
    internal const string PartyMergedIntoCheck =
        "[MergedIntoPartyId] IS NULL OR ([MergedIntoPartyId] <> [Id] AND [IsActive] = 0)";

    /// <summary>KIM-D62 (P2-c): a stored tax office is not blank.</summary>
    internal const string PartyTaxOfficeCheck = "[TaxOffice] IS NULL OR LEN(LTRIM(RTRIM([TaxOffice]))) > 0";

    /// <summary>
    /// KIM-D65 (P2-c) with KIM-D77: no foreign number without a country; the country is two upper-case letters, never TR;
    /// a stored number is not blank. The country alone (number unknown) is allowed.
    /// </summary>
    internal const string PartyForeignTaxIdentityCheck =
        "([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL "
        + "AND ([ForeignTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([ForeignTaxNumber]))) > 0) "
        + "AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' "
        + "AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')";

    /// <summary>KIM-D79: one kind of tax identity per Cari, a VKN/TCKN or a foreign identity, never both.</summary>
    internal const string PartySingleTaxIdentityCheck = "[TaxIdentityNumber] IS NULL OR [ForeignTaxCountryCode] IS NULL";

    /// <summary>KIM-D65 (P2-c), as it stood before KIM-D77: both foreign identity columns or neither.</summary>
    internal const string PartyForeignTaxIdentityPairCheck =
        "([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL "
        + "AND [ForeignTaxNumber] IS NOT NULL AND LEN(LTRIM(RTRIM([ForeignTaxNumber]))) > 0 "
        + "AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' "
        + "AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')";

    /// <summary>EK-18 #76: a merge names two different parties and the approving company.</summary>
    internal const string PartyMergeIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovalCompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [SurvivorPartyId] <> [MergedPartyId]";

    internal const string PartyMergeVersionCheck = "[SurvivorPartyVersion] >= 1 AND [MergedPartyVersion] >= 1";

    internal const string PartyMergeTextCheck =
        "LEN([Reason]) > 0 AND LEN([ApprovedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>ALS-D111/D113: a legal-name change request names one status of three.</summary>
    internal const string PartyLegalNameChangeStatusCheck = "[Status] IN (N'Pending', N'Approved', N'Rejected')";

    /// <summary>ALS-D111/D113: both names are non-blank and a proposal never repeats the current legal name.</summary>
    internal const string PartyLegalNameChangeNamesCheck =
        "LEN([CurrentLegalName]) > 0 AND LEN([ProposedLegalName]) > 0"
        + " AND [ProposedLegalName] COLLATE Latin1_General_100_BIN2 <> [CurrentLegalName] COLLATE Latin1_General_100_BIN2";

    /// <summary>
    /// ALS-D111/D113 maker-checker in the database too: a decision names its decider, who is never the proposer (actor
    /// ids compared byte-wise, so a case or accent variant of the proposer is not a second person).
    /// </summary>
    internal const string PartyLegalNameChangeDecisionCheck =
        "([Status] = N'Pending' AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL)"
        + " OR ([Status] <> N'Pending' AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL"
        + " AND LEN([DecidedBy]) > 0"
        + " AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2)";

    internal const string PartyLegalNameChangeTextCheck =
        "LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND [Version] >= 1 AND [PartyVersionAtRequest] >= 1";

    /// <summary>KIM-D80: a foreign tax identity change request names one status of three.</summary>
    internal const string PartyForeignTaxIdentityChangeStatusCheck = "[Status] IN (N'Pending', N'Approved', N'Rejected')";

    /// <summary>
    /// KIM-D80 with KIM-D77: the identity the request was made against is a stored foreign identity: a two-letter
    /// upper-case country other than TR, and a non-blank number when there is one.
    /// </summary>
    internal const string PartyForeignTaxIdentityChangeCurrentCheck =
        "[CurrentCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' "
        + "AND [CurrentCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR' "
        + "AND ([CurrentTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([CurrentTaxNumber]))) > 0)";

    /// <summary>
    /// KIM-D80 with KIM-D77: a change proposes a country (two upper-case letters, never TR) with an optional non-blank
    /// number; a removal proposes neither. A number never comes without a country.
    /// </summary>
    internal const string PartyForeignTaxIdentityChangeProposedCheck =
        "([ProposedCountryCode] IS NULL AND [ProposedTaxNumber] IS NULL) OR ([ProposedCountryCode] IS NOT NULL "
        + "AND ([ProposedTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([ProposedTaxNumber]))) > 0) "
        + "AND [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' "
        + "AND [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')";

    /// <summary>
    /// KIM-D80: a proposal never repeats the stored identity (values compared byte-wise). Every term is TRUE or FALSE
    /// for every row (no NULL comparison), because a CHECK passes on UNKNOWN: a lone country proposed again with no
    /// number is refused too.
    /// </summary>
    internal const string PartyForeignTaxIdentityChangeDiffersCheck =
        "[ProposedCountryCode] IS NULL"
        + " OR [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 <> [CurrentCountryCode] COLLATE Latin1_General_100_BIN2"
        + " OR ([ProposedTaxNumber] IS NULL AND [CurrentTaxNumber] IS NOT NULL)"
        + " OR ([ProposedTaxNumber] IS NOT NULL AND [CurrentTaxNumber] IS NULL)"
        + " OR ([ProposedTaxNumber] IS NOT NULL AND [CurrentTaxNumber] IS NOT NULL"
        + " AND [ProposedTaxNumber] COLLATE Latin1_General_100_BIN2 <> [CurrentTaxNumber] COLLATE Latin1_General_100_BIN2)";

    /// <summary>
    /// KIM-D80 maker-checker in the database too: a decision names its decider, who is never the requester (actor ids
    /// compared byte-wise, so a case or accent variant of the requester is not a second person).
    /// </summary>
    internal const string PartyForeignTaxIdentityChangeDecisionCheck =
        "([Status] = N'Pending' AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL)"
        + " OR ([Status] <> N'Pending' AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL"
        + " AND LEN([DecidedBy]) > 0"
        + " AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2)";

    /// <summary>KIM-D80: the reason is required for a change and for a removal.</summary>
    internal const string PartyForeignTaxIdentityChangeTextCheck =
        "LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND [Version] >= 1 AND [PartyVersionAtRequest] >= 1";

    public DbSet<Party> Parties => Set<Party>();

    public DbSet<CompanyPartyAccount> CompanyPartyAccounts => Set<CompanyPartyAccount>();

    public DbSet<PartyTaxIdentityChangeRequest> PartyTaxIdentityChangeRequests =>
        Set<PartyTaxIdentityChangeRequest>();

    /// <summary>ALS-D111/D113: proposed legal-name changes awaiting (or carrying) a second person's decision.</summary>
    public DbSet<PartyLegalNameChangeRequest> PartyLegalNameChangeRequests => Set<PartyLegalNameChangeRequest>();

    /// <summary>KIM-D80: proposed foreign tax identity changes and removals awaiting (or carrying) a second person's decision.</summary>
    public DbSet<PartyForeignTaxIdentityChangeRequest> PartyForeignTaxIdentityChangeRequests =>
        Set<PartyForeignTaxIdentityChangeRequest>();

    /// <summary>SAT-D57: each company's customer (price) group list.</summary>
    public DbSet<CustomerGroup> CustomerGroups => Set<CustomerGroup>();

    /// <summary>SAT-D119: the group-level, VKN-keyed customer e-belge profiles (shared across all companies).</summary>
    public DbSet<CustomerEDocumentProfile> CustomerEDocumentProfiles => Set<CustomerEDocumentProfile>();

    /// <summary>KLN-D38: the group-level, append-only dated history of a party's VKN/TCKN and legal name.</summary>
    public DbSet<PartyIdentityRevision> PartyIdentityRevisions => Set<PartyIdentityRevision>();

    /// <summary>KLN-D38: the group-level, append-only dated history of a VKN's e-belge status.</summary>
    public DbSet<CustomerEDocumentStatusRevision> CustomerEDocumentStatusRevisions =>
        Set<CustomerEDocumentStatusRevision>();

    /// <summary>KLN-D38 (2): each company's predecessor → successor links between cari accounts (append-only).</summary>
    public DbSet<PartySuccession> PartySuccessions => Set<PartySuccession>();

    public DbSet<CommandExecution> CommandExecutions => Set<CommandExecution>();

    /// <summary>EK-18 #76-#77: the group-level, append-only record of each approved party merge (no unmerge).</summary>
    public DbSet<PartyMerge> PartyMerges => Set<PartyMerge>();

    /// <summary>F-027: Counterparty-owned events stored in the producer transaction (append-only, unpublished).</summary>
    internal DbSet<CounterpartyOutboxRow> OutboxMessages => Set<CounterpartyOutboxRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasSequence<long>("PartyCodeSequence", "counterparty")
            .StartsAt(1L)
            .IncrementsBy(1);
        ConfigureParty(modelBuilder);
        ConfigureCompanyPartyAccount(modelBuilder);
        ConfigurePartyTaxIdentityChangeRequest(modelBuilder);
        ConfigurePartyLegalNameChangeRequest(modelBuilder);
        ConfigurePartyForeignTaxIdentityChangeRequest(modelBuilder);
        ConfigureCustomerGroup(modelBuilder);
        ConfigureCustomerEDocumentProfile(modelBuilder);
        ConfigurePartyMerge(modelBuilder);
        ConfigurePartyIdentityRevision(modelBuilder);
        ConfigureCustomerEDocumentStatusRevision(modelBuilder);
        ConfigurePartySuccession(modelBuilder);
        ConfigureOutboxMessages(modelBuilder);
        ConfigureOrganizationCompanyReference(modelBuilder);
        ConfigurePartyIbans(modelBuilder);
        ConfigureOpeningBatches(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        modelBuilder.ConfigureCommandExecution(excludeFromMigrations: true);
        modelBuilder.Entity<CommandExecution>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges()
    {
        return SaveChanges(acceptAllChangesOnSuccess: true);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static void ConfigureParty(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Party>();
        entity.ToTable("Parties", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_Parties_Code_Format",
                "LEFT([Code], 4) COLLATE Latin1_General_100_BIN2 = N'CAR-' AND SUBSTRING([Code], 5, 28) COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9]%' AND TRY_CONVERT(bigint, SUBSTRING([Code], 5, 28)) IS NOT NULL AND ((LEN([Code]) = 10 AND TRY_CONVERT(bigint, SUBSTRING([Code], 5, 28)) BETWEEN 1 AND 999999) OR (LEN([Code]) > 10 AND SUBSTRING([Code], 5, 1) <> N'0' AND TRY_CONVERT(bigint, SUBSTRING([Code], 5, 28)) >= 1000000))");
            table.HasCheckConstraint(
                "CK_Parties_Kind",
                "[Kind] IN (N'LegalEntity', N'NaturalPerson')");
            table.HasCheckConstraint(
                "CK_Parties_Version",
                "[Version] >= 1");
            table.HasCheckConstraint(
                "CK_Parties_TaxIdentityNumber",
                TaxIdentityNumberFormatSql("TaxIdentityNumber", nullable: true));
            // EK-18 #76: a merged party points at another party and is passive for good.
            table.HasCheckConstraint("CK_Parties_MergedInto", PartyMergedIntoCheck);
            // KIM-D62 / KIM-D65 (P2-c): a stored tax office is never blank; a foreign identity is a country other than TR
            // with its number, or nothing.
            table.HasCheckConstraint("CK_Parties_TaxOffice", PartyTaxOfficeCheck);
            table.HasCheckConstraint("CK_Parties_ForeignTaxIdentity", PartyForeignTaxIdentityCheck);
            // KIM-D79: a Cari carries a VKN/TCKN or a foreign identity, never both.
            table.HasCheckConstraint("CK_Parties_SingleTaxIdentity", PartySingleTaxIdentityCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Code)
            .HasConversion(
                value => value.Value,
                value => PartyCode.Parse(value))
            .HasMaxLength(32)
            .IsRequired();
        entity.Property(x => x.Kind)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();
        entity.Property(x => x.LegalName).HasMaxLength(250).IsRequired();
        entity.Property(x => x.TradeName).HasMaxLength(200);
        // YOL-D31: the group company a party IS (WP14 intercompany report); restrict, never cascade.
        entity.HasIndex(x => x.GroupCompanyId)
            .HasFilter("[GroupCompanyId] IS NOT NULL")
            .HasDatabaseName("IX_Parties_GroupCompanyId");
        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.GroupCompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.TaxIdentityNumber).HasMaxLength(11).IsUnicode(false);
        entity.Property(x => x.TaxOffice).HasMaxLength(Party.TaxOfficeMaximumLength);
        entity.Property(x => x.ForeignTaxCountryCode).HasMaxLength(2).IsUnicode(false).IsFixedLength();
        entity.Property(x => x.ForeignTaxNumber).HasMaxLength(Party.ForeignTaxNumberMaximumLength);
        // KIM-D65: the duplicate warning's lookup for foreign Caris (same country + number). NOT unique, like the VKN.
        entity.HasIndex(x => new { x.ForeignTaxCountryCode, x.ForeignTaxNumber })
            .HasFilter("[ForeignTaxCountryCode] IS NOT NULL")
            .HasDatabaseName("IX_Parties_ForeignTaxIdentity");
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => x.Code).IsUnique();
        entity.HasIndex(x => x.IsActive);
        // AT-009: the duplicate warning's lookup. NOT unique: the same number on two cards is a warning (branch, same
        // firm), never a refusal (user decision 2026-09-30).
        entity.HasIndex(x => x.TaxIdentityNumber)
            .HasFilter("[TaxIdentityNumber] IS NOT NULL");
        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.MergedIntoPartyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => x.MergedIntoPartyId)
            .HasFilter("[MergedIntoPartyId] IS NOT NULL");
    }

    /// <summary>
    /// EK-18 #76-#77: one row per approved merge, group level (no company query filter: Party is global), naming the
    /// company the approval was given in. A duplicate is merged at most once (unique), and the row is never updated or
    /// deleted here (the write guard).
    /// </summary>
    private static void ConfigurePartyMerge(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyMerge>();
        entity.ToTable("PartyMerges", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartyMerges_Identity", PartyMergeIdentityCheck);
            table.HasCheckConstraint("CK_PartyMerges_Version", PartyMergeVersionCheck);
            table.HasCheckConstraint("CK_PartyMerges_Text", PartyMergeTextCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Reason).HasMaxLength(PartyMerge.ReasonMaximumLength).IsRequired();
        entity.Property(x => x.ApprovedBy).HasMaxLength(PartyMerge.ActorMaximumLength).IsRequired();
        entity.Property(x => x.CorrelationId)
            .HasMaxLength(PartyMerge.CorrelationIdMaximumLength)
            .UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        entity.HasIndex(x => x.MergedPartyId)
            .IsUnique()
            .HasDatabaseName("UX_PartyMerges_MergedParty");
        entity.HasIndex(x => x.SurvivorPartyId);
        entity.HasIndex(x => x.ApprovalCompanyId);
        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.SurvivorPartyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.MergedPartyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.ApprovalCompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigurePartyTaxIdentityChangeRequest(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyTaxIdentityChangeRequest>();
        entity.ToTable("PartyTaxIdentityChangeRequests", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_PartyTaxIdentityChangeRequests_Status",
                "[Status] IN (N'Pending', N'Approved', N'Rejected')");
            table.HasCheckConstraint(
                "CK_PartyTaxIdentityChangeRequests_Current",
                TaxIdentityNumberFormatSql("CurrentTaxIdentityNumber", nullable: false));
            table.HasCheckConstraint(
                "CK_PartyTaxIdentityChangeRequests_Proposed",
                TaxIdentityNumberFormatSql("ProposedTaxIdentityNumber", nullable: false)
                + " AND [ProposedTaxIdentityNumber] <> [CurrentTaxIdentityNumber]");
            // Maker-checker in the database too: a decision names its decider, who is never the requester.
            table.HasCheckConstraint(
                "CK_PartyTaxIdentityChangeRequests_Decision",
                "([Status] = N'Pending' AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL)"
                + " OR ([Status] <> N'Pending' AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL"
                + " AND [DecidedBy] <> [RequestedBy])");
            table.HasCheckConstraint(
                "CK_PartyTaxIdentityChangeRequests_Version",
                "[Version] >= 1 AND [PartyVersionAtRequest] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.CurrentTaxIdentityNumber).HasMaxLength(11).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProposedTaxIdentityNumber).HasMaxLength(11).IsUnicode(false).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(PartyTaxIdentityChangeRequest.ReasonMaximumLength).IsRequired();
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        entity.Property(x => x.RequestedBy)
            .HasMaxLength(PartyTaxIdentityChangeRequest.ActorMaximumLength).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(PartyTaxIdentityChangeRequest.ActorMaximumLength);
        entity.Property(x => x.DecisionNote).HasMaxLength(PartyTaxIdentityChangeRequest.NoteMaximumLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One pending change per party per company; a concurrent second request loses on this index.
        entity.HasIndex(x => new { x.CompanyId, x.PartyId })
            .IsUnique()
            .HasFilter("[Status] = N'Pending'")
            .HasDatabaseName("UX_PartyTaxIdentityChangeRequests_Pending");
        entity.HasIndex(x => new { x.CompanyId, x.PartyId, x.RequestedAtUtc });

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePartyLegalNameChangeRequest(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyLegalNameChangeRequest>();
        entity.ToTable("PartyLegalNameChangeRequests", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartyLegalNameChangeRequests_Status", PartyLegalNameChangeStatusCheck);
            table.HasCheckConstraint("CK_PartyLegalNameChangeRequests_Names", PartyLegalNameChangeNamesCheck);
            table.HasCheckConstraint("CK_PartyLegalNameChangeRequests_Decision", PartyLegalNameChangeDecisionCheck);
            table.HasCheckConstraint("CK_PartyLegalNameChangeRequests_Text", PartyLegalNameChangeTextCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.CurrentLegalName).HasMaxLength(Party.LegalNameMaximumLength).IsRequired();
        entity.Property(x => x.ProposedLegalName).HasMaxLength(Party.LegalNameMaximumLength).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(PartyLegalNameChangeRequest.ReasonMaximumLength).IsRequired();
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        entity.Property(x => x.RequestedBy)
            .HasMaxLength(PartyLegalNameChangeRequest.ActorMaximumLength).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(PartyLegalNameChangeRequest.ActorMaximumLength);
        entity.Property(x => x.DecisionNote).HasMaxLength(PartyLegalNameChangeRequest.NoteMaximumLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One pending legal-name change per party per company; a concurrent second proposal loses on this index.
        entity.HasIndex(x => new { x.CompanyId, x.PartyId })
            .IsUnique()
            .HasFilter("[Status] = N'Pending'")
            .HasDatabaseName("UX_PartyLegalNameChangeRequests_Pending");
        entity.HasIndex(x => new { x.CompanyId, x.PartyId, x.RequestedAtUtc });

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigurePartyForeignTaxIdentityChangeRequest(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyForeignTaxIdentityChangeRequest>();
        entity.ToTable("PartyForeignTaxIdentityChangeRequests", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Status", PartyForeignTaxIdentityChangeStatusCheck);
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Current", PartyForeignTaxIdentityChangeCurrentCheck);
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Proposed", PartyForeignTaxIdentityChangeProposedCheck);
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Differs", PartyForeignTaxIdentityChangeDiffersCheck);
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Decision", PartyForeignTaxIdentityChangeDecisionCheck);
            table.HasCheckConstraint(
                "CK_PartyForeignTaxIdentityChangeRequests_Text", PartyForeignTaxIdentityChangeTextCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.CurrentCountryCode).HasMaxLength(2).IsUnicode(false).IsFixedLength().IsRequired();
        entity.Property(x => x.CurrentTaxNumber).HasMaxLength(Party.ForeignTaxNumberMaximumLength);
        entity.Property(x => x.ProposedCountryCode).HasMaxLength(2).IsUnicode(false).IsFixedLength();
        entity.Property(x => x.ProposedTaxNumber).HasMaxLength(Party.ForeignTaxNumberMaximumLength);
        entity.Property(x => x.Reason)
            .HasMaxLength(PartyForeignTaxIdentityChangeRequest.ReasonMaximumLength).IsRequired();
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        entity.Property(x => x.RequestedBy)
            .HasMaxLength(PartyForeignTaxIdentityChangeRequest.ActorMaximumLength).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(PartyForeignTaxIdentityChangeRequest.ActorMaximumLength);
        entity.Property(x => x.DecisionNote).HasMaxLength(PartyForeignTaxIdentityChangeRequest.NoteMaximumLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Ignore(x => x.IsRemoval);
        // One pending foreign identity change per party per company; a concurrent second request loses on this index.
        entity.HasIndex(x => new { x.CompanyId, x.PartyId })
            .IsUnique()
            .HasFilter("[Status] = N'Pending'")
            .HasDatabaseName("UX_PartyForeignTaxIdentityChangeRequests_Pending");
        entity.HasIndex(x => new { x.CompanyId, x.PartyId, x.RequestedAtUtc });

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>10 (VKN) or 11 (TCKN) ASCII digits; the check digits are the domain's (TaxIdentityNumber).</summary>
    private static string TaxIdentityNumberFormatSql(string column, bool nullable)
    {
        var format = $"LEN([{column}]) IN (10, 11) AND DATALENGTH([{column}]) = LEN([{column}])"
            + $" AND [{column}] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'";
        return nullable ? $"[{column}] IS NULL OR ({format})" : format;
    }

    private static void ConfigureCompanyPartyAccount(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CompanyPartyAccount>();
        entity.ToTable("CompanyPartyAccounts", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_CompanyPartyAccounts_ContactInformationJson",
                "[ContactInformationJson] IS NULL OR ISJSON([ContactInformationJson]) = 1");
            table.HasCheckConstraint(
                "CK_CompanyPartyAccounts_Roles",
                CompanyPartyAccountRolesCheck);
            table.HasCheckConstraint(
                "CK_CompanyPartyAccounts_Version",
                "[Version] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Roles)
            .HasConversion<int>()
            .IsRequired();
        entity.Property(x => x.ContactInformationJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.ExternalIntegrationCode).HasMaxLength(128);
        entity.Property(x => x.ExternalPurchaseIntegrationCode).HasMaxLength(128);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.PartyId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.IsActive });
        entity.HasIndex(x => x.PartyId);
        // AG-046: the "my accounts" list filter; no foreign key, because users belong to the Identity module.
        entity.HasIndex(x => new { x.CompanyId, x.ResponsibleUserId })
            .HasFilter("[ResponsibleUserId] IS NOT NULL")
            .HasDatabaseName("IX_CompanyPartyAccounts_ResponsibleUserId");
        // KIM-D60 (P2-c): the integration program's Cari code is unique within the company.
        entity.HasIndex(x => new { x.CompanyId, x.ExternalIntegrationCode })
            .IsUnique()
            .HasFilter("[ExternalIntegrationCode] IS NOT NULL")
            .HasDatabaseName("UX_CompanyPartyAccounts_ExternalIntegrationCode");
        // KIM-D92: the purchase (supplier) Mikro code is unique within the company as well.
        entity.HasIndex(x => new { x.CompanyId, x.ExternalPurchaseIntegrationCode })
            .IsUnique()
            .HasFilter("[ExternalPurchaseIntegrationCode] IS NOT NULL")
            .HasDatabaseName("UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode");

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        // SAT-D57: the account's customer group is one of THIS company's groups. The composite key makes a group of
        // another company unassignable in the database too; a null group is not checked (no group = tier skipped).
        entity.HasOne<CustomerGroup>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerGroupId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_CompanyPartyAccounts_CustomerGroups_CompanyId_CustomerGroupId");
    }

    private void ConfigureCustomerGroup(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CustomerGroup>();
        entity.ToTable("CustomerGroups", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_CustomerGroups_Name",
                "LEN([Name]) > 0 AND [Name] = LTRIM(RTRIM([Name]))");
            table.HasCheckConstraint(
                "CK_CustomerGroups_Version",
                "[Version] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Name).HasMaxLength(CustomerGroup.NameMaximumLength).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One name per company, active or passive: a passive group keeps its name, so reactivating it never collides.
        entity.HasIndex(x => new { x.CompanyId, x.Name })
            .IsUnique()
            .HasDatabaseName("UX_CustomerGroups_CompanyId_Name");

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void ConfigureCustomerEDocumentProfile(ModelBuilder modelBuilder)
    {
        // SAT-D119: a GROUP-LEVEL record keyed by the taxpayer's VKN/TCKN, with NO CompanyId and NO query filter (the
        // same group-wide shape as Party, DEC-CAR-001). One profile per tax identity number, shared across companies;
        // each company reaches it through its own account that resolves to this VKN. Never deleted.
        var entity = modelBuilder.Entity<CustomerEDocumentProfile>();
        entity.ToTable("CustomerEDocumentProfiles", "counterparty", table =>
        {
            table.HasCheckConstraint(
                "CK_CustomerEDocumentProfiles_TaxIdentityNumber",
                "LEN([TaxIdentityNumber]) IN (10, 11) AND DATALENGTH([TaxIdentityNumber]) = LEN([TaxIdentityNumber])"
                + " AND [TaxIdentityNumber] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'");
            table.HasCheckConstraint(
                "CK_CustomerEDocumentProfiles_Version",
                "[Version] >= 1");
            // An explicit status: Unknown (0) carries no check; a known status (1, 2) carries the time, the checker and
            // the company the check was recorded in (which alone decides who sees the checker, P3-1).
            table.HasCheckConstraint(
                "CK_CustomerEDocumentProfiles_Status",
                "([EDocumentStatus] = 0 AND [EDocumentStatusCheckedAtUtc] IS NULL AND [EDocumentStatusCheckedByUserId] IS NULL"
                + " AND [EDocumentStatusCheckedInCompanyId] IS NULL)"
                + " OR ([EDocumentStatus] IN (1, 2) AND [EDocumentStatusCheckedAtUtc] IS NOT NULL"
                + " AND [EDocumentStatusCheckedByUserId] IS NOT NULL AND LEN([EDocumentStatusCheckedByUserId]) > 0"
                + " AND [EDocumentStatusCheckedInCompanyId] IS NOT NULL)");
            // The override's lexical shape only; WHICH codes exist is the Settings code list's business.
            table.HasCheckConstraint(
                "CK_CustomerEDocumentProfiles_ScenarioOverrideCode",
                "[EInvoiceScenarioOverrideCode] IS NULL OR (LEN([EInvoiceScenarioOverrideCode]) > 0"
                + " AND DATALENGTH([EInvoiceScenarioOverrideCode]) = 2 * LEN([EInvoiceScenarioOverrideCode])"
                + " AND [EInvoiceScenarioOverrideCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z]%'"
                + " AND [EInvoiceScenarioOverrideCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%')");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.TaxIdentityNumber).HasMaxLength(11).IsUnicode(false).IsRequired();
        entity.Property(x => x.EDocumentStatus).HasConversion<int>().IsRequired();
        entity.Property(x => x.EDocumentStatusCheckedByUserId)
            .HasMaxLength(CustomerEDocumentProfile.CheckerMaximumLength);
        entity.Property(x => x.EInvoiceScenarioOverrideCode)
            .HasMaxLength(CustomerEDocumentProfile.ScenarioCodeMaximumLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One profile per taxpayer across the whole group (shared by VKN).
        entity.HasIndex(x => x.TaxIdentityNumber)
            .IsUnique()
            .HasDatabaseName("UX_CustomerEDocumentProfiles_TaxIdentityNumber");

        // The checking company is a real company (not a tenant key of this group-wide row).
        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.EDocumentStatusCheckedInCompanyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_CustomerEDocumentProfiles_Companies_CheckedInCompanyId");
    }

    private static void ConfigurePartyIdentityRevision(ModelBuilder modelBuilder)
    {
        // KLN-D38: GROUP-LEVEL like Party (DEC-CAR-001) — no CompanyId, no query filter; the recording company is
        // provenance only. Append-only: the write guard refuses every update and delete.
        var entity = modelBuilder.Entity<PartyIdentityRevision>();
        entity.ToTable("PartyIdentityRevisions", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartyIdentityRevisions_Attribute", "[Attribute] IN (1, 2)");
            table.HasCheckConstraint("CK_PartyIdentityRevisions_Kind", "[Kind] IN (1, 2, 3, 4)");
            table.HasCheckConstraint("CK_PartyIdentityRevisions_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint(
                "CK_PartyIdentityRevisions_Value",
                // Value also holds Turkish legal names, so it stays nvarchar. ASCII digits
                // occupy two bytes here; the ordinary party number columns remain varchar.
                "LEN([Value]) > 0 AND ([Attribute] <> 1 OR (LEN([Value]) IN (10, 11)"
                + " AND DATALENGTH([Value]) = 2 * LEN([Value])"
                + " AND [Value] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))");
            // A baseline or a first entry stands for "since always"; a correction or a dated change carries its date.
            table.HasCheckConstraint(
                "CK_PartyIdentityRevisions_EffectiveFrom",
                "([Kind] IN (1, 2) AND [EffectiveFrom] IS NULL) OR ([Kind] IN (3, 4) AND [EffectiveFrom] IS NOT NULL)");
            // KLN-D38 (1): a correction is a reasoned, approved VKN/TCKN change request; nothing else names a request.
            table.HasCheckConstraint(
                "CK_PartyIdentityRevisions_Correction",
                "([Kind] = 3 AND [Attribute] = 1 AND [SourceChangeRequestId] IS NOT NULL AND [Reason] IS NOT NULL"
                + " AND LEN([Reason]) > 0) OR ([Kind] <> 3 AND [SourceChangeRequestId] IS NULL)");
            table.HasCheckConstraint(
                "CK_PartyIdentityRevisions_Recorded",
                "[Kind] = 1 OR ([RecordedByUserId] IS NOT NULL AND LEN([RecordedByUserId]) > 0"
                + " AND [RecordedInCompanyId] IS NOT NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Attribute).HasConversion<int>().IsRequired();
        entity.Property(x => x.Kind).HasConversion<int>().IsRequired();
        entity.Property(x => x.Value).HasMaxLength(PartyIdentityRevision.ValueMaximumLength).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(PartyIdentityRevision.ReasonMaximumLength);
        entity.Property(x => x.RecordedByUserId).HasMaxLength(PartyIdentityRevision.ActorMaximumLength);
        // One revision per party version and attribute; a concurrent second writer of the same version loses here.
        entity.HasIndex(x => new { x.PartyId, x.Attribute, x.Sequence })
            .IsUnique()
            .HasDatabaseName("UX_PartyIdentityRevisions_PartySequence");

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<PartyTaxIdentityChangeRequest>()
            .WithMany()
            .HasForeignKey(x => x.SourceChangeRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.RecordedInCompanyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_PartyIdentityRevisions_Companies_RecordedInCompanyId");
    }

    private static void ConfigureCustomerEDocumentStatusRevision(ModelBuilder modelBuilder)
    {
        // KLN-D38: GROUP-LEVEL like its profile (SAT-D119) — no CompanyId, no query filter. Append-only.
        var entity = modelBuilder.Entity<CustomerEDocumentStatusRevision>();
        entity.ToTable("CustomerEDocumentStatusRevisions", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_CustomerEDocumentStatusRevisions_Status", "[Status] IN (0, 1, 2)");
            table.HasCheckConstraint("CK_CustomerEDocumentStatusRevisions_Kind", "[Kind] IN (1, 2)");
            table.HasCheckConstraint("CK_CustomerEDocumentStatusRevisions_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint(
                "CK_CustomerEDocumentStatusRevisions_Recorded",
                "[Kind] = 1 OR ([RecordedByUserId] IS NOT NULL AND LEN([RecordedByUserId]) > 0"
                + " AND [RecordedInCompanyId] IS NOT NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Status).HasConversion<int>().IsRequired();
        entity.Property(x => x.Kind).HasConversion<int>().IsRequired();
        entity.Property(x => x.RecordedByUserId).HasMaxLength(CustomerEDocumentStatusRevision.ActorMaximumLength);
        entity.HasIndex(x => new { x.ProfileId, x.Sequence })
            .IsUnique()
            .HasDatabaseName("UX_CustomerEDocumentStatusRevisions_ProfileSequence");

        entity.HasOne<CustomerEDocumentProfile>()
            .WithMany()
            .HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.RecordedInCompanyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_CustomerEDocumentStatusRevisions_Companies_RecordedInCompanyId");
    }

    private void ConfigurePartySuccession(ModelBuilder modelBuilder)
    {
        // KLN-D38 (2): company-scoped, append-only predecessor → successor link. It never carries a balance.
        var entity = modelBuilder.Entity<PartySuccession>();
        entity.ToTable("PartySuccessions", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartySuccessions_Kind", "[Kind] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_PartySuccessions_Parties",
                "[PredecessorPartyId] <> [SuccessorPartyId]");
            table.HasCheckConstraint(
                "CK_PartySuccessions_Text",
                "LEN([LegalBasis]) > 0 AND LEN([RecordedByUserId]) > 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Kind).HasConversion<int>().IsRequired();
        entity.Property(x => x.LegalBasis).HasMaxLength(PartySuccession.LegalBasisMaximumLength).IsRequired();
        entity.Property(x => x.RecordedByUserId).HasMaxLength(PartySuccession.ActorMaximumLength).IsRequired();
        // One successor per predecessor per company; a concurrent second link loses on this index.
        entity.HasIndex(x => new { x.CompanyId, x.PredecessorPartyId })
            .IsUnique()
            .HasDatabaseName("UX_PartySuccessions_Predecessor");
        entity.HasIndex(x => new { x.CompanyId, x.SuccessorPartyId });

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.PredecessorPartyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_PartySuccessions_Parties_PredecessorPartyId");

        entity.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => x.SuccessorPartyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_PartySuccessions_Parties_SuccessorPartyId");

        entity.HasOne<OrganizationCompanyReference>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    internal const string OutboxIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AggregateId] <> '00000000-0000-0000-0000-000000000000'";

    internal const string OutboxEnvelopeCheck =
        "LEN([EventType]) > 0 AND [SchemaVersion] >= 1 AND LEN([SourceOperation]) > 0 "
        + "AND LEN([AggregateType]) > 0 AND [AggregateVersion] >= 1 AND [Sequence] >= 1 "
        + "AND LEN([CorrelationId]) > 0 AND ISJSON([PayloadJson]) = 1";

    /// <summary>
    /// F-027: the module's transactional outbox. One row per event, in the company that wrote it, never updated or
    /// deleted here; (company, event, aggregate, sequence) is unique so one account version yields one event.
    /// </summary>
    private void ConfigureOutboxMessages(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CounterpartyOutboxRow>();
        entity.ToTable("OutboxMessages", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_OutboxMessages_Identity", OutboxIdentityCheck);
            table.HasCheckConstraint("CK_OutboxMessages_Envelope", OutboxEnvelopeCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.EventType).HasMaxLength(160).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceOperation).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.AggregateType).HasMaxLength(160).IsUnicode(false).IsRequired();
        entity.Property(x => x.PayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        entity.Property(x => x.CausationId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        entity.HasIndex(x => new { x.CompanyId, x.EventType, x.AggregateId, x.Sequence })
            .IsUnique().HasDatabaseName("UX_OutboxMessages_AggregateSequence");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void ConfigureOrganizationCompanyReference(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrganizationCompanyReference>();
        entity.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        entity.HasKey(x => x.Id);
    }

    private int taxOfficeEditPermits;

    /// <summary>
    /// KIM-D62: the tax office edit command opens this scope around its single save; only inside it may a stored tax office
    /// be replaced or cleared. Every other path (the opening batch) only fills a blank one.
    /// </summary>
    internal IDisposable PermitTaxOfficeEdit()
    {
        taxOfficeEditPermits++;
        return new TaxOfficeEditPermit(this);
    }

    private sealed class TaxOfficeEditPermit(CounterpartyDbContext owner) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                owner.taxOfficeEditPermits--;
            }
        }
    }

    private void ApplyWriteGuards()
    {
        CounterpartyAuditEventTenantGuard.Validate(this, companyContext);
        GuardPartyIbans();
        GuardOpeningBatches();

        foreach (var entry in ChangeTracker.Entries<Party>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Grup seviyesindeki Party kaydı fiziksel olarak silinemez.");
            }

            if (entry.State == EntityState.Modified
                && !IsTaxIdentityOnlyPartyChange(entry)
                && !IsTradeNameOnlyPartyChange(entry)
                && !IsTaxOfficeOnlyPartyChange(entry, taxOfficeEditPermits > 0)
                && !IsForeignTaxIdentityFirstEntry(entry)
                && !IsApprovedForeignTaxIdentityChange(entry)
                && !IsGroupCompanyOnlyPartyChange(entry)
                && !IsLegalNameOnlyPartyChange(entry)
                && !IsMergedPartyChange(entry)
                && !IsMergeSurvivorFence(entry)
                && !IsDraftActivationOnlyPartyChange(entry))
            {
                throw new InvalidOperationException(
                    "Grup seviyesindeki Party kaydı bu dilimde doğrudan değiştirilemez.");
            }

            // EK-18 #77: a merge is never undone or redirected in place; a wrong merge is corrected forward.
            if (entry.State == EntityState.Modified
                && entry.Property(x => x.MergedIntoPartyId).OriginalValue is not null
                && (entry.Property(x => x.MergedIntoPartyId).IsModified
                    || entry.Property(x => x.IsActive).IsModified))
            {
                throw new InvalidOperationException(
                    "Birleştirilmiş cari geri alınamaz veya başka cariye yönlendirilemez.");
            }

            if (entry.State == EntityState.Added && entry.Entity.MergedIntoPartyId is not null)
            {
                throw new InvalidOperationException("Yeni cari birleştirilmiş olarak oluşturulamaz.");
            }

            if (!companyContext.IsResolved)
            {
                throw new InvalidOperationException(
                    "Yeni cari oluşturmak için aktif şirket bağlamı zorunludur.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CompanyPartyAccount>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Cari hesap fiziksel olarak silinemez; pasif/ters işlem akışı kullanılmalıdır.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Cari hesap CompanyId olmadan yazılamaz.");
            }

            if (entry.State == EntityState.Modified
                && entry.Property(x => x.CompanyId).IsModified)
            {
                throw new InvalidOperationException("Cari hesabın CompanyId değeri değiştirilemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Cari hesap yazması aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CustomerEDocumentProfile>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Grup seviyesindeki e-belge profili silinemez; durum Unknown'a sıfırlanır.");
            }

            if (entry.State == EntityState.Modified
                && (entry.Property(x => x.Id).IsModified || entry.Property(x => x.TaxIdentityNumber).IsModified))
            {
                throw new InvalidOperationException("e-belge profilinin kimliği ve VKN'si değiştirilemez.");
            }

            // No company fence: this record is group-wide (SAT-D119). A resolved company context is still required so
            // every write happens inside an authorized company operation.
            if (!companyContext.IsResolved)
            {
                throw new InvalidOperationException(
                    "e-belge profili yazması aktif şirket bağlamı ister.");
            }

            // A check is always recorded IN the writing company (review B-P3-3): a newly written checking company must
            // be the active one. Clearing it (Unknown) and writes that leave it untouched are not checks.
            var checkingCompany = entry.Property(x => x.EDocumentStatusCheckedInCompanyId);
            if ((entry.State == EntityState.Added || checkingCompany.IsModified)
                && entry.Entity.EDocumentStatusCheckedInCompanyId is { } checkedIn
                && checkedIn != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "e-belge kontrolü yalnız aktif şirkette kaydedilebilir.");
            }
        }

        // KLN-D38: dated identity history is append-only. A group-level revision names its recording company only as
        // provenance, and that company is always the active one.
        foreach (var entry in ChangeTracker.Entries<PartyIdentityRevision>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Cari kimlik tarihçesi değiştirilemez veya silinemez; düzeltme yeni bir kayıttır.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.RecordedInCompanyId is { } recordedIn && recordedIn != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Cari kimlik tarihçesi yalnız aktif şirket bağlamında yazılır.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CustomerEDocumentStatusRevision>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "e-belge durum tarihçesi değiştirilemez veya silinemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.RecordedInCompanyId is { } recordedIn && recordedIn != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "e-belge durum tarihçesi yalnız aktif şirket bağlamında yazılır.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<PartySuccession>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Öncül/halef bağı değiştirilemez veya silinemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Öncül/halef bağı aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CustomerGroup>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Müşteri grubu silinemez; pasif yapılır.");
            }

            if (entry.State == EntityState.Modified
                && (entry.Property(x => x.Id).IsModified || entry.Property(x => x.CompanyId).IsModified))
            {
                throw new InvalidOperationException("Müşteri grubunun kimliği ve şirketi değiştirilemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Müşteri grubu yazması aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<PartyTaxIdentityChangeRequest>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Vergi/kimlik değişiklik talebi silinemez; karar geçmişi korunur.");
            }

            if (entry.State == EntityState.Modified
                && ImmutableChangeRequestProperties.Any(name => entry.Property(name).IsModified))
            {
                throw new InvalidOperationException(
                    "Vergi/kimlik değişiklik talebinin kimlik, şirket, cari, numara ve talep eden bilgisi değiştirilemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Vergi/kimlik değişiklik talebi aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<PartyLegalNameChangeRequest>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Resmi unvan değişiklik talebi silinemez; karar geçmişi korunur.");
            }

            if (entry.State == EntityState.Modified
                && ImmutableLegalNameChangeRequestProperties.Any(name => entry.Property(name).IsModified))
            {
                throw new InvalidOperationException(
                    "Resmi unvan değişiklik talebinin kimlik, şirket, cari, unvan ve talep eden bilgisi değiştirilemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Resmi unvan değişiklik talebi aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<PartyForeignTaxIdentityChangeRequest>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Yurt dışı vergi kimliği değişiklik talebi silinemez; karar geçmişi korunur.");
            }

            if (entry.State == EntityState.Modified
                && ImmutableForeignTaxIdentityChangeRequestProperties.Any(name => entry.Property(name).IsModified))
            {
                throw new InvalidOperationException(
                    "Yurt dışı vergi kimliği değişiklik talebinin kimlik, şirket, cari, kimlik değerleri ve talep eden bilgisi değiştirilemez.");
            }

            // KIM-D80: a request is born pending and decided once; no decision is written with the row or rewritten later.
            if ((entry.State == EntityState.Added
                    && entry.Entity.Status != PartyForeignTaxIdentityChangeStatus.Pending)
                || (entry.State == EntityState.Modified
                    && entry.Property(x => x.Status).OriginalValue != PartyForeignTaxIdentityChangeStatus.Pending))
            {
                throw new InvalidOperationException(
                    "Yurt dışı vergi kimliği değişiklik talebi bekleyen olarak açılır ve bir kez karara bağlanır.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Yurt dışı vergi kimliği değişiklik talebi aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<PartyMerge>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Cari birleştirme kaydı değiştirilemez veya silinemez; birleştirme geri alınmaz.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.ApprovalCompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Cari birleştirme onayı aktif şirket bağlamında kaydedilmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CommandExecution>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Idempotency kayıtları değiştirilemez veya silinemez.");
            }

            if (!companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException(
                    "Idempotency kaydı aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<CounterpartyOutboxRow>())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "Cari olay kutusu kayıtları değiştirilemez veya silinemez.");
            }

            if (!companyContext.IsResolved
                || (entry.Entity.CompanyId != companyContext.CompanyId && !IsPartyMergeNotification(entry.Entity)))
            {
                throw new InvalidOperationException(
                    "Cari olay kutusu kaydı aktif şirket bağlamıyla eşleşmelidir.");
            }
        }
    }

    private static readonly string[] MutableTaxIdentityPartyProperties =
    [
        nameof(Party.TaxIdentityNumber),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    /// <summary>
    /// F-027 / C-02: the trade name edit touches only these. The official legal name never rides along: it has its own
    /// maker-checker commands and permissions (ALS-D111/D113), and a tax identity change never rides along either.
    /// </summary>
    private static readonly string[] MutableTradeNamePartyProperties =
    [
        nameof(Party.TradeName),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    /// <summary>KIM-D62: the opening batch fill and the tax office edit touch only these.</summary>
    private static readonly string[] MutableTaxOfficePartyProperties =
    [
        nameof(Party.TaxOffice),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    /// <summary>KIM-D73: the foreign tax identity first entry (and the KIM-D80 approved change) touches only these.</summary>
    private static readonly string[] MutableForeignTaxIdentityPartyProperties =
    [
        nameof(Party.ForeignTaxCountryCode),
        nameof(Party.ForeignTaxNumber),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    /// <summary>
    /// ALS-D111/D113 (approved legal-name change; formerly ALS-D95 19.22): the legal name change touches only these. The trade name and the tax identity never ride along,
    /// so each name change is fenced and audited under its own permission.
    /// </summary>
    private static readonly string[] MutableLegalNamePartyProperties =
    [
        nameof(Party.LegalName),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    /// <summary>EK-18 #76: the merge touches only these on the duplicate (it becomes passive and points at the survivor).</summary>
    private static readonly string[] MutableMergedPartyProperties =
    [
        nameof(Party.MergedIntoPartyId),
        nameof(Party.IsActive),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    private static readonly string[] ImmutableChangeRequestProperties =
    [
        nameof(PartyTaxIdentityChangeRequest.Id),
        nameof(PartyTaxIdentityChangeRequest.CompanyId),
        nameof(PartyTaxIdentityChangeRequest.PartyId),
        nameof(PartyTaxIdentityChangeRequest.CurrentTaxIdentityNumber),
        nameof(PartyTaxIdentityChangeRequest.ProposedTaxIdentityNumber),
        nameof(PartyTaxIdentityChangeRequest.PartyVersionAtRequest),
        nameof(PartyTaxIdentityChangeRequest.Reason),
        nameof(PartyTaxIdentityChangeRequest.RequestedBy),
        nameof(PartyTaxIdentityChangeRequest.RequestedAtUtc),
    ];

    private static readonly string[] ImmutableLegalNameChangeRequestProperties =
    [
        nameof(PartyLegalNameChangeRequest.Id),
        nameof(PartyLegalNameChangeRequest.CompanyId),
        nameof(PartyLegalNameChangeRequest.PartyId),
        nameof(PartyLegalNameChangeRequest.CurrentLegalName),
        nameof(PartyLegalNameChangeRequest.ProposedLegalName),
        nameof(PartyLegalNameChangeRequest.PartyVersionAtRequest),
        nameof(PartyLegalNameChangeRequest.Reason),
        nameof(PartyLegalNameChangeRequest.RequestedBy),
        nameof(PartyLegalNameChangeRequest.RequestedAtUtc),
    ];

    private static readonly string[] ImmutableForeignTaxIdentityChangeRequestProperties =
    [
        nameof(PartyForeignTaxIdentityChangeRequest.Id),
        nameof(PartyForeignTaxIdentityChangeRequest.CompanyId),
        nameof(PartyForeignTaxIdentityChangeRequest.PartyId),
        nameof(PartyForeignTaxIdentityChangeRequest.CurrentCountryCode),
        nameof(PartyForeignTaxIdentityChangeRequest.CurrentTaxNumber),
        nameof(PartyForeignTaxIdentityChangeRequest.ProposedCountryCode),
        nameof(PartyForeignTaxIdentityChangeRequest.ProposedTaxNumber),
        nameof(PartyForeignTaxIdentityChangeRequest.PartyVersionAtRequest),
        nameof(PartyForeignTaxIdentityChangeRequest.Reason),
        nameof(PartyForeignTaxIdentityChangeRequest.RequestedBy),
        nameof(PartyForeignTaxIdentityChangeRequest.RequestedAtUtc),
    ];

    /// <summary>
    /// AT-009: the one Party update this module writes — its VKN/TCKN with the version and timestamp it moves. Every
    /// other Party column stays read-only here, exactly as before.
    /// </summary>
    private static bool IsTaxIdentityOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.TaxIdentityNumber), StringComparer.Ordinal)
            && modified.All(name => MutableTaxIdentityPartyProperties.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>YOL-D31 (WP14): the group-company link edit touches only these; no name or tax identity rides along.</summary>
    private static readonly string[] MutableGroupCompanyPartyProperties =
    [
        nameof(Party.GroupCompanyId),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    private static bool IsGroupCompanyOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.GroupCompanyId), StringComparer.Ordinal)
            && modified.All(name => MutableGroupCompanyPartyProperties.Contains(name, StringComparer.Ordinal));
    }

    private static bool IsTradeNameOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.TradeName), StringComparer.Ordinal)
            && modified.All(name => MutableTradeNamePartyProperties.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>
    /// KIM-D62: a tax-office-only change. An opening batch fills a blank tax office (<see cref="Party.FillBlankTaxOffice"/>);
    /// a stored value is replaced or cleared only inside <see cref="PermitTaxOfficeEdit"/> (the audited edit command).
    /// </summary>
    private static bool IsTaxOfficeOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry, bool editPermitted)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.TaxOffice), StringComparer.Ordinal)
            && (editPermitted || entry.Property(x => x.TaxOffice).OriginalValue is null)
            && modified.All(name => MutableTaxOfficePartyProperties.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>
    /// KIM-D73 with KIM-D77: the first entry of a foreign tax identity. A party that carried no foreign number may receive
    /// here its country (with or without a number), or a number for the country it already carries (the unchanged country
    /// alone is the command's no-op, guarded by the version predicate); a stored country or number is never replaced or
    /// cleared in this slice (its change needs a second person's approval, which is a separate path), and a number never
    /// comes without a country.
    /// </summary>
    private static bool IsForeignTaxIdentityFirstEntry(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        var originalCountry = entry.Property(x => x.ForeignTaxCountryCode).OriginalValue;
        var country = entry.Entity.ForeignTaxCountryCode;
        return (modified.Contains(nameof(Party.ForeignTaxCountryCode), StringComparer.Ordinal)
                || modified.Contains(nameof(Party.ForeignTaxNumber), StringComparer.Ordinal))
            && entry.Property(x => x.ForeignTaxNumber).OriginalValue is null
            && country is not null
            && (originalCountry is null || string.Equals(originalCountry, country, StringComparison.Ordinal))
            && modified.All(name => MutableForeignTaxIdentityPartyProperties.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>
    /// KIM-D80: the approved change or removal of a stored foreign tax identity. Only the foreign identity columns move,
    /// and the same save decides (Pending -> Approved) a request of this party in the active company that was made against
    /// exactly the stored values and proposes exactly the new ones. Without that approval in the save, a stored foreign
    /// identity is never replaced or cleared.
    /// </summary>
    private bool IsApprovedForeignTaxIdentityChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        if (!(modified.Contains(nameof(Party.ForeignTaxCountryCode), StringComparer.Ordinal)
                || modified.Contains(nameof(Party.ForeignTaxNumber), StringComparer.Ordinal))
            || !modified.All(name => MutableForeignTaxIdentityPartyProperties.Contains(name, StringComparer.Ordinal))
            || !companyContext.IsResolved)
        {
            return false;
        }

        var party = entry.Entity;
        var originalCountry = entry.Property(x => x.ForeignTaxCountryCode).OriginalValue;
        var originalNumber = entry.Property(x => x.ForeignTaxNumber).OriginalValue;
        return ChangeTracker.Entries<PartyForeignTaxIdentityChangeRequest>().Any(request =>
            request.State == EntityState.Modified
            && request.Property(x => x.Status).IsModified
            && request.Property(x => x.Status).OriginalValue == PartyForeignTaxIdentityChangeStatus.Pending
            && request.Entity.Status == PartyForeignTaxIdentityChangeStatus.Approved
            && request.Entity.PartyId == party.Id
            && request.Entity.CompanyId == companyContext.CompanyId
            && string.Equals(request.Entity.CurrentCountryCode, originalCountry, StringComparison.Ordinal)
            && string.Equals(request.Entity.CurrentTaxNumber, originalNumber, StringComparison.Ordinal)
            && string.Equals(request.Entity.ProposedCountryCode, party.ForeignTaxCountryCode, StringComparison.Ordinal)
            && string.Equals(request.Entity.ProposedTaxNumber, party.ForeignTaxNumber, StringComparison.Ordinal));
    }

    /// <summary>KIM-D63: activating a draft touches only the draft flag (true → false) and the version fence.</summary>
    private static readonly string[] MutableDraftActivationPartyProperties =
    [
        nameof(Party.IsDraft),
        nameof(Party.Version),
        nameof(Party.UpdatedAtUtc),
        nameof(Party.RowVersion),
    ];

    private static bool IsDraftActivationOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.IsDraft), StringComparer.Ordinal)
            && entry.Property(x => x.IsDraft).OriginalValue && !entry.Entity.IsDraft
            && modified.All(name => MutableDraftActivationPartyProperties.Contains(name, StringComparer.Ordinal));
    }

    private static bool IsLegalNameOnlyPartyChange(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Contains(nameof(Party.LegalName), StringComparer.Ordinal)
            && modified.All(name => MutableLegalNamePartyProperties.Contains(name, StringComparer.Ordinal));
    }

    /// <summary>
    /// EK-18 #76: the duplicate's merge. Only the merge columns move, the party was not merged before, it now points at
    /// another party, and the merge record naming this exact pair is added in the same save.
    /// </summary>
    private bool IsMergedPartyChange(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        var mergedInto = entry.Entity.MergedIntoPartyId;
        return modified.Contains(nameof(Party.MergedIntoPartyId), StringComparer.Ordinal)
            && modified.All(name => MutableMergedPartyProperties.Contains(name, StringComparer.Ordinal))
            && entry.Property(x => x.MergedIntoPartyId).OriginalValue is null
            && mergedInto is { } survivorId
            && survivorId != entry.Entity.Id
            && !entry.Entity.IsActive
            && ChangeTracker.Entries<PartyMerge>().Any(merge =>
                merge.State == EntityState.Added
                && merge.Entity.MergedPartyId == entry.Entity.Id
                && merge.Entity.SurvivorPartyId == survivorId);
    }

    /// <summary>
    /// EK-18 #76: the survivor's version fence. Its merge column is marked modified without a value change, so the save
    /// carries its Version + rowversion predicate; this is admitted only beside a merge record naming it as survivor.
    /// </summary>
    private bool IsMergeSurvivorFence(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Party> entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name)
            .ToArray();
        return modified.Length == 1
            && string.Equals(modified[0], nameof(Party.MergedIntoPartyId), StringComparison.Ordinal)
            && entry.Property(x => x.MergedIntoPartyId).OriginalValue is null
            && entry.Entity.MergedIntoPartyId is null
            && ChangeTracker.Entries<PartyMerge>().Any(merge =>
                merge.State == EntityState.Added
                && merge.Entity.SurvivorPartyId == entry.Entity.Id);
    }

    /// <summary>
    /// EK-18 #76: the one outbox row admitted outside the active company — the merge notification for another company
    /// that holds a card of either party, written beside the merge record (approved in the active company) it names.
    /// </summary>
    private bool IsPartyMergeNotification(CounterpartyOutboxRow row) =>
        string.Equals(row.EventType, CounterpartyPartyMergedOutboxV1.EventType, StringComparison.Ordinal)
        && ChangeTracker.Entries<PartyMerge>().Any(merge =>
            merge.State == EntityState.Added
            && merge.Entity.Id == row.AggregateId
            && merge.Entity.ApprovalCompanyId == companyContext.CompanyId);

    private sealed class OrganizationCompanyReference
    {
        public Guid Id { get; private set; }
    }
}
