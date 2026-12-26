using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-e3 (SINAN-CEVAP 7655514554 item 1; reviews A/B v2) without SQL Server: the save step that settles or re-opens the opening
/// instrument linked to a KarsiliksizEvrak item. SQL Server's own checks are proven by the relational tests. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceDishonouredInstrumentLinkTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Currency = Guid.Parse("88888888-8888-4888-8888-888888888888");

    [Fact]
    public async Task A_full_collection_settles_the_linked_instrument_once_with_a_movement_and_an_audit_under_the_saves_correlation()
    {
        var database = $"ke-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedAsync(database);
        var collector = new AuditEventCollector();
        await using (var db = Context(database, collector))
        {
            var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
            item.OutstandingAmountText = "0";
            item.Status = FinanceOpenItemStatuses.Closed;
            item.Version = 2;
            db.Commands.Add(Command("SENTETIK-corr-1"));
            await FinanceDishonouredInstrumentLink.SyncAsync(db, collector, CancellationToken.None);
            var instrument = db.CustomerInstruments.Local.Single(row => row.Id == instrumentId);
            Assert.Equal(((int)CustomerInstrumentStatus.DishonouredSettled, 2L), (instrument.Status, instrument.Version));
            var movement = Assert.Single(db.CustomerInstrumentMovements.Local);
            Assert.Equal((4, 10, 2L, "SENTETIK-corr-1"), (movement.FromStatus, movement.ToStatus, movement.Version, movement.CorrelationId));

            // Idempotent: the same save step again takes no second step.
            await FinanceDishonouredInstrumentLink.SyncAsync(db, collector, CancellationToken.None);
            Assert.Single(db.CustomerInstrumentMovements.Local);
        }
    }

    [Fact]
    public async Task A_covering_portfolio_cheque_lowers_only_the_risk_the_settlement_step_still_follows_the_item_alone()
    {
        // SINAN-CEVAP 7708109041: a portfolio cheque of the same customer takes the linked cheque's documentary amount to 0, yet
        // the cheque steps to 10 only when its item is fully collected — not before, not because of the pool.
        var database = $"ke-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedAsync(database);
        await using (var seed = Context(database, null))
        {
            var cheque = await seed.CustomerInstruments.AsNoTracking().SingleAsync(row => row.Id == instrumentId);
            seed.CustomerInstruments.Add(new CustomerInstrumentRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = 1, Status = (int)CustomerInstrumentStatus.InPortfolio,
                PartyId = cheque.PartyId, CompanyAccountId = cheque.CompanyAccountId, SerialNumber = "SENTETIK-PORTFOY-1",
                Drawer = "SENTETIK", BankName = "SENTETIK BANKA", DueOn = new DateOnly(2027, 1, 20), ReceivedOn = new DateOnly(2026, 12, 1),
                CurrencyId = Currency, AmountText = "900", ProfileId = "SENTETIK", ProfileVersion = "1",
                StatusChangedOn = new DateOnly(2026, 12, 1), ReceivedBy = "SENTETIK", ReceivedAtUtc = DateTimeOffset.UtcNow,
                UpdatedBy = "SENTETIK", UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync();
        }

        await using (var db = Context(database, null))
        {
            var counted = await FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync(db, Company, null,
                (await db.CustomerInstruments.AsNoTracking().SingleAsync(row => row.Id == instrumentId)).CompanyAccountId,
                CancellationToken.None);
            Assert.True(Assert.Single(counted!, row => row.Id == instrumentId).Amount.IsZero);

            var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
            item.OutstandingAmountText = "300";
            item.Version = 2;
            await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
            Assert.Empty(db.CustomerInstrumentMovements.Local);
            item.OutstandingAmountText = "0";
            await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
            Assert.Equal((4, 10), (Assert.Single(db.CustomerInstrumentMovements.Local).FromStatus,
                Assert.Single(db.CustomerInstrumentMovements.Local).ToStatus));
        }
    }

    [Fact]
    public async Task The_linked_instrument_changing_in_the_same_save_as_its_item_is_refused_not_skipped()
    {
        // Review B v2 P3-2: fail closed.
        var database = $"ke-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedAsync(database);
        await using var db = Context(database, null);
        var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
        var instrument = await db.CustomerInstruments.SingleAsync(row => row.Id == instrumentId);
        instrument.Description = "SENTETIK aynı kayıtta değişti";
        item.OutstandingAmountText = "0";
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None));
    }

    [Theory]
    [InlineData("900", null, "900")]
    [InlineData("900", "300", "600")]
    [InlineData("900", "900", "0")]
    [InlineData("50", "80", "0")]
    public void The_remaining_documentary_amount_is_the_face_value_less_the_collected_part_never_below_zero(string amount,
        string? collected, string remaining)
    {
        Assert.True(FinanceDishonouredInstrumentLink.TryRemaining(amount, collected, out var value));
        Assert.True(FinanceExactDecimalText.Equal(remaining, value.Text));
        Assert.False(FinanceDishonouredInstrumentLink.TryRemaining("900", "x", out _));
    }

    [Fact]
    public async Task A_full_collection_of_a_reopened_opening_receivable_settles_its_bounced_instrument_and_a_release_steps_it_back()
    {
        // P2-e3c (SINAN-CEVAP 7696971544 item 1): the instrument was in the portfolio at the opening (its receivable closed there)
        // and bounced live; its re-opened receivable item names it (SourceId).
        var database = $"reopen-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedReopenedAsync(database, CustomerInstrumentStatus.Bounced);
        var collector = new RecordingCollector();
        await using (var db = Context(database, collector))
        {
            var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
            item.OutstandingAmountText = "0";
            item.Status = FinanceOpenItemStatuses.Closed;
            item.Version = 2;
            db.Commands.Add(Command("SENTETIK-corr-2"));
            await FinanceDishonouredInstrumentLink.SyncAsync(db, collector, CancellationToken.None);
            var instrument = db.CustomerInstruments.Local.Single(row => row.Id == instrumentId);
            Assert.Equal(((int)CustomerInstrumentStatus.DishonouredSettled, 3L), (instrument.Status, instrument.Version));
            var movement = Assert.Single(db.CustomerInstrumentMovements.Local);
            Assert.Equal((4, 10, 3L, "SENTETIK-corr-2"), (movement.FromStatus, movement.ToStatus, movement.Version, movement.CorrelationId));
            Assert.True(db.IsAuthorizedDishonouredStep(instrumentId, 3, (int)CustomerInstrumentStatus.DishonouredSettled));
            await db.SaveChangesAsync();
        }

        Assert.Contains(collector.Events, audit => audit.EventType == FinanceDishonouredInstrumentLink.SettledEventType
            && audit.EntityId == instrumentId.ToString("D"));

        // A release raises the outstanding: back to the status its settlement movement left (4), never its opening status (1).
        await using (var db = Context(database, collector))
        {
            var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
            item.OutstandingAmountText = "60";
            item.Status = FinanceOpenItemStatuses.Open;
            item.Version = 3;
            await FinanceDishonouredInstrumentLink.SyncAsync(db, collector, CancellationToken.None);
            var instrument = db.CustomerInstruments.Local.Single(row => row.Id == instrumentId);
            Assert.Equal(((int)CustomerInstrumentStatus.Bounced, 4L), (instrument.Status, instrument.Version));
            var back = Assert.Single(db.CustomerInstrumentMovements.Local);
            Assert.Equal((10, 4), (back.FromStatus, back.ToStatus));
        }
    }

    [Fact]
    public async Task A_reopened_receivable_of_an_instrument_returned_to_the_customer_takes_no_step()
    {
        var database = $"reopen-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedReopenedAsync(database, CustomerInstrumentStatus.ReturnedToCustomer);
        await using var db = Context(database, null);
        var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
        item.OutstandingAmountText = "0";
        await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
        Assert.Empty(db.CustomerInstrumentMovements.Local);
        Assert.Equal((int)CustomerInstrumentStatus.ReturnedToCustomer,
            (await db.CustomerInstruments.AsNoTracking().SingleAsync(row => row.Id == instrumentId)).Status);
    }

    [Fact]
    public async Task A_settled_reopened_instrument_whose_settlement_movement_cannot_be_read_is_refused_not_guessed()
    {
        var database = $"reopen-link-{Guid.NewGuid():N}";
        var (itemId, _) = await SeedReopenedAsync(database, CustomerInstrumentStatus.DishonouredSettled, settlementMovement: false);
        await using var db = Context(database, null);
        var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
        item.OutstandingAmountText = "10";
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None));
    }

    [Theory]
    [InlineData(1, 4, true)]
    [InlineData(2, 4, true)]
    [InlineData(7, 4, true)]
    [InlineData(4, 4, true)]
    [InlineData(5, 5, true)]
    [InlineData(null, 4, false)]
    [InlineData(1, 6, false)]
    [InlineData(1, 1, false)]
    [InlineData(1, 10, false)]
    public void Only_a_bounced_or_protested_instrument_with_an_opening_link_reads_a_linked_item(int? openingStatus, int status,
        bool linkable) => Assert.Equal(linkable, FinanceDishonouredInstrumentLink.IsLinkable(openingStatus, status));

    [Theory]
    [InlineData("100", "100", "100", "0")]
    [InlineData("100", "70", "70", "0")]
    [InlineData("60", "80", "60", "20")]
    [InlineData("50", "20", "20", "0")]
    [InlineData("50", "0", "0", "0")]
    public void An_unlinked_dishonoured_amount_is_capped_by_what_is_left_of_the_open_receivable_pool(string amount, string pool,
        string capped, string left)
    {
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(pool, out var available));
        Assert.True(FinanceDishonouredInstrumentLink.TryCapped(amount, available, out var value, out var rest));
        Assert.True(FinanceExactDecimalText.Equal(capped, value.Text));
        Assert.True(FinanceExactDecimalText.Equal(left, rest.Text));
        Assert.True(FinanceDishonouredInstrumentLink.TryCapped("10", default, out var none, out _));
        Assert.True(none.IsZero);
        Assert.False(FinanceDishonouredInstrumentLink.TryCapped("x", available, out _, out _));
    }

    [Fact]
    public async Task A_pending_cash_allocation_closing_the_linked_item_takes_no_step_and_collects_nothing()
    {
        // 2A v3.1: the allocation of a cash receipt not yet approved (FNS-D207) is added in the same save that
        // takes the item to zero; the cheque stays bounced and nothing is collected on it.
        var database = $"ke-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedAsync(database);
        var receiptId = await SeedCashReceiptAsync(database, ReceiptApprovalStatusesPending, approvedAtUtc: null);
        await using (var db = Context(database, null))
        {
            var item = await db.OpenItems.SingleAsync(row => row.Id == itemId);
            item.OutstandingAmountText = "0";
            item.Status = FinanceOpenItemStatuses.Closed;
            item.Version = 2;
            db.Allocations.Add(Allocation(receiptId, itemId, new DateOnly(2026, 12, 6)));
            db.Commands.Add(Command("SENTETIK-corr-pending"));
            await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
            Assert.Empty(db.CustomerInstrumentMovements.Local);
            Assert.DoesNotContain(db.CustomerInstruments.Local, row => row.Id == instrumentId && row.Status != 4);
        }

        // Stored: the item at zero with the pending allocation. The collected figure keeps the cheque's whole 900.
        var stored = $"ke-link-{Guid.NewGuid():N}";
        var (storedItem, storedInstrument) = await SeedAsync(stored, outstanding: "0");
        var storedReceipt = await SeedCashReceiptAsync(stored, ReceiptApprovalStatusesPending, approvedAtUtc: null);
        await StoreClosingAllocationAsync(stored, storedItem, storedReceipt, new DateOnly(2026, 12, 6));
        await using var read = Context(stored, null);
        Assert.Equal("0", (await FinanceDishonouredInstrumentLink.CollectedAsync(read, [storedInstrument], CancellationToken.None))![storedInstrument]);
        Assert.Equal("0", (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(read, [storedInstrument], new DateOnly(2027, 1, 1),
            CancellationToken.None))![storedInstrument]);
    }

    [Fact]
    public async Task The_cash_approval_settles_the_linked_instrument_once_on_the_approval_day_and_the_dated_read_waits_for_it()
    {
        var database = $"ke-link-{Guid.NewGuid():N}";
        var (itemId, instrumentId) = await SeedAsync(database, outstanding: "0");
        var receiptId = await SeedCashReceiptAsync(database, ReceiptApprovalStatusesPending, approvedAtUtc: null);
        await StoreClosingAllocationAsync(database, itemId, receiptId, new DateOnly(2026, 12, 6));
        var approvedAt = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
        await using (var db = Context(database, null))
        {
            var receipt = await db.ReceiptDrafts.SingleAsync(row => row.Id == receiptId);
            receipt.ApprovalStatus = 2;
            receipt.ApprovedBy = "SENTETIK-onaylayan";
            receipt.ApprovedAtUtc = approvedAt;
            receipt.Version++;
            db.Commands.Add(Command("SENTETIK-corr-approve"));
            await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
            var instrument = db.CustomerInstruments.Local.Single(row => row.Id == instrumentId);
            Assert.Equal(((int)CustomerInstrumentStatus.DishonouredSettled, 2L), (instrument.Status, instrument.Version));
            var movement = Assert.Single(db.CustomerInstrumentMovements.Local);
            Assert.Equal((4, 10, new DateOnly(2026, 12, 9), "SENTETIK-onaylayan", "SENTETIK-corr-approve"),
                (movement.FromStatus, movement.ToStatus, movement.OccurredOn, movement.RecordedBy, movement.CorrelationId));
            await FinanceDishonouredInstrumentLink.SyncAsync(db, null, CancellationToken.None);
            Assert.Single(db.CustomerInstrumentMovements.Local);
        }

        // Approved and stored: collected 900 today; dated, only from the approval's day (the allocation's own day is earlier).
        var approved = $"ke-link-{Guid.NewGuid():N}";
        var (approvedItem, approvedInstrument) = await SeedAsync(approved, outstanding: "0");
        var approvedReceipt = await SeedCashReceiptAsync(approved, 2, approvedAt);
        await StoreClosingAllocationAsync(approved, approvedItem, approvedReceipt, new DateOnly(2026, 12, 6));
        await using var read = Context(approved, null);
        Assert.Equal("900", (await FinanceDishonouredInstrumentLink.CollectedAsync(read, [approvedInstrument], CancellationToken.None))![approvedInstrument]);
        Assert.Equal("0", (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(read, [approvedInstrument], new DateOnly(2026, 12, 8),
            CancellationToken.None))![approvedInstrument]);
        Assert.Equal("900", (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(read, [approvedInstrument], new DateOnly(2026, 12, 9),
            CancellationToken.None))![approvedInstrument]);
    }

    private const int ReceiptApprovalStatusesPending = 1;

    private static async Task<Guid> SeedCashReceiptAsync(string database, int approvalStatus, DateTimeOffset? approvedAtUtc)
    {
        await using var db = Context(database, null);
        var item = await db.OpenItems.FirstAsync();
        var now = DateTimeOffset.UtcNow;
        var receipt = new ReceiptDraftRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, PartyId = item.PartyId, CompanyAccountId = item.CompanyAccountId,
            TreasuryAccountId = Guid.NewGuid(), CurrencyId = Currency, AmountText = "900", ProfileId = "SENTETIK", ProfileVersion = "1",
            OccurredOn = new DateOnly(2026, 12, 6), CreatedAtUtc = now, CreatedBy = "SENTETIK-kaydeden", UpdatedAtUtc = now,
            UpdatedBy = "SENTETIK-kaydeden", Stage = 1, RecordedAtUtc = now, RecordedBy = "SENTETIK-kaydeden", TreasuryKind = 1,
            ApprovalStatus = approvalStatus, ApprovedBy = approvedAtUtc is null ? null : "SENTETIK-onaylayan", ApprovedAtUtc = approvedAtUtc,
        };
        db.ReceiptDrafts.Add(receipt);
        await db.SaveChangesAsync();
        return receipt.Id;
    }

    /// <summary>The item's one active allocation, stored as it stands after the allocation's save.</summary>
    private static async Task StoreClosingAllocationAsync(string database, Guid itemId, Guid receiptId, DateOnly economicDate)
    {
        await using var db = Context(database, null);
        db.Allocations.Add(Allocation(receiptId, itemId, economicDate));
        await db.SaveChangesAsync();
    }

    private static FinanceAllocationRow Allocation(Guid receiptId, Guid itemId, DateOnly economicDate) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptId, OpenItemId = itemId, CurrencyId = Currency, AmountText = "900",
        Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = DateTimeOffset.UtcNow,
        EconomicDate = economicDate,
    };

    private static async Task<(Guid ItemId, Guid InstrumentId)> SeedReopenedAsync(string database, CustomerInstrumentStatus status,
        bool settlementMovement = true)
    {
        await using var db = Context(database, null);
        var now = DateTimeOffset.UtcNow;
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = 1, Status = (int)status,
            OpeningStatus = (int)CustomerInstrumentStatus.InPortfolio, OpeningOn = new DateOnly(2026, 9, 1), PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(), SerialNumber = "SENTETIK-AC-1", Drawer = "SENTETIK", BankName = "SENTETIK BANKA",
            DueOn = new DateOnly(2026, 10, 20), ReceivedOn = new DateOnly(2026, 8, 1), CurrencyId = Currency, AmountText = "100",
            ProfileId = "SENTETIK", ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 10, 20), ReceivedBy = "SENTETIK",
            ReceivedAtUtc = now, UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
        };
        if (status == CustomerInstrumentStatus.DishonouredSettled && settlementMovement)
        {
            db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id, Version = 2, FromStatus = 4, ToStatus = 10,
                OccurredOn = new DateOnly(2026, 10, 20), RecordedBy = "SENTETIK", RecordedAtUtc = now, CorrelationId = "SENTETIK",
            });
        }

        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = instrument.Id, SourceLineId = Guid.NewGuid(),
            SourceVersion = "v1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "v1", SourceBatchChecksum = new string('e', 64),
            PartyId = instrument.PartyId, CompanyAccountId = instrument.CompanyAccountId, CurrencyId = Currency, OriginalAmountText = "100",
            OutstandingAmountText = status == CustomerInstrumentStatus.DishonouredSettled ? "0" : "100",
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now,
            UpdatedBy = "SENTETIK-tahsilat", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(instrument);
        db.OpenItems.Add(item);
        await db.SaveChangesAsync();
        return (item.Id, instrument.Id);
    }

    private static FinanceCommandRow Command(string correlation) => new()
    {
        CompanyId = Company, CommandName = "finance.allocation.create", IdempotencyKeyHash = new string('a', 64), ActorId = "SENTETIK",
        PayloadHash = new string('b', 64), ResultJson = "{}", CorrelationId = correlation, RecordedAtUtc = DateTimeOffset.UtcNow,
    };

    private static async Task<(Guid ItemId, Guid InstrumentId)> SeedAsync(string database, string outstanding = "900")
    {
        await using var db = Context(database, null);
        var now = DateTimeOffset.UtcNow;
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = 1, Status = (int)CustomerInstrumentStatus.Bounced,
            OpeningStatus = (int)CustomerInstrumentStatus.Bounced, OpeningOn = new DateOnly(2026, 11, 30), PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(), SerialNumber = "SENTETIK-KE-1", Drawer = "SENTETIK", BankName = "SENTETIK BANKA",
            DueOn = new DateOnly(2026, 10, 20), ReceivedOn = new DateOnly(2026, 9, 1), CurrencyId = Currency, AmountText = "900",
            ProfileId = "SENTETIK", ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 11, 30), ReceivedBy = "SENTETIK",
            ReceivedAtUtc = now, UpdatedBy = "SENTETIK", UpdatedAtUtc = now,
        };
        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "v1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "v1", SourceBatchChecksum = new string('e', 64),
            PartyId = instrument.PartyId, CompanyAccountId = instrument.CompanyAccountId, CurrencyId = Currency, OriginalAmountText = "900",
            OutstandingAmountText = outstanding, Status = outstanding == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open,
            Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now,
            UpdatedBy = "SENTETIK-tahsilat", UpdatedAtUtc = now,
        };
        db.CustomerInstruments.Add(instrument);
        db.OpenItems.Add(item);
        db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
        {
            CompanyId = Company, BatchId = Guid.NewGuid(), LineNumber = 2, SourceSystem = "MIKRO", SourceId = "KE-1",
            PartyCodeAsWritten = "CAR-SNT", PartyCode = "CAR-SNT", LegalName = "SENTETIK", PartyId = instrument.PartyId,
            CompanyAccountId = instrument.CompanyAccountId, ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument,
            OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable, DocumentNumber = "SENTETIK-KE-1",
            DocumentDate = new DateOnly(2026, 9, 1), DueOn = new DateOnly(2026, 10, 20), CurrencyId = Currency, CurrencyCode = "TRY",
            OriginalAmountText = "900", OutstandingAmountText = "900", OpenItemId = item.Id, LinkedInstrumentId = instrument.Id,
        });
        await db.SaveChangesAsync();
        return (item.Id, instrument.Id);
    }

    private sealed class RecordingCollector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];

        public void Enqueue(AuditEventDraft auditEvent) => Events.Add(auditEvent);
    }

    private static FinanceDbContext Context(string database, IAuditEventCollector? collector)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company,
            collector);
    }
}
