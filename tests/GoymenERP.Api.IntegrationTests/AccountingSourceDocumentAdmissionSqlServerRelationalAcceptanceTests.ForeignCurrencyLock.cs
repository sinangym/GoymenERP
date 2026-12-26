using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// FNS-D259 second lock: a source voucher draft whose currency is not the TL currency and that carries no exchange rate (here
    /// seeded past the first lock by changing a real draft's currency) is refused at approval with the defined code and writes no
    /// journal; the same draft back in TL posts once.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D259_a_source_voucher_draft_in_another_currency_without_a_rate_is_refused_at_approval_and_writes_no_journal()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var id = (await run.AdmitAsync(CompanyA, Request(CompanyA) with { OfficialInvoiceNo = "SENTETIK-FX-1" })).VoucherDraftId!.Value;
        var lira = await run.ScalarAsync<Guid>("SELECT CurrencyId FROM accounting.SourceDocumentVoucherDrafts WHERE Id=@d", ("@d", id));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE Id=@d AND ExchangeRate IS NULL", ("@d", id)));

        await run.ExecuteAsync($"UPDATE accounting.SourceDocumentVoucherDrafts SET CurrencyId='{SettingsCurrencyIdentitiesV1.UnitedStatesDollar:D}' WHERE Id='{id:D}'");
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, id, _ => Task.CompletedTask));
        Assert.Equal("source_voucher_amount_unaccepted", refused.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM accounting.SourceDocumentVoucherDrafts WHERE Id=@d", ("@d", id)));

        await run.ExecuteAsync($"UPDATE accounting.SourceDocumentVoucherDrafts SET CurrencyId='{lira:D}' WHERE Id='{id:D}'");
        var posted = await ApproveVoucher(run, id, _ => Task.CompletedTask);
        Assert.Equal(("Posted", (Guid?)id), (posted.Status, posted.JournalId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
    }
}
