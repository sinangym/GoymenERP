using GoymenERP.BuildingBlocks.Security;
using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D162: reads the weight history of piece shares beside the invoices. Company-filtered and untracked; writes nothing.</summary>
internal static class PurchaseInvoiceWeightShareReader
{
    internal const int PendingPageSize = 50;

    public static async Task<IReadOnlyDictionary<(Guid Invoice, Guid Line, Guid Acceptance), PurchaseInvoiceWeightLedger>> LedgersAsync(
        PurchasingDbContext database, Guid[] invoiceIds, CancellationToken token) =>
        (await database.InvoiceWeightSteps.AsNoTracking().Where(row => invoiceIds.Contains(row.InvoiceId)).ToArrayAsync(token))
            .GroupBy(row => (row.InvoiceId, row.InvoiceLineId, row.AcceptanceId))
            .ToDictionary(group => group.Key, group => PurchaseInvoiceWeightLedger.Of(group.Select(row => row.ToStep())));

    /// <summary>Puts the decision in force on every piece share, without resolving its kilograms.</summary>
    public static async Task<PurchaseIncomingInvoiceSnapshot[]> WithDecisionsAsync(PurchasingDbContext database,
        PurchaseIncomingInvoiceSnapshot[] invoices, CancellationToken token)
    {
        invoices = await WithReturnWeightsAsync(database, invoices, token);
        var ids = invoices.Where(invoice => invoice.Matches.Any(PurchaseInvoiceReceiptWeight.Applies)).Select(invoice => invoice.Id).ToArray();
        if (ids.Length == 0) return invoices;
        var ledgers = await LedgersAsync(database, ids, token);
        return ledgers.Count == 0 ? invoices : [.. invoices.Select(invoice => invoice with
        {
            Matches = [.. invoice.Matches.Select(match => ledgers.TryGetValue((invoice.Id, match.InvoiceLineId, match.AcceptanceId), out var ledger)
                ? match with { Weight = ledger.Decision } : match)],
        })];
    }

    private static async Task<PurchaseIncomingInvoiceSnapshot[]> WithReturnWeightsAsync(PurchasingDbContext database,
        PurchaseIncomingInvoiceSnapshot[] invoices, CancellationToken token)
    {
        var receipts = invoices.SelectMany(invoice => invoice.Matches).Where(match => PurchaseInvoiceReceiptWeight.Applies(match)
            && match.ReceiptAdjustments?.Any(step => step.ReturnedKg is null) == true).Select(match => match.AcceptanceId).Distinct().ToArray();
        if (receipts.Length == 0) return invoices;
        var ledgers = await ReturnLedgersAsync(database, receipts, token);
        return ledgers.Count == 0 ? invoices : [.. invoices.Select(invoice => invoice with
        {
            Matches = [.. invoice.Matches.Select(match => match.ReceiptAdjustments is not { Count: > 0 } steps ? match : match with
            {
                ReceiptAdjustments = [.. steps.Select(step => step.ReturnedKg is null
                    && ledgers.GetValueOrDefault((match.AcceptanceId, step.AdjustmentId))?.Decision?.DocumentedKg is { } kilograms
                        ? step with { ReturnedKg = kilograms, WeightEntered = true } : step)],
            })],
        })];
    }

    private static async Task<IReadOnlyDictionary<(Guid Acceptance, Guid Adjustment), PurchaseInvoiceWeightLedger>> ReturnLedgersAsync(
        PurchasingDbContext database, Guid[] acceptances, CancellationToken token) =>
        (await database.ReceiptAdjustmentWeightSteps.AsNoTracking().Where(row => acceptances.Contains(row.AcceptanceId)).ToArrayAsync(token))
            .GroupBy(row => (row.AcceptanceId, row.AdjustmentId))
            .ToDictionary(group => group.Key, group => PurchaseInvoiceWeightLedger.Of(group.Select(row => row.ToStep())));

