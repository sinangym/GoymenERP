using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-080 / Q-06: an offset may not close the returned part of a purchase invoice (SENTETIK 100,000 / 60,000).</summary>
public sealed partial class FinancePartyOffsetServiceTests
{
    [Fact]
    public async Task AG080_an_offset_closes_at_most_the_purchase_invoice_payable_less_its_pending_return()
    {
        await using var run = new Run();
        var receivable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Receivable, "100000.00");
        var payable = await run.SeedAsync(FinanceOpenItemDirectionCodes.Payable, "100000.00");
        var invoice = await run.Db.OpenItems.AsNoTracking().Where(x => x.Id == payable).Select(x => x.SourceId).SingleAsync();
        var company = new CompanyContext(); company.Set(run.Company);
        var proposer = new FinancePartyOffsetServiceV1(run.Db, company, new User(run.Company, Run.ProposerId), new Permissions(null),
            new Period(), run.RateSource, run.Audit,
            new(new(FinancePartyOffsetPermissionsV1.Propose, ["SENTETIK-YETKI"], "Web"),
                new(FinancePartyOffsetPermissionsV1.Approve, ["SENTETIK-YETKI"], "Web")),
            TimeProvider.System, supplierReturns: new Pending(invoice, run.Lira, "60000.00"));

        var over = await proposer.ProposeAsync(run.ProposerContext, new("ag080-offset-over"),
            run.Request(receivable, payable, "40000.01"), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierReturnPaymentCap.ExceedsCode), (over.Outcome, over.Code));
        var within = await proposer.ProposeAsync(run.ProposerContext, new("ag080-offset-within"),
            run.Request(receivable, payable, "40000.00"), default);
        Assert.Equal(CommandOutcome.Succeeded, within.Outcome);
    }

    private sealed class Pending(Guid invoice, Guid currency, string amount) : IFinanceSupplierReturnPendingPortV1
    {
        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceSupplierReturnPendingResultV1(true,
                invoiceIds.Select(id => new FinanceSupplierReturnPendingV1(id, currency, id == invoice ? amount : "0", "1")).ToArray()));
    }
}
