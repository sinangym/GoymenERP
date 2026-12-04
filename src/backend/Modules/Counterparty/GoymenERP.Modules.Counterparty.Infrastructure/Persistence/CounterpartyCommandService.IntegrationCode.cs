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
/// KIM-D92 (Sinan, 2026-12-04): the account carries two Mikro codes. This code becomes the sales (customer) code and the
/// purchase (supplier) code is edited the same way on its own route, under the same permission (the decision adds none).
/// Each field is unique in the company (its own filtered unique index); a code another account of the company holds in
/// either field is refused, while one account may hold the same code in both fields (KIM-D101). Implementation detail
/// (reversible): the cross-field check is the service's read; the indexes enforce each field.
/// </summary>
internal sealed partial class CounterpartyCommandService
{
    private const string UpdateIntegrationCodeCommandName = "counterparty.company-account.integration-code.update.v1";
    private const string UpdatePurchaseIntegrationCodeCommandName =
        "counterparty.company-account.purchase-integration-code.update.v1";

    private static readonly IntegrationCodeField SalesIntegrationCodeField = new(
        UpdateIntegrationCodeCommandName,
        "integrationCode",
        "Muhasebe programı cari kodu",
        account => account.ExternalIntegrationCode,
        (account, code) => account.SetExternalIntegrationCode(code),
        nameof(CompanyPartyAccount.ExternalIntegrationCode),
        "'UX_CompanyPartyAccounts_ExternalIntegrationCode'",
        "counterparty.company-account.integration-code.changed.v1",
        ("SetIntegrationCode", "ChangeIntegrationCode", "ClearIntegrationCode"),
        "Cari muhasebe programı (Mikro) cari kodu güncelleme",
        "Bu muhasebe programı (Mikro) cari kodu bu şirkette başka bir caride kayıtlı. Kodu kontrol edin.");

    private static readonly IntegrationCodeField PurchaseIntegrationCodeField = new(
        UpdatePurchaseIntegrationCodeCommandName,
        "purchaseIntegrationCode",
        "Mikro alış (tedarikçi) kodu",
        account => account.ExternalPurchaseIntegrationCode,
        (account, code) => account.SetExternalPurchaseIntegrationCode(code),
        nameof(CompanyPartyAccount.ExternalPurchaseIntegrationCode),
        "'UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode'",
        "counterparty.company-account.purchase-integration-code.changed.v1",
        ("SetPurchaseIntegrationCode", "ChangePurchaseIntegrationCode", "ClearPurchaseIntegrationCode"),
        "Cari Mikro alış (tedarikçi) kodu güncelleme",
        "Bu Mikro alış (tedarikçi) kodu bu şirkette başka bir caride kayıtlı. Kodu kontrol edin.");

    public Task<CounterpartyCommandExecution> UpdateIntegrationCodeAsync(
        Guid partyId, UpdateCounterpartyIntegrationCode command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return UpdateAccountIntegrationCodeAsync(SalesIntegrationCodeField, partyId, command.ExpectedVersion,
            command.IntegrationCode,
            (expectedVersion, code) => new { PartyId = partyId, ExpectedVersion = expectedVersion, IntegrationCode = code },
            metadata, cancellationToken);
    }

    public Task<CounterpartyCommandExecution> UpdatePurchaseIntegrationCodeAsync(
        Guid partyId, UpdateCounterpartyPurchaseIntegrationCode command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return UpdateAccountIntegrationCodeAsync(PurchaseIntegrationCodeField, partyId, command.ExpectedVersion,
            command.PurchaseIntegrationCode,
            (expectedVersion, code) => new
            {
                PartyId = partyId, ExpectedVersion = expectedVersion, PurchaseIntegrationCode = code,
            },
            metadata, cancellationToken);
    }

