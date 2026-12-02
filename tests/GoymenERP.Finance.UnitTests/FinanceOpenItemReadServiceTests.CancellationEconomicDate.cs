using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData(false, false)][InlineData(true, false)]
    [InlineData(false, true)][InlineData(true, true)]
    public async Task Historical_cancellation_uses_its_verified_date_and_distinguishes_native_automatic_and_ordinary_release_versions(bool payment, bool ordinaryRelease)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1);
        row.Status = FinanceOpenItemStatuses.Cancelled; row.OutstandingAmountText = "0";
        row.Version = ordinaryRelease ? 4 : 3;
        if (payment) { row.Direction = FinanceOpenItemDirectionCodes.Payable; row.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment; }
        await using var run = await Run.CreateAsync(row);
        var cancellation = RetainDatedCancellation(run, row, new(2026, 12, 5));
        AddDatedAllocation(run, row, payment, "25.25", new(2026, 11, 30), ordinaryRelease ? new(2026, 12, 3) : new(2026, 12, 5));
        if (!ordinaryRelease)
        {
            if (payment) run.Db.PaymentAllocations.Local.Single().ReleaseCancellationId = cancellation.Id;
            else run.Db.Allocations.Local.Single().ReleaseCancellationId = cancellation.Id;
        }
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        foreach (var (date, amount, status) in new[]
        {
            (new DateOnly(2026, 11, 29), "125.50", FinanceOpenItemStatusV1.Open),
            (new DateOnly(2026, 11, 30), "100.25", FinanceOpenItemStatusV1.Open),
            (new DateOnly(2026, 12, 5), "0.00", FinanceOpenItemStatusV1.Cancelled),
        })
        {
            var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"), date,
                payment ? FinanceOpenItemDirectionV1.Payable : FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            var item = Assert.Single(read.Resource!.Items);
            Assert.Equal(amount, item.OutstandingAmount.Money!.Amount); Assert.Equal(status, item.Status);
        }
        Assert.Equal(row.Version, (await run.Db.OpenItems.AsNoTracking().SingleAsync()).Version);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("unknown-date")][InlineData("wrong-source")][InlineData("wrong-version")]
    [InlineData("wrong-amount")][InlineData("wrong-hash")][InlineData("wrong-receipt")]
    [InlineData("wrong-release-link")][InlineData("unexplained-release-version")]
    public async Task Historical_cancellation_never_infers_unknown_dates_or_accepts_an_unbound_reversal_or_release(string fault)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1);
        row.Status = FinanceOpenItemStatuses.Cancelled; row.OutstandingAmountText = "0"; row.Version = 3;
        await using var run = await Run.CreateAsync(row);
        var cancellation = RetainDatedCancellation(run, row, fault == "unknown-date" ? null : new(2026, 12, 5));
        AddDatedAllocation(run, row, false, "25.25", new(2026, 11, 30), new(2026, 12, 5));
        run.Db.Allocations.Local.Single().ReleaseCancellationId = fault == "wrong-release-link" ? Guid.NewGuid() : cancellation.Id;
        switch (fault)
        {
            case "wrong-source": cancellation.InvoiceId = Guid.NewGuid(); break;
            case "wrong-version": cancellation.InvoiceVersion = "unknown-version"; break;
            case "wrong-amount": run.Db.InvoiceCancellationItems.Local.Single().ReversedAmountText = "125.49"; break;
            case "wrong-hash": cancellation.PayloadHash = new string('f', 64); break;
            case "wrong-receipt": cancellation.ResultJson = "{}"; break;
            case "unexplained-release-version": run.Db.Allocations.Local.Single().ReleaseCancellationId = null; break;
        }
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026, 12, 5), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource);
    }

    [Fact]
    public async Task A_dated_cancellation_without_allocations_is_reconstructed_and_its_retained_date_cannot_be_rewritten_or_backfilled()
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1);
        row.Status = FinanceOpenItemStatuses.Cancelled; row.OutstandingAmountText = "0"; row.Version = 2;
        await using var run = await Run.CreateAsync(row);
        RetainDatedCancellation(run, row, new(2026, 12, 5));
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, read.Outcome);
        Assert.Equal("125.50", Assert.Single(read.Resource!.Items).OutstandingAmount.Money!.Amount);
        var retained = await run.Db.InvoiceCancellations.SingleAsync();
        retained.EconomicDate = new(2026, 12, 6);
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
        run.Db.ChangeTracker.Clear();
        Assert.Equal(new DateOnly(2026, 12, 5), (await run.Db.InvoiceCancellations.AsNoTracking().SingleAsync()).EconomicDate);
    }

    private static FinanceInvoiceCancellationRow RetainDatedCancellation(Run run, FinanceOpenItemRow row, DateOnly? date)
    {
        var native = new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(),
            row.Direction == FinanceOpenItemDirectionCodes.Payable ? FinanceInvoiceProducerV1.Purchasing : FinanceInvoiceProducerV1.Sales,
            row.SourceId, row.SourceVersion, "SENTETIK cancellation", true, date);
        var cancellation = new FinanceInvoiceCancellationRow
        {
            Id = native.CancellationId, CompanyId = row.CompanyId, SourceKind = row.SourceKind,
            InvoiceId = row.SourceId, InvoiceVersion = row.SourceVersion, Reason = native.Reason,
            EconomicDate = date, CancelledAtUtc = CreatedAtUtc.AddYears(5), ActorId = "SENTETIK",
            IdempotencyKeyHash = new string('b', 64), PayloadHash = FinanceInvoiceOpenItemCancellationService.PayloadHash(native),
            CorrelationId = "SENTETIK-cancellation", ResultJson = JsonSerializer.Serialize(
                new FinanceInvoiceOpenItemCancellationResultV1(CommandOutcome.Succeeded, [row.Id], false, "SENTETIK-cancellation", []),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        run.Db.InvoiceCancellations.Add(cancellation);
        run.Db.InvoiceCancellationItems.Add(new FinanceInvoiceCancellationItemRow
            { CompanyId = row.CompanyId, CancellationId = cancellation.Id, OpenItemId = row.Id, ReversedAmountText = row.OriginalAmountText });
        return cancellation;
    }
}
