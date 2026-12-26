using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FNS-D201 (E-41): one DBS line of a bank, in one direction (FNS-D3) and currency. It is opened, re-limited and closed only
/// by an approved proposal; its limit is the bank's figure (no rate, OPEN-010). Never deleted.
/// </summary>
internal sealed class FinanceDbsLineRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Direction { get; set; }
    public Guid BankPartyId { get; set; }
    public Guid BankCompanyAccountId { get; set; }
    public Guid? CounterpartyPartyId { get; set; }
    public Guid? CounterpartyCompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public required string LimitAmountText { get; set; }
    public int Status { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public required string UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Version { get; set; }
}

/// <summary>A maker-checker proposal to open, re-limit or close a line; only its single decision is ever written.</summary>
internal sealed class FinanceDbsProposalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LineId { get; set; }
    public int Kind { get; set; }
    public int Direction { get; set; }
    public Guid BankPartyId { get; set; }
    public Guid BankCompanyAccountId { get; set; }
    public Guid? CounterpartyPartyId { get; set; }
    public Guid? CounterpartyCompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string? LimitAmountText { get; set; }
    public long? LineExpectedVersion { get; set; }
    public required string Reason { get; set; }
    public int Status { get; set; }
    public required string ProposedBy { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
}

/// <summary>One open item's amount registered on a line (yansıtma); ends settled by its allocation or cancelled.</summary>
internal sealed class FinanceDbsAssignmentRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LineId { get; set; }
    public Guid OpenItemId { get; set; }
    public required string AmountText { get; set; }
    public DateOnly DueDate { get; set; }
    public string? Reference { get; set; }
    public int Status { get; set; }
    public Guid? SettlementAllocationId { get; set; }
    public string? CancelReason { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public long Version { get; set; }
}

/// <summary>The immutable idempotency receipt of one DBS command.</summary>
internal sealed class FinanceDbsCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public required string CommandName { get; set; }
    public required string KeyHash { get; set; }
    public required string ActorId { get; set; }
    public required string PayloadHash { get; set; }
    public required string ResultJson { get; set; }
}

internal static class FinanceDbsStates
{
    public const int Collection = 1;
    public const int Payment = 2;
    public const int LineActive = 1;
    public const int LineClosed = 2;
    public const int Open = 1;
    public const int ChangeLimit = 2;
    public const int Close = 3;
    public const int Proposed = 1;
    public const int Approved = 2;
    public const int Rejected = 3;
    public const int AssignmentOpen = 1;
    public const int AssignmentSettled = 2;
    public const int AssignmentCancelled = 3;
}

