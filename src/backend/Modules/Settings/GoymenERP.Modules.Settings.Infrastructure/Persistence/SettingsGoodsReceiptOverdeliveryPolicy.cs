using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// ALS-D114 (AG-177): the company registry of the overdelivery thresholds, no compiled or seeded value. Publication owns a
/// Serializable transaction containing the immutable version, Audit-owner append and terminal idempotency answer.
/// Borrowed/ambient transactions and another operation's pending state are refused without clearing the caller's state.
/// </summary>
public sealed class SettingsGoodsReceiptOverdeliveryPolicy(
    SettingsDbContext database, ICompanyContext companyContext, ICurrentUser currentUser,
    IErpAuthorizationService authorization, IErpAuthorityRevalidationService revalidation,
    IAuditEventCollector audit, IAuditTransactionWriterV1 auditWriter, TimeProvider clock,
    ILogger<SettingsGoodsReceiptOverdeliveryPolicy> logger)
    : ISettingsGoodsReceiptOverdeliveryPolicyProviderV1, ISettingsGoodsReceiptOverdeliveryPolicyAdministrationV1
{
    private const string Permission = SettingsGoodsReceiptOverdeliveryPolicyPermissionsV1.Manage;
    private const string Command = "settings.goods-receipt-overdelivery-policy.publish.v1";
    private const string EntityType = "Settings.GoodsReceiptOverdeliveryPolicy";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<SettingsGoodsReceiptOverdeliveryPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var actor = RequireMember(companyId, cancellationToken);
        var row = await ReadStoreAsync(() => database.GoodsReceiptOverdeliveryPolicies.AsNoTracking()
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(cancellationToken));
        RequireSameMember(companyId, actor, cancellationToken);
        if (row is null) return null;
        Validate(row, companyId);
        return new SettingsGoodsReceiptOverdeliveryPolicyV1(companyId, row.PolicyId, row.Version, row.WarningPercent, row.ApprovalPercent);
    }

    public async Task<GoodsReceiptOverdeliveryPolicyViewV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        var actor = RequireMember(companyId, cancellationToken);
        await RequirePermissionAsync(companyId, actor, fresh: false, cancellationToken);
        var rows = await ReadStoreAsync(() => database.GoodsReceiptOverdeliveryPolicies.AsNoTracking()
            .OrderByDescending(x => x.Version).ToArrayAsync(cancellationToken));
        await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
        foreach (var row in rows) Validate(row, companyId);
        var versions = rows.Select(View).ToArray();
        return new GoodsReceiptOverdeliveryPolicyViewV1(companyId, versions.FirstOrDefault()?.Version ?? "0", versions.FirstOrDefault(), versions);
    }

    public async Task<CompanyPolicyCommandResultV1> PublishAsync(PublishGoodsReceiptOverdeliveryPolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var companyId = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        var actor = RequireMember(companyId, cancellationToken);
        await RequirePermissionAsync(companyId, actor, fresh: false, cancellationToken);
        if (metadata.CompanyId != companyId || !string.Equals(actor, metadata.ActorId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.SourceChannel))
            return Result(Invalid("Komut şirketi, aktörü ve işlem bilgileri geçerli olmalıdır."), metadata);
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (!GoodsReceiptOverdeliveryPolicyRulesV1.TryVersion(request.ExpectedVersion, out var expected)
            || !GoodsReceiptOverdeliveryPolicyRulesV1.TryPercent(request.WarningPercent, out var warning)
            || !GoodsReceiptOverdeliveryPolicyRulesV1.TryPercent(request.ApprovalPercent, out var approval)
            || !GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(warning, approval)
            || reason.Length is 0 or > GoodsReceiptOverdeliveryPolicyRulesV1.MaximumReasonLength)
            return Result(Invalid("Beklenen sürüm, gerekçe ve 0 ile 100 arasında iki eşik (en çok 6 ondalık basamak) zorunludur; uyarı eşiği onay eşiğini aşamaz."), metadata);

        // Refuse BEFORE acquiring/clearing anything owned by the caller, including a pending Audit batch.
        if (database.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || database.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts)
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProviderUnavailable);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { ExpectedVersion = expected,
            WarningPercent = GoodsReceiptOverdeliveryPolicyRulesV1.Text(warning),
            ApprovalPercent = GoodsReceiptOverdeliveryPolicyRulesV1.Text(approval), Reason = reason });

        var operationStarted = false;
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            operationStarted = true;
            if (await FindExecutionAsync(keyHash, cancellationToken) is { } existing)
            {
                await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
                var replay = Replay(existing, requestHash, metadata);
                await transaction.CommitAsync(cancellationToken);
                return replay;
            }
            var latest = await database.GoodsReceiptOverdeliveryPolicies.AsNoTracking()
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(cancellationToken);
            if (latest is not null) Validate(latest, companyId);
            CompanyPolicyCommandAnswerV1 answer;
            if (expected != (latest?.Version ?? 0)) answer = Conflict();
            else
            {
                answer = new CompanyPolicyCommandAnswerV1(204, null, "Yayımlandı.", "Fazla teslim eşikleri yayımlandı.");
                if (latest is null || latest.WarningPercent != warning || latest.ApprovalPercent != approval)
                {
                    var row = new GoodsReceiptOverdeliveryPolicyRow { CompanyId = companyId,
                        PolicyId = Guid.NewGuid(), Version = checked(expected + 1), WarningPercent = warning,
                        ApprovalPercent = approval, PublishedBy = actor, PublishedAtUtc = clock.GetUtcNow(), Reason = reason };
                    Validate(row, companyId);
                    database.GoodsReceiptOverdeliveryPolicies.Add(row);
                    audit.Enqueue(new AuditEventDraft(companyId, "settings.goods-receipt-overdelivery-policy.published.v1",
                        EntityType, row.PolicyId.ToString("D"), "PublishVersion", latest?.Version, row.Version,
                        AuditActorTypes.User, actor, Permission,
                        (await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken)).RoleCodes,
                        latest is null ? "{}" : JsonSerializer.Serialize(View(latest), Json),
                        JsonSerializer.Serialize(View(row), Json), "Alış fazla teslim eşiği sürümü yayımlandı; gerekçe kayıt içeriğindedir",
                        null, AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress,
                        metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
                    // The Audit owner drains the collector before Settings' legacy interceptor can see these drafts.
                    await auditWriter.WritePendingAsync(transaction.GetDbTransaction(), cancellationToken);
                }
            }
            AddExecution(answer, keyHash, requestHash, metadata);
            await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Goods receipt overdelivery policy publication completed. Status={Status} CorrelationId={CorrelationId}",
                answer.StatusCode, metadata.CorrelationId);
            return Result(answer, metadata);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            // The owned transaction has already been disposed/rolled back, including any Audit write. Never commit a
            // swallowed SaveChanges failure. A concurrently committed SAME key may replay; other races remain retryable.
            database.ChangeTracker.Clear();
            auditWriter.DiscardPending();
            var winner = await ReadStoreAsync(() => FindExecutionAsync(keyHash, cancellationToken));
            await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
            if (winner is not null) return Replay(winner, requestHash, metadata);
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProviderUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException
                                         and not SettingsPrerequisiteException)
        {
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProviderUnavailable);
        }
        finally
        {
            if (operationStarted)
            {
                database.ChangeTracker.Clear();
                auditWriter.DiscardPending();
            }
        }
    }

    private string RequireMember(Guid companyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !currentUser.CanAccessCompany(companyId))
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.AccessDenied);
        return currentUser.UserId;
    }

    private void RequireSameMember(Guid companyId, string actor, CancellationToken cancellationToken)
    {
        if (!string.Equals(RequireMember(companyId, cancellationToken), actor, StringComparison.Ordinal))
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.AccessDenied);
    }

    private async Task<PermissionScope> RequirePermissionAsync(Guid companyId, string actor, bool fresh, CancellationToken cancellationToken)
    {
        RequireSameMember(companyId, actor, cancellationToken);
        var scope = fresh
            ? await revalidation.RevalidatePermissionScopeAsync(Permission, companyId, cancellationToken)
            : await authorization.GetPermissionScopeAsync(Permission, companyId, cancellationToken);
        RequireSameMember(companyId, actor, cancellationToken);
        return scope is { IsGranted: true, IsCompanyWide: true } ? scope : throw new UnauthorizedAccessException();
    }

    private Task<CommandExecution?> FindExecutionAsync(string keyHash, CancellationToken cancellationToken) =>
        database.CommandExecutions.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == Command
            && x.IdempotencyKeyHash == keyHash, cancellationToken);

    private void AddExecution(CompanyPolicyCommandAnswerV1 answer, string keyHash, string requestHash, SettingsCommandMetadataV1 metadata) =>
        database.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(Guid.NewGuid(), metadata.CompanyId,
            Command, keyHash, requestHash, metadata.ActorId, answer.Code ?? "Succeeded", answer.StatusCode,
            JsonSerializer.Serialize(answer, Json), metadata.CorrelationId, clock.GetUtcNow(), 1)));

    private static CompanyPolicyCommandResultV1 Replay(CommandExecution existing, string requestHash, SettingsCommandMetadataV1 metadata)
    {
        if (existing.ActorId != metadata.ActorId || existing.RequestHash != requestHash)
            return Result(new CompanyPolicyCommandAnswerV1(409, GoodsReceiptOverdeliveryPolicyCodesV1.IdempotencyConflict, "İşlem anahtarı kullanılmış.",
                "Bu Idempotency-Key başka bir istekle kullanıldı."), metadata);
        var answer = JsonSerializer.Deserialize<CompanyPolicyCommandAnswerV1>(existing.ResponseJson, Json);
        if (answer is null || answer.StatusCode != existing.HttpStatusCode
            || (answer.Code ?? "Succeeded") != existing.Outcome
            || !(answer.StatusCode == 204 && answer.Code is null
                 || answer.StatusCode == 409 && answer.Code == GoodsReceiptOverdeliveryPolicyCodesV1.VersionConflict))
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProfileInvalid);
        return new CompanyPolicyCommandResultV1(answer, true, existing.OriginalCorrelationId);
    }

    private static void Validate(GoodsReceiptOverdeliveryPolicyRow row, Guid companyId)
    {
        if (row.CompanyId != companyId || row.PolicyId == Guid.Empty || row.Version < 1
            || !GoodsReceiptOverdeliveryPolicyRulesV1.IsPair(row.WarningPercent, row.ApprovalPercent)
            || string.IsNullOrWhiteSpace(row.PublishedBy) || row.PublishedBy.Length > 128
            || row.PublishedAtUtc.Offset != TimeSpan.Zero || row.PublishedAtUtc == default
            || string.IsNullOrWhiteSpace(row.Reason) || row.Reason.Length > GoodsReceiptOverdeliveryPolicyRulesV1.MaximumReasonLength)
            throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProfileInvalid);
    }

    private static GoodsReceiptOverdeliveryPolicyVersionViewV1 View(GoodsReceiptOverdeliveryPolicyRow row) =>
        new GoodsReceiptOverdeliveryPolicyVersionViewV1(row.PolicyId, GoodsReceiptOverdeliveryPolicyRulesV1.Text(row.Version),
            GoodsReceiptOverdeliveryPolicyRulesV1.Text(row.WarningPercent), GoodsReceiptOverdeliveryPolicyRulesV1.Text(row.ApprovalPercent),
            row.PublishedBy, row.PublishedAtUtc, row.Reason);

    private static async Task<T> ReadStoreAsync<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        { throw new SettingsPrerequisiteException(GoodsReceiptOverdeliveryPolicyCodesV1.ProviderUnavailable); }
    }

    private static CompanyPolicyCommandResultV1 Result(CompanyPolicyCommandAnswerV1 answer, SettingsCommandMetadataV1 metadata) =>
        new CompanyPolicyCommandResultV1(answer, false, metadata.CorrelationId);
    private static CompanyPolicyCommandAnswerV1 Invalid(string detail) =>
        new CompanyPolicyCommandAnswerV1(400, GoodsReceiptOverdeliveryPolicyCodesV1.RequestInvalid, "İstek geçersiz.", detail);
    private static CompanyPolicyCommandAnswerV1 Conflict() => new CompanyPolicyCommandAnswerV1(409, GoodsReceiptOverdeliveryPolicyCodesV1.VersionConflict,
        "Kayıt değişmiş.", "Güncel eşik sürümünü okuyup yeniden deneyin.");
}
