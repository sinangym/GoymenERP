using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// H-4 (çek/senet listesi) in memory: the list's due / status / bank filters and its per-currency footer are computed by
/// the server over EVERY matching instrument (not the page), a cursor is bound to its filter, an invalid filter reads
/// nothing, the footer amount follows the amount grant, and the entry / exit slips place exactly the receipt and the
/// endorse / deposit / return steps. SENTETIK data only; the SQL evidence is the relational acceptance class.
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    [Fact]
    public async Task The_list_filters_by_due_range_status_and_bank_on_the_server_and_the_footer_sums_every_match()
    {
        await using var run = new Run();
        var early = await run.ReceiveAsync(Receive() with
        {
            SerialNumber = "SENTETIK-H4-1", BankName = "SENTETIK Alfa Bankası", DueOn = new DateOnly(2026, 11, 1),
            Money = new MoneyText("100.25", Currency),
        });
        await run.ReceiveAsync(Receive() with
        {
            SerialNumber = "SENTETIK-H4-2", BankName = "SENTETIK Beta Bankası", DueOn = new DateOnly(2026, 11, 15),
            Money = new MoneyText("200.5", Currency),
        });
        await run.ReceiveAsync(Receive() with
        {
            Kind = CustomerInstrumentKind.PromissoryNote, SerialNumber = "SENTETIK-H4-3", BankName = null, BranchName = null,
            DueOn = new DateOnly(2026, 12, 1), Money = new MoneyText("300", Currency),
        });
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var deposited = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-deposit"),
                Change(early.Id, "1", CustomerInstrumentTransition.DepositForCollection, Bank), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, deposited.Outcome);
        }

        await using var reader = run.Instruments("reader", Company);
        var list = (ICustomerInstrumentListReader)reader.Service;
        async Task<CustomerInstrumentPage> PageAsync(CustomerInstrumentListFilter filter)
        {
            var result = await list.ListAuthorizedAsync(reader.Context, filter, null, CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, result.Outcome);
            return result.Resource!;
        }

        var all = await PageAsync(CustomerInstrumentListFilter.None);
        Assert.Equal(3, all.Items.Count);
        var total = Assert.Single(all.Totals);
        // Exact decimal text: 100.25 + 200.5 + 300 at the widest stored scale, never a float.
        Assert.Equal((Currency, 3, AmountDisclosure.Visible, "600.75"),
            (total.CurrencyId, total.Count, total.Amount.Disclosure, total.Amount.Money!.Amount));
        // md.2: nothing is collected yet, so the remaining sum is the whole face value (portfolio + bank).
        Assert.Equal("600.75", total.Remaining.Money!.Amount);

        var november = await PageAsync(new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), null, null));
        Assert.Equal(["SENTETIK-H4-2", "SENTETIK-H4-1"], november.Items.Select(item => item.SerialNumber));
        Assert.Equal((2, "300.75", "300.75"), (november.Totals.Single().Count, november.Totals.Single().Amount.Money!.Amount,
            november.Totals.Single().Remaining.Money!.Amount));

        var atBank = await PageAsync(new(null, null, CustomerInstrumentStatus.AtBankForCollection, null));
        Assert.Equal(early.Id, Assert.Single(atBank.Items).Id);
        Assert.Equal("100.25", atBank.Totals.Single().Amount.Money!.Amount);

        var beta = await PageAsync(new(null, null, null, "Beta"));
        Assert.Equal("SENTETIK-H4-2", Assert.Single(beta.Items).SerialNumber);
        Assert.Equal((1, "200.5"), (beta.Totals.Single().Count, beta.Totals.Single().Amount.Money!.Amount));

        // A filter matching nothing answers an empty page and NO footer line (nothing is invented as a zero).
        var none = await PageAsync(new(null, null, CustomerInstrumentStatus.Collected, null));
        Assert.Empty(none.Items);
        Assert.Empty(none.Totals);

        // An invalid filter reads nothing (the endpoint's 400): a reversed range, an undefined status, an untrimmed bank.
        foreach (var invalid in new CustomerInstrumentListFilter[]
                 {
                     new(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1), null, null),
                     new(null, null, (CustomerInstrumentStatus)99, null),
                     new(null, null, null, " Beta"),
                     new(null, null, null, string.Empty),
                 })
        {
            Assert.Equal(ReadOutcome.NotFound,
                (await list.ListAuthorizedAsync(reader.Context, invalid, null, CancellationToken.None)).Outcome);
        }

        // Another company: nothing listed and no footer.
        await using var foreign = run.Instruments("reader", OtherCompany);
        var foreignPage = (await ((ICustomerInstrumentListReader)foreign.Service).ListAuthorizedAsync(foreign.Context,
            CustomerInstrumentListFilter.None, null, CancellationToken.None)).Resource!;
        Assert.Empty(foreignPage.Items);
        Assert.Empty(foreignPage.Totals);
    }

    [Fact]
    public async Task The_footer_covers_every_page_a_cursor_is_bound_to_its_filter_and_the_amount_follows_the_grant()
    {
        await using var run = new Run();
        for (var index = 0; index < CustomerInstrumentService.ListPageSize + 1; index++)
        {
            await run.ReceiveAsync(Receive() with { SerialNumber = $"SENTETIK-H4-P-{index:D3}", Money = new MoneyText("10.00", Currency) });
        }

        await using var reader = run.Instruments("reader", Company);
        var list = (ICustomerInstrumentListReader)reader.Service;
        var filter = new CustomerInstrumentListFilter(new DateOnly(2026, 1, 1), null, CustomerInstrumentStatus.InPortfolio, null);
        var first = (await list.ListAuthorizedAsync(reader.Context, filter, null, CancellationToken.None)).Resource!;
        Assert.Equal(CustomerInstrumentService.ListPageSize, first.Items.Count);
        Assert.Equal((51, "510.00"), (first.Totals.Single().Count, first.Totals.Single().Amount.Money!.Amount));
        Assert.NotNull(first.NextCursor);

        var second = (await list.ListAuthorizedAsync(reader.Context, filter, first.NextCursor, CancellationToken.None)).Resource!;
        Assert.Single(second.Items);
        Assert.Null(second.NextCursor);
        Assert.Equal(first.Totals, second.Totals);

        // The same cursor under another filter (or none) reads nothing.
        Assert.Equal(ReadOutcome.NotFound, (await list.ListAuthorizedAsync(reader.Context,
            filter with { BankName = "SENTETIK" }, first.NextCursor, CancellationToken.None)).Outcome);
        Assert.Equal(ReadOutcome.NotFound, (await list.ListAuthorizedAsync(reader.Context,
            CustomerInstrumentListFilter.None, first.NextCursor, CancellationToken.None)).Outcome);

        await using var blind = run.Instruments("blind", Company, permissions: new DenyAmount());
        var redacted = (await ((ICustomerInstrumentListReader)blind.Service).ListAuthorizedAsync(blind.Context, filter, null,
            CancellationToken.None)).Resource!;
        var withheld = redacted.Totals.Single();
        Assert.Equal((51, AmountDisclosure.Redacted, (MoneyText?)null), (withheld.Count, withheld.Amount.Disclosure, withheld.Amount.Money));
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null), (withheld.Remaining.Disclosure, withheld.Remaining.Money));
        Assert.All(redacted.Items, item => Assert.Null(item.Amount.Money));

        await using var denied = run.Instruments("denied", Company, permissions: new DenyAll());
        Assert.Equal(ReadOutcome.Denied, (await ((ICustomerInstrumentListReader)denied.Service).ListAuthorizedAsync(
            denied.Context, filter, null, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task The_entry_slip_lists_receipts_and_bank_withdrawals_and_the_exit_slip_lists_endorse_deposit_and_return_steps()
    {
        await using var run = new Run();
        await run.SeedOpenItemAsync("1000.00");
        var endorsed = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-S-1" });
        var deposited = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-S-2" });
        var returned = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-S-3", Money = new MoneyText("250.50", Currency) });
        var collected = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-S-4" });
        var withdrawn = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-S-5" });
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.EndorseAsync(clerk.Context, Key("h4-endorse"),
                Endorse(endorsed.Id, "1"), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-deposit"),
                Change(deposited.Id, "1", CustomerInstrumentTransition.DepositForCollection, Bank), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-return"),
                Change(returned.Id, "1", CustomerInstrumentTransition.ReturnToCustomer, null), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.CollectAsync(clerk.Context, Key("h4-collect"),
                Collect(collected.Id, "1"), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-deposit-5"),
                Change(withdrawn.Id, "1", CustomerInstrumentTransition.DepositForCollection, Bank), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-withdraw-5"),
                Change(withdrawn.Id, "2", CustomerInstrumentTransition.WithdrawFromBank, null), CancellationToken.None)).Outcome);
        }

        await using var reader = run.Instruments("reader", Company);
        var slips = (ICustomerInstrumentListReader)reader.Service;
        var range = (From: new DateOnly(2026, 9, 1), To: new DateOnly(2026, 12, 31));

        var entry = await slips.SlipAuthorizedAsync(reader.Context,
            new(CustomerInstrumentSlipDirection.Entry, range.From, range.To), CancellationToken.None);
        Assert.Equal(CustomerInstrumentSlipOutcome.Found, entry.Outcome);
        // md.3: the five receipts and the withdrawal from the bank back into the portfolio.
        Assert.Equal(6, entry.Slip!.Lines.Count);
        Assert.Equal(5, entry.Slip.Lines.Count(line => line.Movement == CustomerInstrumentSlipMovement.Received));
        var back = Assert.Single(entry.Slip.Lines, line => line.Movement == CustomerInstrumentSlipMovement.WithdrawnFromBank);
        Assert.Equal((withdrawn.Id, "SENTETIK çek bankası"), (back.InstrumentId, back.CounterpartyName));
        Assert.Equal((6, "5250.50"), (entry.Slip.Totals.Single().Count, entry.Slip.Totals.Single().Amount.Money!.Amount));

        var exit = await slips.SlipAuthorizedAsync(reader.Context,
            new(CustomerInstrumentSlipDirection.Exit, range.From, range.To), CancellationToken.None);
        Assert.Equal(CustomerInstrumentSlipOutcome.Found, exit.Outcome);
        var byInstrument = exit.Slip!.Lines.ToDictionary(line => line.InstrumentId, line => line.Movement);
        Assert.Equal(new Dictionary<Guid, CustomerInstrumentSlipMovement>
        {
            [endorsed.Id] = CustomerInstrumentSlipMovement.Endorsed,
            [deposited.Id] = CustomerInstrumentSlipMovement.DepositedForCollection,
            [returned.Id] = CustomerInstrumentSlipMovement.ReturnedToCustomer,
            [withdrawn.Id] = CustomerInstrumentSlipMovement.DepositedForCollection,
        }, byInstrument);
        // The deposit names the bank account the reader may see; the collection is on neither slip.
        Assert.Equal("SENTETIK çek bankası", exit.Slip.Lines.Single(line => line.InstrumentId == deposited.Id).CounterpartyName);
        Assert.DoesNotContain(exit.Slip.Lines, line => line.InstrumentId == collected.Id);
        Assert.Equal((4, "3250.50"), (exit.Slip.Totals.Single().Count, exit.Slip.Totals.Single().Amount.Money!.Amount));

        // The range is the movement's business date: the receipts (2026-09-20) are outside a range after them; the
        // withdrawal (2026-09-25) is in it.
        var later = await slips.SlipAuthorizedAsync(reader.Context,
            new(CustomerInstrumentSlipDirection.Entry, new DateOnly(2026, 9, 21), range.To), CancellationToken.None);
        Assert.Equal((withdrawn.Id, CustomerInstrumentSlipMovement.WithdrawnFromBank),
            (Assert.Single(later.Slip!.Lines).InstrumentId, later.Slip.Lines[0].Movement));
        var none = await slips.SlipAuthorizedAsync(reader.Context,
            new(CustomerInstrumentSlipDirection.Entry, new DateOnly(2026, 9, 26), range.To), CancellationToken.None);
        Assert.Empty(none.Slip!.Lines);
        Assert.Empty(none.Slip.Totals);

        Assert.Equal(CustomerInstrumentSlipOutcome.Invalid, (await slips.SlipAuthorizedAsync(reader.Context,
            new(CustomerInstrumentSlipDirection.Exit, range.To, range.From), CancellationToken.None)).Outcome);
        Assert.Equal(CustomerInstrumentSlipOutcome.Invalid, (await slips.SlipAuthorizedAsync(reader.Context,
            new((CustomerInstrumentSlipDirection)7, range.From, range.To), CancellationToken.None)).Outcome);

        await using var denied = run.Instruments("denied", Company, permissions: new DenyAll());
        Assert.Equal(CustomerInstrumentSlipOutcome.Denied, (await ((ICustomerInstrumentListReader)denied.Service)
            .SlipAuthorizedAsync(denied.Context, new(CustomerInstrumentSlipDirection.Entry, range.From, range.To),
                CancellationToken.None)).Outcome);

        await using var blind = run.Instruments("blind", Company, permissions: new DenyAmount());
        var withheld = (await ((ICustomerInstrumentListReader)blind.Service).SlipAuthorizedAsync(blind.Context,
            new(CustomerInstrumentSlipDirection.Exit, range.From, range.To), CancellationToken.None)).Slip!;
        Assert.All(withheld.Lines, line => Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null),
            (line.Amount.Disclosure, line.Amount.Money)));
        Assert.Equal((4, (MoneyText?)null), (withheld.Totals.Single().Count, withheld.Totals.Single().Amount.Money));

        await using var foreign = run.Instruments("reader", OtherCompany);
        var foreignSlip = (await ((ICustomerInstrumentListReader)foreign.Service).SlipAuthorizedAsync(foreign.Context,
            new(CustomerInstrumentSlipDirection.Entry, range.From, range.To), CancellationToken.None)).Slip!;
        Assert.Empty(foreignSlip.Lines);
    }

    [Theory]
    [InlineData(null, CustomerInstrumentStatus.InPortfolio, false, CustomerInstrumentSlipMovement.Received)]
    [InlineData(null, CustomerInstrumentStatus.InPortfolio, true, null)]
    [InlineData(null, CustomerInstrumentStatus.Bounced, true, null)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Endorsed, false, CustomerInstrumentSlipMovement.Endorsed)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.AtBankForCollection, false, CustomerInstrumentSlipMovement.DepositedForCollection)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.ReturnedToCustomer, false, CustomerInstrumentSlipMovement.ReturnedToCustomer)]
    [InlineData(CustomerInstrumentStatus.Bounced, CustomerInstrumentStatus.ReturnedToCustomer, false, CustomerInstrumentSlipMovement.ReturnedToCustomer)]
    [InlineData(CustomerInstrumentStatus.Protested, CustomerInstrumentStatus.ReturnedToCustomer, true, CustomerInstrumentSlipMovement.ReturnedToCustomer)]
    [InlineData(CustomerInstrumentStatus.AtBankForCollection, CustomerInstrumentStatus.InPortfolio, false, CustomerInstrumentSlipMovement.WithdrawnFromBank)]
    [InlineData(CustomerInstrumentStatus.AtBankForCollection, CustomerInstrumentStatus.InPortfolio, true, CustomerInstrumentSlipMovement.WithdrawnFromBank)]
    [InlineData(null, CustomerInstrumentStatus.AtBankForCollection, true, null)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Collected, false, null)]
    [InlineData(CustomerInstrumentStatus.AtBankForCollection, CustomerInstrumentStatus.Collected, false, null)]
    [InlineData(CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Bounced, false, null)]
    [InlineData(CustomerInstrumentStatus.Endorsed, CustomerInstrumentStatus.EndorsementSettled, false, null)]
    [InlineData(CustomerInstrumentStatus.Endorsed, CustomerInstrumentStatus.Bounced, false, null)]
    public void A_movement_is_placed_on_the_entry_or_exit_slip_by_its_recorded_steps_only(
        CustomerInstrumentStatus? from, CustomerInstrumentStatus to, bool opening, CustomerInstrumentSlipMovement? expected)
    {
        Assert.Equal(expected, CustomerInstrumentListRules.MovementOf(from, to, opening));
        if (expected is { } movement)
        {
            Assert.Equal(movement is CustomerInstrumentSlipMovement.Received or CustomerInstrumentSlipMovement.WithdrawnFromBank
                ? CustomerInstrumentSlipDirection.Entry
                : CustomerInstrumentSlipDirection.Exit, CustomerInstrumentListRules.DirectionOf(movement));
        }
    }

    [Fact]
    public void The_footer_sums_exactly_per_currency_never_adds_currencies_and_refuses_a_broken_stored_value()
    {
        var other = Guid.Parse("23232323-2323-4232-8232-232323232323");
        FinanceExactDecimalText.TryParsePositive("70.5", out var seventy);
        var remaining = new Dictionary<Guid, FinanceExactDecimalText> { [Currency] = seventy };
        var totals = CustomerInstrumentListTotals.Build(
        [
            new(Currency, "0.10"), new(other, "5"), new(Currency, "0.20"), new(Currency, "99999999999999999999.7"),
        ], remaining, AmountDisclosure.Visible)!;
        // The remaining sum is written at the face value sum's scale; a currency without one is a real zero.
        Assert.Equal([(Currency, 3, "100000000000000000000.00", "70.50"), (other, 1, "5", "0")],
            totals.Select(total => (total.CurrencyId, total.Count, total.Amount.Money!.Amount, total.Remaining.Money!.Amount)));
        Assert.All(totals, total => Assert.Equal(total.CurrencyId, total.Amount.Money!.CurrencyId));
        Assert.All(totals, total => Assert.Equal(total.CurrencyId, total.Remaining.Money!.CurrencyId));

        // The rule could not answer: the remaining sum is Unavailable, the face value sum is still shown.
        var unread = Assert.Single(CustomerInstrumentListTotals.Build([new(Currency, "1")], null, AmountDisclosure.Visible)!);
        Assert.Equal(("1", AmountDisclosure.Unavailable, (MoneyText?)null),
            (unread.Amount.Money!.Amount, unread.Remaining.Disclosure, unread.Remaining.Money));

        Assert.Empty(CustomerInstrumentListTotals.Build([], remaining, AmountDisclosure.Visible)!);
        Assert.Null(CustomerInstrumentListTotals.Build([new(Currency, "-1")], remaining, AmountDisclosure.Visible));
        Assert.Null(CustomerInstrumentListTotals.Build([new(Currency, "1,5")], remaining, AmountDisclosure.Visible));
        Assert.Null(CustomerInstrumentListTotals.BuildSlip([new(Currency, "1,5")], AmountDisclosure.Visible));
        var redacted = Assert.Single(CustomerInstrumentListTotals.Build([new(Currency, "1")], remaining, AmountDisclosure.Redacted)!);
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null, AmountDisclosure.Redacted, (MoneyText?)null),
            (redacted.Amount.Disclosure, redacted.Amount.Money, redacted.Remaining.Disclosure, redacted.Remaining.Money));
        var slip = Assert.Single(CustomerInstrumentListTotals.BuildSlip([new(Currency, "1"), new(Currency, "2.5")], AmountDisclosure.Visible)!);
        Assert.Equal((2, "3.5"), (slip.Count, slip.Amount.Money!.Amount));
    }

    [Fact]
    public async Task The_remaining_sum_is_the_customer_risk_documentary_figure_and_leaves_an_opening_reversal_out()
    {
        // SINAN-CEVAP 7704604342 md.2 golden example: invoice 100, live bounced cheque 100, the customer pays 30 -> remaining 70.
        await using var run = new Run();
        var invoice = await run.SeedOpenItemAsync("100.00", FinanceOpenItemSourceKinds.OpeningReceivableInvoice);
        var bounced = await run.ReceiveAsync(Receive() with { SerialNumber = "SENTETIK-H4-KALAN-1", Money = new MoneyText("100.00", Currency) });
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-kalan-bounce"),
                Change(bounced.Id, "1", CustomerInstrumentTransition.Dishonour, null), CancellationToken.None)).Outcome);
        }

        // An opening instrument entered by mistake and reversed: listed under no-filter, never in the remaining sum.
        var reversed = await SeedOpeningAsync(run, CustomerInstrumentStatus.InPortfolio);
        await using (var db = run.Context(Company))
        {
            var row = await db.CustomerInstruments.SingleAsync(item => item.Id == reversed);
            row.Status = (int)CustomerInstrumentStatus.OpeningReversed;
            row.Version = 2;
            db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = reversed, Version = 2,
                FromStatus = (int)CustomerInstrumentStatus.InPortfolio, ToStatus = (int)CustomerInstrumentStatus.OpeningReversed,
                OccurredOn = OpeningDay, RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK",
            });
            await db.SaveChangesAsync();
        }

        async Task<CustomerInstrumentListTotal> FooterAsync()
        {
            await using var reader = run.Instruments("reader", Company);
            var page = (await ((ICustomerInstrumentListReader)reader.Service).ListAuthorizedAsync(reader.Context,
                CustomerInstrumentListFilter.None, null, CancellationToken.None)).Resource!;
            Assert.Contains(page.Items, item => item.Id == reversed);
            return page.Totals.Single();
        }

        var before = await FooterAsync();
        // #1377 review P2-2: the reversal is listed but in no footer figure; the bounced cheque is capped by the open invoice.
        Assert.Equal((1, "100.00", "100.00"), (before.Count, before.Amount.Money!.Amount, before.Remaining.Money!.Amount));
        Assert.Equal([100.00m], (await RiskAsync(run)).DocumentaryRisk!.Amounts.Select(amount => amount.Amount));

        // The customer pays 30 of the invoice: the same rule caps the bounced cheque at 70, the footer follows it.
        await using (var db = run.Context(Company))
        {
            var item = await db.OpenItems.SingleAsync(row => row.Id == invoice);
            item.OutstandingAmountText = "70.00";
            item.Version = 2;
            await db.SaveChangesAsync();
        }

        var after = await FooterAsync();
        Assert.Equal("70.00", after.Remaining.Money!.Amount);
        Assert.Equal([70.00m], (await RiskAsync(run)).DocumentaryRisk!.Amounts.Select(amount => amount.Amount));

        // Asked for explicitly (status filter OpeningReversed): their count and face value, and nothing remains of them.
        await using var filtered = run.Instruments("reader", Company);
        var only = (await ((ICustomerInstrumentListReader)filtered.Service).ListAuthorizedAsync(filtered.Context,
            new(null, null, CustomerInstrumentStatus.OpeningReversed, null), null, CancellationToken.None)).Resource!;
        Assert.Equal((1, "1000.00", "0.00"), (only.Totals.Single().Count, only.Totals.Single().Amount.Money!.Amount,
            only.Totals.Single().Remaining.Money!.Amount));
        // Any other status filter leaves it out like no filter does.
        var inPortfolio = (await ((ICustomerInstrumentListReader)filtered.Service).ListAuthorizedAsync(filtered.Context,
            new(null, null, CustomerInstrumentStatus.InPortfolio, null), null, CancellationToken.None)).Resource!;
        Assert.Empty(inPortfolio.Items);
        Assert.Empty(inPortfolio.Totals);

        // #1377 review P2-1 (b): an internal page walker reads the rows without any footer.
        var walked = (await ((ICustomerInstrumentListReader)filtered.Service).ListPageAuthorizedAsync(filtered.Context,
            CustomerInstrumentListFilter.None, null, CancellationToken.None)).Resource!;
        Assert.Equal(2, walked.Items.Count);
        Assert.Empty(walked.Totals);
        var unfiltered = (await filtered.Service.ListAuthorizedAsync(filtered.Context, null, CancellationToken.None)).Resource!;
        Assert.Equal((2, 0), (unfiltered.Items.Count, unfiltered.Totals.Count));
    }

    [Fact]
    public void A_filtered_list_binds_its_cursor_ordering_to_a_digest_and_the_unfiltered_list_keeps_the_portfolio_ordering()
    {
        Assert.Equal("receivedAtUtc desc, id desc", CustomerInstrumentService.ListOrdering(CustomerInstrumentListFilter.None));
        var bank = CustomerInstrumentService.ListOrdering(new(null, null, null, "SENTETIK Gizli Banka"));
        Assert.DoesNotContain("SENTETIK", bank, StringComparison.Ordinal);
        Assert.NotEqual(bank, CustomerInstrumentService.ListOrdering(new(null, null, null, "SENTETIK Gizli Bankası")));
        Assert.NotEqual(CustomerInstrumentService.ListOrdering(new(new DateOnly(2026, 1, 1), null, null, null)),
            CustomerInstrumentService.ListOrdering(new(null, new DateOnly(2026, 1, 1), null, null)));
    }
}
