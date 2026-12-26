using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

// Consumer-owned projection of Inventory's event about goods whose purpose class changed (URT-D128, FNS-D272/D273).
public sealed record StockClassTransferShipmentV1(Guid ShipmentId, Guid MovementId, DateOnly SaleDate, string QuantityKg, decimal? PreviousUnitCostPerKg,
    decimal? UnitCostPerKg, AccountingInventoryCostRatioV1? CostOfSalesAdjustment, string FromAccountClass, string ToAccountClass);

public sealed record StockClassTransferredV1(Guid EventId, Guid CompanyId, Guid ChangeId, string Kind, Guid ProductId, Guid LocationId, string FromAccountClass,
    string ToAccountClass, string QuantityKg, AccountingInventoryCostRatioV1? ValueOut, AccountingInventoryCostRatioV1? ValueIn,
    IReadOnlyList<StockClassTransferShipmentV1> Shipments, DateOnly ChangedOn, string ChangedBy);

public static class AccountingStockClassTransferInboxV1
{
    public const string SourceName = "inventory.outbox.v1";
    public const string EventType = "inventory.stock-cost-class.changed.v1";
    public const string ConsumerName = "accounting.stock-class-transfer";
    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } = [new(SourceName, EventType, 1)];
}

public static class AccountingStockClassTransferReasonsV1
{
    /// <summary>The ERP is the recorded owner, but the accountant has not confirmed the voucher yet, so none is made.</summary>
    public const string RulePending = "stock_class_transfer_rule_pending";
    public const string ClassUnknown = "stock_class_transfer_class_unknown";
    public const string KindUnknown = "stock_class_transfer_kind_unknown";
    public const string CostPending = "stock_class_transfer_cost_pending";
    /// <summary>A sale it corrects lies in a month that takes no voucher; the accountant's rule for it is not given yet.</summary>
    public const string SalePeriodClosed = "stock_class_transfer_sale_period_closed";
    /// <summary>The amounts leave more than roundings can explain.</summary>
    public const string Unbalanced = "stock_class_transfer_unbalanced";
}

/// <summary>
/// One change. TL texts, signed, each rounded once to the kuruş; null while a cost is not known. <c>RoundingDifference</c> is what the three amounts add up to.
/// <c>SoldCostMoved</c> is the cost already written for goods of the change that were sold and whose own class changed with them.
/// </summary>
public sealed record AccountingStockClassTransferViewV1(Guid EventId, Guid ChangeId, string Kind, Guid ProductId, Guid LocationId, string FromClass, string ToClass,
    string QuantityKg, DateOnly ChangedOn, string? ValueOut, string? ValueIn, string? SalesAdjustment, string? RoundingDifference, string? SoldCostMoved, int SoldParts,
    DateOnly? FirstSaleDay, DateOnly? LastSaleDay, IReadOnlyList<string> Reasons);

public sealed record AccountingStockClassTransferListV1(Guid CompanyId, IReadOnlyList<AccountingStockClassTransferViewV1> Items, bool HasMore);

public interface IAccountingStockClassTransferStoreV1
{
    Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default);
    Task<AccountingStockClassTransferListV1> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads the kept records. It makes no voucher and changes nothing.</summary>