    public static async Task<PurchaseInvoiceWeightSharesFactsV1?> FactsAsync(PurchasingDbContext database, Guid companyId, Guid invoiceId, CancellationToken token)
    {
        var invoice = (await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(database, companyId, [invoiceId], token)).GetValueOrDefault(invoiceId);
        if (invoice is null) return null;
        if (invoice.UnorderedMatches is { Length: > 0 } unordered) return new(invoice, await UnorderedAsync(database, invoice, unordered, token));
        var matches = invoice.Matches.Where(PurchaseInvoiceReceiptWeight.Applies).ToArray();
        if (matches.Length == 0) return new(invoice, []);
        var acceptances = matches.Select(match => match.AcceptanceId).Distinct().ToArray();
        var related = await PurchaseSupplierReturnPendingReadPort.ReadInvoicesOfAsync(database, companyId, acceptances, token);
        var ledgers = await LedgersAsync(database, [invoiceId], token);
        var coils = await database.GoodsReceiptBatchLabels.AsNoTracking().Where(row => acceptances.Contains(row.AcceptanceId) && row.CoilNumber != null)
            .Select(row => row.AcceptanceId).ToArrayAsync(token);
        // Only a correction of a weight already in use can meet a return invoice.
        var corrected = invoice.FinalizedAtUtc is null ? [] : ledgers.Where(item => item.Value is { State: PurchaseInvoiceWeightState.ApprovalPending, Decision: not null })
            .Select(item => item.Key.Acceptance).ToArray();
        // A return's weight belongs to the receipt: whichever final invoice was priced with it, its return invoice stops the correction.
        var returned = await ReturnLedgersAsync(database, acceptances, token);
        var blocked = await ReturnInvoicesAsync(database, [.. corrected.Union(returned.Where(item => item.Value is
            { State: PurchaseInvoiceWeightState.ApprovalPending, Decision: not null }).Select(item => item.Key.Acceptance))], token);
        return new(invoice, [.. matches.Select(match => Facts(PurchaseInvoiceReceiptWeight.Share(invoice, match),
            PurchaseInvoiceReceiptWeight.Shares(related, match.AcceptanceId),
            ledgers.GetValueOrDefault((invoice.Id, match.InvoiceLineId, match.AcceptanceId)), coils.Contains(match.AcceptanceId),
            corrected.Contains(match.AcceptanceId) ? blocked.GetValueOrDefault(match.AcceptanceId) : null) with
            {
                Returns = [.. (match.ReceiptAdjustments ?? []).Where(step => step.ReturnedKg is null || step.WeightEntered)
                    .Select(step => (Step: step, Ledger: returned.GetValueOrDefault((match.AcceptanceId, step.AdjustmentId)) ?? PurchaseInvoiceWeightLedger.Of([])))
                    .Select(item => new PurchaseInvoiceReturnWeightFactsV1(item.Step, item.Ledger, item.Ledger is
                        { State: PurchaseInvoiceWeightState.ApprovalPending, Decision: not null } ? blocked.GetValueOrDefault(match.AcceptanceId) : null))],
            })]);
    }

    /// <summary>The receipts whose approved or final return invoice was priced with the weight in force, with the reason a correction gets.</summary>
    private static async Task<IReadOnlyDictionary<Guid, string>> ReturnInvoicesAsync(PurchasingDbContext database, Guid[] acceptances, CancellationToken token)
    {
        if (acceptances.Length == 0) return new Dictionary<Guid, string>();
        var used = await (from share in database.SupplierReturnInvoiceShares.AsNoTracking()
            join document in database.SupplierReturnInvoices.AsNoTracking() on share.ReturnInvoiceId equals document.ReturnInvoiceId
            where acceptances.Contains(share.GoodsAcceptanceId) && !share.Released && document.Status != (int)PurchaseSupplierReturnInvoiceStatus.Draft
                && document.Status != (int)PurchaseSupplierReturnInvoiceStatus.Cancelled
            select new { share.GoodsAcceptanceId, document.Status }).ToArrayAsync(token);
        // One final document is enough: cancelling the approved ones would not free the correction.
        return used.GroupBy(item => item.GoodsAcceptanceId).ToDictionary(group => group.Key, group =>
            group.All(item => item.Status == (int)PurchaseSupplierReturnInvoiceStatus.Approved)
                ? PurchaseInvoiceWeightLedger.UsedByReturnInvoice : PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice);
    }

