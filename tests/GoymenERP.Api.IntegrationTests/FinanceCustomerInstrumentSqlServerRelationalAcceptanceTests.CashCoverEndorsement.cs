using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D527 (2) over real SQL and the real
/// receive, endorse, settle-endorsement and dishonour commands: in the CASH cover (<see cref="IFinancePartyCashCoverReadV1"/>,
/// the shipment payment gate's Finance read) an endorsed cheque is a payment only once the endorsee's collection is VERIFIED
/// with a document (FNS-D276) — in the portfolio no, endorsed to a
/// supplier no, settled with its verifying document yes (its unallocated part), dishonoured no. The credit (Vadeli) risk
/// keeps the P2-f1a rule: the endorsed cheque's face value stays a balance deduction. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_cover_counts_an_endorsed_cheque_only_once_the_endorsees_collection_is_verified_and_the_credit_risk_keeps_its_rule()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));

        // Portföy: no payment (Hold).
        Assert.Equal("0", await CashCoverCollectedAsync(run, owners));

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var endorsed = await scope.Service.EndorseAsync(scope.Context, Key("cover-endorse"), new CustomerInstrumentEndorseRequest(
                instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 9, 26), "SENTETIK ciro", Purpose: FinanceOutgoingPurposeV1.SupplierPayment), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Endorsed), (endorsed.Outcome, endorsed.Resource!.Status));
        }

        // Ciro: still no payment for the cash cover (Hold); the credit risk still deducts the endorsed face value (unchanged).
        Assert.Equal("0", await CashCoverCollectedAsync(run, owners));
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], (await CashCoverRiskAsync(run, owners)).BalanceDeductions!.Amounts);

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var settled = await scope.Service.ChangeStatusAsync(scope.Context, Key("cover-settle"), new CustomerInstrumentStatusChangeRequest(
                instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement, instrument.DueOn, null, null,
                SettlementEvidence("SENTETIK-COVER-1", instrument.DueOn)), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.EndorsementSettled),
                (settled.Outcome, settled.Resource!.Status));
        }

        // Ciro sonrası belgeli tahsil (FNS-D276): the endorsee's collection is verified — the face value is collected money.
        Assert.Equal("1000", await CashCoverCollectedAsync(run, owners));
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], (await CashCoverRiskAsync(run, owners)).BalanceDeductions!.Amounts);
    }

    [SqlServerFact]
    public async Task Cash_cover_gives_a_dishonoured_endorsed_cheque_no_payment()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.EndorseAsync(scope.Context, Key("cover-bounce-endorse"),
                new CustomerInstrumentEndorseRequest(instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 9, 26),
                    "SENTETIK ciro", Purpose: FinanceOutgoingPurposeV1.SupplierPayment), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ChangeStatusAsync(scope.Context, Key("cover-bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Outcome);
        }

        // Karşılıksız: no payment (Hold), and none in the credit risk either.
        Assert.Equal("0", await CashCoverCollectedAsync(run, owners));
        Assert.Empty((await CashCoverRiskAsync(run, owners)).BalanceDeductions!.Amounts);
    }

    /// <summary>The cash cover's collected money still available for the account (the shipment gate's Finance figure).</summary>
    private static async Task<string> CashCoverCollectedAsync(Run run, Owners owners)
    {
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        IFinancePartyCashCoverReadV1 port = new FinancePartyCashCoverReadV1(db, company);
        var answer = await port.ReadAsync(new FinancePartyCashCoverRequestV1(CompanyA, owners.Party, owners.Account, Currency,
            new DateOnly(2026, 12, 23), []), CancellationToken.None);
        Assert.NotNull(answer);
        return answer.CollectedAvailableText;
    }

    private static async Task<SalesPartyRiskReadAnswerV1> CashCoverRiskAsync(Run run, Owners owners)
    {
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        return await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(owners.Party, owners.Account);
    }
}
