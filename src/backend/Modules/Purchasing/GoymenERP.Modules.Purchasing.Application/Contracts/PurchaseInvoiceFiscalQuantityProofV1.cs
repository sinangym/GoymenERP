using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public static class PurchaseInvoiceFiscalQuantityProofReaderV1
{
    public const string Version = "purchase-fiscal-quantity-proof.v1";

    public static PurchaseInvoiceFiscalQuantityProofV1? Read(PurchaseIncomingInvoice invoice, Guid lineId)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Source.ImportProof is not { } import || import.FiscalQuantityProofVersion != Version || lineId == Guid.Empty) return null;
        var line = invoice.Lines.SingleOrDefault(x => x.Id == lineId);
        if (line is null || line.ProductId == Guid.Empty || line.UnitId == Guid.Empty || line.Quantity <= 0
            || line.LinePurpose is not ("production-input" or "resale")) return null;
        try
        {
            using var mappings = JsonDocument.Parse(import.MappingJson);
            using var profiles = JsonDocument.Parse(import.UnitProfilesJson);
            if (mappings.RootElement.ValueKind != JsonValueKind.Array || profiles.RootElement.ValueKind != JsonValueKind.Array) return null;
            var matches = mappings.RootElement.EnumerateArray().Where(x => Id(x, "lineId") == lineId).ToArray();
            if (matches.Length != 1 || Id(matches[0], "productId") != line.ProductId || Id(matches[0], "unitId") != line.UnitId
                || !matches[0].TryGetProperty("sourceLineId", out var source) || source.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(source.GetString())) return null;
            var sourceId = source.GetString();
            if (mappings.RootElement.EnumerateArray().Count(x => x.TryGetProperty("sourceLineId", out var value)
                    && value.ValueKind == JsonValueKind.String && value.GetString() == sourceId) != 1) return null;
            var units = profiles.RootElement.EnumerateArray().Where(x => x.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String && id.GetString() == sourceId).ToArray();
            if (units.Length != 1 || Id(units[0], "unitId") != line.UnitId
                || !units[0].TryGetProperty("profile", out var profile) || Id(profile, "profileId") == Guid.Empty
                || !profile.TryGetProperty("version", out var version) || !version.TryGetInt64(out var number) || number < 1
                || !units[0].TryGetProperty("scale", out var scale) || !scale.TryGetInt32(out var digits) || digits is < 0 or > UnitProfileInputLimitsV1.MaximumScale
                || decimal.Round(line.Quantity, digits) != line.Quantity) return null;
            return new(line.Id, line.ProductId, line.UnitId, line.Quantity, Id(profile, "profileId"), number, digits);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    private static Guid Id(JsonElement value, string property) => value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty(property, out var member) && member.ValueKind == JsonValueKind.String
        && member.TryGetGuid(out var id) ? id : Guid.Empty;
}