public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceDbsLineRow> DbsLines => Set<FinanceDbsLineRow>();
    internal DbSet<FinanceDbsProposalRow> DbsProposals => Set<FinanceDbsProposalRow>();
    internal DbSet<FinanceDbsAssignmentRow> DbsAssignments => Set<FinanceDbsAssignmentRow>();
    internal DbSet<FinanceDbsCommandRow> DbsCommands => Set<FinanceDbsCommandRow>();

    private const string DbsEmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    // Positive exact decimal text: digits with at most one inner point, not all zeros.
    private static string DbsPositiveAmount(string column) => $"LEN([{column}]) > 0 AND [{column}] NOT LIKE '%[^0-9.]%' "
        + $"AND [{column}] NOT LIKE '%.%.%' AND [{column}] NOT LIKE '.%' AND [{column}] NOT LIKE '%.' AND [{column}] LIKE '%[1-9]%'";

    // A Collection line names its customer account; a Payment line may name a supplier account; both or neither.
    private const string DbsCounterpartyShape = "([CounterpartyPartyId] IS NULL AND [CounterpartyCompanyAccountId] IS NULL "
        + "AND [Direction] = 2) OR ([CounterpartyPartyId] IS NOT NULL AND [CounterpartyCompanyAccountId] IS NOT NULL "
        + "AND [CounterpartyPartyId] <> " + DbsEmptyGuid + " AND [CounterpartyCompanyAccountId] <> " + DbsEmptyGuid + ")";

    internal static readonly string DbsLineCheck = "[Id] <> " + DbsEmptyGuid + " AND [CompanyId] <> " + DbsEmptyGuid
        + " AND [BankPartyId] <> " + DbsEmptyGuid + " AND [BankCompanyAccountId] <> " + DbsEmptyGuid
        + " AND [CurrencyId] <> " + DbsEmptyGuid + " AND [Direction] IN (1, 2) AND [Status] IN (1, 2) AND [Version] >= 1 AND ("
        + DbsCounterpartyShape + ") AND " + DbsPositiveAmount("LimitAmountText");

    // Open: no expected version and a limit; ChangeLimit: both; Close: an expected version and no limit.
    internal static readonly string DbsProposalShapeCheck = "[Id] <> " + DbsEmptyGuid + " AND [LineId] <> " + DbsEmptyGuid
        + " AND [Direction] IN (1, 2) AND [Kind] IN (1, 2, 3) AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0 AND ("
        + DbsCounterpartyShape + ") AND (([Kind] = 1 AND [LineExpectedVersion] IS NULL AND [LimitAmountText] IS NOT NULL) "
        + "OR ([Kind] = 2 AND [LineExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NOT NULL) "
        + "OR ([Kind] = 3 AND [LineExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NULL)) "
        + "AND ([LimitAmountText] IS NULL OR (" + DbsPositiveAmount("LimitAmountText") + "))";

    // A proposal carries no decision; an approval is never by the proposer; a rejection states its reason.
    internal const string DbsProposalDecisionCheck = "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
        + "AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [ProposedBy]) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL "
        + "AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)";

    // Open: no closure; Settled: the allocation and the closure; Cancelled: the reason and the closure.
    internal static readonly string DbsAssignmentCheck = "[Id] <> " + DbsEmptyGuid + " AND [LineId] <> " + DbsEmptyGuid
        + " AND [OpenItemId] <> " + DbsEmptyGuid + " AND [Version] >= 1 AND LEN([CreatedBy]) > 0 AND "
        + DbsPositiveAmount("AmountText") + " AND (([Status] = 1 AND [SettlementAllocationId] IS NULL AND [CancelReason] IS NULL "
        + "AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) OR ([Status] = 2 AND [SettlementAllocationId] IS NOT NULL "
        + "AND [CancelReason] IS NULL AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL) OR ([Status] = 3 "
        + "AND [SettlementAllocationId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 "
        + "AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))";

    private void ConfigureDbs(ModelBuilder model)
    {
        var line = model.Entity<FinanceDbsLineRow>();
        line.ToTable("DbsLines", Schema, table => table.HasCheckConstraint("CK_DbsLines_Shape", DbsLineCheck));
        line.HasKey(x => new { x.CompanyId, x.Id });
        line.Property(x => x.Id).ValueGeneratedNever();
        line.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        line.Property(x => x.LimitAmountText).HasMaxLength(64).IsUnicode(false);
        line.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        line.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        line.Property(x => x.Version).IsConcurrencyToken();
        // One active line per bank account, direction, counterparty and currency (a closed line leaves room for a new one).
        line.HasIndex(x => new { x.CompanyId, x.BankCompanyAccountId, x.Direction, x.CounterpartyCompanyAccountId, x.CurrencyId })
            .IsUnique().HasFilter("[Status] = 1").HasDatabaseName("UX_DbsLines_Active");
        line.HasIndex(x => new { x.CompanyId, x.Direction, x.Status });
        line.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        var proposal = model.Entity<FinanceDbsProposalRow>();
        proposal.ToTable("DbsProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_DbsProposals_Shape", DbsProposalShapeCheck);
            table.HasCheckConstraint("CK_DbsProposals_Decision", DbsProposalDecisionCheck);
        });
        proposal.HasKey(x => new { x.CompanyId, x.Id });
        proposal.Property(x => x.Id).ValueGeneratedNever();
        proposal.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        proposal.Property(x => x.LimitAmountText).HasMaxLength(64).IsUnicode(false);
        proposal.Property(x => x.Reason).HasMaxLength(1000);
        proposal.Property(x => x.DecisionReason).HasMaxLength(1000);
        proposal.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        proposal.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        proposal.Property(x => x.Version).IsConcurrencyToken();
        // One pending proposal per line: two racing proposals cannot both be stored.
        proposal.HasIndex(x => new { x.CompanyId, x.LineId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_DbsProposals_PendingLine");
        proposal.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc });
        proposal.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        var assignment = model.Entity<FinanceDbsAssignmentRow>();
        assignment.ToTable("DbsAssignments", Schema, table => table.HasCheckConstraint("CK_DbsAssignments_Shape", DbsAssignmentCheck));
        assignment.HasKey(x => new { x.CompanyId, x.Id });
        assignment.Property(x => x.Id).ValueGeneratedNever();
        assignment.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        assignment.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false);
        assignment.Property(x => x.DueDate).HasColumnType("date");
        assignment.Property(x => x.Reference).HasMaxLength(128);
        assignment.Property(x => x.CancelReason).HasMaxLength(1000);
        assignment.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        assignment.Property(x => x.ClosedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        assignment.Property(x => x.Version).IsConcurrencyToken();
        // One open assignment per open item: an invoice is registered on DBS once at a time.
        assignment.HasIndex(x => new { x.CompanyId, x.OpenItemId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_DbsAssignments_OpenItem");
        // One allocation settles at most one assignment.
        assignment.HasIndex(x => new { x.CompanyId, x.SettlementAllocationId }).IsUnique()
            .HasFilter("[SettlementAllocationId] IS NOT NULL").HasDatabaseName("UX_DbsAssignments_Allocation");
        assignment.HasIndex(x => new { x.CompanyId, x.LineId, x.Status, x.DueDate });
        assignment.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        assignment.HasOne<FinanceDbsLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        assignment.HasOne<FinanceOpenItemRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var command = model.Entity<FinanceDbsCommandRow>();
        command.ToTable("DbsCommands", Schema, table =>
            table.HasCheckConstraint("CK_DbsCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.KeyHash });
        command.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        command.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }

    private void GuardDbs()
    {
        foreach (var entry in ChangeTracker.Entries<FinanceDbsProposalRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Property(x => x.Status).OriginalValue != FinanceDbsStates.Proposed
                || entry.Entity.Status is not (FinanceDbsStates.Approved or FinanceDbsStates.Rejected)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("DBS önerisi bir kez karara bağlanır; karar değiştirilemez.");
        }
        foreach (var entry in ChangeTracker.Entries<FinanceDbsAssignmentRow>().Where(x => x.State == EntityState.Modified))
        {
            // Open → Settled / Cancelled, or (the service proves the settling allocation was released) Settled → Settled with a
            // new allocation / Cancelled; a cancelled assignment never changes again.
            var from = entry.Property(x => x.Status).OriginalValue;
            if (from is not (FinanceDbsStates.AssignmentOpen or FinanceDbsStates.AssignmentSettled)
                || entry.Entity.Status is not (FinanceDbsStates.AssignmentSettled or FinanceDbsStates.AssignmentCancelled)
                || (from == FinanceDbsStates.AssignmentSettled && entry.Entity.Status == FinanceDbsStates.AssignmentSettled
                    && entry.Entity.SettlementAllocationId == entry.Property(x => x.SettlementAllocationId).OriginalValue)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("DBS yansıtması kapandıktan sonra yalnız dağıtımı geri alınmışsa yeniden kapanır veya iptal edilir.");
        }
        foreach (var entry in ChangeTracker.Entries<FinanceDbsLineRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Property(x => x.Status).OriginalValue != FinanceDbsStates.LineActive
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Kapalı DBS hattı değişmez; değişiklik bir sürüm adımıdır.");
        }
        if (ChangeTracker.Entries<FinanceDbsLineRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceDbsProposalRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceDbsAssignmentRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceDbsCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("DBS kayıtları silinmez; kapatılır, iptal edilir veya reddedilir.");
    }
}
