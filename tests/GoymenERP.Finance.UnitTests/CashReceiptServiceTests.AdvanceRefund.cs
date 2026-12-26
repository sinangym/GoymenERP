using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D263 through the real receipt service, in memory: the shape of a receipt's purpose and the advance it names.</summary>
public sealed partial class CashReceiptServiceTests
{
    [Fact]
    public async Task A_receipt_purpose_names_an_advance_exactly_when_the_money_is_its_refund()
    {
        await using var run = new Run();
        var advance = await run.SeedAdvanceAsync("200.00");
        async Task<string> RefusedAsync(ManualReceiptPurposeV1? purpose, Guid? named, PosCollectionInput? pos = null)
        {
            await using var receipts = run.Receipts(Cashier);
            var refused = await receipts.Service.DraftSaveAsync(receipts.Context, Key($"purpose-{Guid.NewGuid():N}"),
                WithPurpose(purpose, named, pos), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            return Assert.Single(refused.Issues).Code;
        }

        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceRequired, await RefusedAsync(ManualReceiptPurposeV1.SupplierAdvanceRefund, null));
        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceNotAllowed, await RefusedAsync(ManualReceiptPurposeV1.CustomerReceipt, advance));
        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceNotAllowed, await RefusedAsync(null, advance));
        Assert.Equal(ManualReceiptPurposeCodesV1.PosNotAllowed, await RefusedAsync(ManualReceiptPurposeV1.SupplierAdvanceRefund, advance,
            new PosCollectionInput("1.00", PosCommissionBearer.Company)));
        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceNotFound,
            await RefusedAsync(ManualReceiptPurposeV1.SupplierAdvanceRefund, Guid.NewGuid()));
        await using var db = run.Context();
        Assert.Empty(await db.ReceiptDrafts.ToListAsync());
    }

    [Fact]
    public async Task A_marked_refund_freezes_at_most_what_the_advance_has_left_and_a_used_up_advance_is_refused()
    {
        // Advance 200.00; 150.00 is paid back, then 80.00 names the same advance: only 50.00 of it is that refund.
        await using var run = new Run();
        var advance = await run.SeedAdvanceAsync("200.00");
        var first = await run.RecordRefundAsync(advance, "150.00", "first");
        var second = await run.RecordRefundAsync(advance, "80.00", "second");
        Assert.Equal(("150.00", "50.00"), (first.AdvanceRefund!.Money!.Amount, second.AdvanceRefund!.Money!.Amount));
        Assert.Equal((ManualReceiptPurposeV1.SupplierAdvanceRefund, (Guid?)advance), (second.Purpose, second.RefundsAdvanceId));

        await using var receipts = run.Receipts(Cashier);
        var refused = await receipts.Service.DraftSaveAsync(receipts.Context, Key("used-up"),
            WithPurpose(ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, null, "1.00"), CancellationToken.None);
        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceUsedUp, Assert.Single(refused.Issues).Code);
    }

    [Fact]
    public async Task A_customer_receipt_beside_an_open_advance_stands_only_with_the_present_total_confirmed()
    {
        // FNS-D263 (a)/(b): the open 200.00 is shown and confirmed; who chose and what they confirmed stay on the receipt.
        await using var run = new Run();
        await run.SeedAdvanceAsync("200.00");
        async Task<CommandResult> SaveAsync(string? confirmed, string key)
        {
            await using var receipts = run.Receipts(Cashier);
            var request = WithPurpose(ManualReceiptPurposeV1.CustomerReceipt, null);
            return await receipts.Service.DraftSaveAsync(receipts.Context, Key(key),
                request with { Preparation = request.Preparation with { ConfirmedOpenAdvance = confirmed } }, CancellationToken.None);
        }

        Assert.Equal(ManualReceiptPurposeCodesV1.ConfirmationRequired, Assert.Single((await SaveAsync(null, "none")).Issues).Code);
        Assert.Equal(ManualReceiptPurposeCodesV1.ConfirmationChanged, Assert.Single((await SaveAsync("199.99", "other")).Issues).Code);
        var saved = await SaveAsync("200.00", "seen");
        Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
        Assert.Equal((Cashier, "200.00"), (saved.Resource!.PurposeChosenBy, saved.Resource.ConfirmedOpenAdvance!.Money!.Amount));

        // Another advance is paid before the receipt is recorded: the old confirmation no longer stands, nothing is written.
        await run.SeedAdvanceAsync("50.00");
        await using var recorder = run.Receipts(Cashier);
        var refused = await recorder.Service.RecordAsync(recorder.Context, Key("record-changed"),
            new RecordRequest(saved.Resource.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
        Assert.Equal(ManualReceiptPurposeCodesV1.ConfirmationChanged, Assert.Single(refused.Issues).Code);
        await using var db = run.Context();
        Assert.Empty(await db.MoneyEvents.ToListAsync());

        var detail = await recorder.Service.DetailAuthorizedAsync(recorder.Context, new SourceDetailRequest(saved.Resource.Source.Id),
            CancellationToken.None);
        Assert.Equal(("200.00", "250.00"),
            (detail.Resource!.ConfirmedOpenAdvance!.Money!.Amount, detail.Resource.OpenAdvance!.Money!.Amount));

        var offered = await ((IReceiptOpenAdvanceReader)recorder.Service).OpenAdvancesAsync(recorder.Context, Party, Account, Currency,
            CancellationToken.None);
        Assert.Equal(("250.00", 2), (offered.Resource!.Total.Money!.Amount, offered.Resource.Items.Count));
    }

    [Fact]
    public async Task The_open_advances_are_offered_to_who_may_save_a_receipt_and_their_amounts_to_who_may_read_amounts()
    {
        await using var run = new Run();
        await run.SeedAdvanceAsync("200.00");
        await using var other = run.Approvals(Checker);
        Task<ReadResult<ReceiptOpenAdvancesV1>> ReadAsync() => ((IReceiptOpenAdvanceReader)other.Service).OpenAdvancesAsync(
            other.Context, Party, Account, Currency, CancellationToken.None);
        run.Permissions.Missing = FinanceAction.ReadAmount;
        var hidden = (await ReadAsync()).Resource!;
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null), (hidden.Total.Disclosure, hidden.Total.Money));
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null),
            (Assert.Single(hidden.Items).Left.Disclosure, hidden.Items[0].Left.Money));
        run.Permissions.Missing = FinanceAction.SaveDraft;
        var denied = await ReadAsync();
        Assert.Equal((ReadOutcome.Denied, (ReceiptOpenAdvancesV1?)null), (denied.Outcome, denied.Resource));
    }

    /// <summary>The party master is asked first: a hidden party reads the same with an open advance and without one.</summary>
    [Fact]
    public async Task The_open_advances_of_a_party_the_reader_may_not_see_are_not_found_whether_or_not_any_is_open()
    {
        await using var run = new Run();
        await using var other = run.Approvals(Checker);
        async Task<(ReadOutcome, ReceiptOpenAdvancesV1?)> ReadAsync(Guid party, Guid account)
        {
            var read = await ((IReceiptOpenAdvanceReader)other.Service).OpenAdvancesAsync(other.Context, party, account, Currency,
                CancellationToken.None);
            return (read.Outcome, read.Resource);
        }
        var notFound = (ReadOutcome.NotFound, (ReceiptOpenAdvancesV1?)null);
        var hidden = Guid.NewGuid();
        Assert.Equal(notFound, await ReadAsync(hidden, Account));
        Assert.Equal(notFound, await ReadAsync(Party, Guid.NewGuid()));
        await run.SeedAdvanceAsync("200.00");
        Assert.Equal(notFound, await ReadAsync(hidden, Account));
        Assert.Equal((ReadOutcome.Found, 1), ((await ReadAsync(Party, Account)).Item1, (await ReadAsync(Party, Account)).Item2!.Items.Count));
    }

    private static DraftSaveRequest WithPurpose(ManualReceiptPurposeV1? purpose, Guid? advance, PosCollectionInput? pos = null,
        string amount = "500.00")
    {
        var request = Save(Bank, null, "SENTETIK-REF", amount);
        return request with { Preparation = request.Preparation with { Purpose = purpose, RefundsAdvanceId = advance, Pos = pos } };
    }

    private sealed partial class Run
    {
        /// <summary>SENTETIK: a recorded supplier payment without an invoice — an advance.</summary>
        public async Task<Guid> SeedAdvanceAsync(string amount)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = id, CompanyId = Company, Version = 3, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Bank,
                CurrencyId = Currency, AmountText = amount, ProfileId = Profile.ToString("D"), ProfileVersion = "1",
                OccurredOn = OccurredOn, Status = ManualBankPaymentStatuses.Recorded, PreparedBy = "SENTETIK-a", PreparedAtUtc = Now,
                ApprovedBy = "SENTETIK-b", ApprovedAtUtc = Now, RecordedBy = "SENTETIK-c", RecordedAtUtc = Now,
                BankResultConfirmed = true, Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<SourceDetail> RecordRefundAsync(Guid advance, string amount, string key)
        {
            await using var receipts = Receipts(Cashier);
            var saved = await receipts.Service.DraftSaveAsync(receipts.Context, Key(key + "-draft"),
                WithPurpose(ManualReceiptPurposeV1.SupplierAdvanceRefund, advance, null, amount), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            var recorded = await receipts.Service.RecordAsync(receipts.Context, Key(key + "-record"),
                new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
            return recorded.Resource!;
        }
    }
}
