namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// ALS-D99 (3): no new document is opened for a passive supplier, but what was opened before still closes. Orders, services and
/// unordered acceptances are only ever opened for an active supplier, so any one that exists for a passive account is an earlier one.
/// </summary>
public interface IPurchaseEarlierDocumentReadPortV1
{
    /// <summary>An approved order still to be received, or any accepted goods or service, of this supplier account.</summary>
    Task<bool> ExistsAsync(Guid companyId, Guid supplierPartyId, Guid companyAccountId, CancellationToken cancellationToken = default);
}
