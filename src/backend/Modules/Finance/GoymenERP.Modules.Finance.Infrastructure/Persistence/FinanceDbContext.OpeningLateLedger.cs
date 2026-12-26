using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FNS-D310: one proposed ledger day for ONE line of an approved opening batch that could not be recorded
/// before the opening voucher was approved or the cut-off month closed, and its single decision by another person. Batch
/// kind 1 = open items, 2 = cheques and notes. It covers only that line, of the content it names.
/// Status 1 = proposed, 2 = approved, 3 = rejected. Append-only apart from that
/// decision; a later proposal of the same line takes the next sequence and the earlier rows stay.
/// </summary>
internal sealed class FinanceOpeningLateLedgerDecisionRow : IFinanceTenantRow
{
    internal const int OpenItemBatch = 1, InstrumentBatch = 2;
    internal const int Proposed = 1, Approved = 2, Rejected = 3;

    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int BatchKind { get; set; }
    public Guid BatchId { get; set; }
    public int Sequence { get; set; }

    /// <summary>The one line the decision covers (FNS-D310: every late document has its own decision).</summary>
    public int LineNumber { get; set; }
    public string ContentSha256 { get; set; } = string.Empty;

    /// <summary>The batch version the proposer read; writing another line of the batch raises it and changes nothing here.</summary>
    public long BatchVersion { get; set; }

    /// <summary>Who prepared the batch: neither this person nor the proposer decides.</summary>
    public string BatchPreparedBy { get; set; } = string.Empty;
    public DateOnly LedgerOn { get; set; }
    public string Reason { get; set; } = string.Empty;

    /// <summary>The preparer's statement that the amount is not already in the approved opening; without it nothing is proposed.</summary>
    public bool NotInOpening { get; set; }

    /// <summary>The last day for late opening documents and its setting's version, pinned at the proposal and never changed.</summary>
    public DateOnly AppliedLastDay { get; set; }
    public long AppliedLastDayVersion { get; set; }

    public int Status { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }

    // ADR-011: the two commands of the row; only the keys' SHA-256 is kept.
    public string ProposeKeyHash { get; set; } = string.Empty;
    public string ProposePayloadHash { get; set; } = string.Empty;
    public string ProposeCorrelationId { get; set; } = string.Empty;
    public string? DecideKeyHash { get; set; }
    public string? DecidePayloadHash { get; set; }
    public string? DecideCorrelationId { get; set; }

    /// <summary>An approved decision of this very content; a decision of other content covers nothing.</summary>
    internal bool IsApprovedFor(string contentSha256) =>
        Status == Approved && string.Equals(ContentSha256, contentSha256, StringComparison.Ordinal);
}

public sealed partial class FinanceDbContext
{
    /// <summary>The source kinds an open item opening batch records; the receivable an instrument re-opens is a normal event.</summary>
    internal static readonly IReadOnlyList<string> OpeningBatchSourceKinds =
    [
        FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemSourceKinds.OpeningPayableInvoice,
        FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemSourceKinds.OpeningCustomerOverpayment,
        FinanceOpenItemSourceKinds.OpeningSupplierAdvance, FinanceOpenItemSourceKinds.OpeningSupplierOverpayment,
        FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
    ];

    internal const string OpeningBatchSourceKindList =
        "'" + FinanceOpenItemSourceKinds.OpeningReceivableInvoice + "', '" + FinanceOpenItemSourceKinds.OpeningPayableInvoice + "', '"
        + FinanceOpenItemSourceKinds.OpeningCustomerAdvance + "', '" + FinanceOpenItemSourceKinds.OpeningCustomerOverpayment + "', '"
        + FinanceOpenItemSourceKinds.OpeningSupplierAdvance + "', '" + FinanceOpenItemSourceKinds.OpeningSupplierOverpayment + "', '"
        + FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable + "'";

    /// <summary>Both dates on every opening batch item (the ledger day never before the cut-off), neither on any other item.</summary>
    internal const string OpenItemLedgerDayCheck =
        "([SourceKind] IN (" + OpeningBatchSourceKindList + ") AND [LedgerOn] IS NOT NULL AND [OpeningCutoffOn] IS NOT NULL "
        + "AND [OpeningCutoffOn] > '0001-01-01' AND [LedgerOn] >= [OpeningCutoffOn]) OR "
        + "([SourceKind] NOT IN (" + OpeningBatchSourceKindList + ") AND [LedgerOn] IS NULL AND [OpeningCutoffOn] IS NULL)";

    /// <summary>An opening batch line taken out by the approver carries its reason, person and instant, or none of them.</summary>
    internal const string OpeningLineExclusionCheck =
        "([ExcludedReason] IS NULL AND [ExcludedBy] IS NULL AND [ExcludedAtUtc] IS NULL) OR ([Released] = 1 "
        + "AND [ExcludedReason] IS NOT NULL AND LEN(LTRIM(RTRIM([ExcludedReason]))) > 0 AND [ExcludedBy] IS NOT NULL "
        + "AND LEN([ExcludedBy]) > 0 AND [ExcludedAtUtc] IS NOT NULL)";

