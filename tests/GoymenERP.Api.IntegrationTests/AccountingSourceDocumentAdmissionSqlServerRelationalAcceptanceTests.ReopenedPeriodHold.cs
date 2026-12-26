using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D264 A2, part 1 (safe hold) on real SQL Server: an automatic source voucher into a period that was closed and then
/// reopened writes no journal and stays visibly waiting (PeriodWaiting, refusal source_voucher_period_waiting); before the
/// close, a voucher into the same normal open period posts its journal as today. SENTETIK data only.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D264_safe_hold_an_automatic_voucher_into_a_reopened_period_writes_no_journal_and_stays_period_waiting()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        const string journals = "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c";

        // A normal open period: the voucher posts its journal as today.
        var (posted, periodId, _) = await PostedSourceOnSql(run, 1);
        Assert.Equal(1, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));

        // The period is closed (real close and carry) and reopened (proposal and a different approver).
        var closedVersion = await run.ScalarAsync<long>("SELECT Version FROM accounting.Periods WHERE CompanyId=@c AND Id=@p",
            ("@c", CompanyA), ("@p", periodId));
        await AccountingPeriodCarrySqlFixture.CloseAsync(run.Factory, CompanyA, periodId, closedVersion, ReversalChecker,
            VoucherMetadata(ReversalChecker));

        // YOL-D264: a document of the closed month waits for a period decision, also while the next month is open; nothing is booked there by itself.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Periods WHERE Status = 1 AND StartsOn = '2026-12-01'"));
        var late = Guid.NewGuid();
        var lateId = (await run.AdmitAsync(CompanyA, Request(CompanyA) with
        {
            InvoiceId = late, SourceDocumentId = Guid.NewGuid(), IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(late, 1),
        })).VoucherDraftId!.Value;
        Assert.Equal(("PeriodWaiting", (bool?)true), await LateAsync());
        var journalsOfClosedMonth = await run.ScalarAsync<int>(journals, ("@c", CompanyA));
        Assert.Equal("source_voucher_period_waiting", (await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, lateId, _ => Task.CompletedTask))).Code);
        Assert.Equal(journalsOfClosedMonth, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));
        var periodVersion = await run.ScalarAsync<long>("SELECT Version FROM accounting.Periods WHERE CompanyId=@c AND Id=@p",
            ("@c", CompanyA), ("@p", periodId));
        var reopening = Guid.NewGuid();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var store = (IAccountingPeriodReopeningStoreV1)AccountingPeriodCarrySqlFixture.Store(scope.ServiceProvider, run.Factory.Services, VoucherChecker);
            await store.ProposeReopeningAsync(periodId, new(periodVersion, reopening, "SENTETIK yeniden acma"), VoucherChecker,
                VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingPermissionManifestV1.PeriodsPropose }, default);
        }
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var store = (IAccountingPeriodReopeningStoreV1)AccountingPeriodCarrySqlFixture.Store(scope.ServiceProvider, run.Factory.Services, ReversalChecker);
            await store.ApproveReopeningAsync(periodId, reopening, new(1, periodVersion), ReversalChecker,
                VoucherMetadata(ReversalChecker) with { PermissionCode = AccountingPermissionManifestV1.PeriodsReopen }, default);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Periods p JOIN accounting.PeriodReopenings r ON r.CompanyId=p.CompanyId AND r.PeriodId=p.Id " +
            "WHERE p.CompanyId=@c AND p.Id=@p AND p.Status=1 AND r.ApprovedBy IS NOT NULL", ("@c", CompanyA), ("@p", periodId)));
        var journalsBefore = await run.ScalarAsync<int>(journals, ("@c", CompanyA));

        Assert.Equal(("PeriodWaiting", (bool?)null), await LateAsync()); // Reopened: the month is no longer closed, the General Manager step is what it waits for.

        // An automatic voucher dated in the reopened period: no journal, it stays waiting.
        var invoice = Guid.NewGuid();
        var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA) with
        {
            InvoiceId = invoice, SourceDocumentId = Guid.NewGuid(), IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
        });
        var waitingId = admitted.VoucherDraftId!.Value;
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, waitingId, _ => Task.CompletedTask));
        Assert.Equal("source_voucher_period_waiting", refused.Code);
        Assert.Equal(journalsBefore, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@i AND Status=1 AND JournalId IS NULL " +
            "AND ApprovedBy IS NULL", ("@c", CompanyA), ("@i", waitingId)));
        await using (var read = run.Factory.Services.CreateAsyncScope())
        {
            read.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = await read.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync();
            Assert.Equal("PeriodWaiting", Assert.Single(listed, x => x.Id == waitingId).Status);
            Assert.Equal("Posted", Assert.Single(listed, x => x.JournalId == posted).Status);
        }

        async Task<(string Status, bool? PeriodClosed)> LateAsync()
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var voucher = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync(), x => x.Id == lateId);
            return (voucher.Status, voucher.PeriodClosed);
        }
    }
    /// <summary>
    /// The event side of the hold: a finalized sales invoice event dated in a reopened period, delivered twice, keeps ONE
    /// admission and ONE waiting voucher (replay), writes no journal, no posting exception and no pending valuation, and the
    /// voucher stays listed PeriodWaiting through two refused approvals. Nothing is dropped, nothing retries by itself.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D264_safe_hold_a_redelivered_source_event_into_a_reopened_period_keeps_one_waiting_voucher_and_no_journal()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (_, periodId, _) = await PostedSourceOnSql(run, 1);
        await AccountingPeriodCarrySqlFixture.ReopenAfterCloseAsync(run.Factory, CompanyA, periodId, VoucherChecker, ReversalChecker);
        const string journals = "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c";
        var journalsBefore = await run.ScalarAsync<int>(journals, ("@c", CompanyA));
        var countsBefore = await run.CountsAsync(CompanyA);

        var invoice = Guid.NewGuid();
        var request = Request(CompanyA) with
        {
            InvoiceId = invoice, SourceDocumentId = Guid.NewGuid(), IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
        };
        var first = await run.AdmitAsync(CompanyA, request);
        var countsAfterFirst = await run.CountsAsync(CompanyA);
        var second = await run.AdmitAsync(CompanyA, request);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, first.Outcome); Assert.False(first.IsReplay);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, second.Outcome); Assert.True(second.IsReplay);
        Assert.Equal(first.VoucherDraftId, second.VoucherDraftId);
        Assert.Equal(countsBefore.Admissions + 1, countsAfterFirst.Admissions); Assert.Equal(countsBefore.Drafts + 1, countsAfterFirst.Drafts);
        Assert.Equal(countsAfterFirst, await run.CountsAsync(CompanyA)); // the second delivery adds no row and no audit
        var waitingId = first.VoucherDraftId!.Value;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, waitingId, _ => Task.CompletedTask));
            Assert.Equal("source_voucher_period_waiting", refused.Code);
        }
        Assert.Equal(journalsBefore, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PostingExceptions WHERE CompanyId=@c AND SourceId=@s",
            ("@c", CompanyA), ("@s", invoice)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PendingValuations WHERE CompanyId=@c AND SourceId=@s",
            ("@c", CompanyA), ("@s", invoice)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@i AND Id=@v AND Status=1 " +
            "AND JournalId IS NULL AND ApprovedBy IS NULL", ("@c", CompanyA), ("@i", invoice), ("@v", waitingId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND InvoiceId=@i",
            ("@c", CompanyA), ("@i", invoice)));
        await using var read = run.Factory.Services.CreateAsyncScope();
        read.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var listed = await read.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync();
        Assert.Equal("PeriodWaiting", Assert.Single(listed, x => x.Id == waitingId).Status);
    }
}
