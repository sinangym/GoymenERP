using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>Production material and order close costs become durable facts in Accounting. No voucher is made from them here.</summary>
public sealed partial class AccountingProductionCostInboxConsumerV1(IAccountingProductionCostStoreV1 store, ICompanyContext company) : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Classes = ["Trade", "Production", "SemiFinished", "FinishedProduced", "FinishedPurchased", "Unknown"];

    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        await store.AcceptAsync(envelope, cancellationToken);
        if (!company.IsResolved || company.CompanyId != envelope.CompanyId)
            throw new InvalidOperationException("Üretim maliyeti kabulünde şirket bağlamı değişti.");
    }

    /// <summary>Exactly one side is set.</summary>
    public static (ProductionMaterialRecordedV1? Material, ProductionOutputCostRecordedV1? Output) Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        if (envelope.SourceName != AccountingProductionCostInboxV1.SourceName || envelope.Version != 1
            || envelope.EventType is not (AccountingProductionCostInboxV1.MaterialEventType or AccountingProductionCostInboxV1.OutputEventType)) throw Invalid("unsupported_event");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || envelope.CompanyId != company.CompanyId) throw Invalid("company_context_mismatch");
        if (envelope.EventId == Guid.Empty || envelope.OccurredAtUtc == default || envelope.OccurredAtUtc.Offset != TimeSpan.Zero || !Text(envelope.CorrelationId))
            throw Invalid("invalid_envelope");
        try
        {
            if (envelope.EventType == AccountingProductionCostInboxV1.MaterialEventType)
            {
                var material = Material(envelope.PayloadJson);
                return IsValid(material, envelope.CompanyId) ? (material, null) : throw Invalid("invalid_payload");
            }

            var output = Output(envelope.PayloadJson);
            return IsValid(output, envelope.CompanyId) ? (null, output) : throw Invalid("invalid_payload");
        }
        catch (Exception exception) when (exception is JsonException or OverflowException)
        {
            throw Invalid("invalid_payload");
        }
    }

    internal static ProductionMaterialRecordedV1? Material(string json) => JsonSerializer.Deserialize<ProductionMaterialRecordedV1>(json, Json);

    internal static ProductionOutputCostRecordedV1? Output(string json) => JsonSerializer.Deserialize<ProductionOutputCostRecordedV1>(json, Json);

    private static bool IsValid(ProductionMaterialRecordedV1? item, Guid companyId) => item is not null && item.CompanyId == companyId
        && item.OrderId != Guid.Empty && item.MovementId != Guid.Empty && item.LabelId != Guid.Empty && item.ProductId != Guid.Empty && item.OwnerId != Guid.Empty
        && item.Revision >= 1 && Moment(item.OccurredAtUtc) && item.BusinessDate != default(DateOnly) && Text(item.CorrelationId) && Kg(item.QuantityKg, true)
        && (item.Direction == "Issue" && item.SourceMovementId is null
            || item.Direction == "Return" && item.SourceMovementId is { } source && source != Guid.Empty && source != item.MovementId)
        && item.OwnerKind is "Company" or "Counterparty" && Classes.Contains(item.AccountClass) && item.Origin is "Opening" or "Period" or "Unknown"
        // The customer's steel has no value of ours, and ours is never called theirs.
        && (item.OwnerKind == "Counterparty") == (item.TlStatus == "NotOurs")
        && (item.TlStatus == "Known" ? Known(item) : item.TlStatus is "Waiting" or "NotOurs" && item.TlAmount is null && item.TlAmountRounded is null);

    private static bool Known(ProductionMaterialRecordedV1 item)
    {
        if (item.TlAmount is not { } amount || item.TlAmountRounded is not { } rounded || !Money(rounded, 4)
            || amount.Numerator is null || amount.Denominator is null || !Whole().IsMatch(amount.Numerator) || !Whole().IsMatch(amount.Denominator)) return false;
        var denominator = BigInteger.Parse(amount.Denominator, CultureInfo.InvariantCulture);
        if (denominator.IsZero) return false;
        // The text is the same amount to four decimals; both come from Inventory and must agree.
        var given = new BigInteger(ProductionCostLedgerV1.Number(rounded) * 10000m);
        _ = ProductionCostLedgerV1.Kurus(amount);
        return BigInteger.Abs(BigInteger.Parse(amount.Numerator, CultureInfo.InvariantCulture) * 10000 - given * denominator) <= denominator;
    }

    private static bool IsValid(ProductionOutputCostRecordedV1? item, Guid companyId)
    {
        if (item is null || item.CompanyId != companyId || item.OrderId == Guid.Empty || item.GenerationId == Guid.Empty || item.Revision < 1
            || item.State is not ("Recognized" or "Reversed") || item.CostScope != "MaterialOnly" || !Moment(item.OccurredAtUtc) || item.BusinessDate == default(DateOnly)
            || !Text(item.CorrelationId) || !Money(item.InputTotalTl, 2) || item.Inputs is not { Count: > 0 and <= 10000 }
            || item.Outputs is not { Count: > 0 and <= 10000 } || item.Scrap is not { Count: <= 10000 }) return false;
        if (item.Inputs.Any(input => input is null || input.MovementId == Guid.Empty || !Kg(input.QuantityKg, true))
            || item.Inputs.Select(input => input.MovementId).Distinct().Count() != item.Inputs.Count) return false;
        if (item.Outputs.Any(output => output is null || output.OutputId == Guid.Empty || output.MovementId == Guid.Empty || output.LabelId == Guid.Empty
                || output.ProductId == Guid.Empty || !Classes.Contains(output.AccountClass) || !Kg(output.QuantityKg, true) || !Money(output.TlAmount, 2))
            || item.Outputs.Select(output => output.OutputId).Distinct().Count() != item.Outputs.Count) return false;
        if (item.Scrap.Any(scrap => scrap is null || scrap.Kind is not ("Stock" or "SeparateExpense" or "LossOnly") || !Kg(scrap.QuantityKg, false)
                || (scrap.Kind == "LossOnly" ? scrap.TlAmount is not null : !Money(scrap.TlAmount, 2)))) return false;
        // Everything the close consumed is in its outputs and its valued scrap.
        return ProductionCostLedgerV1.Number(item.InputTotalTl) == item.Outputs.Sum(output => ProductionCostLedgerV1.Number(output.TlAmount))
            + item.Scrap.Where(scrap => scrap.TlAmount is not null).Sum(scrap => ProductionCostLedgerV1.Number(scrap.TlAmount!));
    }

    private static bool Moment(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && value == value.Trim();
    private static bool Kg(string? value, bool positive) => Plain(value, 3) && (!positive || ProductionCostLedgerV1.Number(value!) > 0m);
    private static bool Money(string? value, int scale) => Plain(value, scale);
    private static bool Plain(string? value, int scale) => value is not null && value.Length <= 24 && Decimal().Match(value) is { Success: true } match
        && match.Groups[1].Length <= scale + 1;
    private static OutboxPermanentFailureException Invalid(string code) => new(code, "Üretim maliyeti kaynağı doğrulanamadı.");

    [GeneratedRegex(@"\A(?:0|[1-9][0-9]*)(\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Decimal();

    [GeneratedRegex(@"\A(?:0|[1-9][0-9]{0,199})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Whole();
}
