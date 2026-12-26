namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// YOL-D259: an open sales order of the old system is carried into the ERP on 31 December for its NOT YET SHIPPED part,
/// bound to its old order number and old line numbers. The domain half:
/// <list type="bullet">
/// <item>Bound only while the order is being CREATED (Draft, Preparing, Rev.0, no archive, not from a quote) and once; a normal
/// order has none. Never changed afterwards (no revision moves it).</item>
/// <item>The old order number names the order; every line created with it names its old line number, each once. Whether the
/// quantity is only the unshipped part the program cannot know: the screen warns and the order's own two-person approval checks
/// it.</item>
/// <item>That one old order line is bound to at most ONE open order of the company (a cancelled order frees it) is the store's
/// unique claim, race-free on the database.</item>
/// </list>
/// </summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>The technical bound of an old order number (the document number's).</summary>
    public const int MaximumLegacyOrderNoLength = MaximumDocumentNoLength;

    /// <summary>The technical bound of an old line number.</summary>
    public const int MaximumLegacyLineNoLength = 32;

    /// <summary>YOL-D259: the old system's order and line numbers this order carries over; null on a normal order.</summary>
    public LegacyOrderReference? LegacyReference { get; private set; }

    /// <summary>
    /// Binds the order being created to its old order and line numbers (no version step: it is part of the creation). Every line
    /// held now names exactly one old line number, all different; the old order number is required.
    /// </summary>
    public void BindLegacyOrder(long expectedVersion, string? orderNo, IReadOnlyDictionary<Guid, string?> lineNos)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(lineNos);
        if (LegacyReference is not null || State != SalesDraftState.Draft || ApprovalState != InternalApprovalState.Preparing
            || Revision != 0 || ArchivedRevisions.Count != 0 || SourceQuoteId is not null || lines.Count == 0)
        {
            throw StateConflict("Eski sipariş numarası yalnız oluşturulan yeni siparişe bir kez bağlanır.");
        }

        LegacyReference = Legacy(orderNo, lineNos, lines.Select(line => line.Id).ToHashSet());
    }

    /// <summary>The store's rebuild of the bound old numbers (lines added later by a revision carry none).</summary>
    public void RestoreLegacyReference(LegacyOrderReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (LegacyReference is not null)
        {
            throw new InvalidOperationException("Kayıtlı eski sipariş bağı iki kez yüklenemez.");
        }

        var held = AllLines.Select(line => line.Id).ToHashSet();
        if (!reference.LineNos.Keys.All(held.Contains))
        {
            throw new InvalidOperationException("Kayıtlı eski satır numarası siparişte olmayan bir satırı adlandırıyor.");
        }

        LegacyReference = Legacy(reference.OrderNo, reference.LineNos.ToDictionary(pair => pair.Key, pair => (string?)pair.Value),
            reference.LineNos.Keys.ToHashSet());
    }

    private static LegacyOrderReference Legacy(string? orderNo, IReadOnlyDictionary<Guid, string?> lineNos, IReadOnlySet<Guid> lineIds)
    {
        var order = orderNo?.Trim();
        if (string.IsNullOrEmpty(order) || order.Length > MaximumLegacyOrderNoLength)
        {
            throw new SalesRuleException(SalesRuleCodes.LegacyOrderNoInvalid,
                $"Eski sipariş numarası boş olamaz ve en fazla {MaximumLegacyOrderNoLength} karakterdir.");
        }

        var numbered = new Dictionary<Guid, string>();
        foreach (var lineId in lineIds)
        {
            var text = lineNos.GetValueOrDefault(lineId)?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > MaximumLegacyLineNoLength)
            {
                throw new SalesRuleException(SalesRuleCodes.LegacyLineNoInvalid,
                    $"Eski siparişten gelen her satır eski satır numarasını taşır (en fazla {MaximumLegacyLineNoLength} karakter).", lineId);
            }

            // inceleme: the claim index compares under the database's case-insensitive collation, so "A1" and "a1" are the same
            // old line here too — refused as a duplicate on this order (422), never a misleading "taken by another order" (409).
            if (numbered.Values.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                throw new SalesRuleException(SalesRuleCodes.LegacyLineNoInvalid, "Aynı eski satır numarası iki satıra verilemez.", lineId);
            }

            numbered[lineId] = text;
        }

        if (lineNos.Keys.Any(lineId => !lineIds.Contains(lineId)))
        {
            throw new SalesRuleException(SalesRuleCodes.LegacyLineNoInvalid, "Eski satır numarası siparişte olmayan bir satırı adlandırıyor.");
        }

        return new LegacyOrderReference(order, numbered);
    }
}

/// <summary>YOL-D259: the old order number and, per ERP line id, the old line number.</summary>
public sealed record LegacyOrderReference(string OrderNo, IReadOnlyDictionary<Guid, string> LineNos);
