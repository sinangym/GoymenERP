using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Historical_allocation_and_its_release_use_their_own_verified_dates_not_recorded_or_money_dates(bool payment)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1); row.Version = 3;
        if (payment) { row.Direction = FinanceOpenItemDirectionCodes.Payable; row.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment; }
        await using var run = await Run.CreateAsync(row);
        AddDatedAllocation(run, row, payment, "25.25", new(2026, 11, 30), new(2026, 12, 5));
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var service = run.Service(Company, "reader", Allowed(12));
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 11, 29), "125.50"), (new DateOnly(2026, 11, 30), "100.25"), (new DateOnly(2026, 12, 5), "125.50") })
        {
            var read = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), date,
                payment ? FinanceOpenItemDirectionV1.Payable : FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            Assert.Equal(amount, Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
        var retained = await run.Db.OpenItems.AsNoTracking().SingleAsync();
        Assert.Equal("125.50", retained.OutstandingAmountText); Assert.Equal(3L, retained.Version);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(false, "unknown-create")][InlineData(true, "unknown-create")]
    [InlineData(false, "unknown-release")][InlineData(true, "unknown-release")]
    [InlineData(false, "release-before-create")][InlineData(true, "release-before-create")]
    [InlineData(false, "missing-source")][InlineData(true, "missing-source")]
    [InlineData(false, "foreign-currency")][InlineData(true, "foreign-currency")]
    [InlineData(false, "version-gap")][InlineData(true, "version-gap")]
    [InlineData(false, "remaining-mismatch")][InlineData(true, "remaining-mismatch")]
    public async Task Historical_allocation_date_proof_cannot_hide_unknown_history_source_or_an_unexplained_native_effect(bool payment, string fault)
    {
        var row = DatedRow(); row.Version = fault == "version-gap" ? 4 : 3;
        if (fault == "remaining-mismatch") row.OutstandingAmountText = "125.49";
        if (payment) { row.Direction = FinanceOpenItemDirectionCodes.Payable; row.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment; }
        await using var run = await Run.CreateAsync(row);
        AddDatedAllocation(run, row, payment, "25.25", fault == "unknown-create" ? null : new(2026, 11, 30),
            fault == "unknown-release" ? null : fault == "release-before-create" ? new(2026, 11, 29) : new(2026, 12, 5), fault);
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30),
            payment ? FinanceOpenItemDirectionV1.Payable : FinanceOpenItemDirectionV1.Receivable,
            new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource);
    }

    private static void AddDatedAllocation(Run run, FinanceOpenItemRow row, bool payment, string amount,
        DateOnly? date, DateOnly? releaseDate, string? fault = null)
    {
        // Explicit synthetic retained native facts; the actual command/SQL fixture proves persistence separately.
        var source = Guid.NewGuid();
        var currency = fault == "foreign-currency" ? Guid.NewGuid() : row.CurrencyId;
        if (payment)
        {
            run.Db.PaymentAllocations.Add(new FinancePaymentAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, PaymentId = source, OpenItemId = row.Id, CurrencyId = currency,
                AmountText = amount, Reason = "SENTETIK", Status = FinanceAllocationStatuses.Released, Version = 2,
                CreatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc, EconomicDate = date,
                ReleasedBy = "SENTETIK", ReleasedAtUtc = CreatedAtUtc.AddDays(1), ReleaseEconomicDate = releaseDate, ReleaseReason = "SENTETIK",
            });
            if (fault != "missing-source")
            {
                run.Db.ManualBankPayments.Add(new ManualBankPaymentRow { Id = source, CompanyId = Company,
                    PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId, CurrencyId = row.CurrencyId,
                    AmountText = "125.50", Status = ManualBankPaymentStatuses.Recorded, Version = 3,
                    OccurredOn = new(2100, 1, 1), ValueOn = new(2100, 1, 1),
                    PreparedBy = "SENTETIK", PreparedAtUtc = CreatedAtUtc, RecordedBy = "SENTETIK", RecordedAtUtc = CreatedAtUtc });
                run.Db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow { Id = Guid.NewGuid(), CompanyId = Company,
                    PaymentId = source, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
                    CurrencyId = row.CurrencyId, AmountText = "125.50", OccurredOn = new(2100, 1, 1), ValueOn = new(2100, 1, 1),
                    ProfileId = "SENTETIK", ProfileVersion = "1", RecordedAtUtc = CreatedAtUtc });
            }
        }
        else
        {
            run.Db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = source, OpenItemId = row.Id, CurrencyId = currency,
                AmountText = amount, Reason = "SENTETIK", Status = FinanceAllocationStatuses.Released, Version = 2,
                CreatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc, EconomicDate = date,
                ReleasedBy = "SENTETIK", ReleasedAtUtc = CreatedAtUtc.AddDays(1), ReleaseEconomicDate = releaseDate, ReleaseReason = "SENTETIK",
            });
            if (fault != "missing-source") run.Db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = source, CompanyId = Company,
                PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId, CurrencyId = row.CurrencyId,
                AmountText = "125.50", Stage = ReceiptStages.Recorded, Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1",
                OccurredOn = new(2100, 1, 1), ValueOn = new(2100, 1, 1),
                CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK", CreatedAtUtc = CreatedAtUtc, UpdatedAtUtc = CreatedAtUtc });
        }
    }
}
