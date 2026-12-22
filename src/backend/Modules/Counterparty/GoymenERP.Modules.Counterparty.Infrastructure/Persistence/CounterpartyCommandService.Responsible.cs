using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// AG-046 — the responsible person of a company account, in the shape of the customer group assignment: company-wide
/// permission (plus <c>counterparty.parties.read</c>) measured first and re-measured before the write, one Idempotency-Key,
/// the account version as decimal text, one audit event per real change and none for a no-op. A person is newly assigned
/// only while the directory answers that they are an active member of this company; an unanswered directory decides nothing.
/// </summary>
internal sealed partial class CounterpartyCommandService : ICounterpartyAccountResponsibleService
{
    private const string AssignResponsibleCommandName = "counterparty.company-account.responsible.assign.v1";

    public async Task<CounterpartyAccountResponsibleView?> GetAccountResponsibleAsync(
        Guid partyId,
        CancellationToken cancellationToken)
    {
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId
            ?? throw new UnauthorizedAccessException("Cari okuması kimliği doğrulanmış kullanıcı ister.");
        var account = await dbContext.CompanyPartyAccounts.AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.PartyId == partyId,
                cancellationToken);
        CounterpartyResponsiblePersonView? responsible = null;
        if (account?.ResponsibleUserId is { } userId)
        {
            var (_, person) = await ReadDirectoryPersonAsync(companyId, actorId, userId, cancellationToken);
            responsible = new CounterpartyResponsiblePersonView(userId, person?.DisplayName, person?.IsActiveInCompany);
        }

