using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>KIM-D63: read-only completeness of one cari for one purpose in the resolved company. Writes nothing.</summary>
internal sealed class CounterpartyCompletenessReader(CounterpartyDbContext dbContext, ICompanyContext companyContext)
    : ICounterpartyCompletenessReadPortV1
{
    public async Task<CounterpartyCompletenessV1> ReadAsync(Guid companyId, Guid partyId, CounterpartyCompletenessPurposeV1 purpose,
        CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || partyId == Guid.Empty || !Enum.IsDefined(purpose))
            throw new ArgumentException("Completeness needs a company, a party and a known purpose.");
        if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
            throw new UnauthorizedAccessException("Completeness is read only in the resolved company.");
        try
        {
            var account = await dbContext.CompanyPartyAccounts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.PartyId == partyId, cancellationToken);
            var party = account is null ? null : await dbContext.Parties.AsNoTracking().SingleOrDefaultAsync(x => x.Id == partyId, cancellationToken);
            if (account is null || party is null) return new(CounterpartyCompletenessOutcomeV1.NotFound, null, null, []);
            var addresses = CounterpartyContactInformationEditor.Load(account.ContactInformationJson).Addresses;
            var ibans = purpose == CounterpartyCompletenessPurposeV1.SupplierPayment
                ? await dbContext.PartyIbans.AsNoTracking().Where(x => x.CompanyId == companyId && x.PartyId == partyId && x.IsActive)
                    .Select(x => x.Iban).ToListAsync(cancellationToken)
                : [];
            IReadOnlyList<string> missing = CounterpartyCompletenessRulesV1.Missing(purpose, new(account.IsActive && party.IsActive, party.LegalName,
                party.TaxIdentityNumber, party.ForeignTaxCountryCode, party.ForeignTaxNumber,
                addresses.Any(x => x.IsActive && !string.IsNullOrWhiteSpace(x.Line1)),
                ibans.Any(x => CounterpartyIbanV1.IsValid(CounterpartyIbanV1.Normalize(x)))));
            var state = !(party.IsActive && account.IsActive) ? CounterpartyLifecycleV1.Inactive
                : party.IsDraft ? CounterpartyLifecycleV1.Draft : CounterpartyLifecycleV1.Active;
            // A draft passes an order but never an official document or a payment, even when its fields are complete.
            if (party.IsDraft && purpose != CounterpartyCompletenessPurposeV1.Order)
                missing = [.. missing, CounterpartyCompletenessFieldsV1.Activation];
            return new(missing.Count == 0 ? CounterpartyCompletenessOutcomeV1.Complete : CounterpartyCompletenessOutcomeV1.Incomplete,
                state, party.Version.ToString(CultureInfo.InvariantCulture), missing);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or UnauthorizedAccessException or ArgumentException))
        {
            return new(CounterpartyCompletenessOutcomeV1.Unavailable, null, null, []);
        }
    }
}
