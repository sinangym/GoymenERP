using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// KIM-D73 (Sinan 2026-12-03, Issue #1189 7376170493) foreign tax identity on the Cari card, "as the VKN": while the
/// party carries none, its country + tax number is entered directly under the tax identity update permission plus Cari
/// read; a stored one is never replaced here (409 <c>foreign_tax_identity_change_requires_approval</c>: the change needs a
/// second person's approval, a separate path). The same country + number on another Cari card of the ACTIVE company is a
/// warning (the duplicate probe and the read), never a refusal. The Counterparty command shape: permissions measured first
/// and re-validated before the single save, one Idempotency-Key (stored terminal answers replay), the PARTY version as
/// the fence, the company's account as the existence fence (no account in the active company = 404), and one audit event.
/// </summary>
internal sealed partial class CounterpartyCommandService
{
    private const string EnterForeignTaxIdentityCommandName = "counterparty.party.foreign-tax-identity.enter.v1";

    public async Task<CounterpartyForeignTaxIdentityDuplicateCheck> CheckForeignTaxIdentityDuplicatesAsync(
        string countryCode, string taxNumber, CancellationToken cancellationToken)
    {
        var fence = CounterpartyContactInformationAuthorityFence.Capture(currentUser, companyContext);
        await RequireCompanyWidePermissionAsync(CounterpartyTaxIdentityPermissionsV1.Update, cancellationToken);
        await RequireCompanyWidePermissionAsync(ErpPermissions.CounterpartyPartiesRead, cancellationToken);
        var (country, number) = NormalizeForeignTaxIdentityInput(countryCode, taxNumber);
        // No party is excluded: the card's own party carries no foreign identity while its first entry is offered, and a
        // pre-create probe has no party at all.
        var result = new CounterpartyForeignTaxIdentityDuplicateCheck(country, number,
            await FindForeignDuplicatesAsync(fence.CompanyId, Guid.Empty, country, number, cancellationToken));
        await fence.RequireStillAsync(currentUser, companyContext, authorityRevalidationService,
            [ErpPermissions.CounterpartyPartiesRead, CounterpartyTaxIdentityPermissionsV1.Update], cancellationToken);
        return result;
    }