public sealed class AccountingStockClassTransferServiceV1(IAccountingStockClassTransferStoreV1 store, IErpAuthorityRevalidationService authority,
    ICompanyContext company, ICurrentUser user)
{
    public async Task<AccountingApiResult<AccountingStockClassTransferListV1>> ReadAsync(CancellationToken cancellationToken = default)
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

public static partial class AccountingStockClassTransferRulesV1
{
    public const int MaxItems = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Only an identity, a day or a number that cannot be read is refused for good. A class or a kind this version does not know, a missing cost and
    /// amounts that do not add up are kept and told: a refused event would lose the money silently.
    /// </summary>
    public static StockClassTransferredV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(company);
        if (envelope.SourceName != AccountingStockClassTransferInboxV1.SourceName || envelope.EventType != AccountingStockClassTransferInboxV1.EventType
            || envelope.Version != 1) throw Invalid("unsupported_event");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || envelope.CompanyId != company.CompanyId) throw Invalid("company_context_mismatch");
        if (envelope.EventId == Guid.Empty || envelope.OccurredAtUtc == default || envelope.OccurredAtUtc.Offset != TimeSpan.Zero || !Text(envelope.CorrelationId))
            throw Invalid("invalid_envelope");
        StockClassTransferredV1? item;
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

    public static StockClassTransferredV1? Parse(string json) => JsonSerializer.Deserialize<StockClassTransferredV1>(json, Json);

    /// <param name="ownerHold">Why the ERP makes no voucher on the day of the change; null when the ERP is the recorded owner.</param>
    public static AccountingStockClassTransferViewV1 View(string storedJson, string? ownerHold, Func<DateOnly, bool> isOpen)
    {
        ArgumentNullException.ThrowIfNull(isOpen);
        var item = Parse(storedJson)!;
        var moved = item.Shipments.Where(shipment => shipment.FromAccountClass != shipment.ToAccountClass).ToArray();
        decimal? sales = item.Shipments.All(shipment => shipment.CostOfSalesAdjustment is not null)
            ? AccountingExactTlV1.Sum(item.Shipments.Select(shipment => shipment.CostOfSalesAdjustment!)) : null;
        decimal? soldCost = moved.All(shipment => shipment.PreviousUnitCostPerKg is not null)
            ? moved.Sum(shipment => Kurus(shipment.PreviousUnitCostPerKg!.Value * Number(shipment.QuantityKg))) : null;
        decimal? valueOut = item.ValueOut is null ? null : AccountingExactTlV1.Sum([item.ValueOut]), valueIn = item.ValueIn is null ? null : AccountingExactTlV1.Sum([item.ValueIn]);
        var left = valueOut + valueIn + sales;
        var days = item.Shipments.Select(shipment => shipment.SaleDate).Distinct().Order().ToArray();
        var reasons = new List<string> { ownerHold ?? AccountingStockClassTransferReasonsV1.RulePending };
        if (AccountingInventoryCostClassV1.Role(item.FromAccountClass) is null || AccountingInventoryCostClassV1.Role(item.ToAccountClass) is null
            || moved.Any(shipment => AccountingInventoryCostClassV1.Role(shipment.FromAccountClass) is null || AccountingInventoryCostClassV1.Role(shipment.ToAccountClass) is null))
            reasons.Add(AccountingStockClassTransferReasonsV1.ClassUnknown);
        if (item.Kind is not ("PurposeChange" or "Correction" or "FirstClass")) reasons.Add(AccountingStockClassTransferReasonsV1.KindUnknown);
        if (left is null || soldCost is null || item.Shipments.Any(shipment => shipment.UnitCostPerKg is null)) reasons.Add(AccountingStockClassTransferReasonsV1.CostPending);
        if (days.Any(day => !isOpen(day))) reasons.Add(AccountingStockClassTransferReasonsV1.SalePeriodClosed);
        // Three amounts rounded once each explain at most 1.5 kuruş; anything more is money nobody named.
        if (left is { } rest && Math.Abs(rest) > 0.015m) reasons.Add(AccountingStockClassTransferReasonsV1.Unbalanced);
        return new(item.EventId, item.ChangeId, item.Kind, item.ProductId, item.LocationId, item.FromAccountClass, item.ToAccountClass, item.QuantityKg, item.ChangedOn,
            Money(valueOut), Money(valueIn), Money(sales), Money(left), Money(soldCost), item.Shipments.Count, days.Length == 0 ? null : days[0],
            days.Length == 0 ? null : days[^1], reasons);
    }

    private static bool IsValid(StockClassTransferredV1 item, Guid companyId) => item.CompanyId == companyId && item.ChangeId != Guid.Empty && item.ProductId != Guid.Empty
        && item.LocationId != Guid.Empty && item.ChangedOn != default && Text(item.ChangedBy) && Name(item.Kind) && Name(item.FromAccountClass) && Name(item.ToAccountClass)
        && Quantity(item.QuantityKg) && (item.ValueOut is null || AccountingExactTlV1.IsValid(item.ValueOut)) && (item.ValueIn is null || AccountingExactTlV1.IsValid(item.ValueIn))
        && item.Shipments is { Count: <= 10000 } && item.Shipments.All(shipment => shipment is not null && shipment.ShipmentId != Guid.Empty && shipment.MovementId != Guid.Empty
            && shipment.SaleDate != default && Quantity(shipment.QuantityKg) && shipment.PreviousUnitCostPerKg is null or >= 0m && shipment.UnitCostPerKg is null or >= 0m
            && (shipment.CostOfSalesAdjustment is null || AccountingExactTlV1.IsValid(shipment.CostOfSalesAdjustment)) && Name(shipment.FromAccountClass) && Name(shipment.ToAccountClass));

    private static bool Name(string? value) => value is not null && AccountingInventoryCostClassV1.IsWellFormed(value);
    private static bool Quantity(string? value) => value is { Length: <= 24 } && Decimal().IsMatch(value) && Number(value) > 0m;
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && value == value.Trim();
    private static decimal Number(string value) => decimal.Parse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    private static decimal Kurus(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    private static string? Money(decimal? value) => value is not { } amount ? null : (amount == 0m ? 0m : amount).ToString("0.00", CultureInfo.InvariantCulture);
    private static OutboxPermanentFailureException Invalid(string code) => new(code, "Stok sınıfı değişikliğinin kaydı doğrulanamadı.");

    [GeneratedRegex(@"\A(?:0|[1-9][0-9]*)(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Decimal();
}

/// <summary>Adds exact owner amounts and rounds the sum once, half a kuruş away from zero.</summary>
internal static partial class AccountingExactTlV1
{
    /// <summary>The bound keeps every kuruş amount inside the decimal range the sums use.</summary>
    internal static bool IsValid(AccountingInventoryCostRatioV1? value) => value is { Numerator: not null, Denominator: not null } && Signed().IsMatch(value.Numerator)
        && Positive().IsMatch(value.Denominator) && BigInteger.Abs(Whole(value.Numerator)) <= Whole(value.Denominator) * 1_000_000_000_000_000;

    internal static decimal Sum(IEnumerable<AccountingInventoryCostRatioV1> values)
    {
        var (numerator, denominator) = (BigInteger.Zero, BigInteger.One);
        foreach (var value in values)
        {
            var (top, bottom) = (Whole(value.Numerator), Whole(value.Denominator));
            (top, bottom) = (numerator * bottom + top * denominator, denominator * bottom);
            var common = BigInteger.GreatestCommonDivisor(top, bottom);
            (numerator, denominator) = (top / common, bottom / common);
        }

        return numerator.Sign * (decimal)((BigInteger.Abs(numerator) * 200 + denominator) / (denominator * 2)) / 100m;
    }

    private static BigInteger Whole(string value) => BigInteger.Parse(value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\A(?:0|-?[1-9][0-9]{0,199})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Signed();

    [GeneratedRegex(@"\A[1-9][0-9]{0,199}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Positive();
}
