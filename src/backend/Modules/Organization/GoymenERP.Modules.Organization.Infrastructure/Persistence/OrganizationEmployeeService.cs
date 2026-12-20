using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D142 (Sinan #1189 7874130749): the company's minimal employee list, for expense claims and work advances a
/// finance person records on behalf of an employee who has no ERP user. Module placement is an implementation detail
/// (reversible). Personal data is minimal: code, display name, optional ERP user link, active. Company-scoped,
/// <see cref="OrganizationEmployeePermissionManifestV1.Manage"/> company-wide (granted to no role), reason, Idempotency-Key,
/// expected version, one audit per real change; nothing is deleted. A linked user must be an active member of the company
/// (asked through <see cref="IOrganizationEmployeeUserSourceV1"/>, fail closed) and is linked to at most one active employee.
/// </summary>
internal sealed class OrganizationEmployeeService(
    OrganizationDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorizationService authorization,
    IErpAuthorityRevalidationService revalidation,
    IAuditEventCollector auditEvents,
    IOrganizationEmployeeUserSourceV1 users,
    TimeProvider timeProvider,
    ILogger<OrganizationEmployeeService> logger) : IOrganizationEmployeeServiceV1
{
    private const int CommandExecutionSchemaVersion = 1;
    private const string EntityType = "Organization.Employee";
    private const string CreateCommandName = "organization.employee.create.v1";
    private const string RecordCommandName = "organization.employee.record.v1";
    private const string CreatedEvent = "organization.employee.created.v1";
    private const string RecordedEvent = "organization.employee.recorded.v1";
    private const string Permission = OrganizationEmployeePermissionManifestV1.Manage;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<OrganizationEmployeeListViewV1> ListAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(Permission, companyId, cancellationToken);
        var snapshots = await ReadAsync(() => OrganizationEmployeeReads.LoadAsync(dbContext, cancellationToken));
        var linked = snapshots.Select(snapshot => Latest(snapshot).UserId).OfType<Guid>().Distinct().ToArray();
        var names = new Dictionary<Guid, string>();
        // The directory answers at most a batch of ids per call; a directory failure leaves the names out, never the list.
        foreach (var batch in linked.Chunk(OrganizationEmployeeInputLimitsV1.UserChoicePageSize))
        {
            if (await users.ResolveAsync(companyId, currentUser.UserId!, batch, cancellationToken) is not { } resolved)
            {
                names.Clear();
                break;
            }

            foreach (var (id, displayName) in resolved)
                names[id] = displayName;
        }

        await RequireStillAsync(Permission, companyId, cancellationToken);
        return new OrganizationEmployeeListViewV1(snapshots.Select(snapshot =>
        {
            var latest = Latest(snapshot);
            var displayName = latest.UserId is { } userId && names.TryGetValue(userId, out var found) ? found : null;
            return new OrganizationEmployeeViewV1(snapshot.Employee.Id, snapshot.Employee.Code, latest.Name, latest.UserId,
                displayName, latest.Active, Text(latest.Version), latest.RecordedBy, latest.RecordedAtUtc);
        }).ToArray());
    }

    public async Task<OrganizationEmployeeUserChoicesViewV1> SearchUsersAsync(string? query,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(Permission, companyId, cancellationToken);
        var trimmed = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        if (trimmed is { Length: > OrganizationEmployeeInputLimitsV1.UserQueryMaximumLength } || trimmed?.Any(char.IsControl) == true)
        {
            throw new ArgumentOutOfRangeException(nameof(query), "Kullanıcı araması geçersiz.");
        }

        var answer = await users.SearchAsync(companyId, currentUser.UserId!, trimmed, cancellationToken)
            ?? throw new OrganizationEmployeeUnavailableException();
        await RequireStillAsync(Permission, companyId, cancellationToken);
        return answer;
    }

    public async Task<OrganizationEmployeeCommandResultV1> CreateAsync(CreateOrganizationEmployeeRequestV1 request,
        OrganizationEmployeeCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (!IsCode(request.Code))
        {
            return Unstored(Answers.Invalid($"Kod zorunludur: en fazla {OrganizationEmployeeInputLimitsV1.CodeMaximumLength.ToString(CultureInfo.InvariantCulture)} karakter; büyük harf (A-Z), rakam, nokta, alt çizgi veya tire; harf ya da rakamla başlar."), metadata);
        }

        if (Shape(request.Name, request.UserId, request.Reason, out var name, out var reason) is { } refusal)
        {
            return Unstored(refusal, metadata);
        }

        var code = request.Code!;
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { Code = code, Name = name, request.UserId, Reason = reason });
        if (await FindExecutionAsync(CreateCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("create", metadata, null, Replay(existing, requestHash, metadata));
        }

        if (await ReadAsync(() => dbContext.Employees.AsNoTracking().AnyAsync(row => row.Code == code, cancellationToken)))
        {
            return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, Answers.CodeConflict(), keyHash,
                requestHash, metadata, Permission, companyId, cancellationToken));
        }

        // A linked user is checked and written under the (company, user) lock: at most one active employee per user.
        return await UnderUserLockAsync(companyId, request.UserId, async () =>
        {
            if (request.UserId is { } userId
                && await UserRefusalAsync(companyId, metadata.ActorId, userId, null, cancellationToken) is { } userRefusal)
            {
                return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, userRefusal, keyHash, requestHash,
                    metadata, Permission, companyId, cancellationToken));
            }

            var now = timeProvider.GetUtcNow();
            var row = new EmployeeRow { CompanyId = companyId, Id = Guid.NewGuid(), Code = code, CreatedAtUtc = now, CreatedBy = metadata.ActorId };
            var version = new EmployeeVersionRow
            {
                CompanyId = companyId,
                EmployeeId = row.Id,
                Version = 1,
                Name = name,
                UserId = request.UserId,
                Active = true,
                RecordedAtUtc = now,
                RecordedBy = metadata.ActorId,
                Reason = reason,
            };
            dbContext.Employees.Add(row);
            dbContext.EmployeeVersions.Add(version);
            Audit(CreatedEvent, "Create", companyId, row.Id, null, 1, scope, "{}", Image(row, version), reason,
                "Çalışan kaydı açıldı; gerekçe kayıt içeriğindedir", metadata);
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("create", metadata, row.Id, await SaveChangeAsync(CreateCommandName, Answers.NoContent(), keyHash,
                requestHash, metadata, Answers.CodeConflict(), Permission, companyId, cancellationToken));
        }, cancellationToken);
    }

    public async Task<OrganizationEmployeeCommandResultV1> RecordAsync(Guid employeeId, RecordOrganizationEmployeeRequestV1 request,
        OrganizationEmployeeCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (employeeId == Guid.Empty)
        {
            return Unstored(Answers.Invalid("Çalışan kimliği zorunludur."), metadata);
        }

        if (!TryParseVersion(request.ExpectedVersion, 1, out var expectedVersion))
        {
            return Unstored(Answers.Invalid("Beklenen sürüm (pozitif tam sayı metni) zorunludur."), metadata);
        }

        if (request.Active is not { } active)
        {
            return Unstored(Answers.Invalid("Etkinlik durumu (true/false) zorunludur."), metadata);
        }

        if (Shape(request.Name, request.UserId, request.Reason, out var name, out var reason) is { } refusal)
        {
            return Unstored(refusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            EmployeeId = employeeId,
            ExpectedVersion = expectedVersion,
            Name = name,
            request.UserId,
            Active = active,
            Reason = reason,
        });
        if (await FindExecutionAsync(RecordCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("record", metadata, employeeId, Replay(existing, requestHash, metadata));
        }

        var snapshot = await ReadAsync(() => OrganizationEmployeeReads.LoadOneAsync(dbContext, employeeId, cancellationToken));
        if (snapshot is null)
        {
            return Done("record", metadata, employeeId, await StoreRefusalAsync(RecordCommandName, Answers.NotFound(), keyHash,
                requestHash, metadata, Permission, companyId, cancellationToken));
        }

        var current = Latest(snapshot);
        if (current.Version != expectedVersion)
        {
            return Done("record", metadata, employeeId, await StoreRefusalAsync(RecordCommandName, Answers.VersionConflict(),
                keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        if (current.Active == active && current.UserId == request.UserId && string.Equals(current.Name, name, StringComparison.Ordinal))
        {
            return Done("record", metadata, employeeId, await StoreRefusalAsync(RecordCommandName, Answers.NoContent(), keyHash,
                requestHash, metadata, Permission, companyId, cancellationToken));
        }

        // A new or reactivated link is checked and written under the (company, user) lock.
        return await UnderUserLockAsync(companyId, request.UserId is { } linkedUser && active && (linkedUser != current.UserId || !current.Active) ? linkedUser : null, async () =>
        {
            // A new link, or an active employee keeping a link while being reactivated, is checked again; an unchanged link on an
            // employee that stays as it was is kept.
            if (request.UserId is { } userId && active && (userId != current.UserId || !current.Active)
                && await UserRefusalAsync(companyId, metadata.ActorId, userId, employeeId, cancellationToken) is { } userRefusal)
            {
                return Done("record", metadata, employeeId, await StoreRefusalAsync(RecordCommandName, userRefusal, keyHash,
                    requestHash, metadata, Permission, companyId, cancellationToken));
            }

            var next = new EmployeeVersionRow
            {
                CompanyId = companyId,
                EmployeeId = employeeId,
                Version = checked(current.Version + 1),
                Name = name,
                UserId = request.UserId,
                Active = active,
                RecordedAtUtc = timeProvider.GetUtcNow(),
                RecordedBy = metadata.ActorId,
                Reason = reason,
            };
            dbContext.EmployeeVersions.Add(next);
            Audit(RecordedEvent, "RecordVersion", companyId, employeeId, current.Version, next.Version, scope,
                JsonSerializer.Serialize(Image(snapshot.Employee, current), Json), Image(snapshot.Employee, next), reason,
                "Çalışan kaydının yeni sürümü kaydedildi; gerekçe kayıt içeriğindedir", metadata);
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("record", metadata, employeeId, await SaveChangeAsync(RecordCommandName, Answers.NoContent(), keyHash,
                requestHash, metadata, Answers.VersionConflict(), Permission, companyId, cancellationToken));
        }, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="body"/> in one transaction holding the (company, user) application lock (see
    /// <see cref="EmployeeUserLinkLock"/>); without a user to link it runs as before. Reads after the lock see the last
    /// committed links; the save and the terminal answer commit together. Any failure rolls back (503).
    /// </summary>
    private async Task<OrganizationEmployeeCommandResultV1> UnderUserLockAsync(Guid companyId, Guid? userId,
        Func<Task<OrganizationEmployeeCommandResultV1>> body, CancellationToken cancellationToken)
    {
        if (userId is not { } user)
        {
            return await body();
        }

        IDbContextTransaction transaction;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new OrganizationEmployeeUnavailableException();
        }

        await using (transaction)
        {
            try
            {
                await EmployeeUserLinkLock.AcquireAsync(dbContext.Database.GetDbConnection(), transaction.GetDbTransaction(),
                    companyId, user, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OrganizationEmployeeUnavailableException)
            {
                throw new OrganizationEmployeeUnavailableException();
            }

            var result = await body();
            try
            {
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                dbContext.ChangeTracker.Clear();
                throw new OrganizationEmployeeUnavailableException();
            }

            return result;
        }
    }

    private async Task<OrganizationEmployeeCommandAnswerV1?> UserRefusalAsync(Guid companyId, string actorId, Guid userId,
        Guid? exceptEmployeeId, CancellationToken cancellationToken)
    {
        bool? member;
        try
        {
            member = await users.IsActiveMemberAsync(companyId, actorId, userId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException)
        {
            member = null;
        }

        if (member is null)
        {
            throw new OrganizationEmployeeUnavailableException();
        }

        if (member is false)
        {
            return Answers.UserInvalid();
        }

        var snapshots = await ReadAsync(() => OrganizationEmployeeReads.LoadAsync(dbContext, cancellationToken));
        return snapshots.Any(snapshot => snapshot.Employee.Id != exceptEmployeeId
            && Latest(snapshot) is { Active: true } latest && latest.UserId == userId)
            ? Answers.UserAlreadyLinked()
            : null;
    }

    private static OrganizationEmployeeCommandAnswerV1? Shape(string? name, Guid? userId, string? reason, out string normalizedName,
        out string normalizedReason)
    {
        normalizedName = name?.Trim() ?? string.Empty;
        normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedName.Length is 0 or > OrganizationEmployeeInputLimitsV1.NameMaximumLength || normalizedName.Any(char.IsControl))
        {
            return Answers.Invalid($"Ad zorunludur: 1-{OrganizationEmployeeInputLimitsV1.NameMaximumLength.ToString(CultureInfo.InvariantCulture)} karakter, kontrol karakteri içermez.");
        }

        if (userId == Guid.Empty)
        {
            return Answers.Invalid("Kullanıcı kimliği boş olamaz; bağ yoksa alan gönderilmez.");
        }

        if (normalizedReason.Length == 0)
        {
            return Answers.Problem(400, OrganizationEmployeeProblemCodesV1.ReasonRequired, "Gerekçe gerekli.",
                "Bu değişiklik için gerekçe zorunludur.");
        }

        return normalizedReason.Length > OrganizationEmployeeInputLimitsV1.ReasonMaximumLength
            ? Answers.Invalid($"Gerekçe en fazla {OrganizationEmployeeInputLimitsV1.ReasonMaximumLength.ToString(CultureInfo.InvariantCulture)} karakter olabilir.")
            : null;
    }

    internal static bool IsCode(string? code) =>
        !string.IsNullOrEmpty(code) && code.Length <= OrganizationEmployeeInputLimitsV1.CodeMaximumLength
        && code[0] is >= 'A' and <= 'Z' or >= '0' and <= '9'
        && code.All(character => character is >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-');

    private static object Image(EmployeeRow employee, EmployeeVersionRow version) => new
    {
        employee.Id,
        employee.Code,
        version.Version,
        version.Name,
        version.UserId,
        version.Active,
    };

    private static EmployeeVersionRow Latest(EmployeeSnapshot snapshot) =>
        snapshot.Latest is { Version: > 0 } latest && !string.IsNullOrWhiteSpace(latest.Name)
            ? latest
            : throw new OrganizationEmployeeUnavailableException();

    private Guid RequireContextCompany()
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new UnauthorizedAccessException();
        }

        return companyContext.CompanyId;
    }

    private async Task<PermissionScope> RequireAsync(string permission, Guid companyId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }

        var scope = await authorization.GetPermissionScopeAsync(permission, companyId, cancellationToken);
        return scope is { IsGranted: true, IsCompanyWide: true } ? scope : throw new UnauthorizedAccessException();
    }

    /// <summary>The same measurement, fresh from the authority rows (a grant revoked meanwhile is seen).</summary>
    private async Task RequireStillAsync(string permission, Guid companyId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }

        var scope = await revalidation.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (scope is not { IsGranted: true, IsCompanyWide: true })
        {
            throw new UnauthorizedAccessException();
        }
    }

    private async Task RequireStillAsync(string permission, Guid companyId, OrganizationEmployeeCommandMetadataV1 metadata,
        CancellationToken cancellationToken)
    {
        RequireCommandContext();
        await RequireStillAsync(permission, companyId, cancellationToken);
        RequireCommandContext();

        void RequireCommandContext()
        {
            if (!currentUser.IsAuthenticated || !companyContext.IsResolved || companyContext.CompanyId != companyId
                || metadata.CompanyId != companyId
                || !currentUser.CanAccessCompany(companyId)
                || !string.Equals(currentUser.UserId, metadata.ActorId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException();
        }
    }

    /// <summary>A read of the store; an unreadable store is <c>organization_employee_unavailable</c> (503), never a 500.</summary>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OrganizationEmployeeUnavailableException)
        {
            throw new OrganizationEmployeeUnavailableException();
        }
    }

    private void ValidateMetadata(OrganizationEmployeeCommandMetadataV1 metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!companyContext.IsResolved || metadata.CompanyId != companyContext.CompanyId
            || !string.Equals(metadata.ActorId, currentUser.UserId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey))
        {
            throw new InvalidOperationException("Çalışan komut bağlamı geçersiz.");
        }
    }

    private Task<CommandExecution?> FindExecutionAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) =>
        ReadAsync(() => dbContext.CommandExecutions.AsNoTracking()
            .SingleOrDefaultAsync(execution => execution.CommandName == commandName && execution.IdempotencyKeyHash == keyHash,
                cancellationToken));

    private static OrganizationEmployeeCommandResultV1 Replay(CommandExecution execution, string requestHash,
        OrganizationEmployeeCommandMetadataV1 metadata)
    {
        if (!string.Equals(execution.ActorId, metadata.ActorId, StringComparison.Ordinal)
            || !string.Equals(execution.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new OrganizationEmployeeCommandResultV1(Answers.Problem(409,
                    OrganizationEmployeeProblemCodesV1.IdempotencyConflict,
                    "İşlem anahtarı kullanılmış.", "Bu Idempotency-Key başka bir istekle kullanıldı."),
                false, metadata.CorrelationId);
        }

        var answer = JsonSerializer.Deserialize<OrganizationEmployeeCommandAnswerV1>(execution.ResponseJson, Json);
        if (answer is null || answer.StatusCode != execution.HttpStatusCode
            || !string.Equals(Outcome(answer), execution.Outcome, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kalıcı idempotency sonucu çalışan komut sözleşmesiyle uyumsuz.");
        }

        return new OrganizationEmployeeCommandResultV1(answer, true, execution.OriginalCorrelationId);
    }

    private void AddExecution(string commandName, OrganizationEmployeeCommandAnswerV1 answer, string keyHash,
        string requestHash, OrganizationEmployeeCommandMetadataV1 metadata) =>
        dbContext.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(
            Guid.NewGuid(),
            metadata.CompanyId,
            commandName,
            keyHash,
            requestHash,
            metadata.ActorId,
            Outcome(answer),
            answer.StatusCode,
            JsonSerializer.Serialize(answer, Json),
            metadata.CorrelationId,
            timeProvider.GetUtcNow(),
            CommandExecutionSchemaVersion)));

    /// <summary>Stores a refusal or no-op (no business change) as the key's terminal answer; a same-key winner replays.</summary>
    private async Task<OrganizationEmployeeCommandResultV1> StoreRefusalAsync(string commandName,
        OrganizationEmployeeCommandAnswerV1 answer, string keyHash, string requestHash, OrganizationEmployeeCommandMetadataV1 metadata,
        string permission, Guid companyId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await RequireStillAsync(permission, companyId, metadata, cancellationToken);
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return new OrganizationEmployeeCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindExecutionAsync(commandName, keyHash, cancellationToken);
            await RequireStillAsync(permission, companyId, metadata, cancellationToken);
            if (winner is null)
            {
                throw new OrganizationEmployeeUnavailableException();
            }

            return Replay(winner, requestHash, metadata);
        }
        catch (Exception exception) when (exception is DbUpdateException or SqlException
            or InvalidOperationException { InnerException: DbUpdateException or SqlException })
        {
            // Infrastructure failures do not decide a business conflict or consume the command key.
            dbContext.ChangeTracker.Clear();
            throw new OrganizationEmployeeUnavailableException();
        }
    }

    /// <summary>
    /// Saves the change with its terminal answer and audit in one unit. A lost race (the code's unique index or the version
    /// primary key) re-reads: a same-key winner replays, otherwise <paramref name="onConflict"/> is stored as the key's answer.
    /// </summary>
    private async Task<OrganizationEmployeeCommandResultV1> SaveChangeAsync(string commandName,
        OrganizationEmployeeCommandAnswerV1 answer, string keyHash, string requestHash, OrganizationEmployeeCommandMetadataV1 metadata,
        OrganizationEmployeeCommandAnswerV1 onConflict, string permission, Guid companyId, CancellationToken cancellationToken)
    {
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return new OrganizationEmployeeCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindExecutionAsync(commandName, keyHash, cancellationToken);
            await RequireStillAsync(permission, companyId, metadata, cancellationToken);
            if (winner is not null)
            {
                return Replay(winner, requestHash, metadata);
            }

            return await StoreRefusalAsync(commandName, onConflict, keyHash, requestHash, metadata,
                permission, companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException or SqlException
            or InvalidOperationException { InnerException: DbUpdateException or SqlException })
        {
            // Infrastructure failures do not decide a business conflict or consume the command key.
            dbContext.ChangeTracker.Clear();
            throw new OrganizationEmployeeUnavailableException();
        }
    }

    private static string Outcome(OrganizationEmployeeCommandAnswerV1 answer) => answer.Code ?? answer.StatusCode switch
    {
        204 => "Succeeded",
        _ => "Refused",
    };

    /// <summary>
    /// One audit event under the company: the entry as the entity, the previous version in the before-image, the new version
    /// and the person's whole reason in the after-image (<c>reason</c>), a fixed description in the reason column.
    /// </summary>
    private void Audit(string eventName, string action, Guid companyId, Guid entryId, long? versionBefore, long versionAfter,
        PermissionScope scope, string beforeJson, object after, string reason, string description,
        OrganizationEmployeeCommandMetadataV1 metadata) =>
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            eventName,
            EntityType,
            entryId.ToString("D"),
            action,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            metadata.ActorId,
            Permission,
            scope.RoleCodes,
            beforeJson,
            AfterJson(after, reason),
            description,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));

    private static string AfterJson(object after, string reason)
    {
        var node = JsonSerializer.SerializeToNode(after, Json)!.AsObject();
        node["reason"] = reason;
        return node.ToJsonString(Json);
    }

    private OrganizationEmployeeCommandResultV1 Done(string command, OrganizationEmployeeCommandMetadataV1 metadata,
        Guid? employeeId, OrganizationEmployeeCommandResultV1 result)
    {
        logger.LogInformation(
            "Organization employee command completed. Command={Command} CompanyId={CompanyId} EmployeeId={EmployeeId} ActorId={ActorId} CorrelationId={CorrelationId} Status={Status} Code={Code} IsReplay={IsReplay}",
            command, metadata.CompanyId, employeeId, metadata.ActorId, metadata.CorrelationId,
            result.Answer.StatusCode, result.Answer.Code, result.IsReplay);
        return result;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A version as decimal text: digits only, no sign, no leading zero (other than "0"), within Int64.</summary>
    private static bool TryParseVersion(string? text, long minimum, out long version)
    {
        version = 0;
        return !string.IsNullOrEmpty(text) && text.All(char.IsAsciiDigit) && (text.Length == 1 || text[0] != '0')
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= minimum;
    }


    private static OrganizationEmployeeCommandResultV1 Unstored(OrganizationEmployeeCommandAnswerV1 answer,
        OrganizationEmployeeCommandMetadataV1 metadata) =>
        new OrganizationEmployeeCommandResultV1(answer, false, metadata.CorrelationId);

    private static class Answers
    {
        public static OrganizationEmployeeCommandAnswerV1 NoContent() =>
            new OrganizationEmployeeCommandAnswerV1(204, null, "Kaydedildi.", "Değişiklik kaydedildi.");

        public static OrganizationEmployeeCommandAnswerV1 Invalid(string detail) =>
            Problem(400, OrganizationEmployeeProblemCodesV1.RequestInvalid, "İstek geçersiz.", detail);

        public static OrganizationEmployeeCommandAnswerV1 CodeConflict() =>
            Problem(409, OrganizationEmployeeProblemCodesV1.CodeConflict, "Kod kullanılıyor.",
                "Bu şirkette aynı kodla bir çalışan zaten var; kod değiştirilemez.");

        public static OrganizationEmployeeCommandAnswerV1 NotFound() =>
            Problem(404, OrganizationEmployeeProblemCodesV1.NotFound, "Çalışan bulunamadı.", "Bu şirkette böyle bir çalışan yok.");

        public static OrganizationEmployeeCommandAnswerV1 UserInvalid() =>
            Problem(409, OrganizationEmployeeProblemCodesV1.UserInvalid, "Kullanıcı geçersiz.",
                "Bağlanan kullanıcı bu şirketin etkin bir üyesi olmalıdır.");

        public static OrganizationEmployeeCommandAnswerV1 UserAlreadyLinked() =>
            Problem(409, OrganizationEmployeeProblemCodesV1.UserAlreadyLinked, "Kullanıcı başka çalışana bağlı.",
                "Bu kullanıcı bu şirkette etkin başka bir çalışana bağlı.");

        public static OrganizationEmployeeCommandAnswerV1 VersionConflict() =>
            Problem(409, OrganizationEmployeeProblemCodesV1.VersionConflict, "Kayıt değişmiş.",
                "Kayıt siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.");

        public static OrganizationEmployeeCommandAnswerV1 Problem(int status, string code, string title, string detail) =>
            new OrganizationEmployeeCommandAnswerV1(status, code, title, detail);
    }
}
