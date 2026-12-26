namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// YOL-D259: for the opening lane, the company's admitted Sales and Purchasing invoices that a cut-off date would judge —
/// those with at least one open item that is not cancelled. <see cref="FinanceCutoffDependentAcceptancesV1.Known"/> is
/// false when Finance could not read them; nothing is then implied.
/// <para>
/// With a <c>newCutoff</c> the answer also counts the other dated Finance records (bank, cash, cheques and notes,
/// allocations, offsets, transfers, advances…) on or before that day which no opening produced: moving the cut-off there
/// would leave them inside the opening. The caller refuses the new day while there is one invoice, one such record or
/// one approved opening. Read
/// it under the cut-off lock held Exclusive, so no dated record can be written between this read and the approval.
/// </para>
/// </summary>
public interface IFinanceOpeningCutoffDependentAcceptanceReadPortV1
{
    /// <param name="newCutoff">The cut-off day about to be put in force; null counts the invoices only.</param>
    Task<FinanceCutoffDependentAcceptancesV1> ReadAsync(Guid companyId, DateOnly? newCutoff, CancellationToken ct = default);
}

/// <summary>
/// <paramref name="Count"/> admitted invoices; <paramref name="EarliestDocumentDate"/> / <paramref name="LatestDocumentDate"/>
/// the min / max of their stored document dates (an invoice without one is counted but not in the range).
/// <paramref name="DatedRecords"/> other dated records on or before the new cut-off, the earliest of them on
/// <paramref name="EarliestRecordOn"/> and the latest (never after the new cut-off) on <paramref name="LatestRecordOn"/>; reversed records count too, and one that never kept its date counts without a day.
/// <paramref name="ApprovedOpenings"/> approved opening batches and opening balances still in force (credit limit batches hold no
/// balance and are not counted).
/// </summary>
public sealed record FinanceCutoffDependentAcceptancesV1(bool Known, int Count, DateOnly? EarliestDocumentDate, DateOnly? LatestDocumentDate,
    int DatedRecords = 0, DateOnly? EarliestRecordOn = null, int ApprovedOpenings = 0, DateOnly? LatestRecordOn = null);
