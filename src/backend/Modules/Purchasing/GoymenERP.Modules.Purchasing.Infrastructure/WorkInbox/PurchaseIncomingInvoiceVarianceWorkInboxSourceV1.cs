using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32, YOL-D18): the incoming invoices whose three-way match left a price, quantity or exchange-rate variance
/// waiting for approval (ALS-D8), as Purchasing lists them for the Work inbox. An invoice waits while its latest revision is
/// Matched, the owner's match found at least one variance and no variance decision is recorded — exactly what
/// <c>ApprovePurchaseIncomingInvoiceVarianceV1</c> accepts. It is approved on the invoice's own screen by a holder of
/// <c>purchasing.invoices.approve-variance</c> other than its recorder and matcher. Every such invoice of the company is
/// returned, the caller's own included: Work hides the item from the owner's "may not decide" set
/// (<see cref="PurchaseIncomingInvoice.VarianceDeciderExclusions"/>: the matcher as maker, the recorder and — ROL-D10, WP1
/// D4 — the approvers of the matched purchase orders).
/// <para>
/// The variances are not stored apart: each invoice is restored through its own history (the domain's
/// <see cref="PurchaseIncomingInvoice.Match"/> recomputes them from the frozen receipt facts and the frozen Ayarlar policy). One rule
/// per variance kind carries the frozen policy tolerance as the threshold (amount tolerance for price, rate tolerance for the
/// exchange rate; quantity has no tolerance, it must match exactly), the invoiced value of the line with the largest difference
/// as the actual value and its signed difference from the expected value as the deviation. Purchasing stores the currency and
/// unit identities, not their codes, so the unit is left empty. The matched invoices are filtered in memory because the
/// variance lives in the revision snapshot; the set is bounded by the invoices matched but not yet finalized.
/// </para>
/// </summary>
internal sealed class PurchaseIncomingInvoiceVarianceWorkInboxSourceV1(
    PurchasingDbContext dbContext,
    PurchasingWorkInboxFence fence) : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "purchasing";
    public const string KindName = "purchasing.incoming-invoice-variance.v1";

    /// <summary>A line's net amount differs from the matched receipts' expected net by more than the amount tolerance.</summary>
    public const string PriceVarianceRule = "purchasing.invoice-price-variance";

    /// <summary>A line's invoiced quantity differs from the matched receipt quantity (no tolerance: it must match exactly).</summary>
    public const string QuantityVarianceRule = "purchasing.invoice-quantity-variance";

    /// <summary>The official rate differs from a receipt's control rate by more than the rate tolerance.</summary>
    public const string ExchangeRateVarianceRule = "purchasing.invoice-exchange-rate-variance";

    private const string PriceKind = "Price";
    private const string QuantityKind = "Quantity";
    private const string ExchangeRateKind = "ExchangeRate";

    /// <summary>The supplier reference plus at most this many matched orders (the contract's reference limit).</summary>
    private const int MaxOrderReferences = WorkInboxRulesV1.MaxReferencesPerItem - 1;

    // The store's snapshot serializer settings (PurchasingStore.Json): web defaults.
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance;


    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        async Task<bool> Allowed() => await CheckDisclosureAsync(context, cancellationToken) is null;
        if (itemId == Guid.Empty || !await Allowed()) return null;
        var row = await dbContext.IncomingInvoiceRevisions.AsNoTracking()
            .Where(x => x.CompanyId == context.CompanyId && x.InvoiceId == itemId).OrderByDescending(x => x.Version)
            .FirstOrDefaultAsync(cancellationToken);
        if (!await Allowed() || row is null) return null;
        // AG-006: a hidden invoice is no invoice here.
        if (await fence.RecordVisibilityAsync(context, cancellationToken) is not { } visibility) throw new InvalidOperationException("Kayıt kapsamı ölçülemedi.");
        if (!PurchasingRecordVisibilityQueries.SeesAll(visibility) && !(await new PurchasingDocumentVisibilityStoreV1(dbContext)
            .InvoicesAsync([itemId], visibility, cancellationToken)).Contains(itemId)) return null;
        var invoice = Restore(context.CompanyId, row);
        var proof = await PurchaseInvoiceVarianceOrderProof.ReadAsync(dbContext, context.CompanyId, invoice, cancellationToken);
        if (!await Allowed()) return null;
        if (proof is null) throw new InvalidOperationException("Fatura sipariş onay geçmişi okunamadı.");
        if (!TryItem(new(invoice, row.RecordedAtUtc.ToUniversalTime()), proof, out var item))
            throw new InvalidOperationException("Fatura farkı karar kaynağı okunamadı.");
        return new(context.CompanyId, item, invoice.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            invoice.Status == PurchaseIncomingInvoiceStatus.Matched && invoice.Variances.Count > 0 && invoice.VarianceDecision is null);
    }

    public async Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (await CheckDisclosureAsync(context, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (await fence.RecordVisibilityAsync(context, cancellationToken) is not { } visibility)
        {
            return WorkInboxSourceResultV1.Unavailable();
        }

        List<Pending> pending;
        var items = new List<WorkInboxItemV1>();
        try
        {
            var matched = (int)PurchaseIncomingInvoiceStatus.Matched;
            var revisions = await dbContext.IncomingInvoiceRevisions.AsNoTracking()
                .Where(row => row.CompanyId == context.CompanyId && row.Status == matched
                    && row.Version == dbContext.IncomingInvoiceRevisions
                        .Where(item => item.CompanyId == row.CompanyId && item.InvoiceId == row.InvoiceId)
                        .Max(item => item.Version))
                .ToListAsync(cancellationToken);
            var visible = PurchasingRecordVisibilityQueries.SeesAll(visibility) ? null
                : await new PurchasingDocumentVisibilityStoreV1(dbContext).InvoicesAsync(null, visibility, cancellationToken);
            pending = [];
            foreach (var revision in revisions.Where(item => visible is null || visible.Contains(item.InvoiceId)))
            {
                var invoice = Restore(context.CompanyId, revision);
                if (invoice.Variances.Count != 0 && invoice.VarianceDecision is null)
                {
                    pending.Add(new(invoice, revision.RecordedAtUtc.ToUniversalTime()));
                }
            }

            pending = pending.OrderBy(item => item.WaitingSinceUtc).ThenBy(item => item.Invoice.Id).ToList();
            // Match revisions freeze particular order versions. The list and decision command must
            // exclude the same historical approvers, not whichever actor approves the order today.
            foreach (var entry in pending.Take(maxCount))
            {
                var proof = await PurchaseInvoiceVarianceOrderProof.ReadAsync(dbContext, context.CompanyId, entry.Invoice, cancellationToken);
                if (proof is null || !TryItem(entry, proof, out var item))
                    throw new InvalidOperationException("Fatura sipariş onay geçmişi okunamadı.");
                items.Add(item);
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return await CheckDisclosureAsync(context, cancellationToken)
                ?? WorkInboxSourceResultV1.Unavailable();
        }

        if (await CheckDisclosureAsync(context, cancellationToken) is { } afterRead)
        {
            return afterRead;
        }

        if (await fence.RecordVisibilityAsync(context, cancellationToken) != visibility)
        {
            // Read under a scope that changed meanwhile: never released.
            return WorkInboxSourceResultV1.Unavailable();
        }

        return WorkInboxSourceResultV1.Found(context.CompanyId, items, pending.Count > maxCount);
    }

    // Both reads expose native price variance amounts. Keep the owner price permission and
    // the current decision permission on the same pre/post-read path; neither grants the other.
    private async Task<WorkInboxSourceResultV1?> CheckDisclosureAsync(WorkInboxSourceContextV1 context, CancellationToken token) =>
        await fence.CheckAsync(context, PurchasingPermissionManifestV1.OrdersPriceRead, token)
        ?? await fence.CheckAsync(context, ApproverPermission, token);

    /// <summary>The store's own reading rule (PurchasingStore.FindIncomingInvoiceAsync): an inconsistent history throws.</summary>
    private static PurchaseIncomingInvoice Restore(Guid companyId, PurchaseIncomingInvoiceRevisionRow row)
    {
        var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(row.SnapshotJson, SnapshotJson)
            ?? throw new InvalidOperationException("Fatura geçmişi okunamadı.");
        if (snapshot.CompanyId != companyId || snapshot.Id != row.InvoiceId || snapshot.Version != row.Version
            || (int)snapshot.Status != row.Status)
        {
            throw new InvalidOperationException("Fatura geçmişi şirket ve sürüm kaydıyla uyuşmuyor.");
        }

        return snapshot.Restore();
    }

    private static IEnumerable<Guid> OrderIds(PurchaseIncomingInvoice invoice) =>
        invoice.Matches.Select(match => match.OrderId).Concat(invoice.AdditionalCosts.Select(cost => cost.OrderId));

    private static bool TryItem(Pending entry, IReadOnlyDictionary<Guid, PurchaseInvoiceVarianceOrderProof.Facts> orders, out WorkInboxItemV1 item)
    {
        item = null!;
        var invoice = entry.Invoice;
        var label = invoice.Source.OfficialNumber;
        if (invoice.Id == Guid.Empty || string.IsNullOrWhiteSpace(invoice.MatchedBy) || invoice.Policy is not { } policy
            || string.IsNullOrWhiteSpace(label) || label.Length > WorkInboxRulesV1.MaxDocumentLabelLength)
        {
            return false;
        }

        var rules = new List<WorkApprovalRuleResultV1>(3);
        AddRule(rules, invoice, PriceKind, PriceVarianceRule, policy.AmountTolerance);
        AddRule(rules, invoice, QuantityKind, QuantityVarianceRule, threshold: null);
        AddRule(rules, invoice, ExchangeRateKind, ExchangeRateVarianceRule, policy.RateTolerance);
        if (rules.Count == 0 || rules.Count != invoice.Variances.Select(variance => variance.Kind).Distinct().Count())
        {
            // A variance kind this source does not know: unavailable rather than a silent omission.
            return false;
        }

        var references = new List<WorkApprovalReferenceV1>(WorkInboxRulesV1.MaxReferencesPerItem)
        {
            new("supplier", PurchasingWorkInboxFence.ShortReference(invoice.SupplierPartyId), invoice.SupplierPartyId, null),
        };
        foreach (var orderId in OrderIds(invoice).Distinct().Order().Take(MaxOrderReferences))
        {
            orders.TryGetValue(orderId, out var facts);
            references.Add(new("purchase-order", PurchasingWorkInboxFence.OrderLabel(orderId, facts?.DocumentNumber), orderId,
                PurchasingWorkInboxFence.Link(PurchasingWorkInboxFence.OrderScreenPath, orderId)));
        }

        var matchedOrderIds = OrderIds(invoice).Distinct().ToArray();
        if (matchedOrderIds.Any(orderId => !orders.ContainsKey(orderId)))
        {
            // ROL-D10 needs every matched order's approver: an order the read did not return is unavailable, never skipped.
            return false;
        }

        var excluded = invoice.VarianceDeciderExclusions(matchedOrderIds.SelectMany(orderId => orders[orderId].Approvers));
        if (excluded.Count > WorkInboxRulesV1.MaxExcludedDecidersPerItem)
        {
            return false;
        }

        item = new WorkInboxItemV1(ModuleName, KindName, invoice.Id, label, entry.WaitingSinceUtc,
            $"/onaylarim/{KindName}/{invoice.Id:D}", invoice.MatchedBy,
            rules, references, excluded);
        return true;
    }

    /// <summary>
    /// One rule for one variance kind: the owner's frozen tolerance, and the line with the largest absolute difference
    /// (then the lowest line number) as the actual value and its signed difference — the quantity the domain compared.
    /// </summary>
    private static void AddRule(List<WorkApprovalRuleResultV1> rules, PurchaseIncomingInvoice invoice, string kind, string ruleCode,
        decimal? threshold)
    {
        var lineNumbers = invoice.Lines.ToDictionary(line => line.Id, line => line.LineNo);
        var worst = invoice.Variances.Where(variance => variance.Kind == kind)
            .OrderByDescending(variance => Math.Abs(variance.Actual - variance.Expected))
            .ThenBy(variance => lineNumbers.TryGetValue(variance.InvoiceLineId, out var lineNo) ? lineNo : int.MaxValue)
            .FirstOrDefault();
        if (worst is null)
        {
            return;
        }

        rules.Add(new(ruleCode,
            threshold is { } tolerance ? WorkInboxRulesV1.Decimal(tolerance) : null,
            WorkInboxRulesV1.Decimal(worst.Actual),
            WorkInboxRulesV1.Decimal(worst.Actual - worst.Expected),
            null));
    }

    private sealed record Pending(PurchaseIncomingInvoice Invoice, DateTimeOffset WaitingSinceUtc);

}
