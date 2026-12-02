using System.Globalization;
using GoymenERP.BuildingBlocks.Banking;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceBankStatementImportRow> BankStatementImports => Set<FinanceBankStatementImportRow>();
    internal DbSet<FinanceBankStatementLineRow> BankStatementLines => Set<FinanceBankStatementLineRow>();
    internal DbSet<FinanceBankStatementCommandRow> BankStatementCommands => Set<FinanceBankStatementCommandRow>();
    internal DbSet<FinanceBankStatementMatchRow> BankStatementMatches => Set<FinanceBankStatementMatchRow>();
    internal DbSet<FinanceBankStatementMatchReversalRow> BankStatementMatchReversals => Set<FinanceBankStatementMatchReversalRow>();

    internal const string BankStatementMatchCheck = "[Id] <> " + EmptyGuid + " AND [ImportId] <> " + EmptyGuid
        + " AND [LineId] <> " + EmptyGuid + " AND [BankAccountId] <> " + EmptyGuid + " AND [RecordId] <> " + EmptyGuid
        + " AND [CandidateKind] IN (1,2,3,4) AND [CounterpartyCheck] IN (1,2) AND LEN([ConfirmedBy]) > 0 "
        + "AND (([ReversalId] IS NULL AND [Version] = 1) OR ([ReversalId] IS NOT NULL AND [ReversalId] <> " + EmptyGuid
        + " AND [Version] = 2))";

    internal const string BankStatementMatchReversalCheck = "[Id] <> " + EmptyGuid + " AND [MatchId] <> " + EmptyGuid
        + " AND LEN([Reason]) > 0 AND LEN([ReversedBy]) > 0";

    private const string EmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    internal const string BankStatementImportIdentityCheck = "[Id] <> " + EmptyGuid + " AND [CompanyId] <> " + EmptyGuid
        + " AND [BankAccountId] <> " + EmptyGuid + " AND [Version] >= 1 AND [Format] IN (1,2,3) AND [State] IN (1,2) "
        + "AND LEN([ReservedBy]) > 0 AND (([Format] = 1 AND [BankKey] IS NOT NULL AND LEN([BankKey]) > 0) "
        + "OR ([Format] <> 1 AND [BankKey] IS NULL))";

    internal const string BankStatementImportStateCheck = "([State] = 1 AND [DocumentId] IS NULL AND [DocumentVersion] IS NULL "
        + "AND [DocumentSha256] IS NULL AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL "
        + "AND [LineCount] = 0 AND [DuplicateLineCount] = 0 AND [FirstTransactionOn] IS NULL AND [LastTransactionOn] IS NULL "
        + "AND [ParsedBy] IS NULL AND [ParsedAtUtc] IS NULL) "
        + "OR ([State] = 2 AND [DocumentId] IS NOT NULL AND [DocumentId] <> " + EmptyGuid
        + " AND [DocumentVersion] IS NOT NULL AND [DocumentVersion] >= 1 "
        + "AND [DocumentSha256] IS NOT NULL AND LEN([DocumentSha256]) = 64 AND [LineCount] >= 0 AND [DuplicateLineCount] >= 0 "
        + "AND [LineCount] + [DuplicateLineCount] >= 1 AND [FirstTransactionOn] IS NOT NULL "
        + "AND [LastTransactionOn] IS NOT NULL AND [LastTransactionOn] >= [FirstTransactionOn] "
        + "AND [ParsedBy] IS NOT NULL AND LEN([ParsedBy]) > 0 AND [ParsedAtUtc] IS NOT NULL "
        + "AND (([Format] = 1 AND [CsvMappingProfileId] IS NOT NULL "
        + "AND [CsvMappingProfileVersion] IS NOT NULL AND [CsvMappingProfileVersion] >= 1) "
        + "OR ([Format] <> 1 AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL)))";

    internal static readonly string BankStatementLineCheck = "[Id] <> " + EmptyGuid + " AND [ImportId] <> " + EmptyGuid
        + " AND [BankAccountId] <> " + EmptyGuid + " AND [LineNumber] >= 0 AND [Occurrence] >= 1 AND LEN([Fingerprint]) = 64 "
        + "AND [Direction] IN (1,2) AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' "
        + "AND LEN([Description]) > 0 AND ([CounterpartyIban] IS NULL OR ("
        + "[CounterpartyIban] NOT LIKE '%[^A-Z0-9]%' AND SUBSTRING([CounterpartyIban], 3, 2) NOT LIKE '%[^0-9]%' AND ("
        + string.Join(" OR ", IbanRegistryV1.Lengths.OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => "(LEFT([CounterpartyIban], 2) = '" + x.Key + "' AND LEN([CounterpartyIban]) = "
                + x.Value.ToString(CultureInfo.InvariantCulture) + ")"))
        + ") AND (LEFT([CounterpartyIban], 2) <> 'TR' OR SUBSTRING([CounterpartyIban], 3, 24) NOT LIKE '%[^0-9]%')))";

    private void ConfigureBankStatements(ModelBuilder model)
    {
        var import = model.Entity<FinanceBankStatementImportRow>();
        import.ToTable("BankStatementImports", Schema, table =>
        {
            table.HasCheckConstraint("CK_BankStatementImports_Identity", BankStatementImportIdentityCheck);
            table.HasCheckConstraint("CK_BankStatementImports_State", BankStatementImportStateCheck);
        });
        import.HasKey(x => new { x.CompanyId, x.Id });
        import.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        import.Property(x => x.Version).IsConcurrencyToken();
        import.Property(x => x.BankKey).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation);
        import.Property(x => x.DocumentSha256).HasMaxLength(64).IsUnicode(false);
        import.Property(x => x.FirstTransactionOn).HasColumnType("date");
        import.Property(x => x.LastTransactionOn).HasColumnType("date");
        import.Property(x => x.ReservedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        import.Property(x => x.ParsedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        import.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.ReservedAtUtc });
        import.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.DocumentSha256 });
        import.HasOne<BankAccountRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var line = model.Entity<FinanceBankStatementLineRow>();
        line.ToTable("BankStatementLines", Schema, table =>
            table.HasCheckConstraint("CK_BankStatementLines_Content", BankStatementLineCheck));
        line.HasKey(x => new { x.CompanyId, x.Id });
        line.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        line.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.TransactionOn).HasColumnType("date");
        line.Property(x => x.ValueOn).HasColumnType("date");
        line.Property(x => x.AmountText).HasColumnType("varchar(max)");
        line.Property(x => x.BalanceText).HasColumnType("varchar(max)");
        line.Property(x => x.CurrencyText).HasMaxLength(3).IsUnicode(false);
        line.Property(x => x.Reference).HasMaxLength(128);
        line.Property(x => x.Description).HasMaxLength(1000);
        line.Property(x => x.CounterpartyIban).HasMaxLength(IbanRegistryV1.MaximumLength).IsUnicode(false).UseCollation(IdentityCollation);
        line.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.Fingerprint, x.Occurrence }).IsUnique();
        line.HasIndex(x => new { x.CompanyId, x.ImportId, x.LineNumber });
        line.HasOne<FinanceBankStatementImportRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportId })
            .OnDelete(DeleteBehavior.Restrict);

        var match = model.Entity<FinanceBankStatementMatchRow>();
        match.ToTable("BankStatementMatches", Schema, table =>
            table.HasCheckConstraint("CK_BankStatementMatches_Content", BankStatementMatchCheck));
        match.HasKey(x => new { x.CompanyId, x.Id });
        match.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        match.Property(x => x.Version).IsConcurrencyToken();
        match.Property(x => x.ConfirmedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        match.HasIndex(x => new { x.CompanyId, x.LineId }).IsUnique().HasFilter("[ReversalId] IS NULL")
            .HasDatabaseName("UX_BankStatementMatches_ActiveLine");
        match.HasIndex(x => new { x.CompanyId, x.CandidateKind, x.RecordId }).IsUnique().HasFilter("[ReversalId] IS NULL AND [CandidateKind] <> 4")
            .HasDatabaseName("UX_BankStatementMatches_ActiveRecord");
        // A transfer has one native bank-account leg on each side. Other movements still have one active match globally.
        match.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.RecordId }).IsUnique()
            .HasFilter("[ReversalId] IS NULL AND [CandidateKind] = 4")
            .HasDatabaseName("UX_BankStatementMatches_ActiveTransferLeg");
        match.HasIndex(x => new { x.CompanyId, x.ImportId });
        match.HasOne<FinanceBankStatementLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        match.HasOne<FinanceBankStatementImportRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportId })
            .OnDelete(DeleteBehavior.Restrict);

        var reversal = model.Entity<FinanceBankStatementMatchReversalRow>();
        reversal.ToTable("BankStatementMatchReversals", Schema, table =>
            table.HasCheckConstraint("CK_BankStatementMatchReversals_Content", BankStatementMatchReversalCheck));
        reversal.HasKey(x => new { x.CompanyId, x.Id });
        reversal.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        reversal.Property(x => x.Reason).HasMaxLength(1000);
        reversal.Property(x => x.ReversedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        reversal.HasIndex(x => new { x.CompanyId, x.MatchId }).IsUnique();
        reversal.HasOne<FinanceBankStatementMatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.MatchId })
            .OnDelete(DeleteBehavior.Restrict);

        var command = model.Entity<FinanceBankStatementCommandRow>();
        command.ToTable("BankStatementCommands", Schema, table =>
            table.HasCheckConstraint("CK_BankStatementCommands_Evidence", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND [ImportId] <> " + EmptyGuid + " AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.KeyHash });
        command.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false);
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
    }
}
