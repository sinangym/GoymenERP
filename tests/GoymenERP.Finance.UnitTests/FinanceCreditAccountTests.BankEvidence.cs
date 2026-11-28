using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceCreditAccountTests
{
    [Fact]
    public async Task Authority_lost_after_bank_claim_staging_discards_claim_native_effect_and_attempt()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "late-proof-account");
        var source = NonCashCompensation(account, "late-proof", CreditNonCashFundingV1.CompanyDirectDebit, "40.00", "48.00");
        var proposal = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("late-proof-propose"), source, default));
        var permission = new MovementRevokedPermission();
        var refused = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("late-proof-approve"),
            new(proposal.Resource!.Id, "1", true, null), default), permissions: permission,
            auditObserved: () => permission.Revoked = true);
        Assert.Equal(CommandOutcome.Denied, refused.Outcome);
        await using var db = run.Memory(CompanyA);
        Assert.Equal(1, (await db.CreditMovements.SingleAsync()).Status);
        Assert.Empty(await db.BankTransactionClaims.ToArrayAsync()); Assert.Empty(await db.OutboxMessages.ToArrayAsync());
        Assert.DoesNotContain(await db.CreditMovementCommands.ToArrayAsync(), x => x.Command == FinanceCreditMovementServiceV1.DecideCommand);
    }

    [Fact]
    public async Task Unverified_bank_approval_preserves_pending_source_and_free_attempt_then_verified_retry_and_old_replay_work()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "evidence-account");
        var source = NonCashCompensation(account, "evidence", CreditNonCashFundingV1.CompanyDirectDebit, "40.00", "48.00");
        var proposal = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("proof-propose"), source, default));
        Assert.Equal(CommandOutcome.Succeeded, proposal.Outcome);
        var decision = new CreditMovementDecisionV1(proposal.Resource!.Id, "1", true, null);
        var unknown = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("proof-decide"), decision, default), bankProofAvailable: false);
        Assert.Equal(CommandOutcome.Unavailable, unknown.Outcome);
        Assert.Equal(FinanceBankTransactionClaimV1.UnavailableCode, Assert.Single(unknown.Issues).Code);
        await using (var db = run.Memory(CompanyA))
        {
            Assert.Equal(1, (await db.CreditMovements.SingleAsync()).Status);
            Assert.Empty(await db.BankTransactionClaims.ToArrayAsync()); Assert.Empty(await db.OutboxMessages.ToArrayAsync());
            Assert.DoesNotContain(await db.CreditMovementCommands.ToArrayAsync(), x => x.Command == FinanceCreditMovementServiceV1.DecideCommand);
        }
        var accepted = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("proof-decide"), decision, default));
        Assert.Equal(CommandOutcome.Succeeded, accepted.Outcome);
        var replay = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("proof-decide"), decision, default), bankProofAvailable: false);
        Assert.True(replay.IsReplay); Assert.Equal(accepted.OriginalCorrelationId, replay.OriginalCorrelationId);
        await using var final = run.Memory(CompanyA);
        Assert.Single(await final.BankTransactionClaims.ToArrayAsync()); Assert.Single(await final.OutboxMessages.ToArrayAsync());
    }
}
