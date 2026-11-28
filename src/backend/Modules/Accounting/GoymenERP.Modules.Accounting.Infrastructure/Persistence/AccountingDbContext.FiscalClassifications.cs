using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingFiscalClassificationRevisionRow> FiscalClassificationRevisions => Set<AccountingFiscalClassificationRevisionRow>();
    private void ConfigureFiscalClassifications(ModelBuilder builder)
    {
        var entity = builder.Entity<AccountingFiscalClassificationRevisionRow>();
        entity.ToTable("FiscalClassificationRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_FiscalClassificationRevisions_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [SourceLineId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
            table.HasCheckConstraint("CK_FiscalClassificationRevisions_Record", "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64");
        });
        entity.HasKey(x => new { x.CompanyId, x.SourceDocumentId, x.SourceLineId, x.Version });
        entity.Property(x => x.Version).ValueGeneratedNever();
        entity.Property(x => x.RecordHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.RecordJson).HasColumnType("nvarchar(max)");
        entity.HasOne<AccountingSourceDocumentAdmissionRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SourceDocumentId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
internal sealed class AccountingFiscalClassificationRevisionRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SourceDocumentId { get; set; }
    public Guid SourceLineId { get; set; }
    public long Version { get; set; }
    public string RecordJson { get; set; } = string.Empty;
    public string RecordHash { get; set; } = string.Empty;
}
