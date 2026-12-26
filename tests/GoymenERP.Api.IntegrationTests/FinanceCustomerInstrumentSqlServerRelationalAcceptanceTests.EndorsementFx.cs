using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1d (SINAN-CEVAP 7578572430 items 1 and 2) against a REAL SQL Server: a cross-currency endorsement allocation, its
/// rounding remainder (realized exchange difference source kind 5) and the invoice item commit in one save and the invoice
/// reads Settled; the dishonour reverses both in its own save. A balance transfer moves the endorsement's unallocated credit
/// (assignment kind 4) with the balance, the new account allocates it, the owner settlement port and the dated open-item read
/// prove the beneficiary history, and AddEndorsementAllocationFxAndTransfer's Down refuses (52574) while such a row exists.
/// SENTETIK owner ports, rates and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly EndorsementDay = new(2026, 9, 26);

    [SqlServerFact]
    public async Task A_cross_currency_endorsement_allocation_and_its_rounding_difference_are_one_save_and_the_dishonour_reverses_both()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var tryCurrency = Guid.NewGuid();
        var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, Guid.NewGuid(),
            "invoice:v1", owners.Party, owners.Account, tryCurrency, null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 10, 15), "30000.10", null)],
            EconomicDate: new DateOnly(2026, 9, 21));
        await run.AdmitSalesInvoiceAsync(owners, invoice);
        var instrument = await EndorseAsync(run, owners, "SENTETIK-FX-1");
        var item = invoice.Installments[0].OpenItemId;

        var rates = new SyntheticRates(tryCurrency, 30m);
        var allocate = new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "1000.00",
            "SENTETIK dövizli ciro dağıtımı", EndorsementAllocatedOn, AmountCurrencyId: Currency);
        await using (var scope = run.EndorsementAllocations(CompanyA, rates: rates))
        {
            var created = await scope.Service.CreateAsync(scope.Context, Key("fx-allocate"), allocate, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "30000.10", "30"),
                (created.Outcome, created.Resource!.ItemAmount!.Money!.Amount, created.Resource.ExchangeRate));
            Assert.True((await scope.Service.CreateAsync(scope.Context, Key("fx-allocate"), allocate, CancellationToken.None)).IsReplay);
        }

        Assert.Equal((Currency, tryCurrency, "1000.00", "30000.10"), (
            await run.ScalarAsync<Guid>("SELECT CurrencyId FROM finance.CustomerInstrumentAllocations"),
            await run.ScalarAsync<Guid>("SELECT ItemCurrencyId FROM finance.CustomerInstrumentAllocations"),
            await run.ScalarAsync<string>("SELECT AmountText FROM finance.CustomerInstrumentAllocations"),
            await run.ScalarAsync<string>("SELECT ItemAmountText FROM finance.CustomerInstrumentAllocations")));
        Assert.Equal((5, 4, "0.10", "2026-09-26"), (
            await run.ScalarAsync<int>("SELECT SourceKind FROM finance.RealizedExchangeDifferences"),
            await run.ScalarAsync<int>("SELECT [State] FROM finance.RealizedExchangeDifferences"),
            await run.ScalarAsync<string>("SELECT DifferenceText FROM finance.RealizedExchangeDifferences"),
            await run.ScalarAsync<string>("SELECT CONVERT(varchar(10), SettlementDay, 23) FROM finance.RealizedExchangeDifferences")));
        Assert.Equal(("0.00", 2), (
            await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item)),
            await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item))));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        // The database refuses a half cross-currency shape the service never writes.
        var half = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentAllocations SET RateDay = NULL; SELECT 1"));
        Assert.Contains("CK_CustomerInstrumentAllocations_CrossCurrency", half.Message, StringComparison.Ordinal);

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ChangeStatusAsync(scope.Context, Key("fx-bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o "
            + "ON o.Id = r.ReversesId WHERE r.EventKind = 2 AND r.SourceKind = 5 AND r.DifferenceText = o.DifferenceText"));
        Assert.Equal("30000.10", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item)));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, (await run.SettlementAsync(invoice.InvoiceId)).Status);
    }

    [SqlServerFact]
    public async Task The_unallocated_endorsement_credit_moves_with_a_balance_transfer_and_the_new_account_allocates_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        var guard = Assert.IsType<SqlOperation>(new AddEndorsementAllocationFxAndTransfer().DownOperations[0]).Sql;
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("own-400"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "400.00", "SENTETIK",
                    EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        // A same-currency own-account allocation is P2-f1c's shape: the new guard lets it roll back.
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));
        var successorParty = Guid.NewGuid();
        var successorAccount = Guid.NewGuid();
        var owner = new FinancePartyBalanceTransferOwnerProofV1(CompanyA, owners.Party, owners.Account, "2", "2", "SENTETIK-P",
            "SENTETIK eski", successorParty, successorAccount, "1", "1", "SENTETIK-S", "SENTETIK yeni",
            FinancePartyBalanceTransferLinkKindV1.Succession, new DateOnly(2026, 9, 30), "SENTETIK hukuki dayanak",
            DateTimeOffset.UnixEpoch);
        var selection = new FinancePartyBalanceTransferSelectionV1(owners.Party, owners.Account, successorParty, successorAccount);
        await using (var scope = run.Transfers(CompanyA, owner))
        {
            var preview = await scope.Service.PreviewAuthorizedAsync(scope.Context, selection, CancellationToken.None);
            Assert.Equal((ReadOutcome.Found, 1, 1), (preview.Outcome, preview.Preview!.EndorsementCount, preview.Preview.OpenItemCount));
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.RecordAsync(scope.Context, Key("transfer"),
                new RecordFinancePartyBalanceTransferV1(Guid.NewGuid(), selection, preview.Preview.SnapshotVersion,
                    new DateOnly(2026, 10, 1), "SENTETIK hukuki devir",
                    new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(), 1, new string('b', 64))), CancellationToken.None)).Outcome);
        }

        Assert.Equal(("600.00", "600.00"), (
            await run.ScalarAsync<string>("SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 4 AND SourceId = @i",
                ("@i", instrument.Id)),
            await run.ScalarAsync<string>("SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 1 AND SourceId = @i",
                ("@i", item))));
        Assert.Equal((2L, 2L), (
            await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument.Id)),
            await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstrumentAllocationStates WHERE InstrumentId = @i",
                ("@i", instrument.Id))));
        var refusedWithCredit = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52574, refusedWithCredit.Number);

        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            var created = await scope.Service.CreateAsync(scope.Context, Key("beneficiary-600"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "3", "600.00", "SENTETIK",
                    new DateOnly(2026, 10, 2), AllocationPartyId: successorParty, AllocationAccountId: successorAccount),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, (Guid?)successorAccount), (created.Outcome, created.Resource!.AllocationAccountId));
        }

        Assert.Equal(("0.00", "0.00", "0.00"), (
            await run.ScalarAsync<string>("SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 4"),
            await run.ScalarAsync<string>("SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 1"),
            await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item))));
        // The owner settlement port proves the beneficiary allocation through the same position resolver.
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        // The dated read replays the own allocation, the transfer and the beneficiary allocation on their own dates.
        await using (var db = run.Context(CompanyA))
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var reader = new FinanceOpenItemReadService(db, company, new FixedCurrentUser(run.Actor, CompanyA), new OpenItemReadPermissions());
            foreach (var (date, party, account, outstanding) in new[]
            {
                (new DateOnly(2026, 9, 27), owners.Party, owners.Account, "1000.00"),
                (new DateOnly(2026, 9, 30), owners.Party, owners.Account, "600.00"),
                (new DateOnly(2026, 10, 1), successorParty, successorAccount, "600.00"),
            })
            {
                var read = await reader.ListAsOfAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "SENTETIK-asof", null), date,
                    FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
                Assert.Equal(ReadOutcome.Found, read.Outcome);
                var view = Assert.Single(read.Resource!.Items);
                Assert.Equal((party, account, outstanding), (view.PartyId, view.CompanyAccountId, view.OutstandingAmount.Money!.Amount));
            }

            var closed = await reader.ListAsOfAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "SENTETIK-asof", null),
                new DateOnly(2026, 10, 2), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
            Assert.Equal((ReadOutcome.Found, "0.00"), (closed.Outcome, Assert.Single(closed.Resource!.Items).OutstandingAmount.Money!.Amount));
        }

        // Each amount once: the credit and the item are the new account's; the cheque's documentary risk stays.
        var old = await RiskAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], old.DocumentaryRisk!.Amounts);
        await using (var db = run.Context(CompanyA))
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var successor = await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(successorParty, successorAccount);
            Assert.Empty(successor.OpenReceivables.Amounts);
            Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], successor.BalanceDeductions!.Amounts);
            Assert.Empty(successor.DocumentaryRisk!.Amounts);
        }
    }

    private static async Task<CustomerInstrumentView> EndorseAsync(Run run, Owners owners, string serial)
    {
        var instrument = await run.ReceiveAsync(owners, Receive(owners) with { SerialNumber = serial });
        await using var scope = run.Instruments(CompanyA, owners);
        var endorsed = await scope.Service.EndorseAsync(scope.Context, Key($"endorse-{instrument.Id:N}"),
            new CustomerInstrumentEndorseRequest(instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), EndorsementDay, null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, endorsed.Outcome);
        return endorsed.Resource!;
    }

    /// <summary>SENTETIK: one TCMB forex selling rate for every day and currency; not a Settings record.</summary>
    private sealed class SyntheticRates(Guid tryCurrencyId, decimal rate) : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => tryCurrencyId;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rate));
    }

    /// <summary>SENTETIK: the open-item read image (metadata and amount allowed) plus every other action. Not a grant.</summary>
    private sealed class OpenItemReadPermissions : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(
            new FinanceOpenItemReadAuthorityV1(context.CompanyId, context.ActorId, PermissionDecision.Allowed, PermissionDecision.Allowed));

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class SyntheticTransferOwner(FinancePartyBalanceTransferOwnerProofV1 proof) : IFinancePartyBalanceTransferOwnerPortV1
    {
        public Task<FinancePartyBalanceTransferOwnerAnswerV1> ReadAsync(FinanceContext context, Guid predecessorParty,
            Guid predecessorAccount, Guid successorParty, Guid successorAccount, CancellationToken cancellationToken) =>
            Task.FromResult(new FinancePartyBalanceTransferOwnerAnswerV1(FinancePartyBalanceTransferOwnerOutcomeV1.Available, proof));
    }

    private sealed class SyntheticTransferEvidence : IFinancePartyBalanceTransferEvidencePortV1
    {
        public Task<ReadOutcome> CheckAsync(FinanceContext context, FinancePartyBalanceTransferOwnerProofV1 owner,
            FinancePartyBalanceTransferEvidenceV1 evidence, CancellationToken cancellationToken) => Task.FromResult(ReadOutcome.Found);
    }
}
