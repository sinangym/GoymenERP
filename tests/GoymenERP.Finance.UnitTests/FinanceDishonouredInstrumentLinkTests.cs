using GoymenERP.BuildingBlocks.Multitenancy;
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

    private static FinanceCommandRow Command(string correlation) => new()
    {
        CompanyId = Company, CommandName = "finance.allocation.create", IdempotencyKeyHash = new string('a', 64), ActorId = "SENTETIK",
        PayloadHash = new string('b', 64), ResultJson = "{}", CorrelationId = correlation, RecordedAtUtc = DateTimeOffset.UtcNow,
    };

    private static async Task<(Guid ItemId, Guid InstrumentId)> SeedAsync(string database)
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
            OutstandingAmountText = "900", Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = now,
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

    private static FinanceDbContext Context(string database, AuditEventCollector? collector)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company,
            collector);
    }
}
