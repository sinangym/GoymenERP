using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingOffsetsBookedByAllocationTests
{
    /// <summary>An offset that also has its own standing voucher keeps the ordinary reversal: only a closed draft or no draft hands it to the allocation.</summary>
    [Fact]
    public async Task An_offset_with_its_own_standing_voucher_is_not_booked_by_its_allocation()
    {
        Guid none = Guid.NewGuid(), draft = Guid.NewGuid(), posted = Guid.NewGuid(), closed = Guid.NewGuid(), alone = Guid.NewGuid();
        await using var kit = new Kit();
        await kit.SeedAsync(Kit.Company, db =>
        {
            foreach (var offset in new[] { none, draft, posted, closed })
                db.SourceDocumentAdmissions.Add(new AccountingSourceDocumentAdmissionRow { CompanyId = Kit.Company, SourceDocumentId = Guid.NewGuid(),
                    DocumentKind = AccountingSourceDocumentKindsV1.AdvanceAllocation, InvoiceId = offset, FinalizedVersion = 1, Version = 1, Status = 2 });
            foreach (var (offset, status) in new[] { (draft, 1), (posted, 2), (closed, AccountingSourceVoucherDraftStatusV1.Closed), (alone, 1) })
                db.SourceDocumentVoucherDrafts.Add(new AccountingSourceDocumentVoucherDraftRow { CompanyId = Kit.Company, Id = Guid.NewGuid(), SourceDocumentId = Guid.NewGuid(),
                    DocumentKind = AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind, InvoiceId = offset, FinalizedVersion = 1, Version = 1, Status = status });
        });
        kit.Fence();

        var booked = await AccountingWaitingAdmissionsV1.OffsetsBookedByAllocation(kit.Db, Kit.Company).ToListAsync();

        Assert.Equal(new[] { none, closed }.Order(), booked.Order());
    }
}
