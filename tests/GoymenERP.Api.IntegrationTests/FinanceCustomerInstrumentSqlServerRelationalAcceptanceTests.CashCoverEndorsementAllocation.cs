using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D527 (2) over real SQL and the real endorse, endorsement
/// allocation, settle-endorsement and dishonour commands: in the CASH cover an endorsement allocation that closed an overdue
/// item is no payment of it — the item stays in the overdue debt (Hold) — while the cheque is merely Endorsed; once the
/// endorsee's collection is VERIFIED with a document (FNS-D276) the allocation pays the item (it is never counted twice: the
/// allocated part is not collected money); a dishonour re-opens the item (Hold). The credit (Vadeli)
/// risk keeps the P2-f1a rule throughout the endorsed stage: the allocated item is not an open receivable. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_cover_keeps_an_overdue_item_closed_by_an_endorsement_allocation_open_until_the_endorsees_collection_is_verified()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("cover-allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "1000.00",
                    "SENTETIK ciro dağıtımı", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        // The item is stored Closed by the endorsement allocation.
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item)));

        // Ciro (Endorsed): the cash cover still owes the 1000 overdue (Hold); the credit risk keeps the allocation (no open item).
        var endorsed = await CashCoverAnswerAsync(run, owners, invoice.InvoiceId);
        Assert.Equal(("1000", "0", "0"), (endorsed.OverdueDebtText, endorsed.CollectedAvailableText,
            Assert.Single(endorsed.CashUseInvoices).AllocatedAmountText));
        Assert.Empty((await CashCoverRiskAsync(run, owners)).OpenReceivables.Amounts);

        var version = await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument.Id));
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var settled = await scope.Service.ChangeStatusAsync(scope.Context, Key("cover-allocation-settle"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CustomerInstrumentTransition.SettleEndorsement, instrument.DueOn, null, null,
                    SettlementEvidence("SENTETIK-COVER-ALLOC-1", instrument.DueOn)), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.EndorsementSettled),
                (settled.Outcome, settled.Resource!.Status));
        }

        // Ciro sonrası belgeli tahsil (FNS-D276): the allocation pays the item (no overdue debt), nothing more is collected
        // money (all 1000 is allocated; the per-invoice Allocated figure counts receipt allocations only); the version moved.
        var collected = await CashCoverAnswerAsync(run, owners, invoice.InvoiceId);
        Assert.Equal(("0", "0", "0"), (collected.OverdueDebtText, Assert.Single(collected.CashUseInvoices).AllocatedAmountText,
            collected.CollectedAvailableText));
        Assert.NotEqual(endorsed.SourceVersion, collected.SourceVersion);
        Assert.Empty((await CashCoverRiskAsync(run, owners)).OpenReceivables.Amounts);
    }

    [SqlServerFact]
    public async Task Cash_cover_holds_an_overdue_item_whose_endorsement_allocation_was_dishonoured()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("cover-bounce-allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", invoice.Installments[0].OpenItemId,
                    "1", "1000.00", "SENTETIK ciro dağıtımı", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        var version = await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument.Id));
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CustomerInstrumentStatus.Bounced, (await scope.Service.ChangeStatusAsync(scope.Context,
                Key("cover-allocation-bounce"), new CustomerInstrumentStatusChangeRequest(instrument.Id,
                    version.ToString(System.Globalization.CultureInfo.InvariantCulture), CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Resource!.Status);
        }

        // Karşılıksız: the allocation is released and the item re-opened — overdue 1000 (Hold), counted once.
        Assert.Equal("1000", (await CashCoverAnswerAsync(run, owners, invoice.InvoiceId)).OverdueDebtText);
    }

    private static async Task<FinancePartyCashCoverV1> CashCoverAnswerAsync(Run run, Owners owners, Guid invoiceId)
    {
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        IFinancePartyCashCoverReadV1 port = new FinancePartyCashCoverReadV1(db, company);
        var answer = await port.ReadAsync(new FinancePartyCashCoverRequestV1(CompanyA, owners.Party, owners.Account, Currency,
            new DateOnly(2026, 12, 23), [new FinanceCashUseInvoiceV1(invoiceId, "0")]), CancellationToken.None);
        Assert.NotNull(answer);
        return answer;
    }
}
