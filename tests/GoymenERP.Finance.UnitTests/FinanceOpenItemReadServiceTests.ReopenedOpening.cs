using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f2 (SINAN-CEVAP 7591553851 item 2): the receivable an opening cheque re-opens on its dishonour is an ordinary dated
/// open item — absent before the dishonour's date, at its face value from that date, settled by a receipt allocation on the
/// allocation's own date, under the same version equation (1 + allocations): a version step more or less is never a balance.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData(2L, true)]
    [InlineData(1L, false)]
    [InlineData(3L, false)]
    public async Task A_reopened_opening_receivable_ages_from_its_dishonour_date_and_a_receipt_settles_it_on_its_own_date(long version,
        bool consistent)
    {
        var row = DatedRow();
        row.SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        row.EconomicDate = new(2026, 11, 10);
        row.DueOn = new(2026, 10, 15);
        row.OutstandingAmountText = "25.50";
        row.Version = version;
        await using var run = await Run.CreateAsync(row);
        var source = Guid.NewGuid();
        run.Db.Allocations.Add(new FinanceAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = source, OpenItemId = row.Id, CurrencyId = row.CurrencyId,
            AmountText = "100.00", Reason = "SENTETIK tahsilat", Status = FinanceAllocationStatuses.Active, Version = 1,
            CreatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc, EconomicDate = new(2026, 11, 20),
        });
        run.Db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = source, CompanyId = Company,
            PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId, CurrencyId = row.CurrencyId,
            AmountText = "100.00", Stage = ReceiptStages.Recorded, Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1",
            OccurredOn = new(2026, 11, 20), ValueOn = new(2026, 11, 20),
            CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc, UpdatedAtUtc = CreatedAtUtc });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var service = run.Service(Company, "reader", Allowed(12));
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 11, 9), (string?)null), (new DateOnly(2026, 11, 10), "125.50"),
                     (new DateOnly(2026, 11, 20), "25.50") })
        {
            var read = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), date, FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            if (!consistent && amount is not null)
            {
                Assert.Equal(ReadOutcome.Unavailable, read.Outcome);
                return;
            }

            Assert.Equal(ReadOutcome.Found, read.Outcome);
            if (amount is null)
            {
                Assert.Empty(read.Resource!.Items);
                continue;
            }

            var item = Assert.Single(read.Resource!.Items);
            Assert.Equal((amount, FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable, (DateOnly?)new DateOnly(2026, 10, 15)),
                (item.OutstandingAmount.Money!.Amount, item.SourceKind, item.DueOn));
        }

        Assert.True(consistent);
    }
}
