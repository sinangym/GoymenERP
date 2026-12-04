using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D80 (Sinan 2026-12-04, Issue #1189 7401837931) approved change and removal of a stored foreign tax identity, with
/// KIM-D73 (the change needs a second person's approval) and KIM-D76 (the approver holds
/// <c>counterparty.parties.tax-identity.approve</c>; no new permission):
/// <list type="bullet">
/// <item><b>Request</b> (tax identity update permission): a new country with an optional number (KIM-D77), or the removal
/// of the foreign identity, with a required reason, is stored as a pending request; the party does NOT change. One
/// pending foreign request per party in a company (database index). A party without a foreign identity has nothing to
/// change (its first entry is direct, KIM-D73/D78); a party with a VKN/TCKN carries no foreign identity (KIM-D79).
/// KIM-D84 (Sinan 2026-12-04): a number added to the stored lone country is that direct first entry too, so a request
/// for it is refused; the same work never has two routes.</item>
/// <item><b>Decide</b> (approve permission): a DIFFERENT person approves (one approval is enough) or rejects it. The
/// requester cannot decide their own request, not even to reject it. Approval re-checks that the party is still at the
/// version and the foreign identity the request was made against (otherwise stale) and only then writes the proposal,
/// with one audit event carrying the old and the new identity (numbers masked). No supporting document is required
/// (KIM-D80).</item>
/// </list>
/// Every command also needs <c>counterparty.parties.read</c>; both permissions are measured company-wide first and
/// re-validated before the single save. One Idempotency-Key (stored terminal answers replay), the PARTY version as the
/// fence, the company's account as the existence fence (no account in the active company = 404). Nothing but the foreign
/// identity changes; the persistence guard admits that change only together with the approval of the matching request.
/// </summary>
internal sealed partial class CounterpartyCommandService
{
    private const string RequestForeignTaxIdentityChangeCommandName =
        "counterparty.party.foreign-tax-identity.change-request.v1";

    private const string DecideForeignTaxIdentityChangeCommandName =
        "counterparty.party.foreign-tax-identity.change-decision.v1";

    public async Task<CounterpartyCommandExecution> RequestForeignTaxIdentityChangeAsync(
        Guid partyId, RequestCounterpartyForeignTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        var scope = await RequireCompanyWidePermissionAsync(
            CounterpartyTaxIdentityPermissionsV1.Update, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        Func<CancellationToken, Task> beforeSave = token => RequireTaxIdentityCommandStillAsync(
            metadata, CounterpartyTaxIdentityPermissionsV1.Update, token);
        RequirePartyId(partyId);
        var expectedVersion = CounterpartyContactInformationEditor.ParseVersion(command.ExpectedVersion);
        var (country, number) = NormalizeForeignTaxIdentityChangeInput(
            command.Operation, command.CountryCode, command.TaxNumber);
        ValidateReason(command.Reason);
        var reason = command.Reason.Trim();
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, CountryCode = country, TaxNumber = number,
            Reason = reason,
        });

        var party = await FindFencedPartyAsync(metadata.CompanyId, partyId, tracking: true, cancellationToken);
        var existing = await FindCommandExecutionAsync(
            RequestForeignTaxIdentityChangeCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, party is not null);
        }

        var refusal = party is null
            ? Responses.NotFound()
            : party.Version != expectedVersion
                ? Responses.VersionConflict(expectedVersion, party.Version)
                : party.TaxIdentityNumber is not null
                    ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityKindConflict)
                    : party.ForeignTaxCountryCode is null
                        ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityNotSet)
                        : string.Equals(party.ForeignTaxCountryCode, country, StringComparison.Ordinal)
                            && string.Equals(party.ForeignTaxNumber, number, StringComparison.Ordinal)
                            ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityUnchanged)
                            : party.ForeignTaxNumber is null && number is not null
                                && string.Equals(party.ForeignTaxCountryCode, country, StringComparison.Ordinal)
                                ? ForeignTaxResponses.Refused(CounterpartyCommandResult.ForeignTaxNumberEntryIsDirect)
                                : await HasPendingForeignTaxIdentityChangeAsync(metadata.CompanyId, partyId, cancellationToken)
                                    ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityChangePending)
                                    : null;
        if (refusal is not null)
        {
            var refused = await CompleteCommandAsync(RequestForeignTaxIdentityChangeCommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
            LogTaxIdentityCommand("foreign-change-request", metadata, partyId, refused);
            return refused;
        }

        var request = new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), metadata.CompanyId, partyId, party!.ForeignTaxCountryCode!, party.ForeignTaxNumber,
            country, number, party.Version, reason, metadata.ActorId, DateTimeOffset.UtcNow);
        dbContext.PartyForeignTaxIdentityChangeRequests.Add(request);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.party.foreign-tax-identity.change-requested.v1",
            "Counterparty.PartyForeignTaxIdentityChangeRequest", request.Id.ToString("D"),
            "RequestForeignTaxIdentityChange",
            EntityVersionBefore: null, request.Version,
            AuditActorTypes.User, metadata.ActorId,
            CounterpartyTaxIdentityPermissionsV1.Update, scope.RoleCodes,
            BeforeJson: "{}",
            SerializeForeignChangeRequestSnapshot(request),
            reason,
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

        CounterpartyCommandExecution result;
        try
        {
            result = await CompleteCommandAsync(RequestForeignTaxIdentityChangeCommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }
        catch (DbUpdateException)
        {
            // A concurrent request won the one-pending-per-party index; this attempt stores the same refusal it would
            // have met a moment later. Any other failure is not ours to reinterpret.
            dbContext.ChangeTracker.Clear();
            if (!await HasPendingForeignTaxIdentityChangeAsync(metadata.CompanyId, partyId, cancellationToken))
            {
                throw;
            }

            result = await CompleteCommandAsync(RequestForeignTaxIdentityChangeCommandName,
                ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityChangePending),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        LogTaxIdentityCommand("foreign-change-request", metadata, partyId, result);
        return result;
    }

    public Task<CounterpartyCommandExecution> DecideForeignTaxIdentityChangeAsync(
        Guid partyId, DecideCounterpartyTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunIdentityDecisionAsync(DecideForeignTaxIdentityChangeCommandName,
            CounterpartyTaxIdentityPermissionsV1.Approve, partyId, command.ExpectedVersion, metadata,
            token => DecideForeignTaxIdentityChangeCoreAsync(partyId, command, metadata, token), cancellationToken);
    }

    private async Task<CounterpartyCommandExecution> DecideForeignTaxIdentityChangeCoreAsync(
        Guid partyId, DecideCounterpartyTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        var scope = await RequireCompanyWidePermissionAsync(
            CounterpartyTaxIdentityPermissionsV1.Approve, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        Func<CancellationToken, Task> beforeSave = token => RequireTaxIdentityCommandStillAsync(
            metadata, CounterpartyTaxIdentityPermissionsV1.Approve, token);
        RequirePartyId(partyId);
        var expectedVersion = CounterpartyContactInformationEditor.ParseVersion(command.ExpectedVersion);
        if (command.ChangeRequestId == Guid.Empty)
        {
            throw new ArgumentException("Değişiklik talebi kimliği boş olamaz.", nameof(command));
        }

        var approve = command.Decision switch
        {
            CounterpartyTaxIdentityDecisionsV1.Approve => true,
            CounterpartyTaxIdentityDecisionsV1.Reject => false,
            _ => throw new ArgumentException("Karar 'approve' veya 'reject' olmalıdır.", nameof(command)),
        };
        var note = command.Note?.Trim();
        if (note is { Length: > PartyForeignTaxIdentityChangeRequest.NoteMaximumLength })
        {
            throw new ArgumentException(
                $"Karar notu {PartyForeignTaxIdentityChangeRequest.NoteMaximumLength} karakterden uzun olamaz.",
                nameof(command));
        }

        note = string.IsNullOrEmpty(note) ? null : note;
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, command.ChangeRequestId, Approve = approve,
            Note = note,
        });

        var party = await FindFencedPartyAsync(metadata.CompanyId, partyId, tracking: true, cancellationToken);
        var existing = await FindCommandExecutionAsync(
            DecideForeignTaxIdentityChangeCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, party is not null);
        }

        var request = party is null
            ? null
            : await dbContext.PartyForeignTaxIdentityChangeRequests.SingleOrDefaultAsync(
                candidate => candidate.Id == command.ChangeRequestId
                    && candidate.CompanyId == metadata.CompanyId
                    && candidate.PartyId == partyId,
                cancellationToken);
        var refusal = party is null || request is null
            ? Responses.NotFound()
            : request.Status != PartyForeignTaxIdentityChangeStatus.Pending
                ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityChangeNotPending)
                : request.IsRequestedBy(metadata.ActorId)
                    ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentitySelfDecision)
                    : party.Version != expectedVersion
                        ? Responses.VersionConflict(expectedVersion, party.Version)
                        : approve && (party.Version != request.PartyVersionAtRequest
                            || party.TaxIdentityNumber is not null
                            || !string.Equals(party.ForeignTaxCountryCode, request.CurrentCountryCode,
                                StringComparison.Ordinal)
                            || !string.Equals(party.ForeignTaxNumber, request.CurrentTaxNumber,
                                StringComparison.Ordinal))
                            ? ForeignTaxResponses.Refused(CounterpartyCommandResult.TaxIdentityChangeStale)
                            : null;
        if (refusal is not null)
        {
            var refused = await CompleteCommandAsync(DecideForeignTaxIdentityChangeCommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
            LogTaxIdentityCommand(approve ? "foreign-approve" : "foreign-reject", metadata, partyId, refused);
            return refused;
        }

        var now = DateTimeOffset.UtcNow;
        var requestVersionBefore = request!.Version;
        var approvalContext = JsonSerializer.Serialize(new
        {
            ChangeRequestId = request.Id,
            request.RequestedBy,
            request.RequestedAtUtc,
            DecidedBy = metadata.ActorId,
            Decision = approve ? CounterpartyTaxIdentityDecisionsV1.Approve : CounterpartyTaxIdentityDecisionsV1.Reject,
            Note = note,
        });
        if (approve)
        {
            var partyVersionBefore = party!.Version;
            var countryBefore = party.ForeignTaxCountryCode;
            var numberBefore = party.ForeignTaxNumber;
            party.ApplyApprovedForeignTaxIdentityChange(
                request.CurrentCountryCode, request.CurrentTaxNumber,
                request.ProposedCountryCode, request.ProposedTaxNumber, now);
            request.Approve(metadata.ActorId, note, now);
            auditEventCollector.Enqueue(new AuditEventDraft(
                metadata.CompanyId,
                request.IsRemoval
                    ? "counterparty.party.foreign-tax-identity.removal-approved.v1"
                    : "counterparty.party.foreign-tax-identity.change-approved.v1",
                "Counterparty.Party", party.Id.ToString("D"),
                request.IsRemoval ? "ApproveForeignTaxIdentityRemoval" : "ApproveForeignTaxIdentityChange",
                partyVersionBefore, party.Version,
                AuditActorTypes.User, metadata.ActorId,
                CounterpartyTaxIdentityPermissionsV1.Approve, scope.RoleCodes,
                SerializeForeignTaxIdentitySnapshot(countryBefore, numberBefore, partyVersionBefore),
                SerializeForeignTaxIdentitySnapshot(party.ForeignTaxCountryCode, party.ForeignTaxNumber, party.Version),
                request.Reason,
                approvalContext, AuditAiInvolvement.None, AiContextJson: null,
                metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        }
        else
        {
            var before = SerializeForeignChangeRequestSnapshot(request);
            request.Reject(metadata.ActorId, note, now);
            auditEventCollector.Enqueue(new AuditEventDraft(
                metadata.CompanyId,
                "counterparty.party.foreign-tax-identity.change-rejected.v1",
                "Counterparty.PartyForeignTaxIdentityChangeRequest", request.Id.ToString("D"),
                "RejectForeignTaxIdentityChange",
                requestVersionBefore, request.Version,
                AuditActorTypes.User, metadata.ActorId,
                CounterpartyTaxIdentityPermissionsV1.Approve, scope.RoleCodes,
                before, SerializeForeignChangeRequestSnapshot(request),
                note ?? "Yurt dışı vergi kimliği değişiklik talebi reddedildi",
                approvalContext, AuditAiInvolvement.None, AiContextJson: null,
                metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        }

        var result = await CompleteCommandAsync(DecideForeignTaxIdentityChangeCommandName, Responses.Succeeded(),
            keyHash, requestHash, metadata, new PartyConcurrencyContext(partyId, expectedVersion),
            cancellationToken, beforeSave);
        LogTaxIdentityCommand(approve ? "foreign-approve" : "foreign-reject", metadata, partyId, result);
        return result;
    }

    private Task<bool> HasPendingForeignTaxIdentityChangeAsync(
        Guid companyId, Guid partyId, CancellationToken cancellationToken) =>
        dbContext.PartyForeignTaxIdentityChangeRequests.AsNoTracking().AnyAsync(
            request => request.CompanyId == companyId && request.PartyId == partyId
                && request.Status == PartyForeignTaxIdentityChangeStatus.Pending,
            cancellationToken);

    /// <summary>
    /// KIM-D80 with KIM-D77: <c>change</c> takes the new country (required) and number (optional) as the party would store
    /// them; <c>remove</c> takes neither (a value sent with a removal is a 400, so a mistyped form never removes silently).
    /// </summary>
    private static (string? CountryCode, string? Number) NormalizeForeignTaxIdentityChangeInput(
        string? operation, string? countryCode, string? number) => operation switch
        {
            CounterpartyForeignTaxIdentityChangeOperationsV1.Change =>
                ((string? CountryCode, string? Number))NormalizeForeignTaxIdentityEntryInput(countryCode, number),
            CounterpartyForeignTaxIdentityChangeOperationsV1.Remove =>
                string.IsNullOrWhiteSpace(countryCode) && string.IsNullOrWhiteSpace(number)
                    ? (null, null)
                    : throw new ArgumentException(
                        "countryCode: Kaldırma talebinde ülke ve numara gönderilmez.", nameof(countryCode)),
            _ => throw new ArgumentException("operation: İşlem 'change' veya 'remove' olmalıdır.", nameof(operation)),
        };

    private async Task<CounterpartyForeignTaxIdentityChangeView> ToForeignChangeViewAsync(
        PartyForeignTaxIdentityChangeRequest request, Guid companyId, bool withDuplicates,
        CancellationToken cancellationToken) =>
        new(
            request.Id,
            request.Status switch
            {
                PartyForeignTaxIdentityChangeStatus.Pending => CounterpartyTaxIdentityChangeStatusesV1.Pending,
                PartyForeignTaxIdentityChangeStatus.Approved => CounterpartyTaxIdentityChangeStatusesV1.Approved,
                PartyForeignTaxIdentityChangeStatus.Rejected => CounterpartyTaxIdentityChangeStatusesV1.Rejected,
                _ => throw new InvalidOperationException("Bilinmeyen yurt dışı vergi kimliği değişiklik talebi durumu."),
            },
            request.IsRemoval
                ? CounterpartyForeignTaxIdentityChangeOperationsV1.Remove
                : CounterpartyForeignTaxIdentityChangeOperationsV1.Change,
            request.CurrentCountryCode,
            request.CurrentTaxNumber,
            request.ProposedCountryCode,
            request.ProposedTaxNumber,
            request.Reason,
            request.RequestedBy,
            request.RequestedAtUtc,
            request.DecidedBy,
            request.DecidedAtUtc,
            request.DecisionNote,
            withDuplicates && request.ProposedCountryCode is not null
                ? await FindForeignDuplicatesAsync(
                    companyId, request.PartyId, request.ProposedCountryCode, request.ProposedTaxNumber,
                    cancellationToken)
                : []);

    private static string SerializeForeignChangeRequestSnapshot(PartyForeignTaxIdentityChangeRequest request) =>
        JsonSerializer.Serialize(new
        {
            request.Id,
            request.CompanyId,
            request.PartyId,
            request.CurrentCountryCode,
            CurrentTaxNumber = MaskForeignTaxNumber(request.CurrentTaxNumber),
            request.ProposedCountryCode,
            ProposedTaxNumber = MaskForeignTaxNumber(request.ProposedTaxNumber),
            request.PartyVersionAtRequest,
            Status = request.Status.ToString(),
            request.RequestedBy,
            request.DecidedBy,
            request.DecisionNote,
            request.Version,
        });

    private static class ForeignTaxResponses
    {
        public static CounterpartyCommandResponse Refused(CounterpartyCommandResult result) => result switch
        {
            CounterpartyCommandResult.TaxIdentityNotSet => Problem(result,
                "Kayıtlı yurt dışı vergi kimliği yok.",
                "Bu carinin kayıtlı yurt dışı vergi kimliği yok; değişiklik talebi yerine kimliği doğrudan girin."),
            CounterpartyCommandResult.TaxIdentityKindConflict => Problem(result,
                "Cari yurt içi vergi kimliği taşıyor.",
                "Bu caride VKN/TCKN kayıtlı; yurt dışı vergi kimliği yoktur. Bir cari tek tür vergi kimliği taşır."),
            CounterpartyCommandResult.TaxIdentityUnchanged => Problem(result,
                "Yurt dışı vergi kimliği aynı.",
                "Önerilen ülke ve numara kayıtlı yurt dışı vergi kimliğiyle aynı."),
            CounterpartyCommandResult.ForeignTaxNumberEntryIsDirect => Problem(result,
                "Numarayı doğrudan girin.",
                "Bu caride ülke kayıtlı, numara boş. Aynı ülkeye numara eklemek ilk giriştir ve onay istemez; numarayı yurt dışı vergi kimliği alanından doğrudan girin."),
            CounterpartyCommandResult.TaxIdentityChangePending => Problem(result,
                "Onay bekleyen talep var.",
                "Bu cari için onay bekleyen bir yurt dışı vergi kimliği değişiklik talebi zaten var."),
            CounterpartyCommandResult.TaxIdentityChangeNotPending => Problem(result,
                "Talep artık beklemede değil.",
                "Bu yurt dışı vergi kimliği talebi daha önce onaylanmış veya reddedilmiş."),
            CounterpartyCommandResult.TaxIdentityChangeStale => Problem(result,
                "Talep güncel değil.",
                "Carinin yurt dışı vergi kimliği talep açıldıktan sonra değişmiş; talep onaylanamaz. Talebi reddedip yenisini açın."),
            CounterpartyCommandResult.TaxIdentitySelfDecision => Problem(result,
                "Kendi talebinizi karara bağlayamazsınız.",
                "Yurt dışı vergi kimliği değişikliğini talebi açan kişiden farklı bir yetkili onaylamalı veya reddetmelidir."),
            _ => throw new InvalidOperationException($"KIM-D80 ret sonucu değil: {result}."),
        };

        private static CounterpartyCommandResponse Problem(
            CounterpartyCommandResult result, string title, string detail) =>
            new(result, 409, title, detail, Resource: null, Conflict: null);
    }
}
