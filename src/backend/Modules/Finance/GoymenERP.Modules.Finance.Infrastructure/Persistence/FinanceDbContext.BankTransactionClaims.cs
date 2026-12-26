using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>Permanent identity reservation, not another bank movement or ledger. Reversal never releases it.</summary>
internal sealed class FinanceBankTransactionClaimRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BankAccountId { get; set; }
    public required string IdentityHash { get; set; }
    public int SourceKind { get; set; }
    public Guid SourceId { get; set; }
    public Guid CurrencyId { get; set; }
    public required string AmountText { get; set; }
    public DateOnly TransactionOn { get; set; }
    public int Direction { get; set; }
    public Guid EvidenceId { get; set; }
    public required string EvidenceVersion { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceBankTransactionClaimRow> BankTransactionClaims => Set<FinanceBankTransactionClaimRow>();

    /// <summary>
    /// The claim's direction and source kind (<see cref="GoymenERP.Modules.Finance.Contracts.FinanceBankSourceV1"/>);
    /// P2-f1b (<c>AddGivenInstruments</c>) widened the kinds with 7, the given instrument's payment.
    /// </summary>
    internal const string BankTransactionClaimFactsCheck =
        "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6,7,8) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0";

    private void ConfigureBankTransactionClaims(ModelBuilder model)
    {
        var claim = model.Entity<FinanceBankTransactionClaimRow>();
        claim.ToTable("BankTransactionClaims", Schema, table =>
        {
            table.HasCheckConstraint("CK_BankTransactionClaims_Identity", "LEN([IdentityHash]) = 64 AND [IdentityHash] NOT LIKE '%[^0-9A-F]%'");
            table.HasCheckConstraint("CK_BankTransactionClaims_Facts", BankTransactionClaimFactsCheck);
            table.HasCheckConstraint("CK_BankTransactionClaims_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
        });
        claim.HasKey(x => new { x.CompanyId, x.BankAccountId, x.IdentityHash });
        claim.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId, x.BankAccountId }).IsUnique();
        claim.Property(x => x.IdentityHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        claim.Property(x => x.AmountText).HasMaxLength(128).IsUnicode(false);
        claim.Property(x => x.EvidenceVersion).HasMaxLength(128).UseCollation(IdentityCollation);
        claim.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        claim.HasOne<BankAccountRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }

    private void GuardBankTransactionClaims()
    {
        if (ChangeTracker.Entries<FinanceBankTransactionClaimRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Doğrulanmış banka hareketi kimliği değişmez veya serbest bırakılamaz.");
    }
    internal bool MatchesBankClaimCompany(Guid companyId) => companyContext.IsResolved && companyContext.CompanyId == companyId;
}
