using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonCodesV1;
using Notes = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonNotesV1;
using Rules = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonRulesV1;
using View = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonViewV1;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D258: the ERP's month end figures beside the ones a person read in Mikro. The ERP side is computed on every read and never stored as
/// a balance; only what people entered and controlled is kept. No voucher, no sending, no effect on closing a period.
/// </summary>
public sealed class AccountingCostComparisonStoreV1(AccountingDbContext db, IAccountingInvoiceLineProductReferenceV1 products, ICompanyContext company,
    IAuditEventCollector audit, TimeProvider clock, IAccountingCostComparisonStockValueReadPortV1? stock = null) : IAccountingCostComparisonStoreV1
{
    private const int PostedStatus = 3;
    private const int Entry = 1;
    private const int Control = 2;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<View> ReadAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var figures = await FiguresAsync(companyId, from, to, cancellationToken);
        var last = await LastAsync(from, to, cancellationToken);
        Fence(companyId);
        return Compose(companyId, from, to, figures, last);
    }

    public Task<View> EnterAsync(EnterAccountingCostComparisonRequestV1 request, Guid actor, DateTimeOffset now, Func<CancellationToken, Task> fence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) => WriteAsync(async (companyId, token) =>
    {
        var last = await LastAsync(request.FromMonth, request.ToMonth, token);
        Expect(request.ExpectedSequence, last);
        var figures = await FiguresAsync(companyId, request.FromMonth, request.ToMonth, token);
        // Reasons are kept trimmed; a figure that was not entered stays null.
        var lines = request.Lines.Select(line => line with { Reasons = [.. line.Reasons.Select(reason => reason with { Text = reason.Text.Trim() })] }).ToArray();
        return Add(companyId, request.FromMonth, request.ToMonth, last, Entry, JsonSerializer.Serialize(lines, Json), figures, actor, null, request.Note, now, metadata);
    }, fence, metadata, cancellationToken);

    public Task<View> ControlAsync(ControlAccountingCostComparisonRequestV1 request, Guid actor, DateTimeOffset now, Func<CancellationToken, Task> fence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) => WriteAsync(async (companyId, token) =>
    {
        var last = await LastAsync(request.FromMonth, request.ToMonth, token);
        Expect(request.ExpectedSequence, last);
        if (last is not { Control: null, Entry: { } entry }) throw Refuse(Codes.NothingToControl);
        if (entry.ActorUserId == actor) throw Refuse(Codes.SelfControl);
        var figures = await FiguresAsync(companyId, request.FromMonth, request.ToMonth, token);
        if (!string.Equals(Rules.Fingerprint(figures), request.ErpFingerprint, StringComparison.OrdinalIgnoreCase)) throw Refuse(Codes.FiguresChanged);
        return Add(companyId, request.FromMonth, request.ToMonth, last, Control, null, figures, actor, entry.ActorUserId, request.Note, now, metadata);
    }, fence, metadata, cancellationToken);

    private View Add(Guid companyId, DateOnly from, DateOnly to, Last? last, int kind, string? lines, IReadOnlyList<AccountingCostComparisonErpFigureV1> figures,
        Guid actor, Guid? entryActor, string? note, DateTimeOffset now, AccountingCommandMetadata metadata)
    {
        var row = new AccountingCostComparisonRecordRow
        {
            CompanyId = companyId, Id = Guid.NewGuid(), FromMonth = from, ToMonth = to, Sequence = (last?.Sequence ?? 0) + 1, Kind = kind, MikroLinesJson = lines,
            ErpFiguresJson = JsonSerializer.Serialize(figures, Json), ActorUserId = actor, EntryActorUserId = entryActor,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RecordedAtUtc = now,
        };
        db.CostComparisonRecords.Add(row);
        var view = Compose(companyId, from, to, figures, kind == Entry ? new Last(row.Sequence, row, null) : last! with { Sequence = row.Sequence, Control = row });
        var operation = kind == Entry ? "Enter" : "Control";
        audit.Enqueue(new AuditEventDraft(companyId, $"accounting.cost-comparison.{operation.ToLowerInvariant()}.v1", "Accounting.CostComparison", row.Id.ToString("D"),
            operation, last?.Sequence, row.Sequence, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, "{}",
            JsonSerializer.Serialize(view, Json), row.Note ?? "Aylık maliyet karşılaştırması", null, AuditAiInvolvement.None, null, metadata.SourceChannel,
            metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        return view;
    }

    private static View Compose(Guid companyId, DateOnly from, DateOnly to, IReadOnlyList<AccountingCostComparisonErpFigureV1> figures, Last? last)
    {
        var lines = last?.Entry is { MikroLinesJson: { } json }
            ? (JsonSerializer.Deserialize<AccountingCostComparisonMikroLineV1[]>(json, Json) ?? []).ToDictionary(line => line.Role, StringComparer.Ordinal) : [];
        return new View(companyId, from, to, last?.Sequence ?? 0, Rules.Fingerprint(figures),
            [.. figures.Select(figure => Rules.Row(figure, lines.GetValueOrDefault(figure.Role), last?.Control is not null))], Act(last?.Entry), Act(last?.Control));

        static AccountingCostComparisonActV1? Act(AccountingCostComparisonRecordRow? row) => row is null ? null : new AccountingCostComparisonActV1(row.ActorUserId, row.RecordedAtUtc, row.Note);
    }

    private async Task<Last?> LastAsync(DateOnly from, DateOnly to, CancellationToken token)
    {
        // A control always follows its entry, so the last two acts are enough.
        var rows = await db.CostComparisonRecords.AsNoTracking().Where(row => row.FromMonth == from && row.ToMonth == to)
            .OrderByDescending(row => row.Sequence).Take(2).ToListAsync(token);
        return rows switch
        {
            [] => null,
            [{ Kind: Entry } entry, ..] => new Last(entry.Sequence, entry, null),
            [{ } control, { Kind: Entry } entry] => new Last(control.Sequence, entry, control),
            _ => throw new InvalidOperationException("A cost comparison control has no entry before it."),
        };
    }

    private sealed record Last(long Sequence, AccountingCostComparisonRecordRow Entry, AccountingCostComparisonRecordRow? Control);

    private static void Expect(long expected, Last? last)
    {
        if (expected != (last?.Sequence ?? 0)) throw new AccountingVersionConflictException(expected, last?.Sequence ?? 0);
    }

    private async Task<IReadOnlyList<AccountingCostComparisonErpFigureV1>> FiguresAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken token)
    {
        var end = Rules.LastDay(to);
        var values = stock is null ? null : await stock.ReadAsync(companyId, end, token);
        if (values is not null && (values.CompanyId != companyId || values.Day != end)) values = null;
        var (produced, traded) = await CostOfSalesAsync(from, end, token);
        return [Stock("150", "Production", []), await InProductionAsync(end, token), Stock("152", "FinishedProduced", [Labour]), Stock("153", "Trade", []), produced, traded];

        AccountingCostComparisonErpFigureV1 Stock(string role, string accountClass, AccountingCostComparisonNoteV1[] notes) =>
            values?.Values.SingleOrDefault(value => value.AccountClass == accountClass) is { } value
                ? new AccountingCostComparisonErpFigureV1(role, Rules.Text(value.TlValue), value.UnknownCostCount > 0 ? [.. notes, new AccountingCostComparisonNoteV1(Notes.UnknownCost, value.UnknownCostCount, null)] : notes)
                : new AccountingCostComparisonErpFigureV1(role, null, [new AccountingCostComparisonNoteV1(Notes.SourceMissing, null, null)]);
    }

    private static readonly AccountingCostComparisonNoteV1 Labour = new AccountingCostComparisonNoteV1(Notes.LabourExcluded, null, null);

    /// <summary>151 at the end of the day: what every order still held then, with what later revisions say about those movements.</summary>
    private async Task<AccountingCostComparisonErpFigureV1> InProductionAsync(DateOnly end, CancellationToken token)
    {
        var facts = await db.ProductionCostFacts.AsNoTracking().Select(fact => new { fact.Kind, fact.SourceJson }).ToListAsync(token);
        if (facts.Count == 0) return new AccountingCostComparisonErpFigureV1("151", null, [new AccountingCostComparisonNoteV1(Notes.SourceMissing, null, null)]);
        var ledger = AccountingProductionCostRulesV1.LedgerAt(facts.Where(fact => fact.Kind == AccountingProductionCostFactKind.Material).Select(fact => fact.SourceJson),
            facts.Where(fact => fact.Kind == AccountingProductionCostFactKind.Output).Select(fact => fact.SourceJson), end);
        var notes = new List<AccountingCostComparisonNoteV1> { Labour };
        if (ledger.UnknownCosts > 0) notes.Add(new AccountingCostComparisonNoteV1(Notes.UnknownCost, ledger.UnknownCosts, null));
        if (ledger.WaitingOrders > 0) notes.Add(new AccountingCostComparisonNoteV1(Notes.ProductionWaiting, ledger.WaitingOrders, null));
        return new AccountingCostComparisonErpFigureV1("151", Rules.Text(ledger.InProduction), notes);
    }

    /// <summary>
    /// 620 and 621 by invoice date, each lira at the one voucher that carries it: a sale without the shares another cost voucher already carries,
    /// and a late purchase price with its own difference. A cancelled invoice counts nowhere. What has no class yet is told beside both accounts.
    /// </summary>
    private async Task<(AccountingCostComparisonErpFigureV1 Produced, AccountingCostComparisonErpFigureV1 Traded)> CostOfSalesAsync(DateOnly from, DateOnly end,
        CancellationToken token)
    {
        if (!await db.InventoryCostSources.AnyAsync(token))
            return (new AccountingCostComparisonErpFigureV1("620", null, [new AccountingCostComparisonNoteV1(Notes.SourceMissing, null, null)]), new AccountingCostComparisonErpFigureV1("621", null, [new AccountingCostComparisonNoteV1(Notes.SourceMissing, null, null)]));
        var rows = await db.InventoryCostProposals.AsNoTracking().Where(row => !db.InventoryCostProposals.Any(later =>
            later.EventId == row.EventId && later.ComponentKey == row.ComponentKey && later.Version > row.Version)
            // Inventory took this difference back before it was posted, so it can never be posted any more (SAT-D544).
            && (row.Status == PostedStatus || !db.PurchaseCostReversals.Any(reversal => reversal.ReversedDifferenceEventId == row.EventId)))
            .Select(row => row.ViewJson).ToListAsync(token);
        var cancelled = (await db.SourceInvoiceCancellations.AsNoTracking().Select(row => row.SourceDocumentId).ToListAsync(token)).ToHashSet();
        var proposals = rows.Select(json => JsonSerializer.Deserialize<AccountingInventoryCostProposalV1>(json, Json)
                ?? throw new InvalidOperationException("A stored cost proposal could not be read."))
            .Where(proposal => proposal.InvoiceDate >= from && proposal.InvoiceDate <= end
                && !(proposal.Kind == AccountingInventoryCostKindV1.SalesInvoicedShipment && cancelled.Contains(proposal.AdmissionId))).ToArray();
        var classes = await ClassesAsync(proposals, token);
        decimal produced = 0m, traded = 0m, waiting = 0m;
        var waitingCount = 0;
        foreach (var proposal in proposals)
        {
            var amount = Amount(proposal);
            if (amount == 0m) continue;
            switch (classes(proposal))
            {
                case InvoiceLineCogsClassificationV1.Manufactured: produced += amount; break;
                case InvoiceLineCogsClassificationV1.TradeGoods: traded += amount; break;
                default: waiting += amount; waitingCount++; break;
            }
        }

        var shared = new List<AccountingCostComparisonNoteV1>();
        if (waitingCount > 0) shared.Add(new AccountingCostComparisonNoteV1(Notes.ClassWaiting, waitingCount, Rules.Text(waiting)));
        if (await CancelledPurchasesAsync(from, end, token) is { } taken) shared.Add(taken);
        var documents = db.SourceDocumentVoucherDrafts.AsNoTracking().Where(draft => draft.DocumentDate >= from && draft.DocumentDate <= end
            && draft.Status != AccountingSourceVoucherDraftStatusV1.Closed);
        var withoutCost = await documents.Where(draft => draft.DocumentKind == AccountingSourceDocumentKindsV1.SalesInvoice
            && !db.InventoryCostSources.Any(source => source.AdmissionId == draft.SourceDocumentId)
            && !db.SourceInvoiceCancellations.Any(row => row.SourceDocumentId == draft.SourceDocumentId)).Select(draft => draft.SourceDocumentId).Distinct().CountAsync(token);
        if (withoutCost > 0) shared.Add(new AccountingCostComparisonNoteV1(Notes.InvoiceCostMissing, withoutCost, null));
        var returns = await documents.Where(draft => draft.DocumentKind == AccountingSourceDocumentKindsV1.SalesReturnInvoice)
            .Select(draft => draft.SourceDocumentId).Distinct().CountAsync(token);
        if (returns > 0) shared.Add(new AccountingCostComparisonNoteV1(Notes.ReturnCostMissing, returns, null));
        if (await ReclassifiedSalesAsync(from, end, token) is { } reclassified) shared.Add(reclassified);
        // Its accounts are a person's choice per voucher, so the amount is told and not put into 620 here.
        var differences = (await db.ManufacturingCostDifferences.AsNoTracking().Select(row => new { row.SourceOccurredAtUtc, row.SignedTlDifference }).ToListAsync(token))
            .Where(row => Rules.Day(row.SourceOccurredAtUtc) is var day && day >= from && day <= end)
            .Select(row => decimal.Parse(row.SignedTlDifference, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)).Where(value => value != 0m).ToArray();
        return (new AccountingCostComparisonErpFigureV1("620", Rules.Text(produced), [Labour, .. shared, .. differences.Length == 0 ? [] : new AccountingCostComparisonNoteV1[]
            { new AccountingCostComparisonNoteV1(Notes.ManufacturingDifferenceApart, differences.Length, Rules.Text(differences.Sum())) }]), new AccountingCostComparisonErpFigureV1("621", Rules.Text(traded), shared));
    }

    /// <summary>Changes of a stock class that touched goods already sold; the amount is their cost adjustment, null while one is not known.</summary>
    private async Task<AccountingCostComparisonNoteV1?> ReclassifiedSalesAsync(DateOnly from, DateOnly end, CancellationToken token)
    {
        var views = (await db.StockClassTransfers.AsNoTracking().Select(row => row.SourceJson).ToListAsync(token))
            .Select(json => AccountingStockClassTransferRulesV1.View(json, null, static _ => true))
            .Where(view => view.ChangedOn >= from && view.ChangedOn <= end && (view.SalesAdjustment != "0.00" || view.SoldCostMoved != "0.00")).ToArray();
        return views.Length == 0 ? null : new AccountingCostComparisonNoteV1(Notes.StockClassSalesApart, views.Length, views.Any(view => view.SalesAdjustment is null) ? null
            : Rules.Text(views.Sum(view => decimal.Parse(view.SalesAdjustment!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture))));
    }

    /// <summary>What cancelled purchases did to sold goods. The invoice's own difference counts only when it had become a voucher; who books this is not decided.</summary>
    private async Task<AccountingCostComparisonNoteV1?> CancelledPurchasesAsync(DateOnly from, DateOnly end, CancellationToken token)
    {
        var rows = await db.PurchaseCostReversals.AsNoTracking().Select(row => new { row.SourceJson,
            Posted = db.InventoryCostProposals.Any(proposal => proposal.EventId == row.ReversedDifferenceEventId && proposal.Status == PostedStatus) }).ToListAsync(token);
        var amounts = rows.Select(row => (View: AccountingPurchaseCostReversalRulesV1.View(row.SourceJson, row.Posted, static _ => true), row.Posted))
            .Where(row => row.View.CancelledOn >= from && row.View.CancelledOn <= end)
            .Select(row => decimal.Parse(row.Posted ? row.View.Total : row.View.SalesAdjustment, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)).ToArray();
        return amounts.Length == 0 ? null : new AccountingCostComparisonNoteV1(Notes.PurchaseCancellationApart, amounts.Length, Rules.Text(amounts.Sum()));
    }

    /// <summary>What this proposal's own voucher would carry, in kuruş; the voucher's own figure once a person prepared it.</summary>
    private static decimal Amount(AccountingInventoryCostProposalV1 proposal)
    {
        if (proposal.Preparation is { } prepared) return decimal.Parse(prepared.SignedAmount, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var component = proposal.Component;
        var own = component.UnpostedTlAmount ?? (component.HasPostedComponents ? null : component.SignedTlAmount);
        return own is null ? 0m : AccountingInventoryCostRoundingV1Rules.TryRound(own, proposal.ProposalId, 2, out var amount, out _) ? amount
            : throw new InvalidOperationException("A stored cost amount could not be read.");
    }

    /// <summary>The class a person approved for the voucher or the line, else the product card's; never a guess.</summary>
    private async Task<Func<AccountingInventoryCostProposalV1, InvoiceLineCogsClassificationV1?>> ClassesAsync(IReadOnlyList<AccountingInventoryCostProposalV1> proposals,
        CancellationToken token)
    {
        var open = proposals.Where(proposal => proposal.Preparation is null).ToArray();
        var invoices = open.Where(proposal => proposal.Kind == AccountingInventoryCostKindV1.SalesInvoicedShipment).Select(proposal => proposal.InvoiceId).Distinct().ToArray();
        var lines = (await db.InvoiceLineCogsRevisions.AsNoTracking().Where(row => invoices.Contains(row.InvoiceId)).Select(row => new { row.InvoiceId, row.InvoiceLineId, row.Version, row.RevisionJson })
                .ToListAsync(token)).GroupBy(row => (row.InvoiceId, (Guid?)row.InvoiceLineId))
            .ToDictionary(group => group.Key, group => JsonSerializer.Deserialize<InvoiceLineCogsRevisionViewV1>(group.MaxBy(row => row.Version)!.RevisionJson, Json)!.Classification);
        var companyId = Company();
        var cards = new Dictionary<Guid, InvoiceLineCogsClassificationV1?>();
        foreach (var product in open.Where(proposal => !lines.ContainsKey((proposal.InvoiceId, proposal.Component.InvoiceLineId))).Select(proposal => proposal.Component.ProductId).Distinct())
        {
            var card = await products.GetAsync(companyId, product, token);
            cards[product] = card.Outcome == "Available" && card.CompanyId == companyId && card.ProductId == product ? card.Classification : null;
        }

        return proposal => proposal.Preparation?.Classification.Classification
            ?? (lines.TryGetValue((proposal.InvoiceId, proposal.Component.InvoiceLineId), out var chosen) ? chosen : cards.GetValueOrDefault(proposal.Component.ProductId));
    }

    private async Task<View> WriteAsync(Func<Guid, CancellationToken, Task<View>> write, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        var companyId = Company();
        ArgumentNullException.ThrowIfNull(fence);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await fence(cancellationToken);
            var result = await write(companyId, cancellationToken);
            var completion = metadata.Completion?.Invoke(result) ?? throw new InvalidOperationException("Comparison writes require an atomic command completion.");
            db.Commands.Add(new AccountingCommandRow
            {
                CompanyId = companyId, CommandName = completion.CommandName, IdempotencyKeyHash = completion.IdempotencyKeyHash, ActorId = completion.ActorId,
                PayloadHash = completion.RequestHash, ResultJson = completion.ResultJson, CorrelationId = completion.OriginalCorrelationId, RecordedAtUtc = clock.GetUtcNow(),
            });
            Fence(companyId);
            await db.SaveChangesAsync(cancellationToken);
            await fence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            // Two people acting on the same range meet on its unique sequence; the second one reads again.
            if (AccountingStore.IsPeriodTransactionDeadlock(exception) || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Another write changed the same comparison first; nothing was stored.", exception);
            if (exception is DbUpdateException)
                throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable, "The comparison write provider failed; nothing was stored.", exception);
            throw;
        }
    }

    private static AccountingPostingAccountMappingRefusalException Refuse(string code) => new AccountingPostingAccountMappingRefusalException(code, null);

    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty ? company.CompanyId
        : throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "The cost comparison requires the active company context.");

    private void Fence(Guid companyId)
    {
        if (Company() != companyId) throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "The company changed while the comparison was read.");
    }
}
