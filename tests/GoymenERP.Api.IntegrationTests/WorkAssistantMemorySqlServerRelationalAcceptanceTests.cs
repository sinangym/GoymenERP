using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.AssistantMemory;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// WP-C6 (AI-D30) real-SQL evidence for the assistant memory tables. Directory and authority are SENTETIK test doubles: this
// is storage, constraint, isolation and forward-fix evidence, not the production owner composition.
public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    private static readonly Guid MemoryOwner = Guid.Parse("b2000000-0000-4000-8000-0000000000c1");
    private static readonly Guid MemoryColleague = Guid.Parse("b2000000-0000-4000-8000-0000000000c2");
    private static readonly Guid MemoryOverseer = Guid.Parse("b2000000-0000-4000-8000-0000000000c3");

    [SqlServerFact]
    public async Task AssistantMemory_Down_allows_an_empty_store_and_refuses_with_52210_while_an_entry_exists()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var guard = Assert.IsType<SqlOperation>(new AddWorkAssistantMemory().DownOperations[0]).Sql;
            await ExecAsync(connectionString, guard);
            await MemoryService(connectionString, MemoryOwner, ErpPermissions.AiPanelUse)
                .CreateEntryAsync(new("preference", "SENTETIK tercih"), new("memory-down-1", "corr-memory-down", null));
            var refusal = await Assert.ThrowsAsync<SqlException>(() => ExecAsync(connectionString, guard));
            Assert.Equal(52210, refusal.Number);
            Assert.Equal(1, await CountAsync(connectionString, "AssistantMemoryEntries", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
        });
    }

    [SqlServerFact]
    public async Task AssistantMemory_entries_stay_with_their_owner_and_company_and_each_overseer_view_is_one_saved_row_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var created = await MemoryService(connectionString, MemoryOwner, ErpPermissions.AiPanelUse)
                .CreateEntryAsync(new("note", "SENTETIK hatirlatma"), new("memory-own-1", "corr-memory-own", null));

            Assert.Empty((await MemoryService(connectionString, MemoryColleague).ListMyEntriesAsync(true)).Items);
            Assert.Empty((await MemoryService(connectionString, MemoryColleague).ReadForCurrentActorAsync()).Items);
            Assert.Equal(404, (await Assert.ThrowsAsync<WorkCollaborationException>(() => MemoryService(connectionString, MemoryColleague)
                .DeleteEntryAsync(created.Entry.Id, new("1"), new("memory-own-2", "corr-memory-own-2", null)))).Status);
            await using (var other = Db(connectionString, TestCompanyIds.CompanyB))
            {
                Assert.Empty(await other.AssistantMemoryEntries.ToListAsync());
            }

            var view = await MemoryService(connectionString, MemoryOverseer, WorkPermissionManifestV1.AssistantMemoryOversee)
                .ViewUserMemoryAsync(MemoryOwner);
            Assert.Equal(new[] { created.Entry.Id }, view.Items.Select(item => item.Id));
            Assert.Equal(1, await CountAsync(connectionString, "AssistantMemoryOversightViews", TestCompanyIds.CompanyA));
            Assert.Equal(0, await CountAsync(connectionString, "InboxNotifications", TestCompanyIds.CompanyA));

            // A deletion recorded by anyone but the owner, and a closure without a reason, are refused by the table itself.
            var forged = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString,
                $"UPDATE [work].[AssistantMemoryEntries] SET [State] = 2, [Version] = 2, [EndedAtUtc] = SYSUTCDATETIME(), "
                + $"[EndedByUserId] = '{MemoryColleague}' WHERE [Id] = '{created.Entry.Id}';")));
            Assert.Equal(547, forged.Number);
            var reasonless = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString,
                $"UPDATE [work].[AssistantMemoryEntries] SET [State] = 3, [Version] = 2, [EndedAtUtc] = SYSUTCDATETIME(), "
                + $"[EndedByUserId] = '{MemoryOverseer}' WHERE [Id] = '{created.Entry.Id}';")));
            Assert.Equal(547, reasonless.Number);

            var closed = await MemoryService(connectionString, MemoryOverseer, WorkPermissionManifestV1.AssistantMemoryOversee)
                .CloseEntryAsync(created.Entry.Id, new("1", "SENTETIK close before owner deletion"), new("memory-close", "corr-memory-close", null));
            var deletionMetadata = new WorkCommandMetadataV1("memory-owner-delete", "corr-memory-owner-delete", null);
            var deleted = await MemoryService(connectionString, MemoryOwner)
                .DeleteEntryAsync(created.Entry.Id, new(closed.Entry.Version), deletionMetadata);
            var replay = await MemoryService(connectionString, MemoryOwner)
                .DeleteEntryAsync(created.Entry.Id, new(closed.Entry.Version), deletionMetadata);
            Assert.True(replay.IsReplay); Assert.Equal(deleted.Deletion, replay.Deletion);
            Assert.Equal(deleted.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Empty((await MemoryService(connectionString, MemoryOwner).ListMyEntriesAsync(true)).Items);
            Assert.Empty((await MemoryService(connectionString, MemoryOverseer, WorkPermissionManifestV1.AssistantMemoryOversee)
                .ViewUserMemoryAsync(MemoryOwner)).Items);
            await using var retainedDb = Db(connectionString, TestCompanyIds.CompanyA);
            var retained = Assert.Single(await retainedDb.AssistantMemoryEntries.ToArrayAsync());
            Assert.Equal((int)WorkAssistantMemoryStateV1.DeletedByOwner, retained.State);
            Assert.Equal(3L, retained.Version); Assert.Equal(MemoryOwner, retained.EndedByUserId);
            Assert.Equal(created.Entry.Body, retained.Body); Assert.Null(retained.CloseReason);
            Assert.Single(await retainedDb.CollaborationAttempts.Where(row => row.CommandName == WorkAssistantMemoryCommandsV1.DeleteEntry).ToArrayAsync());
        });
    }

    [SqlServerFact]
    public Task AssistantMemory_distinct_key_concurrent_creates_cannot_exceed_200_active_entries_in_real_SQL() =>
        MemoryQuotaRaceAsync(reactivateExpired: false);

    [SqlServerFact]
    public Task AssistantMemory_expired_revision_and_concurrent_create_share_the_200_entry_limit_in_real_SQL() =>
        MemoryQuotaRaceAsync(reactivateExpired: true);

    [SqlServerFact]
    public async Task AssistantMemory_failed_save_rolls_back_the_quota_reservation_and_receipt_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            await using (var seed = Db(connectionString, TestCompanyIds.CompanyA))
            {
                seed.AssistantMemoryEntries.AddRange(Enumerable.Range(1, 199)
                    .Select(_ => MemoryQuotaRow(MemoryOwner, DateTimeOffset.UtcNow.AddMinutes(-1))));
                await seed.SaveChangesAsync();
            }
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            await using var failedDb = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                .UseSqlServer(connectionString).AddInterceptors(new MemoryQuotaSaveFailure()).Options, company);
            var metadata = new WorkCommandMetadataV1("quota-rollback", "corr-quota-rollback", null);
            var failed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MemoryService(failedDb, MemoryOwner, ErpPermissions.AiPanelUse, 200)
                    .CreateEntryAsync(new("note", "SENTETIK rolled back"), metadata));
            Assert.Equal("SENTETIK save failure", failed.Message);
            Assert.Empty(failedDb.ChangeTracker.Entries());
            await using var retryDb = Db(connectionString, TestCompanyIds.CompanyA);
            var retry = await MemoryService(retryDb, MemoryOwner, ErpPermissions.AiPanelUse, 200)
                .CreateEntryAsync(new("note", "SENTETIK rolled back"), metadata);
            Assert.False(retry.IsReplay);
            Assert.Equal(200, await retryDb.AssistantMemoryEntries.CountAsync(row => row.OwnerUserId == MemoryOwner));
            Assert.Single(await retryDb.CollaborationAttempts.ToArrayAsync());
        });
    }

    [SqlServerFact]
    public async Task AssistantMemory_late_permission_revocation_rolls_back_close_and_receipt_before_native_commit()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var entry = MemoryQuotaRow(MemoryOwner, DateTimeOffset.UtcNow.AddMinutes(-1));
            await using (var seed = Db(connectionString, TestCompanyIds.CompanyA))
            {
                seed.AssistantMemoryEntries.Add(entry);
                await seed.SaveChangesAsync();
            }
            var authority = new MemoryAuthority(WorkPermissionManifestV1.AssistantMemoryOversee);
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            await using var closingDb = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                .UseSqlServer(connectionString).AddInterceptors(new MemoryAfterSaveRevoke(() => authority.Revoked = true)).Options, company);
            WorkAssistantMemoryEntryResponseV1? released = null;
            var error = await Assert.ThrowsAsync<WorkCollaborationException>(async () => released =
                await MemoryService(closingDb, MemoryOverseer, WorkPermissionManifestV1.AssistantMemoryOversee, 200, authority)
                    .CloseEntryAsync(entry.Id, new("1", "SENTETIK late revoke"), new("close-native-revoke", "corr-native-revoke", null)));
            Assert.Equal((403, "forbidden"), (error.Status, error.Code));
            Assert.Null(released);
            Assert.Empty(closingDb.ChangeTracker.Entries());
            await using var verify = Db(connectionString, TestCompanyIds.CompanyA);
            var unchanged = await verify.AssistantMemoryEntries.SingleAsync();
            Assert.Equal(((int)WorkAssistantMemoryStateV1.Active, 1L, entry.Body), (unchanged.State, unchanged.Version, unchanged.Body));
            Assert.Null(unchanged.EndedAtUtc);
            Assert.Null(unchanged.CloseReason);
            Assert.Empty(await verify.CollaborationAttempts.ToArrayAsync());
        });
    }

    private static async Task MemoryQuotaRaceAsync(bool reactivateExpired)
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var now = DateTimeOffset.UtcNow.AddMinutes(-1);
            var expiredId = Guid.NewGuid();
            await using (var seed = Db(connectionString, TestCompanyIds.CompanyA))
            {
                seed.AssistantMemoryEntries.AddRange(Enumerable.Range(1, 199).Select(_ => MemoryQuotaRow(MemoryOwner, now)));
                // Another owner at capacity must not consume this owner's quota.
                seed.AssistantMemoryEntries.AddRange(Enumerable.Range(1, 200).Select(_ => MemoryQuotaRow(MemoryColleague, now)));
                if (reactivateExpired)
                {
                    var expired = MemoryQuotaRow(MemoryOwner, now.AddDays(-60));
                    expired.Id = expiredId;
                    seed.AssistantMemoryEntries.Add(expired);
                }
                await seed.SaveChangesAsync();
            }
            await using (var otherCompany = Db(connectionString, TestCompanyIds.CompanyB))
            {
                var rows = Enumerable.Range(1, 200).Select(_ => MemoryQuotaRow(MemoryOwner, now)).ToArray();
                foreach (var row in rows) row.CompanyId = TestCompanyIds.CompanyB;
                otherCompany.AssistantMemoryEntries.AddRange(rows);
                await otherCompany.SaveChangesAsync();
            }

            var pause = new MemoryQuotaSavePause();
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            await using var firstDb = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
                .UseSqlServer(connectionString).AddInterceptors(pause).Options, company);
            await using var secondDb = Db(connectionString, TestCompanyIds.CompanyA);
            await secondDb.Database.OpenConnectionAsync();
            // A deterministic overlap: the first creator holds its quota reservation before
            // inserting. The second must block at that same owner range, never count 199 and insert.
            await secondDb.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 1000;");
            var firstService = MemoryService(firstDb, MemoryOwner, ErpPermissions.AiPanelUse, 200);
            var secondService = MemoryService(secondDb, MemoryOwner, ErpPermissions.AiPanelUse, 200);
            var firstTask = firstService.CreateEntryAsync(new("note", "SENTETIK contender one"), new("quota-first", "corr-quota-first", null));
            var secondMetadata = new WorkCommandMetadataV1("quota-second", "corr-quota-second", null);
            Task<WorkAssistantMemoryEntryResponseV1> SecondAsync(WorkCommandMetadataV1 metadata) => reactivateExpired
                ? secondService.ReviseEntryAsync(expiredId, new("1", "note", "SENTETIK reactivated"), metadata)
                : secondService.CreateEntryAsync(new("note", "SENTETIK contender two"), metadata);
            try
            {
                await pause.Ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
                var blocked = await Assert.ThrowsAsync<WorkCollaborationException>(() => SecondAsync(secondMetadata));
                Assert.Equal((409, WorkCollaborationProblemCodesV1.ConcurrentChange), (blocked.Status, blocked.Code));
            }
            finally { pause.Release.TrySetResult(); }
            var first = await firstTask;
            Assert.False(first.IsReplay);
            var limit = await Assert.ThrowsAsync<WorkCollaborationException>(() => SecondAsync(secondMetadata));
            Assert.Equal((409, WorkAssistantMemoryProblemCodesV1.LimitReached, false), (limit.Status, limit.Code, limit.IsReplay));
            var replay = await Assert.ThrowsAsync<WorkCollaborationException>(() => SecondAsync(secondMetadata));
            Assert.Equal((WorkAssistantMemoryProblemCodesV1.LimitReached, true, "corr-quota-second"),
                (replay.Code, replay.IsReplay, replay.OriginalCorrelationId));
            Assert.Equal(200, (await secondService.GetMyStatusAsync()).ActiveEntryCount);
            Assert.Equal(2, await secondDb.CollaborationAttempts.CountAsync());
            // The first successful key replays rather than being rejected by the full quota.
            var firstReplay = await MemoryService(secondDb, MemoryOwner, ErpPermissions.AiPanelUse, 200)
                .CreateEntryAsync(new("note", "SENTETIK contender one"), new("quota-first", "corr-retry", null));
            Assert.Equal((true, first.Entry.Id), (firstReplay.IsReplay, firstReplay.Entry.Id));
            if (reactivateExpired)
            {
                var expired = await secondDb.AssistantMemoryEntries.AsNoTracking().SingleAsync(row => row.Id == expiredId);
                Assert.Equal((1L, "SENTETIK quota seed"), (expired.Version, expired.Body));
                Assert.True(expired.ExpiresAtUtc < now);
                // Revising an already counted entry still works at capacity. Deleting it
                // frees one slot; the expired entry can then be reactivated with a fresh key.
                var active = await secondService.ReviseEntryAsync(first.Entry.Id, new("1", "note", "SENTETIK updated"),
                    new("quota-active-revise", "corr-quota-active-revise", null));
                await secondService.DeleteEntryAsync(active.Entry.Id, new(active.Entry.Version), new("quota-delete", "corr-quota-delete", null));
                var revived = await SecondAsync(new("quota-revive-fresh", "corr-quota-revive-fresh", null));
                Assert.Equal(("active", "2"), (revived.Entry.State, revived.Entry.Version));
                Assert.Equal(200, (await secondService.GetMyStatusAsync()).ActiveEntryCount);
            }
        });
    }

    private static WorkAssistantMemoryEntryRow MemoryQuotaRow(Guid owner, DateTimeOffset now) => new()
    {
        CompanyId = TestCompanyIds.CompanyA, Id = Guid.NewGuid(), OwnerUserId = owner, Kind = (int)WorkAssistantMemoryKindV1.Note,
        Body = "SENTETIK quota seed", State = (int)WorkAssistantMemoryStateV1.Active, Version = 1,
        CreatedAtUtc = now, UpdatedAtUtc = now, ExpiresAtUtc = now.AddDays(30), CorrelationId = "corr-quota-seed",
    };

    private sealed class MemoryAfterSaveRevoke(Action revoke) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            revoke();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class MemoryQuotaSaveFailure : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("SENTETIK save failure");
    }

    private sealed class MemoryQuotaSavePause : SaveChangesInterceptor
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Ready.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private static WorkAssistantMemoryServiceV1 MemoryService(string connectionString, Guid actor, string? permission = null)
    {
        var company = new CompanyContext();
        company.Set(TestCompanyIds.CompanyA);
        var database = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)).Options, company);
        return MemoryService(database, actor, permission, 5);
    }

    private static WorkAssistantMemoryServiceV1 MemoryService(WorkDbContext database, Guid actor, string? permission, int limit,
        IErpAuthorityRevalidationService? authority = null)
    {
        var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
        return new WorkAssistantMemoryServiceV1(database, company, new MemoryUser(actor), authority ?? new MemoryAuthority(permission), new MemoryPeople(),
            new CollaborationAudit(), new CollaborationCorrelation(), Options.Create(new WorkAssistantMemoryOptions
            {
                PilotEnabled = true, RetentionDays = 30, MaxEntriesPerUser = limit, InformationNoticeVersion = "SENTETIK-NOTICE-1",
            }), TimeProvider.System);
    }

    private sealed class MemoryUser(Guid actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([TestCompanyIds.CompanyA]);
        public bool CanAccessCompany(Guid companyId) => companyId == TestCompanyIds.CompanyA;
    }

    private sealed class MemoryAuthority(string? granted) : IErpAuthorityRevalidationService
    {
        public bool Revoked { get; set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(!Revoked && permission == granted && companyId == TestCompanyIds.CompanyA
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private sealed class MemoryPeople : IWorkPersonDirectoryV1
    {
        public Task<WorkPeopleAnswerV1> ResolveAsync(Guid companyId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkPeopleAnswerV1(WorkPersonOutcomeV1.Found, [], false));

        public Task<WorkPeopleAnswerV1> SearchAsync(Guid companyId, string? query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkPeopleAnswerV1(WorkPersonOutcomeV1.Found, [], false));

        public Task<WorkPersonOutcomeV1> IsActiveMemberAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId == TestCompanyIds.CompanyA && (userId == MemoryOwner || userId == MemoryColleague || userId == MemoryOverseer)
                ? WorkPersonOutcomeV1.Found : WorkPersonOutcomeV1.Denied);
    }
}
