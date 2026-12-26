using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D259 lock 2 on real SQL Server with Finance's real TL identity: a TL cash receipt event as Finance writes it (Settings'
/// TRY id, tlEquivalent NotApplicable) becomes one voucher draft whose approval posts one TL journal. The approval reads the TL
/// candidate through the host's own Settings candidate reader when the host serves one for the company, otherwise through the
/// synthetic reader that answers the same real id. SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D259_a_TL_cash_receipt_event_with_the_real_TRY_id_drafts_one_voucher_and_its_approval_posts_one_TL_journal()
    {
        // One TL id everywhere: the event's currency, this host's TRY candidate and Settings' real identity.
        Assert.Equal(SettingsCurrencyIdentitiesV1.TurkishLira, Guid.Parse(Try));
        Assert.Equal(SettingsCurrencyIdentitiesV1.TurkishLira, VoucherTurkishLira);

        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        var cash = Guid.NewGuid();
        await DeliverOriginalCashReceiptAsync(run, cash);
        var draft = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o AND DocumentKind=N'party-cash-receipt' "
            + "AND Status=1 AND CurrencyId=@try AND ExchangeRate IS NULL", ("@c", CompanyA), ("@o", cash), ("@try", SettingsCurrencyIdentitiesV1.TurkishLira));

        var hostReader = false;
        await using var owner = new VoucherApprovalScope(run, currencies: services => HostTlCandidates(services, out hostReader));
        output.WriteLine($"TL candidate read through the host's own Settings reader: {hostReader}");
        var answer = await owner.Service.ApproveAsync(draft, 1, Key("tl-cash-receipt"));

        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        var journal = answer.Resource!.JournalId!.Value;
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Id=@j AND CurrencyId=@try",
            ("@c", CompanyA), ("@j", journal), ("@try", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal((1000m, 1000m), (
            await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)),
            await run.ScalarAsync<decimal>("SELECT SUM(Credit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal))));
    }

    /// <summary>The host's Settings candidate reader when it answers one TRY for the company; else the synthetic real-id reader.</summary>
    private static ISettingsMoneyCandidateReader HostTlCandidates(IServiceProvider services, out bool hostReader)
    {
        var host = services.GetService<ISettingsMoneyCandidateReader>();
        try
        {
            var candidates = host?.GetMoneyCurrencyCandidatesAsync().GetAwaiter().GetResult();
            if (candidates is not null && candidates.Count(x => x.Code == "TRY") == 1)
            {
                Assert.Equal(SettingsCurrencyIdentitiesV1.TurkishLira, candidates.Single(x => x.Code == "TRY").CurrencyId);
                hostReader = true;
                return host!;
            }
        }
        catch (SettingsPrerequisiteException)
        {
        }

        hostReader = false;
        return new VoucherCurrencies();
    }
}
