using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği, inceleme (SENTETIK data only): a merged party — its account still active, the FIRM passive
/// (Party.cs merge) — is measured like a passive account by receipts and payments too, over HTTP and real SQL.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_merged_party_with_an_active_account_takes_receipts_with_a_warning_and_payments_only_up_to_its_open_items()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticMergedParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // Nothing owed: the merged firm's receipt is saved with the Soru 9 warning (its account is active, the firm is not).
        using (var none = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-merged-none",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "100.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, none.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(none)));
        }

        // It owes 200.00: 200.00 is taken without a warning, 0.01 more with it.
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "200.00");
        await RecordReceiptAsync(maker, bank, "200.00", "merged");
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-merged-over",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.OK, over.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(over)));
        }

        // Outgoing: the company owes it nothing, so the payment is refused at its save and no payment is written.
        var payments = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments");
        using (var savedPayment = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-merged-pay",
                   Guid.NewGuid().ToString("N"), PaymentSave(bank, linkedDocument: null))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, savedPayment.StatusCode);
            Assert.Equal(FinancePassivePartyGate.NoOpenBalanceCode, Issue(await Json(savedPayment)));
        }
        Assert.Equal(payments, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));
    }

    /// <summary>SENTETIK: the test party's account is active, but the party itself was merged into another (firm passive).</summary>
    private sealed class SyntheticMergedParties : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, CompanyA, IsActive: true, IsPartyActive: false))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }
}
