using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// #1306 review follow-up (P2-f1d with FX-F1): the dated open-item read of one receivable that carries an approved party
/// offset, an endorsement allocation and that allocation's release replays each on its own business date, and the version
/// equation (1 + offsets + allocations + ordinary releases) holds: one version step more or less is never a balance.
/// </summary>
public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData(4L, true)]
    [InlineData(3L, false)]
    [InlineData(5L, false)]
    public async Task Historical_offset_endorsement_allocation_and_its_release_on_one_receivable_replay_on_their_own_dates(long version,
        bool consistent)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1); row.Version = version;
        row.OutstandingAmountText = "105.50"; row.Status = FinanceOpenItemStatuses.Open;
        await using var run = await Run.CreateAsync(row);
        var instrument = Guid.NewGuid();
        run.Db.PartyOffsets.Add(new FinancePartyOffsetRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
            CurrencyId = row.CurrencyId, ReceivableOpenItemId = row.Id, PayableOpenItemId = Guid.NewGuid(), AmountText = "20.00",
            OccurredOn = new(2026, 11, 20), Reason = "SENTETIK mahsup", Status = FinancePartyOffsetStatuses.Approved,
            ProposedBy = "SENTETIK-oneren", ProposedAtUtc = CreatedAtUtc, DecidedBy = "SENTETIK-onaylayan",
            DecidedAtUtc = CreatedAtUtc, Version = 2,
        });
        run.Db.CustomerInstrumentAllocations.Add(new CustomerInstrumentAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument, OpenItemId = row.Id, CurrencyId = row.CurrencyId,
            AmountText = "25.25", Reason = "SENTETIK", Status = FinanceAllocationStatuses.Released, Version = 2,
            EconomicDate = new(2026, 11, 30), CreatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc,
            ReleaseKind = (int)CustomerInstrumentAllocationReleaseKind.Command, ReleasedBy = "SENTETIK",
            ReleasedAtUtc = CreatedAtUtc.AddDays(1), ReleaseEconomicDate = new(2026, 12, 5), ReleaseReason = "SENTETIK",
        });
        run.Db.CustomerInstruments.Add(new CustomerInstrumentRow
        {
            Id = instrument, CompanyId = Company, Version = 2, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Endorsed, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
            SerialNumber = "SENTETIK-CEK-MAHSUP", Drawer = "SENTETIK", BankName = "SENTETIK", DueOn = new(2026, 12, 1),
            ReceivedOn = new(2026, 11, 1), CurrencyId = row.CurrencyId, AmountText = "25.25", ProfileId = "SENTETIK",
            ProfileVersion = "1", StatusChangedOn = new(2026, 11, 28), EndorseePartyId = Guid.NewGuid(),
            EndorseeCompanyAccountId = Guid.NewGuid(), ReceivedBy = "SENTETIK", ReceivedAtUtc = CreatedAtUtc,
            UpdatedBy = "SENTETIK", UpdatedAtUtc = CreatedAtUtc,
        });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var service = run.Service(Company, "reader", Allowed(12));
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 11, 19), "125.50"), (new DateOnly(2026, 11, 20), "105.50"),
                     (new DateOnly(2026, 11, 30), "80.25"), (new DateOnly(2026, 12, 5), "105.50") })
        {
            var read = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), date, FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            if (!consistent)
            {
                Assert.Equal(ReadOutcome.Unavailable, read.Outcome);
                return;
            }

            Assert.Equal(ReadOutcome.Found, read.Outcome);
            Assert.Equal(amount, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
    }
}
