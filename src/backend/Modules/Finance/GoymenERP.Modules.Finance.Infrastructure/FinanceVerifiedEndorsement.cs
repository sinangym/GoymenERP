using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D276: THE one definition of an endorsement that counts as the customer's money — the instrument is
/// EndorsementSettled AND its settlement step carries the document that verifies the endorsee's collection. Delivery, the
/// endorsement or the due date alone give no right; a settlement without evidence (an opening one or one recorded before
/// FNS-D276) is not verified; a revoked settlement (Bounced / Protested) is not EndorsementSettled any more.
/// <para>
/// Every money-use reader goes through it: the cash cover's collected money (peşin shipment gate) and so the refundable
/// measure (<see cref="FinanceCustomerRefundCashUseGuard"/> reads the same cover), and which endorsement allocations
/// (invoice offsets) count as a payment of their item there. Only the UNALLOCATED part of a verified endorsement is
/// collected money (the allocated part already reduced its invoice item: it never counts twice). The credit (Vadeli) risk
/// keeps the P2-f1a rule (Endorsed and EndorsementSettled) and does not use this.
/// </para>
/// </summary>
internal static class FinanceVerifiedEndorsement
{
    /// <summary>The verified EndorsementSettled instruments of the company (company-pinned beside the tenant filter).</summary>
    internal static IQueryable<Guid> VerifiedSettledIds(FinanceDbContext dbContext, Guid companyId)
    {
        const int endorsed = (int)CustomerInstrumentStatus.Endorsed;
        const int settled = (int)CustomerInstrumentStatus.EndorsementSettled;
        return from step in dbContext.CustomerInstrumentMovements
            join instrument in dbContext.CustomerInstruments on step.InstrumentId equals instrument.Id
            where step.CompanyId == companyId && instrument.CompanyId == companyId && step.FromStatus == endorsed
                && step.ToStatus == settled && step.EvidenceReferenceKey != null && instrument.Status == settled
            select instrument.Id;
    }
}
