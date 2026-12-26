using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Views;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

internal sealed partial class CounterpartyCommandService(
    CounterpartyDbContext dbContext,
    ICurrentUser currentUser,
    ICompanyContext companyContext,
    IErpAuthorizationService authorizationService,
    IErpAuthorityRevalidationService authorityRevalidationService,
    IAuditEventCollector auditEventCollector,
    ICounterpartyActiveStateCommandProbe activeStateCommandProbe,
    ICounterpartyDeactivationExposureReader deactivationExposureReader,
    ILogger<CounterpartyCommandService> logger,
    TimeProvider timeProvider,
    ISettingsEInvoiceScenarioPolicyProviderV1? eInvoiceScenarioPolicy = null,
    IUserDirectoryReadPortV1? userDirectory = null,
    ICompanyLifecycleReadPortV1? companyLifecycle = null,
    IAuditTransactionWriterV1? identityDecisionAuditWriter = null,
    ICounterpartyMergePurposeAuditReadV1? mergePurposeAudit = null)
    : ICounterpartyCommandService, ICounterpartyContactInformationService
{
    private const int CommandExecutionSchemaVersion = 1;
    private const string CreateCommandName = "counterparty.party.create.v1";
    private const string SetAccountActiveStateCommandName =
        "counterparty.company-account.set-active-state.v1";
    private const string GroupDeactivateCommandName = "counterparty.party.group-deactivate.v1";
    private const string DeactivationWarningScopeCompany = "company";
    private const string DeactivationWarningScopeGroup = "group";

    public async Task<CounterpartyCommandExecution> CreateAsync(
        CreateCounterparty command,
        CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        if (command.HasIdentity)
            return await CreateWithTaxIdentityAsync(command, metadata, cancellationToken);

        var scope = await RequireCompanyWidePermissionAsync(
            ErpPermissions.CounterpartyPartiesCreate,
            cancellationToken);
        var normalized = NormalizeCreate(command);
        var idempotencyKeyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new CreateFingerprint(
            normalized.Kind,
            normalized.LegalName,
            normalized.TradeName,
            normalized.Roles));
        var existingExecution = await FindCommandExecutionAsync(
            CreateCommandName,
            idempotencyKeyHash,
            cancellationToken);
        if (existingExecution is not null)
        {
            return ResolveExistingExecution(existingExecution, requestHash, metadata);
        }

        var partyCode = await AllocatePartyCodeAsync(cancellationToken);
        var party = new Party(
            Guid.NewGuid(),
            partyCode,
            normalized.Kind,
            normalized.LegalName,
            normalized.TradeName);
        // KIM-D63 / YOL-D178: every manually created cari is born a draft. A new card cannot carry an address yet, so it is
        // never complete at creation; only the separate activation (counterparty.parties.activate, complete card) ends it.
        party.MarkAsNewDraft();
        var account = new CompanyPartyAccount(
            Guid.NewGuid(),
            metadata.CompanyId,
            party.Id,
            normalized.Roles);
        dbContext.Parties.Add(party);
        dbContext.CompanyPartyAccounts.Add(account);

        var resource = PartyCoreViewComposer.ComposeAuthorized(
            party,
            [account],
            new HashSet<Guid> { metadata.CompanyId })
            ?? throw new InvalidOperationException("Yeni cari görünümü oluşturulamadı.");
        var response = Responses.Created(resource);

        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.party.created.v1",
            "Counterparty.Party",
            party.Id.ToString("D"),
            "Create",
            EntityVersionBefore: null,
            EntityVersionAfter: party.Version,
            AuditActorTypes.User,
            metadata.ActorId,
            ErpPermissions.CounterpartyPartiesCreate,
            scope.RoleCodes,
            BeforeJson: "{}",
            AfterJson: SerializeCreateAuditSnapshot(party, account),
            Reason: "Cari oluşturma",
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));

        var result = await CompleteCommandAsync(
            CreateCommandName,
            response,
            idempotencyKeyHash,
            requestHash,
            metadata,
            concurrencyContext: null,
            cancellationToken);
        logger.LogInformation(
            "Counterparty create command completed. CompanyId={CompanyId} PartyId={PartyId} ActorId={ActorId} CorrelationId={CorrelationId} Result={Result} IsReplay={IsReplay}",
            metadata.CompanyId,
            party.Id,
            metadata.ActorId,
            metadata.CorrelationId,
            result.Response.Result,
            result.IsReplay);
        return result;
    }

    public async Task<CounterpartyCommandExecution> SetCompanyAccountActiveStateAsync(
        Guid partyId,
        SetCompanyPartyAccountActiveState command,
        CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        var outcome = await ChangeAccountActiveStateAsync(
            partyId,
            command,
            metadata,
            ErpPermissions.CounterpartyAccountsStatusUpdate,
            SetAccountActiveStateCommandName,
            DeactivationWarningScopeCompany,
            cancellationToken);
        return outcome.Execution;
    }

    /// <summary>
    /// ALS-D100: one company's step of the group deactivation. It runs in a scope whose company context is the target
    /// company, under its own command name (so its idempotency keys never collide with the per-company PUT), and checks
    /// <see cref="ErpPermissions.CounterpartyPartiesGroupDeactivate"/> in that company. The ALS-D99 warning, the reason,
    /// the expected version, the audit and the <c>counterparty.party.deactivated.v1</c> event are the per-company ones.
    /// <c>StateChanged</c> is null on a replay or a refusal.
    /// </summary>
    internal Task<CounterpartyAccountActiveStateOutcome> DeactivateForGroupAsync(
        Guid partyId,
        long expectedVersion,
        string reason,
        bool exposureWarningAcknowledged,
        CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        return ChangeAccountActiveStateAsync(
            partyId,
            new SetCompanyPartyAccountActiveState(
                IsActive: false,
                expectedVersion,
                reason,
                exposureWarningAcknowledged),
            metadata,
            ErpPermissions.CounterpartyPartiesGroupDeactivate,
            GroupDeactivateCommandName,
            DeactivationWarningScopeGroup,
            cancellationToken);
    }

    private async Task<CounterpartyAccountActiveStateOutcome> ChangeAccountActiveStateAsync(
        Guid partyId,
        SetCompanyPartyAccountActiveState command,
        CounterpartyCommandMetadata metadata,
        string permission,
        string commandName,
        string deactivationWarningScope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        ValidateReason(command.Reason);
        if (partyId == Guid.Empty)
        {
            throw new ArgumentException("Cari kimliği boş olamaz.", nameof(partyId));
        }

        if (command.ExpectedVersion <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(command),
                "Beklenen sürüm sıfırdan büyük olmalıdır.");
        }

        var scope = await RequireCompanyWidePermissionAsync(
            permission,
            cancellationToken);
        var idempotencyKeyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        // An unacknowledged request keeps the pre-ALS-D99 fingerprint, so answers stored before this change replay unchanged.
        var requestHash = command.ExposureWarningAcknowledged
            ? IdempotencyHash.ComputePayload(new SetAccountActiveStateAcknowledgedFingerprint(
                partyId,
                command.IsActive,
                command.ExpectedVersion,
                command.Reason.Trim(),
                ExposureWarningAcknowledged: true))
            : IdempotencyHash.ComputePayload(new SetAccountActiveStateFingerprint(
                partyId,
                command.IsActive,
                command.ExpectedVersion,
                command.Reason.Trim()));
        var existingExecution = await FindCommandExecutionAsync(
            commandName,
            idempotencyKeyHash,
            cancellationToken);
        if (existingExecution is not null)
        {
            return new CounterpartyAccountActiveStateOutcome(
                ResolveExistingExecution(existingExecution, requestHash, metadata),
                StateChanged: null);
        }

        var account = await dbContext.CompanyPartyAccounts
            .SingleOrDefaultAsync(
                x => x.CompanyId == metadata.CompanyId && x.PartyId == partyId,
                cancellationToken);
        if (account is null)
        {
            return new CounterpartyAccountActiveStateOutcome(
                await CompleteCommandAsync(
                    commandName,
                    Responses.NotFound(),
                    idempotencyKeyHash,
                    requestHash,
                    metadata,
                    concurrencyContext: null,
                    cancellationToken),
                StateChanged: null);
        }

        if (account.Version != command.ExpectedVersion)
        {
            return new CounterpartyAccountActiveStateOutcome(
                await CompleteCommandAsync(
                    commandName,
                    Responses.VersionConflict(command.ExpectedVersion, account.Version),
                    idempotencyKeyHash,
                    requestHash,
                    metadata,
                    concurrencyContext: null,
                    cancellationToken),
                StateChanged: null);
        }

        await activeStateCommandProbe.AfterExpectedVersionValidatedAsync(
            new CounterpartyActiveStateCommandObservation(
                metadata.CompanyId,
                partyId,
                command.ExpectedVersion,
                account.Version,
                metadata.CorrelationId,
                idempotencyKeyHash),
            cancellationToken);

        // ALS-D99: the warning is re-read here, server-side, for the account that is about to become passive; the client's
        // earlier preview is never trusted. Open, unavailable or denied lines need the acknowledgement; they never block.
        CounterpartyDeactivationExposureView? deactivationWarning = null;
        if (!command.IsActive && account.IsActive)
        {
            deactivationWarning = await deactivationExposureReader.ReadAsync(
                metadata.CompanyId,
                metadata.ActorId,
                partyId,
                cancellationToken);
            if (deactivationWarning is null)
            {
                return new CounterpartyAccountActiveStateOutcome(
                    await CompleteCommandAsync(
                        commandName,
                        Responses.NotFound(),
                        idempotencyKeyHash,
                        requestHash,
                        metadata,
                        concurrencyContext: null,
                        cancellationToken),
                    StateChanged: null);
            }

            if (deactivationWarning.AcknowledgementRequired && !command.ExposureWarningAcknowledged)
            {
                // Not stored and not audited: nothing was decided, and the next attempt re-reads the live warning.
                logger.LogInformation(
                    "Counterparty deactivation refused until the warning is acknowledged. CompanyId={CompanyId} PartyId={PartyId} ActorId={ActorId} CorrelationId={CorrelationId} Command={Command}",
                    metadata.CompanyId,
                    partyId,
                    metadata.ActorId,
                    metadata.CorrelationId,
                    commandName);
                return new CounterpartyAccountActiveStateOutcome(
                    new CounterpartyCommandExecution(
                        Responses.DeactivationWarningAcknowledgementRequired(),
                        false,
                        metadata.CorrelationId),
                    StateChanged: null);
            }
        }

        var versionBefore = account.Version;
        var isActiveBefore = account.IsActive;
        if (command.IsActive)
        {
            account.Reactivate();
        }
        else
        {
            account.Deactivate();
        }

        var stateChanged = isActiveBefore != account.IsActive;
        var operation = stateChanged
            ? account.IsActive ? "Activate" : "Deactivate"
            : "NoChange";
        var afterJson = stateChanged && !account.IsActive && deactivationWarning is not null
            ? SerializeDeactivationAuditSnapshot(
                account,
                deactivationWarning,
                command.ExposureWarningAcknowledged,
                deactivationWarningScope)
            : SerializeAccountAuditSnapshot(account, account.IsActive, account.Version);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.company-account.active-state.changed.v1",
            "Counterparty.CompanyPartyAccount",
            account.Id.ToString("D"),
            operation,
            versionBefore,
            account.Version,
            AuditActorTypes.User,
            metadata.ActorId,
            permission,
            scope.RoleCodes,
            SerializeAccountAuditSnapshot(account, isActiveBefore, versionBefore),
            afterJson,
            command.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));
        if (stateChanged && !account.IsActive)
        {
            // F-027: the passive cari's event rides the same save (it is discarded with the change on a conflict).
            EnqueuePartyDeactivatedEvent(account, command.Reason, metadata);
        }

        var result = await CompleteCommandAsync(
            commandName,
            Responses.Succeeded(),
            idempotencyKeyHash,
            requestHash,
            metadata,
            new AccountConcurrencyContext(
                partyId,
                command.ExpectedVersion),
            cancellationToken);
        logger.LogInformation(
            "Counterparty company-account active-state command completed. CompanyId={CompanyId} PartyId={PartyId} ActorId={ActorId} CorrelationId={CorrelationId} Command={Command} Result={Result} IsReplay={IsReplay}",
            metadata.CompanyId,
            partyId,
            metadata.ActorId,
            metadata.CorrelationId,
            commandName,
            result.Response.Result,
            result.IsReplay);
        return new CounterpartyAccountActiveStateOutcome(
            result,
            result.IsReplay || result.Response.Result != CounterpartyCommandResult.Succeeded ? null : stateChanged);
    }

    private async Task<CounterpartyCommandExecution> CompleteCommandAsync(
        string commandName,
        CounterpartyCommandResponse response,
        string idempotencyKeyHash,
        string requestHash,
        CounterpartyCommandMetadata metadata,
        ConcurrencyContext? concurrencyContext,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeSave = null)
    {
        if (mergePurpose is { } merging)
        {
            if (merging.ReadOnly || commandName != ApprovePartyMergeCommandName || merging.CompanyId != metadata.CompanyId
                || merging.ActorId != metadata.ActorId || merging.KeyHash != idempotencyKeyHash || merging.RequestHash != requestHash)
                throw new InvalidOperationException("Birleştirme purpose işlemi başka komut kaydedemez.");
        }
        if (identityDecision is { } decision)
        {
            if (decision.CommandName != commandName)
                throw new InvalidOperationException("An identity decision cannot write another command's receipt.");
            decision.KeyHash = idempotencyKeyHash;
            decision.RequestHash = requestHash;
        }
        if (createWithTaxIdentity is { } atomic && (commandName != CreateCommandName
            || requestHash != atomic.PayloadHash || metadata.CompanyId != atomic.CompanyId
            || idempotencyKeyHash != IdempotencyHash.ComputeKey(metadata.IdempotencyKey)))
            throw new InvalidOperationException("Atomic creation cannot write an unrelated native receipt.");
        dbContext.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(
            Guid.NewGuid(),
            metadata.CompanyId,
            commandName,
            idempotencyKeyHash,
            requestHash,
            metadata.ActorId,
            response.Result.ToString(),
            response.StatusCode,
            createWithTaxIdentity is { } creation ? SerializeAtomicCreateReceipt(response, creation) : JsonSerializer.Serialize(response),
            metadata.CorrelationId,
            DateTimeOffset.UtcNow,
            createWithTaxIdentity is null ? CommandExecutionSchemaVersion : AtomicCreateReceiptSchemaVersion)));

        try
        {
            await MergePurposeFenceAsync(cancellationToken);
            if (identityDecision is { } savingDecision) await savingDecision.Fence(cancellationToken);
            if (createWithTaxIdentity is { } savingCreation) await savingCreation.Fence(cancellationToken);
            if (beforeSave is not null)
            {
                await beforeSave(cancellationToken);
            }

            if (createWithTaxIdentity is { } attemptingCreation) attemptingCreation.SaveAttempted = true;
            if (mergePurpose is not null && identityDecisionAuditWriter!.HasPendingDrafts)
            {
                var transaction = dbContext.Database.CurrentTransaction ?? throw new InvalidOperationException("Birleştirme owned işlemi bulunamadı.");
                if (identityDecisionAuditWriter is IAuditTransactionReceiptWriterV1 receiptWriter)
                {
                    // The merge proves its own single event later by primary key, never by a Serializable Audit scan.
                    var written = await receiptWriter.WritePendingWithEventIdsAsync(transaction.GetDbTransaction(), cancellationToken);
                    if (written is not [var eventId] || eventId == Guid.Empty)
                        throw new InvalidOperationException("Birleştirme tek bir audit olayı yazmadı.");
                    mergePurpose.AuditEventId = eventId;
                }
                else await identityDecisionAuditWriter.WritePendingAsync(transaction.GetDbTransaction(), cancellationToken);
                await MergePurposeFenceAsync(cancellationToken);
                if (identityDecisionAuditWriter.HasPendingDrafts) throw new InvalidOperationException("Birleştirme audit kuyruğu kapanmadı.");
            }
            await dbContext.SaveChangesAsync(cancellationToken);
            if (mergePurpose is { } savedMerge)
            {
                savedMerge.Saved = true;
                await MergePurposeFenceAsync(cancellationToken);
            }
            if (createWithTaxIdentity is { } savedCreation)
            {
                savedCreation.Saved = true;
                await savedCreation.Fence(cancellationToken);
            }
            if (identityDecision is { } savedDecision)
            {
                savedDecision.ReceiptProven = true;
                await savedDecision.Fence(cancellationToken);
            }
            return new CounterpartyCommandExecution(
                response,
                false,
                metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (
            mergePurpose is null && identityDecision is null && createWithTaxIdentity is null && concurrencyContext is not null
            && (exception is DbUpdateConcurrencyException || IsDatedHistoryRace(exception)))
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindCommandExecutionAsync(
                commandName,
                idempotencyKeyHash,
                cancellationToken);
            if (winner is not null)
            {
                if (beforeSave is not null)
                {
                    await beforeSave(cancellationToken);
                }

                return ResolveExistingExecution(winner, requestHash, metadata);
            }

            var (expectedVersion, currentVersion) = concurrencyContext is PartyMergeConcurrencyContext mergeContext
                ? await ReadPartyMergeConflictAsync(metadata.CompanyId, mergeContext, cancellationToken)
                : (concurrencyContext.ExpectedVersion, await ReadConcurrencyContextVersionAsync(
                    concurrencyContext, metadata.CompanyId, cancellationToken));
            var terminalResponse = currentVersion.HasValue
                ? Responses.VersionConflict(
                    expectedVersion,
                    currentVersion.Value)
                : Responses.NotFound();
            return await CompleteCommandAsync(
                commandName,
                terminalResponse,
                idempotencyKeyHash,
                requestHash,
                metadata,
                concurrencyContext: null,
                cancellationToken: cancellationToken,
                beforeSave: beforeSave);
        }
        catch (DbUpdateException) when (mergePurpose is null && identityDecision is null && createWithTaxIdentity is null)
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindCommandExecutionAsync(
                commandName,
                idempotencyKeyHash,
                cancellationToken);
            if (winner is null)
            {
                throw;
            }

            if (beforeSave is not null)
            {
                await beforeSave(cancellationToken);
            }

            return ResolveExistingExecution(winner, requestHash, metadata);
        }
    }

    private async Task<long?> ReadConcurrencyContextVersionAsync(
        ConcurrencyContext concurrencyContext,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        return concurrencyContext switch
        {
            PartyConcurrencyContext => await ReadFencedPartyVersionAsync(
                companyId, concurrencyContext.PartyId, cancellationToken),
            CustomerGroupConcurrencyContext => await ReadCustomerGroupVersionAsync(
                companyId, concurrencyContext.PartyId, cancellationToken),
            EDocumentProfileConcurrencyContext => await ReadEDocumentProfileVersionAsync(
                concurrencyContext.PartyId, cancellationToken),
            _ => await dbContext.CompanyPartyAccounts
                .AsNoTracking()
                .Where(x =>
                    x.CompanyId == companyId
                    && x.PartyId == concurrencyContext.PartyId)
                .Select(x => (long?)x.Version)
                .SingleOrDefaultAsync(cancellationToken),
        };
    }

    /// <summary>
    /// KLN-D38: two writers of the same fenced record race on the append-only history's unique sequence (or on the one
    /// succession per predecessor) before the rowversion predicate is reached; that is the same lost race as a version
    /// conflict, so it is answered as one instead of a 500. The idempotency winner is still looked up first, so a lost
    /// Idempotency-Key race in the same batch replays exactly as before.
    /// </summary>
    internal static bool IsDatedHistoryRace(DbUpdateException exception)
    {
        if (exception.InnerException is not SqlException { Number: 2601 or 2627 } sql) return false;
        // A dated entity can also fail a FK, check, length or unrelated unique constraint. Only the
        // exact append-sequence/predecessor indexes prove the existing lost-race response below.
        return exception.Entries.Any(entry => entry.Entity switch
        {
            PartyIdentityRevision => sql.Message.Contains("'UX_PartyIdentityRevisions_PartySequence'", StringComparison.Ordinal),
            CustomerEDocumentStatusRevision => sql.Message.Contains("'UX_CustomerEDocumentStatusRevisions_ProfileSequence'", StringComparison.Ordinal),
            PartySuccession => sql.Message.Contains("'UX_PartySuccessions_Predecessor'", StringComparison.Ordinal),
            _ => false,
        });
    }

    private Task<CommandExecution?> FindCommandExecutionAsync(
        string commandName,
        string idempotencyKeyHash,
        CancellationToken cancellationToken)
    {
        return dbContext.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CommandName == commandName
                     && x.IdempotencyKeyHash == idempotencyKeyHash,
                cancellationToken);
    }

    private static CounterpartyCommandExecution ResolveExistingExecution(
        CommandExecution execution,
        string requestHash,
        CounterpartyCommandMetadata metadata)
    {
        if (!string.Equals(execution.ActorId, metadata.ActorId, StringComparison.Ordinal)
            || !string.Equals(execution.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new CounterpartyCommandExecution(
                Responses.IdempotencyConflict(),
                false,
                metadata.CorrelationId);
        }

        if (execution.SchemaVersion == AtomicCreateReceiptSchemaVersion)
            return RestoreAtomicCreateReceipt(execution, metadata);
        if (execution.SchemaVersion != CommandExecutionSchemaVersion)
        {
            throw new InvalidOperationException(
                "Kalıcı cari idempotency sonucu bilinmeyen şema sürümü taşıyor.");
        }

        var response = JsonSerializer.Deserialize<CounterpartyCommandResponse>(
            execution.ResponseJson);
        if (response is null
            || !string.Equals(
                response.Result.ToString(),
                execution.Outcome,
                StringComparison.Ordinal)
            || response.StatusCode != execution.HttpStatusCode
            || response.Result == CounterpartyCommandResult.IdempotencyConflict)
        {
            throw new InvalidOperationException(
                "Kalıcı cari idempotency sonucu command sözleşmesiyle uyumsuz.");
        }

        return new CounterpartyCommandExecution(
            response,
            true,
            execution.OriginalCorrelationId);
    }

    private async Task<PartyCode> AllocatePartyCodeAsync(
        CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational())
        {
            var codes = await dbContext.Parties
                .AsNoTracking()
                .Select(x => x.Code.Value)
                .ToListAsync(cancellationToken);
            var next = codes.Count == 0
                ? 1L
                : codes.Max(ParsePartyCodeSequence) + 1;
            return PartyCode.FromSequence(next);
        }

        var connection = dbContext.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText =
                "SELECT NEXT VALUE FOR [counterparty].[PartyCodeSequence];";
            var value = await command.ExecuteScalarAsync(cancellationToken);
            var sequence = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            return PartyCode.FromSequence(sequence);
        }
        finally
        {
            if (openedHere)
            {
                await dbContext.Database.CloseConnectionAsync();
            }
        }
    }

    private async Task<PermissionScope> RequireCompanyWidePermissionAsync(
        string permission,
        CancellationToken cancellationToken)
    {
        var scope = await authorizationService.GetPermissionScopeAsync(
            permission,
            companyContext.CompanyId,
            cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide)
        {
            throw new UnauthorizedAccessException(
                "Cari kritik command için şirket kapsamlı yetki zorunludur.");
        }

        return scope;
    }

    private void ValidateCommandMetadata(CounterpartyCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!companyContext.IsResolved
            || metadata.CompanyId != companyContext.CompanyId
            || !string.Equals(metadata.ActorId, currentUser.UserId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey))
        {
            throw new InvalidOperationException("Cari command yürütme bağlamı geçersiz.");
        }
    }

    private static CreateCounterparty NormalizeCreate(CreateCounterparty command)
    {
        if (!Enum.IsDefined(command.Kind))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "Geçersiz taraf türü.");
        }

        var legalName = NormalizeRequiredText(command.LegalName, 250, nameof(command.LegalName));
        var tradeName = NormalizeOptionalText(command.TradeName, 200, nameof(command.TradeName));
        var roles = ValidateRoles(command.Roles);
        return new CreateCounterparty(command.Kind, legalName, tradeName, roles);
    }

    private static PartyRole ValidateRoles(PartyRole roles)
    {
        const PartyRole knownRoles = PartyRole.Customer | PartyRole.Supplier | PartyRole.Tolling;
        if ((roles & ~knownRoles) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(roles),
                roles,
                "Cari geçersiz ticari rol bilgisi taşıyor.");
        }

        // KIM-D104: the endpoint answers 400 direction_role_required first; a caller that skips it stops here.
        if (PartyRoleRules.LacksDirection(roles))
        {
            throw new ArgumentException(
                "Fason rolü, Müşteri veya Tedarikçi rolü olmadan kaydedilmez.",
                nameof(roles));
        }

        return roles;
    }

    private static void ValidateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
        {
            throw new ArgumentException(
                "Kritik değişiklik için 1-1000 karakter arasında bir gerekçe zorunludur.",
                nameof(reason));
        }
    }

    private static string NormalizeRequiredText(
        string value,
        int maximumLength,
        string parameterName)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("Değer boş olamaz.", parameterName);
        }

        return normalized.Length <= maximumLength
            ? normalized
            : throw new ArgumentOutOfRangeException(
                parameterName,
                $"Değer {maximumLength} karakterden uzun olamaz.");
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maximumLength,
        string parameterName)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        return normalized.Length <= maximumLength
            ? normalized
            : throw new ArgumentOutOfRangeException(
                parameterName,
                $"Değer {maximumLength} karakterden uzun olamaz.");
    }

    private static long ParsePartyCodeSequence(string code)
    {
        var separator = code.IndexOf('-', StringComparison.Ordinal);
        return separator >= 0
            && long.TryParse(
                code[(separator + 1)..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var value)
            ? value
            : throw new InvalidOperationException("Kalıcı cari kodu kanonik değil.");
    }

    private static string SerializeCreateAuditSnapshot(
        Party party,
        CompanyPartyAccount account)
    {
        return JsonSerializer.Serialize(new
        {
            Party = new
            {
                party.Id,
                Code = party.Code.Value,
                party.Kind,
                party.LegalName,
                party.TradeName,
                party.IsActive,
                party.Version,
            },
            CompanyAccount = new
            {
                account.Id,
                account.CompanyId,
                account.PartyId,
                account.Roles,
                account.ExternalIntegrationCode,
                account.ExternalPurchaseIntegrationCode,
                account.IsActive,
                account.Version,
            },
        });
    }

    private static string SerializeAccountAuditSnapshot(
        CompanyPartyAccount account,
        bool isActive,
        long version)
    {
        return JsonSerializer.Serialize(new
        {
            account.Id,
            account.CompanyId,
            account.PartyId,
            account.Roles,
            account.ExternalIntegrationCode,
            account.ExternalPurchaseIntegrationCode,
            IsActive = isActive,
            Version = version,
        });
    }

    /// <summary>
    /// ALS-D99: the deactivation audit's after-image also records the warning the server read (counts and outcomes only,
    /// never amounts), whether it needed acknowledgement, whether it was acknowledged and the command scope.
    /// </summary>
    private static string SerializeDeactivationAuditSnapshot(
        CompanyPartyAccount account,
        CounterpartyDeactivationExposureView warning,
        bool acknowledged,
        string scope)
    {
        return JsonSerializer.Serialize(new
        {
            account.Id,
            account.CompanyId,
            account.PartyId,
            account.Roles,
            account.ExternalIntegrationCode,
            account.ExternalPurchaseIntegrationCode,
            account.IsActive,
            account.Version,
            DeactivationWarning = new
            {
                Scope = scope,
                Shown = true,
                warning.AcknowledgementRequired,
                Acknowledged = acknowledged,
                Items = warning.Items
                    .Select(item => new { item.Kind, item.Outcome, item.OpenItemCount })
                    .ToArray(),
            },
        });
    }

    private sealed record CreateFingerprint(
        PartyKind Kind,
        string LegalName,
        string? TradeName,
        PartyRole Roles);

    private sealed record SetAccountActiveStateFingerprint(
        Guid PartyId,
        bool IsActive,
        long ExpectedVersion,
        string Reason);

    /// <summary>ALS-D99: the acknowledged request hashes differently from the unacknowledged one.</summary>
    private sealed record SetAccountActiveStateAcknowledgedFingerprint(
        Guid PartyId,
        bool IsActive,
        long ExpectedVersion,
        string Reason,
        bool ExposureWarningAcknowledged);

    private abstract record ConcurrencyContext(
        Guid PartyId,
        long ExpectedVersion);

    /// <summary>A company-account command: fenced on the account's version.</summary>
    private sealed record AccountConcurrencyContext(
        Guid PartyId,
        long ExpectedVersion) : ConcurrencyContext(PartyId, ExpectedVersion);

    /// <summary>An AT-009 tax-identity command: fenced on the Party's version, read through the company's account.</summary>
    private sealed record PartyConcurrencyContext(
        Guid PartyId,
        long ExpectedVersion) : ConcurrencyContext(PartyId, ExpectedVersion);

    /// <summary>A SAT-D57 group command: fenced on the group's version (the id rides in <c>PartyId</c>).</summary>
    private sealed record CustomerGroupConcurrencyContext(
        Guid CustomerGroupId,
        long ExpectedVersion) : ConcurrencyContext(CustomerGroupId, ExpectedVersion);

    /// <summary>A SAT-D119 e-belge command: fenced on the VKN-shared profile's version (the id rides in <c>PartyId</c>).</summary>
    private sealed record EDocumentProfileConcurrencyContext(
        Guid ProfileId,
        long ExpectedVersion) : ConcurrencyContext(ProfileId, ExpectedVersion);

    private static class Responses
    {
        public static CounterpartyCommandResponse Created(PartyCoreView resource) => new(
            CounterpartyCommandResult.Created,
            201,
            Title: null,
            Detail: null,
            resource,
            Conflict: null);

        public static CounterpartyCommandResponse Succeeded() => new(
            CounterpartyCommandResult.Succeeded,
            204,
            Title: null,
            Detail: null,
            Resource: null,
            Conflict: null);

        public static CounterpartyCommandResponse NotFound() => new(
            CounterpartyCommandResult.NotFound,
            404,
            "Kayıt bulunamadı.",
            "İstenen cari kayıt bulunamadı veya bu şirket bağlamında kullanılamıyor.",
            Resource: null,
            Conflict: null);

        public static CounterpartyCommandResponse VersionConflict(
            long expectedVersion,
            long currentVersion) => new(
                CounterpartyCommandResult.VersionConflict,
                409,
                "Sürüm çakışması.",
                "Cari kayıt başka bir işlem tarafından değiştirilmiş. Güncel veriyi yenileyip tekrar deneyin.",
                Resource: null,
                new CounterpartyVersionConflict(expectedVersion, currentVersion));

        public static CounterpartyCommandResponse DeactivationWarningAcknowledgementRequired() => new(
            CounterpartyCommandResult.DeactivationWarningAcknowledgementRequired,
            422,
            "Pasife alma uyarısı onaylanmalı.",
            "Carinin açık bakiye veya açık belge uyarısı var ya da kontrol edilemedi. Uyarıyı inceleyip onaylayarak tekrar deneyin.",
            Resource: null,
            Conflict: null);

        public static CounterpartyCommandResponse IdempotencyConflict() => new(
            CounterpartyCommandResult.IdempotencyConflict,
            409,
            "Idempotency çakışması.",
            "Aynı işlem anahtarı farklı bir istek için kullanılamaz.",
            Resource: null,
            Conflict: null);
    }
}
