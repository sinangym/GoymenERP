using System.Data;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingStore
{
    /// <summary>
    /// AG-078 (S1): one source has one posting purpose. A package names its purpose freely and the active mapping has a fixed one, so
    /// <c>UX_Journals_Original</c> alone would let one source be booked once under each. Drafts of one source are prepared one
    /// at a time (transaction applock), and a draft under a second purpose is refused in the transaction that would store it. A second
    /// draft under the same purpose stays possible (a draft cannot be withdrawn); only one of them can be posted.
    /// </summary>
    private async Task<(NormalJournalDraftRecordV1 Record, AccountingWriteOutcome Outcome)> CreateNormalDraftForOnePurposeAsync(
        NormalJournalDraftV1 draft, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        RequireCompany(draft.CompanyId);
        var owned = dbContext.Database.CurrentTransaction is not null;
        await using var transaction = owned ? null : await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockUntilCommitAsync(dbContext, $"goymen:accounting:normal-draft-source:{draft.CompanyId:N}:{draft.Request.Source.SourceId:N}",
            "Aynı kaynağın taslağı başka bir işlemde hazırlanıyor; hiçbir şey kaydedilmedi.", cancellationToken);
        var source = draft.Request.Source;
        if (await dbContext.NormalJournalDrafts.AsNoTracking().AnyAsync(row => row.CompanyId == draft.CompanyId
                && row.SourceId == source.SourceId && row.PostingPurpose != source.PostingPurpose, cancellationToken)
            || await dbContext.Journals.AsNoTracking().AnyAsync(row => row.CompanyId == draft.CompanyId
                && row.SourceId == source.SourceId && row.PostingPurpose != source.PostingPurpose, cancellationToken))
        {
            throw Refused(NormalJournalDraftStoreCodesV1.PostingConflict,
                "Bu kaynağın başka bir muhasebe amacıyla taslağı ya da fişi var; ikinci fiş hazırlanamaz.");
        }

        var answer = await CreateNormalDraftAsync(draft, freshAuthorityFence, metadata, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return answer;
    }

    /// <summary>Exclusive on <paramref name="lockName"/> until the context's current transaction ends; a refused wait is a lost race.</summary>
    internal static async Task LockUntilCommitAsync(AccountingDbContext context, string lockName, string lost, CancellationToken cancellationToken)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = OwnedCommandKeyLockStatement;
        command.CommandTimeout = (int)Math.Ceiling((OwnedCommandKeyLockTimeout + OwnedCommandKeyLockCommandMargin).TotalSeconds);
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource"; resource.DbType = DbType.String;
        resource.Value = lockName;
        command.Parameters.Add(resource);
        var timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout"; timeout.DbType = DbType.Int32;
        timeout.Value = (int)OwnedCommandKeyLockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeout);
        if (await command.ExecuteScalarAsync(cancellationToken) is not int result || result < 0)
            throw Refused(AccountingStoreCodes.ConcurrentChange, lost);
    }
}
