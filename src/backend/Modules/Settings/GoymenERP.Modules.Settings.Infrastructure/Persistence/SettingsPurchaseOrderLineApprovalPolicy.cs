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
/// AG-031 (ALS-D136, ALS-D140): the company registry of the line approval rule: on or off, the limits, the second manager and the
/// departments' responsible people. No compiled or seeded value; a policy that is on is complete. Publication owns a
/// Serializable transaction containing the immutable version, Audit-owner append and terminal idempotency answer.
/// Borrowed/ambient transactions and another operation's pending state are refused without clearing the caller's state.
/// </summary>
public sealed class SettingsPurchaseOrderLineApprovalPolicy(
    SettingsDbContext database, ICompanyContext companyContext, ICurrentUser currentUser,
    IErpAuthorizationService authorization, IErpAuthorityRevalidationService revalidation,
    IAuditEventCollector audit, IAuditTransactionWriterV1 auditWriter, TimeProvider clock,
    ILogger<SettingsPurchaseOrderLineApprovalPolicy> logger, ISettingsGeneralManagerReadPortV1? generalManagers = null)
    : ISettingsPurchaseOrderLineApprovalPolicyProviderV1, ISettingsPurchaseOrderLineApprovalPolicyAdministrationV1
{
    private const string Permission = SettingsPurchaseOrderLineApprovalPolicyPermissionsV1.Manage;
    private const string Command = "settings.purchase-order-line-approval-policy.publish.v1";
    private const string EntityType = "Settings.PurchaseOrderLineApprovalPolicy";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<SettingsPurchaseOrderLineApprovalPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var actor = RequireMember(companyId, cancellationToken);
        var row = await ReadStoreAsync(() => database.PurchaseOrderLineApprovalPolicies.AsNoTracking().Include(x => x.Departments)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(cancellationToken));
        RequireSameMember(companyId, actor, cancellationToken);
        if (row is null) return null;
        Validate(row, companyId);
        return new SettingsPurchaseOrderLineApprovalPolicyV1(companyId, row.PolicyId, row.Version, row.Enabled, row.DepartmentLimit,
            row.InvestmentUpperLimit, row.SecondManagerUserId, Departments(row));
    }

    public async Task<PurchaseOrderLineApprovalPolicyViewV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        var actor = RequireMember(companyId, cancellationToken);
        await RequirePermissionAsync(companyId, actor, fresh: false, cancellationToken);
        var rows = await ReadStoreAsync(() => database.PurchaseOrderLineApprovalPolicies.AsNoTracking().Include(x => x.Departments)
            .OrderByDescending(x => x.Version).ToArrayAsync(cancellationToken));
        await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken);
        foreach (var row in rows) Validate(row, companyId);
        var versions = rows.Select(View).ToArray();
        return new PurchaseOrderLineApprovalPolicyViewV1(companyId, versions.FirstOrDefault()?.Version ?? "0", versions.FirstOrDefault(), versions);
    }

    public async Task<CompanyPolicyCommandResultV1> PublishAsync(PublishPurchaseOrderLineApprovalPolicyRequestV1 request,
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
        if (!PurchaseOrderLineApprovalPolicyRulesV1.TryVersion(request.ExpectedVersion, out var expected)
            || !PurchaseOrderLineApprovalPolicyRulesV1.TryLimit(request.DepartmentLimit, out var departmentLimit)
            || !PurchaseOrderLineApprovalPolicyRulesV1.TryLimit(request.InvestmentUpperLimit, out var investmentUpperLimit)
            || request.SecondManagerUserId == Guid.Empty || !PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments(request.Departments ?? [])
            || reason.Length is 0 or > PurchaseOrderLineApprovalPolicyRulesV1.MaximumReasonLength)
            return Result(Invalid("Beklenen sürüm ve gerekçe zorunludur; limitler sıfır veya üstünde, en çok 2 ondalık basamaklı TL tutarıdır (KDV hariç); her bölümün kendi adı olur."), metadata);
        var departments = (request.Departments ?? []).OrderBy(item => item.DepartmentId).ToArray();
        if (request.Enabled && !PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(departmentLimit, investmentUpperLimit, request.SecondManagerUserId, departments))
            return Result(Refused(PurchaseOrderLineApprovalPolicyCodesV1.Incomplete, "Satır onayı açılamaz.",
                "Bölüm limiti, yatırım üst limiti, ikinci yönetici ve her bölümün sorumlusu girilmelidir."), metadata);
        // Asked whether the rule is on or off, so that turning it on later finds no such pair already saved.
        if (request.SecondManagerUserId is { } secondManager && await IsGeneralManagerAsync(companyId, secondManager, cancellationToken))
            return Result(Refused(PurchaseOrderLineApprovalPolicyCodesV1.SecondManagerIsGeneralManager, "İkinci yönetici Genel Müdür olamaz.",
                "Yatırım satırının iki onayını iki ayrı kişi verir; Genel Müdür dışında birini seçin."), metadata);

        // Refuse BEFORE acquiring/clearing anything owned by the caller, including a pending Audit batch.
        if (database.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || database.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts)
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProviderUnavailable);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { ExpectedVersion = expected,
            request.Enabled, DepartmentLimit = PurchaseOrderLineApprovalPolicyRulesV1.Text(departmentLimit),
            InvestmentUpperLimit = PurchaseOrderLineApprovalPolicyRulesV1.Text(investmentUpperLimit), request.SecondManagerUserId,
            Departments = departments, Reason = reason });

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
            var latest = await database.PurchaseOrderLineApprovalPolicies.AsNoTracking().Include(x => x.Departments)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(cancellationToken);
            if (latest is not null) Validate(latest, companyId);
            CompanyPolicyCommandAnswerV1 answer;
            if (expected != (latest?.Version ?? 0)) answer = Conflict();
            else
            {
                answer = new CompanyPolicyCommandAnswerV1(204, null, "Yayımlandı.", "Satır onayı kuralı yayımlandı.");
                if (latest is null || latest.Enabled != request.Enabled || latest.DepartmentLimit != departmentLimit
                    || latest.InvestmentUpperLimit != investmentUpperLimit || latest.SecondManagerUserId != request.SecondManagerUserId
                    || !Departments(latest).SequenceEqual(departments))
                {
                    var row = new PurchaseOrderLineApprovalPolicyRow { CompanyId = companyId,
                        PolicyId = Guid.NewGuid(), Version = checked(expected + 1), Enabled = request.Enabled,
                        DepartmentLimit = departmentLimit, InvestmentUpperLimit = investmentUpperLimit, SecondManagerUserId = request.SecondManagerUserId,
                        PublishedBy = actor, PublishedAtUtc = clock.GetUtcNow(), Reason = reason,
                        Departments = [.. departments.Select(item => new PurchaseOrderLineApprovalDepartmentRow { CompanyId = companyId,
                            Version = expected + 1, DepartmentId = item.DepartmentId, Name = item.Name, ResponsibleUserId = item.ResponsibleUserId })] };
                    Validate(row, companyId);
                    database.PurchaseOrderLineApprovalPolicies.Add(row);
                    audit.Enqueue(new AuditEventDraft(companyId, "settings.purchase-order-line-approval-policy.published.v1",
                        EntityType, row.PolicyId.ToString("D"), "PublishVersion", latest?.Version, row.Version,
                        AuditActorTypes.User, actor, Permission,
                        (await RequirePermissionAsync(companyId, actor, fresh: true, cancellationToken)).RoleCodes,
                        latest is null ? "{}" : JsonSerializer.Serialize(View(latest), Json),
                        JsonSerializer.Serialize(View(row), Json), "Satınalma siparişi satır onayı kuralının sürümü yayımlandı; gerekçe kayıt içeriğindedir",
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
            logger.LogInformation("Purchase order line approval policy publication completed. Status={Status} CorrelationId={CorrelationId}",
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
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProviderUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException
                                         and not SettingsPrerequisiteException)
        {
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProviderUnavailable);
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
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.AccessDenied);
        return currentUser.UserId;
    }

    private void RequireSameMember(Guid companyId, string actor, CancellationToken cancellationToken)
    {
        if (!string.Equals(RequireMember(companyId, cancellationToken), actor, StringComparison.Ordinal))
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.AccessDenied);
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
            return Result(new CompanyPolicyCommandAnswerV1(409, PurchaseOrderLineApprovalPolicyCodesV1.IdempotencyConflict, "İşlem anahtarı kullanılmış.",
                "Bu Idempotency-Key başka bir istekle kullanıldı."), metadata);
        var answer = JsonSerializer.Deserialize<CompanyPolicyCommandAnswerV1>(existing.ResponseJson, Json);
        if (answer is null || answer.StatusCode != existing.HttpStatusCode
            || (answer.Code ?? "Succeeded") != existing.Outcome
            || !(answer.StatusCode == 204 && answer.Code is null
                 || answer.StatusCode == 409 && answer.Code == PurchaseOrderLineApprovalPolicyCodesV1.VersionConflict))
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProfileInvalid);
        return new CompanyPolicyCommandResultV1(answer, true, existing.OriginalCorrelationId);
    }

    private static void Validate(PurchaseOrderLineApprovalPolicyRow row, Guid companyId)
    {
        if (row.CompanyId != companyId || row.PolicyId == Guid.Empty || row.Version < 1
            || !PurchaseOrderLineApprovalPolicyRulesV1.IsLimit(row.DepartmentLimit) || !PurchaseOrderLineApprovalPolicyRulesV1.IsLimit(row.InvestmentUpperLimit)
            || row.SecondManagerUserId == Guid.Empty || !PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments(Departments(row))
            || (row.Enabled && !PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(row.DepartmentLimit, row.InvestmentUpperLimit, row.SecondManagerUserId, Departments(row)))
            || string.IsNullOrWhiteSpace(row.PublishedBy) || row.PublishedBy.Length > 128
            || row.PublishedAtUtc.Offset != TimeSpan.Zero || row.PublishedAtUtc == default
            || string.IsNullOrWhiteSpace(row.Reason) || row.Reason.Length > PurchaseOrderLineApprovalPolicyRulesV1.MaximumReasonLength)
            throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProfileInvalid);
    }

    private static SettingsPurchaseApprovalDepartmentV1[] Departments(PurchaseOrderLineApprovalPolicyRow row) =>
        [.. row.Departments.OrderBy(item => item.DepartmentId).Select(item => new SettingsPurchaseApprovalDepartmentV1(item.DepartmentId, item.Name, item.ResponsibleUserId))];

    /// <summary>Not wired or not answering is "unknown", and an unknown second manager is not saved.</summary>
    private async Task<bool> IsGeneralManagerAsync(Guid companyId, Guid userId, CancellationToken cancellationToken) => generalManagers is null
        ? throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProviderUnavailable)
        : await ReadStoreAsync(() => generalManagers.IsGeneralManagerAsync(companyId, userId, cancellationToken));

    private static PurchaseOrderLineApprovalPolicyVersionViewV1 View(PurchaseOrderLineApprovalPolicyRow row) =>
        new PurchaseOrderLineApprovalPolicyVersionViewV1(row.PolicyId, PurchaseOrderLineApprovalPolicyRulesV1.Text(row.Version),
            row.Enabled, PurchaseOrderLineApprovalPolicyRulesV1.Text(row.DepartmentLimit), PurchaseOrderLineApprovalPolicyRulesV1.Text(row.InvestmentUpperLimit),
            row.SecondManagerUserId, Departments(row),
            row.PublishedBy, row.PublishedAtUtc, row.Reason);

    private static async Task<T> ReadStoreAsync<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        { throw new SettingsPrerequisiteException(PurchaseOrderLineApprovalPolicyCodesV1.ProviderUnavailable); }
    }

    private static CompanyPolicyCommandResultV1 Result(CompanyPolicyCommandAnswerV1 answer, SettingsCommandMetadataV1 metadata) =>
        new CompanyPolicyCommandResultV1(answer, false, metadata.CorrelationId);
    private static CompanyPolicyCommandAnswerV1 Invalid(string detail) =>
        new CompanyPolicyCommandAnswerV1(400, PurchaseOrderLineApprovalPolicyCodesV1.RequestInvalid, "İstek geçersiz.", detail);
    private static CompanyPolicyCommandAnswerV1 Refused(string code, string title, string detail) => new CompanyPolicyCommandAnswerV1(422, code, title, detail);
    private static CompanyPolicyCommandAnswerV1 Conflict() => new CompanyPolicyCommandAnswerV1(409, PurchaseOrderLineApprovalPolicyCodesV1.VersionConflict,
        "Kayıt değişmiş.", "Güncel sürümü okuyup yeniden deneyin.");
}
