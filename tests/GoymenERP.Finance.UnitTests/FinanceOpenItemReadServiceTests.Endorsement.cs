using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1c: the dated open-item read replays an endorsement allocation and its dishonour release (the reverse entry) on
/// their own business dates, like a receipt allocation; one whose endorsed instrument is unknown is never replayed.
/// </summary>
public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Historical_endorsement_allocation_and_its_dishonour_release_replay_on_their_own_dates(bool knownInstrument)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1); row.Version = 3;
        await using var run = await Run.CreateAsync(row);
        var instrument = Guid.NewGuid();
        run.Db.CustomerInstrumentAllocations.Add(new CustomerInstrumentAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument, OpenItemId = row.Id, CurrencyId = row.CurrencyId,
            AmountText = "25.25", Reason = "SENTETIK", Status = FinanceAllocationStatuses.Released, Version = 2,
            EconomicDate = new(2026, 11, 30), CreatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc,
            ReleaseKind = (int)CustomerInstrumentAllocationReleaseKind.Dishonour, ReleasedBy = "SENTETIK",
            ReleasedAtUtc = CreatedAtUtc.AddDays(1), ReleaseEconomicDate = new(2026, 12, 5), ReleaseReason = "SENTETIK",
        });
        if (knownInstrument)
        {
            run.Db.CustomerInstruments.Add(new CustomerInstrumentRow
            {
                Id = instrument, CompanyId = Company, Version = 3, Kind = (int)CustomerInstrumentKind.Cheque,
                Status = (int)CustomerInstrumentStatus.Bounced, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
                SerialNumber = "SENTETIK-CEK", Drawer = "SENTETIK", BankName = "SENTETIK", DueOn = new(2026, 12, 1),
                ReceivedOn = new(2026, 11, 1), CurrencyId = row.CurrencyId, AmountText = "25.25", ProfileId = "SENTETIK",
                ProfileVersion = "1", StatusChangedOn = new(2026, 12, 5), EndorseePartyId = Guid.NewGuid(),
                EndorseeCompanyAccountId = Guid.NewGuid(), ReceivedBy = "SENTETIK", ReceivedAtUtc = CreatedAtUtc,
                UpdatedBy = "SENTETIK", UpdatedAtUtc = CreatedAtUtc,
            });
        }

        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var service = run.Service(Company, "reader", Allowed(12));
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 11, 29), "125.50"), (new DateOnly(2026, 11, 30), "100.25"),
                     (new DateOnly(2026, 12, 5), "125.50") })
        {
            var read = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), date, FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            if (!knownInstrument)
            {
                Assert.Equal(ReadOutcome.Unavailable, read.Outcome);
                return;
            }

            Assert.Equal(ReadOutcome.Found, read.Outcome);
            Assert.Equal(amount, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
    }
}
