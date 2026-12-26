using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

// SENTETIK: policy/owner tracking only. Unique-index races and rollback still require SQL Server.
public sealed class FinanceBankTransactionClaimTests
{
    private static FinanceBankTransactionRequestV1 Facts(Guid company) => new(company, Guid.NewGuid(), Guid.NewGuid(),
        "125.00", new(2026, 11, 28), FinanceBankDirectionV1.Outgoing, FinanceBankSourceV1.CreditMovement, Guid.NewGuid());
    private static FinanceVerifiedBankTransactionV1 Proof(FinanceBankTransactionRequestV1 facts) => new(facts, "SENTETIK-bank-transaction", Guid.NewGuid(), "1", ConfirmedBy: "SENTETIK-bank-confirmer");

    [Theory]
    [InlineData("missing")]
    [InlineData("company")]
    [InlineData("account")]
    [InlineData("currency")]
    [InlineData("amount")]
    [InlineData("date")]
    [InlineData("direction")]
    [InlineData("source")]
    [InlineData("identity")]
    [InlineData("evidence")]
    [InlineData("version")]
    public void Proof_must_bind_all_native_facts_and_immutable_evidence(string fault)
    {
        var facts = Facts(Guid.NewGuid()); var proof = Proof(facts);
        FinanceVerifiedBankTransactionV1? changed = fault switch
        {
            "missing" => null,
            "company" => proof with { Facts = facts with { CompanyId = Guid.NewGuid() } },
            "account" => proof with { Facts = facts with { BankAccountId = Guid.NewGuid() } },
            "currency" => proof with { Facts = facts with { CurrencyId = Guid.NewGuid() } },
            "amount" => proof with { Facts = facts with { Amount = "125" } },
            "date" => proof with { Facts = facts with { TransactionOn = facts.TransactionOn.AddDays(1) } },
            "direction" => proof with { Facts = facts with { Direction = FinanceBankDirectionV1.Incoming } },
            "source" => proof with { Facts = facts with { SourceId = Guid.NewGuid() } },
            "identity" => proof with { BankTransactionIdentity = " " },
            "evidence" => proof with { EvidenceId = Guid.Empty },
            "version" => proof with { EvidenceVersion = " " },
            _ => throw new InvalidOperationException()
        };
        Assert.False(FinanceBankTransactionClaimV1.Matches(facts, changed));
    }

    [Fact]
    public async Task One_claim_covers_cross_channel_reuse_and_never_saves_a_second_money_fact()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var facts = Facts(company.CompanyId); var proof = Proof(facts);
        Assert.Equal(FinanceBankClaimOutcomeV1.Staged, await FinanceBankTransactionClaimV1.StageAsync(db, facts, proof, default));
        Assert.Single(db.BankTransactionClaims.Local); Assert.Empty(db.MoneyEvents.Local); Assert.Empty(db.OutgoingMoneyEvents.Local);
        var expense = facts with { SourceKind = FinanceBankSourceV1.ExpensePayment, SourceId = Guid.NewGuid() };
        Assert.Equal(FinanceBankClaimOutcomeV1.AlreadyClaimed,
            await FinanceBankTransactionClaimV1.StageAsync(db, expense, proof with { Facts = expense }, default));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Equal(FinanceBankClaimOutcomeV1.AlreadyClaimed,
            await FinanceBankTransactionClaimV1.StageAsync(db, expense, proof with { Facts = expense }, default));
        var retained = await db.BankTransactionClaims.SingleAsync(); retained.EvidenceVersion = "2";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Foreign_company_unknown_issuer_and_changed_evidence_leave_no_claim()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var facts = Facts(company.CompanyId); var context = new FinanceContext(company.CompanyId, "SENTETIK", "SENTETIK", null);
        var foreign = facts with { CompanyId = Guid.NewGuid() };
        Assert.Equal(FinanceBankClaimOutcomeV1.Unavailable, await FinanceBankTransactionClaimV1.StageAsync(db, foreign, Proof(foreign), default));
        Assert.Equal(FinanceBankClaimOutcomeV1.Unavailable, await FinanceBankTransactionClaimV1.VerifyAndStageAsync(db, null, context, facts, () => Task.FromResult(true), default));
        Assert.Equal(FinanceBankClaimOutcomeV1.Unavailable, await FinanceBankTransactionClaimV1.VerifyAndStageAsync(db, new ChangingIssuer(), context, facts, () => Task.FromResult(true), default));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Refused_native_attempt_discards_staged_claim_before_any_later_scoped_save()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var facts = Facts(company.CompanyId);
        var result = await FinanceTreasuryTransaction.ExecuteAsync(db, async () =>
        {
            Assert.Equal(FinanceBankClaimOutcomeV1.Staged,
                await FinanceBankTransactionClaimV1.StageAsync(db, facts, Proof(facts), default));
            return false; // A later native owner/authority check refused before Save.
        }, () => Task.FromResult(false), null, default, successful: accepted => accepted);
        Assert.False(result); Assert.False(db.ChangeTracker.HasChanges());
        await db.SaveChangesAsync();
        Assert.Empty(await db.BankTransactionClaims.ToArrayAsync());
    }

    private sealed class ChangingIssuer : IFinanceBankTransactionEvidenceV1
    {
        private int reads;
        public Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context, FinanceBankTransactionRequestV1 request, CancellationToken token) =>
            Task.FromResult<FinanceVerifiedBankTransactionV1?>(Proof(request) with { EvidenceVersion = (++reads).ToString() });
    }
}
