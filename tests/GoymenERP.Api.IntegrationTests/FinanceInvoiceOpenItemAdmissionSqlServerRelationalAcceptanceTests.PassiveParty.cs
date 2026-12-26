using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D99 (3) over real SQL (SENTETIK): a passive party gets no new document, but the invoice of a document opened before it
/// was made passive continues. The producer states it (<see cref="FinanceInvoiceOpenItemAdmissionV1.ClosesEarlierDocument"/>);
/// Finance then admits the invoice of a passive account or party, says so in the audit, and still refuses every identity
/// mismatch. Without the statement the passive refusal stands and nothing is written.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_passive_party_admits_the_invoice_of_an_earlier_document_and_refuses_a_new_one()
    {
        await using var run = await Run.StartAsync();
        foreach (var (passive, label) in new[] { (new PassiveParty(CompanyA, AccountActive: false), "account"),
                     (new PassiveParty(CompanyA, AccountActive: true), "party") })
        {
            // A new invoice on the passive account or party: refused, nothing written.
            var fresh = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "1000.00"));
            var refused = await run.AdmitAsync(CompanyA, $"passive-new-{label}", fresh, party: passive);
            Assert.Equal((CommandOutcome.ValidationFailed, "party_account_ineligible"), (refused.Outcome, Assert.Single(refused.Issues).Code));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", fresh.InvoiceId)));

            // The invoice of a shipment opened before the party was made passive: admitted once, and the audit says why.
            var earlier = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "600.00"), Installment(2, "400.00"))
                with { ClosesEarlierDocument = true };
            var admitted = await run.AdmitAsync(CompanyA, $"passive-earlier-{label}", earlier, party: passive);
            Assert.Equal(CommandOutcome.Succeeded, admitted.Outcome);
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id AND Status = 1",
                ("@id", earlier.InvoiceId)));
            Assert.True((await run.AdmitAsync(CompanyA, $"passive-earlier-{label}", earlier, party: passive)).IsReplay);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id "
                + "AND JSON_VALUE(AfterJson, '$.passivePartyEarlierDocument') = 'true'", ("@id", earlier.AdmissionId.ToString("D"))));

            // The statement never widens identity: another account of the party is still refused.
            var other = earlier with { AdmissionId = Guid.NewGuid(), InvoiceId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid() };
            var mismatch = await run.AdmitAsync(CompanyA, $"passive-other-{label}", other, party: passive);
            Assert.Equal(CommandOutcome.ValidationFailed, mismatch.Outcome);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", other.InvoiceId)));
        }

        // An active party's admission keeps its historical audit detail (no passive marker).
        var active = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "100.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "active-plain", active)).Outcome);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id "
            + "AND JSON_VALUE(AfterJson, '$.passivePartyEarlierDocument') IS NOT NULL", ("@id", active.AdmissionId.ToString("D"))));
    }

    /// <summary>SENTETIK: the party account is found but passive (the account, or the party itself).</summary>
    private sealed class PassiveParty(Guid company, bool AccountActive) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && context.CompanyId == company
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(Party, Account, company, AccountActive, IsPartyActive: !AccountActive))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }
}
