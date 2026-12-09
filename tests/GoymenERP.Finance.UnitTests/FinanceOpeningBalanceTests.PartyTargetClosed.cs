using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// SINAN-CEVAP 7560779188 (YOL-D52, P2-e): the single-amount opening balance is closed for the party target; party openings
/// are entered only as invoice-based open item openings. A new party proposal is refused before any owner read and stores
/// nothing; cash and bank proposals are unchanged; a stored answer of the same key still replays. SENTETIK.
/// </summary>
public sealed partial class FinanceOpeningBalanceTests
{
    [Theory]
    [InlineData("party")]
    [InlineData("party-debit")]
    [InlineData("party-other-currency")]
    public async Task A_new_party_target_proposal_is_refused_as_closed_and_writes_no_row_command_or_audit(string variant)
    {
        await using var run = new Run();
        var request = variant switch
        {
            "party-debit" => PartyRequest() with { Direction = OpeningBalanceDirection.Debit },
            "party-other-currency" => PartyRequest() with { CurrencyId = OtherCurrency },
            _ => PartyRequest(),
        };

        // Neither Settings (the period) nor Counterparty (the pair) is asked: the refusal comes before any owner read.
        var result = await run.ProposeAsync(Specialist, request, period: new NoPeriodRead(), parties: new NoPartyRead());

        AssertIssue(result, CommandOutcome.ValidationFailed, "targetKind", FinanceOpeningBalanceService.PartyTargetClosed);
        Assert.Equal("opening_balance_party_target_closed", FinanceOpeningBalanceService.PartyTargetClosed);
        Assert.False(result.IsReplay);
        Assert.Empty(await run.AllRowsAsync());
        Assert.Empty(await run.CommandsAsync());
        Assert.Empty(await run.AllAuditsAsync());

        // Not recorded: the same key with the same payload is refused afresh, never replayed.
        const string key = "SENTETIK-party-closed-key";
        var first = await run.ProposeAsync(Specialist, request, key: key);
        var again = await run.ProposeAsync(Specialist, request, key: key);
        AssertIssue(first, CommandOutcome.ValidationFailed, "targetKind", FinanceOpeningBalanceService.PartyTargetClosed);
        AssertIssue(again, CommandOutcome.ValidationFailed, "targetKind", FinanceOpeningBalanceService.PartyTargetClosed);
        Assert.False(again.IsReplay);
        Assert.Empty(await run.CommandsAsync());
    }

    [Fact]
    public async Task Cash_and_bank_opening_proposals_are_still_accepted_after_the_party_target_closed()
    {
        await using var run = new Run();
        await run.SeedCashAsync();
        var bank = await SeedBankAsync(run);

        var cash = await run.ProposeAsync(Specialist, CashRequest());
        var bankResult = await run.ProposeAsync(Specialist,
            new OpeningBalanceProposeRequest(OpeningBalanceTargetKind.BankAccount, bank, null, Currency, null, "75.10", AsOf));

        Assert.Equal((CommandOutcome.Succeeded, OpeningBalanceTargetKind.CashAccount),
            (cash.Outcome, cash.Resource!.TargetKind));
        Assert.Equal((CommandOutcome.Succeeded, OpeningBalanceTargetKind.BankAccount, bank, "75.10"),
            (bankResult.Outcome, bankResult.Resource!.TargetKind, bankResult.Resource.TargetId, bankResult.Resource.Amount));
        Assert.Equal(2, (await run.AllRowsAsync()).Count);
        Assert.Equal(2, (await run.CommandsAsync()).Count);
    }

    [Fact]
    public async Task A_stored_party_proposal_answer_of_the_same_key_still_replays_after_the_party_target_closed()
    {
        await using var run = new Run();
        var existing = await ExistingPartyProposalAsync(run);
        const string key = "SENTETIK-party-before-closing-key";
        var request = PartyRequest();
        var stored = new OpeningBalanceCommandResult(CommandOutcome.Succeeded, existing, IsReplay: false,
            "SENTETIK-original-correlation", []);
        await using (var context = run.Memory(CompanyA))
        {
            context.OpeningBalanceCommands.Add(new OpeningBalanceCommandRow
            {
                CompanyId = CompanyA, CommandName = FinanceOpeningBalanceService.ProposeCommand,
                IdempotencyKeyHash = FinanceCommandKeys.Hash(key), ActorId = Specialist,
                PayloadHash = FinanceOpeningBalanceService.PayloadHash(FinanceOpeningBalanceService.ProposeCommand, request),
                OpeningBalanceId = existing.Id,
                ResultJson = JsonSerializer.Serialize(stored, FinanceJson.CreateOptions()),
                CorrelationId = "SENTETIK-original-correlation", RecordedAtUtc = At,
            });
            await context.SaveChangesAsync();
        }

        var replay = await run.ProposeAsync(Specialist, request, key: key, period: new NoPeriodRead(),
            parties: new NoPartyRead());

        Assert.Equal((CommandOutcome.Succeeded, true, "SENTETIK-original-correlation", existing.Id),
            (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId, replay.Resource!.Id));
        Assert.Single(await run.AllRowsAsync());
        Assert.Single(await run.CommandsAsync());
        // Another payload under the stored key is still a conflict, not the closed refusal.
        Assert.Equal(CommandOutcome.IdempotencyConflict,
            (await run.ProposeAsync(Specialist, request with { Amount = "1" }, key: key)).Outcome);
    }

    private static async Task<Guid> SeedBankAsync(Run run)
    {
        var id = Guid.Parse("66666666-6666-6666-6666-666666666666");
        await using var context = run.Memory(CompanyA);
        context.BankAccounts.Add(new BankAccountRow
        {
            Id = id, CompanyId = CompanyA, CurrencyId = Currency, DisplayName = "SENTETIK banka", BankName = "SENTETIK",
            AccountType = "Vadesiz", Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2,
            Version = 2, ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = At, ApprovedBy = "SENTETIK-bank-checker",
            ApprovedAtUtc = At, UpdatedAtUtc = At,
        });
        await context.SaveChangesAsync();
        return id;
    }
}
