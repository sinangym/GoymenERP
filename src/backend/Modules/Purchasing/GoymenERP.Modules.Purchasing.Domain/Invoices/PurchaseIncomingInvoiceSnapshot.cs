namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>Versioned persistence snapshot. Restore replays the same domain transitions; invalid history cannot become a ready invoice.</summary>
public sealed record PurchaseIncomingInvoiceSnapshot(int SchemaVersion, Guid Id, Guid CompanyId, Guid SupplierPartyId,
    Guid CompanyAccountId, Guid CurrencyId, Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale,
    decimal? OfficialRate, PurchaseInvoiceSource Source, PurchaseInvoiceAmounts Amounts,
    PurchaseInvoiceAmounts? FunctionalAmounts, PurchaseInvoiceLine[] Lines, PurchaseInvoiceInstallment[] Installments,
    string RecordedBy, DateTimeOffset RecordedAtUtc, long Version, PurchaseIncomingInvoiceStatus Status,
    PurchaseInvoiceReceiptMatch[] Matches, PurchaseInvoiceVariancePolicy? Policy, string? MatchedBy,
    PurchaseInvoiceVarianceDecision? VarianceDecision, Guid? AdmissionId, long? FinalizedVersion,
    string? FinalizedBy, DateTimeOffset? FinalizedAtUtc, DateTimeOffset? FinanceAcceptedAtUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceAdditionalCostMatch[]? AdditionalCosts = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceAcceptedUnorderedReceiptMatch[]? UnorderedMatches = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceAcceptedUnorderedServiceMatch[]? UnorderedServiceMatches = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceServiceLineMatch[]? ServiceLineMatches = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseInvoiceClosure? Closure = null)
{
    public static PurchaseIncomingInvoiceSnapshot Capture(PurchaseIncomingInvoice invoice) => new(1, invoice.Id,
        invoice.CompanyId, invoice.SupplierPartyId, invoice.CompanyAccountId, invoice.CurrencyId, invoice.FunctionalCurrencyId,
        invoice.MoneyScale, invoice.FunctionalScale, invoice.OfficialRate, invoice.Source, invoice.Amounts, invoice.FunctionalAmounts,
        invoice.Lines.ToArray(), invoice.Installments.ToArray(), invoice.RecordedBy, invoice.RecordedAtUtc, invoice.Version, invoice.Status,
        invoice.Matches.ToArray(), invoice.Policy, invoice.MatchedBy, invoice.VarianceDecision, invoice.AdmissionId,
        invoice.FinalizedVersion, invoice.FinalizedBy, invoice.FinalizedAtUtc, invoice.FinanceAcceptedAtUtc,
        invoice.AdditionalCosts.Count == 0 ? null : invoice.AdditionalCosts.ToArray(),
        invoice.UnorderedMatches.Count == 0 ? null : invoice.UnorderedMatches.ToArray(),
        invoice.UnorderedServiceMatches.Count == 0 ? null : invoice.UnorderedServiceMatches.ToArray(),
        invoice.ServiceLineMatches.Count == 0 ? null : invoice.ServiceLineMatches.ToArray(), invoice.Closure);

    public PurchaseIncomingInvoice Restore()
    {
        if (SchemaVersion != 1 || !Enum.IsDefined(Status) || Matches is null) throw Invalid();
        var invoice = PurchaseIncomingInvoice.Record(Id, CompanyId, SupplierPartyId, CompanyAccountId, CurrencyId,
            FunctionalCurrencyId, MoneyScale, FunctionalScale, OfficialRate, Source, Amounts, FunctionalAmounts,
            Lines, Installments, RecordedBy, RecordedAtUtc);
        // Set aside from Recorded: it was never matched or offered to Finance.
        var closed = Status is PurchaseIncomingInvoiceStatus.Closed or PurchaseIncomingInvoiceStatus.AwaitingCorrection;
        if (closed != (Closure is not null)) throw Invalid();
        if (!closed && Status >= PurchaseIncomingInvoiceStatus.Matched)
        {
            if (MatchedBy is null) throw Invalid();
            if ((UnorderedServiceMatches is { Length: > 0 } || UnorderedMatches is { Length: > 0 }) && ServiceLineMatches is { Length: > 0 })
                throw Invalid();
            if (UnorderedServiceMatches is { Length: > 0 } && UnorderedMatches is { Length: > 0 })
            {
                if (Matches.Length != 0 || AdditionalCosts is { Length: > 0 } || Policy is not null || VarianceDecision is not null
                    || !Lines.Any(x => x.LinePurpose == "service") || !Lines.Any(x => x.LinePurpose is "production-input" or "resale")) throw Invalid();
                invoice.MatchUnorderedMixed(invoice.Version, UnorderedMatches, UnorderedServiceMatches, MatchedBy);
            }
            else if (UnorderedServiceMatches is { Length: > 0 })
            {
                if (UnorderedMatches is { Length: > 0 } || Matches.Length != 0 || AdditionalCosts is { Length: > 0 } || Policy is not null || VarianceDecision is not null) throw Invalid();
                invoice.MatchUnorderedServices(invoice.Version, UnorderedServiceMatches, MatchedBy);
            }
            else if (UnorderedMatches is { Length: > 0 })
            {
                if (Matches.Length != 0 || AdditionalCosts is { Length: > 0 } || Policy is not null || VarianceDecision is not null) throw Invalid();
                if (UnorderedMatches.Any(x => x.AcceptedQuantity is not null)) invoice.MatchUnorderedReceiptShares(invoice.Version, UnorderedMatches, MatchedBy);
                else invoice.MatchUnordered(invoice.Version, UnorderedMatches, MatchedBy);
            }
            else invoice.Match(invoice.Version, Matches, Policy, MatchedBy, AdditionalCosts, ServiceLineMatches);
            if (VarianceDecision is { } decision)
                invoice.ApproveVariance(invoice.Version, decision.ApprovedBy, decision.Reason, decision.ApprovedAtUtc);
        }
        else if (ServiceLineMatches is { Length: > 0 } || UnorderedServiceMatches is { Length: > 0 } || UnorderedMatches is { Length: > 0 } || Matches.Length != 0 || AdditionalCosts is { Length: > 0 } || Policy is not null || MatchedBy is not null || VarianceDecision is not null) throw Invalid();
        if (!closed && Status >= PurchaseIncomingInvoiceStatus.FinancePending)
        {
            if (AdmissionId is not { } admission || FinalizedBy is null || FinalizedAtUtc is not { } finalizedAt) throw Invalid();
            invoice.Finalize(invoice.Version, admission, FinalizedBy, finalizedAt);
        }
        else if (AdmissionId is not null || FinalizedVersion is not null || FinalizedBy is not null || FinalizedAtUtc is not null) throw Invalid();
        if (Status == PurchaseIncomingInvoiceStatus.FinanceAccepted)
        {
            if (FinanceAcceptedAtUtc is not { } acceptedAt) throw Invalid();
            invoice.AcknowledgeFinance(invoice.Version, AdmissionId!.Value, acceptedAt);
        }
        else if (FinanceAcceptedAtUtc is not null) throw Invalid();
        if (Closure is { } closure)
        {
            if (closure.Waited is { Waited: null } waited && closure.Correction is null) Replay(waited);
            else if (closure.Waited is not null) throw Invalid();
            Replay(closure);
        }
        if (invoice.Version != Version || invoice.FinalizedVersion != FinalizedVersion || invoice.Status != Status) throw Invalid();
        return invoice;

        void Replay(PurchaseInvoiceClosure closure)
        {
            if (closure.Returns is null) throw Invalid();
            invoice.CloseForReturnedGoods(invoice.Version, closure.Returns, closure.ClosedBy, closure.Reason, closure.ClosedAtUtc, closure.PreviousInvoiceId);
            if (invoice.Closure!.Kind != closure.Kind) throw Invalid();
            if (closure.Correction is { } correction) invoice.RestoreCorrection(correction);
        }
    }

    private static InvalidOperationException Invalid() => new("Alış faturası geçmişi ve sürümü uyuşmuyor.");
}
