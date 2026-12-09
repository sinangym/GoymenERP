using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-e review A/B P1: a party account's opening in one currency is recorded once, as one balance or as open items. The open
/// item batch refuses a line while a party balance exists; these facts prove the reverse on the party balance's propose and
/// approve. The SQL acceptance test proves the same against SQL Server. SENTETIK.
/// </summary>
public sealed partial class FinanceOpeningBalanceTests
{
    [Theory]
    [InlineData("live-line", true)]
    [InlineData("released-line", false)]
    [InlineData("opening-item", true)]
    [InlineData("sales-item", false)]
    [InlineData("other-currency-line", false)]
    [InlineData("other-account-item", false)]
    public async Task A_party_opening_balance_is_refused_while_an_open_item_opening_holds_the_account_and_currency(
        string holder, bool refused)
    {
        await using var run = new Run();
        await SeedOpenItemOpeningAsync(run, holder);

        var result = await run.ProposeAsync(Specialist, PartyRequest());

        if (refused)
        {
            AssertIssue(result, CommandOutcome.ValidationFailed, "targetId", FinanceOpeningBalanceService.OpeningOpenItemsExist);
            Assert.Empty(await run.AllRowsAsync());
            Assert.Empty(await run.CommandsAsync());
        }
        else
        {
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
        }
    }

    [Theory]
    [InlineData("live-line")]
    [InlineData("opening-item")]
    public async Task A_party_opening_balance_proposed_before_an_open_item_opening_is_not_approved_and_writes_no_movement(
        string holder)
    {
        await using var run = new Run();
        var proposed = (await run.ProposeAsync(Specialist, PartyRequest())).Resource!;
        await SeedOpenItemOpeningAsync(run, holder);

        var result = await run.ApproveAsync(Manager, new OpeningBalanceApproveRequest(proposed.Id, proposed.Version));

        AssertIssue(result, CommandOutcome.ValidationFailed, "targetId", FinanceOpeningBalanceService.OpeningOpenItemsExist);
        var stored = await run.RowAsync(proposed.Id);
        Assert.Equal((FinanceOpeningBalanceService.Proposed, 1L), (stored.Status, stored.Version));
        Assert.Empty(await run.MovementsAsync());
    }

    private static async Task SeedOpenItemOpeningAsync(Run run, string holder)
    {
        await using var context = run.Memory(CompanyA);
        var account = holder == "other-account-item" ? Guid.NewGuid() : Account;
        var currency = holder == "other-currency-line" ? OtherCurrency : Currency;
        if (holder is "live-line" or "released-line" or "other-currency-line")
            context.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
            {
                CompanyId = CompanyA, BatchId = Guid.NewGuid(), LineNumber = 1, SourceSystem = "SENTETIK", SourceId = "SENTETIK-1",
                PartyCodeAsWritten = "SENTETIK-C1", PartyCode = "SENTETIK-C1", LegalName = "SENTETIK", PartyId = Party,
                CompanyAccountId = account, ItemKind = FinanceOpenItemOpeningBatchFormatV1.ItemInvoice,
                OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningPayableInvoice, DocumentNumber = "SENTETIK-F1",
                DocumentDate = AsOf, CurrencyId = currency, CurrencyCode = "TRY", OriginalAmountText = "100",
                OutstandingAmountText = "100", OpenItemId = Guid.NewGuid(), Released = holder == "released-line",
            });
        else
            context.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA,
                SourceKind = holder == "sales-item" ? FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    : FinanceOpenItemSourceKinds.OpeningSupplierAdvance,
                Direction = FinanceOpenItemDirectionCodes.Receivable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "1", SourceBatchChecksum = "SENTETIK",
                PartyId = Party, CompanyAccountId = account, CurrencyId = currency, OriginalAmountText = "100",
                OutstandingAmountText = "100", Status = 1, Version = 1, CreatedBy = "SENTETIK", CreatedAtUtc = At,
                UpdatedBy = "SENTETIK", UpdatedAtUtc = At,
            });
        await context.SaveChangesAsync();
    }
}
