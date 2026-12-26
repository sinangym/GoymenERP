using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// The one reading of the cash-use ledger (<c>sales.ShipmentCashUses</c>) shared by the payment gate
/// (<see cref="SalesShipmentPaymentParticipant"/>) and the S10 refund read (<see cref="SalesShipmentCashUseRead"/>): what the
/// rows still hold, which finalized invoices carry them, and the part of that use an invoice's Finance cover has closed.
/// </summary>
internal static class SalesShipmentCashUseLedger
{
    /// <summary>Σ uses (covered + weighing debt) − Σ releases.</summary>
    internal static decimal Held(IEnumerable<ShipmentCashUseRow> rows) => rows.Sum(row => row.Kind == ShipmentCashUseKinds.Use
        ? row.CoveredAmount + row.WeighingDebtAmount : -row.ReleasedAmount);

    /// <summary>
    /// The part of the attributed uses Finance has closed, never more than an invoice's own use: its collection allocated to it
    /// and the part a FINALIZED customer return credit reduced on it — the goods came back, so the
    /// cash their shipment used is free again. Counted once: a return reduces the invoice's open items, an allocation closes
    /// them, and the two never cover the same open amount; the per-invoice minimum keeps the sum within the use. S10 offset fix:
    /// an approved, unreversed party offset on the invoice closes its part the same way (it paid the invoice without the cash).
    /// </summary>
    internal static decimal Closed(IReadOnlyList<SalesCashUseInvoiceV1> uses, IReadOnlyList<SalesCashInvoiceCoverV1> answers) =>
        uses.Zip(answers, (use, answer) => answer.InvoiceKnown && answer.SalesInvoiceId == use.SalesInvoiceId
            ? Math.Min(use.UsedAmount, Math.Max(0m, answer.AllocatedAmount) + Math.Max(0m, answer.ReturnedAmount)
                + Math.Max(0m, answer.OffsetAmount)) : 0m).Sum();

    internal static async Task<IReadOnlyList<SalesCashUseInvoiceV1>> InvoicesAsync(SalesDbContext context,
        IReadOnlyList<ShipmentCashUseRow> rows, CancellationToken cancellationToken)
    {
        var uses = rows.Where(row => row.Kind == ShipmentCashUseKinds.Use).ToArray();
        if (uses.Length == 0)
        {
            return [];
        }

        var shipmentIds = uses.Select(row => (Guid?)row.ShipmentId).ToArray();
        var lines = await context.InvoiceLines.AsNoTracking()
            .Where(line => line.ReleasedAtUtc == null && shipmentIds.Contains(line.ShipmentId))
            .Select(line => new { line.InvoiceId, line.ShipmentId }).ToListAsync(cancellationToken);
        // Each invoice is attributed its OWN shipments' values (a vehicle split over two invoices gives each its share), never
        // more than the shipment's vehicle still holds: an error can only under-attribute, which never creates a shipment right.
        var reversed = rows.Where(row => row.Kind == ShipmentCashUseKinds.Reversal).Select(row => row.ShipmentId).ToHashSet();
        var vehicleHeld = rows.GroupBy(row => row.LoadingInstructionId).ToDictionary(group => group.Key, group => group.Sum(row =>
            row.Kind == ShipmentCashUseKinds.Use ? row.CoveredAmount + row.WeighingDebtAmount : -row.ReleasedAmount));
        var remaining = new Dictionary<Guid, decimal>(vehicleHeld);
        var attributed = new List<SalesCashUseInvoiceV1>();
        foreach (var group in lines.GroupBy(line => line.InvoiceId).OrderBy(group => group.Key))
        {
            var used = 0m;
            foreach (var shipment in group.Select(line => line.ShipmentId!.Value).Distinct().Order())
            {
                var use = uses.Single(row => row.ShipmentId == shipment);
                if (reversed.Contains(shipment))
                {
                    continue;
                }

                var share = Math.Max(0m, Math.Min(use.ShipmentValueAmount, remaining.GetValueOrDefault(use.LoadingInstructionId)));
                remaining[use.LoadingInstructionId] = remaining.GetValueOrDefault(use.LoadingInstructionId) - share;
                used += share;
            }

            if (used > 0m)
            {
                attributed.Add(new SalesCashUseInvoiceV1(group.Key, used));
            }
        }

        return attributed;
    }
}
