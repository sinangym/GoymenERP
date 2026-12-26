using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
/// <summary>CORRECTION-MIN native approval, outside the historical64 T2 map. No SLA or Work table is invented.</summary>
internal sealed partial class AccountingFiscalCorrectionWorkInboxSourceV1(AccountingDbContext db, AccountingWorkInboxFence fence) : IWorkInboxFollowUpSourceV1
{
    /// <summary>The stored status of a correction waiting for its checker (Pending).</summary>
    internal const int PendingStatus = 1;

    public string Module => "accounting";
    public string Kind => "accounting.fiscal-correction.v1";
    public string ApproverPermission => AccountingFiscalCorrectionRulesV1.ApprovePermission;
    public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken token)
    {
        if (context.GrantScope is not null) return Task.FromResult(WorkInboxSourceResultV1.Denied());
        return fence.ListAsync(context, ApproverPermission, maxCount,
            ct => ReadPendingAsync(context.CompanyId, maxCount, ct),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), token);
    }

    /// <summary>WRK-03: the one pending read of the screen list and the follow-up list (Pending, by id, at most max + 1).</summary>
    private Task<List<AccountingFiscalCorrectionRow>> ReadPendingAsync(Guid company, int maxCount, CancellationToken token) =>
        db.FiscalCorrections.AsNoTracking().Where(x => x.CompanyId == company && x.Status == PendingStatus)
            .OrderBy(x => x.Id).Take(maxCount + 1).ToListAsync(token);

    /// <summary>
    /// The waiting time shown for a correction whose frozen record cannot be restored. The time lives only in the record, which
    /// is not trusted then; a fixed, recognisably wrong value is used instead of a guess.
    /// </summary>
    internal static readonly DateTimeOffset UnreadableWaitingSinceUtc = DateTimeOffset.UnixEpoch;

    /// <summary>
    /// WRK-03: the one item builder of the screen list and the follow-up list. S26c (one unreadable item no longer drops the
    /// Onaylarım page): a correction whose frozen record cannot be restored (the owner's refusal, or a record that is not JSON)
    /// stays listed from its own columns only (maker, source journal), waiting since <see cref="UnreadableWaitingSinceUtc"/>;
    /// its decision read stays unavailable (<see cref="DecisionFact"/>), the owner's own command refuses it (Restore), and the
    /// other rows are unaffected.
    /// </summary>
    internal WorkInboxItemV1? Item(AccountingFiscalCorrectionRow row)
    {
        AccountingFiscalCorrectionViewV1? record;
        try { record = AccountingFiscalCorrectionStoreV1.Restore(row); }
        catch (Exception error) when (error is AccountingStoreException or JsonException) { record = null; }
        if (record is null) return UnreadableItem(row);
        return new WorkInboxItemV1(Module, Kind, row.Id, AccountingWorkInboxFence.ShortReference(row.Id), record.PreparedAtUtc,
            Link(row.Id), record.PreparedBy, [new(MakerCheckerRule, null, null, null, null)],
            [new("journal", AccountingWorkInboxFence.ShortReference(row.SourceJournalId), row.SourceJournalId, null)]);
    }

    private WorkInboxItemV1? UnreadableItem(AccountingFiscalCorrectionRow row) =>
        row.Id == Guid.Empty ? null : new WorkInboxItemV1(Module, Kind, row.Id, AccountingWorkInboxFence.ShortReference(row.Id),
            UnreadableWaitingSinceUtc, Link(row.Id),
            row.PreparedBy == Guid.Empty ? null : AccountingWorkInboxFence.Actor(row.PreparedBy),
            [new(MakerCheckerRule, null, null, null, null)],
            row.SourceJournalId == Guid.Empty ? []
                : [new("journal", AccountingWorkInboxFence.ShortReference(row.SourceJournalId), row.SourceJournalId, null)]);

    private const string MakerCheckerRule = "accounting.fiscal-correction-maker-checker";

    private static string Link(Guid id) => "/muhasebe/mali-duzeltme-onay?duzeltme=" + id.ToString("D");
}
public static class AccountingFiscalCorrectionWorkRegistrationV1
{
    public static IServiceCollection AddAccountingFiscalCorrectionWorkSourceV1(this IServiceCollection services)
    {
        services.AddScoped<IWorkInboxSourceV1, AccountingFiscalCorrectionWorkInboxSourceV1>(); return services;
    }
}
