using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 inceleme + inceleme over real SQL and the REAL
/// endorse, endorsement allocation, release, settle-endorsement and dishonour commands: a 1 000 invoice paid 600 by an endorsed
/// cheque's allocation and 400 by a bank receipt, then returned. The cash cover's collected money — the refund cap's and the
/// cash-shipment gate's Finance figure — counts the return advance only up to what the ACTIVE allocations on the invoice really
/// collected (approved receipts, endorsements settled by the endorsee with a verifying document, FNS-D276); a released allocation (dishonour or explicit release) is
/// neither counted nor deducted. SYNTHETIC: the bank receipts, their allocations and the finalized return credit are written
/// as their owners write them. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_cover_return_advance_counts_an_endorsed_part_only_once_the_endorsee_collected_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var paid = await PartlyEndorsedInvoiceAsync(run, owners, "advance-settle");
        await CashReturnAsync(run, owners, paid, "0");

        // Ciro (Endorsed, active): only the 400 bank money is collected; the 600 endorsed part gives no refund or shipment right.
        Assert.Equal("400", await CashCoverCollectedAsync(run, owners));
        await ChangeInstrumentAsync(run, owners, paid.Instrument, "advance-settle-settle", CustomerInstrumentTransition.SettleEndorsement,
            new DateOnly(2026, 10, 15), CustomerInstrumentStatus.EndorsementSettled);

        // The endorsee collected it (verified, FNS-D276): the whole 1 000 advance is money now, and so is the cheque's
        // unallocated 400 (face 1 000 − 600 allocated) — one shared rule: Settled + verified + unallocated → 1 400.
        Assert.Equal("1400", await CashCoverCollectedAsync(run, owners));
    }

    [SqlServerFact]
    public async Task Cash_cover_return_advance_never_counts_the_endorsed_part_of_a_dishonoured_cheque()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var paid = await PartlyEndorsedInvoiceAsync(run, owners, "advance-bounce");
        await CashReturnAsync(run, owners, paid, "0");
        Assert.Equal("400", await CashCoverCollectedAsync(run, owners));
        await DishonourAsync(run, owners, paid, "advance-bounce");

        // (4) Karşılıksız AFTER the return: the 600 never collected; only the active 400 bank allocation counts.
        Assert.Equal("400", await CashCoverCollectedAsync(run, owners));
    }

    [SqlServerFact]
    public async Task Cash_cover_return_advance_after_a_dishonoured_cheque_was_paid_again_by_bank_counts_the_whole_payment()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);

        // (1) Dishonoured BEFORE the return, the re-opened 600 paid again by bank, then a full return: 400 + 600 → 1 000.
        var full = await PartlyEndorsedInvoiceAsync(run, owners, "repaid-full");
        await DishonourAsync(run, owners, full, "repaid-full");
        await BankPaysAsync(run, owners, full.Item, "600.00");
        await CashReturnAsync(run, owners, full, "0");
        Assert.Equal("1000", await CashCoverCollectedAsync(run, owners));
    }

    [SqlServerFact]
    public async Task Cash_cover_return_advance_after_a_dishonoured_cheque_counts_only_what_was_paid_again()
    {
        await using var run = await Run.StartAsync();

        // (2) Dishonoured, never paid again: the return applies 600 to the re-opened item, the 400 advance is all collected.
        var none = Owners.For(CompanyA);
        var unpaid = await PartlyEndorsedInvoiceAsync(run, none, "repaid-none");
        await DishonourAsync(run, none, unpaid, "repaid-none");
        await CashReturnAsync(run, none, unpaid, "600.00");
        Assert.Equal("400", await CashCoverCollectedAsync(run, none));

        // (3) Dishonoured, 200 paid again: the return applies 400, the 600 advance = 400 + 200 collected.
        var part = Owners.For(CompanyA);
        var partly = await PartlyEndorsedInvoiceAsync(run, part, "repaid-part", "SENTETIK-CEK-SQL-REPAID-PART");
        await DishonourAsync(run, part, partly, "repaid-part");
        await BankPaysAsync(run, part, partly.Item, "200.00");
        await CashReturnAsync(run, part, partly, "400.00");
        Assert.Equal("600", await CashCoverCollectedAsync(run, part));
    }

    [SqlServerFact]
    public async Task Cash_cover_return_advance_after_an_endorsement_allocation_released_before_the_return_counts_the_bank_payment()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);

        // (5) The endorsement allocation released by command BEFORE the return, the 600 paid by bank, then a full return → 1 000.
        var paid = await PartlyEndorsedInvoiceAsync(run, owners, "released-first");
        var itemVersion = await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @i", ("@i", paid.Item));
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ReleaseAsync(scope.Context, Key("released-first-release"),
                new ReleaseCustomerInstrumentAllocationRequest(paid.Allocation, "1",
                    itemVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "SENTETIK yanlış dağıtım",
                    new DateOnly(2026, 9, 30)), CancellationToken.None)).Outcome);
        }

        Assert.Equal("600.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
            ("@i", paid.Item)));
        await BankPaysAsync(run, owners, paid.Item, "600.00");
        await CashReturnAsync(run, owners, paid, "0");
        Assert.Equal("1000", await CashCoverCollectedAsync(run, owners));
    }

    private sealed record PaidInvoice(Guid Invoice, Guid Item, Guid Instrument, Guid Allocation);

    /// <summary>
    /// The 1 000 invoice: 600 by the REAL endorsement allocation of an endorsed cheque, 400 by a bank receipt's allocation (as the
    /// allocation service writes it); the item is closed.
    /// </summary>
    private static async Task<PaidInvoice> PartlyEndorsedInvoiceAsync(Run run, Owners owners, string key, string? serial = null)
    {
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners, serial);
        var item = invoice.Installments[0].OpenItemId;
        var allocation = Guid.NewGuid();
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key(key + "-allocate"),
                new CreateCustomerInstrumentAllocationRequest(allocation, instrument.Id, "2", item, "1", "600.00",
                    "SENTETIK ciro dağıtımı", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        await BankPaysAsync(run, owners, item, "400.00");
        Assert.Equal(FinanceOpenItemStatuses.Closed, await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i",
            ("@i", item)));
        return new PaidInvoice(invoice.InvoiceId, item, instrument.Id, allocation);
    }

    /// <summary>A recorded bank receipt fully allocated to the item (as the allocation service writes it); the item is lowered.</summary>
    private static async Task BankPaysAsync(Run run, Owners owners, Guid item, string amount)
    {
        var day = new DateOnly(2026, 9, 29);
        var now = DateTimeOffset.UtcNow;
        var receipt = Guid.NewGuid();
        await using (var db = run.Context(CompanyA))
        {
            db.ReceiptDrafts.Add(new()
            {
                Id = receipt, CompanyId = CompanyA, Version = 1, PartyId = owners.Party, CompanyAccountId = owners.Account,
                CurrencyId = Currency, TreasuryAccountId = owners.Bank, AmountText = amount, ProfileId = "SENTETIK",
                ProfileVersion = "1", OccurredOn = day, Stage = ReceiptStages.Recorded, RecordedAtUtc = now, RecordedBy = run.Actor,
                CreatedAtUtc = now, CreatedBy = run.Actor, UpdatedAtUtc = now, UpdatedBy = run.Actor, TreasuryKind = TreasuryKinds.Bank,
            });
            db.MoneyEvents.Add(new()
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = receipt, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
                PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Currency, TreasuryAccountId = owners.Bank,
                AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = day, RecordedAtUtc = now,
                RecordedBy = run.Actor, CorrelationId = run.Correlation, TreasuryKind = TreasuryKinds.Bank,
            });
            db.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = CompanyA, SourceId = receipt, CurrencyId = Currency, OriginalAmountText = amount,
                UnallocatedAmountText = "0.00", Version = 1, UpdatedBy = run.Actor, UpdatedAtUtc = now,
            });
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = receipt, OpenItemId = item, CurrencyId = Currency,
                AmountText = amount, Reason = "SENTETIK banka eşleme", Status = FinanceAllocationStatuses.Active, Version = 1,
                CreatedBy = run.Actor, CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }

        await LowerItemAsync(run, item, amount);
    }

    /// <summary>
    /// A FINALIZED 1 000 return credit on the invoice as Finance's acceptance writes it: <paramref name="applied"/> lowers the
    /// still open item (its reduction row), the rest is advance.
    /// </summary>
    private static async Task CashReturnAsync(Run run, Owners owners, PaidInvoice paid, string applied)
    {
        var appliedAmount = decimal.Parse(applied, System.Globalization.CultureInfo.InvariantCulture);
        var advance = (1000m - appliedAmount).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        var credit = Guid.NewGuid();
        await using (var db = run.Context(CompanyA))
        {
            db.CustomerReturnCredits.Add(new FinanceCustomerReturnCreditRow
            {
                Id = credit, CompanyId = CompanyA, SourceKind = "official.customer-return-invoice.v1", DocumentId = Guid.NewGuid(),
                DocumentVersion = "1", OriginalInvoiceId = paid.Invoice, OriginalInvoiceVersion = "1", PartyId = owners.Party,
                CompanyAccountId = owners.Account, CurrencyId = Currency, AmountText = "1000.00", AppliedAmountText = applied,
                AdvanceAmountText = advance, BusinessDate = new DateOnly(2026, 10, 1),
                IdempotencyKeyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(credit.ToByteArray())).ToLowerInvariant(),
                PayloadHash = new string('c', 64), ActorId = run.Actor, ResultJson = "{}", CorrelationId = $"SENTETIK-return-{credit:N}",
                AcceptedAtUtc = DateTimeOffset.UtcNow,
            });
            if (appliedAmount > 0m)
            {
                db.CustomerReturnCreditItems.Add(new FinanceCustomerReturnCreditItemRow
                {
                    CompanyId = CompanyA, CreditId = credit, OpenItemId = paid.Item, ReducedAmountText = applied,
                });
            }

            await db.SaveChangesAsync();
        }

        if (appliedAmount > 0m) await LowerItemAsync(run, paid.Item, applied);
        Assert.Equal("0.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
            ("@i", paid.Item)));
    }

    private static async Task LowerItemAsync(Run run, Guid item, string amount) =>
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE finance.OpenItems SET OutstandingAmountText = CAST(CAST(OutstandingAmountText AS decimal(19, 2)) "
            + "- CAST(@a AS decimal(19, 2)) AS varchar(40)), "
            + "[Status] = CASE WHEN CAST(OutstandingAmountText AS decimal(19, 2)) = CAST(@a AS decimal(19, 2)) THEN @closed ELSE [Status] END, "
            + "Version = Version + 1 WHERE Id = @i AND CAST(OutstandingAmountText AS decimal(19, 2)) >= CAST(@a AS decimal(19, 2)); "
            + "SELECT @@ROWCOUNT", ("@i", item), ("@a", amount), ("@closed", FinanceOpenItemStatuses.Closed)));

    private static async Task DishonourAsync(Run run, Owners owners, PaidInvoice paid, string key)
    {
        await ChangeInstrumentAsync(run, owners, paid.Instrument, key + "-bounce", CustomerInstrumentTransition.Dishonour,
            new DateOnly(2026, 10, 20), CustomerInstrumentStatus.Bounced);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE Id = @i AND [Status] = 2 AND ReleaseKind = 2",
            ("@i", paid.Allocation)));
    }

    private static async Task ChangeInstrumentAsync(Run run, Owners owners, Guid instrument, string key,
        CustomerInstrumentTransition transition, DateOnly on, CustomerInstrumentStatus expected)
    {
        var version = await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument));
        await using var scope = run.Instruments(CompanyA, owners);
        var changed = await scope.Service.ChangeStatusAsync(scope.Context, Key(key), new CustomerInstrumentStatusChangeRequest(instrument,
            version.ToString(System.Globalization.CultureInfo.InvariantCulture), transition, on, null,
            transition == CustomerInstrumentTransition.RevokeEndorsementSettlement ? "SENTETIK teyit geri alındı" : null,
            // FNS-D276: a settlement carries the document that verifies the endorsee's collection (the one "collected" rule).
            transition == CustomerInstrumentTransition.SettleEndorsement
                ? SettlementEvidence($"SENTETIK-RETURN-ADV-{key}", on) : null), CancellationToken.None);
        Assert.Equal((CommandOutcome.Succeeded, expected), (changed.Outcome, changed.Resource!.Status));
    }
}
