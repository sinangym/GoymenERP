using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceAllocationServicePriorityTests
{
    /// <summary>
    /// #1292 review B v2 P3-2: the receipt writer refuses an allocation id an endorsement allocation already holds (the
    /// endorsement writer refuses receipt and payment ids in turn), as a recorded terminal refusal with no business change.
    /// </summary>
    [Fact]
    public async Task A_receipt_allocation_id_used_by_an_endorsement_allocation_is_refused_and_moves_no_money()
    {
        var companyId = Guid.NewGuid();
        var company = new CompanyContext(); company.Set(companyId);
        var party = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid();
        var actor = new SyntheticUser(companyId);
        var context = new FinanceContext(companyId, actor.UserId, "SENTETIK-taken-allocation", null);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var receipt = new ReceiptDraftRow
        {
            Id = Guid.NewGuid(), CompanyId = companyId, PartyId = party, CompanyAccountId = account,
            CurrencyId = currency, AmountText = "500.00", Stage = ReceiptStages.Recorded,
            Version = 3, TreasuryAccountId = Guid.NewGuid(), ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1",
            OccurredOn = new(2026, 11, 17), ValueOn = new(2026, 11, 17), CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            RecordedBy = actor.UserId, RecordedAtUtc = DateTimeOffset.UnixEpoch,
        };
        var item = new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = companyId, PartyId = party, CompanyAccountId = account,
            CurrencyId = currency, OriginalAmountText = "500.00", OutstandingAmountText = "500.00",
            Direction = FinanceOpenItemDirectionCodes.Receivable,
            SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
            SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
        };
        var taken = Guid.NewGuid();
        db.ReceiptDrafts.Add(receipt); db.OpenItems.Add(item);
        db.CustomerInstrumentAllocations.Add(new CustomerInstrumentAllocationRow
        {
            Id = taken, CompanyId = companyId, InstrumentId = Guid.NewGuid(), OpenItemId = item.Id, CurrencyId = currency,
            AmountText = "1.00", Status = 1, Version = 1, Reason = "SENTETIK", EconomicDate = new(2026, 11, 17),
            CreatedBy = actor.UserId, CreatedAtUtc = DateTimeOffset.UnixEpoch,
        });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var collector = new Collector();
        var service = new FinanceAllocationService(db, company, actor, new AllowAll(), collector,
            new("synthetic.finance.allocations.write", ["SENTETIK"], "Web"), TimeProvider.System);

        var refused = await service.CreateAsync(context, new CommandMetadata("SENTETIK-taken-allocation"),
            new CreateFinanceAllocationRequest(taken, receipt.Id, "3", item.Id, "1", "100.00", "SENTETIK taken id", null, null),
            default);

        Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        var issue = Assert.Single(refused.Issues);
        Assert.Equal(("allocationId", CustomerInstrumentAllocationService.IdInUseCode), (issue.Field, issue.Code));
        Assert.Equal(FinanceAllocationService.CreateCommandName,
            Assert.Single(await db.Commands.AsNoTracking().ToListAsync()).CommandName);
        Assert.Empty(await db.Allocations.AsNoTracking().ToListAsync());
        Assert.Empty(await db.SourceAllocationStates.AsNoTracking().ToListAsync());
        var storedItem = await db.OpenItems.AsNoTracking().SingleAsync();
        Assert.Equal(("500.00", 1L), (storedItem.OutstandingAmountText, storedItem.Version));
        Assert.Empty(collector.Events);
    }
}
