using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The one "is the opening period open" answer the opening batches share (open items, cheques/notes, cash/bank). A reader
/// that throws is not open (fail closed); the caller turns "not open" into its own typed refusal. Any later widening of the
/// rule — e.g. the YOL-D58 late carry-over ("geç devir") window — is made here, once, for every batch.
/// </summary>
internal static class FinanceOpeningPeriodGate
{
    /// <summary>The period answer, or <see cref="FinanceOpeningPeriodAnswer.NotAvailable"/> when the reader failed.</summary>
    internal static async Task<FinanceOpeningPeriodAnswer> ReadAsync(IFinanceOpeningPeriodReader reader, Guid companyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        try
        {
            return await reader.ReadAsync(companyId, cancellationToken) ?? FinanceOpeningPeriodAnswer.NotAvailable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return FinanceOpeningPeriodAnswer.NotAvailable;
        }
    }

    /// <summary>Whether the answer lets an opening be submitted, decided or recorded.</summary>
    internal static bool IsOpen(FinanceOpeningPeriodAnswer answer) => answer.State == OpeningPeriodState.Open;
}
