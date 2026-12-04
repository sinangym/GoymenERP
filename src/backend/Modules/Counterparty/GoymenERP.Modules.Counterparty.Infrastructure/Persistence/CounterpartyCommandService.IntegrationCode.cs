using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D72 (Sinan, 2026-12-03, Issue #1189 7376170493): the accounting program (Mikro) Cari code — KIM-D60's integration
/// code on the company's account — is edited on the Cari card directly (no maker-checker) under its own permission
/// (<c>counterparty.accounts.integration-code.update</c>, registered, granted to nobody here) plus Cari read, audited, and
/// unique in the company: a code another account of the company holds is refused 409 <c>integration_code_taken</c> (the
/// filtered unique index answers a concurrent writer the same way). The Counterparty command shape: permissions measured
/// first and re-validated before the single save, one Idempotency-Key (stored terminal answers replay), the ACCOUNT
/// version as the fence (no account in the active company = 404), and one audit event per real change; a save of the
/// stored value is a guarded no-op (no new version, no audit).
/// </summary>
internal sealed partial class CounterpartyCommandService
{
    private const string UpdateIntegrationCodeCommandName = "counterparty.company-account.integration-code.update.v1";

    public async Task<CounterpartyCommandExecution> UpdateIntegrationCodeAsync(
        Guid partyId, UpdateCounterpartyIntegrationCode command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        var scope = await RequireCompanyWidePermissionAsync(
            CounterpartyIntegrationCodePermissionsV1.Update, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        Func<CancellationToken, Task> beforeSave = token => RequireCustomerGroupCommandStillAsync(
            metadata, CounterpartyIntegrationCodePermissionsV1.Update, token);
        RequirePartyId(partyId);
        var expectedVersion = CounterpartyContactInformationEditor.ParseVersion(command.ExpectedVersion);
        var integrationCode = NormalizeIntegrationCodeInput(command.IntegrationCode);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, IntegrationCode = integrationCode,
        });

        var account = await dbContext.CompanyPartyAccounts.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == metadata.CompanyId && candidate.PartyId == partyId,
            cancellationToken);
        var existing = await FindCommandExecutionAsync(UpdateIntegrationCodeCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, account is not null);
        }

        var refusal = account is null
            ? Responses.NotFound()
            : account.Version != expectedVersion
                ? Responses.VersionConflict(expectedVersion, account.Version)
                : integrationCode is not null
                  && !string.Equals(account.ExternalIntegrationCode, integrationCode, StringComparison.Ordinal)
                  && await IsIntegrationCodeHeldElsewhereAsync(metadata.CompanyId, integrationCode, account.Id,
                      cancellationToken)
                    ? IntegrationCodeTakenResponse()
                    : null;
        if (refusal is not null)
        {
            return await CompleteCommandAsync(UpdateIntegrationCodeCommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        var concurrency = new AccountConcurrencyContext(partyId, expectedVersion);
        var versionBefore = account!.Version;
        var codeBefore = account.ExternalIntegrationCode;
        if (!account.SetExternalIntegrationCode(integrationCode))
        {
            // Guard the no-op with the same Version + rowversion predicate without advancing the business version or
            // writing an audit event.
            dbContext.Entry(account).Property(value => value.ExternalIntegrationCode).IsModified = true;
            var unchanged = await CompleteCommandAsync(UpdateIntegrationCodeCommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
            LogIntegrationCodeCommand(metadata, account.Id, changed: false, unchanged);
            return unchanged;
        }

        await beforeSave(cancellationToken);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.company-account.integration-code.changed.v1",
            "Counterparty.CompanyPartyAccount", account.Id.ToString("D"),
            codeBefore is null ? "SetIntegrationCode" : integrationCode is null ? "ClearIntegrationCode" : "ChangeIntegrationCode",
            versionBefore, account.Version,
            AuditActorTypes.User, metadata.ActorId,
            CounterpartyIntegrationCodePermissionsV1.Update, scope.RoleCodes,
            SerializeIntegrationCodeSnapshot(codeBefore, versionBefore),
            SerializeIntegrationCodeSnapshot(account.ExternalIntegrationCode, account.Version),
            Reason: "Cari muhasebe programı (Mikro) cari kodu güncelleme",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

        CounterpartyCommandExecution result;
        try
        {
            result = await CompleteCommandAsync(UpdateIntegrationCodeCommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 } sql
                                                  && sql.Message.Contains(
                                                      "'UX_CompanyPartyAccounts_ExternalIntegrationCode'",
                                                      StringComparison.Ordinal))
        {
            // A concurrent writer took the code between the check and the save: the filtered unique index refused this
            // one; answer it as the same terminal refusal (the audit interceptor drops the draft with the failed save).
            // Only that index's violation is a taken code: a same-key race on the command receipt is replayed inside
            // CompleteCommandAsync, and any other duplicate stays an error rather than a wrong 409.
            dbContext.ChangeTracker.Clear();
            result = await CompleteCommandAsync(UpdateIntegrationCodeCommandName, IntegrationCodeTakenResponse(),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        LogIntegrationCodeCommand(metadata, account.Id, changed: true, result);
        return result;
    }

    /// <summary>
    /// KIM-D72: whether another account of the company holds the code. The comparison runs in SQL Server under the column's
    /// collation, the same one the filtered unique index <c>UX_CompanyPartyAccounts_ExternalIntegrationCode</c> enforces.
    /// </summary>
    private Task<bool> IsIntegrationCodeHeldElsewhereAsync(
        Guid companyId, string integrationCode, Guid accountId, CancellationToken cancellationToken) =>
        dbContext.CompanyPartyAccounts.AsNoTracking().AnyAsync(
            candidate => candidate.CompanyId == companyId
                && candidate.ExternalIntegrationCode == integrationCode
                && candidate.Id != accountId,
            cancellationToken);

    /// <summary>The submitted code as the account would store it; too long or a control character is a 400.</summary>
    private static string? NormalizeIntegrationCodeInput(string? integrationCode)
    {
        var normalized = integrationCode?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > CompanyPartyAccount.ExternalIntegrationCodeMaximumLength)
        {
            throw new ArgumentException(
                $"integrationCode: Muhasebe programı cari kodu {CompanyPartyAccount.ExternalIntegrationCodeMaximumLength} karakterden uzun olamaz.",
                nameof(integrationCode));
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "integrationCode: Muhasebe programı cari kodu kontrol karakteri içeremez.", nameof(integrationCode));
        }

        return normalized;
    }

    private static CounterpartyCommandResponse IntegrationCodeTakenResponse() => new(
        CounterpartyCommandResult.IntegrationCodeTaken, 409,
        "Cari kodu kullanılıyor.",
        "Bu muhasebe programı (Mikro) cari kodu bu şirkette başka bir caride kayıtlı. Kodu kontrol edin.",
        Resource: null, Conflict: null);

    private static string SerializeIntegrationCodeSnapshot(string? integrationCode, long version) =>
        JsonSerializer.Serialize(new { IntegrationCode = integrationCode, Version = version });

    private void LogIntegrationCodeCommand(
        CounterpartyCommandMetadata metadata, Guid accountId, bool changed, CounterpartyCommandExecution result)
    {
        logger.LogInformation(
            "Counterparty integration-code command completed. CompanyId={CompanyId} AccountId={AccountId} CorrelationId={CorrelationId} Result={Result} Changed={Changed} IsReplay={IsReplay}",
            metadata.CompanyId, accountId, metadata.CorrelationId, result.Response.Result, changed, result.IsReplay);
    }
}
