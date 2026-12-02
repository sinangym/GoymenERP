using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedCommercialReviewRulesTests
{
    [Theory]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Accepted)]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Refused)]
    public void Service_control_binds_the_actual_acceptance_once_not_each_future_invoice(PurchaseUnorderedCommercialDecisionV1 decision)
    {
        var (facts, request) = ServiceWorld(); request = request with { Decision = decision };
        var record = PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, "service-controller", Now);
        Assert.Equal(10m, record.Facts.Quantity);
        Assert.Empty(record.Facts.Occurrence.Source.ControlEvidence);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        using var document = JsonDocument.Parse(json);
        var names = PropertyNames(document.RootElement).ToArray();
        // The native acceptance snapshot retains uninvoicedQuantity; it is not an invoice binding.
        // Reject every other invoice-named property recursively, including unexpected future bindings.
        Assert.Contains("uninvoicedQuantity", names);
        Assert.DoesNotContain(names, name => name.Contains("invoice", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("uninvoicedQuantity", StringComparison.OrdinalIgnoreCase));
        foreach (var forbidden in new[] { "expectedNet", "orderId", "physicalReceipt" })
            Assert.DoesNotContain(names, name => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase));
        var subject = JsonSerializer.SerializeToElement(request, PurchasingJson.Options).GetProperty("subject");
        Assert.Equal(new[] { "acceptanceId", "acceptanceLineId", "expectedAcceptanceVersion", "kind" },
            subject.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        static IEnumerable<string> PropertyNames(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
                foreach (var property in value.EnumerateObject())
                {
                    yield return property.Name;
                    foreach (var nested in PropertyNames(property.Value)) yield return nested;
                }
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray())
                    foreach (var nested in PropertyNames(item)) yield return nested;
        }
    }

    [Theory]
    [InlineData("unit")] [InlineData("profile")] [InlineData("quantity")] [InlineData("version")]
    [InlineData("kind")] [InlineData("undeclared")] [InlineData("date")]
    public void Service_control_rejects_unknown_unit_source_or_fason_policy(string fault)
    {
        var (facts, request) = ServiceWorld();
        if (fault == "unit") facts = facts with { UnitProfile = facts.UnitProfile with { UnitId = Guid.NewGuid() } };
        if (fault == "profile") facts = facts with { UnitProfile = facts.UnitProfile with { Profile = new(Guid.NewGuid(), 1) } };
        if (fault == "date") facts = facts with { UnitProfile = facts.UnitProfile with { EffectiveFrom = new(2026, 11, 29) } };
        if (fault == "quantity") facts = facts with { Quantity = 11m };
        if (fault == "version") request = request with { Subject = request.Subject with { ExpectedAcceptanceVersion = "2" } };
        if (fault == "kind") request = request with { Subject = request.Subject with { Kind = PurchaseServiceOrderKind.OwnMaterialSubcontract } };
        if (fault == "undeclared") facts = facts with { Occurrence = facts.Occurrence with { Source = facts.Occurrence.Source with { Declaration = null } } };
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, "service-controller", Now));
    }

    [Fact]
    public void Service_control_compares_actual_guid_identity_and_retains_native_aliases()
    {
        var (facts, request) = ServiceWorld(); var actor = Guid.NewGuid();
        Assert.Equal(403, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, facts.Occurrence.RecordedBy, Now)).Status);
        facts = facts with { Occurrence = facts.Occurrence with { RecordedBy = actor.ToString("D").ToUpperInvariant() } };
        Assert.Equal(403, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, actor.ToString("D"), Now)).Status);
        Assert.Equal("native-controller", PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, "native-controller", Now).ControlledBy);
    }

    [Fact]
    public void Retained_service_control_hash_actor_and_company_are_bound_to_original_source()
    {
        var (facts, request) = ServiceWorld(); var record = PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, "service-controller", Now);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        var row = new PurchaseUnorderedServiceControlRow { CompanyId = facts.Occurrence.Source.CompanyId, ControlId = request.ControlId,
            AcceptanceId = request.Subject.AcceptanceId, AcceptanceLineId = request.Subject.AcceptanceLineId, AcceptanceVersion = 1,
            RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = record.ControlledBy,
            CorrelationId = "service-original", RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(request, PurchasingJson.Options)) };
        Assert.Equal(json, JsonSerializer.Serialize(PurchaseUnorderedServiceControlServiceV1.Restore(row), PurchasingJson.Options));
        row.CompanyId = Guid.NewGuid(); Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedServiceControlServiceV1.Restore(row));
    }

    private static (PurchaseUnorderedServiceControlFactsV1 Facts, RecordPurchaseUnorderedServiceControlV1 Request) ServiceWorld()
    {
        var world = World(); var occurrence = world.Receipt.Occurrence with { Source = world.Receipt.Occurrence.Source with
            { Subject = new PurchaseUnorderedServiceSubjectV1(Guid.NewGuid(), "1") } };
        var profile = new UnitProfileV1(occurrence.Source.CompanyId, occurrence.Source.UnitId, "SAAT", "time", false,
            occurrence.UnitProfile, 2, true, new(2026, 1, 1), null);
        var facts = new PurchaseUnorderedServiceControlFactsV1(occurrence, profile, 10m);
        var subject = new PurchaseUnorderedServiceControlSubjectV1(occurrence.Source.AcceptanceId,
            occurrence.Source.AcceptanceLineId, "1", PurchaseServiceOrderKind.ServicePurchase);
        return (facts, new(Guid.NewGuid(), "0", subject, PurchaseUnorderedCommercialDecisionV1.Accepted, "SENTETIK service delivery reviewed"));
    }
}
