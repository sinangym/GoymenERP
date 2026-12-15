using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// H-4 (çek/senet listesi) on a REAL SQL Server: the due / status / bank filters and the per-currency footer are
/// translated to SQL and run over every matching row of the reading company only (company B's instruments with the same
/// bank and due dates are never listed or summed), a cursor stays bound to its filter, and the entry / exit slips read
/// the recorded movements by business date per company. SENTETIK data only.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_list_filters_and_footer_run_in_SQL_for_the_reading_company_only()
    {
        await using var run = await Run.StartAsync();
        var a = Owners.For(CompanyA);
        var b = Owners.For(CompanyB);
        await run.SeedApprovedBankAccountAsync(a);
        await run.SeedApprovedBankAccountAsync(b);
        var first = await run.ReceiveAsync(a, Receive(a) with
        {
            SerialNumber = "SENTETIK-H4-SQL-1", BankName = "SENTETIK Alfa Bankası", DueOn = new DateOnly(2026, 11, 2),
            Money = new MoneyText("100.25", Currency),
        });
        await run.ReceiveAsync(a, Receive(a) with
        {
            SerialNumber = "SENTETIK-H4-SQL-2", BankName = "SENTETIK Beta Bankası", DueOn = new DateOnly(2026, 11, 20),
            Money = new MoneyText("200.50", Currency),
        });
        await run.ReceiveAsync(a, Receive(a) with
        {
            Kind = CustomerInstrumentKind.PromissoryNote, SerialNumber = "SENTETIK-H4-SQL-3", BankName = null, BranchName = null,
            DueOn = new DateOnly(2026, 12, 5), Money = new MoneyText("300.00", Currency),
        });
        // Company B: the same bank and due date, never in company A's answer.
        await run.ReceiveAsync(b, Receive(b) with
        {
            SerialNumber = "SENTETIK-H4-SQL-B", BankName = "SENTETIK Beta Bankası", DueOn = new DateOnly(2026, 11, 20),
            Money = new MoneyText("999.00", Currency),
        });
        await using (var clerk = run.Instruments(CompanyA, a))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-sql-deposit"),
                new CustomerInstrumentStatusChangeRequest(first.Id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 9, 25), a.Bank, null), CancellationToken.None)).Outcome);
        }

        async Task<CustomerInstrumentPage> PageAsync(Guid company, Owners owners, CustomerInstrumentListFilter filter,
            string? cursor = null)
        {
            await using var reader = run.Instruments(company, owners, correlation: $"h4-list-{Guid.NewGuid():N}");
            var result = await ((ICustomerInstrumentListReader)reader.Service).ListAuthorizedAsync(reader.Context, filter, cursor,
                CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, result.Outcome);
            return result.Resource!;
        }

        var all = await PageAsync(CompanyA, a, CustomerInstrumentListFilter.None);
        Assert.Equal(3, all.Items.Count);
        Assert.All(all.Items, item => Assert.Equal(CompanyA, item.CompanyId));
        Assert.Equal((Currency, 3, "600.75", "600.75"), (all.Totals.Single().CurrencyId, all.Totals.Single().Count,
            all.Totals.Single().Amount.Money!.Amount, all.Totals.Single().Remaining.Money!.Amount));

        var november = await PageAsync(CompanyA, a, new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), null, null));
        Assert.Equal(["SENTETIK-H4-SQL-2", "SENTETIK-H4-SQL-1"], november.Items.Select(item => item.SerialNumber));
        Assert.Equal((2, "300.75"), (november.Totals.Single().Count, november.Totals.Single().Amount.Money!.Amount));

        var beta = await PageAsync(CompanyA, a, new(null, null, CustomerInstrumentStatus.InPortfolio, "Beta"));
        Assert.Equal("SENTETIK-H4-SQL-2", Assert.Single(beta.Items).SerialNumber);
        Assert.Equal((1, "200.50"), (beta.Totals.Single().Count, beta.Totals.Single().Amount.Money!.Amount));

        var atBank = await PageAsync(CompanyA, a, new(null, null, CustomerInstrumentStatus.AtBankForCollection, null));
        Assert.Equal(first.Id, Assert.Single(atBank.Items).Id);

        // A bank fragment with LIKE wildcards is matched as text, not as a pattern (#1377 review P3-2: %, _ and [).
        foreach (var pattern in new[] { "%", "_", "[", "[A-Z]", "SENTETIK_Alfa" })
        {
            var wildcard = await PageAsync(CompanyA, a, new(null, null, null, pattern));
            Assert.True(wildcard.Items.Count == 0 && wildcard.Totals.Count == 0, pattern);
        }

        var companyB = await PageAsync(CompanyB, b, new(null, null, null, "Beta"));
        Assert.Equal("SENTETIK-H4-SQL-B", Assert.Single(companyB.Items).SerialNumber);
        Assert.Equal((1, "999.00", "999.00"), (companyB.Totals.Single().Count, companyB.Totals.Single().Amount.Money!.Amount,
            companyB.Totals.Single().Remaining.Money!.Amount));

        // A filtered cursor is not read under another filter, and another company never reads it.
        for (var index = 0; index < 50; index++)
        {
            await run.ReceiveAsync(a, Receive(a) with { SerialNumber = $"SENTETIK-H4-SQL-P-{index:D2}", Money = new MoneyText("1.00", Currency) });
        }

        var inPortfolio = new CustomerInstrumentListFilter(null, null, CustomerInstrumentStatus.InPortfolio, null);
        var page = await PageAsync(CompanyA, a, inPortfolio);
        Assert.Equal((52, "550.50"), (page.Totals.Single().Count, page.Totals.Single().Amount.Money!.Amount));
        var rest = await PageAsync(CompanyA, a, inPortfolio, page.NextCursor);
        Assert.Equal(52, page.Items.Count + rest.Items.Count);
        Assert.Empty(page.Items.Select(item => item.Id).Intersect(rest.Items.Select(item => item.Id)));
        await using (var reader = run.Instruments(CompanyA, a))
        {
            Assert.Equal(ReadOutcome.NotFound, (await ((ICustomerInstrumentListReader)reader.Service).ListAuthorizedAsync(
                reader.Context, CustomerInstrumentListFilter.None, page.NextCursor, CancellationToken.None)).Outcome);
        }

        await using (var foreign = run.Instruments(CompanyB, b))
        {
            Assert.Equal(ReadOutcome.NotFound, (await ((ICustomerInstrumentListReader)foreign.Service).ListAuthorizedAsync(
                foreign.Context, inPortfolio, page.NextCursor, CancellationToken.None)).Outcome);
        }
    }

    [SqlServerFact]
    public async Task The_entry_and_exit_slips_read_recorded_movements_by_business_date_for_the_reading_company_only()
    {
        await using var run = await Run.StartAsync();
        var a = Owners.For(CompanyA);
        var b = Owners.For(CompanyB);
        await run.SeedApprovedBankAccountAsync(a);
        await run.SeedApprovedBankAccountAsync(b);
        var deposited = await run.ReceiveAsync(a, Receive(a) with { SerialNumber = "SENTETIK-H4-SLIP-1" });
        var returned = await run.ReceiveAsync(a, Receive(a) with { SerialNumber = "SENTETIK-H4-SLIP-2", Money = new MoneyText("250.50", Currency) });
        await run.ReceiveAsync(a, Receive(a) with { SerialNumber = "SENTETIK-H4-SLIP-3" });
        var foreignInstrument = await run.ReceiveAsync(b, Receive(b) with { SerialNumber = "SENTETIK-H4-SLIP-B" });
        await using (var clerk = run.Instruments(CompanyA, a))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-slip-deposit"),
                new CustomerInstrumentStatusChangeRequest(deposited.Id, "1", CustomerInstrumentTransition.DepositForCollection,
                    new DateOnly(2026, 9, 25), a.Bank, null), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-slip-return"),
                new CustomerInstrumentStatusChangeRequest(returned.Id, "1", CustomerInstrumentTransition.ReturnToCustomer,
                    new DateOnly(2026, 9, 30), null, null), CancellationToken.None)).Outcome);
            // md.3: taken back from the bank into the portfolio — an entry.
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("h4-slip-withdraw"),
                new CustomerInstrumentStatusChangeRequest(deposited.Id, "2", CustomerInstrumentTransition.WithdrawFromBank,
                    new DateOnly(2026, 9, 28), null, null), CancellationToken.None)).Outcome);
        }

        await using (var foreignClerk = run.Instruments(CompanyB, b))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await foreignClerk.Service.ChangeStatusAsync(foreignClerk.Context,
                Key("h4-slip-b-deposit"), new CustomerInstrumentStatusChangeRequest(foreignInstrument.Id, "1",
                    CustomerInstrumentTransition.DepositForCollection, new DateOnly(2026, 9, 25), b.Bank, null),
                CancellationToken.None)).Outcome);
        }

        async Task<CustomerInstrumentSlipView> SlipAsync(CustomerInstrumentSlipDirection direction, DateOnly from, DateOnly to)
        {
            await using var reader = run.Instruments(CompanyA, a, correlation: $"h4-slip-{Guid.NewGuid():N}");
            var result = await ((ICustomerInstrumentListReader)reader.Service).SlipAuthorizedAsync(reader.Context,
                new(direction, from, to), CancellationToken.None);
            Assert.Equal(CustomerInstrumentSlipOutcome.Found, result.Outcome);
            return result.Slip!;
        }

        var entry = await SlipAsync(CustomerInstrumentSlipDirection.Entry, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30));
        Assert.Equal([
                ("SENTETIK-H4-SLIP-1", CustomerInstrumentSlipMovement.Received, new DateOnly(2026, 9, 20)),
                ("SENTETIK-H4-SLIP-2", CustomerInstrumentSlipMovement.Received, new DateOnly(2026, 9, 20)),
                ("SENTETIK-H4-SLIP-3", CustomerInstrumentSlipMovement.Received, new DateOnly(2026, 9, 20)),
                ("SENTETIK-H4-SLIP-1", CustomerInstrumentSlipMovement.WithdrawnFromBank, new DateOnly(2026, 9, 28)),
            ],
            entry.Lines.Select(line => (line.SerialNumber, line.Movement, line.OccurredOn)));
        // The withdrawal names the bank it came back from.
        Assert.Equal("SENTETIK çek bankası", entry.Lines[3].CounterpartyName);
        Assert.Equal((4, "3250.50"), (entry.Totals.Single().Count, entry.Totals.Single().Amount.Money!.Amount));

        var exit = await SlipAsync(CustomerInstrumentSlipDirection.Exit, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30));
        Assert.Equal([(deposited.Id, CustomerInstrumentSlipMovement.DepositedForCollection, new DateOnly(2026, 9, 25)),
                (returned.Id, CustomerInstrumentSlipMovement.ReturnedToCustomer, new DateOnly(2026, 9, 30))],
            exit.Lines.Select(line => (line.InstrumentId, line.Movement, line.OccurredOn)));
        Assert.Equal("SENTETIK çek bankası", exit.Lines[0].CounterpartyName);
        Assert.Equal((2, "1250.50"), (exit.Totals.Single().Count, exit.Totals.Single().Amount.Money!.Amount));

        // The range bounds the movement's business date (inclusive).
        var lastDay = await SlipAsync(CustomerInstrumentSlipDirection.Exit, new DateOnly(2026, 9, 30), new DateOnly(2026, 9, 30));
        Assert.Equal(returned.Id, Assert.Single(lastDay.Lines).InstrumentId);
        var before = await SlipAsync(CustomerInstrumentSlipDirection.Exit, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 24));
        Assert.Empty(before.Lines);
        Assert.Empty(before.Totals);
    }
    [SqlServerFact]
    public async Task The_footer_remaining_sum_is_the_sales_risk_documentary_figure_and_leaves_an_opening_reversal_out()
    {
        // SINAN-CEVAP 7704604342 md.2 golden example: invoice 100, live bounced cheque 100, the customer pays 30 -> remaining 70,
        // the same figure the Sales risk reads by the one documentary-risk rule.
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var invoice = await SeedOpeningInvoiceAsync(run, owners, "100.00");
        var bounced = await run.ReceiveAsync(owners, Receive(owners) with
        {
            SerialNumber = "SENTETIK-H4-KALAN-SQL-1", Money = new MoneyText("100.00", Currency),
        });
        await DishonourAsync(run, owners, bounced.Id, new DateOnly(2026, 12, 2), "h4-kalan-bounce");
        var reversed = await SeedOpeningChequeAsync(run, owners, "SENTETIK-H4-KALAN-ACILIS-TERS", "500.00");
        await using (var db = run.Context(CompanyA))
        {
            var row = await db.CustomerInstruments.SingleAsync(item => item.Id == reversed);
            row.Status = (int)CustomerInstrumentStatus.OpeningReversed;
            row.Version = 2;
            row.UpdatedAtUtc = DateTimeOffset.UtcNow;
            db.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = reversed, Version = 2,
                FromStatus = (int)CustomerInstrumentStatus.InPortfolio, ToStatus = (int)CustomerInstrumentStatus.OpeningReversed,
                OccurredOn = new DateOnly(2026, 9, 1), RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = "SENTETIK-acilis-ters",
            });
            await db.SaveChangesAsync();
        }

        async Task<CustomerInstrumentListTotal> FooterAsync()
        {
            await using var reader = run.Instruments(CompanyA, owners, correlation: $"h4-kalan-{Guid.NewGuid():N}");
            var page = (await ((ICustomerInstrumentListReader)reader.Service).ListAuthorizedAsync(reader.Context,
                CustomerInstrumentListFilter.None, null, CancellationToken.None)).Resource!;
            Assert.Contains(page.Items, item => item.Id == reversed);
            return page.Totals.Single();
        }

        async Task<decimal> SalesDocumentaryAsync()
        {
            await using var read = run.Context(CompanyA);
            var company = new CompanyContext();
            company.Set(CompanyA);
            var risk = await new FinanceSalesPartyRiskReadPortV1(read, company).ReadPartyRiskAsync(owners.Party, owners.Account);
            return Assert.Single(risk.DocumentaryRisk!.Amounts).Amount;
        }

        var before = await FooterAsync();
        // #1377 review P2-2: the opening reversal (500) is listed but in no footer figure.
        Assert.Equal((1, "100.00", "100.00"), (before.Count, before.Amount.Money!.Amount, before.Remaining.Money!.Amount));
        Assert.Equal(100.00m, await SalesDocumentaryAsync());

        var payment = await CollectAsync(run, owners, "SENTETIK-H4-KALAN-TAHSIL", "30.00", "h4-kalan-pay");
        Assert.Equal(CommandOutcome.Succeeded,
            (await AllocateAsync(run, payment, invoice, "1", "30.00", "h4-kalan-pay", new DateOnly(2026, 12, 6))).Outcome);

        var after = await FooterAsync();
        Assert.Equal("70.00", after.Remaining.Money!.Amount);
        Assert.Equal(70.00m, await SalesDocumentaryAsync());

        // Asked for explicitly: the reversal's count and face value, nothing remaining.
        await using (var reader = run.Instruments(CompanyA, owners))
        {
            var only = (await ((ICustomerInstrumentListReader)reader.Service).ListAuthorizedAsync(reader.Context,
                new(null, null, CustomerInstrumentStatus.OpeningReversed, null), null, CancellationToken.None)).Resource!;
            Assert.Equal((reversed, 1, "500.00", "0.00"), (Assert.Single(only.Items).Id, only.Totals.Single().Count,
                only.Totals.Single().Amount.Money!.Amount, only.Totals.Single().Remaining.Money!.Amount));
        }

        // Without the amount grant the remaining sum is withheld like every amount.
        await using var blind = run.Instruments(CompanyA, owners, permissions: new DenyAmount());
        var withheld = (await ((ICustomerInstrumentListReader)blind.Service).ListAuthorizedAsync(blind.Context,
            CustomerInstrumentListFilter.None, null, CancellationToken.None)).Resource!.Totals.Single();
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null), (withheld.Remaining.Disclosure, withheld.Remaining.Money));
    }
}