    public async Task<CounterpartyCommandExecution> EnterForeignTaxIdentityAsync(
        Guid partyId, EnterCounterpartyForeignTaxIdentity command,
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
        var (country, number) = NormalizeForeignTaxIdentityInput(command.CountryCode, command.TaxNumber);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            PartyId = partyId, ExpectedVersion = expectedVersion, CountryCode = country, TaxNumber = number,
        });

        var party = await FindFencedPartyAsync(metadata.CompanyId, partyId, tracking: true, cancellationToken);
        var existing = await FindCommandExecutionAsync(EnterForeignTaxIdentityCommandName, keyHash, cancellationToken);
        if (existing is not null)
        {
            await beforeSave(cancellationToken);
            return ReplayFenced(existing, requestHash, metadata, party is not null);
        }

        var refusal = party is null
            ? Responses.NotFound()
            : party.Version != expectedVersion
                ? Responses.VersionConflict(expectedVersion, party.Version)
                : party.ForeignTaxCountryCode is not null || party.ForeignTaxNumber is not null
                    ? TaxResponses.Refused(CounterpartyCommandResult.ForeignTaxIdentityChangeRequiresApproval)
                    : null;
        if (refusal is not null)
        {
            return await CompleteCommandAsync(EnterForeignTaxIdentityCommandName, refusal,
                keyHash, requestHash, metadata, null, cancellationToken, beforeSave);
        }

        var beforeVersion = party!.Version;
        party.EnterForeignTaxIdentity(country, number, DateTimeOffset.UtcNow);
        auditEventCollector.Enqueue(new AuditEventDraft(
            metadata.CompanyId,
            "counterparty.party.foreign-tax-identity.entered.v1",
            "Counterparty.Party", party.Id.ToString("D"),
            "EnterForeignTaxIdentity",
            beforeVersion, party.Version,
            AuditActorTypes.User, metadata.ActorId,
            CounterpartyTaxIdentityPermissionsV1.Update, scope.RoleCodes,
            SerializeForeignTaxIdentitySnapshot(null, null, beforeVersion),
            SerializeForeignTaxIdentitySnapshot(party.ForeignTaxCountryCode, party.ForeignTaxNumber, party.Version),
            Reason: "Cari yurt dışı vergi kimliği ilk giriş",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

        var result = await CompleteCommandAsync(EnterForeignTaxIdentityCommandName, Responses.Succeeded(),
            keyHash, requestHash, metadata, new PartyConcurrencyContext(partyId, expectedVersion),
            cancellationToken, beforeSave);
        // The number itself is never logged (it may identify a natural person).
        logger.LogInformation(
            "Counterparty foreign tax identity command completed. CompanyId={CompanyId} PartyId={PartyId} CorrelationId={CorrelationId} Result={Result} IsReplay={IsReplay}",
            metadata.CompanyId, partyId, metadata.CorrelationId, result.Response.Result, result.IsReplay);
        return result;
    }

    /// <summary>
    /// Other Cari cards of the active company whose party carries the same country + number. Only this company's accounts
    /// are joined, so a card another company holds is never named here. KIM-D65: the duplicate check leaves placeholder
    /// numbers (the opening batch's list) out.
    /// </summary>
    private async Task<IReadOnlyList<CounterpartyTaxIdentityDuplicate>> FindForeignDuplicatesAsync(
        Guid companyId, Guid partyId, string countryCode, string number, CancellationToken cancellationToken)
    {
        if (CounterpartyOpeningBatchFormatV1.TaxIdentityPlaceholders.Contains(number, StringComparer.Ordinal))
            return [];
        var rows = await (
                from account in dbContext.CompanyPartyAccounts.AsNoTracking()
                join party in dbContext.Parties.AsNoTracking() on account.PartyId equals party.Id
                where account.CompanyId == companyId
                    && party.Id != partyId
                    && party.ForeignTaxCountryCode == countryCode
                    && party.ForeignTaxNumber == number
                orderby party.Id
                select new { party.Id, party.Code, party.LegalName, account.IsActive })
            .Take(DuplicateLimit)
            .ToListAsync(cancellationToken);
        return rows
            .Select(row => new CounterpartyTaxIdentityDuplicate(row.Id, row.Code.Value, row.LegalName, row.IsActive))
            .OrderBy(row => row.Code, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The submitted pair as the party would store it; anything else (one side blank, TR, too long) is a 400.</summary>
    private static (string CountryCode, string Number) NormalizeForeignTaxIdentityInput(string? countryCode, string? number)
    {
        try
        {
            var (country, value) = Party.NormalizeForeignTaxIdentity(countryCode, number);
            return country is null || value is null
                ? throw new ArgumentException(
                    "countryCode: Yurt dışı vergi kimliği ülke ve numarayla birlikte girilir.", nameof(countryCode))
                : (country, value);
        }
        catch (ArgumentOutOfRangeException exception) when (exception.ParamName == nameof(countryCode))
        {
            throw new ArgumentException(
                "countryCode: Ülke kodu TR dışında iki Latin harfi olmalıdır (ISO 3166-1).", nameof(countryCode));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException(
                $"taxNumber: Yurt dışı vergi numarası {Party.ForeignTaxNumberMaximumLength} karakterden uzun olamaz.",
                nameof(number));
        }
    }

    private static string SerializeForeignTaxIdentitySnapshot(string? countryCode, string? number, long version) =>
        JsonSerializer.Serialize(new
        {
            ForeignTaxCountryCode = countryCode,
            ForeignTaxNumber = MaskForeignTaxNumber(number),
            Version = version,
        });

    /// <summary>As the VKN/TCKN in audit: only the last four characters stay readable (all masked when shorter).</summary>
    private static string? MaskForeignTaxNumber(string? number) => number is null
        ? null
        : number.Length <= 4
            ? new string('*', number.Length)
            : $"{new string('*', number.Length - 4)}{number[^4..]}";
}
