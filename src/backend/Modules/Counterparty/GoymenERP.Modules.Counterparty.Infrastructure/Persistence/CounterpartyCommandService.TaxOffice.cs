using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D62 tax office edit (P2-c2). The tax office is not in CARI-DEC-004's critical list (legal name, VKN/TCKN, MERSIS,
/// IBAN), so it is changed directly, without maker-checker, under the tax identity update permission plus Cari read. The
/// Counterparty command shape: permissions measured first and re-validated before the single save, one Idempotency-Key
/// (stored terminal answers replay), the PARTY version as the fence, the company's account as the existence fence (no
/// account in the active company = 404), and one audit event per real change. A save of the stored value is a guarded
/// no-op (no new version, no audit). The save runs inside <see cref="CounterpartyDbContext.PermitTaxOfficeEdit"/>, the
/// only scope in which the persistence guard lets a stored tax office be replaced or cleared.
/// </summary>
internal sealed partial class CounterpartyCommandService
{
    private const string UpdateTaxOfficeCommandName = "counterparty.party.tax-office.update.v1";

    public async Task<CounterpartyCommandExecution> UpdateTaxOfficeAsync(
        Guid partyId, UpdateCounterpartyTaxOffice command,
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
        var taxOffice = NormalizeTaxOfficeInput(command.TaxOffice);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, TaxOffice = taxOffice,
        });

        var party = await FindFencedPartyAsync(metadata.CompanyId, partyId, tracking: true, cancellationToken);
        var existing = await FindCommandExecutionAsync(UpdateTaxOfficeCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, party is not null);
        }

        var refusal = party is null
            ? Responses.NotFound()
            : party.Version != expectedVersion
                ? Responses.VersionConflict(expectedVersion, party.Version)
                : taxOffice is not null && party.TaxIdentityNumber is null
                    ? TaxResponses.Refused(CounterpartyCommandResult.TaxOfficeRequiresTaxIdentity)
                    : null;
        if (refusal is not null)
        {
            return await CompleteCommandAsync(UpdateTaxOfficeCommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        var beforeVersion = party!.Version;
        var beforeTaxOffice = party.TaxOffice;
        using var permit = dbContext.PermitTaxOfficeEdit();
        if (!party.ChangeTaxOffice(taxOffice, DateTimeOffset.UtcNow))
        {
            // Guard the no-op with the same Version + rowversion predicate without advancing the logical business
            // version or writing an audit event.
            dbContext.Entry(party).Property(value => value.TaxOffice).IsModified = true;
            var unchanged = await CompleteCommandAsync(UpdateTaxOfficeCommandName, Responses.Succeeded(),
                keyHash, requestHash, metadata, new PartyConcurrencyContext(partyId, expectedVersion),
                cancellationToken, beforeSave);
            LogTaxOfficeCommand(metadata, partyId, changed: false, unchanged);
            return unchanged;
        }

        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.party.tax-office.changed.v1",
            "Counterparty.Party", party.Id.ToString("D"),
            "UpdateTaxOffice",
            beforeVersion, party.Version,
            AuditActorTypes.User, metadata.ActorId,
            CounterpartyTaxIdentityPermissionsV1.Update, scope.RoleCodes,
            SerializeTaxOfficeSnapshot(beforeTaxOffice, beforeVersion),
            SerializeTaxOfficeSnapshot(party.TaxOffice, party.Version),
            Reason: "Cari vergi dairesi güncelleme",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

        var result = await CompleteCommandAsync(UpdateTaxOfficeCommandName, Responses.Succeeded(),
            keyHash, requestHash, metadata, new PartyConcurrencyContext(partyId, expectedVersion),
            cancellationToken, beforeSave);
        LogTaxOfficeCommand(metadata, partyId, changed: true, result);
        return result;
    }

    /// <summary>The submitted tax office as the party would store it; too long or a control character is a 400.</summary>
    private static string? NormalizeTaxOfficeInput(string? taxOffice)
    {
        try
        {
            return Party.NormalizeTaxOffice(taxOffice);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException(
                $"taxOffice: Vergi dairesi {Party.TaxOfficeMaximumLength} karakterden uzun olamaz.", nameof(taxOffice));
        }
    }

    private static string SerializeTaxOfficeSnapshot(string? taxOffice, long version) =>
        JsonSerializer.Serialize(new { TaxOffice = taxOffice, Version = version });

    private void LogTaxOfficeCommand(
        CounterpartyCommandMetadata metadata, Guid partyId, bool changed, CounterpartyCommandExecution result)
    {
        logger.LogInformation(
            "Counterparty tax-office command completed. CompanyId={CompanyId} PartyId={PartyId} CorrelationId={CorrelationId} Result={Result} Changed={Changed} IsReplay={IsReplay}",
            metadata.CompanyId, partyId, metadata.CorrelationId, result.Response.Result, changed, result.IsReplay);
    }
}
