using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Work.Infrastructure.Outbox;

/// <summary>
/// AG-064: the deliveries that ran out of attempts, and the authorized command that gives ONE of them one more attempt. The
/// command only marks the delivery; the dispatcher, when it is enabled, reads the event again, checks its content digest and
/// hands it to that consumer (<see cref="WorkOutboxDispatcher"/>). No cursor moves back, there is no bulk form and the event's
/// content is never shown. Critical command skeleton (AGENTS.md): permission fence, expected version, idempotency replay before
/// validation, recorded refusals of state, reason, audit and one save in one transaction.
/// </summary>
public sealed class WorkOutboxRequeueServiceV1(
    WorkDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider time,
    IServiceProvider services) : IWorkOutboxRequeueServiceV1
{
    public const string RequeueCommand = "work.outbox-delivery.requeue.v1";

    /// <summary>Proposed name, granted to nobody; until it is catalogued both operations answer 503.</summary>
    public const string ProposedRequeuePermission = "work.outbox.requeue";

    private static readonly JsonSerializerOptions HashJson = new(JsonSerializerDefaults.Web);

    internal string Permission { get; init; } = ProposedRequeuePermission;

    public async Task<WorkOutboxStuckDeliveryPageV1> ListAsync(int skip, int pageSize, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequirePermissionAsync(cancellationToken);
        if (skip < 0 || pageSize is < 1 or > WorkOutboxRequeueLimitsV1.MaximumPageSize)
        {
            throw new WorkOutboxRequeueException(400, WorkOutboxRequeueProblemCodesV1.ValidationFailed);
        }

        const int poisoned = (int)WorkOutboxDeliveryStatus.Poisoned;
        var stuck = database.OutboxDeliveries.AsNoTracking()
            .Where(row => row.CompanyId == scope.CompanyId && (row.Status == poisoned || row.RequeuedAtUtc != null));
        var total = await stuck.CountAsync(cancellationToken);
        var rows = await stuck.OrderBy(row => row.FirstAttemptAtUtc).ThenBy(row => row.ConsumerName).ThenBy(row => row.MessageId)
            .Skip(skip).Take(pageSize).ToArrayAsync(cancellationToken);
        await RequireStillPermissionAsync(scope, cancellationToken);
        return new WorkOutboxStuckDeliveryPageV1(scope.CompanyId, total, skip, [.. rows.Select(View)], Unsubscribed());
    }

    public async Task<WorkOutboxRequeueResultV1> RequeueAsync(RequeueWorkOutboxDeliveryRequestV1 request, WorkCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequirePermissionAsync(cancellationToken);
        var requestHash = Hash(RequeueCommand, request.ConsumerName, request.MessageId, request.ExpectedVersion, request.Reason);
        if (await FindReplayAsync(scope, metadata, requestHash, cancellationToken) is { } original)
        {
            return await AnswerAsync(scope, request, true, original, cancellationToken);
        }

        var expected = ParseVersion(request.ExpectedVersion);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > WorkOutboxRequeueLimitsV1.ReasonMaximumLength)
        {
            throw new WorkOutboxRequeueException(422, WorkOutboxRequeueProblemCodesV1.ValidationFailed);
        }

        var row = await FindAsync(scope, request, track: true, cancellationToken);
        var targetId = TargetId(scope.CompanyId, row.ConsumerName, row.MessageId);
        if (row.Status != (int)WorkOutboxDeliveryStatus.Poisoned)
        {
            throw await TerminalAsync(scope, metadata, requestHash, targetId, WorkOutboxRequeueProblemCodesV1.NotPoisoned, cancellationToken);
        }

        if (row.AttemptCount != expected)
        {
            throw await TerminalAsync(scope, metadata, requestHash, targetId, WorkOutboxRequeueProblemCodesV1.VersionConflict, cancellationToken);
        }

        await RequireStillPermissionAsync(scope, cancellationToken);
        var now = time.GetUtcNow();
        var before = State(row);
        row.Status = (int)WorkOutboxDeliveryStatus.Failing;
        row.NextAttemptAtUtc = now;
        row.RequeuedAtUtc = now;
        AddAttempt(scope, metadata, requestHash, targetId, 200, null, now);
        audit.Enqueue(new AuditEventDraft(scope.CompanyId, "work.outbox-delivery.requeued.v1", "Work.OutboxDelivery", targetId.ToString("D"),
            "RequeueOutboxDelivery", row.AttemptCount, row.AttemptCount, AuditActorTypes.User, scope.ActorId, scope.Permission, scope.RoleCodes,
            before, State(row), reason, null, AuditAiInvolvement.None, null, correlation.IsResolved ? correlation.SourceChannel : "api",
            correlation.IsResolved ? correlation.ClientIpAddress : null, correlation.IsResolved ? correlation.UserAgent : null,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        var raced = await SaveAsync(scope, metadata, requestHash, cancellationToken);
        return await AnswerAsync(scope, request, raced is not null, raced ?? metadata.CorrelationId, cancellationToken);

        static string State(WorkOutboxDeliveryRow row) => JsonSerializer.Serialize(new
        {
            sourceName = row.SourceName, consumerName = row.ConsumerName, messageId = row.MessageId, eventType = row.EventType,
            state = StateText(row), attemptCount = row.AttemptCount, lastErrorCode = row.LastErrorCode, payloadSha256 = row.PayloadSha256,
        }, HashJson);
    }

    // ---- Projection ------------------------------------------------------------------------------------------------------

    private static string StateText(WorkOutboxDeliveryRow row) => (WorkOutboxDeliveryStatus)row.Status switch
    {
        WorkOutboxDeliveryStatus.Delivered => WorkOutboxDeliveryStatesV1.Delivered,
        WorkOutboxDeliveryStatus.Poisoned => WorkOutboxDeliveryStatesV1.Poisoned,
        _ => row.RequeuedAtUtc is null ? WorkOutboxDeliveryStatesV1.Failing : WorkOutboxDeliveryStatesV1.Requeued,
    };

    private static WorkOutboxStuckDeliveryV1 View(WorkOutboxDeliveryRow row) => new(row.SourceName, row.ConsumerName, row.MessageId,
        row.EventType, row.SchemaVersion, StateText(row), row.AttemptCount.ToString(CultureInfo.InvariantCulture), row.FirstAttemptAtUtc,
        row.LastAttemptAtUtc, row.LastErrorCode, row.RequeuedAtUtc);

    private IReadOnlyList<WorkOutboxUnsubscribedEventV1> Unsubscribed()
    {
        if (services.GetService<WorkOutboxRegistry>() is not { } registry)
        {
            return [];
        }

        var asked = registry.Consumers.SelectMany(consumer => consumer.Subscriptions).ToHashSet();
        return [.. registry.Sources
            .SelectMany(source => source.Publishes.Select(item => new WorkInboxSubscriptionV1(source.SourceName, item.EventType, item.Version)))
            .Where(item => !asked.Contains(item))
            .OrderBy(item => item.SourceName, StringComparer.Ordinal).ThenBy(item => item.EventType, StringComparer.Ordinal).ThenBy(item => item.Version)
            .Select(item => new WorkOutboxUnsubscribedEventV1(item.SourceName, item.EventType, item.Version))];
    }

    private async Task<WorkOutboxRequeueResultV1> AnswerAsync(Scope scope, RequeueWorkOutboxDeliveryRequestV1 request, bool replayed,
        string correlationId, CancellationToken cancellationToken)
    {
        var row = await FindAsync(scope, request, track: false, cancellationToken);
        await RequireStillPermissionAsync(scope, cancellationToken);
        return new WorkOutboxRequeueResultV1(View(row), replayed, correlationId);
    }

    private async Task<WorkOutboxDeliveryRow> FindAsync(Scope scope, RequeueWorkOutboxDeliveryRequestV1 request, bool track,
        CancellationToken cancellationToken)
    {
        var rows = track ? database.OutboxDeliveries : database.OutboxDeliveries.AsNoTracking();
        var row = await rows.SingleOrDefaultAsync(item => item.CompanyId == scope.CompanyId && item.ConsumerName == request.ConsumerName
            && item.MessageId == request.MessageId, cancellationToken);
        RequireStill(scope);
        return row ?? throw new WorkOutboxRequeueException(404, WorkOutboxRequeueProblemCodesV1.DeliveryUnknown);
    }

    // ---- Command skeleton ------------------------------------------------------------------------------------------------

    private sealed record Scope(Guid CompanyId, string ActorId, Guid ActorUserId, string Permission, IReadOnlyList<string> RoleCodes);

    private async Task<Scope> RequirePermissionAsync(CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated || !Guid.TryParse(user.UserId, out var actorUserId) || actorUserId == Guid.Empty)
        {
            throw new WorkOutboxRequeueException(401, "unauthenticated");
        }

        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
        {
            throw new WorkOutboxRequeueException(403, "forbidden");
        }

        if (!ErpPermissions.IsKnown(Permission))
        {
            throw new WorkOutboxRequeueException(503, WorkOutboxRequeueProblemCodesV1.PermissionUnregistered);
        }

        var companyId = company.CompanyId;
        var actorId = user.UserId!;
        var granted = await authority.RevalidatePermissionScopeAsync(Permission, companyId, cancellationToken);
        var scope = new Scope(companyId, actorId, actorUserId, Permission, [.. granted.RoleCodes.Order(StringComparer.Ordinal)]);
        RequireStill(scope);
        return granted is { IsGranted: true, IsCompanyWide: true } ? scope : throw new WorkOutboxRequeueException(403, "forbidden");
    }

    private void RequireStill(Scope scope)
    {
        if (!user.IsAuthenticated || user.UserId != scope.ActorId || !company.IsResolved || company.CompanyId != scope.CompanyId
            || !user.CanAccessCompany(scope.CompanyId))
        {
            throw new WorkOutboxRequeueException(403, "forbidden");
        }
    }

    private async Task RequireStillPermissionAsync(Scope scope, CancellationToken cancellationToken)
    {
        RequireStill(scope);
        var granted = await authority.RevalidatePermissionScopeAsync(scope.Permission, scope.CompanyId, cancellationToken);
        RequireStill(scope);
        if (granted is not { IsGranted: true, IsCompanyWide: true })
        {
            throw new WorkOutboxRequeueException(403, "forbidden");
        }
    }

    private static int ParseVersion(string? value) =>
        value is not null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version >= 1
            && value == version.ToString(CultureInfo.InvariantCulture)
            ? version
            : throw new WorkOutboxRequeueException(400, WorkOutboxRequeueProblemCodesV1.ValidationFailed);

    /// <summary>A stable identity of one delivery (audit entity id and attempt target); its natural key has no Guid of its own.</summary>
    internal static Guid TargetId(Guid companyId, string consumerName, Guid messageId) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"work.outbox-delivery:{companyId:D}:{consumerName}:{messageId:D}")).AsSpan(0, 16));

    private static string Hash(params object?[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts, HashJson))));

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private async Task<string?> FindReplayAsync(Scope scope, WorkCommandMetadataV1 metadata, string requestHash,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || metadata.CorrelationId.Length > 128 || metadata.CausationId?.Length > 128)
        {
            throw new WorkOutboxRequeueException(400, WorkOutboxRequeueProblemCodesV1.CommandMetadataInvalid);
        }

        var keyHash = KeyHash(metadata.IdempotencyKey);
        var attempt = await database.CollaborationAttempts.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CompanyId == scope.CompanyId && row.ActorUserId == scope.ActorUserId && row.IdempotencyKeySha256 == keyHash,
            cancellationToken);
        RequireStill(scope);
        if (attempt is null)
        {
            return null;
        }

        if (attempt.Command != RequeueCommand || attempt.RequestSha256 != requestHash)
        {
            throw new WorkOutboxRequeueException(409, WorkOutboxRequeueProblemCodesV1.SameKeyPayloadMismatch);
        }

        return attempt.Status == 409
            ? throw new WorkOutboxRequeueException(409, attempt.RefusalCode!, isReplay: true, attempt.CorrelationId)
            : attempt.CorrelationId;
    }

    private void AddAttempt(Scope scope, WorkCommandMetadataV1 metadata, string requestHash, Guid targetId, int status,
        string? refusalCode, DateTimeOffset now) => database.CollaborationAttempts.Add(new WorkCollaborationAttemptRow
        {
            CompanyId = scope.CompanyId, ActorUserId = scope.ActorUserId, IdempotencyKeySha256 = KeyHash(metadata.IdempotencyKey),
            Command = RequeueCommand, RequestSha256 = requestHash, TargetId = targetId, Status = status, RefusalCode = refusalCode,
            CorrelationId = metadata.CorrelationId, RecordedAtUtc = now,
        });

    /// <summary>A refusal of state is durable: recorded with its key, then thrown; a lost race answers 409 concurrent change.</summary>
    private async Task<WorkOutboxRequeueException> TerminalAsync(Scope scope, WorkCommandMetadataV1 metadata, string requestHash,
        Guid targetId, string code, CancellationToken cancellationToken)
    {
        database.ChangeTracker.Clear();
        AddAttempt(scope, metadata, requestHash, targetId, 409, code, time.GetUtcNow());
        return new WorkOutboxRequeueException(409, await SaveAsync(scope, metadata, requestHash, cancellationToken) is null
            ? code
            : WorkOutboxRequeueProblemCodesV1.ConcurrentChange);
    }

    /// <summary>
    /// One save in one transaction; the grant is measured again before the commit. A lost race (the key, or the delivery changed
    /// meanwhile) answers with the same key's stored answer, otherwise 409 concurrent change.
    /// </summary>
    private async Task<string?> SaveAsync(Scope scope, WorkCommandMetadataV1 metadata, string requestHash, CancellationToken cancellationToken)
    {
        try
        {
            if (database.Database.IsRelational())
            {
                await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                await RequireStillPermissionAsync(scope, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await database.SaveChangesAsync(cancellationToken);
                await RequireStillPermissionAsync(scope, cancellationToken);
            }

            return null;
        }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            return await FindReplayAsync(scope, metadata, requestHash, cancellationToken)
                ?? throw new WorkOutboxRequeueException(409, WorkOutboxRequeueProblemCodesV1.ConcurrentChange);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }
}
