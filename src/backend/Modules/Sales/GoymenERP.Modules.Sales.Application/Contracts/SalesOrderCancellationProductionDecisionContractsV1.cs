using System.Data;

namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// URT-D113: a cancelled order asks the production planner what happens to each production linked to it ("serbest bırak / başka
/// siparişe aktar / stok için üretmeye devam"). <see cref="LineIds"/> are every line of the order, passive ones too, in ascending
/// order. The envelope is the Sales command's own: actor, permission, correlation, causation and Idempotency-Key go to the audit.
/// </summary>
public sealed record SalesOrderCancellationProductionDecisionRequestV1(
    Guid OrderId,
    string OrderNo,
    IReadOnlyList<Guid> LineIds,
    SalesDraftWriteEnvelope Envelope);

/// <summary>
/// The host participant that opens the planner's decision work for a cancelled order (Sales and Manufacturing do not reference each
/// other). It runs inside the Sales store's transaction, after the order's lines and the future supply release, so the work and the
/// cancellation commit together or not at all. It opens one decision per OPEN linked plan or order found THEN (none: it writes
/// nothing); it never stops a started production, and a plan that has not started waits for the decision. The cancelling person needs
/// no production permission. A composition without it keeps the fail-closed rule: linked production blocks the cancellation.
/// </summary>
public interface ISalesOrderCancellationProductionDecisionParticipantV1
{
    Task OpenDecisionsForCancelledOrderAsync(IDbTransaction transaction, SalesOrderCancellationProductionDecisionRequestV1 request,
        CancellationToken cancellationToken = default);
}

/// <summary>The participant's refusal: the HTTP status and the owner's problem code, carried unchanged into the Sales answer.</summary>
public sealed class SalesCancellationProductionDecisionException(int status, string code, bool terminal, Exception? inner = null)
    : Exception(code, inner)
{
    public int Status { get; } = status;

    public string Code { get; } = code;

    /// <summary>True when the refusal is the key's terminal answer (recorded and replayed); false when the retry asks again.</summary>
    public bool Terminal { get; } = terminal;
}
