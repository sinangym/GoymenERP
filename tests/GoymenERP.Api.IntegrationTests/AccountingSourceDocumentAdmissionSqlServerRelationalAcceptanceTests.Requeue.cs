using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>AG-064: a finalized sales invoice, handed over again by the requeue, stays one admission and one draft voucher.</summary>
    [SqlServerFact]
    public async Task A_requeued_sales_invoice_event_leaves_one_draft_voucher_with_the_same_amounts_in_real_SQL()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var handled = await OutboxRequeueProof.PoisonAndRequeueAsync(run.Factory.DatabaseConnectionString, FinalizedInvoice(),
            AccountingSalesInvoiceFinalizedInboxV1.ConsumerName, async (item, token) =>
            {
                await using var scope = run.Factory.Services.CreateAsyncScope();
                var provider = scope.ServiceProvider;
                var company = provider.GetRequiredService<ICompanyContext>();
                company.Set(item.CompanyId);
                await new AccountingSalesInvoiceFinalizedInboxConsumer(new AccountingSourceDocumentAdmissionServiceV1(
                    provider.GetRequiredService<IAccountingSourceDocumentAdmissionStoreV1>(),
                    provider.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),
                    new HostAuthority(), company, provider.GetRequiredService<ICorrelationContext>(),
                    voucherOwners: provider.GetRequiredService<IAccountingVoucherOwnerReadPortV1>()), company).HandleAsync(item, token);
            });

        Assert.Equal(3, handled);
        var counts = await run.CountsAsync(CompanyA);
        Assert.Equal((1, 1, 1), (counts.Admissions, counts.Drafts, counts.Audits));
        Assert.Equal(1440m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId = @c AND Side = 1", ("@c", CompanyA)));
        Assert.Equal(1440m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId = @c AND Side = 2", ("@c", CompanyA)));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    private static WorkInboxEventV1 FinalizedInvoice() => new(AccountingSalesInvoiceFinalizedInboxV1.SourceName,
        Guid.Parse("e0420000-0000-4000-8000-0000000000a1"), CompanyA, AccountingSalesInvoiceFinalizedInboxV1.EventType,
        AccountingSalesInvoiceFinalizedInboxV1.Version, JsonSerializer.Serialize(new
        {
            invoiceId = Invoice, documentNo = "SENTETIK-AG064-1", version = 1, admissionId = SourceDocument,
            partyId = Guid.Parse("e0420000-0000-4000-8000-000000000004"), companyAccountId = Guid.Parse("e0420000-0000-4000-8000-0000000000a2"),
            currencyId = Guid.Parse("e0420000-0000-4000-8000-000000000005"), rate = (decimal?)null, payable = 1440m,
            functionalPayable = (decimal?)null, match = (object?)null, instalments = Array.Empty<object>(), companyId = CompanyA,
            businessDate = DocumentDate, rateDay = (DateOnly?)null, functionalCurrencyId = (Guid?)null, net = 1200m, vat = 240m, withholding = 0m,
            functionalNet = (decimal?)null, functionalVat = (decimal?)null, functionalWithholding = (decimal?)null,
            lines = new[] { InvoiceLine(1, "Goods", 1000m, 200m), InvoiceLine(2, "Service", 200m, 40m) },
            invoiceDate = DocumentDate, finalizedBy = "e0420000-0000-4000-8000-000000000003",
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        new DateTimeOffset(2026, 11, 8, 9, 0, 0, TimeSpan.Zero), "SENTETIK-ag064", null);

    private static object InvoiceLine(int lineNo, string itemType, decimal net, decimal vat) => new
    {
        lineId = Guid.Parse($"e0420000-0000-4000-8000-0000000001{lineNo:D2}"), lineNo,
        productId = Guid.Parse("e0420000-0000-4000-8000-0000000000a3"), unitId = Guid.Parse("e0420000-0000-4000-8000-0000000000a4"),
        quantity = 1m, itemType, buyerSituation = "Normal", vatPercent = 20m, withholdingShare = (decimal?)null, exemptionCode = (string?)null,
        withholdingCode = (string?)null, net, vat, withholding = 0m, payable = net + vat, functionalNet = (decimal?)null,
        functionalVat = (decimal?)null, functionalWithholding = (decimal?)null, functionalPayable = (decimal?)null,
    };
}
