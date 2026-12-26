using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-078: the party movement events of receipts and payments (SENTETIK data only).</summary>
public sealed class FinancePartyMovementOutboxTests
{
    private static readonly Guid Company = Guid.Parse("c0780000-0000-4000-8000-000000000001");
    private static readonly Guid Usd = Guid.Parse("c0780000-0000-4000-8000-000000000002");
    private static readonly Guid Party = Guid.Parse("c0780000-0000-4000-8000-000000000003");
    private static readonly Guid Account = Guid.Parse("c0780000-0000-4000-8000-000000000004");
    private static readonly Guid Treasury = Guid.Parse("c0780000-0000-4000-8000-000000000005");
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 22);
    private static readonly FinanceContext Context = new(Company, "SENTETIK-recorder", "SENTETIK-correlation", "SENTETIK-cause");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Recorded_try_bank_receipt_publishes_one_event_with_its_exact_source_money_profile_and_tl_amount()
    {
        using var db = Database();
        var (source, moneyEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent);

        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal(FinancePartyMovementEventsV1.PartyReceiptRecorded, row.EventType);
        Assert.Equal((source.Id, 2L, Company, RecordedAt), (row.AggregateId, row.AggregateVersion, row.CompanyId, row.OccurredAtUtc));
        Assert.Equal((Context.CorrelationId, Context.CausationId, 1), (row.CorrelationId, row.CausationId, row.SchemaVersion));
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(row.PayloadJson, Json)!;
        Assert.Equal(row.Id, payload.EventId);
        Assert.Equal((FinancePartyMovementEventsV1.ReceiptSourceKind, source.Id, "2"), (payload.SourceKind, payload.SourceId, payload.SourceVersion));
        Assert.Equal((Party, Account), (payload.PartyId, payload.CompanyAccountId));
        Assert.Equal(new FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1.Bank, Treasury), payload.Treasury);
        Assert.Equal(new MoneyText("1000.00", SettingsCurrencyIdentitiesV1.TurkishLira), payload.Money);
        Assert.Equal(new FinancePartyMovementTlEquivalentV1(FinancePartyMovementTlStateV1.NotApplicable, "1000.00"), payload.TlEquivalent);
        Assert.Equal((Day, "SENTETIK-recorder"), (payload.EconomicDay, payload.RecordedBy));
        Assert.Equal(new ProfileReference("SENTETIK-profile", "4"), payload.Profile);
        Assert.Null(payload.ReversesSourceId);
        Assert.Null(payload.Pos);
        using var json = JsonDocument.Parse(row.PayloadJson);
        Assert.Equal(new[] { "eventId", "companyId", "sourceKind", "sourceId", "sourceVersion", "partyId", "companyAccountId",
            "treasury", "money", "tlEquivalent", "economicDay", "recordedAtUtc", "recordedBy", "profile", "reversesSourceId",
            "reversesSourceVersion", "purpose", "advanceAmount" }, json.RootElement.EnumerateObject().Select(x => x.Name));
        Assert.Equal("NotApplicable", json.RootElement.GetProperty("tlEquivalent").GetProperty("state").GetString());
        Assert.Equal("Bank", json.RootElement.GetProperty("treasury").GetProperty("kind").GetString());
        Assert.DoesNotContain("account", json.RootElement.GetProperty("money").GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_marked_advance_refund_names_its_advance_and_an_unmarked_receipt_tells_only_what_waits_for_review()
    {
        // FNS-D263: a marked refund is told as the refund of that advance with its frozen part, never as a customer advance.
        using var db = Database();
        var (marked, markedEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        var advance = Guid.NewGuid();
        (marked.Purpose, marked.RefundsAdvanceId, marked.AdvanceAmountText) =
            ((int)ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, "600.00");
        FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, marked, markedEvent);
        var refund = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(db.OutboxMessages.Local.Single().PayloadJson, Json)!;
        Assert.Equal((FinancePartyMovementPurposesV1.SupplierAdvanceRefund, "600.00", (Guid?)advance, (string?)null),
            (refund.Purpose!, refund.AdvanceAmount!, refund.RefundsAdvanceId, refund.ReviewAmount));
        Assert.Equal("600.00", marked.AdvanceAmountText);

        using var other = Database();
        var (unmarked, unmarkedEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        FinancePartyMovementOutboxV1.ReceiptRecorded(other, Context, unmarked, unmarkedEvent, "200.00");
        var told = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(other.OutboxMessages.Local.Single().PayloadJson, Json)!;
        Assert.Equal(("200.00", (Guid?)null), (told.ReviewAmount!, told.RefundsAdvanceId));
        // Its own purpose: a consumer that does not know the review amount waits instead of posting all of it.
        Assert.Equal(FinancePartyMovementPurposesV1.ReceiptUnderReview, told.Purpose);
    }

    [Fact]
    public void Foreign_currency_receipt_keeps_its_tl_equivalent_pending_and_never_carries_a_guessed_figure()
    {
        using var db = Database();
        var (source, moneyEvent) = Receipt(Usd, TreasuryKinds.Cash);
        FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(Assert.Single(db.OutboxMessages.Local).PayloadJson, Json)!;
        Assert.Equal(new FinancePartyMovementTlEquivalentV1(FinancePartyMovementTlStateV1.Pending, null), payload.TlEquivalent);
        Assert.Equal(new MoneyText("1000.00", Usd), payload.Money);
        Assert.Equal(FinanceTreasuryAccountKindV1.Cash, payload.Treasury!.Kind);
    }

    [Fact]
    public void Pos_receipt_carries_the_gross_amount_and_its_commission_and_bank_net()
    {
        using var db = Database();
        var (source, moneyEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        moneyEvent.PosCommissionAmountText = "20.00";
        moneyEvent.PosBankNetAmountText = "980.00";
        moneyEvent.PosCommissionBearer = (int)PosCommissionBearer.Company;
        FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(Assert.Single(db.OutboxMessages.Local).PayloadJson, Json)!;
        Assert.Equal("1000.00", payload.Money.Amount);
        Assert.Equal(new FinancePartyMovementPosV1("20.00", "980.00", PosCommissionBearer.Company), payload.Pos);
    }

    [Fact]
    public void Receipt_reversal_publishes_its_own_counter_event_naming_the_original_at_the_reversed_version()
    {
        using var db = Database();
        var (original, _) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        var rows = ReversalProposalPolicy.ReversalRows(original, Guid.NewGuid(), Guid.NewGuid(), Day.AddDays(1),
            "SENTETIK ters kayıt", Context.ActorId, Context.CorrelationId, RecordedAt.AddDays(1));
        FinancePartyMovementOutboxV1.ReceiptReversed(db, Context, rows.Source, rows.Event, original, "SENTETIK-reversal-preparer");

        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal(FinancePartyMovementEventsV1.PartyReceiptReversed, row.EventType);
        Assert.Equal((rows.Source.Id, 1L), (row.AggregateId, row.AggregateVersion));
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(row.PayloadJson, Json)!;
        Assert.Equal((original.Id, "2"), (payload.ReversesSourceId, payload.ReversesSourceVersion));
        Assert.Equal((Day.AddDays(1), "1000.00"), (payload.EconomicDay, payload.Money.Amount));
        // FNS-D237: the original's recorder (its preparer only when someone else), the reversal's preparer and its approver.
        Assert.Equal((original.RecordedBy, original.CreatedBy == original.RecordedBy ? null : original.CreatedBy, "SENTETIK-reversal-preparer",
            Context.ActorId), (payload.ReversesRecordedBy, payload.ReversesPreparedBy, payload.PreparedBy, payload.RecordedBy));
    }

    [Fact]
    public void An_event_written_before_the_people_fields_still_reads_and_a_recorded_event_carries_none()
    {
        using var db = Database();
        var (source, moneyEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent);
        var json = Assert.Single(db.OutboxMessages.Local).PayloadJson;
        foreach (var name in new[] { "reversesRecordedBy", "reversesPreparedBy", "preparedBy" })
            Assert.DoesNotContain($"\"{name}\"", json, StringComparison.Ordinal);
        // The same JSON stands for an old counter event: it reads, the people are simply absent.
        var old = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(json, Json)!;
        Assert.Equal(((string?)null, (string?)null, (string?)null), (old.ReversesRecordedBy, old.ReversesPreparedBy, old.PreparedBy));
    }

    [Fact]
    public void Recorded_payment_and_its_reversal_publish_one_event_each()
    {
        using var db = Database();
        var payment = Payment();
        var moneyEvent = new OutgoingMoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment.Id, PartyId = Party, CompanyAccountId = Account,
            TreasuryAccountId = Treasury, CurrencyId = Usd, AmountText = "250.25", ProfileId = "SENTETIK-profile",
            ProfileVersion = "4", OccurredOn = Day, RecordedAtUtc = RecordedAt, RecordedBy = Context.ActorId,
            CorrelationId = Context.CorrelationId, TreasuryKind = TreasuryKinds.Bank,
        };
        FinancePartyMovementOutboxV1.PaymentRecorded(db, Context, payment, moneyEvent);
        var reversal = new OutgoingMoneyEventReversalRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PaymentId = payment.Id, OriginalEventId = moneyEvent.Id,
            ProposalId = Guid.NewGuid(), PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Treasury,
            CurrencyId = Usd, AmountText = "250.25", ProfileId = "SENTETIK-profile", ProfileVersion = "4",
            OccurredOn = Day.AddDays(2), RecordedAtUtc = RecordedAt.AddDays(2), RecordedBy = "SENTETIK-approver",
            CorrelationId = Context.CorrelationId, TreasuryKind = TreasuryKinds.Bank,
        };
        FinancePartyMovementOutboxV1.PaymentReversed(db, Context with { ActorId = "SENTETIK-approver" }, payment, reversal, "SENTETIK-reversal-preparer");

        var rows = db.OutboxMessages.Local.OrderBy(x => x.OccurredAtUtc).ToArray();
        Assert.Equal(new[] { FinancePartyMovementEventsV1.PartyPaymentRecorded, FinancePartyMovementEventsV1.PartyPaymentReversed },
            rows.Select(x => x.EventType));
        Assert.Equal((payment.Id, 3L), (rows[0].AggregateId, rows[0].AggregateVersion));
        Assert.Equal((reversal.Id, 1L), (rows[1].AggregateId, rows[1].AggregateVersion));
        var recorded = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(rows[0].PayloadJson, Json)!;
        var reversed = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(rows[1].PayloadJson, Json)!;
        Assert.Equal((FinancePartyMovementEventsV1.PaymentSourceKind, "250.25", FinancePartyMovementTlStateV1.Pending),
            (recorded.SourceKind, recorded.Money.Amount, recorded.TlEquivalent.State));
        Assert.Equal((payment.Id, "3", Day.AddDays(2)), (reversed.ReversesSourceId, reversed.ReversesSourceVersion, reversed.EconomicDay));
        Assert.Equal((payment.RecordedBy, payment.PreparedBy == payment.RecordedBy ? null : payment.PreparedBy, "SENTETIK-reversal-preparer",
            "SENTETIK-approver"), (reversed.ReversesRecordedBy, reversed.ReversesPreparedBy, reversed.PreparedBy, reversed.RecordedBy));
        Assert.Null(recorded.PreparedBy);
    }

    [Fact]
    public void A_source_that_is_not_its_own_recorded_fact_cannot_stage_an_event()
    {
        using var db = Database();
        var (source, moneyEvent) = Receipt(SettingsCurrencyIdentitiesV1.TurkishLira, TreasuryKinds.Bank);
        moneyEvent.Kind = MoneyEventKinds.CustomerInstrumentCollected;
        Assert.Throws<InvalidOperationException>(() => FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent));
        moneyEvent.Kind = MoneyEventKinds.ManualBankReceiptRecorded;
        source.Stage = ReceiptStages.Draft;
        Assert.Throws<InvalidOperationException>(() => FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, source, moneyEvent));
        source.Stage = ReceiptStages.Recorded;
        Assert.Throws<InvalidOperationException>(() =>
            FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context with { ActorId = "SENTETIK-other" }, source, moneyEvent));
        Assert.Throws<InvalidOperationException>(() =>
            FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context with { CompanyId = Guid.NewGuid() }, source, moneyEvent));
        var payment = Payment();
        payment.Status = ManualBankPaymentStatuses.Approved;
        Assert.Throws<InvalidOperationException>(() => FinancePartyMovementOutboxV1.PaymentRecorded(db, Context, payment,
            new OutgoingMoneyEventRow { PaymentId = payment.Id, TreasuryKind = TreasuryKinds.Bank }));
        Assert.Empty(db.OutboxMessages.Local);
    }

    [Fact]
    public void Customer_instrument_steps_publish_one_event_per_version_and_only_a_collection_names_a_bank()
    {
        using var db = Database();
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.InPortfolio, PartyId = Party, CompanyAccountId = Account,
            SerialNumber = "SENTETIK-0001", Drawer = "SENTETIK", DueOn = Day.AddDays(30), ReceivedOn = Day, CurrencyId = Usd,
            AmountText = "100.00", ProfileId = "SENTETIK-cheque-profile", ProfileVersion = "2", StatusChangedOn = Day,
            ReceivedBy = Context.ActorId, UpdatedBy = Context.ActorId,
        };
        FinancePartyMovementOutboxV1.CustomerInstrumentMoved(db, Context, instrument, Step(instrument, null, null, null));
        instrument.Status = (int)CustomerInstrumentStatus.Collected;
        instrument.Version = 2;
        var collection = Guid.NewGuid();
        FinancePartyMovementOutboxV1.CustomerInstrumentMoved(db, Context, instrument,
            Step(instrument, (int)CustomerInstrumentStatus.InPortfolio, Treasury, collection));

        var rows = db.OutboxMessages.Local.OrderBy(x => x.AggregateVersion).ToArray();
        Assert.Equal(new[] { 1L, 2L }, rows.Select(x => x.AggregateVersion));
        Assert.All(rows, row => Assert.Equal((FinancePartyMovementEventsV1.CustomerInstrumentMoved, instrument.Id),
            (row.EventType, row.AggregateId)));
        var received = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(rows[0].PayloadJson, Json)!;
        var collected = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(rows[1].PayloadJson, Json)!;
        Assert.Null(received.Treasury);
        Assert.Equal(new ProfileReference("SENTETIK-cheque-profile", "2"), received.Profile);
        Assert.Equal((null, "InPortfolio", "Cheque"), (received.Instrument!.FromStatus, received.Instrument.ToStatus,
            received.Instrument.Kind));
        Assert.Equal(new FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1.Bank, Treasury), collected.Treasury);
        Assert.Equal(("InPortfolio", "Collected", collection), (collected.Instrument!.FromStatus, collected.Instrument.ToStatus,
            collected.Instrument.CollectionSourceId));
        Assert.Equal(FinancePartyMovementTlStateV1.Pending, collected.TlEquivalent.State);
        // A step that is not the instrument's latest version cannot be published.
        Assert.Throws<InvalidOperationException>(() => FinancePartyMovementOutboxV1.CustomerInstrumentMoved(db, Context,
            instrument, Step(instrument, null, null, null)));
    }

    [Fact]
    public void Given_instrument_payment_names_its_bank_and_an_offset_names_its_items_without_treasury_or_profile()
    {
        using var db = Database();
        var bank = Guid.NewGuid();
        var given = new GivenInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = (int)GivenInstrumentKind.Cheque,
            Status = (int)GivenInstrumentStatus.Paid, PartyId = Party, CompanyAccountId = Account, BankAccountId = bank,
            SerialNumber = "SENTETIK-G1", DueOn = Day, IssuedOn = Day.AddDays(-10), CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
            AmountText = "75.50", ProfileId = "SENTETIK-given-profile", ProfileVersion = "1", StatusChangedOn = Day,
            IssuedBy = Context.ActorId,
        };
        FinancePartyMovementOutboxV1.GivenInstrumentMoved(db, Context, given, new GivenInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = given.Id, Version = 2, FromStatus = (int)GivenInstrumentStatus.Issued,
            ToStatus = (int)GivenInstrumentStatus.Paid, PartyId = Party, CompanyAccountId = Account, BankAccountId = bank,
            CurrencyId = given.CurrencyId, AmountText = "75.50", OccurredOn = Day, RecordedBy = Context.ActorId,
            RecordedAtUtc = RecordedAt, CorrelationId = Context.CorrelationId,
        });
        var offset = new FinancePartyOffsetRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PartyId = Party, CompanyAccountId = Account, CurrencyId = Usd,
            ReceivableOpenItemId = Guid.NewGuid(), PayableOpenItemId = Guid.NewGuid(), AmountText = "40.00", OccurredOn = Day,
            Reason = "SENTETIK mahsup", Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-maker",
            ProposedAtUtc = RecordedAt, DecidedBy = Context.ActorId, DecidedAtUtc = RecordedAt, Version = 2,
        };
        var facts = new[] { Guid.NewGuid(), Guid.NewGuid() };
        FinancePartyMovementOutboxV1.OffsetApproved(db, Context, offset, facts);
        var reversal = new FinancePartyOffsetReversalRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, OffsetId = offset.Id, OccurredOn = Day.AddDays(1), Reason = "SENTETIK geri",
            Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-maker", ProposedAtUtc = RecordedAt,
            DecidedBy = Context.ActorId, DecidedAtUtc = RecordedAt.AddDays(1), Version = 2,
        };
        FinancePartyMovementOutboxV1.OffsetReversalApproved(db, Context, reversal, offset, []);

        var events = db.OutboxMessages.Local.ToDictionary(x => x.EventType,
            x => JsonSerializer.Deserialize<FinancePartyMovementEventV1>(x.PayloadJson, Json)!);
        var paid = events[FinancePartyMovementEventsV1.GivenInstrumentMoved];
        Assert.Equal(new FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1.Bank, bank), paid.Treasury);
        Assert.Equal(new FinancePartyMovementTlEquivalentV1(FinancePartyMovementTlStateV1.NotApplicable, "75.50"), paid.TlEquivalent);
        Assert.Equal(("Issued", "Paid"), (paid.Instrument!.FromStatus, paid.Instrument.ToStatus));
        var reversedOffset = events[FinancePartyMovementEventsV1.PartyOffsetReversalApproved];
        Assert.Equal((Context.ActorId, "SENTETIK-maker", "SENTETIK-maker", Context.ActorId),
            (reversedOffset.ReversesRecordedBy, reversedOffset.ReversesPreparedBy, reversedOffset.PreparedBy, reversedOffset.RecordedBy));
        var approved = events[FinancePartyMovementEventsV1.PartyOffsetApproved];
        Assert.Null(approved.Treasury);
        Assert.Null(approved.Profile);
        Assert.Equal(facts, approved.Offset!.RealizedExchangeDifferenceIds);
        Assert.Equal((offset.ReceivableOpenItemId, offset.PayableOpenItemId),
            (approved.Offset.ReceivableOpenItemId, approved.Offset.PayableOpenItemId));
        var reversed = events[FinancePartyMovementEventsV1.PartyOffsetReversalApproved];
        Assert.Equal((offset.Id, "2", Day.AddDays(1)), (reversed.ReversesSourceId, reversed.ReversesSourceVersion, reversed.EconomicDay));
        // The proposer cannot be the approver of what is published.
        offset.DecidedBy = "SENTETIK-maker";
        Assert.Throws<InvalidOperationException>(() =>
            FinancePartyMovementOutboxV1.OffsetApproved(db, Context with { ActorId = "SENTETIK-maker" }, offset, facts));
    }

    private static CustomerInstrumentMovementRow Step(CustomerInstrumentRow row, int? from, Guid? treasury, Guid? collection) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = row.Id, Version = from is null ? 1 : row.Version, FromStatus = from,
        ToStatus = from is null ? (int)CustomerInstrumentStatus.InPortfolio : row.Status, OccurredOn = Day,
        TreasuryAccountId = treasury, CollectionSourceId = collection, RecordedBy = Context.ActorId, RecordedAtUtc = RecordedAt,
        CorrelationId = Context.CorrelationId,
    };

    private static (ReceiptDraftRow Source, MoneyEventRow Event) Receipt(Guid currency, int treasuryKind)
    {
        var source = new ReceiptDraftRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, PartyId = Party, CompanyAccountId = Account,
            TreasuryAccountId = Treasury, CurrencyId = currency, AmountText = "1000.00", ProfileId = "SENTETIK-profile",
            ProfileVersion = "4", OccurredOn = Day, Stage = ReceiptStages.Recorded, RecordedAtUtc = RecordedAt,
            RecordedBy = Context.ActorId, CreatedBy = Context.ActorId, UpdatedBy = Context.ActorId, TreasuryKind = treasuryKind,
        };
        var moneyEvent = new MoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = source.Id, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
            PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Treasury, CurrencyId = currency,
            AmountText = "1000.00", ProfileId = "SENTETIK-profile", ProfileVersion = "4", OccurredOn = Day,
            RecordedAtUtc = RecordedAt, RecordedBy = Context.ActorId, CorrelationId = Context.CorrelationId,
            TreasuryKind = treasuryKind,
        };
        return (source, moneyEvent);
    }

    private static ManualBankPaymentRow Payment() => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Version = 3, Status = ManualBankPaymentStatuses.Recorded,
        RecordedAtUtc = RecordedAt, RecordedBy = Context.ActorId,
    };

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
