using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>What still waits in a period, told before it is closed (SENTETIK facts).</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_period_tells_what_still_waits_in_it_and_never_calls_an_unread_number_zero()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        run.Owners.Kinds[AccountingSourceDocumentKindsV1.SalesReturnInvoice] = AccountingVoucherOwnerV1.Unknown;
        Assert.NotNull((await run.AdmitAsync(CompanyA, Request(CompanyA))).VoucherDraftId);
        var returned = CustomerReturn(CompanyA, 1, 100m, 20m);
        Assert.Null((await run.AdmitAsync(CompanyA, returned)).VoucherDraftId);
        var day = returned.DocumentDate;
        var period = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE CompanyId=@c AND StartsOn<=@d AND EndsOn>=@d", ("@c", CompanyA), ("@d", day.ToString("yyyyMMdd")));

        var view = (await ReadAsync(CompanyA))!;
        Assert.Equal((1, 0, 1, null, null), Counts(view));
        Assert.True(view.StartsOn <= day && view.EndsOn >= day);
        Assert.Null(await ReadAsync(CompanyB));

        // Inventory's answer is taken for exactly these days; another range is no answer.
        Assert.Equal((1, 0, 1, 4, 2), Counts((await ReadAsync(CompanyA, new Goods(0)))!));
        Assert.Equal((1, 0, 1, null, null), Counts((await ReadAsync(CompanyA, new Goods(1)))!));

        // Mikro makes the invoice's voucher from now on: its older draft waits for nobody here.
        run.Owners.Kinds[AccountingSourceDocumentKindsV1.SalesInvoice] = AccountingVoucherOwnerV1.Mikro;
        Assert.Equal((1, 0, 0, null, null), Counts((await ReadAsync(CompanyA))!));

        // A waiting document without its content is said apart, not left out.
        await run.ExecuteAsync("UPDATE accounting.SourceDocumentAdmissions SET RequestJson = NULL WHERE SourceDocumentId = '" + returned.SourceDocumentId.ToString("D") + "'");
        Assert.Equal((0, 1, 0, null, null), Counts((await ReadAsync(CompanyA))!));

        // A voucher a person prepared waits until it is approved or rejected, in the period of its own day and of its own company.
        foreach (var (accounting, status) in new[] { (day, 1), (day, 4), (day, 3), (view.EndsOn.AddDays(1), 1) })
        {
            var draft = await SeedDraftOnly(run, Guid.NewGuid());
            await run.ExecuteAsync("UPDATE accounting.NormalJournalDrafts SET AccountingDate = '" + accounting.ToString("yyyyMMdd") + "', Status = " + status + " WHERE Id = '" + draft.ToString("D") + "'");
        }

        Assert.Equal((2, (int?)0), await ReadAsync(CompanyA) is { } added ? (added.DraftsAwaitingApproval, added.CostsAwaitingVoucher) : default);

        static (int, int, int, int?, int?) Counts(AccountingPeriodWaitsViewV1 x) =>
            (x.DocumentsWithoutVoucher, x.DocumentsWithoutDay, x.VouchersAwaitingApproval, x.InvoicesAwaitingDifference, x.ReceiptsWithoutClass);
        async Task<AccountingPeriodWaitsViewV1?> ReadAsync(Guid company, IAccountingInventoryPeriodWaitReadPortV1? goods = null)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            return goods is null ? await scope.ServiceProvider.GetRequiredService<IAccountingPeriodWaitsStoreV1>().ReadAsync(period)
                : await ActivatorUtilities.CreateInstance<AccountingPeriodWaitsStoreV1>(scope.ServiceProvider, goods).ReadAsync(period);
        }
    }

    private sealed class Goods(int shift) : IAccountingInventoryPeriodWaitReadPortV1
    {
        public Task<AccountingInventoryPeriodWaitsV1?> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountingInventoryPeriodWaitsV1?>(new(companyId, from, to.AddDays(shift), 4, 2));
    }
}
