using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: Finance's rejection of an advance movement, as the reversal path keeps it. SENTETIK.</summary>
public sealed class AccountingEmployeeAdvanceRejectionReaderV1Tests
{
    private static readonly Guid Company = Guid.NewGuid(), Event = Guid.NewGuid(), Movement = Guid.NewGuid(), Recorder = Guid.NewGuid(), Rejecter = Guid.NewGuid();
    private static readonly DateTimeOffset DecidedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_rejection_keeps_the_movement_both_people_the_day_and_the_reason()
    {
        var read = Read(_ => { });

        Assert.Equal(new(Company, Event, "employee-advance", Movement, Rejecter, Recorder, DecidedAt, new(2026, 12, 23), "SENTETIK yanlış kasa",
            "SENTETIK-correlation", Event.ToString("D")), read);
    }

    [Theory]
    [InlineData("decidedBy", null)]
    [InlineData("decidedBy", "SENTETIK")]
    [InlineData("decidedAtUtc", null)]
    [InlineData("rejectionReason", null)]
    [InlineData("rejectionReason", "  ")]
    [InlineData("recordedBy", null)]
    [InlineData("reversalOn", null)]
    [InlineData("version", "1")]
    public void Missing_rejection_evidence_is_a_permanent_failure(string key, string? value) =>
        Assert.ThrowsAny<OutboxPermanentFailureException>(() => Read(movement => movement[key] = value));

    [Fact]
    public void One_person_who_recorded_and_rejected_is_refused_and_so_is_a_recorded_payment()
    {
        Assert.Throws<OutboxPermanentFailureException>(() => Read(movement => movement["decidedBy"] = Recorder.ToString("D")));
        Assert.Throws<OutboxPermanentFailureException>(() => Read(_ => { }, AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded));
    }

    private static AccountingFinanceRejectionV1 Read(Action<JsonObject> change, string type = AccountingEmployeeAdvanceMovementEventV1.RejectionReversed)
    {
        // Finance's employee advance contract is not in this line yet; the names and texts are the ones it serializes.
        var json = JsonNode.Parse($$"""
            {"eventId":"{{Event}}","employeeId":"{{Guid.NewGuid()}}","movement":{"id":"{{Movement}}","advanceId":"{{Guid.NewGuid()}}","version":"2","kind":"Payment",
            "sourceKind":"Cash","treasuryAccountId":"{{Guid.NewGuid()}}","currencyId":"{{Guid.NewGuid()}}","amount":"4200","occurredOn":"2026-12-22",
            "documentNumber":"SNT-000001","status":"Rejected","recordedBy":"{{Recorder}}","recordedAtUtc":"1970-01-01T00:00:00+00:00","decidedBy":"{{Rejecter}}",
            "decidedAtUtc":"{{DecidedAt:O}}","rejectionReason":"SENTETIK yanlış kasa","reversalOn":"2026-12-23","accountingPending":true}
            }
            """)!;
        change(json["movement"]!.AsObject());
        var company = new CompanyContext();
        company.Set(Company);
        return AccountingEmployeeAdvanceRejectionReaderV1.Read(new(AccountingFinancePartyMovementEventV1.SourceName, Event, Company, type, 1,
            json.ToJsonString(), DateTimeOffset.UnixEpoch, "SENTETIK-correlation", null), company);
    }
}