    internal const string OpeningLateLedgerStateCheck =
        "[BatchKind] IN (1, 2) AND [LineNumber] >= 1 AND [Sequence] >= 1 AND [Version] >= 1 AND [BatchVersion] >= 1 AND [NotInOpening] = 1 AND [LedgerOn] > '0001-01-01' "
        + "AND [AppliedLastDay] > '0001-01-01' AND [AppliedLastDayVersion] >= 0 AND "
        + "(([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [DecideKeyHash] IS NULL "
        + "AND [DecidePayloadHash] IS NULL AND [DecideCorrelationId] IS NULL) OR "
        + "([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [ProposedBy] "
        + "AND [DecidedBy] <> [BatchPreparedBy] "
        + "AND [DecideKeyHash] IS NOT NULL AND [DecidePayloadHash] IS NOT NULL AND [DecideCorrelationId] IS NOT NULL "
        + "AND ([Status] = 2 OR [DecisionReason] IS NOT NULL)))";

    internal const string OpeningLateLedgerTextCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([ProposedBy]) > 0 "
        + "AND LEN([BatchPreparedBy]) > 0 AND LEN([ContentSha256]) = 64 "
        + "AND LEN([ProposeKeyHash]) = 64 AND LEN([ProposePayloadHash]) = 64 AND LEN([ProposeCorrelationId]) > 0 "
        + "AND ([DecisionReason] IS NULL OR LEN(LTRIM(RTRIM([DecisionReason]))) > 0) "
        + "AND ([DecideKeyHash] IS NULL OR LEN([DecideKeyHash]) = 64) AND ([DecidePayloadHash] IS NULL OR LEN([DecidePayloadHash]) = 64)";

    internal const string OpeningLateLedgerProposeKeyIndex = "UX_OpeningLateLedgerDecisions_ProposeKey";
    internal const string OpeningLateLedgerDecideKeyIndex = "UX_OpeningLateLedgerDecisions_DecideKey";
    internal const string OpeningLateLedgerOpenProposalIndex = "UX_OpeningLateLedgerDecisions_OpenProposal";

    internal DbSet<FinanceOpeningLateLedgerDecisionRow> OpeningLateLedgerDecisions => Set<FinanceOpeningLateLedgerDecisionRow>();

    private void ConfigureOpeningLateLedger(ModelBuilder model)
    {
        var decision = model.Entity<FinanceOpeningLateLedgerDecisionRow>();
        decision.ToTable("OpeningLateLedgerDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningLateLedgerDecisions_State", OpeningLateLedgerStateCheck);
            table.HasCheckConstraint("CK_OpeningLateLedgerDecisions_Text", OpeningLateLedgerTextCheck);
        });
        decision.HasKey(x => new { x.CompanyId, x.Id });
        decision.Property(x => x.Id).ValueGeneratedNever();
        decision.Property(x => x.LedgerOn).HasColumnType("date");
        decision.Property(x => x.AppliedLastDay).HasColumnType("date");
        decision.Property(x => x.Reason).HasMaxLength(FinanceOpeningLateLedgerFormatV1.ReasonMaximumLength).IsRequired();
        decision.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        decision.Property(x => x.BatchPreparedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        decision.Property(x => x.ContentSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        decision.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        decision.Property(x => x.DecisionReason).HasMaxLength(FinanceOpeningLateLedgerFormatV1.ReasonMaximumLength);
        decision.Property(x => x.Version).IsConcurrencyToken();
        decision.Property(x => x.ProposeKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        decision.Property(x => x.ProposePayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        decision.Property(x => x.ProposeCorrelationId).HasMaxLength(128).IsRequired();
        decision.Property(x => x.DecideKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        decision.Property(x => x.DecidePayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        decision.Property(x => x.DecideCorrelationId).HasMaxLength(128);
        decision.HasIndex(x => new { x.CompanyId, x.BatchKind, x.BatchId, x.LineNumber, x.Sequence }).IsUnique();
        decision.HasIndex(x => new { x.CompanyId, x.BatchKind, x.BatchId, x.LineNumber }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName(OpeningLateLedgerOpenProposalIndex);
        decision.HasIndex(x => new { x.CompanyId, x.ProposeKeyHash }).IsUnique().HasDatabaseName(OpeningLateLedgerProposeKeyIndex);
        decision.HasIndex(x => new { x.CompanyId, x.DecideKeyHash }).IsUnique().HasFilter("[DecideKeyHash] IS NOT NULL")
            .HasDatabaseName(OpeningLateLedgerDecideKeyIndex);
        decision.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
