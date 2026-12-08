using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

// The terminal-refusal race made deterministic: the winner runs to commit after the loser's replay lookup found nothing and
// before the loser reads the approval, so the loser always reaches the refusal path and its refusal attempt meets the winner's
// key. A same-key loser replays the winner's stored answer; a loser with its own key keeps its recorded refusal.
public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_same_key_loser_of_the_terminal_refusal_race_replays_the_winner_and_another_key_keeps_its_refusal()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            AiKnowledgeApprovalResponseV1? winner = null;
            var sameKey = new WinnerBeforeFirstApprovalRead(async () => winner = await Service(connectionString)
                .ApproveAsync(new("decision-index", PackageSha), new("terminal-race-1", "corr-winner", null)));
            var loser = await Service(connectionString, sameKey)
                .ApproveAsync(new("decision-index", PackageSha), new("terminal-race-1", "corr-loser", null));
            Assert.True(sameKey.Fired);
            Assert.NotNull(winner);
            Assert.False(winner.IsReplay);
            Assert.True(loser.IsReplay);
            Assert.Equal(winner.Approval.Id, loser.Approval.Id);
            Assert.Equal("corr-winner", loser.OriginalCorrelationId);
            Assert.Equal(1, await ApprovalCountAsync(connectionString, TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "CommandAttempts", TestCompanyIds.CompanyA));

            var otherKey = new WinnerBeforeFirstApprovalRead(() => Service(connectionString)
                .ApproveAsync(new("release-knowledge", PackageSha), new("terminal-race-2", "corr-other-winner", null)));
            var refused = await Assert.ThrowsAsync<AiKnowledgeException>(() => Service(connectionString, otherKey)
                .ApproveAsync(new("release-knowledge", PackageSha), new("terminal-race-3", "corr-other-loser", null)));
            Assert.True(otherKey.Fired);
            Assert.Equal(409, refused.Status);
            Assert.Equal(AiKnowledgeProblemCodesV1.AlreadyApproved, refused.Code);
            Assert.False(refused.IsReplay);
            // The refusal of another key is durable: asking again with that key replays the same refusal.
            var replayedRefusal = await Assert.ThrowsAsync<AiKnowledgeException>(() => Service(connectionString)
                .ApproveAsync(new("release-knowledge", PackageSha), new("terminal-race-3", "corr-other-again", null)));
            Assert.Equal(409, replayedRefusal.Status);
            Assert.Equal(AiKnowledgeProblemCodesV1.AlreadyApproved, replayedRefusal.Code);
            Assert.True(replayedRefusal.IsReplay);
            Assert.Equal("corr-other-loser", replayedRefusal.OriginalCorrelationId);
            Assert.Equal(2, await ApprovalCountAsync(connectionString, TestCompanyIds.CompanyA));
            Assert.Equal(3, await CountAsync(connectionString, "CommandAttempts", TestCompanyIds.CompanyA));

            AiKnowledgeApprovalResponseV1? withdrawn = null;
            var withdrawRace = new WinnerBeforeFirstApprovalRead(async () => withdrawn = await Service(connectionString)
                .WithdrawAsync(winner.Approval.Id, new("1", "SENTETIK withdraw race"), new("terminal-race-4", "corr-withdraw-winner", null)));
            var withdrawLoser = await Service(connectionString, withdrawRace)
                .WithdrawAsync(winner.Approval.Id, new("1", "SENTETIK withdraw race"), new("terminal-race-4", "corr-withdraw-loser", null));
            Assert.True(withdrawRace.Fired);
            Assert.NotNull(withdrawn);
            Assert.False(withdrawn.IsReplay);
            Assert.True(withdrawLoser.IsReplay);
            Assert.Equal(winner.Approval.Id, withdrawLoser.Approval.Id);
            Assert.Equal(withdrawn.Approval, withdrawLoser.Approval);
            Assert.Equal("corr-withdraw-winner", withdrawLoser.OriginalCorrelationId);
            Assert.Equal(4, await CountAsync(connectionString, "CommandAttempts", TestCompanyIds.CompanyA));
            Assert.Equal("0", await ScalarAsync(connectionString,
                "SELECT COUNT(*) FROM [aiknowledge].[CommandAttempts] WHERE [CorrelationId] IN ('corr-loser', 'corr-withdraw-loser')"));
        });
    }

    private static AiKnowledgeApprovalServiceV1 Service(string connectionString, IInterceptor interceptor)
    {
        var company = new CompanyContext();
        company.Set(TestCompanyIds.CompanyA);
        var database = new AiKnowledgeDbContext(new DbContextOptionsBuilder<AiKnowledgeDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AiKnowledgeDbContext.Schema))
            .AddInterceptors(interceptor).Options, company);
        return new AiKnowledgeApprovalServiceV1(database, company, new SqlUser(), new SqlAuthority(), new SqlCatalog(), new SqlAudit(),
            new SqlCorrelation(), TimeProvider.System);
    }

    /// <summary>Runs the winner to commit once, just before the loser's first read of the approvals table.</summary>
    private sealed class WinnerBeforeFirstApprovalRead(Func<Task> winner) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Fired && command.CommandText.Contains("[PackageApprovals]", StringComparison.Ordinal))
            {
                Fired = true;
                await winner();
            }

            return result;
        }
    }
}
