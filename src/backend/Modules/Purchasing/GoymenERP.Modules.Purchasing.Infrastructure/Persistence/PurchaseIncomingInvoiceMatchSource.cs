using System.Globalization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Reads only real Purchasing receipts/prices under the invoice store's order locks.
/// ALS-D14's previous-business-day algorithm remains exclusively in the Settings resolver.</summary>
public sealed partial class PurchaseIncomingInvoiceMatchSource(PurchasingDbContext context, ICompanyContext company,
    IPurchaseAcceptanceSourceV1 acceptances, IPurchaseOrderLineCostReadPortV1 prices,
    ISettingsPurchaseInvoiceVariancePolicyProviderV1 policies, ISettingsExchangeRateResolverV1 rates)
    : IPurchaseIncomingInvoiceMatchSourceV1
{
    public async Task<PurchaseIncomingInvoiceMatchSourceV1> ReadAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected, CancellationToken cancellationToken = default)
    {
        RequireScope(invoice.CompanyId);
        // No lock-free preview is allowed to become an authoritative match.
        if (context.Database.CurrentTransaction is null) throw Unavailable();
        SettingsPurchaseInvoiceVariancePolicyV1 policy;
        try { policy = await policies.GetAsync(invoice.CompanyId, cancellationToken); }
        catch (SettingsPrerequisiteException exception)
        { RequireScope(invoice.CompanyId); throw SettingsFailure(exception); }
        RequireScope(invoice.CompanyId);
        if (policy is null || policy.CompanyId != invoice.CompanyId || policy.PolicyId == Guid.Empty || policy.Version < 1
            || policy.AmountTolerance < 0 || policy.RateTolerance < 0) throw Unavailable();

        var matches = new List<PurchaseInvoiceReceiptMatch>();
        foreach (var item in selected)
        {
            cancellationToken.ThrowIfCancellationRequested(); RequireScope(invoice.CompanyId);
            var line = invoice.Lines.SingleOrDefault(line => line.Id == item.InvoiceLineId) ?? throw Mismatch();
            var quantity = Quantity(item.Quantity);
            if (line.ServiceTypeId is not null)
            { matches.Add(await ReadServiceMatchAsync(invoice, line, item, quantity, cancellationToken)); continue; }
            PurchaseAcceptanceSourceV1? accepted;
            try { accepted = await acceptances.ReadAsync(item.PurchaseOrderId, item.AcceptanceId, cancellationToken); }
            catch (PurchaseAcceptanceParticipantException)
            { RequireScope(invoice.CompanyId); throw Unavailable(); }
            RequireScope(invoice.CompanyId);
            if (accepted is null || accepted.CompanyId != invoice.CompanyId || accepted.PurchaseOrderId != item.PurchaseOrderId
                || accepted.AcceptanceId != item.AcceptanceId || accepted.PurchaseOrderLineId == Guid.Empty) throw Mismatch();
            var acceptedQuantity = Quantity(accepted.AcceptedQuantity);
            var adjustments = await context.ReceiptAdjustments.AsNoTracking()
                .Where(row => row.AcceptanceId == accepted.AcceptanceId).OrderBy(row => row.AdjustmentId)
                .Select(row => new { row.AdjustmentId, row.UndoQuantity, row.IsSupplierReturn, row.OrderId, row.LineId })
                .ToListAsync(cancellationToken);
            RequireScope(invoice.CompanyId);
            if (adjustments.Any(row => row.OrderId != item.PurchaseOrderId || row.LineId != accepted.PurchaseOrderLineId))
                throw Mismatch();
            var order = await context.Orders.AsNoTracking().Where(row => row.Id == item.PurchaseOrderId)
                .Select(row => new { row.CompanyId, row.Id, row.Version, row.SupplierPartyId, row.CompanyAccountId, row.CurrencyId })
                .SingleOrDefaultAsync(cancellationToken);
            RequireScope(invoice.CompanyId);
            var price = await prices.GetAsync(invoice.CompanyId, item.PurchaseOrderId, accepted.PurchaseOrderLineId, cancellationToken);
            RequireScope(invoice.CompanyId);
            // An order opened without a currency has no price either; both come with the approved revision.
            if (order is null || order.CompanyId != invoice.CompanyId || order.SupplierPartyId != invoice.SupplierPartyId
                || order.CompanyAccountId != invoice.CompanyAccountId || (order.CurrencyId is not null && order.CurrencyId != invoice.CurrencyId)
                || price.CompanyId != invoice.CompanyId || price.PurchaseOrderId != item.PurchaseOrderId
                || price.PurchaseOrderLineId != accepted.PurchaseOrderLineId) throw Mismatch();
            RequirePriced(price);
            if (price.Outcome != PurchaseOrderLineCostOutcomeV1.Known || price.Price is not { } value
                || price.OrderVersion != order.Version) throw Unavailable();
            if (value.ProductId != line.ProductId || value.LineUnitId != line.UnitId || value.PriceUnitId != line.UnitId
                || value.UnitPrice.CurrencyId != invoice.CurrencyId) throw Mismatch();
            var day = BusinessDay(accepted.OccurredAtUtc);
            decimal? control = null;
            if (invoice.OfficialRate is not null)
            {
                ExchangeRateResolutionV1 answer;
                try { answer = await rates.ResolveAsync(day, invoice.CurrencyId, invoice.FunctionalCurrencyId, cancellationToken); }
                catch (SettingsPrerequisiteException exception)
                { RequireScope(invoice.CompanyId); throw SettingsFailure(exception); }
                RequireScope(invoice.CompanyId);
                if (answer is not { State: ExchangeRateResolutionStatesV1.Resolved, BulletinDate: { } bulletin, SellingRate: { } text }
                    || answer.RateDay != day || answer.SourceCurrencyId != invoice.CurrencyId || answer.TargetCurrencyId != invoice.FunctionalCurrencyId
                    || bulletin > day || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) || rate <= 0)
                    throw Unavailable();
                control = rate;
            }
            var kilograms = await ReadKilogramFactsAsync(item.PurchaseOrderId, accepted.PurchaseOrderLineId, accepted.AcceptanceId, cancellationToken);
            RequireScope(invoice.CompanyId);
            var returnedOnLine = await ReadUnbilledReturnsAsync(invoice.CompanyId, item.PurchaseOrderId, accepted.PurchaseOrderLineId, cancellationToken);
            RequireScope(invoice.CompanyId);
            decimal expected;
            try { expected = CommercialLinePriceCalculator.ExactLineAmount(quantity, value.UnitPrice.Amount,
                value.DiscountPercent, value.DiscountAmount, value.DeferralPercent, value.DeferralAmount); }
            catch (Exception exception) when (exception is ArgumentException or OverflowException) { throw Unavailable(); }
            matches.Add(new PurchaseInvoiceReceiptMatch(invoice.CompanyId, line.Id, accepted.AcceptanceId, order.Id, accepted.PurchaseOrderLineId,
                order.Version, order.SupplierPartyId, order.CompanyAccountId, invoice.CurrencyId, line.UnitId,
                quantity, expected, control, day, AcceptedQuantity: acceptedQuantity,
                ReceiptAdjustments: Array.AsReadOnly(adjustments.Select(row =>
                    new PurchaseInvoiceReceiptAdjustment(row.AdjustmentId, row.UndoQuantity, row.IsSupplierReturn)).ToArray()),
                Kilograms: kilograms, ReturnedOnOrderLine: returnedOnLine));
        }
        RequireScope(invoice.CompanyId);
        return new PurchaseIncomingInvoiceMatchSourceV1(matches, new PurchaseInvoiceVariancePolicy(policy.PolicyId, policy.Version, policy.AmountTolerance, policy.RateTolerance));
    }

    /// <summary>
    /// AK-3b (ALS-D121, SAT-D437): the kilogram facts of one goods receipt share from Purchasing's own rows, under the match's order
    /// lock. A kilogram line needs none. A piece line answers the kilograms weighed for the whole acceptance and the kg per piece
    /// recorded at approval on its general line (a technical slice reads its parent); a missing figure stays missing — it is
    /// never replaced by the other one or by a card value. The domain match then requires whole pieces on a piece line.
    /// </summary>
    private async Task<PurchaseInvoiceMatchKilograms> ReadKilogramFactsAsync(Guid orderId, Guid orderLineId, Guid acceptanceId,
        CancellationToken cancellationToken)
    {
        var line = await context.OrderLines.AsNoTracking().Where(row => row.OrderId == orderId && row.LineId == orderLineId)
            .Select(row => new { row.UnitIsKilogram, row.ParentLineId, row.TheoreticalKilogramsPerUnit }).SingleOrDefaultAsync(cancellationToken)
            ?? throw Mismatch();
        if (line.UnitIsKilogram) return new PurchaseInvoiceMatchKilograms(true);
        var perUnit = line.ParentLineId is { } parent
            ? await context.OrderLines.AsNoTracking().Where(row => row.OrderId == orderId && row.LineId == parent)
                .Select(row => row.TheoreticalKilogramsPerUnit).SingleOrDefaultAsync(cancellationToken)
            : line.TheoreticalKilogramsPerUnit;
        var measured = await context.Acceptances.AsNoTracking()
            .Where(row => row.OrderId == orderId && row.LineId == orderLineId && row.AcceptanceId == acceptanceId)
            .Select(row => row.MeasuredQuantityKg).SingleOrDefaultAsync(cancellationToken);
        return new PurchaseInvoiceMatchKilograms(false, measured, perUnit);
    }

    private void RequireScope(Guid companyId)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != companyId)
            throw new PurchasingServiceException(403, "forbidden");
    }
    private static decimal Quantity(string text)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value <= 0
            || value > PurchaseIncomingInvoice.MaximumStoredQuantity || decimal.Round(value, PurchaseIncomingInvoice.MaximumStoredScale) != value
            || PurchaseAcceptanceParticipantContractV1.FormatQuantity(value) != text)
            throw new PurchasingServiceException(400, "validation_failed");
        return value;
    }
    internal static DateOnly BusinessDay(DateTimeOffset instant)
    {
        try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) { throw Unavailable(); }
    }
    private static PurchasingServiceException SettingsFailure(SettingsPrerequisiteException exception) =>
        exception.Code == PurchaseInvoiceVariancePolicyCodesV1.AccessDenied || exception.Code == ExchangeRateProblemCodesV1.AccessDenied
            ? new PurchasingServiceException(403, "forbidden") : Unavailable();
    private static PurchasingServiceException Unavailable() => new PurchasingServiceException(503, "service_unavailable");
    private static void RequirePriced(PurchaseOrderLineCostAnswerV1 price)
    {
        if (price is { Outcome: PurchaseOrderLineCostOutcomeV1.Unreadable, UnreadableReason: PurchaseOrderLineCostReasonsV1.PricePending })
            throw new PurchasingRuleException(PurchaseIncomingInvoice.OrderPricePending, "Siparişte fiyat yok; fiyat girilip onaylanınca eşleşir.");
    }

    private static PurchasingRuleException Mismatch() => new PurchasingRuleException(PurchaseIncomingInvoice.SourceMismatch, "Fatura ve gerçek kabul kaynağı uyuşmuyor.");
}
