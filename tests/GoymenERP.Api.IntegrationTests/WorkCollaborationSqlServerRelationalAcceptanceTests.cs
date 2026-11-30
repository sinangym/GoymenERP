using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Collaboration;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

// W1-C real-SQL evidence for the collaboration tables. Owner answers (record access, directory, authority) are SENTETIK test
// doubles: this is storage, constraint, atomicity and forward-fix evidence, not the production owner composition.
public sealed partial class WorkOutboxDispatchSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CollaborationWriter = Guid.Parse("b1000000-0000-4000-8000-000000000001");
    private static readonly Guid CollaborationReader = Guid.Parse("b1000000-0000-4000-8000-000000000002");
    private static readonly Guid CollaborationRecord = Guid.Parse("b1000000-0000-4000-8000-0000000000aa");

    [SqlServerFact]
    public async Task Collaboration_note_assignment_and_completion_revalidate_after_SQL_save_and_final_transaction_release_without_duplicate_effects()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            foreach (var operation in new[] { "note", "assign", "complete" })
            foreach (var phase in new[] { "save", "commit", "dispose" })
            {
                var permission = operation == "note" ? WorkPermissionManifestV1.NotesWrite
                    : operation == "assign" ? WorkPermissionManifestV1.TasksAssign : WorkPermissionManifestV1.TasksComplete;
                Guid task = Guid.Empty;
                if (operation == "complete")
                    task = (await CollaborationService(connectionString, WorkPermissionManifestV1.TasksAssign).CreateTaskAsync(
                        new("SENTETIK kapanış görevi", null, CollaborationWriter, DateTimeOffset.Parse("2100-01-01T08:00:00Z"), null, null),
                        new("seed-" + Guid.NewGuid().ToString("N"), "seed-correlation", null))).Task.Id;
                var attemptsBefore = await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA);
                var notesBefore = await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA);
                var tasksBefore = await CountAsync(connectionString, "Tasks", TestCompanyIds.CompanyA);
                var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
                var boundary = new CollaborationFinalReleaseBoundary(phase) { Armed = true };
                var collector = new AuditEventCollector();
                var options = new DbContextOptionsBuilder<WorkDbContext>()
                    .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema))
                    .AddInterceptors(new AuditSaveChangesInterceptor(collector, company), new CollaborationFinalReleaseSaved(boundary), boundary)
                    .LogTo(_ => boundary.Disposed(), [RelationalEventId.TransactionDisposed]);
                await using var database = new WorkDbContext(options.Options, company);
                var service = new WorkCollaborationServiceV1(database, company, new CollaborationUser(),
                    new CollaborationFinalReleaseAuthority(permission, boundary), new CollaborationRecords(), new CollaborationPeople(), collector,
                    new CollaborationCorrelation(), TimeProvider.System);
                var metadata = new WorkCommandMetadataV1("release-" + Guid.NewGuid().ToString("N"), "corr-" + Guid.NewGuid().ToString("N"), null);
                async Task<bool> Invoke()
                {
                    if (operation == "note") return (await service.AddNoteAsync("sales-order-draft", CollaborationRecord, new("SENTETIK güvenli not", null, null), metadata)).IsReplay;
                    if (operation == "assign") return (await service.CreateTaskAsync(new("SENTETIK görev", null, CollaborationWriter,
                        DateTimeOffset.Parse("2100-01-01T08:00:00Z"), null, null), metadata)).IsReplay;
                    return (await service.CompleteTaskAsync(task, new("1"), metadata)).IsReplay;
                }
                Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() => Invoke())).Status);
                Assert.True(boundary.Lost); Assert.Null(database.Database.CurrentTransaction);
                var committed = phase == "save" ? 0 : 1;
                Assert.Equal(attemptsBefore + committed, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
                Assert.Equal(notesBefore + (operation == "note" ? committed : 0), await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA));
                Assert.Equal(tasksBefore + (operation == "assign" ? committed : 0), await CountAsync(connectionString, "Tasks", TestCompanyIds.CompanyA));
                Assert.Equal(committed, await CollaborationAuditCountAsync(connectionString, metadata.CorrelationId));
                if (operation == "complete")
                {
                    await using var read = Db(connectionString, TestCompanyIds.CompanyA);
                    Assert.Equal(1L + committed, (await read.Tasks.SingleAsync(x => x.Id == task)).Version);
                }
                boundary.Armed = false; boundary.Lost = false;
                Assert.Equal(phase != "save", await Invoke());
                Assert.True(await Invoke());
                Assert.Equal(attemptsBefore + 1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
                Assert.Equal(notesBefore + (operation == "note" ? 1 : 0), await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA));
                Assert.Equal(tasksBefore + (operation == "assign" ? 1 : 0), await CountAsync(connectionString, "Tasks", TestCompanyIds.CompanyA));
                Assert.Equal(1, await CollaborationAuditCountAsync(connectionString, metadata.CorrelationId));
                await using var receipt = Db(connectionString, TestCompanyIds.CompanyA);
                Assert.Equal(operation == "complete" ? 200 : 201, (await receipt.CollaborationAttempts.SingleAsync(x => x.CorrelationId == metadata.CorrelationId)).Status);
            }
        });
    }

    private sealed class CollaborationFinalReleaseAuthority(string permission, CollaborationFinalReleaseBoundary boundary) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string asked, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(asked == permission && companyId == TestCompanyIds.CompanyA && !boundary.Lost
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
    }
    private sealed class CollaborationFinalReleaseSaved(CollaborationFinalReleaseBoundary boundary) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        { boundary.Saved(); return ValueTask.FromResult(result); }
    }
    private sealed class CollaborationFinalReleaseBoundary(string phase) : DbTransactionInterceptor
    {
        public bool Armed, Lost;
        public void Saved() { if (Armed && phase == "save") Lost = true; }
        public void Disposed() { if (Armed && phase == "dispose") Lost = true; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        { if (Armed && phase == "commit") Lost = true; return Task.CompletedTask; }
    }
    private static async Task<int> CollaborationAuditCountAsync(string connectionString, string correlation)
    {
        await using var connection = new SqlConnection(connectionString); await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId=@correlation";
        command.Parameters.AddWithValue("@correlation", correlation);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    [SqlServerFact]
    public async Task Collaboration_Down_allows_an_empty_store_and_refuses_with_52090_while_a_note_exists()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var guard = Assert.IsType<SqlOperation>(new AddWorkCollaboration().DownOperations[0]).Sql;
            await ExecAsync(connectionString, guard);
            var service = CollaborationService(connectionString, WorkPermissionManifestV1.NotesWrite);
            await service.AddNoteAsync("sales-order-draft", CollaborationRecord, new("SENTETIK not", null, null), new("down-1", "corr-down", null));
            var refusal = await Assert.ThrowsAsync<SqlException>(() => ExecAsync(connectionString, guard));
            Assert.Equal(52090, refusal.Number);
            Assert.Equal(1, await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
        });
    }

    [SqlServerFact]
    public async Task Collaboration_note_mention_notification_and_attempt_are_one_save_and_a_same_key_race_leaves_one_note()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var request = new AddWorkNoteRequestV1("SENTETIK @okur", [CollaborationReader], null);
            var first = CollaborationService(connectionString, WorkPermissionManifestV1.NotesWrite)
                .AddNoteAsync("sales-order-draft", CollaborationRecord, request, new("race-1", "corr-a", null));
            var second = CollaborationService(connectionString, WorkPermissionManifestV1.NotesWrite)
                .AddNoteAsync("sales-order-draft", CollaborationRecord, request, new("race-1", "corr-b", null));
            var answers = await Task.WhenAll(first, second);
            Assert.Single(answers.Select(answer => answer.Note.Id).Distinct());
            Assert.Equal(1, await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "RecordNoteMentions", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "InboxNotifications", TestCompanyIds.CompanyA));
            Assert.Equal(1, await CountAsync(connectionString, "CollaborationAttempts", TestCompanyIds.CompanyA));
            Assert.Equal(0, await CountAsync(connectionString, "RecordNotes", TestCompanyIds.CompanyB));
            await using var other = Db(connectionString, TestCompanyIds.CompanyB);
            Assert.Empty(await other.RecordNotes.ToListAsync());
        });
    }

    [SqlServerFact]
    public async Task Collaboration_checks_dedup_key_and_one_step_task_state_refuse_bad_rows_in_real_SQL()
    {
        await WithDatabaseAsync(async connectionString =>
        {
            var company = TestCompanyIds.CompanyA;
            var notification = Guid.NewGuid();
            var source = Guid.NewGuid();
            await ExecAsync(connectionString, $"""
                INSERT INTO [work].[InboxNotifications] ([CompanyId],[Id],[RecipientUserId],[Kind],[Class],[SourceId],[RecordType],[RecordId],[ActorUserId],[RecordedAtUtc],[CorrelationId],[CausationId])
                VALUES ('{company}','{notification}','{CollaborationReader}',1,1,'{source}',1,'{CollaborationRecord}','{CollaborationWriter}',SYSUTCDATETIME(),'c',NULL);
                """);
            var duplicate = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, $"""
                INSERT INTO [work].[InboxNotifications] ([CompanyId],[Id],[RecipientUserId],[Kind],[Class],[SourceId],[RecordType],[RecordId],[ActorUserId],[RecordedAtUtc],[CorrelationId],[CausationId])
                VALUES ('{company}','{Guid.NewGuid()}','{CollaborationReader}',1,1,'{source}',1,'{CollaborationRecord}','{CollaborationWriter}',SYSUTCDATETIME(),'c',NULL);
                """)));
            Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
            var wrongClass = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, $"""
                INSERT INTO [work].[InboxNotifications] ([CompanyId],[Id],[RecipientUserId],[Kind],[Class],[SourceId],[RecordType],[RecordId],[ActorUserId],[RecordedAtUtc],[CorrelationId],[CausationId])
                VALUES ('{company}','{Guid.NewGuid()}','{CollaborationReader}',1,2,'{Guid.NewGuid()}',1,'{CollaborationRecord}','{CollaborationWriter}',SYSUTCDATETIME(),'c',NULL);
                """)));
            Assert.Equal(547, wrongClass.Number);
            var closedWithoutStep = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, $"""
                INSERT INTO [work].[Tasks] ([CompanyId],[Id],[RecordType],[RecordId],[Title],[Details],[AssignerUserId],[AssigneeUserId],[DueAtUtc],[Status],[Version],[CreatedAtUtc],[ClosedAtUtc],[ClosedByUserId],[CancelReason])
                VALUES ('{company}','{Guid.NewGuid()}',NULL,NULL,'t',NULL,'{CollaborationWriter}','{CollaborationReader}',SYSUTCDATETIME(),2,1,SYSUTCDATETIME(),SYSUTCDATETIME(),'{CollaborationReader}',NULL);
                """)));
            Assert.Equal(547, closedWithoutStep.Number);
            var emptyNote = Sql(await Assert.ThrowsAnyAsync<Exception>(() => ExecAsync(connectionString, $"""
                INSERT INTO [work].[RecordNotes] ([CompanyId],[Id],[RecordType],[RecordId],[AuthorUserId],[Body],[CorrectsNoteId],[CreatedAtUtc],[CorrelationId],[CausationId])
                VALUES ('{company}','{Guid.NewGuid()}',1,'{CollaborationRecord}','{CollaborationWriter}','',NULL,SYSUTCDATETIME(),'c',NULL);
                """)));
            Assert.Equal(547, emptyNote.Number);
            Assert.Equal(1, await CountAsync(connectionString, "InboxNotifications", company));
            Assert.Equal(0, await CountAsync(connectionString, "Tasks", company));
        });
    }

    private static WorkCollaborationServiceV1 CollaborationService(string connectionString, string permission)
    {
        var company = new CompanyContext();
        company.Set(TestCompanyIds.CompanyA);
        var database = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)).Options, company);
        return new WorkCollaborationServiceV1(database, company, new CollaborationUser(), new CollaborationAuthority(permission),
            new CollaborationRecords(), new CollaborationPeople(), new CollaborationAudit(), new CollaborationCorrelation(), TimeProvider.System);
    }

    private sealed class CollaborationUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => CollaborationWriter.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([TestCompanyIds.CompanyA]);
        public bool CanAccessCompany(Guid companyId) => companyId == TestCompanyIds.CompanyA;
    }

    private sealed class CollaborationAuthority(string granted) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == granted && companyId == TestCompanyIds.CompanyA
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK_ROLE"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private sealed class CollaborationRecords : IWorkRecordAccessPortV1
    {
        public Task<WorkRecordAccessOutcomeV1> CheckCurrentActorAsync(Guid companyId, WorkRecordRefV1 record, CancellationToken cancellationToken = default) =>
            Task.FromResult(record.RecordId == CollaborationRecord ? WorkRecordAccessOutcomeV1.Readable : WorkRecordAccessOutcomeV1.NotReadable);

        public Task<WorkRecordAccessOutcomeV1> CheckUserAsync(Guid companyId, WorkRecordRefV1 record, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(userId == CollaborationReader ? WorkRecordAccessOutcomeV1.Readable : WorkRecordAccessOutcomeV1.NotReadable);
    }

    private sealed class CollaborationPeople : IWorkPersonDirectoryV1
    {
        public Task<WorkPeopleAnswerV1> ResolveAsync(Guid companyId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkPeopleAnswerV1(WorkPersonOutcomeV1.Found, userIds.Select(id => new WorkPersonV1(id, "SENTETIK", true)).ToArray(), false));

        public Task<WorkPeopleAnswerV1> SearchAsync(Guid companyId, string? query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkPeopleAnswerV1(WorkPersonOutcomeV1.Found, [], false));

        public Task<WorkPersonOutcomeV1> IsActiveMemberAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(userId == CollaborationWriter || userId == CollaborationReader ? WorkPersonOutcomeV1.Found : WorkPersonOutcomeV1.Denied);
    }

    private sealed class CollaborationAudit : IAuditEventCollector
    {
        public void Enqueue(AuditEventDraft auditEvent) { }
    }

    private sealed class CollaborationCorrelation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "corr-sql";
        public string? CausationId => null;
        public string SourceChannel => SourceChannels.Integration;
        public string? ClientIpAddress => null;
        public string? UserAgent => null;
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
    }
}
