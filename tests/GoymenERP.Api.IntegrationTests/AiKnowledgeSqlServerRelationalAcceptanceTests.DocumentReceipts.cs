using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    // Actual SQL owners/constraints. Receipt inputs are explicit synthetic final-answer evidence,
    // not proof that an OCR engine/model or the document-draft HTTP pipeline ran.
    [SqlServerFact]
    public async Task Document_receipt_Down_preserves_Panel_rows_and_refuses_52314_before_changing_document_evidence()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Db(connection, TestCompanyIds.CompanyA);
            var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            var migration = Assert.Single(migrations, x => x.EndsWith("_AddDocumentAnswerReceiptEvidence", StringComparison.Ordinal));
            var index = Array.IndexOf(migrations, migration); Assert.True(index > 0);
            var previous = migrations[index - 1]; var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(previous); await migrator.MigrateAsync();
            var panel = AnswerReceipt();
            Assert.True(await AnswerStore(db, panel.CompanyId).TryAddAsync(panel, AnswerIdentity(panel), _ => Task.CompletedTask));
            await migrator.MigrateAsync(previous); await migrator.MigrateAsync();
            Assert.Equal(panel, await AnswerStore(db, panel.CompanyId).GetOwnAsync(panel.CompanyId, panel.AnswerId,
                Approver.ToString("D"), _ => Task.CompletedTask));
            var document = AnswerReceipt() with { Feature = "Document", ModelDeployment = null };
            Assert.True(await AnswerStore(db, document.CompanyId).TryAddAsync(document, AnswerIdentity(document), _ => Task.CompletedTask));
            var failure = Sql(await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync(previous)));
            Assert.Equal(52314, failure.Number);
            await using var restarted = Db(connection, document.CompanyId);
            Assert.Equal(document, await AnswerStore(restarted, document.CompanyId).GetOwnAsync(document.CompanyId, document.AnswerId,
                Approver.ToString("D"), _ => Task.CompletedTask));
            Assert.Equal(2, await restarted.AnswerReceipts.CountAsync());
            Assert.Equal(2, await restarted.AnswerReceiptIdentities.CountAsync());
        });
    }

    [SqlServerFact]
    public async Task Document_receipt_and_feedback_restart_keep_native_feature_counts_separate_from_Panel()
    {
        await WithDatabaseAsync(async connection =>
        {
            var panel = AnswerReceipt();
            var document = AnswerReceipt() with { Feature = "Document", ModelDeployment = null };
            await using (var first = Db(connection, document.CompanyId))
            {
                var owner = AnswerStore(first, document.CompanyId);
                Assert.True(await owner.TryAddAsync(panel, AnswerIdentity(panel), _ => Task.CompletedTask));
                Assert.True(await owner.TryAddAsync(document, AnswerIdentity(document), _ => Task.CompletedTask));
            }
            await using var restarted = Db(connection, document.CompanyId);
            var now = AnswerAt.AddHours(2); var feedback = FeedbackStore(restarted, document.CompanyId, now);
            var command = FeedbackCommand(document);
            Assert.Equal(AiFeedbackWriteStatusV1.Recorded, (await feedback.AppendAsync(command, _ => Task.CompletedTask)).Status);
            Assert.Equal(AiFeedbackWriteStatusV1.Replayed, (await feedback.AppendAsync(command with { CorrelationId = "SENTETIK-document-retry" },
                _ => Task.CompletedTask)).Status);
            var counts = await feedback.GetMonthCountsAsync(document.CompanyId, Approver,
                new AiFeedbackCountWindowV1(AnswerAt.AddDays(-1), AnswerAt.AddDays(1), now), _ => Task.CompletedTask);
            Assert.Equal(2, counts.Count);
            var documentCount = Assert.Single(counts, x => x.Feature == "Document");
            Assert.Equal((1, 0, 0, 0, 0), (documentCount.Accepted, documentCount.Corrected, documentCount.Rejected, documentCount.Reverted, documentCount.Unreviewed));
            var panelCount = Assert.Single(counts, x => x.Feature == "Panel");
            Assert.Equal((0, 0, 0, 0, 1), (panelCount.Accepted, panelCount.Corrected, panelCount.Rejected, panelCount.Reverted, panelCount.Unreviewed));
            Assert.Single(await restarted.FeedbackEvents.ToArrayAsync());
        });
    }
}
