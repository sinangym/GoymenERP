using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D312 through the real receipt service, in memory: money marked as paying a supplier return's receivable.</summary>
public sealed partial class CashReceiptServiceTests
{
    [Fact]
    public async Task A_return_refund_names_its_return_and_nothing_else_does()
    {
        await using var run = new Run();
        var advance = await run.SeedAdvanceAsync("200.00");
        var given = await run.SeedReturnAsync("400.00");
        async Task<string> RefusedAsync(ManualReceiptPurposeV1? purpose, Guid? named, Guid? namedAdvance = null, PosCollectionInput? pos = null)
        {
            await using var receipts = run.Receipts(Cashier);
            var refused = await receipts.Service.DraftSaveAsync(receipts.Context, Key($"return-{Guid.NewGuid():N}"),
                WithReturn(purpose, named, "10.00", namedAdvance, pos), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            return Assert.Single(refused.Issues).Code;
        }

        const ManualReceiptPurposeV1 refund = ManualReceiptPurposeV1.SupplierReturnRefund;
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnRequired, await RefusedAsync(refund, null));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotAllowed, await RefusedAsync(null, given));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotAllowed, await RefusedAsync(ManualReceiptPurposeV1.CustomerReceipt, given));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotAllowed,
            await RefusedAsync(ManualReceiptPurposeV1.SupplierAdvanceRefund, given, advance));
        Assert.Equal(ManualReceiptPurposeCodesV1.AdvanceNotAllowed, await RefusedAsync(refund, given, advance));
        Assert.Equal(ManualReceiptPurposeCodesV1.PosNotAllowed, await RefusedAsync(refund, given,
            pos: new PosCollectionInput("1.00", PosCommissionBearer.Company)));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotFound, await RefusedAsync(refund, Guid.NewGuid()));
        // A customer's return is no supplier receivable, nor is another account's or currency's.
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotFound,
            await RefusedAsync(refund, await run.SeedReturnAsync("400.00", sourceKind: "official.sales-return-invoice.v1")));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotFound, await RefusedAsync(refund, await run.SeedReturnAsync("400.00", account: Guid.NewGuid())));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnNotFound, await RefusedAsync(refund, await run.SeedReturnAsync("400.00", currency: Guid.NewGuid())));
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnUnreadable, await RefusedAsync(refund, await run.SeedReturnAsync("SENTETIK")));
    }

    [Fact]
    public async Task Return_refunds_add_up_to_the_receivable_and_the_open_list_shows_what_is_left()
    {
        // 400.00 due: 150.00 is paid, then 300.00 names it: 250.00 closes it, 50.00 is nobody's yet; a third is refused.
        await using var run = new Run();
        var given = await run.SeedReturnAsync("400.00");
        await using var receipts = run.Receipts(Cashier);
        async Task<IReadOnlyList<ReceiptOpenReturnV1>?> OpenAsync() => (await ((IReceiptOpenAdvanceReader)receipts.Service).OpenAdvancesAsync(
            receipts.Context, Party, Account, Currency, CancellationToken.None)).Resource!.Returns;
        async Task<CommandResult> SaveAsync(string amount, string key) => await receipts.Service.DraftSaveAsync(receipts.Context, Key(key),
            WithReturn(ManualReceiptPurposeV1.SupplierReturnRefund, given, amount), CancellationToken.None);
        async Task<SourceDetail> RecordAsync(string amount, string key)
        {
            var saved = await SaveAsync(amount, key + "-draft");
            var recorded = await receipts.Service.RecordAsync(receipts.Context, Key(key + "-record"),
                new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
            return recorded.Resource!;
        }

        var first = await RecordAsync("150.00", "first");
        Assert.Equal((given, "150.00", (AmountView?)null), (first.RefundsReturnId!.Value, first.ReturnRefund!.Money!.Amount, first.AdvanceRefund));
        var open = Assert.Single((await OpenAsync())!);
        Assert.Equal((given, "400.00", "250.00"), (open.ReturnId, open.Amount.Money!.Amount, open.Left.Money!.Amount));
        Assert.Equal("250.00", (await RecordAsync("300.00", "second")).ReturnRefund!.Money!.Amount);
        Assert.Null(await OpenAsync());
        Assert.Equal(ManualReceiptPurposeCodesV1.ReturnSettled, Assert.Single((await SaveAsync("1.00", "third")).Issues).Code);
    }

    private static DraftSaveRequest WithReturn(ManualReceiptPurposeV1? purpose, Guid? named, string amount, Guid? advance = null,
        PosCollectionInput? pos = null)
    {
        var request = WithPurpose(purpose, advance, pos, amount);
        return request with { Preparation = request.Preparation with { RefundsReturnId = named } };
    }

    private sealed partial class Run
    {
        /// <summary>SENTETIK: an accepted return whose invoice no longer held <paramref name="due"/>.</summary>
        public async Task<Guid> SeedReturnAsync(string due, string? sourceKind = null, Guid? account = null, Guid? currency = null)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.CustomerReturnCredits.Add(new FinanceCustomerReturnCreditRow
            {
                Id = id, CompanyId = Company, SourceKind = sourceKind ?? FinanceCustomerReturnCreditRules.SupplierSourceKind,
                DocumentId = Guid.NewGuid(), DocumentVersion = "1", OriginalInvoiceId = Guid.NewGuid(), OriginalInvoiceVersion = "1",
                PartyId = Party, CompanyAccountId = account ?? Account, CurrencyId = currency ?? Currency, AmountText = "400.00",
                AppliedAmountText = "0.00", AdvanceAmountText = due, BusinessDate = OccurredOn, IdempotencyKeyHash = new string('a', 64),
                PayloadHash = new string('b', 64), ActorId = "SENTETIK-a", ResultJson = "{}", CorrelationId = "SENTETIK", AcceptedAtUtc = Now,
            });
            await db.SaveChangesAsync();
            return id;
        }
    }
}
