using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
/// <summary>CORRECTION-MIN native approval, outside the historical64 T2 map. No SLA or Work table is invented.</summary>
internal sealed class AccountingFiscalCorrectionWorkInboxSourceV1(AccountingDbContext db, AccountingWorkInboxFence fence) : IWorkInboxSourceV1
{
    public string Module => "accounting";
    public string Kind => "accounting.fiscal-correction.v1";
    public string ApproverPermission => AccountingFiscalCorrectionRulesV1.ApprovePermission;
    public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken token)
    {
        if (context.GrantScope is not null) return Task.FromResult(WorkInboxSourceResultV1.Denied());
        return fence.ListAsync(context, ApproverPermission, maxCount,
            ct => db.FiscalCorrections.AsNoTracking().Where(x => x.CompanyId == context.CompanyId && x.Status == 1)
                .OrderBy(x => x.Id).Take(maxCount + 1).ToListAsync(ct),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, row => {
                AccountingFiscalCorrectionViewV1 record;
                try { record = AccountingFiscalCorrectionStoreV1.Restore(row); }
                catch (AccountingStoreException) { return null; }
                return new WorkInboxItemV1(Module, Kind, row.Id, AccountingWorkInboxFence.ShortReference(row.Id), record.PreparedAtUtc,
                    "/muhasebe/mali-duzeltme-onay?duzeltme=" + row.Id.ToString("D"), record.PreparedBy,
                    [new("accounting.fiscal-correction-maker-checker", null, null, null, null)],
                    [new("journal", AccountingWorkInboxFence.ShortReference(row.SourceJournalId), row.SourceJournalId, null)]);
            }), token);
    }
}
public static class AccountingFiscalCorrectionWorkRegistrationV1
{
    public static IServiceCollection AddAccountingFiscalCorrectionWorkSourceV1(this IServiceCollection services)
    {
        services.AddScoped<IWorkInboxSourceV1, AccountingFiscalCorrectionWorkInboxSourceV1>(); return services;
    }
}
