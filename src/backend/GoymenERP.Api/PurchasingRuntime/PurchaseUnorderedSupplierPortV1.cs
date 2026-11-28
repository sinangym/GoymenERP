using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>Translate the native narrow owner only; no generic Cari read is attempted.</summary>
public sealed class PurchaseUnorderedSupplierPortV1(ICounterpartyUnorderedSupplierSelectionV1 owner) : IPurchaseUnorderedSupplierPortV1
{
    public async Task<PurchasingPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default)
    {
        try
        {
            var value = await owner.ReadAsync(partyId, companyAccountId, cancellationToken);
            return value is null ? new(PurchasingPartyAccountOutcomeV1.NotFound, null)
                : new(PurchasingPartyAccountOutcomeV1.Found, new(value.PartyId, value.CompanyAccountId, value.CompanyId,
                    true, true, true, value.PartyVersion, value.AccountVersion));
        }
        catch (OperationCanceledException) { throw; }
        catch (UnauthorizedAccessException) { return new(PurchasingPartyAccountOutcomeV1.Denied, null); }
        catch { return new(PurchasingPartyAccountOutcomeV1.Unavailable, null); }
    }
}
