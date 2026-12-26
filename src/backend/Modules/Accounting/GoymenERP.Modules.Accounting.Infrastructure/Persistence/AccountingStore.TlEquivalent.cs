using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// kural inside the posting store: <see cref="AccountingTlEquivalentGuardV1"/> stands at the one write point of the posting, reversal and
/// correction paths; this file carries the stored foreign part of each line to it.
/// </summary>
public sealed partial class AccountingStore
{
    /// <summary>
    /// The posting of an approved draft. As for a source voucher (FNS-D259) the journal is in TL with the draft's TL line amounts, and
    /// the draft's own currency stays on the lines; a foreign draft without a rate on every line is refused before anything is read.
    /// </summary>
    private static PostingRequest InTl(PostingRequest request, IReadOnlyList<AccountingForeignAmountV1?>? foreign)
    {
        AccountingTlEquivalentGuardV1.Require(request.CurrencyId, foreign);
        return request.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? request
            : request with { CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira };
    }

    /// <summary>The foreign part of each draft line in line order; null when no line has one (a TL draft posts as before).</summary>
    private static IReadOnlyList<AccountingForeignAmountV1?>? ForeignParts(IEnumerable<IAccountingForeignLineRow> orderedLines)
    {
        AccountingForeignAmountV1?[] parts = [.. orderedLines.Select(AccountingForeignLines.Read)];
        return parts.Any(part => part is not null) ? parts : null;
    }

    /// <summary>The original journal's foreign parts as posted: a reversal mirrors its lines in order and keeps their rate.</summary>
    private async Task<IReadOnlyList<AccountingForeignAmountV1?>?> JournalForeignPartsAsync(Guid journalId, CancellationToken cancellationToken) =>
        ForeignParts(await dbContext.JournalLines.AsNoTracking().Where(line => line.JournalId == journalId)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken));
}