        var canAssign = await HasCompanyWideAsync(
            CounterpartyAccountResponsiblePermissionsV1.Assign, cancellationToken);
        await RequireCustomerGroupReadStillAsync(companyId, actorId, cancellationToken);
        return account is null
            ? null
            : new CounterpartyAccountResponsibleView(
                account.PartyId,
                account.Id,
                account.CompanyId,
                account.Version.ToString(CultureInfo.InvariantCulture),
                account.IsActive,
                responsible,
                new CounterpartyAccountResponsibleViewer(canAssign));
    }

    public async Task<CounterpartyResponsibleCandidateList> SearchResponsibleCandidatesAsync(
        string? query,
        CancellationToken cancellationToken)
    {
        await RequireCompanyWidePermissionAsync(
            CounterpartyAccountResponsiblePermissionsV1.Assign, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId
            ?? throw new UnauthorizedAccessException("Cari okuması kimliği doğrulanmış kullanıcı ister.");
        var text = query?.Trim();
        if (text?.Length > UserDirectoryLimitsV1.MaximumQueryLength)
        {
            throw new ArgumentException("Kişi araması izin verilen uzunluğu aşıyor.", nameof(query));
        }

        if (userDirectory is null)
        {
            throw new CounterpartyUserDirectoryUnavailableException();
        }

        var answer = await userDirectory.SearchActiveAsync(
            new UserDirectorySearchRequestV1(companyId, actorId, text, UserDirectoryLimitsV1.MaximumSearchLimit),
            cancellationToken);
        RequireDirectoryAnswer(answer.Outcome);
        await RequireCustomerGroupReadStillAsync(companyId, actorId, cancellationToken);
        return new CounterpartyResponsibleCandidateList(
            answer.Items
                .Where(item => item.IsActiveInCompany)
                .Select(item => new CounterpartyResponsibleCandidate(item.UserId, item.DisplayName))
                .ToArray(),
            answer.HasMore);
    }

    public async Task<CounterpartyCommandExecution> AssignAccountResponsibleAsync(
        Guid partyId,
        AssignCounterpartyAccountResponsible command,
        CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        var scope = await RequireCompanyWidePermissionAsync(
            CounterpartyAccountResponsiblePermissionsV1.Assign, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        Func<CancellationToken, Task> beforeSave = token => RequireCustomerGroupCommandStillAsync(
            metadata, CounterpartyAccountResponsiblePermissionsV1.Assign, token);
        RequirePartyId(partyId);
        if (command.ResponsibleUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "Sorumlu temsilci kimliği boş olamaz; temsilciyi kaldırmak için null gönderin.", nameof(command));
        }

        var expectedVersion = CounterpartyContactInformationEditor.ParseVersion(command.ExpectedVersion);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, command.ResponsibleUserId,
        });

        var account = await dbContext.CompanyPartyAccounts.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == metadata.CompanyId && candidate.PartyId == partyId,
            cancellationToken);
        var existing = await FindCommandExecutionAsync(AssignResponsibleCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, account is not null);
        }

        if (account is null)
        {
            return await CompleteCommandAsync(AssignResponsibleCommandName, Responses.NotFound(),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        if (account.Version != expectedVersion)
        {
            return await CompleteCommandAsync(AssignResponsibleCommandName,
                Responses.VersionConflict(expectedVersion, account.Version),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        // Re-sending the recorded person (even one who became passive) is a no-op below, not a new assignment.
        if (command.ResponsibleUserId is { } userId && account.ResponsibleUserId != userId)
        {
            var (outcome, person) = await ReadDirectoryPersonAsync(
                metadata.CompanyId, metadata.ActorId, userId, cancellationToken);
            RequireDirectoryAnswer(outcome);
            if (person is not { IsActiveInCompany: true })
            {
                // One answer for an unknown, a passive and another company's person: the reason is not disclosed.
                return await CompleteCommandAsync(AssignResponsibleCommandName, ResponsibleNotEligible(),
                    keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
            }
        }

        var concurrency = new AccountConcurrencyContext(partyId, expectedVersion);
        var beforeJson = SerializeAccountResponsibleSnapshot(account);
        var versionBefore = account.Version;
        if (!account.AssignResponsibleUser(command.ResponsibleUserId))
        {
            dbContext.Entry(account).Property(value => value.ResponsibleUserId).IsModified = true;
            return await CompleteCommandAsync(AssignResponsibleCommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
        }

        await beforeSave(cancellationToken);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.company-account.responsible.changed.v1",
            "Counterparty.CompanyPartyAccount",
            account.Id.ToString("D"),
            command.ResponsibleUserId is null ? "ClearResponsible" : "AssignResponsible",
            versionBefore,
            account.Version,
            AuditActorTypes.User,
            metadata.ActorId,
            CounterpartyAccountResponsiblePermissionsV1.Assign,
            scope.RoleCodes,
            beforeJson,
            SerializeAccountResponsibleSnapshot(account),
            Reason: "Cari şirket hesabı sorumlu temsilci değişikliği",
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));
        var result = await CompleteCommandAsync(AssignResponsibleCommandName, Responses.Succeeded(),
            keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
        logger.LogInformation(
            "Counterparty responsible assignment completed. CompanyId={CompanyId} AccountId={AccountId} CorrelationId={CorrelationId} Result={Result} IsReplay={IsReplay}",
            metadata.CompanyId, account.Id, metadata.CorrelationId, result.Response.Result, result.IsReplay);
        return result;
    }

    private async Task<(UserDirectoryOutcomeV1 Outcome, UserDirectoryEntryV1? Person)> ReadDirectoryPersonAsync(
        Guid companyId, string actorId, Guid userId, CancellationToken cancellationToken)
    {
        if (userDirectory is null)
        {
            return (UserDirectoryOutcomeV1.Unavailable, null);
        }

        var answer = await userDirectory.ResolveAsync(
            new UserDirectoryResolveRequestV1(companyId, actorId, [userId]), cancellationToken);
        return (answer.Outcome, answer.Outcome == UserDirectoryOutcomeV1.Found
            ? answer.Items.SingleOrDefault(item => item.UserId == userId)
            : null);
    }

    private static void RequireDirectoryAnswer(UserDirectoryOutcomeV1 outcome)
    {
        switch (outcome)
        {
            case UserDirectoryOutcomeV1.Found:
                return;
            case UserDirectoryOutcomeV1.Denied:
                throw new UnauthorizedAccessException("Kullanıcı rehberi bu şirket için okunamaz.");
            default:
                throw new CounterpartyUserDirectoryUnavailableException();
        }
    }

    private static CounterpartyCommandResponse ResponsibleNotEligible() =>
        new(CounterpartyCommandResult.ResponsibleUserNotEligible, 422,
            "Kişi sorumlu temsilci olarak atanamaz.",
            "Seçilen kişi bu şirketin etkin kullanıcısı değil. Listeden başka bir kişi seçin.",
            Resource: null, Conflict: null);

    private static string SerializeAccountResponsibleSnapshot(CompanyPartyAccount account) =>
        JsonSerializer.Serialize(new
        {
            account.Id,
            account.CompanyId,
            account.PartyId,
            account.ResponsibleUserId,
            account.Version,
        });
}
