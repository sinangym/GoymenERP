using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>SINAN-CEVAP R21 (AG-058-54): server-side narrowing and stable continuation. SENTETIK / NOT_ENV in memory.</summary>
public sealed partial class ManualBankPaymentServiceTests
{
    [Fact]
    public async Task List_pages_101_drafts_with_one_instant_completely_once_and_in_a_stable_order()
    {
        await using var run = await Run.StartAsync();
        var instant = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
        await SeedListRowsAsync(run, Enumerable.Range(0, 101).Select(_ => ("maker", ManualBankPaymentStatuses.Draft, instant)));

        await using var reader = run.Scope("reader", new AllowAll());
        var seen = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await reader.Service.ListAuthorizedAsync(reader.Context, cursor, ManualBankPaymentListFilter.None,
                CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, page.Outcome);
            seen.AddRange(page.Resource!.Items.Select(item => item.Id));
            cursor = page.Resource.NextCursor;
            pages++;
        }
        while (cursor is not null);

        Assert.Equal(3, pages);
        Assert.Equal(101, seen.Count);
        Assert.Equal(101, seen.Distinct().Count());
        Assert.Equal(seen.OrderByDescending(id => id).ToList(), seen);
    }

    [Fact]
    public async Task List_narrows_to_my_prepared_payments_and_one_status_without_an_id()
    {
        await using var run = await Run.StartAsync();
        var start = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
        // A's old draft (returned to draft after an edit) under 50 newer drafts of another preparer.
        await SeedListRowsAsync(run, [("maker", ManualBankPaymentStatuses.Draft, start)]);
        await SeedListRowsAsync(run, Enumerable.Range(1, 50).Select(index => ("other", ManualBankPaymentStatuses.Draft, start.AddMinutes(index))));
        await SeedListRowsAsync(run, [("maker", ManualBankPaymentStatuses.Submitted, start.AddMinutes(-5))]);

        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            var plain = await maker.Service.ListAuthorizedAsync(maker.Context, null, ManualBankPaymentListFilter.None,
                CancellationToken.None);
            Assert.DoesNotContain(plain.Resource!.Items, item => item.PreparedBy == "maker");
            Assert.NotNull(plain.Resource.NextCursor);

            var mine = await maker.Service.ListAuthorizedAsync(maker.Context, null,
                new ManualBankPaymentListFilter(true, null), CancellationToken.None);
            Assert.Equal(2, mine.Resource!.Items.Count);
            Assert.All(mine.Resource.Items, item => Assert.Equal("maker", item.PreparedBy));
            Assert.Null(mine.Resource.NextCursor);

            var mineDraft = await maker.Service.ListAuthorizedAsync(maker.Context, null,
                new ManualBankPaymentListFilter(true, ManualBankPaymentStatus.Draft), CancellationToken.None);
            var found = Assert.Single(mineDraft.Resource!.Items);
            Assert.Equal((ManualBankPaymentStatus.Draft, "maker"), (found.Status, found.PreparedBy));

            var invalid = await maker.Service.ListAuthorizedAsync(maker.Context, null,
                new ManualBankPaymentListFilter(false, (ManualBankPaymentStatus)99), CancellationToken.None);
            Assert.Equal(ReadOutcome.NotFound, invalid.Outcome);
        }

        await using (var denied = run.Scope("maker", new FixedPermission(PermissionDecision.Denied)))
        {
            var refused = await denied.Service.ListAuthorizedAsync(denied.Context, null,
                new ManualBankPaymentListFilter(true, null), CancellationToken.None);
            Assert.Null(refused.Resource);
            Assert.NotEqual(ReadOutcome.Found, refused.Outcome);
        }
    }

    private static async Task SeedListRowsAsync(Run run, IEnumerable<(string Preparer, int Status, DateTimeOffset At)> rows)
    {
        await using var seed = run.Context();
        foreach (var (preparer, status, at) in rows)
        {
            seed.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, Version = status == ManualBankPaymentStatuses.Submitted ? 2 : 1,
                Status = status, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Bank, CurrencyId = Currency,
                AmountText = "10.00", ProfileId = Profile.ToString("D"), ProfileVersion = "1", OccurredOn = OccurredOn,
                Description = "SENTETIK liste", PreparedBy = preparer, PreparedAtUtc = at,
                Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
                SubmittedBy = status == ManualBankPaymentStatuses.Submitted ? preparer : null,
                SubmittedAtUtc = status == ManualBankPaymentStatuses.Submitted ? at : null,
            });
        }
        await seed.SaveChangesAsync();
    }
}
