using System.Globalization;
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
/// İP-15 / FNS-D145 (YOL-D72): the company's two-level cost centers (department → line/plant) behind
/// <see cref="ISettingsCostCenterReaderV1"/>.
/// <list type="bullet">
/// <item><b>Nothing is chosen here</b>: nothing is seeded (the FNS-D145 department names are entered by the company); no
/// money, limit or approval rule lives on a cost center.</item>
/// <item><b>Company-scoped</b>: every row carries the server-resolved company in its key and under the company query
/// filter; a line's parent is a department of the same company.</item>
/// <item><b>Authority</b>: <see cref="SettingsCostCenterPermissionManifestV1.Manage"/>, company-wide, measured first and
/// re-measured fresh right before every save; granted to no role here (human gate).</item>
/// <item><b>Every command</b> (SAT-D68 precedent): one person, a mandatory reason (≤ 4000), one Idempotency-Key (the stored
/// terminal answer replays; another body under the key is 409), the expected version for a new version,
/// correlation/causation and one audit event per real change (none for a no-op). Nothing is deleted: a cost center is
/// deactivated (ASSUMPTION-IP15-CC-1, reversible: a department with an active line is not deactivated, a line is not
/// (re)activated under an inactive department).</item>
/// </list>
/// </summary>
internal sealed class SettingsCostCenterAdministration(
    SettingsDbContext database,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorizationService authorization,
    IErpAuthorityRevalidationService revalidation,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider,
    ILogger<SettingsCostCenterAdministration> logger) : ISettingsCostCenterAdministrationV1
{
    private const int CommandExecutionSchemaVersion = 1;
    private const string EntityType = "Settings.CostCenter";
    private const string CreateCommandName = "settings.cost-center.create.v1";
    private const string RecordCommandName = "settings.cost-center.record.v1";
    private const string CreatedEvent = "settings.cost-center.created.v1";
    private const string RecordedEvent = "settings.cost-center.recorded.v1";
    private const string Permission = SettingsCostCenterPermissionManifestV1.Manage;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<SettingsCostCenterListViewV1> GetAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(Permission, companyId, cancellationToken);
        var snapshots = await ReadAsync(() => CostCenterReads.LoadAsync(database, cancellationToken));
        await RequireStillAsync(Permission, companyId, cancellationToken);
        var views = snapshots.Select(snapshot =>
        {
            var latest = Latest(snapshot);
            return new SettingsCostCenterViewV1(snapshot.Entry.EntryId, snapshot.Entry.Level, snapshot.Entry.DepartmentKind,
                snapshot.Entry.ParentEntryId,
                snapshot.Entry.Code, latest.Name, latest.Active, Text(latest.Version), latest.RecordedBy,
                latest.RecordedAtUtc);
        }).ToArray();
        return new SettingsCostCenterListViewV1(Ordered(views));
    }

    public async Task<SettingsCostCenterCommandResultV1> CreateAsync(CreateSettingsCostCenterRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (SettingsCostCenterLevelsV1.FromCode(request.Level) is not { } level)
        {
            return Unstored(Answers.Invalid("Seviye zorunludur: \"Department\" (bölüm) veya \"Line\" (hat/tesis)."), metadata);
        }

        var parentShapeValid = level == SettingsCostCenterLevelV1.Department
            ? request.ParentId is null
            : request.ParentId is { } parentCandidate && parentCandidate != Guid.Empty;
        if (!parentShapeValid)
        {
            return Unstored(Answers.Invalid(
                "Bölümün üst kaydı olmaz; hat/tesis için bağlı olduğu bölüm (parentId) zorunludur."), metadata);
        }

        var departmentKind = SettingsCostCenterDepartmentKindsV1.FromCode(request.DepartmentKind);
        var kindShapeValid = level == SettingsCostCenterLevelV1.Department
            ? departmentKind is not null
            : request.DepartmentKind is null;
        if (!kindShapeValid)
        {
            return Unstored(Answers.Invalid(
                "Bölüm türü (departmentKind) bölüm için zorunludur ve şu yediden biridir: Production, Warehouse, Sales, Purchasing, FinanceAccounting, Management, Maintenance (FNS-D145); hat/tesis için gönderilmez."),
                metadata);
        }

        if (!ReferenceListRulesV1.IsCode(request.Code))
        {
            return Unstored(Answers.Invalid(
                $"Kod zorunludur: en fazla {Text(SettingsReferenceListInputLimitsV1.CodeMaximumLength)} karakter; büyük harf (A-Z), rakam, nokta, alt çizgi veya tire; harf ya da rakamla başlar."),
                metadata);
        }

        if (!ReferenceListRulesV1.TryNormalizeName(request.Name, out var name))
        {
            return Unstored(NameInvalid(), metadata);
        }

        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal)
        {
            return Unstored(reasonRefusal, metadata);
        }

        var code = request.Code!;
        var levelCode = SettingsCostCenterLevelsV1.CodeOf(level)!;
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            Level = levelCode,
            DepartmentKind = departmentKind is { } kindForHash ? SettingsCostCenterDepartmentKindsV1.CodeOf(kindForHash) : null,
            request.ParentId,
            Code = code,
            Name = name,
            Reason = reason,
        });
        if (await FindExecutionAsync(CreateCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("create", metadata, null, Replay(existing, requestHash, metadata));
        }

        // A line is added under its department's lock so a concurrent deactivation of the department cannot interleave.
        return await UnderDepartmentLockAsync(companyId, request.ParentId, async () =>
        {
            if (request.ParentId is { } parentId)
            {
                var parentSnapshot = await ReadAsync(() => CostCenterReads.LoadOneAsync(database, parentId, cancellationToken));
                if (parentSnapshot is null
                    || !string.Equals(parentSnapshot.Entry.Level, SettingsCostCenterLevelsV1.DepartmentCode, StringComparison.Ordinal))
                {
                    return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, Answers.ParentInvalid(),
                        keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
                }

                if (!Latest(parentSnapshot).Active)
                {
                    return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, Answers.ParentInactive(),
                        keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
                }
            }

            if (await ReadAsync(() => CostCenterReads.CodeExistsAsync(database, code, cancellationToken)))
            {
                return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, Answers.CodeConflict(),
                    keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
            }

            var now = timeProvider.GetUtcNow();
            var entry = new CostCenterRow
            {
                CompanyId = companyId,
                EntryId = Guid.NewGuid(),
                Level = levelCode,
                DepartmentKind = departmentKind is { } kind ? SettingsCostCenterDepartmentKindsV1.CodeOf(kind) : null,
                ParentEntryId = request.ParentId,
                Code = code,
                CreatedAtUtc = now,
                CreatedBy = metadata.ActorId,
            };
            var version = new CostCenterVersionRow
            {
                CompanyId = companyId,
                EntryId = entry.EntryId,
                Version = 1,
                Name = name,
                Active = true,
                RecordedAtUtc = now,
                RecordedBy = metadata.ActorId,
                Reason = reason,
            };
            database.CostCenters.Add(entry);
            database.CostCenterVersions.Add(version);
            Audit(CreatedEvent, "Create", companyId, entry.EntryId, null, version.Version, Permission, scope, "{}",
                Image(entry, version), reason, "Masraf merkezi oluşturuldu; gerekçe kayıt içeriğindedir", metadata);
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("create", metadata, entry.EntryId, await SaveChangeAsync(CreateCommandName,
                Answers.NoContent(), keyHash, requestHash, metadata, Answers.CodeConflict(), Permission, companyId, cancellationToken));
        }, cancellationToken);
    }

    public async Task<SettingsCostCenterCommandResultV1> RecordAsync(Guid costCenterId,
        RecordSettingsCostCenterRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (costCenterId == Guid.Empty)
        {
            return Unstored(Answers.Invalid("Masraf merkezi kimliği zorunludur."), metadata);
        }

        if (!TryParseVersion(request.ExpectedVersion, 1, out var expectedVersion))
        {
            return Unstored(Answers.Invalid("Beklenen sürüm (pozitif tam sayı metni) zorunludur."), metadata);
        }

        if (!ReferenceListRulesV1.TryNormalizeName(request.Name, out var name))
        {
            return Unstored(NameInvalid(), metadata);
        }

        if (request.Active is not { } active)
        {
            return Unstored(Answers.Invalid("Etkinlik durumu (true/false) zorunludur."), metadata);
        }

        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal)
        {
            return Unstored(reasonRefusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            EntryId = costCenterId,
            ExpectedVersion = expectedVersion,
            Name = name,
            Active = active,
            Reason = reason,
        });
        if (await FindExecutionAsync(RecordCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("record", metadata, costCenterId, Replay(existing, requestHash, metadata));
        }

        var snapshot = await ReadAsync(() => CostCenterReads.LoadOneAsync(database, costCenterId, cancellationToken));
        if (snapshot is null)
        {
            return Done("record", metadata, costCenterId, await StoreRefusalAsync(RecordCommandName,
                Answers.EntryNotFound(), keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        // Deactivating a department and reactivating a line of it are decided under that department's lock, so the check
        // "no active line under an inactive department" (ASSUMPTION-IP15-CC-1) also holds under concurrency.
        var stored = Latest(snapshot);
        var isDepartment = string.Equals(snapshot.Entry.Level, SettingsCostCenterLevelsV1.DepartmentCode, StringComparison.Ordinal);
        Guid? lockedDepartment = isDepartment && stored.Active && !active ? costCenterId
            : !isDepartment && !stored.Active && active ? snapshot.Entry.ParentEntryId
            : null;
        return await UnderDepartmentLockAsync(companyId, lockedDepartment, async () =>
        {
            var current = Latest(snapshot);
            if (current.Version != expectedVersion)
            {
                return Done("record", metadata, costCenterId, await StoreRefusalAsync(RecordCommandName,
                    Answers.VersionConflict(), keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
            }

            if (current.Active == active && string.Equals(current.Name, name, StringComparison.Ordinal))
            {
                return Done("record", metadata, costCenterId, await StoreRefusalAsync(RecordCommandName,
                    Answers.NoContent(), keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
            }

            if (current.Active && !active
                && string.Equals(snapshot.Entry.Level, SettingsCostCenterLevelsV1.DepartmentCode, StringComparison.Ordinal))
            {
                var lines = await ReadAsync(() => CostCenterReads.LinesOfAsync(database, costCenterId, cancellationToken));
                if (lines.Any(line => Latest(line).Active))
                {
                    return Done("record", metadata, costCenterId, await StoreRefusalAsync(RecordCommandName,
                        Answers.HasActiveLines(), keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
                }
            }

            if (!current.Active && active && snapshot.Entry.ParentEntryId is { } parentId)
            {
                var parent = await ReadAsync(() => CostCenterReads.LoadOneAsync(database, parentId, cancellationToken))
                    ?? throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProfileInvalid);
                if (!Latest(parent).Active)
                {
                    return Done("record", metadata, costCenterId, await StoreRefusalAsync(RecordCommandName,
                        Answers.ParentInactive(), keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
                }
            }

            var next = new CostCenterVersionRow
            {
                CompanyId = companyId,
                EntryId = costCenterId,
                Version = checked(current.Version + 1),
                Name = name,
                Active = active,
                RecordedAtUtc = timeProvider.GetUtcNow(),
                RecordedBy = metadata.ActorId,
                Reason = reason,
            };
            database.CostCenterVersions.Add(next);
            Audit(RecordedEvent, "RecordVersion", companyId, costCenterId, current.Version, next.Version, Permission, scope,
                JsonSerializer.Serialize(Image(snapshot.Entry, current), Json), Image(snapshot.Entry, next), reason,
                "Masraf merkezi sürümü kaydedildi; gerekçe kayıt içeriğindedir", metadata);
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("record", metadata, costCenterId, await SaveChangeAsync(RecordCommandName, Answers.NoContent(),
                keyHash, requestHash, metadata, Answers.VersionConflict(), Permission, companyId, cancellationToken));
        }, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="body"/> in one transaction holding the department's application lock (see
    /// <see cref="CostCenterDepartmentLock"/>); without a department it runs as before. The body's reads after the lock see the
    /// last committed state; its single save and the terminal answer commit together. Any failure rolls back (503).
    /// </summary>
    private async Task<SettingsCostCenterCommandResultV1> UnderDepartmentLockAsync(Guid companyId, Guid? departmentId,
        Func<Task<SettingsCostCenterCommandResultV1>> body, CancellationToken cancellationToken)
    {
        if (departmentId is not { } department)
        {
            return await body();
        }

        IDbContextTransaction transaction;
        try
        {
            transaction = await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
        }

        await using (transaction)
        {
            try
            {
                await CostCenterDepartmentLock.AcquireAsync(database.Database.GetDbConnection(), transaction.GetDbTransaction(),
                    companyId, department, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
            {
                throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
            }

            var result = await body();
            try
            {
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                database.ChangeTracker.Clear();
                throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
            }

            return result;
        }
    }

    /// <summary>Departments by code, each followed by its lines by code (the input is already ordered by code).</summary>
    private static SettingsCostCenterViewV1[] Ordered(SettingsCostCenterViewV1[] views)
    {
        var ordered = new List<SettingsCostCenterViewV1>(views.Length);
        foreach (var department in views.Where(view => view.ParentId is null))
        {
            ordered.Add(department);
            ordered.AddRange(views.Where(view => view.ParentId == department.Id));
        }

        if (ordered.Count != views.Length)
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProfileInvalid);
        }

        return ordered.ToArray();
    }

    private static object Image(CostCenterRow entry, CostCenterVersionRow version) => new
    {
        entry.EntryId,
        entry.Level,
        entry.DepartmentKind,
        entry.ParentEntryId,
        entry.Code,
        version.Version,
        version.Name,
        version.Active,
    };

    /// <summary>The latest version of a stored cost center; one without a well-formed version is malformed data.</summary>
    private static CostCenterVersionRow Latest(CostCenterSnapshot snapshot) =>
        snapshot.Latest is { Version: > 0 } latest && ReferenceListRulesV1.IsStoredName(latest.Name)
            && ReferenceListRulesV1.IsCode(snapshot.Entry.Code)
            && SettingsCostCenterLevelsV1.FromCode(snapshot.Entry.Level) is { } level
            && (level == SettingsCostCenterLevelV1.Department
                ? SettingsCostCenterDepartmentKindsV1.FromCode(snapshot.Entry.DepartmentKind) is not null
                : snapshot.Entry.DepartmentKind is null)
            ? latest
            : throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProfileInvalid);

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

    private async Task RequireStillAsync(string permission, Guid companyId, SettingsCommandMetadataV1 metadata,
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

    /// <summary>A read of the store; an unreadable store is <c>settings_provider_unavailable</c> (503), never a 500.</summary>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
        }
    }

    private void ValidateMetadata(SettingsCommandMetadataV1 metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!companyContext.IsResolved || metadata.CompanyId != companyContext.CompanyId
            || !string.Equals(metadata.ActorId, currentUser.UserId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey))
        {
            throw new InvalidOperationException("Ayarlar komut bağlamı geçersiz.");
        }
    }

    private Task<CommandExecution?> FindExecutionAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) =>
        ReadAsync(() => database.CommandExecutions.AsNoTracking()
            .SingleOrDefaultAsync(execution => execution.CommandName == commandName && execution.IdempotencyKeyHash == keyHash,
                cancellationToken));

    private static SettingsCostCenterCommandResultV1 Replay(CommandExecution execution, string requestHash,
        SettingsCommandMetadataV1 metadata)
    {
        if (!string.Equals(execution.ActorId, metadata.ActorId, StringComparison.Ordinal)
            || !string.Equals(execution.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new SettingsCostCenterCommandResultV1(Answers.Problem(409,
                    SettingsCostCenterProblemCodesV1.IdempotencyConflict,
                    "İşlem anahtarı kullanılmış.", "Bu Idempotency-Key başka bir istekle kullanıldı."),
                false, metadata.CorrelationId);
        }

        var answer = JsonSerializer.Deserialize<SettingsCostCenterCommandAnswerV1>(execution.ResponseJson, Json);
        if (answer is null || answer.StatusCode != execution.HttpStatusCode
            || !string.Equals(Outcome(answer), execution.Outcome, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kalıcı idempotency sonucu masraf merkezi komut sözleşmesiyle uyumsuz.");
        }

        return new SettingsCostCenterCommandResultV1(answer, true, execution.OriginalCorrelationId);
    }

    private void AddExecution(string commandName, SettingsCostCenterCommandAnswerV1 answer, string keyHash,
        string requestHash, SettingsCommandMetadataV1 metadata) =>
        database.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(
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
    private async Task<SettingsCostCenterCommandResultV1> StoreRefusalAsync(string commandName,
        SettingsCostCenterCommandAnswerV1 answer, string keyHash, string requestHash, SettingsCommandMetadataV1 metadata,
        string permission, Guid companyId, CancellationToken cancellationToken)
    {
        database.ChangeTracker.Clear();
        await RequireStillAsync(permission, companyId, metadata, cancellationToken);
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return new SettingsCostCenterCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            database.ChangeTracker.Clear();
            var winner = await FindExecutionAsync(commandName, keyHash, cancellationToken);
            await RequireStillAsync(permission, companyId, metadata, cancellationToken);
            if (winner is null)
            {
                throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
            }

            return Replay(winner, requestHash, metadata);
        }
        catch (Exception exception) when (exception is DbUpdateException or SqlException
            or InvalidOperationException { InnerException: DbUpdateException or SqlException })
        {
            // Infrastructure failures do not decide a business conflict or consume the command key.
            database.ChangeTracker.Clear();
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
        }
    }

    /// <summary>
    /// Saves the change with its terminal answer and audit in one unit. A lost race (the code's unique index or the version
    /// primary key) re-reads: a same-key winner replays, otherwise <paramref name="onConflict"/> is stored as the key's answer.
    /// </summary>
    private async Task<SettingsCostCenterCommandResultV1> SaveChangeAsync(string commandName,
        SettingsCostCenterCommandAnswerV1 answer, string keyHash, string requestHash, SettingsCommandMetadataV1 metadata,
        SettingsCostCenterCommandAnswerV1 onConflict, string permission, Guid companyId, CancellationToken cancellationToken)
    {
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return new SettingsCostCenterCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            database.ChangeTracker.Clear();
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
            database.ChangeTracker.Clear();
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.ProviderUnavailable);
        }
    }

    private static string Outcome(SettingsCostCenterCommandAnswerV1 answer) => answer.Code ?? answer.StatusCode switch
    {
        204 => "Succeeded",
        _ => "Refused",
    };

    /// <summary>
    /// One audit event under the company: the entry as the entity, the previous version in the before-image, the new version
    /// and the person's whole reason in the after-image (<c>reason</c>), a fixed description in the reason column.
    /// </summary>
    private void Audit(string eventName, string action, Guid companyId, Guid entryId, long? versionBefore, long versionAfter,
        string permission, PermissionScope scope, string beforeJson, object after, string reason, string description,
        SettingsCommandMetadataV1 metadata) =>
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
            permission,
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

    private SettingsCostCenterCommandResultV1 Done(string command, SettingsCommandMetadataV1 metadata, Guid? costCenterId,
        SettingsCostCenterCommandResultV1 result)
    {
        logger.LogInformation(
            "Settings cost center command completed. Command={Command} CompanyId={CompanyId} CostCenterId={CostCenterId} ActorId={ActorId} CorrelationId={CorrelationId} Status={Status} Code={Code} IsReplay={IsReplay}",
            command, metadata.CompanyId, costCenterId, metadata.ActorId, metadata.CorrelationId,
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

    private static SettingsCostCenterCommandAnswerV1 NameInvalid() =>
        Answers.Invalid(
            $"Ad zorunludur: boşluklar kırpıldıktan sonra 1-{Text(SettingsReferenceListInputLimitsV1.NameMaximumLength)} karakter, kontrol karakteri içermez.");

    private static SettingsCostCenterCommandAnswerV1? ReasonRefusal(string? reason, out string normalized)
    {
        normalized = reason?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            return Answers.Problem(400, SettingsCostCenterProblemCodesV1.ReasonRequired, "Gerekçe gerekli.",
                "Bu değişiklik için gerekçe zorunludur.");
        }

        return normalized.Length > SettingsReferenceListInputLimitsV1.ReasonMaximumLength
            ? Answers.Problem(400, SettingsCostCenterProblemCodesV1.ReasonTooLong, "Gerekçe çok uzun.",
                $"Gerekçe en fazla {Text(SettingsReferenceListInputLimitsV1.ReasonMaximumLength)} karakter olabilir.")
            : null;
    }

    private static SettingsCostCenterCommandResultV1 Unstored(SettingsCostCenterCommandAnswerV1 answer,
        SettingsCommandMetadataV1 metadata) =>
        new SettingsCostCenterCommandResultV1(answer, false, metadata.CorrelationId);

    private static class Answers
    {
        public static SettingsCostCenterCommandAnswerV1 NoContent() =>
            new SettingsCostCenterCommandAnswerV1(204, null, "Kaydedildi.", "Değişiklik kaydedildi.");

        public static SettingsCostCenterCommandAnswerV1 Invalid(string detail) =>
            Problem(400, SettingsCostCenterProblemCodesV1.RequestInvalid, "İstek geçersiz.", detail);

        public static SettingsCostCenterCommandAnswerV1 CodeConflict() =>
            Problem(409, SettingsCostCenterProblemCodesV1.CodeConflict, "Kod kullanılıyor.",
                "Bu şirkette aynı kodla bir masraf merkezi zaten var; kod değiştirilemez, mevcut kaydı güncelleyin.");

        public static SettingsCostCenterCommandAnswerV1 EntryNotFound() =>
            Problem(404, SettingsCostCenterProblemCodesV1.EntryNotFound, "Masraf merkezi bulunamadı.",
                "Bu şirkette böyle bir masraf merkezi yok.");

        public static SettingsCostCenterCommandAnswerV1 ParentInvalid() =>
            Problem(409, SettingsCostCenterProblemCodesV1.ParentInvalid, "Bağlı bölüm geçersiz.",
                "Hat/tesis yalnız bu şirketin bir bölümüne bağlanır.");

        public static SettingsCostCenterCommandAnswerV1 ParentInactive() =>
            Problem(409, SettingsCostCenterProblemCodesV1.ParentInactive, "Bölüm pasif.",
                "Pasif bir bölümün altında etkin hat/tesis olamaz; önce bölümü etkinleştirin.");

        public static SettingsCostCenterCommandAnswerV1 HasActiveLines() =>
            Problem(409, SettingsCostCenterProblemCodesV1.HasActiveLines, "Bölümün etkin hattı var.",
                "Bu bölümün altında etkin hat/tesis var; önce onları pasif yapın.");

        public static SettingsCostCenterCommandAnswerV1 VersionConflict() =>
            Problem(409, SettingsCostCenterProblemCodesV1.VersionConflict, "Kayıt değişmiş.",
                "Kayıt siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.");

        public static SettingsCostCenterCommandAnswerV1 Problem(int status, string code, string title, string detail) =>
            new SettingsCostCenterCommandAnswerV1(status, code, title, detail);
    }
}
