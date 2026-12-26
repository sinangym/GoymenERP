using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D63: a draft cari becomes a regular cari under the closed counterparty.parties.activate permission, only when it is
/// complete for an official document (name, identity, address). An incomplete card is refused with its missing list and
/// nothing is stored (the next attempt re-reads the card). The party version fences the change; one audit event.
/// </summary>
internal sealed partial class CounterpartyCommandService : ICounterpartyDraftActivationServiceV1
{
    public async Task<CounterpartyDraftActivationResultV1> ActivateDraftAsync(Guid partyId, ActivateCounterpartyDraftV1 command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        ValidateReason(command.Reason);
        RequirePartyId(partyId);
        if (command.ExpectedVersion <= 0) throw new ArgumentOutOfRangeException(nameof(command), "Beklenen sürüm sıfırdan büyük olmalıdır.");
        var scope = await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesActivate, cancellationToken);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { PartyId = partyId, command.ExpectedVersion, Reason = command.Reason.Trim() });
        var existing = await FindCommandExecutionAsync(CounterpartyDraftActivationCodesV1.CommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            var replay = ResolveExistingExecution(existing, requestHash, metadata);
            return replay.Response.Result switch
            {
                CounterpartyCommandResult.IdempotencyConflict => new(CounterpartyDraftActivationOutcomeV1.IdempotencyConflict, null, [], false, metadata.CorrelationId),
                CounterpartyCommandResult.NotFound => new(CounterpartyDraftActivationOutcomeV1.NotFound, null, [], true, replay.OriginalCorrelationId),
                CounterpartyCommandResult.VersionConflict => new(CounterpartyDraftActivationOutcomeV1.VersionConflict, null, [], true, replay.OriginalCorrelationId),
                // incelemea: a replayed activation answers with the card's current version, as the first answer did.
                _ => new(CounterpartyDraftActivationOutcomeV1.Activated, await ReadPartyVersionTextAsync(partyId, cancellationToken), [], true,
                    replay.OriginalCorrelationId),
            };
        }
        var account = await dbContext.CompanyPartyAccounts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == metadata.CompanyId && x.PartyId == partyId, cancellationToken);
        var party = account is null ? null : await dbContext.Parties.SingleOrDefaultAsync(x => x.Id == partyId, cancellationToken);
        if (account is null || party is null)
        {
            await CompleteCommandAsync(CounterpartyDraftActivationCodesV1.CommandName, Responses.NotFound(), keyHash, requestHash, metadata,
                concurrencyContext: null, cancellationToken);
            return new(CounterpartyDraftActivationOutcomeV1.NotFound, null, [], false, metadata.CorrelationId);
        }
        if (party.Version != command.ExpectedVersion)
        {
            await CompleteCommandAsync(CounterpartyDraftActivationCodesV1.CommandName, Responses.VersionConflict(command.ExpectedVersion, party.Version),
                keyHash, requestHash, metadata, concurrencyContext: null, cancellationToken);
            return new(CounterpartyDraftActivationOutcomeV1.VersionConflict, Text(party.Version), [], false, metadata.CorrelationId);
        }
        // A passive card keeps its own reactivation rule; activation only ends the draft state.
        if (!party.IsDraft) return new(CounterpartyDraftActivationOutcomeV1.NotADraft, Text(party.Version), [], false, metadata.CorrelationId);
        var addresses = CounterpartyContactInformationEditor.Load(account.ContactInformationJson).Addresses;
        var missing = CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, new(account.IsActive && party.IsActive,
            party.LegalName, party.TaxIdentityNumber, party.ForeignTaxCountryCode, party.ForeignTaxNumber,
            addresses.Any(x => x.IsActive && !string.IsNullOrWhiteSpace(x.Line1)), HasValidActiveIban: false));
        if (missing.Count > 0) return new(CounterpartyDraftActivationOutcomeV1.Incomplete, Text(party.Version), missing, false, metadata.CorrelationId);

        var versionBefore = party.Version;
        party.ActivateDraft(DateTimeOffset.UtcNow);
        auditEventCollector.Enqueue(new AuditEventDraft(metadata.CompanyId, "counterparty.party.draft.activated.v1", "Counterparty.Party",
            party.Id.ToString("D"), "ActivateDraft", versionBefore, party.Version, AuditActorTypes.User, metadata.ActorId,
            ErpPermissions.CounterpartyPartiesActivate, scope.RoleCodes,
            JsonSerializer.Serialize(new { party.Id, IsDraft = true, Version = versionBefore }),
            JsonSerializer.Serialize(new { party.Id, IsDraft = false, party.Version }), command.Reason.Trim(), ApprovalContextJson: null,
            AuditAiInvolvement.None, AiContextJson: null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        var result = await CompleteCommandAsync(CounterpartyDraftActivationCodesV1.CommandName, Responses.Succeeded(), keyHash, requestHash, metadata,
            new PartyConcurrencyContext(partyId, command.ExpectedVersion), cancellationToken);
        return result.Response.Result == CounterpartyCommandResult.Succeeded
            ? new(CounterpartyDraftActivationOutcomeV1.Activated, Text(party.Version), [], false, metadata.CorrelationId)
            : new(CounterpartyDraftActivationOutcomeV1.VersionConflict, null, [], false, metadata.CorrelationId);
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<string?> ReadPartyVersionTextAsync(Guid partyId, CancellationToken cancellationToken)
    {
        var version = await dbContext.Parties.AsNoTracking().Where(x => x.Id == partyId).Select(x => (long?)x.Version)
            .SingleOrDefaultAsync(cancellationToken);
        return version is { } value ? Text(value) : null;
    }
}
