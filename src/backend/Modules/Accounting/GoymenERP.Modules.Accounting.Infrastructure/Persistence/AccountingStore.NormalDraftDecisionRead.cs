using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore : IAccountingNormalJournalDraftDecisionStoreV1
{
    public async Task<NormalJournalDraftDecisionSourceV1?> ReadNormalDraftDecisionAsync(
        Guid draftId, Func<CancellationToken, Task> freshReadFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(freshReadFence);
        RequireResolvedCompany();
        await freshReadFence(cancellationToken);
        var row = await dbContext.NormalJournalDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == draftId, cancellationToken);
        await freshReadFence(cancellationToken);
        if (row is null) return null;
        var lines = await dbContext.NormalJournalDraftLines.AsNoTracking().Where(x => x.DraftId == draftId)
            .OrderBy(x => x.LineNumber).ToListAsync(cancellationToken);
        await freshReadFence(cancellationToken);
        var creditSource = await dbContext.CreditMovementProposals.AsNoTracking()
            .AnyAsync(x => x.CompanyId == row.CompanyId && x.Id == row.SourceId, cancellationToken);
        await freshReadFence(cancellationToken);
        // FNS-D248: the virman's Finance recorder; unreadable recorder facts give no decision read (fail closed).
        var recorder = await CashTransferRecorderAsync(dbContext, row, cancellationToken, cashTransferRecorders);
        await freshReadFence(cancellationToken);
        if (!recorder.Available) throw new InvalidOperationException("Virmanı kaydeden kişi okunamadı.");
        return new(RestoreNormalDraft(row, lines), creditSource) { TransferRecordedBy = recorder.RecordedBy };
    }
}
