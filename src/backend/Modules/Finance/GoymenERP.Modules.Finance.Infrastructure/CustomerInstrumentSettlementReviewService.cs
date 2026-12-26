using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D276: the Finance review list of revoked endorsement settlements — the open reviews of the server-resolved company,
/// newest first, in a bounded window. Read-only under <c>ReadCustomerInstruments</c> (the portfolio's own read), fenced
/// before and after the read like the portfolio list; every amount only with a fresh <c>ReadCustomerInstrumentAmount</c>.
/// </summary>
public sealed class CustomerInstrumentSettlementReviewService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions) : ICustomerInstrumentSettlementReviewService
{
    public async Task<ReadResult<CustomerInstrumentSettlementReviewPage>> ListAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentSettlementReviewPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentSettlementReviewPage>(Refusal(read), null);
        }

        const int open = (int)CustomerInstrumentSettlementReviewStatus.Open;
        var rows = await (
                from review in dbContext.CustomerInstrumentSettlementReviews.AsNoTracking()
                join instrument in dbContext.CustomerInstruments.AsNoTracking() on review.InstrumentId equals instrument.Id
                where review.CompanyId == context.CompanyId && review.Status == open
                orderby review.RecordedAtUtc descending, review.Id
                select new { Review = review, instrument.Kind, instrument.SerialNumber, instrument.PartyId,
                    instrument.CompanyAccountId, instrument.CurrencyId, instrument.AmountText })
            .Take(ICustomerInstrumentSettlementReviewService.Window + 1)
            .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentSettlementReviewPage>(Refusal(again), null);
        }

        if (rows.Any(row => row.CurrencyId != row.Review.CurrencyId))
        {
            // A review Finance cannot reconcile with its instrument is never shown as a figure.
            return new ReadResult<CustomerInstrumentSettlementReviewPage>(ReadOutcome.Unavailable, null);
        }

        var disclosure = amount switch
        {
            PermissionDecision.Allowed => AmountDisclosure.Visible,
            PermissionDecision.Denied => AmountDisclosure.Redacted,
            _ => AmountDisclosure.Unavailable,
        };
        AmountView Amount(string text, Guid currencyId) => disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(text, currencyId))
            : new AmountView(disclosure, null);
        return new ReadResult<CustomerInstrumentSettlementReviewPage>(ReadOutcome.Found,
            new CustomerInstrumentSettlementReviewPage(context.CompanyId,
                [.. rows.Take(ICustomerInstrumentSettlementReviewService.Window).Select(row => new CustomerInstrumentSettlementReviewView(
                    row.Review.Id, row.Review.CompanyId, row.Review.InstrumentId, (CustomerInstrumentKind)row.Kind,
                    row.SerialNumber, row.PartyId, row.CompanyAccountId, row.CurrencyId,
                    Amount(row.AmountText, row.CurrencyId), Amount(row.Review.UsedAmountText, row.CurrencyId),
                    Amount(row.Review.UnusedAmountText, row.CurrencyId), row.Review.Reason, row.Review.RevokedOn,
                    (CustomerInstrumentSettlementReviewStatus)row.Review.Status, row.Review.RecordedBy,
                    row.Review.RecordedAtUtc))],
                rows.Count > ICustomerInstrumentSettlementReviewService.Window));
    }

    private static ReadOutcome Refusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);
}
