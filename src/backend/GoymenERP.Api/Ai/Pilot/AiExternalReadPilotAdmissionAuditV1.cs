using System.Data;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.Ai.Pilot;

/// <summary>Records a metadata check only. A committed row proves neither dispatch nor external data release.
/// Scoped registration enables metadata audit only; the policy, identity and legal pilot gates remain independently closed.</summary>
public sealed class AiExternalReadPilotAdmissionAuditV1(AuditDbContext requestDatabase,
    IAuditTransactionWriterV1 requestWriter, ICompanyContext company, ICurrentUser user,
    ICorrelationContext correlation, IErpAuthorityRevalidationService authority, IServiceScopeFactory scopes)
    : IAiExternalReadPilotAdmissionAuditV1
{
    public const string EventType = "ai.external-read-pilot.admission-checked.v1";
    public bool IsAvailable => requestDatabase.Database.IsSqlServer();

    // Unfenced legacy entry never writes or claims admission.
    public Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata, CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (metadata is null || freshConsumerFence is null || !IsAvailable || !CleanRequest()
            || !Current(metadata) || !Valid(metadata)) return false;
        var capturedCausation = correlation.CausationId; var capturedChannel = correlation.SourceChannel;
        AsyncServiceScope? ownScope = null;
        IDbContextTransaction? transaction = null;
        var commitAttempted = false; var acknowledged = false; var released = false;
        Exception? failure = null;
        try
        {
            await Fence();
            ownScope = scopes.CreateAsyncScope();
            var provider = ownScope.Value.ServiceProvider;
            // Only a fresh private collector is used. Request/callback drafts are never flushed or discarded here.
            var ownCompany = provider.GetRequiredService<ICompanyContext>();
            var database = provider.GetRequiredService<AuditDbContext>();
            var collector = provider.GetRequiredService<IAuditEventCollector>();
            var writer = provider.GetRequiredService<IAuditTransactionWriterV1>();
            if (ownCompany.IsResolved || !database.Database.IsSqlServer() || !CleanOwner())
                throw new InvalidOperationException("A fresh private Audit scope is required.");
            // The actual captured caller was checked above; this never resolves a company from untrusted metadata alone.
            ownCompany.Set(metadata.CompanyId);
            await Fence();
            transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var roles = await Fence();
            if (!CleanOwner()) throw new InvalidOperationException("The private Audit scope changed.");
            var occurrence = Guid.NewGuid().ToString("D");
            var after = JsonSerializer.Serialize(new { metadata.PolicyId, metadata.PolicyVersion, metadata.PolicyDigest,
                metadata.ToolId, metadata.ToolVersion, metadata.ReleaseCheck }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            collector.Enqueue(new(metadata.CompanyId, EventType, "Ai.ExternalReadPilotAdmission", occurrence, "CheckAdmission",
                null, null, AuditActorTypes.User, metadata.ActorId, ErpPermissions.AiPanelUse, roles,
                "{}", after, "Dış salt-okuma pilotu meta veri kabul kontrolü kaydedildi.", null, AuditAiInvolvement.None, null,
                capturedChannel, null, null, metadata.CorrelationId, capturedCausation, occurrence));
            // No await/callback between our sole enqueue and the native writer's capture of its private collector.
            await writer.WritePendingAsync(transaction.GetDbTransaction(), cancellationToken);
            await Fence();
            if (!CleanOwner()) throw new InvalidOperationException("Native Audit writer did not flush its batch.");
            commitAttempted = true;
            await transaction.CommitAsync(cancellationToken);
            acknowledged = true;
            await Fence();
            released = true;

            bool CleanOwner() => !database.ChangeTracker.Entries().Any()
                && (database.Database.CurrentTransaction is null || ReferenceEquals(database.Database.CurrentTransaction, transaction))
                && !writer.HasPendingDrafts;
        }
        catch (Exception error) { failure = cancellationToken.IsCancellationRequested ? new OperationCanceledException(cancellationToken) : error; }
        finally
        {
            if (transaction is not null)
            {
                // An unsuccessful commit acknowledgement is unknown, never evidence of rollback; never retry a write.
                if (!commitAttempted)
                    try { await transaction.RollbackAsync(CancellationToken.None); }
                    catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
                try { await transaction.DisposeAsync(); }
                catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
            }
            if (ownScope is { } owned)
                try { await owned.DisposeAsync(); }
                catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
        }
        // Disposal is also an await boundary. A durable audit row is not proof of current admission authority.
        if (failure is null && acknowledged && released)
            try { await Fence(); }
            catch (Exception error) { failure = cancellationToken.IsCancellationRequested ? new OperationCanceledException(cancellationToken) : error; }
        if (failure is OperationCanceledException cancelled) ExceptionDispatchInfo.Capture(cancelled).Throw();
        return failure is null && acknowledged && released;

        async Task<string[]> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireCurrent();
            await freshConsumerFence(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested(); RequireCurrent();
            var scope = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiPanelUse, metadata.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested(); RequireCurrent();
            if (scope is not { IsGranted: true, IsCompanyWide: true }) throw new UnauthorizedAccessException("Admission audit authority changed.");
            return scope.RoleCodes.ToArray();
        }
        void RequireCurrent()
        {
            if (!Current(metadata) || correlation.CausationId != capturedCausation || correlation.SourceChannel != capturedChannel || !CleanRequest())
                throw new UnauthorizedAccessException("Admission audit caller changed.");
        }
    }
    private bool CleanRequest() => System.Transactions.Transaction.Current is null && requestDatabase.Database.CurrentTransaction is null
        && !requestDatabase.ChangeTracker.Entries().Any() && !requestWriter.HasPendingDrafts;
    private bool Current(AiExternalReadPilotAuditV1 metadata) => metadata.CompanyId != Guid.Empty && company.IsResolved
        && company.CompanyId == metadata.CompanyId && user.IsAuthenticated && user.UserId == metadata.ActorId
        && user.CanAccessCompany(metadata.CompanyId) && correlation.IsResolved && correlation.CorrelationId == metadata.CorrelationId;
    private static bool Valid(AiExternalReadPilotAuditV1 metadata) => Guid.TryParse(metadata.ActorId, out var actor) && actor != Guid.Empty
        && Token(metadata.SessionId) && Token(metadata.CorrelationId) && Token(metadata.PolicyId) && metadata.PolicyVersion > 0
        && metadata.PolicyDigest is { Length: 64 } && metadata.PolicyDigest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
        && AiToolDescriptorV1.IsWellFormedToolId(metadata.ToolId) && Token(metadata.ToolVersion);
    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(char.IsControl);
}
