using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceAllocationServicePriorityTests
{
    [Theory]
    [InlineData(false, false)][InlineData(true, false)]
    [InlineData(false, true)][InlineData(true, true)]
    public async Task Native_create_and_release_retain_separate_immutable_economic_dates_and_original_replay_without_inventing_legacy_dates(bool payment, bool unknown)
    {
        var companyId = Guid.NewGuid(); var company = new CompanyContext(); company.Set(companyId);
        var actor = new SyntheticUser(companyId); var context = new FinanceContext(companyId, actor.UserId, "SENTETIK-economic-date", null);
        var party = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid(); var sourceId = Guid.NewGuid();
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var item = new FinanceOpenItemRow { Id = Guid.NewGuid(), CompanyId = companyId, PartyId = party, CompanyAccountId = account,
            CurrencyId = currency, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
            SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
            SourceKind = payment ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            Direction = payment ? FinanceOpenItemDirectionCodes.Payable : FinanceOpenItemDirectionCodes.Receivable,
            OriginalAmountText = "100.00", OutstandingAmountText = "100.00", Status = FinanceOpenItemStatuses.Open, Version = 1,
            EconomicDate = new(2026, 11, 1), CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch };
        db.OpenItems.Add(item);
        if (payment)
        {
            db.ManualBankPayments.Add(new ManualBankPaymentRow { Id = sourceId, CompanyId = companyId, PartyId = party, CompanyAccountId = account,
                TreasuryAccountId = Guid.NewGuid(), CurrencyId = currency, AmountText = "100.00", Status = ManualBankPaymentStatuses.Recorded,
                Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = new(2100, 1, 1),
                PreparedBy = actor.UserId, PreparedAtUtc = DateTimeOffset.UnixEpoch, RecordedBy = actor.UserId, RecordedAtUtc = DateTimeOffset.UnixEpoch });
            db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow { Id = Guid.NewGuid(), CompanyId = companyId, PaymentId = sourceId,
                PartyId = party, CompanyAccountId = account, CurrencyId = currency, AmountText = "100.00", ProfileId = "SENTETIK", ProfileVersion = "1",
                OccurredOn = new(2100, 1, 1), RecordedAtUtc = DateTimeOffset.UnixEpoch, RecordedBy = actor.UserId, CorrelationId = context.CorrelationId });
        }
        else db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = sourceId, CompanyId = companyId, PartyId = party, CompanyAccountId = account,
            TreasuryAccountId = Guid.NewGuid(), CurrencyId = currency, AmountText = "100.00", Stage = ReceiptStages.Recorded, Version = 3,
            ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = new(2100, 1, 1), CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var collector = new Collector(); var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
        var receiptService = new FinanceAllocationService(db, company, actor, new AllowAll(), collector, envelope, TimeProvider.System);
        var paymentService = new FinancePaymentAllocationService(db, company, actor, new AllowAll(), collector, envelope, TimeProvider.System);
        var allocationId = Guid.NewGuid(); DateOnly? date = unknown ? null : new(2026, 11, 30); DateOnly? releaseDate = unknown ? null : new(2026, 12, 5);
        var first = await Create(date); Assert.Equal(CommandOutcome.Succeeded, first.Outcome); Assert.Equal(date, first.Date); Assert.Null(first.ReleaseDate);
        var retainedCommand = await db.Commands.AsNoTracking().SingleAsync();
        var replay = await Create(date); Assert.True(replay.Replay); Assert.Equal(first.Correlation, replay.Correlation);
        Assert.Equal(CommandOutcome.IdempotencyConflict, (await Create(new(2026, 12, 1))).Outcome);
        var releaseRequest = new ReleaseFinanceAllocationRequest(allocationId, "1", "2", "SENTETIK release", releaseDate);
        var released = await Release(releaseRequest); Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        Assert.Equal(date, released.Date); Assert.Equal(releaseDate, released.ReleaseDate);
        var releaseReplay = await Release(releaseRequest); Assert.True(releaseReplay.Replay);
        Assert.Equal(CommandOutcome.IdempotencyConflict, (await Release(releaseRequest with { EconomicDate = new(2026, 12, 6) })).Outcome);
        var originalReplay = await Create(date); Assert.True(originalReplay.Replay); Assert.Null(originalReplay.ReleaseDate);
        Assert.Equal(retainedCommand.ResultJson, (await db.Commands.AsNoTracking().SingleAsync(row => row.IdempotencyKeyHash == retainedCommand.IdempotencyKeyHash)).ResultJson);
        Assert.Equal(2, await db.Commands.CountAsync()); Assert.Equal(2, collector.Events.Count);
        var reader = new FinanceOpenItemReadService(db, company, actor, new AllowAll());
        foreach (var (asOf, expected) in new[] { (new DateOnly(2026, 11, 29), "100.00"), (new DateOnly(2026, 11, 30), "75.00"), (new DateOnly(2026, 12, 5), "100.00") })
        {
            var read = await reader.ListAsOfAuthorizedAsync(context, asOf,
                payment ? FinanceOpenItemDirectionV1.Payable : FinanceOpenItemDirectionV1.Receivable, new(null), default);
            Assert.Equal(unknown ? ReadOutcome.Unavailable : ReadOutcome.Found, read.Outcome);
            if (!unknown) Assert.Equal(expected, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
        db.ChangeTracker.Clear();
        if (payment) { var row = await db.PaymentAllocations.SingleAsync(); row.EconomicDate = new(2026, 11, 29); }
        else { var row = await db.Allocations.SingleAsync(); row.EconomicDate = new(2026, 11, 29); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        if (payment) { var row = await db.PaymentAllocations.SingleAsync(); row.ReleaseEconomicDate = new(2026, 12, 6); }
        else { var row = await db.Allocations.SingleAsync(); row.ReleaseEconomicDate = new(2026, 12, 6); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        async Task<(CommandOutcome Outcome, bool Replay, string Correlation, DateOnly? Date, DateOnly? ReleaseDate)> Create(DateOnly? supplied)
        {
            if (payment) { var result = await paymentService.CreateAsync(context, new("date-create"),
                new(allocationId, sourceId, "3", item.Id, "1", "25.00", "SENTETIK", EconomicDate: supplied), default);
                return (result.Outcome, result.IsReplay, result.OriginalCorrelationId, result.Resource?.EconomicDate, result.Resource?.ReleaseEconomicDate); }
            else { var result = await receiptService.CreateAsync(context, new("date-create"),
                new(allocationId, sourceId, "3", item.Id, "1", "25.00", "SENTETIK", EconomicDate: supplied), default);
                return (result.Outcome, result.IsReplay, result.OriginalCorrelationId, result.Resource?.EconomicDate, result.Resource?.ReleaseEconomicDate); }
        }
        async Task<(CommandOutcome Outcome, bool Replay, DateOnly? Date, DateOnly? ReleaseDate)> Release(ReleaseFinanceAllocationRequest request)
        {
            if (payment) { var result = await paymentService.ReleaseAsync(context, new("date-release"), request, default);
                return (result.Outcome, result.IsReplay, result.Resource?.EconomicDate, result.Resource?.ReleaseEconomicDate); }
            else { var result = await receiptService.ReleaseAsync(context, new("date-release"), request, default);
                return (result.Outcome, result.IsReplay, result.Resource?.EconomicDate, result.Resource?.ReleaseEconomicDate); }
        }
    }
}
