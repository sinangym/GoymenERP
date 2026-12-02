using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceOpenItemReadServiceTests
{
    [Fact]
    public async Task A_late_recorded_invoice_is_included_by_its_verified_economic_date_and_aged_by_its_original_due_date()
    {
        var row = DatedRow();
        row.CreatedAtUtc = row.UpdatedAtUtc = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        await using var run = await Run.CreateAsync(row);
        var service = run.Service(Company, "reader", Allowed(8));
        var before = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 29),
            FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, before.Outcome);
        Assert.Empty(before.Resource!.Items);
        var included = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30),
            FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        var item = Assert.Single(included.Resource!.Items);
        Assert.Equal(ReadOutcome.Found, included.Outcome);
        Assert.Equal("125.50", item.OutstandingAmount.Money!.Amount);
        Assert.Equal(new DateOnly(2026, 11, 1), item.DueOn);
        Assert.Equal(row.CreatedAtUtc, item.CreatedAtUtc);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("unknown-date")][InlineData("minimum-date")][InlineData("reduced")]
    [InlineData("cancelled")][InlineData("released-or-other-change")]
    public async Task Missing_economic_date_or_subsequent_effect_date_never_becomes_a_historical_balance(string missing)
    {
        var row = DatedRow();
        switch (missing)
        {
            case "unknown-date": row.EconomicDate = null; break;
            case "minimum-date": row.EconomicDate = default(DateOnly); break;
            case "reduced": row.OutstandingAmountText = "75.25"; row.Version = 2; break;
            case "cancelled": row.Status = FinanceOpenItemStatuses.Cancelled; row.OutstandingAmountText = "0"; row.Version = 2; break;
            case "released-or-other-change": row.Version = 3; break;
        }
        await using var run = await Run.CreateAsync(row);
        var result = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
    }

    [Fact]
    public async Task An_unknown_date_in_the_opposite_direction_is_not_invented_or_mixed_into_the_requested_direction()
    {
        var other = Row(Guid.NewGuid());
        other.Direction = FinanceOpenItemDirectionCodes.Payable;
        other.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        await using var run = await Run.CreateAsync(DatedRow(), other);
        var result = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, result.Outcome);
        Assert.Equal(OpenItem, Assert.Single(result.Resource!.Items).Id);
    }

    [Fact]
    public async Task Historical_cursor_is_bound_to_economic_date_direction_company_and_actor()
    {
        var rows = Enumerable.Range(0, 51).Select(_ => DatedRow(Guid.NewGuid())).ToArray();
        await using var run = await Run.CreateAsync(rows);
        var service = run.Service(Company, "reader", Allowed(20));
        var context = Context(Company, "reader");
        var page = await service.ListAsOfAuthorizedAsync(context, new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable,
            new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(50, page.Resource!.Items.Count);
        var cursor = Assert.IsType<string>(page.Resource.NextCursor);
        var next = await service.ListAsOfAuthorizedAsync(context, new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable,
            new SourceListRequest(cursor), CancellationToken.None);
        Assert.Single(next.Resource!.Items);
        foreach (var date in new[] { new DateOnly(2026, 11, 29), new DateOnly(2026, 12, 1) })
            Assert.Equal(ReadOutcome.NotFound, (await service.ListAsOfAuthorizedAsync(context, date, FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(cursor), CancellationToken.None)).Outcome);
        Assert.Equal(ReadOutcome.NotFound, (await service.ListAsOfAuthorizedAsync(context, new(2026, 11, 30), FinanceOpenItemDirectionV1.Payable,
            new SourceListRequest(cursor), CancellationToken.None)).Outcome);
        Assert.Equal(ReadOutcome.NotFound, (await service.ListAuthorizedAsync(context, new SourceListRequest(cursor), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Economic_date_is_nullable_for_unknown_history_but_cannot_be_backfilled_or_replaced_after_admission()
    {
        await using var run = await Run.CreateAsync(Row());
        var row = await run.Db.OpenItems.SingleAsync();
        Assert.Null(row.EconomicDate);
        row.EconomicDate = new(2026, 11, 30);
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Historical_read_keeps_native_company_read_and_amount_authority_boundaries()
    {
        await using var run = await Run.CreateAsync(DatedRow());
        var denied = await run.Service(Company, "reader", new SequencePermission(PermissionDecision.Allowed,
            PermissionDecision.Allowed, PermissionDecision.Allowed, PermissionDecision.Denied))
            .ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Denied, denied.Outcome);
        Assert.Null(denied.Resource);
        var hidden = await run.Service(Company, "reader", new SequencePermission(PermissionDecision.Allowed,
            PermissionDecision.Allowed, PermissionDecision.Denied, PermissionDecision.Allowed))
            .ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
        var item = Assert.Single(hidden.Resource!.Items);
        Assert.Equal(AmountDisclosure.Redacted, item.OutstandingAmount.Disclosure);
        Assert.Null(item.OutstandingAmount.Money);
        Assert.Null(item.Status);
        var foreign = await run.Service(OtherCompany, "reader", Allowed(4))
            .ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30), FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Denied, foreign.Outcome);
    }

    [Fact]
    public async Task Later_dated_customer_returns_do_not_reduce_an_earlier_report_and_fully_closed_items_are_reconstructed()
    {
        var row = DatedRow(); row.Version = 3; row.OutstandingAmountText = "0.00"; row.Status = FinanceOpenItemStatuses.Closed;
        await using var run = await Run.CreateAsync(row);
        AddCredit(run, row, "25.25", new(2026, 11, 30));
        AddCredit(run, row, "100.25", new(2026, 12, 5));
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var service = run.Service(Company, "reader", Allowed(12));
        var november = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30),
            FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, november.Outcome);
        var then = Assert.Single(november.Resource!.Items);
        Assert.Equal("100.25", then.OutstandingAmount.Money!.Amount); Assert.Equal(FinanceOpenItemStatusV1.Open, then.Status);
        var december = await service.ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 12, 5),
            FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Found, december.Outcome);
        var now = Assert.Single(december.Resource!.Items);
        Assert.Equal("0.00", now.OutstandingAmount.Money!.Amount); Assert.Equal(FinanceOpenItemStatusV1.Closed, now.Status);
        Assert.Equal("0.00", (await run.Db.OpenItems.AsNoTracking().SingleAsync()).OutstandingAmountText);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("unknown-date")][InlineData("foreign-invoice")][InlineData("foreign-currency")]
    [InlineData("version-gap")][InlineData("remaining-mismatch")][InlineData("excess")]
    public async Task Dated_credit_reconstruction_requires_complete_native_identity_version_and_exact_remaining_proof(string fault)
    {
        var row = DatedRow(); row.Version = fault == "version-gap" ? 4 : 2; row.OutstandingAmountText = "100.25";
        if (fault == "remaining-mismatch") row.OutstandingAmountText = "100.24";
        await using var run = await Run.CreateAsync(row);
        var credit = AddCredit(run, row, fault == "excess" ? "999.00" : "25.25", new(2026, 12, 5));
        if (fault == "unknown-date") credit.BusinessDate = default;
        if (fault == "foreign-invoice") credit.OriginalInvoiceId = Guid.NewGuid();
        if (fault == "foreign-currency") credit.CurrencyId = Guid.NewGuid();
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"), new(2026, 11, 30),
            FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
        Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource);
    }

    private static FinanceCustomerReturnCreditRow AddCredit(Run run, FinanceOpenItemRow row, string amount, DateOnly businessDate)
    {
        var credit = new FinanceCustomerReturnCreditRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceCustomerReturnCreditRules.SourceKind,
            DocumentId = Guid.NewGuid(), DocumentVersion = "1", OriginalInvoiceId = row.SourceId,
            OriginalInvoiceVersion = row.SourceVersion, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
            CurrencyId = row.CurrencyId, AmountText = amount, AppliedAmountText = amount, AdvanceAmountText = "0.00",
            BusinessDate = businessDate, IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), PayloadHash = new string('b', 64),
            ActorId = "SENTETIK", ResultJson = "{}", CorrelationId = "SENTETIK-credit", AcceptedAtUtc = CreatedAtUtc,
        };
        run.Db.CustomerReturnCredits.Add(credit);
        run.Db.CustomerReturnCreditItems.Add(new FinanceCustomerReturnCreditItemRow
            { CompanyId = Company, CreditId = credit.Id, OpenItemId = row.Id, ReducedAmountText = amount });
        return credit;
    }

    private static FinanceOpenItemRow DatedRow(Guid? id = null)
    {
        var row = Row(id);
        row.EconomicDate = new(2026, 11, 30);
        row.OutstandingAmountText = row.OriginalAmountText;
        row.Version = 1;
        return row;
    }
}
