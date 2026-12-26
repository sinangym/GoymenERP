using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D112/D115/D116: Counterparty's own command that adds the role a cari's first approved document needs. Called by
/// the document owner's approval, keyed by that document (one document adds its roles once), never on a draft. Roles are
/// only added (AddRoles); one audit event marks the addition as automatic. The caller's measured approval permission and
/// role codes are recorded; this port opens no permission and no HTTP route of its own.
/// </summary>
internal sealed partial class CounterpartyCommandService : ICounterpartyDocumentRoleWriterV1
{
    public async Task<CounterpartyDocumentRoleResultV1> AddRolesFromDocumentAsync(AddCounterpartyRolesFromDocumentV1 command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        if (command.PartyId == Guid.Empty || command.SourceDocumentId == Guid.Empty
            || !CounterpartyDocumentRoleV1.IsAllowed(command.Source, command.Roles)
            || string.IsNullOrWhiteSpace(command.SourcePermission) || command.SourceRoleCodes is null)
            throw new ArgumentException("A document role addition needs its party, document, allowed roles and measured permission.");
        if (metadata.IdempotencyKey != CounterpartyDocumentRoleV1.IdempotencyKey(command.Source, command.SourceDocumentId, command.PartyId, command.Roles))
            throw new ArgumentException("A document role addition is keyed by its source document.", nameof(metadata));
        if (!companyContext.IsResolved || companyContext.CompanyId != metadata.CompanyId)
            throw new UnauthorizedAccessException("The document role addition context changed.");

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { command.PartyId, command.Roles, command.Source, command.SourceDocumentId });
        // KIM-D112 inceleme: a lost race (another document added a role to the same cari at the same moment) is never stored
        // under this document's key. The account is read again and the addition retried a bounded number of times; the stored
        // receipt alone never answers "Added": the roles must really be on the account.
        for (var attempt = 1; attempt <= DocumentRoleAttempts; attempt++)
        {
            if (attempt > 1) dbContext.ChangeTracker.Clear();
            var account = await dbContext.CompanyPartyAccounts
                .SingleOrDefaultAsync(x => x.CompanyId == metadata.CompanyId && x.PartyId == command.PartyId, cancellationToken);
            // Nothing is stored for a missing account: the document owner's own selection fence decides that case.
            if (account is null) return new(CounterpartyDocumentRoleOutcomeV1.AccountNotFound, PartyRole.None, false);
            var existing = await FindCommandExecutionAsync(CounterpartyDocumentRoleV1.CommandName, keyHash, cancellationToken);
            // The key is the document + cari + roles, never the approver; a different payload under it is a conflict.
            if (existing is not null && !string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                return new(CounterpartyDocumentRoleOutcomeV1.Conflict, account.Roles, false);
            // "The role is already there" never fails, whoever approves (a second approver, a revision, a replay).
            if ((account.Roles & command.Roles) == command.Roles)
                return new(CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, account.Roles, false);

            var rolesBefore = account.Roles;
            var versionBefore = account.Version;
            if (!account.AddRoles(command.Roles))
                return new(CounterpartyDocumentRoleOutcomeV1.AlreadyHeld, account.Roles, false);
            auditEventCollector.Enqueue(new AuditEventDraft(
                metadata.CompanyId, CounterpartyDocumentRoleV1.EventType, "Counterparty.CompanyPartyAccount", account.Id.ToString("D"),
                CounterpartyDocumentRoleV1.AuditOperation, versionBefore, account.Version,
                AuditActorTypes.User, metadata.ActorId, command.SourcePermission, command.SourceRoleCodes,
                RolesSnapshot(account, rolesBefore, versionBefore, command), RolesSnapshot(account, account.Roles, account.Version, command),
                CounterpartyDocumentRoleV1.Reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
                metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            // A receipt written earlier for this key (an older stored attempt whose roles are missing) is kept as it is; the
            // roles are added without a second receipt.
            if (existing is null)
                dbContext.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(
                    Guid.NewGuid(), metadata.CompanyId, CounterpartyDocumentRoleV1.CommandName, keyHash, requestHash, metadata.ActorId,
                    nameof(CounterpartyCommandResult.Succeeded), Responses.Succeeded().StatusCode,
                    JsonSerializer.Serialize(Responses.Succeeded()), metadata.CorrelationId, DateTimeOffset.UtcNow,
                    CommandExecutionSchemaVersion)));
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueViolation(exception))
            {
                // The account moved under us, or the same document's key was stored by a parallel call: read again.
                // EF Core does not raise SaveChangesFailed for a concurrency exception, so the scoped audit interceptor
                // still holds the lost attempt's event as attached and would skip the retry's draft. An empty save after
                // clearing the tracker completes that cycle and resets it; it writes nothing.
                dbContext.ChangeTracker.Clear();
                await dbContext.SaveChangesAsync(cancellationToken);
                logger.LogInformation(
                    "Counterparty document role addition lost a race and reads again. CompanyId={CompanyId} PartyId={PartyId} Attempt={Attempt} CorrelationId={CorrelationId}",
                    metadata.CompanyId, command.PartyId, attempt, metadata.CorrelationId);
                continue;
            }
            logger.LogInformation(
                "Counterparty document role addition completed. CompanyId={CompanyId} PartyId={PartyId} Source={Source} CorrelationId={CorrelationId}",
                metadata.CompanyId, command.PartyId, command.Source, metadata.CorrelationId);
            return new(CounterpartyDocumentRoleOutcomeV1.Added, account.Roles, false);
        }

        dbContext.ChangeTracker.Clear();
        var current = await dbContext.CompanyPartyAccounts.AsNoTracking()
            .Where(x => x.CompanyId == metadata.CompanyId && x.PartyId == command.PartyId)
            .Select(x => (PartyRole?)x.Roles).SingleOrDefaultAsync(cancellationToken);
        // Still losing after the bounded retries: nothing is stored, so the caller's next attempt tries again.
        return new(CounterpartyDocumentRoleOutcomeV1.Conflict, current ?? PartyRole.None, false);
    }

    private const int DocumentRoleAttempts = 3;

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };

    private static string RolesSnapshot(CompanyPartyAccount account, PartyRole roles, long version, AddCounterpartyRolesFromDocumentV1 command) =>
        JsonSerializer.Serialize(new
        {
            account.Id, account.CompanyId, account.PartyId, Roles = roles, Version = version,
            Automatic = true, Source = command.Source.ToString(), command.SourceDocumentId,
        });
}
