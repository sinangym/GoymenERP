using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>What Accounting makes of Finance's opening figures. SENTETIK amounts.</summary>
public sealed class FinanceAccountingOpeningReadPortV1Tests
{
    private const FinanceOpeningVoucherSourceStatusV1 Read = FinanceOpeningVoucherSourceStatusV1.Read;
    private static readonly Guid Dollar = Guid.Parse("0be0a000-0000-4000-8000-0000000000d1");
    private static readonly DateOnly Cutoff = new(2026, 12, 31);

    [Fact]
    public void Items_and_held_papers_of_one_rate_and_side_become_one_row_and_TL_is_left_to_the_party_group()
    {
        var answer = Map([Item(FinanceOpenItemDirectionV1.Receivable, "40", 2, "1000", "40000.00"), Item(FinanceOpenItemDirectionV1.Payable, "42", 1, "1000", "42000.00"),
                Item(FinanceOpenItemDirectionV1.Receivable, null, 5, "900", "900.00") with { CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira }],
            [Paper("Received", "InPortfolio", "40", "100", "4000.00"), Paper("Received", "AtBank", "40", "50", "2000.00"), Paper("Given", "Issued", "42", "10", "420.00")]);

        Assert.Equal((AccountingOpeningForeignItemsStatusV1.Read, 0, 0), (answer.Status, answer.ItemsWithoutRate, answer.InstrumentsWithoutRule));
        Assert.Equal([new(PostingSide.Debit, Dollar, 40m, 1150m, 46000m, 4), new(PostingSide.Credit, Dollar, 42m, 1010m, 42420m, 2)], answer.Items);
        Assert.Equal(new AccountingOpeningPartySidesV1(40900m, 42000m), answer.PartySides);
    }

    [Fact]
    public void A_missing_rate_is_counted_once_and_an_undecided_paper_waits_for_its_rule()
    {
        var open = Item(FinanceOpenItemDirectionV1.Receivable, null, 2, "300", null);
        FinanceOpeningMissingRateV1 missing = new(Guid.NewGuid(), open.SourceKind, open.CompanyAccountId, Dollar, "150");
        var answer = Map([open], [Paper("Given", "Issued", null, "10", null), Paper("Received", "Endorsed", "40", "1", "40.00"),
            Paper("Received", "Bounced", "40", "1", "40.00"), Paper("Received", "Protested", null, "1", null)], missing, missing with { OpenItemId = Guid.NewGuid() });

        Assert.Equal((3, 3, 0), (answer.ItemsWithoutRate, answer.InstrumentsWithoutRule, answer.Items.Count));
        Assert.Null(answer.PartySides);
    }

    [Fact]
    public void Another_day_a_silent_owner_or_an_unreadable_figure_is_unavailable_and_never_none()
    {
        FinanceOpeningOpenItemAmountsAnswerV1 items = new(Read, Cutoff, [], []); FinanceOpeningInstrumentAmountsAnswerV1 papers = new(Read, Cutoff, []);
        Assert.Equal(AccountingOpeningForeignItemsStatusV1.Read, FinanceAccountingOpeningReadPortV1.Foreign(items, papers, Cutoff).Status);
        AccountingOpeningForeignItemsAnswerV1[] refused =
        [
            FinanceAccountingOpeningReadPortV1.Foreign(items with { Status = FinanceOpeningVoucherSourceStatusV1.Unavailable }, papers, Cutoff),
            FinanceAccountingOpeningReadPortV1.Foreign(items, papers with { Status = FinanceOpeningVoucherSourceStatusV1.Unavailable }, Cutoff),
            FinanceAccountingOpeningReadPortV1.Foreign(items with { CutoffDate = null }, papers, Cutoff),
            FinanceAccountingOpeningReadPortV1.Foreign(items, papers with { CutoffDate = Cutoff.AddDays(1) }, Cutoff),
            Map([Item((FinanceOpenItemDirectionV1)9, "40", 1, "1", "40.00")], []),
            Map([Item(FinanceOpenItemDirectionV1.Payable, "40", 0, "1", "40.00")], []),
            Map([Item(FinanceOpenItemDirectionV1.Payable, "40,5", 1, "1", "40.50")], []),
            Map([], [Paper("Given", "Issued", "40", "-1", "40.00")]),
        ];
        Assert.All(refused, answer => Assert.Equal(AccountingOpeningForeignItemsStatusV1.Unavailable, answer.Status));
    }

    private static AccountingOpeningForeignItemsAnswerV1 Map(FinanceOpeningOpenItemAmountV1[] items, FinanceOpeningInstrumentAmountV1[] papers,
        params FinanceOpeningMissingRateV1[] missing) =>
        FinanceAccountingOpeningReadPortV1.Foreign(new(Read, Cutoff, items, missing), new(Read, Cutoff, papers), Cutoff);

    private static FinanceOpeningOpenItemAmountV1 Item(FinanceOpenItemDirectionV1 direction, string? rate, int items, string amount, string? local) =>
        new("opening-receivable-invoice", direction, Guid.NewGuid(), Guid.NewGuid(), Dollar, rate, items, amount, local);

    private static FinanceOpeningInstrumentAmountV1 Paper(string direction, string status, string? rate, string amount, string? local) =>
        new(Guid.NewGuid(), direction, status, Guid.NewGuid(), Guid.NewGuid(), null, null, Dollar, amount, rate, local);
}
