using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-078: every status step of a cheque is its own document on the two accounts the mapping names for that step. A 10,000 customer
    /// cheque is received and collected, a 5,000 cheque is given and 40 is offset: one draft each after the mapping, however often they are
    /// delivered. A returned cheque without a mapped step and an offset taken back stay waiting without a voucher.
    /// </summary>
    [SqlServerFact]
    public async Task Cheque_steps_and_an_offset_become_one_draft_each_and_an_unmapped_step_or_a_taken_back_offset_waits()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        Guid cheque = Guid.NewGuid(), returned = Guid.NewGuid(), given = Guid.NewGuid(), offset = Guid.NewGuid();

        await DeliverAllAsync();
        Assert.Equal(new Counts(7, 0, 0, 7), await run.CountsAsync(CompanyA));

        await ActivateMovementMappingAsync(run,
            Row("customer-instrument", "finance-debit", Export601, "New-InPortfolio"), Row("customer-instrument", "finance-credit", Receivable120, "New-InPortfolio"),
            Row("customer-instrument", "finance-debit", Expense770, "InPortfolio-Collected"), Row("customer-instrument", "finance-credit", Export601, "InPortfolio-Collected"),
            Row("given-instrument", "finance-debit", Payable320, "New-Issued"), Row("given-instrument", "finance-credit", Revenue600, "New-Issued"),
            Row("party-offset", "finance-debit", Payable320, null), Row("party-offset", "finance-credit", Receivable120, null));
        await DeliverAllAsync();

        // The returned cheque was first received like the other one, so its first step is booked and only its return waits.
        Assert.Equal(5, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE Status = 1 AND VoucherDraftId IS NULL "
            + "AND ((DocumentKind = N'customer-instrument' AND ReasonCode = N'mapping_pending') OR (DocumentKind = N'party-offset-reversal' AND ReasonCode = N'finance_reversal_pending'))"));
        // Net effect: the cheque account closes to the returned cheque only, and debit equals credit.
        Assert.Equal(10000m, await NetAsync(Export601));
        Assert.Equal(-20040m, await NetAsync(Receivable120));
        Assert.Equal(10000m, await NetAsync(Expense770));
        Assert.Equal(5040m, await NetAsync(Payable320));
        Assert.Equal(-5000m, await NetAsync(Revenue600));

        async Task DeliverAllAsync()
        {
            await StepAsync("customer-instrument", cheque, 1, null, "InPortfolio", "10000.00");
            await StepAsync("customer-instrument", cheque, 2, "InPortfolio", "Collected", "10000.00");
            await StepAsync("customer-instrument", returned, 1, null, "InPortfolio", "10000.00");
            await StepAsync("customer-instrument", returned, 2, "InPortfolio", "Dishonoured", "10000.00");
            await StepAsync("given-instrument", given, 1, null, "Issued", "5000.00");
            await DeliverAsync("party-offset", "finance.party-offset.approved.v1", offset, 2, "40.00", "null", "null");
            await DeliverAsync("party-offset-reversal", "finance.party-offset.reversal-approved.v1", ReversalOf(offset), 1, "40.00", "null", $"\"{offset}\"");
        }

        Task StepAsync(string kind, Guid source, int version, string? from, string to, string amount) =>
            DeliverAsync(kind, $"finance.{kind}.moved.v1", source, version, amount,
                $$"""{"kind":"Cheque","fromStatus":{{(from is null ? "null" : $"\"{from}\"")}},"toStatus":"{{to}}","dueOn":"2026-12-31"}""", "null");

        async Task DeliverAsync(string kind, string type, Guid source, int version, string amount, string instrument, string reverses)
        {
            var id = Guid.NewGuid();
            var json = $$""""
                {"eventId":"{{id}}","companyId":"{{CompanyA}}","sourceKind":"{{kind}}","sourceId":"{{source}}","sourceVersion":"{{version}}",
                "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004","treasury":null,
                "money":{"amount":"{{amount}}","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"{{amount}}"},
                "economicDay":"2026-11-08","recordedAtUtc":"2026-11-08T09:00:00+00:00","recordedBy":"a7800000-0000-4000-8000-0000000000aa",
                "profile":{{(instrument == "null" ? "null" : """{"profileId":"SENTETIK-profile","version":"4"}""")}},"reversesSourceId":{{reverses}},
                "reversesSourceVersion":{{(reverses == "null" ? "null" : "\"2\"")}},"instrument":{{instrument}}}
                """";
            await WithAdmissionAsync(run, false, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
                new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-instrument", null),
                CancellationToken.None));
        }

        Task<decimal> NetAsync(Guid account) => run.ScalarAsync<decimal>("SELECT SUM(CASE Side WHEN 1 THEN Amount ELSE -Amount END) "
            + "FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId = @c AND AccountId = @a", ("@c", CompanyA), ("@a", account));

        static object Row(string purpose, string key, Guid account, string? step) => new { purpose, mappingKey = key, accountId = account, linePurpose = step };

        static Guid ReversalOf(Guid source) => new([.. source.ToByteArray().Select(value => (byte)~value)]);
    }
}
