using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

// Consumer-owned projection of Inventory's event about a cancelled purchase invoice whose goods were already sold (SAT-D544).
public sealed record PurchaseCostReversalShipmentV1(Guid CorrectionId, Guid ShipmentId, Guid MovementId, int Sequence, Guid ProductId, DateOnly SaleDate,
    string QuantityKg, decimal PreviousUnitCostPerKg, decimal? UnitCostPerKg, AccountingInventoryCostRatioV1 CostOfSalesAdjustment);

public sealed record PurchaseCostReversedV1(Guid EventId, Guid CompanyId, Guid CancellationId, Guid InvoiceId, Guid InvoiceCostEventId, DateOnly CancelledOn,
    string CancelledBy, AccountingInventoryCostRatioV1 StockValueEffect, Guid? ReversedCostDifferenceEventId,
    AccountingInventoryCostRatioV1 ReversedCostDifferenceEffect, IReadOnlyList<PurchaseCostReversalShipmentV1> Shipments);

public static class AccountingPurchaseCostReversalInboxV1
{
    public const string SourceName = "inventory.outbox.v1";
    public const string EventType = "inventory.purchase-invoice-cost.reversed.v1";
    public const string ConsumerName = "accounting.purchase-cost-reversal";
    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } = [new(SourceName, EventType, 1)];
}

public static class AccountingPurchaseCostReversalReasonsV1
{
    /// <summary>Always: whether the ERP or Mikro's periodic voucher owns this cost is not decided, so nothing is written or sent.</summary>
    public const string OwnerUndecided = "purchase_cost_reversal_owner_undecided";
    public const string CostPending = "purchase_cost_reversal_cost_pending";
    /// <summary>A sale lies in a month that takes no voucher; the accountant's rule for it is not given yet.</summary>
    public const string SalePeriodClosed = "purchase_cost_reversal_sale_period_closed";
    /// <summary>The invoice's own cost difference never became a voucher, so there is nothing of it to take back.</summary>
    public const string OriginalNotPosted = "purchase_cost_reversal_original_not_posted";
}

/// <summary>One cancellation. TL texts, signed; <c>Total</c> is rounded once from the exact amounts, so its parts may differ from it by a kuruş.</summary>
public sealed record AccountingPurchaseCostReversalViewV1(Guid EventId, Guid InvoiceId, Guid CancellationId, DateOnly CancelledOn, string ReversedDifference,
    string SalesAdjustment, string Total, int SoldParts, DateOnly? FirstSaleDay, DateOnly? LastSaleDay, IReadOnlyList<string> Reasons);

public sealed record AccountingPurchaseCostReversalListV1(Guid CompanyId, IReadOnlyList<AccountingPurchaseCostReversalViewV1> Items, bool HasMore);

public interface IAccountingPurchaseCostReversalStoreV1
{
    Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default);
    Task<AccountingPurchaseCostReversalListV1> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads the kept records. It makes no voucher and changes nothing.</summary>
public sealed class AccountingPurchaseCostReversalServiceV1(IAccountingPurchaseCostReversalStoreV1 store, IErpAuthorityRevalidationService authority,
    ICompanyContext company, ICurrentUser user)
{
    public async Task<AccountingApiResult<AccountingPurchaseCostReversalListV1>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        var actor = user.UserId;
        if (!await Allowed()) return new(AccountingApiStatus.Denied, null, false, null);
        var view = await store.ReadAsync(cancellationToken);
        if (!await Allowed() || view.CompanyId != companyId) return new(AccountingApiStatus.Denied, null, false, null);
        return new(AccountingApiStatus.Ok, view, false, null);

        bool Current() => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
            && user.IsAuthenticated && actor is not null && user.UserId == actor && user.CanAccessCompany(companyId);
        async Task<bool> Allowed()
        {
            if (!Current()) return false;
            var result = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AccountingJournalsRead, companyId, cancellationToken);
            return Current() && result.IsGranted && result.IsCompanyWide;
        }
    }
}

