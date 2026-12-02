using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiDocumentAnswerReceiptModelTests
{
    [Fact]
    public void Document_receipt_model_preserves_existing_identity_and_retention_with_explicit_nullable_model_metadata()
    {
        using var db = new AiKnowledgeDbContext(new DbContextOptionsBuilder<AiKnowledgeDbContext>()
            .UseSqlServer("Server=unused;Database=unused").Options, new CompanyContext());
        var receipt = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AiAnswerReceiptRow))!;
        Assert.True(receipt.FindProperty(nameof(AiAnswerReceiptRow.ModelDeployment))!.IsNullable);
        Assert.False(receipt.FindProperty(nameof(AiAnswerReceiptRow.PolicyVersion))!.IsNullable);
        Assert.Equal(AiKnowledgeDbContext.AnswerReceiptCheck, Assert.Single(receipt.GetCheckConstraints()).Sql);
        Assert.Contains("'Panel','Document'", AiKnowledgeDbContext.AnswerReceiptCheck);
        Assert.Contains("[ModelDeployment] IS NOT NULL OR [Feature] = 'Document'", AiKnowledgeDbContext.AnswerReceiptCheck);
        Assert.Contains("DATEADD(day,90,[CreatedAtUtc])", AiKnowledgeDbContext.AnswerReceiptCheck);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Single(db.Database.GetMigrations(), x => x.EndsWith("_AddDocumentAnswerReceiptEvidence", StringComparison.Ordinal));
        var migration = new AddDocumentAnswerReceiptEvidence();
        Assert.DoesNotContain(migration.UpOperations, x => x is SqlOperation);
        Assert.Contains(migration.UpOperations.OfType<AlterColumnOperation>(), x => x.Name == "ModelDeployment" && x.IsNullable);
        Assert.Contains("THROW 52314", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains(migration.DownOperations.OfType<AlterColumnOperation>(), x => x.Name == "ModelDeployment" && !x.IsNullable);
    }
}
