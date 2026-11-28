using System.Data.Common;
using System.Text.Json;
using GoymenERP.Api.Ai.Pilot;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    // Actual Audit module/writer/database. Policy, identity, authority and consumer metadata are SENTETIK;
    // no external account, OAuth, tool dispatch, output or activation is exercised.
    [SqlServerFact]
    public async Task External_pilot_admission_metadata_commits_through_native_Audit_writer_without_claiming_a_tool_call()
    {
        await WithDatabaseAsync(async connection =>
        {
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection);
            await MigratePilotAudit(provider);
            await using var request = provider.CreateAsyncScope(); var sp = request.ServiceProvider;
            var adapter = AiExternalReadPilotAdmissionAuditTests.Request(sp); var metadata = AiExternalReadPilotAdmissionAuditTests.Metadata();
            var fences = 0;
            Assert.True(await adapter.RecordAdmissionAsync(metadata, _ => { fences++; return Task.CompletedTask; }, default));
            Assert.True(fences > 0);
            var row = Assert.Single(await PilotAuditRows(provider));
            Assert.Equal(AiExternalReadPilotAdmissionAuditV1.EventType, row.EventType);
            Assert.Equal("CheckAdmission", row.Operation); Assert.Equal(AuditOutcomes.Succeeded, row.Outcome);
            Assert.Equal(metadata.CompanyId, row.CompanyId); Assert.Equal(metadata.ActorId, row.ActorId);
            Assert.Equal(metadata.CorrelationId, row.CorrelationId); Assert.Equal("SENTETIK-causation", row.CausationId);
            Assert.Equal(AuditEventIntegrity.Compute(row.ToIntegrityEnvelope()), row.IntegrityHash);
            Assert.DoesNotContain(metadata.SessionId, row.AfterJson); Assert.DoesNotContain(metadata.SessionId, row.BeforeJson);
            using var after = JsonDocument.Parse(row.AfterJson);
            Assert.Equal(new[] { "policyDigest", "policyId", "policyVersion", "releaseCheck", "toolId", "toolVersion" },
                after.RootElement.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal));
            Assert.False(after.RootElement.GetProperty("releaseCheck").GetBoolean());
            Assert.False(sp.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
            Assert.Empty(sp.GetRequiredService<AuditDbContext>().ChangeTracker.Entries());
        });
    }

    [SqlServerFact]
    public async Task External_pilot_admission_authority_loss_after_actual_audit_save_rolls_back_owned_audit_only()
    {
        await WithDatabaseAsync(async connection =>
        {
            var saved = new PilotAuditSaveProbe(); var committed = new PilotAuditCommitProbe();
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection, saved, committed); await MigratePilotAudit(provider); saved.Reset(); committed.Reset();
            await using var request = provider.CreateAsyncScope(); var sp = request.ServiceProvider; var adapter = AiExternalReadPilotAdmissionAuditTests.Request(sp);
            var fired = false;
            Assert.False(await adapter.RecordAdmissionAsync(AiExternalReadPilotAdmissionAuditTests.Metadata(), _ => {
                if (saved.Saves > 0) { fired = true; provider.GetRequiredService<AiExternalReadPilotAdmissionAuditTests.PilotAuthority>().Allowed = false; }
                return Task.CompletedTask;
            }, default));
            Assert.True(fired); Assert.Equal(1, saved.Saves); Assert.Equal(0, committed.Commits); Assert.Equal(1, committed.Rollbacks);
            Assert.Empty(await PilotAuditRows(provider)); Assert.False(sp.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
        });
    }

    [SqlServerFact]
    public async Task External_pilot_admission_postcommit_denial_keeps_the_committed_audit_but_returns_false()
    {
        await WithDatabaseAsync(async connection =>
        {
            var committed = new PilotAuditCommitProbe();
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection, committed); await MigratePilotAudit(provider); committed.Reset();
            await using var request = provider.CreateAsyncScope(); var adapter = AiExternalReadPilotAdmissionAuditTests.Request(request.ServiceProvider);
            var fired = false;
            Assert.False(await adapter.RecordAdmissionAsync(AiExternalReadPilotAdmissionAuditTests.Metadata(), _ => {
                if (committed.Commits > 0) { fired = true; provider.GetRequiredService<AiExternalReadPilotAdmissionAuditTests.PilotAuthority>().Allowed = false; }
                return Task.CompletedTask;
            }, default));
            Assert.True(fired); Assert.Equal(1, committed.Commits); Assert.Equal(0, committed.Rollbacks);
            Assert.Equal(AiExternalReadPilotAdmissionAuditV1.EventType, Assert.Single(await PilotAuditRows(provider)).EventType);
        });
    }

    [SqlServerFact]
    public async Task External_pilot_admission_preserves_foreign_request_audit_until_its_actual_owner_flushes_it()
    {
        await WithDatabaseAsync(async connection =>
        {
            var saved = new PilotAuditSaveProbe();
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection, saved); await MigratePilotAudit(provider); saved.Reset();
            await using var request = provider.CreateAsyncScope(); var sp = request.ServiceProvider; var adapter = AiExternalReadPilotAdmissionAuditTests.Request(sp);
            var caller = AiExternalReadPilotAdmissionAuditTests.CallerDraft(); var fired = false;
            Assert.False(await adapter.RecordAdmissionAsync(AiExternalReadPilotAdmissionAuditTests.Metadata(), _ => {
                if (saved.Saves > 0 && !fired) { fired = true; sp.GetRequiredService<IAuditEventCollector>().Enqueue(caller); }
                return Task.CompletedTask;
            }, default));
            Assert.True(fired); Assert.Equal(1, saved.Saves); Assert.Empty(await PilotAuditRows(provider));
            var writer = sp.GetRequiredService<IAuditTransactionWriterV1>(); var database = sp.GetRequiredService<AuditDbContext>();
            Assert.True(writer.HasPendingDrafts); Assert.Null(database.Database.CurrentTransaction);
            await using (var callerTransaction = await database.Database.BeginTransactionAsync())
            {
                await writer.WritePendingAsync(callerTransaction.GetDbTransaction());
                await callerTransaction.CommitAsync();
            }
            Assert.False(writer.HasPendingDrafts);
            Assert.Equal(caller.EventType, Assert.Single(await PilotAuditRows(provider)).EventType);
        });
    }

    [SqlServerFact]
    public async Task External_pilot_admission_unknown_commit_acknowledgement_does_not_retry_or_claim_rollback()
    {
        await WithDatabaseAsync(async connection =>
        {
            var saved = new PilotAuditSaveProbe(); var committed = new PilotAuditCommitProbe();
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection, saved, committed); await MigratePilotAudit(provider); saved.Reset(); committed.Reset();
            committed.FailAcknowledgement = true; // only the operation's actual commit, never fixture migration
            await using var request = provider.CreateAsyncScope(); var adapter = AiExternalReadPilotAdmissionAuditTests.Request(request.ServiceProvider);
            Assert.False(await adapter.RecordAdmissionAsync(AiExternalReadPilotAdmissionAuditTests.Metadata(), _ => Task.CompletedTask, default));
            Assert.Equal(1, saved.Saves); Assert.Equal(1, committed.Commits); Assert.Equal(0, committed.Rollbacks);
            Assert.Single(await PilotAuditRows(provider));
        });
    }

    [SqlServerFact]
    public async Task External_pilot_admission_never_adopts_or_disposes_a_borrowed_request_audit_transaction()
    {
        await WithDatabaseAsync(async connection =>
        {
            using var provider = AiExternalReadPilotAdmissionAuditTests.Services(connection); await MigratePilotAudit(provider);
            await using var request = provider.CreateAsyncScope(); var sp = request.ServiceProvider; var adapter = AiExternalReadPilotAdmissionAuditTests.Request(sp);
            var db = sp.GetRequiredService<AuditDbContext>();
            await using var borrowed = await db.Database.BeginTransactionAsync(); var calls = 0;
            Assert.False(await adapter.RecordAdmissionAsync(AiExternalReadPilotAdmissionAuditTests.Metadata(), _ => { calls++; return Task.CompletedTask; }, default));
            Assert.Equal(0, calls); Assert.Same(borrowed, db.Database.CurrentTransaction);
            await borrowed.CommitAsync(); // The caller still owns a usable transaction.
            Assert.Empty(await PilotAuditRows(provider));
        });
    }

    private static async Task MigratePilotAudit(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuditDbContext>().Database.MigrateAsync();
    }
    private static async Task<AuditEvent[]> PilotAuditRows(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(AiExternalReadPilotAdmissionAuditTests.Company);
        return await scope.ServiceProvider.GetRequiredService<AuditDbContext>().AuditEvents.AsNoTracking().ToArrayAsync();
    }
    private sealed class PilotAuditSaveProbe : SaveChangesInterceptor
    {
        public int Saves { get; private set; }
        public void Reset() => Saves = 0;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data, int result, CancellationToken token = default)
        { Saves++; return ValueTask.FromResult(result); }
    }
    private sealed class PilotAuditCommitProbe : DbTransactionInterceptor
    {
        public int Commits { get; private set; } public int Rollbacks { get; private set; } public bool FailAcknowledgement { get; set; }
        public void Reset() { Commits = 0; Rollbacks = 0; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken token = default)
        { Commits++; return FailAcknowledgement ? Task.FromException(new IOException("SENTETIK commit acknowledgement lost after actual commit")) : Task.CompletedTask; }
        public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken token = default)
        { Rollbacks++; return Task.CompletedTask; }
    }
}
