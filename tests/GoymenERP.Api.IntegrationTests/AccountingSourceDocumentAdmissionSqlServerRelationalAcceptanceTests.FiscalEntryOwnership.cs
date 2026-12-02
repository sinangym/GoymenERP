using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fiscal_correction_read_and_command_refuse_caller_work_introduced_by_first_awaited_fence_without_owning_or_cleaning_it()
    {
        await using var run = await Run.StartAsync(false);
        await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        var sourceRequest = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, sourceRequest);
        await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        foreach (var command in new[] { false, true })
        foreach (var audit in new[] { false, true })
        {
            await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
            var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var collector = services.GetRequiredService<IAuditEventCollector>();
            var writer = services.GetRequiredService<IAuditTransactionWriterV1>();
            var owner = FiscalCorrectionOwner(services, company, sourceRequest);
            var selection = new AccountingFiscalCorrectionSelectionV1(sourceRequest.InvoiceId,
                sourceRequest.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(sourceRequest), 2m, "resale");
            var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
            var request = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion,
                period, DocumentDate, "SENTETIK post-fence entry");
            var key = "SENTETIK-correction-entry-" + request.ProposalId.ToString("N");
            var metadata = CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"), key, false);
            var caller = VoucherSafetyCaller(); var calls = 0;
            async Task Fence(CancellationToken token)
            {
                await Task.Yield(); token.ThrowIfCancellationRequested();
                if (++calls != 1) return;
                if (audit) collector.Enqueue(VoucherSafetyAudit()); else db.Commands.Add(caller);
            }
            Task Invoke() => command ? owner.ProposeAsync(request, metadata, Fence) : owner.ReadAsync(request.ProposalId, Fence);
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(Invoke);
            Assert.Equal(AccountingStoreCodes.ConcurrentChange, refused.Code);
            Assert.Equal(1, calls); Assert.Null(db.Database.CurrentTransaction);
            Assert.Equal(audit, writer.HasPendingDrafts); Assert.Equal(!audit, db.ChangeTracker.HasChanges());
            if (!audit) Assert.Same(caller, Assert.Single(db.ChangeTracker.Entries()).Entity);
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Id=@id",
                ("@c", CompanyA), ("@id", request.ProposalId)));
            await AssertFiscalEntryCallerNotSaved(run);
            // Only the test owner discards its caller work, after proving the refused operation preserved it.
            db.ChangeTracker.Clear(); writer.DiscardPending();
            if (command)
            {
                var first = await owner.ProposeAsync(request, metadata, _ => Task.CompletedTask);
                Assert.False(first.IsReplay);
                Assert.True((await owner.ProposeAsync(request, metadata, _ => Task.CompletedTask)).IsReplay);
            }
            else Assert.Null(await owner.ReadAsync(request.ProposalId, _ => Task.CompletedTask));
        }
    }

    [SqlServerFact]
    public async Task Fiscal_classification_command_refuses_caller_work_introduced_by_first_awaited_fence_without_owning_or_cleaning_it()
    {
        await using var run = await Run.StartAsync(false);
        var sourceRequest = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, sourceRequest);
        foreach (var audit in new[] { false, true })
        {
            await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
            var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var collector = services.GetRequiredService<IAuditEventCollector>();
            var writer = services.GetRequiredService<IAuditTransactionWriterV1>();
            var owner = new AccountingFiscalClassificationSharesStoreV1(db, company,
                new FiscalSqlSource(db, company, sourceRequest), collector, writer, TimeProvider.System);
            var version = await run.ScalarAsync<long>(
                "SELECT COUNT_BIG(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA));
            var request = new RecordAccountingFiscalClassificationSharesV1(sourceRequest.InvoiceId,
                sourceRequest.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(sourceRequest), 1, version,
                [new("production-input", 7m), new("resale", 3m)]);
            var key = "SENTETIK-share-entry-" + audit;
            var metadata = new AccountingCommandMetadata(VoucherChecker.ToString("D"),
                AccountingFiscalClassificationPermissionNamesV1.Manage, ["SENTETIK-FISCAL"], key, null, key, "Integration");
            var caller = VoucherSafetyCaller(); var calls = 0;
            async Task Fence(CancellationToken token)
            {
                await Task.Yield(); token.ThrowIfCancellationRequested();
                if (++calls != 1) return;
                if (audit) collector.Enqueue(VoucherSafetyAudit()); else db.Commands.Add(caller);
            }
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => owner.RecordAsync(request, metadata, Fence));
            Assert.Equal(AccountingStoreCodes.ConcurrentChange, refused.Code);
            Assert.Equal(1, calls); Assert.Null(db.Database.CurrentTransaction);
            Assert.Equal(audit, writer.HasPendingDrafts); Assert.Equal(!audit, db.ChangeTracker.HasChanges());
            if (!audit) Assert.Same(caller, Assert.Single(db.ChangeTracker.Entries()).Entity);
            Assert.Equal(version, await run.ScalarAsync<long>(
                "SELECT COUNT_BIG(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA)));
            await AssertFiscalEntryCallerNotSaved(run);
            db.ChangeTracker.Clear(); writer.DiscardPending();
            Assert.False((await owner.RecordAsync(request, metadata, _ => Task.CompletedTask)).IsReplay);
            Assert.True((await owner.RecordAsync(request, metadata, _ => Task.CompletedTask)).IsReplay);
        }
    }

    private static async Task AssertFiscalEntryCallerNotSaved(Run run)
    {
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=N'SENTETIK-caller'", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType=N'SENTETIK-caller'", ("@c", CompanyA)));
    }
}