public static partial class AccountingPurchaseCostReversalRulesV1
{
    public const int MaxItems = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static PurchaseCostReversedV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(company);
        if (envelope.SourceName != AccountingPurchaseCostReversalInboxV1.SourceName || envelope.EventType != AccountingPurchaseCostReversalInboxV1.EventType
            || envelope.Version != 1) throw Invalid("unsupported_event");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || envelope.CompanyId != company.CompanyId) throw Invalid("company_context_mismatch");
        if (envelope.EventId == Guid.Empty || envelope.OccurredAtUtc == default || envelope.OccurredAtUtc.Offset != TimeSpan.Zero || !Text(envelope.CorrelationId))
            throw Invalid("invalid_envelope");
        PurchaseCostReversedV1? item;
        try
        {
            item = Parse(envelope.PayloadJson);
        }
        catch (JsonException)
        {
            throw Invalid("invalid_payload");
        }

        return item is not null && item.EventId == envelope.EventId && IsValid(item, envelope.CompanyId) ? item : throw Invalid("invalid_payload");
    }

    internal static PurchaseCostReversedV1? Parse(string json) => JsonSerializer.Deserialize<PurchaseCostReversedV1>(json, Json);

    /// <param name="originalPosted">Whether the invoice's own cost difference became a voucher; null when it had none.</param>
    public static AccountingPurchaseCostReversalViewV1 View(string storedJson, bool? originalPosted, Func<DateOnly, bool> isOpen)
    {
        ArgumentNullException.ThrowIfNull(isOpen);
        var item = Parse(storedJson)!;
        var sales = item.Shipments.Select(shipment => shipment.CostOfSalesAdjustment).ToArray();
        var days = item.Shipments.Select(shipment => shipment.SaleDate).Distinct().Order().ToArray();
        var reasons = new List<string> { AccountingPurchaseCostReversalReasonsV1.OwnerUndecided };
        if (item.Shipments.Any(shipment => shipment.UnitCostPerKg is null)) reasons.Add(AccountingPurchaseCostReversalReasonsV1.CostPending);
        if (days.Any(day => !isOpen(day))) reasons.Add(AccountingPurchaseCostReversalReasonsV1.SalePeriodClosed);
        if (originalPosted == false) reasons.Add(AccountingPurchaseCostReversalReasonsV1.OriginalNotPosted);
        return new(item.EventId, item.InvoiceId, item.CancellationId, item.CancelledOn, Money(item.ReversedCostDifferenceEffect), Money(sales),
            Money([.. sales, item.ReversedCostDifferenceEffect]), item.Shipments.Count, days.Length == 0 ? null : days[0], days.Length == 0 ? null : days[^1], reasons);
    }

    private static bool IsValid(PurchaseCostReversedV1 item, Guid companyId) => item.CompanyId == companyId && item.CancellationId != Guid.Empty
        && item.InvoiceId != Guid.Empty && item.InvoiceCostEventId != Guid.Empty && item.CancelledOn != default && Text(item.CancelledBy)
        && Ratio(item.StockValueEffect) && Ratio(item.ReversedCostDifferenceEffect) && item.ReversedCostDifferenceEventId != Guid.Empty
        // An amount without the event it takes back would belong to nothing.
        && (item.ReversedCostDifferenceEventId is not null || BigInteger.Parse(item.ReversedCostDifferenceEffect.Numerator, CultureInfo.InvariantCulture).IsZero)
        && item.Shipments is { Count: <= 10000 } && (item.Shipments.Count > 0 || item.ReversedCostDifferenceEventId is not null)
        && item.Shipments.All(shipment => shipment is not null && shipment.CorrectionId != Guid.Empty && shipment.ShipmentId != Guid.Empty
            && shipment.MovementId != Guid.Empty && shipment.Sequence >= 1 && shipment.ProductId != Guid.Empty && shipment.SaleDate != default
            && Quantity(shipment.QuantityKg) && shipment.PreviousUnitCostPerKg >= 0m && shipment.UnitCostPerKg is null or >= 0m && Ratio(shipment.CostOfSalesAdjustment))
        && item.Shipments.Select(shipment => shipment.CorrectionId).Distinct().Count() == item.Shipments.Count;

    private static bool Ratio(AccountingInventoryCostRatioV1? value) => AccountingExactTlV1.IsValid(value);
    private static string Money(params AccountingInventoryCostRatioV1[] values) => (AccountingExactTlV1.Sum(values) is var sum && sum == 0m ? 0m : sum).ToString("0.00", CultureInfo.InvariantCulture);
    private static bool Quantity(string? value) => value is { Length: <= 24 } && Decimal().IsMatch(value)
        && decimal.Parse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) > 0m;
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && value == value.Trim();
    private static OutboxPermanentFailureException Invalid(string code) => new(code, "İptal edilen alış faturasının maliyet kaydı doğrulanamadı.");

    [GeneratedRegex(@"\A(?:0|[1-9][0-9]*)(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Decimal();
}
