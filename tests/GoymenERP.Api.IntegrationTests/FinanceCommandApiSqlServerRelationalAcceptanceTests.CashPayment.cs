using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// E-35 (FNS-D206, FNS-D207, FNS-D209) over HTTP: the cash payment (kasa tediye) reuses the manual payment routes and
/// permissions. The draft names the kind (<c>treasuryKind: "Cash"</c>), another user approves and records it, the record takes
/// its number from the cash voucher series, and a bank payment's answer still carries no <c>treasuryKind</c> member. A bank
/// reference on a cash draft is refused with its own code. Every identity and amount is SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cash_payment_is_saved_approved_by_another_user_and_recorded_with_its_own_number_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var cash = Guid.NewGuid();
        await using (var context = run.Context(CompanyA))
        {
            context.CashAccounts.Add(new CashAccountRow
            {
                Id = cash, CompanyId = CompanyA, CurrencyId = Lira, DisplayName = "SENTETIK kasa", Status = 2, Version = 2,
                ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var preparer = run.Client(Proposer, CompanyA);
        using var decider = run.Client(Approver, CompanyA);

        // A bank reference on a cash draft is refused with its own code and stores nothing.
        var withReference = CashPaymentSave(cash, "SENTETIK-REF");
        using (var refused = await preparer.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-cash-payment-reference", Guid.NewGuid().ToString("N"), withReference)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(ManualBankPaymentService.CashBankReferenceNotAllowedCode, Issue(await Json(refused)));
        }

        Guid paymentId;
        using (var saved = await preparer.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-cash-payment-save", Guid.NewGuid().ToString("N"), CashPaymentSave(cash, null))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var resource = (await Json(saved)).GetProperty("resource");
            paymentId = resource.GetProperty("id").GetGuid();
            Assert.Equal("Cash", resource.GetProperty("preparation").GetProperty("treasuryKind").GetString());
        }

        // The bank payment's answer is unchanged: no treasuryKind member at all.
        using (var bankSaved = await preparer.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-bank-payment-save", Guid.NewGuid().ToString("N"), PaymentSave(bank, linkedDocument: null))))
        {
            Assert.Equal(HttpStatusCode.OK, bankSaved.StatusCode);
            Assert.False((await Json(bankSaved)).GetProperty("resource").GetProperty("preparation")
                .TryGetProperty("treasuryKind", out _));
        }

        // SINAN-CEVAP 7884498226: the preparer checks the draft and sends it for approval first.
        using (var submitted = await preparer.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/submission",
                   "SENTETIK-cash-payment-submit", Guid.NewGuid().ToString("N"), new SubmitManualBankPaymentRequest(paymentId, "1"))))
        {
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
            Assert.Equal("Submitted", (await Json(submitted)).GetProperty("resource").GetProperty("status").GetString());
        }
        using (var self = await preparer.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/approval",
                   "SENTETIK-cash-payment-self", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(paymentId, "2"))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        }
        using (var approved = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/approval",
                   "SENTETIK-cash-payment-approve", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(paymentId, "2"))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Assert.Equal("Approved", (await Json(approved)).GetProperty("resource").GetProperty("status").GetString());
        }
        using (var recorded = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/record",
                   "SENTETIK-cash-payment-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(paymentId, "3", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
            var resource = (await Json(recorded)).GetProperty("resource");
            Assert.Equal("Recorded", resource.GetProperty("status").GetString());
            Assert.StartsWith("KTE-2026-", resource.GetProperty("documentNumber").GetProperty("number").GetString());
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE TreasuryKind = 1 AND TreasuryAccountId = @c", ("@c", cash)));
    }

    private static ManualBankPaymentDraftSaveRequest CashPaymentSave(Guid cashAccount, string? bankReference) =>
        new(null, null, new ManualBankPaymentPreparation(Party, PartyAccount, cashAccount,
            new MoneyText("1000.00", Lira),
            new ProfileReference(ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.ProfileId.ToString("D"),
                ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new DateOnly(2026, 9, 18), null, bankReference, null, ManualBankPaymentPurpose.SupplierPayment,
            FinanceTreasuryAccountKindV1.Cash), null);
}
