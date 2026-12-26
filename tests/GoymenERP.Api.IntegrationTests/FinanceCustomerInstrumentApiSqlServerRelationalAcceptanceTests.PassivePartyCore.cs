using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği for cheques over HTTP and real SQL (SENTETIK data only): a passive customer account takes cheques
/// into the portfolio only within what it owes, the cheques already in the portfolio count against that balance, their
/// collection and the customer side of an endorsement are measured again; a passive supplier account receives an endorsed
/// cheque only within what the company owes it.
/// </summary>
public sealed partial class FinanceCustomerInstrumentApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_accounts_take_and_endorse_cheques_only_within_their_open_balance_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveCustomer>();
            services.RemoveAll<IFinancePartyAccountPortV2>();
            services.AddScoped<IFinancePartyAccountPortV2, SyntheticPassiveSupplier>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Clerk, CompanyA, [.. PortfolioGrants, FinancePermissionNames.CustomerInstrumentEndorse]);
        using var clerk = run.Client(Clerk, CompanyA);

        // The customer owes 1,500.00: 1,000.00 and 500.00 enter the portfolio without a warning (each measured against what
        // the others already wait for); a further 1,000.00 enters too — Soru 9: money from a passive account is always
        // taken — and its answer warns "pasif cariden fazla tahsilat".
        await run.OpenItemAsync("1500.00");
        Assert.Equal((HttpStatusCode.OK, (string?)null), await ReceivePassiveAsync(clerk, "SENTETIK-PASIF-1", "1000.00"));
        Assert.Equal((HttpStatusCode.OK, (string?)null), await ReceivePassiveAsync(clerk, "SENTETIK-PASIF-3", "500.00"));
        Assert.Equal((HttpStatusCode.OK, FinancePassivePartyGate.IncomingExcessCode),
            await ReceivePassiveAsync(clerk, "SENTETIK-PASIF-2", "1000.00"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments"));
        var first = await run.ScalarAsync<Guid>("SELECT Id FROM finance.CustomerInstruments WHERE SerialNumber = N'SENTETIK-PASIF-1'");
        var third = await run.ScalarAsync<Guid>("SELECT Id FROM finance.CustomerInstruments WHERE SerialNumber = N'SENTETIK-PASIF-3'");

        // Its collection is measured again without counting itself: 1,000.00 of 1,500.00 with 500.00 still waiting.
        using (var collected = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{first:D}/collection",
                   "SENTETIK-pasif-collect", Guid.NewGuid().ToString("N"),
                   new CustomerInstrumentCollectRequest(first, "1", bank, new DateOnly(2026, 9, 26), null))))
        {
            Assert.Equal(HttpStatusCode.OK, collected.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));

        // The passive supplier is owed 300.00: the 500.00 cheque is not endorsed to it (supplier side); at 600.00 it is.
        await PayableAsync(run, "300.00");
        var endorse = new CustomerInstrumentEndorseRequest(third, "1", Supplier, SupplierAccount, new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment);
        using (var refused = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{third:D}/endorse",
                   "SENTETIK-pasif-endorse-1", Guid.NewGuid().ToString("N"), endorse)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(FinancePassivePartyGate.ExceedsCode, IssueCode(await Json(refused)));
        }
        await PayableAsync(run, "300.00");
        using (var endorsed = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{third:D}/endorse",
                   "SENTETIK-pasif-endorse-2", Guid.NewGuid().ToString("N"), endorse)))
        {
            Assert.Equal(HttpStatusCode.OK, endorsed.StatusCode);
            Assert.Equal("Endorsed", (await Json(endorsed)).GetProperty("resource").GetProperty("status").GetString());
        }

        // The customer has nothing left to owe: a further cheque from it is still taken, with the warning.
        Assert.Equal((HttpStatusCode.OK, FinancePassivePartyGate.IncomingExcessCode),
            await ReceivePassiveAsync(clerk, "SENTETIK-PASIF-4", "0.01"));
    }

    [SqlServerFact]
    public async Task A_cheque_taken_before_the_customer_went_passive_is_collected_although_its_balance_shows_zero()
    {
        var passive = new PassiveSwitch();
        await using var run = await Run.StartAsync(services =>
        {
            services.AddSingleton(passive);
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SwitchedCustomer>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Clerk, CompanyA, PortfolioGrants);
        using var clerk = run.Client(Clerk, CompanyA);

        // A 100,000.00 debt and a 100,000.00 cheque for it, taken while the customer was active.
        await run.OpenItemAsync("100000.00");
        Assert.Equal((HttpStatusCode.OK, (string?)null), await ReceivePassiveAsync(clerk, "SENTETIK-ONCE-1", "100000.00"));
        var cheque = await run.ScalarAsync<Guid>("SELECT Id FROM finance.CustomerInstruments WHERE SerialNumber = N'SENTETIK-ONCE-1'");

        // The customer goes passive: a new cheque has nothing left to stand on — taken with the Soru 9 warning — and the
        // earlier one is still collected.
        passive.Passive = true;
        Assert.Equal((HttpStatusCode.OK, FinancePassivePartyGate.IncomingExcessCode),
            await ReceivePassiveAsync(clerk, "SENTETIK-ONCE-2", "0.01"));
        using (var collected = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{cheque:D}/collection",
                   "SENTETIK-once-collect", Guid.NewGuid().ToString("N"),
                   new CustomerInstrumentCollectRequest(cheque, "1", bank, new DateOnly(2026, 9, 26), null))))
        {
            Assert.Equal(HttpStatusCode.OK, collected.StatusCode);
            Assert.Equal("Collected", (await Json(collected)).GetProperty("resource").GetProperty("status").GetString());
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE Kind = 3"));
    }

    /// <summary>SENTETIK: whether the portfolio's customer account is passive right now (a test input).</summary>
    private sealed class PassiveSwitch
    {
        public volatile bool Passive;
    }

    /// <summary>SENTETIK: the portfolio's customer account, active or passive as <see cref="PassiveSwitch"/> says.</summary>
    private sealed class SwitchedCustomer(PassiveSwitch passive) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, CompanyA, IsActive: !passive.Passive, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ReceivePassiveAsync(HttpClient clerk, string serial,
        string amount)
    {
        using var received = await clerk.SendAsync(Post(FinanceEndpoints.CustomerInstrumentsPath, $"receive-{serial}",
            Guid.NewGuid().ToString("N"), Receive(serial) with { Money = new MoneyText(amount, Lira) }));
        // Soru 9: a successful answer may carry the passive-account warning as its one issue.
        var result = await Json(received);
        return (received.StatusCode, result.GetProperty("issues").GetArrayLength() == 0 ? null : IssueCode(result));
    }

    private static string? IssueCode(JsonElement result) =>
        Assert.Single(result.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString();

    /// <summary>One SENTETIK open opening payable of the endorsee supplier account (TRY).</summary>
    private static async Task PayableAsync(Run run, string amount)
    {
        var companyContext = new CompanyContext();
        companyContext.Set(CompanyA);
        await using var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString).Options, companyContext);
        var batchId = Guid.NewGuid();
        const string kind = FinanceOpenItemSourceKinds.OpeningPayableInvoice;
        context.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = batchId, CompanyId = CompanyA, SourceKind = kind, SourceVersion = "synthetic-v1",
            SourceChecksum = new string('e', 64),
            IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            PayloadHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            ActorId = "synthetic-passive-fixture", ResultJson = "{}", CorrelationId = "synthetic-passive-fixture",
            AdmittedAtUtc = DateTimeOffset.UtcNow,
        });
        context.OpenItems.Add(new FinanceOpenItemRow
        {
            Direction = FinanceOpenItemDirectionCodes.Payable, Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = kind,
            SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = batchId,
            SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('e', 64), PartyId = Supplier,
            CompanyAccountId = SupplierAccount, CurrencyId = Lira, OriginalAmountText = amount, OutstandingAmountText = amount,
            LedgerOn = new DateOnly(2026, 9, 30), OpeningCutoffOn = new DateOnly(2026, 9, 30),
            Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "synthetic-passive-fixture",
            CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedBy = "synthetic-passive-fixture", UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>SENTETIK: the portfolio's customer account, found and passive.</summary>
    private sealed class SyntheticPassiveCustomer : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, CompanyA, IsActive: false, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: the endorsee supplier account carries the Supplier role and is passive.</summary>
    private sealed class SyntheticPassiveSupplier : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken)
        {
            var roles = companyAccountId == SupplierAccount ? FinancePartyAccountRoles.Supplier : FinancePartyAccountRoles.Customer;
            return Task.FromResult(context.CompanyId != CompanyA
                ? new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null)
                : new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(
                    partyId, companyAccountId, context.CompanyId, IsActive: false, IsPartyActive: true, roles,
                    new DraftPartyLabel(partyId, companyAccountId, "SNT-321", "SENTETIK Pasif Tedarikçi A.Ş.", null, "1", "1"),
                    FinanceSupplierIbanRules.Classify(roles, FinanceSupplierIbanSourceAnswer.Unavailable))));
        }
    }
}