    public static async Task<PurchaseInvoicePendingWeightsV1> PendingAsync(PurchasingDbContext database, Guid companyId, string reader, RecordVisibilityV1 visibility, CancellationToken token)
    {
        const int answer = (int)PurchaseInvoiceWeightStepKind.Answer;
        // ROL-D60: a share is seen with its invoice; hidden ones are left out before the page is cut.
        var visible = database.IncomingInvoices.AsNoTracking().VisibleTo(visibility, database);
        var ordered = database.InvoiceWeightSteps.AsNoTracking().Where(row => visible.Any(invoice => invoice.InvoiceId == row.InvoiceId));
        var unordered = database.InvoiceUnorderedWeightSteps.AsNoTracking().Where(row => visible.Any(invoice => invoice.InvoiceId == row.InvoiceId));
        var returned = database.ReceiptAdjustmentWeightSteps.AsNoTracking().Where(row => visible.Any(invoice => invoice.InvoiceId == row.InvoiceId));
        // The latest step of a share that waits is its answer; one more than shown says that the list goes on.
        var rows = (await ordered.Where(row => row.Kind == answer && row.NeedsApproval && !ordered.Any(next => next.InvoiceId == row.InvoiceId
                && next.InvoiceLineId == row.InvoiceLineId && next.AcceptanceId == row.AcceptanceId && next.StepNo > row.StepNo))
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.InvoiceId).Take(PendingPageSize + 1).ToArrayAsync(token))
            .Select(row => (Row: (PurchaseInvoiceWeightStepRowBase)row, Line: (Guid?)null, Return: (Guid?)null))
            .Concat((await unordered.Where(row => row.Kind == answer && row.NeedsApproval && !unordered.Any(next => next.InvoiceId == row.InvoiceId
                && next.InvoiceLineId == row.InvoiceLineId && next.AcceptanceId == row.AcceptanceId && next.AcceptanceLineId == row.AcceptanceLineId
                && next.StepNo > row.StepNo))
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.InvoiceId).Take(PendingPageSize + 1).ToArrayAsync(token))
            .Select(row => (Row: (PurchaseInvoiceWeightStepRowBase)row, Line: (Guid?)row.AcceptanceLineId, Return: (Guid?)null)))
            .Concat((await returned.Where(row => row.Kind == answer && !returned.Any(next => next.AcceptanceId == row.AcceptanceId
                && next.AdjustmentId == row.AdjustmentId && next.StepNo > row.StepNo))
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.InvoiceId).Take(PendingPageSize + 1).ToArrayAsync(token))
            .Select(row => (Row: (PurchaseInvoiceWeightStepRowBase)row, Line: (Guid?)null, Return: (Guid?)row.AdjustmentId)))
            .OrderBy(item => item.Row.RecordedAtUtc).ThenBy(item => item.Row.InvoiceId).ToArray();
        var shown = rows.Take(PendingPageSize).ToArray();
        var invoices = await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(database, companyId, [.. shown.Select(item => item.Row.InvoiceId).Distinct()], token);
        // A decision number above one corrects a weight that is in use.
        var blocked = await ReturnInvoicesAsync(database, [.. shown.Where(item => item.Line is null && item.Row.DecisionNo > 1
            && (item.Return is not null || invoices[item.Row.InvoiceId].FinalizedAtUtc is not null)).Select(item => item.Row.AcceptanceId).Distinct()], token);
        // Few: an "equal" answer with kilograms. Its own share says whether they can be compared, as on the invoice page.
        var compared = new Dictionary<Guid, PurchaseInvoiceWeightSharesFactsV1?>();
        foreach (var invoice in shown.Where(item => item.Row is { SameWeight: true } row && (row.DocumentKg ?? row.ScaleKg ?? row.LabelKg) is not null)
            .Select(item => item.Row.InvoiceId).Distinct())
            compared[invoice] = await FactsAsync(database, companyId, invoice, token);
        return new(rows.Length > shown.Length, [.. shown.Select(item => new PurchaseInvoicePendingWeightV1(item.Row.InvoiceId,
            invoices[item.Row.InvoiceId].Source.OfficialNumber, item.Row.InvoiceLineId,
            invoices[item.Row.InvoiceId].Lines.Single(line => line.Id == item.Row.InvoiceLineId).LineNo, item.Row.AcceptanceId, item.Line, item.Return, item.Row.RecordedAtUtc,
            item.Row.ActorId == reader, item.Line is null && item.Row.DecisionNo > 1 && blocked.GetValueOrDefault(item.Row.AcceptanceId) is { } used ? used
                : compared.GetValueOrDefault(item.Row.InvoiceId)?.Shares.SingleOrDefault(share =>
                    new PurchaseInvoiceWeightShareKeyV1(item.Row.InvoiceLineId, item.Row.AcceptanceId, item.Line).Names(share.Share))?.StopCode))]);
    }

    /// <summary>The shares of receipts without an order. Only a receipt line weighed as a whole and invoiced in another unit has a question.</summary>
    private static async Task<IReadOnlyList<PurchaseInvoiceWeightShareFactsV1>> UnorderedAsync(PurchasingDbContext database, PurchaseIncomingInvoiceSnapshot invoice,
        PurchaseInvoiceAcceptedUnorderedReceiptMatch[] matches, CancellationToken token)
    {
        var asked = matches.Where(match => match.UnitId != SettingsUnitIdentitiesV1.Kilogram).ToArray();
        if (asked.Length == 0) return [];
        var acceptances = asked.Select(match => match.AcceptanceId).Distinct().ToArray();
        var receipts = (await database.UnorderedPhysicalReceipts.AsNoTracking().Where(row => acceptances.Contains(row.AcceptanceId)).ToArrayAsync(token))
            .ToDictionary(row => (row.AcceptanceId, row.AcceptanceLineId), PurchaseUnorderedPhysicalReceiptStoreV1.Restore);
        var bindings = await database.Set<PurchaseInvoiceUnorderedMaterialShareBindingRow>().AsNoTracking()
            .Where(row => acceptances.Contains(row.AcceptanceId)).ToArrayAsync(token);
        var ids = bindings.Select(row => row.InvoiceId).Append(invoice.Id).Distinct().ToArray();
        var invoices = await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(database, invoice.CompanyId, ids, token);
        var ledgers = (await database.InvoiceUnorderedWeightSteps.AsNoTracking().Where(row => ids.Contains(row.InvoiceId)).ToArrayAsync(token))
            .GroupBy(row => (row.InvoiceId, row.InvoiceLineId, row.AcceptanceId, row.AcceptanceLineId))
            .ToDictionary(group => group.Key, group => PurchaseInvoiceWeightLedger.Of(group.Select(row => row.ToStep())));
        var facts = new List<PurchaseInvoiceWeightShareFactsV1>();
        foreach (var match in asked)
        {
            var physical = receipts.GetValueOrDefault((match.AcceptanceId, match.AcceptanceLineId))?.Physical
                ?? throw new InvalidOperationException("Siparişsiz kabulün tartısı okunamadı.");
            if (physical.MeasuredQuantityKg is not { } text) continue; // Received in its own unit and never weighed.
            var kilograms = decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            var shares = invoices.Values.SelectMany(item => (item.UnorderedMatches ?? [])
                .Where(own => (own.AcceptanceId, own.AcceptanceLineId) == (match.AcceptanceId, match.AcceptanceLineId)).Select(own => Share(item, own))).ToArray();
            facts.Add(Facts(Share(invoice, match), shares, ledgers.GetValueOrDefault((invoice.Id, match.InvoiceLineId, match.AcceptanceId, match.AcceptanceLineId)),
                physical.CoilNumber is not null));

            PurchaseInvoiceWeighedShare Share(PurchaseIncomingInvoiceSnapshot item, PurchaseInvoiceAcceptedUnorderedReceiptMatch own) => new(item.Id, item.FinalizedAtUtc,
                own.InvoiceLineId, item.Lines.Single(line => line.Id == own.InvoiceLineId).LineNo, own.AcceptanceId, own.AcceptanceLineId, own.Quantity,
                own.AcceptedQuantity ?? own.Quantity, kilograms, [], ledgers.GetValueOrDefault((item.Id, own.InvoiceLineId, own.AcceptanceId, own.AcceptanceLineId))?.Decision);
        }

        return facts;
    }

    private static PurchaseInvoiceWeightShareFactsV1 Facts(PurchaseInvoiceWeighedShare share, IEnumerable<PurchaseInvoiceWeighedShare> receipt,
        PurchaseInvoiceWeightLedger? ledger, bool coil, string? blocked = null)
    {
        var all = receipt.ToArray();
        return new(share, PurchaseInvoiceReceiptWeight.Resolve(share, all), ledger ?? PurchaseInvoiceWeightLedger.Of([]), coil, all, blocked);
    }

    /// <summary>The figures on screen: a share's own kilograms, resolved after the invoices and returns before it.</summary>
    public static async Task<PurchaseIncomingInvoiceSnapshot> WithResolvedAsync(PurchasingDbContext database, PurchaseIncomingInvoiceSnapshot invoice, CancellationToken token)
    {
        if (!invoice.Matches.Any(match => PurchaseInvoiceReceiptWeight.Applies(match) && match.Quantity != match.AcceptedQuantity)) return invoice;
        var facts = await FactsAsync(database, invoice.CompanyId, invoice.Id, token) ?? throw new InvalidOperationException("Fatura kilo payı okunamadı.");
        return invoice with { Matches = [.. invoice.Matches.Select(match => facts.Shares.SingleOrDefault(share =>
            share.Share.InvoiceLineId == match.InvoiceLineId && share.Share.GoodsAcceptanceId == match.AcceptanceId) is { } share
                && share.Resolved.Basis != PurchaseInvoiceWeightBasis.WholeReceipt
            ? match with { Weight = share.Resolved.Kilograms is { } kilograms
                ? new(share.Resolved.Basis, share.Ledger.Decision?.DocumentedKg, share.Ledger.Decision?.DecisionNo ?? 0, kilograms) : null } : match)] };
    }

    public static IReadOnlyList<PurchaseInvoiceWeightShareV1> Shares(PurchaseInvoiceWeightSharesFactsV1 facts) => [.. facts.Shares.Select(share =>
        new PurchaseInvoiceWeightShareV1(share.Share.InvoiceLineId, share.Share.GoodsAcceptanceId, share.Resolved.Basis,
            share.Resolved.Basis == PurchaseInvoiceWeightBasis.DocumentedWeight ? share.Ledger.Decision!.DocumentedKg : null,
            share.Resolved.Basis is PurchaseInvoiceWeightBasis.DocumentedWeight or PurchaseInvoiceWeightBasis.EqualWeight ? share.Ledger.Decision!.DecisionNo : 0,
            share.Share.GoodsAcceptanceLineId, share.Resolved.Kilograms?.Round(PurchaseInvoiceWeightLedger.WeightScale)))];
}

/// <summary>Direct answer to the stock cost. An unknown invoice is NotFound; a record that cannot be read is Unavailable.</summary>
internal sealed class PurchaseInvoiceWeightShareReadPort(PurchasingDbContext database, ICompanyContext company) : IPurchaseInvoiceWeightShareReadPortV1
{
    public async Task<PurchaseInvoiceWeightShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("Fatura kilo payı yalnız çözümlenmiş şirket bağlamında okunur.");
        if (invoiceId == Guid.Empty) return new(PurchaseInvoiceWeightShareOutcomeV1.NotFound, invoiceId, 0, []);
        try
        {
            return await PurchaseInvoiceWeightShareReader.FactsAsync(database, companyId, invoiceId, cancellationToken) is { } facts
                ? new(PurchaseInvoiceWeightShareOutcomeV1.Found, invoiceId, facts.Invoice.Version, PurchaseInvoiceWeightShareReader.Shares(facts))
                : new(PurchaseInvoiceWeightShareOutcomeV1.NotFound, invoiceId, 0, []);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Text.Json.JsonException
            or PurchasingServiceException { Status: 503 })
        { return new(PurchaseInvoiceWeightShareOutcomeV1.Unavailable, invoiceId, 0, []); }
    }
}
