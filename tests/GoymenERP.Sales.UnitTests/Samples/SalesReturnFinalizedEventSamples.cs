using System.Text.Json.Nodes;

namespace GoymenERP.TestSamples;

/// <summary>
/// AG-067: SENTETİK samples of <c>sales.return-invoice.finalized.v1</c>, one set for the producer and its consumers. No project
/// reference is needed; a consumer test project links this file:
/// <c>&lt;Compile Include="..\GoymenERP.Sales.UnitTests\Samples\SalesReturnFinalizedEventSamples.cs" /&gt;</c>.
/// The values are pinned to the producer by <c>SalesReturnFinalizedEventSamplesTests</c>. The source publishes no event when a
/// return is cancelled (only a not yet finalised one can be), so there is no cancel sample.
/// </summary>
public static class SalesReturnFinalizedEventSamples
{
    public const string EventType = "sales.return-invoice.finalized.v1";
    public static readonly Guid EventId = Guid.Parse("e1e1e1e1-e1e1-4e1e-8e1e-e1e1e1e1e1e1");
    public static readonly Guid ReturnId = Guid.Parse("acacacac-acac-4cac-8cac-acacacacacac");
    public static readonly Guid CompanyId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private const string TwoLines = """
        {"customerReturnId":"acacacac-acac-4cac-8cac-acacacacacac","companyId":"11111111-1111-4111-8111-111111111111","version":4,
        "originalInvoiceId":"abababab-abab-4bab-8bab-abababababab","originalDocumentNo":"SF-SENTETIK-1",
        "shipmentId":"bbbbbbbb-bbbb-4bbb-8bbb-000000000001","customerDocumentNo":"IADE-SENTETIK-1",
        "customerDocumentDate":"2026-11-07","partyId":"f0f0f0f0-f0f0-4f0f-8f0f-f0f0f0f0f0f0",
        "companyAccountId":"f1f1f1f1-f1f1-4f1f-8f1f-f1f1f1f1f1f1","currencyId":"55555555-5555-4555-8555-555555555555",
        "amountScale":2,"rate":null,"functionalCurrencyId":null,"functionalScale":null,"net":150,"vat":30,"withholding":0,
        "lineTotal":180,"functionalNet":null,"functionalVat":null,"functionalWithholding":null,"functionalLineTotal":null,
        "finalizedBy":"syn-finalizer","finalizedAtUtc":"2026-11-07T12:00:00+00:00",
        "financeAcceptanceId":"acacacac-acac-4cac-8cac-acacacacacac","drift":0,"functionalDrift":null,"lines":[
        {"lineNo":1,"itemType":"Scrap","buyerSituation":"Normal","exemptionCode":"SENTETIK-301","vatPercent":20,"net":100,"vat":20,
        "withholding":0,"lineTotal":120,"drift":0,"functionalNet":null,"functionalVat":null,"functionalWithholding":null,
        "functionalLineTotal":null,"functionalDrift":null},
        {"lineNo":2,"itemType":"Steel","buyerSituation":"Normal","exemptionCode":null,"vatPercent":20,"net":50,"vat":10,
        "withholding":0,"lineTotal":60,"drift":0,"functionalNet":null,"functionalVat":null,"functionalWithholding":null,
        "functionalLineTotal":null,"functionalDrift":null}]}
        """;

    /// <summary>A scrap line (100 + 20) and a steel line (50 + 10); totals 150 / 30 / 180 TL.</summary>
    public static string ScrapAndNormal() => Changed(_ => { });

    /// <summary>The steel line alone: 50 / 10 / 60.</summary>
    public static string Normal() => Changed(root =>
    {
        ((JsonArray)root["lines"]!).RemoveAt(0);
        (root["net"], root["vat"], root["lineTotal"]) = (50, 10, 60);
    });

    /// <summary>The original invoice line's kind could not be read: itemType, buyerSituation and exemptionCode are null.</summary>
    public static string UnknownKind() => Changed(root =>
    {
        foreach (var line in (JsonArray)root["lines"]!)
        {
            (line!["itemType"], line["buyerSituation"], line["exemptionCode"]) = (null, null, null);
        }
    });

    /// <summary>A row written before the line list: neither <c>lines</c> nor the drift fields. Means "lines unknown".</summary>
    public static string WithoutLines() => Changed(root =>
    {
        root.Remove("lines");
        root.Remove("drift");
        root.Remove("functionalDrift");
    });

    /// <summary>The header total is 1 TL above the lines' sum and no drift explains it: a consumer must not post it.</summary>
    public static string AmountMismatch() => Changed(root => root["lineTotal"] = 181);

    /// <summary>The same event id delivered again: unchanged (a replay) or with another body (a conflict).</summary>
    public static (Guid EventId, string Payload) Replay() => (EventId, ScrapAndNormal());

    public static (Guid EventId, string Payload) ConflictingReplay() => (EventId, AmountMismatch());

    private static string Changed(Action<JsonObject> change)
    {
        var root = (JsonObject)JsonNode.Parse(TwoLines)!;
        change(root);
        return root.ToJsonString();
    }
}