    private async Task<CounterpartyCommandExecution> UpdateAccountIntegrationCodeAsync<TRequestFingerprint>(
        IntegrationCodeField field, Guid partyId, string expectedVersionText, string? submittedCode,
        Func<long, string?, TRequestFingerprint> fingerprint,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ValidateCommandMetadata(metadata);
        var scope = await RequireCompanyWidePermissionAsync(
            CounterpartyIntegrationCodePermissionsV1.Update, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        Func<CancellationToken, Task> beforeSave = token => RequireCustomerGroupCommandStillAsync(
            metadata, CounterpartyIntegrationCodePermissionsV1.Update, token);
        RequirePartyId(partyId);
        var expectedVersion = CounterpartyContactInformationEditor.ParseVersion(expectedVersionText);
        var integrationCode = NormalizeIntegrationCodeInput(submittedCode, field);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(fingerprint(expectedVersion, integrationCode));

        var account = await dbContext.CompanyPartyAccounts.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == metadata.CompanyId && candidate.PartyId == partyId,
            cancellationToken);
        var existing = await FindCommandExecutionAsync(field.CommandName, keyHash, cancellationToken);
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
                  && !string.Equals(field.Read(account), integrationCode, StringComparison.Ordinal)
                  && await IsIntegrationCodeHeldElsewhereAsync(metadata.CompanyId, integrationCode, account.Id,
                      cancellationToken)
                    ? IntegrationCodeTakenResponse(field)
                    : null;
        if (refusal is not null)
        {
            return await CompleteCommandAsync(field.CommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        var concurrency = new AccountConcurrencyContext(partyId, expectedVersion);
        var versionBefore = account!.Version;
        var codeBefore = field.Read(account);
        if (!field.Write(account, integrationCode))
        {
            // Guard the no-op with the same Version + rowversion predicate without advancing the business version or
            // writing an audit event.
            dbContext.Entry(account).Property(field.PropertyName).IsModified = true;
            var unchanged = await CompleteCommandAsync(field.CommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
            LogIntegrationCodeCommand(field, metadata, account.Id, changed: false, unchanged);
            return unchanged;
        }

        await beforeSave(cancellationToken);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            field.AuditEventType,
            "Counterparty.CompanyPartyAccount", account.Id.ToString("D"),
            codeBefore is null ? field.AuditActions.Set
                : integrationCode is null ? field.AuditActions.Clear : field.AuditActions.Change,
            versionBefore, account.Version,
            AuditActorTypes.User, metadata.ActorId,
            CounterpartyIntegrationCodePermissionsV1.Update, scope.RoleCodes,
            SerializeIntegrationCodeSnapshot(field, codeBefore, versionBefore),
            SerializeIntegrationCodeSnapshot(field, field.Read(account), account.Version),
            Reason: field.AuditReason,
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

        CounterpartyCommandExecution result;
        try
        {
            result = await CompleteCommandAsync(field.CommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, concurrency, cancellationToken, beforeSave);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 } sql
                                                  && sql.Message.Contains(field.UniqueIndexToken, StringComparison.Ordinal))
        {
            // A concurrent writer took the code between the check and the save: the field's filtered unique index refused
            // this one; answer it as the same terminal refusal (the audit interceptor drops the draft with the failed save).
            // Only that index's violation is a taken code: a same-key race on the command receipt is replayed inside
            // CompleteCommandAsync, and any other duplicate stays an error rather than a wrong 409.
            dbContext.ChangeTracker.Clear();
            result = await CompleteCommandAsync(field.CommandName, IntegrationCodeTakenResponse(field),
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        LogIntegrationCodeCommand(field, metadata, account.Id, changed: true, result);
        return result;
    }

    /// <summary>
    /// KIM-D72/KIM-D92: whether another account of the company holds the code, in its sales or its purchase field. The
    /// comparison runs in SQL Server under the columns' collation, the same one the filtered unique indexes
    /// <c>UX_CompanyPartyAccounts_ExternalIntegrationCode</c> and <c>UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode</c>
    /// enforce.
    /// </summary>
    private Task<bool> IsIntegrationCodeHeldElsewhereAsync(
        Guid companyId, string integrationCode, Guid accountId, CancellationToken cancellationToken) =>
        dbContext.CompanyPartyAccounts.AsNoTracking().AnyAsync(
            candidate => candidate.CompanyId == companyId
                && (candidate.ExternalIntegrationCode == integrationCode
                    || candidate.ExternalPurchaseIntegrationCode == integrationCode)
                && candidate.Id != accountId,
            cancellationToken);

    /// <summary>The submitted code as the account would store it; too long or a control character is a 400.</summary>
    private static string? NormalizeIntegrationCodeInput(string? integrationCode, IntegrationCodeField field)
    {
        var normalized = integrationCode?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > CompanyPartyAccount.ExternalIntegrationCodeMaximumLength)
        {
            throw new ArgumentException(
                $"{field.MemberName}: {field.Label} {CompanyPartyAccount.ExternalIntegrationCodeMaximumLength} karakterden uzun olamaz.",
                field.MemberName);
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"{field.MemberName}: {field.Label} kontrol karakteri içeremez.", field.MemberName);
        }

        return normalized;
    }

    private static CounterpartyCommandResponse IntegrationCodeTakenResponse(IntegrationCodeField field) => new(
        CounterpartyCommandResult.IntegrationCodeTaken, 409,
        "Cari kodu kullanılıyor.",
        field.TakenDetail,
        Resource: null, Conflict: null);

    private static string SerializeIntegrationCodeSnapshot(IntegrationCodeField field, string? integrationCode, long version) =>
        field.CommandName == UpdateIntegrationCodeCommandName
            ? JsonSerializer.Serialize(new { IntegrationCode = integrationCode, Version = version })
            : JsonSerializer.Serialize(new { PurchaseIntegrationCode = integrationCode, Version = version });

    private void LogIntegrationCodeCommand(
        IntegrationCodeField field, CounterpartyCommandMetadata metadata, Guid accountId, bool changed,
        CounterpartyCommandExecution result)
    {
        logger.LogInformation(
            "Counterparty integration-code command completed. Command={Command} CompanyId={CompanyId} AccountId={AccountId} CorrelationId={CorrelationId} Result={Result} Changed={Changed} IsReplay={IsReplay}",
            field.CommandName, metadata.CompanyId, accountId, metadata.CorrelationId, result.Response.Result, changed,
            result.IsReplay);
    }

    /// <summary>One of the account's two Mikro code fields (KIM-D92): what differs between the sales and purchase routes.</summary>
    private sealed record IntegrationCodeField(
        string CommandName,
        string MemberName,
        string Label,
        Func<CompanyPartyAccount, string?> Read,
        Func<CompanyPartyAccount, string?, bool> Write,
        string PropertyName,
        string UniqueIndexToken,
        string AuditEventType,
        (string Set, string Change, string Clear) AuditActions,
        string AuditReason,
        string TakenDetail);
}
