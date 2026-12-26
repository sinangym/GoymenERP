using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 + FNS-D270 over real SQL and the REAL manual payment commands: a customer refund is
/// refused 503 (finance_customer_refund_cash_use_unavailable) at draft save, approval and record while the shipment cash use is
/// unknown, and is capped to the kuruş at the customer's refundable money (a request reserves its amount from its draft).
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_customer_refund_is_refused_503_at_draft_approval_and_record_while_shipment_use_is_unknown_and_capped_to_the_kurus_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var receipt = await run.SaveDraftAsync(owners, "500.00");
        await using (var recording = run.Service(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recording.Service.RecordAsync(recording.Context, Key("cap-receipt"),
                new RecordRequest(receipt.Id, receipt.Version), CancellationToken.None)).Outcome);
        }

        var unknown = new UnknownCashUsePort();
        ManualBankPaymentDraftSaveRequest Refund(string amount) => new(null, null,
            new ManualBankPaymentPreparation(owners.Party, owners.Account, owners.Bank, new MoneyText(amount, Currency),
                new ProfileReference(ProfileId.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK avans iadesi",
                ManualBankPaymentPurpose.CustomerAdvanceRefund), null);

        ManualBankPaymentCommandResult draft;
        await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-maker", customerCashUses: unknown))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("cap-unknown-draft"), Refund("100.00"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundCashUseGuard.UnavailableCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-maker"))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("cap-draft"), Refund("100.00"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
            // 500 collected − 100 reserved = 400: 400.01 is refused (409), exactly 400.00 passes.
            var over = await maker.Service.DraftSaveAsync(maker.Context, Key("cap-over"), Refund("400.01"), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
                (over.Outcome, Assert.Single(over.Issues).Code));
            Assert.Equal(CommandOutcome.Succeeded,
                (await maker.Service.DraftSaveAsync(maker.Context, Key("cap-exact"), Refund("400.00"), CancellationToken.None)).Outcome);
        }

        ManualBankPaymentCommandResult approved;
        await using (var checker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker", customerCashUses: unknown))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("cap-unknown-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, refused.Outcome);
        }

        await using (var checker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker"))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("cap-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        }

        await using (var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker", customerCashUses: unknown))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("cap-unknown-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, BankResultConfirmed: true),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, refused.Outcome);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p", ("@p", owners.Party)));
        await using (var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker"))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Service.RecordAsync(recorder.Context, Key("cap-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, BankResultConfirmed: true),
                CancellationToken.None)).Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p", ("@p", owners.Party)));
    }

    /// <summary>The SYNTHETIC shipment owner whose answer cannot be read (CashUseUnknown).</summary>
    private sealed class UnknownCashUsePort : IFinanceCustomerCashUsePortV1
    {
        public string LockResource(Guid companyId, Guid companyAccountId) => $"SENTETIK-cash-use:{companyId:N}:{companyAccountId:N}";

        public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK: sevk kullanımı okunamadı.");
    }
}
