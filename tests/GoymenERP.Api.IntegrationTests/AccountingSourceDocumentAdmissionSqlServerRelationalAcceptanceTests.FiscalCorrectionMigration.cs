using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fiscal_correction_Down_guard_passes_empty_and_preserves_actual_pending_proposal_and_command_history()
    {
        await using var run = await Run.StartAsync(false);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddAccountingFiscalCorrections();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections"));

        // The native helper prepares and activates this mapping (Created/OK). A correction must
        // move between distinct accounts before this test can reach the migration history guard.
        Assert.NotEqual(Inventory150, Expense770);
        await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        var request = FiscalSqlPurchase();
        var admission = await run.AdmitAsync(CompanyA, request);
        await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var owner = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId,
            request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), 2m, "resale");
        var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
        var command = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion,
            period, DocumentDate, "SENTETIK migration retention guard");
        await owner.ProposeAsync(command, CorrectionMetadata(Request(CompanyA).SourceActorId, "migration-guard", false), _ => Task.CompletedTask);
        var before = await run.ScalarAsync<string>("SELECT SnapshotJson FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", command.ProposalId));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52420, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Id=@id AND Status=1 AND Version=1",
            ("@c", CompanyA), ("@id", command.ProposalId)));
        Assert.Equal(before, await run.ScalarAsync<string>("SELECT SnapshotJson FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", command.ProposalId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@n",
            ("@c", CompanyA), ("@n", AccountingFiscalCorrectionRulesV1.ProposeCommand)));
        Assert.Equal(posted.JournalId.Value, await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", posted.JournalId.Value)));
    }
}
