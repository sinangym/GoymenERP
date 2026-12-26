using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D150/D166: the endorsed instrument coming back unpaid takes back the supplier advance its endorsement put in, and an
/// opening advance bound by an offset writes the applied / released events (SENTETIK data only).
/// </summary>
public sealed class FinanceAdvanceEndorsementReturnAndOpeningTests
{
    private static readonly Guid Company = Guid.Parse("c1500000-0000-4000-8000-000000000002");
    private static readonly FinanceContext Context = new(Company, "SENTETIK-muhasebe", "SENTETIK-correlation", "SENTETIK-cause");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Endorsed, true)]
    [InlineData(CustomerInstrumentStatus.Endorsed, CustomerInstrumentStatus.Bounced, true)]
    [InlineData(CustomerInstrumentStatus.Endorsed, CustomerInstrumentStatus.Protested, true)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Bounced, false)]
    [InlineData(CustomerInstrumentStatus.AtBankForCollection, CustomerInstrumentStatus.Collected, false)]
    public void Only_the_endorsement_and_its_return_unpaid_carry_the_purpose_and_advance(CustomerInstrumentStatus from,
        CustomerInstrumentStatus to, bool carries)
    {
        using var db = Database();
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 4, Kind = (int)CustomerInstrumentKind.Cheque, Status = (int)to,
            PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), AmountText = "750.00",
            CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, DueOn = new DateOnly(2027, 1, 15), ProfileId = "SENTETIK",
            ProfileVersion = "1",
        };
        var movement = new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id, Version = 4, FromStatus = (int)from,
            ToStatus = (int)to, OccurredOn = new DateOnly(2026, 12, 23), RecordedAtUtc = Now, RecordedBy = Context.ActorId,
            TreasuryAccountId = to == CustomerInstrumentStatus.Collected ? Guid.NewGuid() : null,
            Purpose = (int)FinanceOutgoingPurposeV1.SupplierAdvance, AdvanceAmountText = "750.00",
        };
        FinancePartyMovementOutboxV1.CustomerInstrumentMoved(db, Context, instrument, movement);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(Assert.Single(db.OutboxMessages.Local).PayloadJson, Json)!;
        Assert.Equal(carries ? (FinancePartyMovementPurposesV1.SupplierAdvance, "750.00") : (null, null),
            (payload.Purpose, payload.AdvanceAmount));
        // P2-3: an instrument's supplier advance has no order path yet, so its journal waits with this reason.
        Assert.Equal(carries ? FinanceAdvanceHoldsV1.InstrumentAdvanceNoOrderPath : null, payload.AdvanceHold);
    }

    [Theory]
    [InlineData(null, GivenInstrumentStatus.Issued, FinanceOutgoingPurposeV1.SupplierAdvance, true)]
    [InlineData(GivenInstrumentStatus.Issued, GivenInstrumentStatus.Returned, FinanceOutgoingPurposeV1.SupplierAdvance, true)]
    [InlineData(GivenInstrumentStatus.Issued, GivenInstrumentStatus.Cancelled, FinanceOutgoingPurposeV1.SupplierAdvance, true)]
    [InlineData(GivenInstrumentStatus.Issued, GivenInstrumentStatus.Paid, FinanceOutgoingPurposeV1.SupplierAdvance, false)]
    [InlineData(null, GivenInstrumentStatus.Issued, FinanceOutgoingPurposeV1.SupplierPayment, false)]
    [InlineData(GivenInstrumentStatus.Issued, GivenInstrumentStatus.Returned, FinanceOutgoingPurposeV1.SupplierPayment, false)]
    [InlineData(GivenInstrumentStatus.Issued, GivenInstrumentStatus.Cancelled, FinanceOutgoingPurposeV1.SupplierPayment, false)]
    public void A_given_supplier_advance_instrument_holds_its_journal_on_issue_return_and_cancellation_only(
        GivenInstrumentStatus? from, GivenInstrumentStatus to, FinanceOutgoingPurposeV1 purpose, bool holds)
    {
        // B P2 (61424488): the hold on the given instrument's party steps; the payment step and a supplier payment carry none.
        using var db = Database();
        var advance = purpose == FinanceOutgoingPurposeV1.SupplierAdvance ? "600.00" : null;
        var instrument = new GivenInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 3, Kind = (int)GivenInstrumentKind.Cheque, Status = (int)to,
            PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), BankAccountId = Guid.NewGuid(),
            SerialNumber = "SENTETIK-0001", DueOn = new DateOnly(2027, 2, 1), IssuedOn = new DateOnly(2026, 12, 23),
            CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, AmountText = "600.00", ProfileId = "SENTETIK",
            ProfileVersion = "1", Purpose = (int)purpose, AdvanceAmountText = advance,
        };
        var movement = new GivenInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id, Version = 3, FromStatus = (int?)from,
            ToStatus = (int)to, PartyId = instrument.PartyId, CompanyAccountId = instrument.CompanyAccountId,
            BankAccountId = instrument.BankAccountId, CurrencyId = instrument.CurrencyId, AmountText = "600.00",
            OccurredOn = new DateOnly(2026, 12, 23), RecordedAtUtc = Now, RecordedBy = Context.ActorId,
        };
        FinancePartyMovementOutboxV1.GivenInstrumentMoved(db, Context, instrument, movement);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(Assert.Single(db.OutboxMessages.Local).PayloadJson, Json)!;
        Assert.Equal(holds ? FinanceAdvanceHoldsV1.InstrumentAdvanceNoOrderPath : null, payload.AdvanceHold);
        Assert.Equal(to == GivenInstrumentStatus.Paid ? null : advance, payload.AdvanceAmount);
    }

    [Theory]
    [InlineData(FinanceOpenItemSourceKinds.OpeningSupplierAdvance, "official.incoming-invoice-installment.v1",
        FinancePartyOffsetAdvanceSidesV1.Receivable, FinanceAdvanceAllocationEventsV1.SupplierAdvance, "receivable")]
    [InlineData("official.invoice-installment.v1", FinanceOpenItemSourceKinds.OpeningCustomerAdvance,
        FinancePartyOffsetAdvanceSidesV1.Payable, FinanceAdvanceAllocationEventsV1.CustomerAdvance, "payable")]
    public void An_offset_binding_one_opening_advance_writes_applied_and_its_reversal_released(string receivableKind,
        string payableKind, string side, string direction, string advanceSide)
    {
        using var db = Database();
        var receivable = Item(receivableKind, FinanceOpenItemDirectionCodes.Receivable);
        var payable = Item(payableKind, FinanceOpenItemDirectionCodes.Payable);
        Assert.Equal(side, FinanceAdvanceAllocationOutboxV1.OffsetSide(receivable, payable));
        var offset = new FinancePartyOffsetRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, AmountText = "400.00",
            OccurredOn = new DateOnly(2026, 12, 23), Reason = "SENTETIK", ProposedBy = "SENTETIK-hazirlayan", Version = 2,
            DecisionReason = "SENTETIK onay",
        };
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, receivable, payable, side, Now);
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, receivable, payable, side, Now, releasedOn: offset.OccurredOn.AddDays(3));
        var events = db.OutboxMessages.Local.ToArray();
        Assert.Equal([FinanceAdvanceAllocationEventsV1.Applied, FinanceAdvanceAllocationEventsV1.Released],
            events.Select(row => row.EventType));
        var advanceItem = advanceSide == "receivable" ? receivable : payable;
        var other = advanceSide == "receivable" ? payable : receivable;
        foreach (var row in events)
        {
            var body = JsonSerializer.Deserialize<FinanceAdvanceAllocationEventV1>(row.PayloadJson, Json)!;
            Assert.Equal((FinanceAdvanceAllocationEventsV1.OpeningAdvanceSource, advanceItem.Id, direction, other.Id, "400.00"),
                (body.Source.Kind, body.Source.Id, body.Direction, body.OpenItemId, body.Money.Amount));
        }
        Assert.NotEqual(events[0].Id, events[1].Id);
    }

    [Fact]
    public void An_offset_of_two_opening_advances_or_of_no_advance_writes_no_advance_event()
    {
        using var db = Database();
        var both = (Item(FinanceOpenItemSourceKinds.OpeningSupplierAdvance, FinanceOpenItemDirectionCodes.Receivable),
            Item(FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemDirectionCodes.Payable));
        var none = (Item("official.invoice-installment.v1", FinanceOpenItemDirectionCodes.Receivable), Item("official.incoming-invoice-installment.v1", FinanceOpenItemDirectionCodes.Payable));
        Assert.Equal(FinancePartyOffsetAdvanceSidesV1.Both, FinanceAdvanceAllocationOutboxV1.OffsetSide(both.Item1, both.Item2));
        Assert.Null(FinanceAdvanceAllocationOutboxV1.OffsetSide(none.Item1, none.Item2));
        var offset = new FinancePartyOffsetRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, AmountText = "10.00",
            OccurredOn = new DateOnly(2026, 12, 23), Reason = "SENTETIK", ProposedBy = "SENTETIK-hazirlayan", Version = 2,
        };
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, both.Item1, both.Item2,
            FinancePartyOffsetAdvanceSidesV1.Both, Now);
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, none.Item1, none.Item2, null, Now);
        Assert.Empty(db.OutboxMessages.Local);
    }

    private static FinanceOpenItemRow Item(string kind, int direction) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceKind = kind, Direction = direction, SourceId = Guid.NewGuid(),
        PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
        OriginalAmountText = "1000.00", OutstandingAmountText = "1000.00", Version = 3,
    };

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
