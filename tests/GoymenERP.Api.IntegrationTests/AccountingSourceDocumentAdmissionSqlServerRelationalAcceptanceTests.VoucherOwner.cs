using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>M-01: Mikro makes the voucher of sales and purchase invoices (SENTETIK facts).</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// A 1,440 invoice drafted before Mikro became the owner cannot be posted; the next invoice is kept without a voucher, apart from the
    /// waiting list; a customer return does not take over the invoice's owner; a 1,000 collection gets its draft as before.
    /// </summary>
    [SqlServerFact]
    public async Task An_invoice_owned_by_Mikro_gets_no_voucher_while_collections_go_on()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        var older = await run.AdmitAsync(CompanyA, Request(CompanyA));
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, older.Outcome);
        await ActivateMovementMappingAsync(run);
        run.Owners.Kinds[AccountingSourceDocumentKindsV1.SalesInvoice] = AccountingVoucherOwnerV1.Mikro;
        run.Owners.Kinds[AccountingSourceDocumentKindsV1.SalesReturnInvoice] = AccountingVoucherOwnerV1.Unknown;

        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, older.VoucherDraftId!.Value, _ => Task.CompletedTask));
        Assert.Equal(AccountingVoucherOwnerRulesV1.ApprovalRefused, refused.Code);

        var invoice = Guid.Parse("e0420000-0000-4000-8000-0000000000c1");
        var next = Request(CompanyA) with
        {
            InvoiceId = invoice, SourceDocumentId = Guid.Parse("e0420000-0000-4000-8000-0000000000c2"),
            IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
        };
        var racing = await Task.WhenAll(run.AdmitAsync(CompanyA, next), run.AdmitAsync(CompanyA, next));
        Assert.All(racing, answer => Assert.Null(answer.VoucherDraftId));
        var kept = await run.AdmitAsync(CompanyA, next);
        Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro, true), (kept.Reason, kept.Parked));
        var returned = CustomerReturn(CompanyA, 1, 100m, 20m);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown, (await run.AdmitAsync(CompanyA, returned)).Reason);
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'sales-invoice'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE DocumentKind = N'party-cash-receipt'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(returned.SourceDocumentId, Assert.Single(await Waiting(run, CompanyA)).SourceDocumentId);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.Equal(next.SourceDocumentId, Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>()
                .ListMikroOwnedAsync()).SourceDocumentId);
            // The older draft is still there, marked apart from the drafts that wait for an approval.
            var drafts = await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync();
            Assert.Equal([older.VoucherDraftId!.Value], drafts.Where(x => x.MikroOwned == true).Select(x => x.Id));
            Assert.Null(Assert.Single(drafts, x => x.DocumentKind == AccountingSourceDocumentKindsV1.PartyCashReceipt).MikroOwned);
            // Approvals and their reminders read the same source: the collection asks for an approval, the older invoice draft does not.
            Assert.DoesNotContain(older.VoucherDraftId!.Value, await PendingApprovals(run));
            Assert.Single(await PendingApprovals(run));
            // A new mapping offers the return again, never the invoice that Mikro books.
            Assert.Equal([returned.SourceDocumentId], await scope.ServiceProvider.GetRequiredService<IAccountingWaitingSourceDocumentReadV1>().ListAsync());
        }

        await using (var foreign = run.Factory.Services.CreateAsyncScope())
        {
            foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyB);
            Assert.Empty(await foreign.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListMikroOwnedAsync());
        }

        // An unreadable record is no permission to book.
        run.Owners.Unreadable = true;
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown, (await run.AdmitAsync(CompanyA, next)).Reason);
        refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, older.VoucherDraftId!.Value, _ => Task.CompletedTask));
        Assert.Equal(AccountingVoucherOwnerRulesV1.ApprovalRefused, refused.Code);

        // An owner nobody knows is said so on the draft, and the draft leaves the approvals as well.
        run.Owners.Unreadable = false;
        run.Owners.Kinds[AccountingSourceDocumentKindsV1.SalesInvoice] = AccountingVoucherOwnerV1.Unknown;
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var waiting = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync(), x => x.Id == older.VoucherDraftId);
            Assert.True(waiting.OwnerUnknown); Assert.Null(waiting.MikroOwned);
            Assert.DoesNotContain(older.VoucherDraftId!.Value, await PendingApprovals(run));
        }

        // Only the record changes the answer: with the ERP as owner the older draft posts once.
        run.Owners.Kinds.Clear();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.All(await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync(), x => { Assert.Null(x.MikroOwned); Assert.Null(x.OwnerUnknown); });
            Assert.Contains(older.VoucherDraftId!.Value, await PendingApprovals(run));
        }

        Assert.Equal("Posted", (await ApproveVoucher(run, older.VoucherDraftId!.Value, _ => Task.CompletedTask)).Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
    }

    private static async Task<IReadOnlyList<Guid>> PendingApprovals(Run run)
    {
        await using var owner = new VoucherApprovalScope(run);
        var source = new AccountingSourceVoucherWorkInboxSourceV1(owner.Db, new(owner.Company, owner.User, owner.Authority), owner.Service, run.Owners);
        var context = new WorkInboxSourceContextV1(CompanyA, owner.User.UserId, "SENTETIK-owner", null);
        var listed = await source.ListPendingAsync(context, 10, CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, listed.Outcome);
        // An item opened before the owner changed is no longer pending either.
        foreach (var draft in await owner.Db.SourceDocumentVoucherDrafts.Where(row => row.DocumentKind == AccountingSourceDocumentKindsV1.SalesInvoice).ToListAsync())
        {
            Assert.Equal(run.Owners.Kinds.Count == 0, (await source.ReadDecisionAsync(context, draft.Id, CancellationToken.None))!.Pending);
        }

        return [.. listed.Items!.Select(item => item.ItemId)];
    }
}
