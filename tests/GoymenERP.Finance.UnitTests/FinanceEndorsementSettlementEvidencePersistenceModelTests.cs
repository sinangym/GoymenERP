using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D276: the settlement evidence columns are nullable on the movement (earlier settlements stay unverified), checked by the
/// DbContext constants, the reuse index is filtered and unique per company, the review table is company-bound; the migration is
/// pure DDL up and its Down refuses (THROW 52734) first, with exactly one SQL step.
/// </summary>
public sealed class FinanceEndorsementSettlementEvidencePersistenceModelTests
{
    [Fact]
    public void The_settlement_evidence_model_matches_its_constants_and_the_migration_Down_is_one_THROW_52734_guard_first()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model;
        var movement = model.FindEntityType(typeof(CustomerInstrumentMovementRow))!;
        foreach (var name in new[] { "EvidenceKind", "EvidenceReference", "EvidenceReferenceKey", "EvidenceDocumentOn", "EvidenceDescription" })
        {
            Assert.True(movement.FindProperty(name)!.IsNullable, name);
        }

        Assert.Equal(FinanceDbContext.CustomerInstrumentMovementEvidenceCheck,
            Assert.Single(movement.GetCheckConstraints(), x => x.Name == "CK_CustomerInstrumentMovements_Evidence").Sql);
        Assert.Equal(FinanceDbContext.CustomerInstrumentMovementRevocationEndorseeCheck,
            Assert.Single(movement.GetCheckConstraints(), x => x.Name == "CK_CustomerInstrumentMovements_Endorsee").Sql);
        var reuse = Assert.Single(movement.GetIndexes(), x => x.GetDatabaseName() == "UX_CustomerInstrumentMovements_Evidence");
        Assert.True(reuse.IsUnique);
        Assert.Equal(["CompanyId", "EvidenceReferenceKey"], reuse.Properties.Select(x => x.Name));
        Assert.Equal(FinanceDbContext.CustomerInstrumentMovementEvidenceFilter, reuse.GetFilter());
        Assert.Equal(FinanceDbContext.IdentityCollation, movement.FindProperty("EvidenceReferenceKey")!.GetCollation());

        var review = model.FindEntityType(typeof(CustomerInstrumentSettlementReviewRow))!;
        Assert.Equal("finance", review.GetSchema());
        Assert.NotEmpty(review.GetDeclaredQueryFilters());
        Assert.Equal(FinanceDbContext.CustomerInstrumentSettlementReviewAmountCheck,
            Assert.Single(review.GetCheckConstraints(), x => x.Name == "CK_CustomerInstrumentSettlementReviews_Amount").Sql);
        Assert.Equal(FinanceDbContext.CustomerInstrumentSettlementReviewStatusCheck,
            Assert.Single(review.GetCheckConstraints(), x => x.Name == "CK_CustomerInstrumentSettlementReviews_Status").Sql);
        Assert.True(Assert.Single(review.GetIndexes(),
            x => x.GetDatabaseName() == "UX_CustomerInstrumentSettlementReviews_Instrument").IsUnique);

        var migration = new AddEndorsementSettlementEvidence();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>(), column => Assert.True(column.IsNullable));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52734", guard);
        Assert.Contains("[CustomerInstrumentSettlementReviews]", guard);
        Assert.Contains("[EvidenceReferenceKey] IS NOT NULL", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        // The Down restores the earlier endorsee rule text (the one the P2-f1a migration wrote).
        Assert.Equal(FinanceDbContext.CustomerInstrumentMovementEndorseeCheck,
            migration.DownOperations.OfType<AddCheckConstraintOperation>().Single().Sql);
    }
}
