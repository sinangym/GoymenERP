using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-079 / AG-108 (SAT-D524, K-04): the bağlantı ledger of one contract (<c>sales.ContractCommitments</c>). The facts (unit,
/// committed quantity, customer, creator) never change; only the allocated total, the version (the optimistic token) and the
/// update time move, and CK_ContractCommitments_Quantity keeps 0 ≤ allocated ≤ committed in SQL as well.
/// </summary>
internal sealed class ContractCommitmentRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ContractId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid UnitId { get; set; }
    public decimal CommittedQuantity { get; set; }
    public decimal AllocatedQuantity { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// AG-079 / AG-108: one revision of one allocation (<c>sales.ContractAllocationRevisions</c>), APPEND-ONLY. The allocation id is
/// stable; (allocation, revision) is unique; only the last revision of an allocation counts.
/// </summary>
internal sealed class ContractAllocationRevisionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid AllocationId { get; set; }
    public int Revision { get; set; }

    /// <summary>The order in which the revisions of one commitment were recorded (1-based, contiguous).</summary>
    public int Sequence { get; set; }

    public Guid ContractId { get; set; }
    public Guid OrderId { get; set; }
    public Guid OrderLineId { get; set; }
    public Guid ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Delta { get; set; }
    public int Change { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string? Reason { get; set; }

    /// <summary>R8: the order revision whose independent approval covered an increase (null on a decrease/withdrawal/release).</summary>
    public int? CoveredByOrderRevision { get; set; }

    /// <summary>R8: who approved that covering revision (never the increase's actor).</summary>
    public string? CoveredByApprover { get; set; }

    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// R6: one bağlantı increase proposal (<c>sales.ContractCommitmentIncreases</c>). The facts never change; only the decision moves
/// once, Pending (1) → Approved (2) | Rejected (3), never by the proposer (CK_ContractCommitmentIncreases_MakerChecker).
/// </summary>
internal sealed class ContractCommitmentIncreaseRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ProposalId { get; set; }
    public Guid ContractId { get; set; }
    public int ProposalNo { get; set; }
    public decimal FromQuantity { get; set; }
    public decimal ToQuantity { get; set; }
    public int State { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? Reason { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>AG-079 (ADR-011 §2–§8): the commitment commands' own attempt records (append-only).</summary>
internal sealed class ContractCommitmentAttemptRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public int Outcome { get; set; }
    public Guid ContractId { get; set; }
    public string? RefusalJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class SalesDbContext
{
    /// <summary>CK_ContractCommitments_Quantity: the bound total is never negative and never above the bağlantı.</summary>
    internal const string ContractCommitmentQuantityConstraint =
        "[CommittedQuantity] > 0 AND [AllocatedQuantity] >= 0 AND [AllocatedQuantity] <= [CommittedQuantity] AND [Version] >= 1";

    /// <summary>
    /// CK_ContractAllocationRevisions_Facts: a revision's total is not negative and its delta is not zero; the first revision is the
    /// bind (positive, delta = quantity); Withdrawn (3) leaves 0; a reason is non-blank when given; a positive revision carries both
    /// approval facts and a negative one neither (R18).
    /// </summary>
    internal const string ContractAllocationRevisionFactsConstraint =
        "[Revision] >= 1 AND [Sequence] >= 1 AND [Quantity] >= 0 AND [Delta] <> 0 AND [Change] IN (1, 2, 3, 4) "
        + "AND (([Revision] = 1 AND [Change] = 1 AND [Quantity] > 0 AND [Delta] = [Quantity]) OR ([Revision] > 1 AND [Change] <> 1)) "
        + "AND ([Change] <> 3 OR [Quantity] = 0) "
        + "AND ([Reason] IS NULL OR LEN([Reason]) > 0) AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 "
        // R8 / R18 (Sinan decision 12): EVERY positive revision (the first bind, an increase, a re-bind by revision) names the
        // covering order revision AND its approver, each explicitly NOT NULL (revision 0 is the first approved one; never
        // negative), the approver non-blank and never the actor; every negative revision (decrease, withdrawal, release) names
        // neither. One of the two alone is refused. The submitter ≠ approver rule and the approval covering the new total stay in
        // the domain (no column carries them; the database does not claim to check them).
        + "AND (([Delta] > 0 AND [CoveredByOrderRevision] IS NOT NULL AND [CoveredByOrderRevision] >= 0 "
        + "AND [CoveredByApprover] IS NOT NULL AND LEN([CoveredByApprover]) > 0 "
        + "AND [CoveredByApprover] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2) "
        + "OR ([Delta] < 0 AND [CoveredByOrderRevision] IS NULL AND [CoveredByApprover] IS NULL))";

    /// <summary>CK_ContractCommitmentAttempts_Command: only the commitment's own versioned commands record here.</summary>
    internal const string ContractCommitmentAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesContractCommitmentCommands.RecordV1 + "', N'" + SalesContractCommitmentCommands.BindV1 + "', N'"
        + SalesContractCommitmentCommands.ReviseV1 + "', N'" + SalesContractCommitmentCommands.WithdrawV1 + "', N'"
        + SalesContractCommitmentCommands.ProposeIncreaseV1 + "', N'" + SalesContractCommitmentCommands.ApproveIncreaseV1 + "', N'"
        + SalesContractCommitmentCommands.RejectIncreaseV1 + "')";

    /// <summary>CK_ContractCommitmentAttempts_Outcome: a recorded attempt has no refusal; a refusal carries its JSON and is never a record.</summary>
    internal const string ContractCommitmentAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1 "
        + "AND [CommandName] <> N'" + SalesContractCommitmentCommands.RecordV1 + "')";

    /// <summary>CK_ContractCommitmentIncreases_State: Pending without a decision; Approved/Rejected with one; a rejection has a reason.</summary>
    internal const string ContractCommitmentIncreaseStateConstraint =
        "[ToQuantity] > [FromQuantity] AND [FromQuantity] > 0 AND [ProposalNo] >= 1 AND ("
        + "([State] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([State] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) "
        + "OR ([State] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NOT NULL "
        + "AND LEN([DecisionReason]) > 0))";

    /// <summary>CK_ContractCommitmentIncreases_MakerChecker (R6): the decider is never the proposer, compared ordinally.</summary>
    internal const string ContractCommitmentIncreaseMakerCheckerConstraint =
        "[DecidedBy] IS NULL OR [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2";

    internal DbSet<ContractCommitmentIncreaseRow> ContractCommitmentIncreases => Set<ContractCommitmentIncreaseRow>();

    internal DbSet<ContractCommitmentRow> ContractCommitments => Set<ContractCommitmentRow>();

    internal DbSet<ContractAllocationRevisionRow> ContractAllocationRevisions => Set<ContractAllocationRevisionRow>();

    internal DbSet<ContractCommitmentAttemptRow> ContractCommitmentAttempts => Set<ContractCommitmentAttemptRow>();

    private void ConfigureContractCommitments(ModelBuilder modelBuilder)
    {
        var commitment = modelBuilder.Entity<ContractCommitmentRow>();
        commitment.ToTable("ContractCommitments", Schema, table =>
        {
            table.HasCheckConstraint("CK_ContractCommitments_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ContractId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ContractCommitments_Quantity", ContractCommitmentQuantityConstraint);
            table.HasCheckConstraint("CK_ContractCommitments_Text", "LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        commitment.HasKey(x => new { x.CompanyId, x.ContractId });
        commitment.Property(x => x.CommittedQuantity).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        commitment.Property(x => x.AllocatedQuantity).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        commitment.Property(x => x.CreatedBy).HasMaxLength(SalesContractCommitment.MaximumActorLength).IsRequired();
        commitment.Property(x => x.Version).IsConcurrencyToken();
        commitment.Property(x => x.RowVersion).IsRowVersion();
        commitment.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        commitment.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        commitment.HasOne<ContractRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ContractId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        commitment.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var revision = modelBuilder.Entity<ContractAllocationRevisionRow>();
        revision.ToTable("ContractAllocationRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_ContractAllocationRevisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AllocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ContractId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_ContractAllocationRevisions_Facts", ContractAllocationRevisionFactsConstraint);
        });
        revision.HasKey(x => new { x.CompanyId, x.AllocationId, x.Revision });
        revision.Property(x => x.Quantity).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        revision.Property(x => x.Delta).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        revision.Property(x => x.RecordedBy).HasMaxLength(SalesContractCommitment.MaximumActorLength).IsRequired();
        revision.Property(x => x.Reason).HasMaxLength(SalesContractCommitment.MaximumReasonLength);
        revision.Property(x => x.CoveredByApprover).HasMaxLength(SalesContractCommitment.MaximumActorLength);
        revision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        revision.HasIndex(x => new { x.CompanyId, x.ContractId, x.Sequence }).IsUnique()
            .HasDatabaseName("UX_ContractAllocationRevisions_Sequence");
        // One allocation identity per order line (ever): a changed quantity is a revision of the same allocation.
        revision.HasIndex(x => new { x.CompanyId, x.OrderLineId }).IsUnique().HasFilter("[Revision] = 1")
            .HasDatabaseName("UX_ContractAllocationRevisions_Line");
        revision.HasIndex(x => new { x.CompanyId, x.OrderId }).HasDatabaseName("IX_ContractAllocationRevisions_Order");
        revision.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<ContractCommitmentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ContractId })
            .HasPrincipalKey(x => new { x.CompanyId, x.ContractId })
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var increase = modelBuilder.Entity<ContractCommitmentIncreaseRow>();
        increase.ToTable("ContractCommitmentIncreases", Schema, table =>
        {
            table.HasCheckConstraint("CK_ContractCommitmentIncreases_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposalId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ContractId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ProposedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_ContractCommitmentIncreases_State", ContractCommitmentIncreaseStateConstraint);
            table.HasCheckConstraint("CK_ContractCommitmentIncreases_MakerChecker", ContractCommitmentIncreaseMakerCheckerConstraint);
        });
        increase.HasKey(x => new { x.CompanyId, x.ProposalId });
        increase.Property(x => x.FromQuantity).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        increase.Property(x => x.ToQuantity).HasPrecision(18, SalesContractCommitment.MaximumQuantityScale);
        increase.Property(x => x.ProposedBy).HasMaxLength(SalesContractCommitment.MaximumActorLength).IsRequired();
        increase.Property(x => x.DecidedBy).HasMaxLength(SalesContractCommitment.MaximumActorLength);
        increase.Property(x => x.Reason).HasMaxLength(SalesContractCommitment.MaximumReasonLength);
        increase.Property(x => x.DecisionReason).HasMaxLength(SalesContractCommitment.MaximumReasonLength);
        increase.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        increase.HasIndex(x => new { x.CompanyId, x.ContractId, x.ProposalNo }).IsUnique()
            .HasDatabaseName("UX_ContractCommitmentIncreases_No");
        // At most one pending proposal per bağlantı.
        increase.HasIndex(x => new { x.CompanyId, x.ContractId }).IsUnique().HasFilter("[State] = 1")
            .HasDatabaseName("UX_ContractCommitmentIncreases_Pending");
        increase.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        increase.HasOne<ContractCommitmentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ContractId })
            .HasPrincipalKey(x => new { x.CompanyId, x.ContractId })
            .OnDelete(DeleteBehavior.Restrict);
        increase.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<ContractCommitmentAttemptRow>();
        attempt.ToTable("ContractCommitmentAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ContractCommitmentAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ContractId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_ContractCommitmentAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_ContractCommitmentAttempts_Command", ContractCommitmentAttemptCommandConstraint);
            table.HasCheckConstraint("CK_ContractCommitmentAttempts_Outcome", ContractCommitmentAttemptOutcomeConstraint);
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
