using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// SINAN-CEVAP R21 (AG-058-54): the payment list narrowed on the server. The page is the same company-filtered (query filter),
/// authorized (read permission before and after the read), newest-first keyset page as the plain list; the narrowing adds
/// "prepared by the caller" and/or one status. A preparer finds a payment returned to draft without knowing its id.
/// Equal preparation instants keep a stable order by id, so pages neither repeat nor skip a row.
/// </summary>
public sealed partial class ManualBankPaymentService
{
    public async Task<ReadResult<ManualBankPaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        ManualBankPaymentListFilter filter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(filter);
        if (!SameContext(context)) return new ReadResult<ManualBankPaymentPage>(ReadOutcome.Denied, null);
        int? status = filter.Status switch
        {
            null => null,
            ManualBankPaymentStatus.Draft => ManualBankPaymentStatuses.Draft,
            ManualBankPaymentStatus.Submitted => ManualBankPaymentStatuses.Submitted,
            ManualBankPaymentStatus.Approved => ManualBankPaymentStatuses.Approved,
            ManualBankPaymentStatus.Recorded => ManualBankPaymentStatuses.Recorded,
            _ => -1,
        };
        if (status == -1 || filter.PreparedByMe && string.IsNullOrWhiteSpace(context.ActorId))
            return new ReadResult<ManualBankPaymentPage>(ReadOutcome.NotFound, null);
        var decision = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, null, cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentPage>(decision);
        var query = dbContext.ManualBankPayments.AsNoTracking();
        if (filter.PreparedByMe)
        {
            var actor = context.ActorId;
            query = query.Where(row => row.PreparedBy == actor);
        }
        if (status is { } wanted) query = query.Where(row => row.Status == wanted);
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, context.CompanyId) is not { } after)
                return new ReadResult<ManualBankPaymentPage>(ReadOutcome.NotFound, null);
            query = query.Where(row => row.PreparedAtUtc < after.CreatedAtUtc
                || (row.PreparedAtUtc == after.CreatedAtUtc && row.Id.CompareTo(after.Id) < 0));
        }
        var rows = await query.OrderByDescending(row => row.PreparedAtUtc).ThenByDescending(row => row.Id)
            .Take(PageSize + 1).ToListAsync(cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentPage>(again);
        var page = rows.Take(PageSize).ToArray();
        var next = rows.Count > PageSize
            ? DraftListCursor.Encode(context.CompanyId, page[^1].PreparedAtUtc, page[^1].Id)
            : null;
        return new ReadResult<ManualBankPaymentPage>(
            ReadOutcome.Found,
            new ManualBankPaymentPage(context.CompanyId, page.Select(View).ToArray(), next));
    }
}
