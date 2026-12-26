using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D150/D166 (schema locked with Accounting): a payment's purpose and frozen advance part, what an allocation takes out
/// of it, and the applied / released events (SENTETIK data only).
/// </summary>
public sealed class FinanceAdvanceAllocationOutboxTests
{
    private static readonly Guid Company = Guid.Parse("c1500000-0000-4000-8000-000000000001");
    private static readonly FinanceContext Context = new(Company, "SENTETIK-muhasebe", "SENTETIK-correlation", "SENTETIK-cause");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData((int)ManualBankPaymentPurpose.SupplierPayment, false, FinancePartyMovementPurposesV1.SupplierAdvance, "1000.00")]
    [InlineData((int)ManualBankPaymentPurpose.SupplierPayment, true, FinancePartyMovementPurposesV1.SupplierPayment, "0")]
    [InlineData((int)ManualBankPaymentPurpose.CustomerAdvanceRefund, false, FinancePartyMovementPurposesV1.CustomerAdvanceRefund, "1000.00")]
    [InlineData(null, false, FinancePartyMovementPurposesV1.Unspecified, null)]
    public void A_payments_purpose_and_advance_part_follow_the_locked_rule(int? purpose, bool invoice, string expected,
        string? advance)
    {
        var payment = new ManualBankPaymentRow
        {
            Purpose = purpose, AmountText = "1000.00", LinkedDocumentId = invoice ? Guid.NewGuid() : null,
        };
        Assert.Equal((expected, advance), FinanceAdvanceAllocationOutboxV1.Payment(payment));
    }

    [Theory]
    [InlineData("1000.00", new string?[0], "600.00", "600.00")]
    [InlineData("1000.00", new string?[] { "600.00" }, "600.00", "400.00")]
    [InlineData("1000.00", new string?[] { "600.00", "400.00" }, "1.00", null)]
    [InlineData("0", new string?[0], "1.00", null)]
    [InlineData(null, new string?[0], "1.00", null)]
    public void An_allocation_takes_at_most_what_the_advance_still_holds(string? advance, string?[] taken, string amount,
        string? expected) =>
        Assert.Equal(expected, FinanceAdvanceAllocationOutboxV1.Take(advance, taken, amount));

    [Theory]
    [InlineData("bozuk", new string?[0])]
    [InlineData("1000.00", new string?[] { "600.00", "bozuk" })]
    [InlineData("-5.00", new string?[0])]
    public void An_unreadable_stored_advance_amount_is_not_taken_as_nothing(string advance, string?[] taken) =>
        // inceleme: the allocation answers unavailable instead of leaving the advance in 159 in silence.
        Assert.Throws<FinanceAdvanceAmountUnreadableException>(() => FinanceAdvanceAllocationOutboxV1.Take(advance, taken, "1.00"));

    [Fact]
    public void Applied_and_released_name_the_source_the_item_and_the_same_advance_part_with_stable_ids()
    {
        using var db = Database();
        var item = new FinanceOpenItemRow
        {
            Direction = FinanceOpenItemDirectionCodes.Payable,
            Id = Guid.NewGuid(), CompanyId = Company, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
            SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, SourceId = Guid.NewGuid(),
        };
        var source = new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.PaymentSource, Guid.NewGuid(), "4");
        var allocation = Guid.NewGuid();
        FinanceAdvanceAllocationOutboxV1.Applied(db, Context, source, FinanceAdvanceAllocationEventsV1.SupplierAdvance,
            allocation, 1, item, "600.00", SettingsCurrencyIdentitiesV1.TurkishLira, new DateOnly(2026, 12, 23), Now);
        FinanceAdvanceAllocationOutboxV1.Released(db, Context, source, FinanceAdvanceAllocationEventsV1.SupplierAdvance,
            allocation, 2, item, "600.00", SettingsCurrencyIdentitiesV1.TurkishLira, new DateOnly(2026, 12, 24), Now);

        var rows = db.OutboxMessages.Local.ToList();
        Assert.Equal([FinanceAdvanceAllocationEventsV1.Applied, FinanceAdvanceAllocationEventsV1.Released],
            rows.Select(x => x.EventType));
        var applied = JsonSerializer.Deserialize<FinanceAdvanceAllocationEventV1>(rows[0].PayloadJson, Json)!;
        var released = JsonSerializer.Deserialize<FinanceAdvanceAllocationEventV1>(rows[1].PayloadJson, Json)!;
        Assert.Equal((source, item.Id, item.SourceId, "600.00", Context.ActorId, (Guid?)null),
            (applied.Source, applied.OpenItemId, applied.InvoiceId, applied.Money.Amount, applied.RecordedBy,
                applied.ReleasesAllocationId));
        Assert.Equal((allocation, "2", (Guid?)allocation), (released.AllocationId, released.AllocationVersion,
            released.ReleasesAllocationId));
        Assert.Equal(FinancePartyMovementTlStateV1.NotApplicable, applied.TlEquivalent.State);
        Assert.Equal(rows[0].Id, applied.EventId);
        Assert.NotEqual(rows[0].Id, rows[1].Id);

        // The same allocation, version and kind is the same event id (a repeated write is the same event).
        using var again = Database();
        FinanceAdvanceAllocationOutboxV1.Applied(again, Context, source, FinanceAdvanceAllocationEventsV1.SupplierAdvance,
            allocation, 1, item, "600.00", SettingsCurrencyIdentitiesV1.TurkishLira, new DateOnly(2026, 12, 23), Now);
        Assert.Equal(rows[0].Id, Assert.Single(again.OutboxMessages.Local).Id);
    }

    [Fact]
    public void A_recorded_payment_event_carries_its_purpose_and_frozen_advance()
    {
        using var db = Database();
        var payment = new ManualBankPaymentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 3, Status = ManualBankPaymentStatuses.Recorded,
            RecordedAtUtc = Now, RecordedBy = Context.ActorId, Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
            AmountText = "250.00",
        };
        var money = new OutgoingMoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment.Id, PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(), TreasuryKind = TreasuryKinds.Bank, TreasuryAccountId = Guid.NewGuid(),
            AmountText = "250.00", CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, OccurredOn = new DateOnly(2026, 12, 23),
            RecordedAtUtc = Now, RecordedBy = Context.ActorId, ProfileId = "SENTETIK", ProfileVersion = "1",
        };
        FinancePartyMovementOutboxV1.PaymentRecorded(db, Context, payment, money);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(Assert.Single(db.OutboxMessages.Local).PayloadJson, Json)!;
        Assert.Equal((FinancePartyMovementPurposesV1.SupplierAdvance, "250.00"), (payload.Purpose, payload.AdvanceAmount));
        Assert.Equal("250.00", payment.AdvanceAmountText);
    }

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
