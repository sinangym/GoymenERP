using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// S10 + FNS-D270 through the manual payment command: a customer refund request reserves its amount
/// from its draft save; it is measured at draft save, approval and record against the one refundable figure (409 above it by
/// even 0.01, 503 without the composed cash-use owner); its own reservation is never deducted twice; reducing a draft frees the
/// difference. A supplier payment is never limited by it.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    [Fact]
    public async Task A_refund_request_reserves_its_amount_at_draft_save_exactly_at_the_limit_and_a_second_one_kurus_is_refused()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "1250.50");
        var nothing = new HeldPort("0");
        ManualBankPaymentCommandResult first;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: nothing))
        {
            first = await maker.Service.DraftSaveAsync(maker.Context, Key("reserve-1"), RefundDraft("1250.50"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
            var second = await maker.Service.DraftSaveAsync(maker.Context, Key("reserve-2"), RefundDraft("0.01"), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
                (second.Outcome, Assert.Single(second.Issues).Code));
            // Resubmitting the same request is not reserved twice.
            var revised = await maker.Service.DraftSaveAsync(maker.Context, Key("reserve-1-again"),
                RefundDraft("1250.50") with { PaymentId = first.Resource!.Id, ExpectedVersion = first.Resource.Version }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, revised.Outcome);
            // Reducing it frees the difference: a 250.50 request now fits.
            var reduced = await maker.Service.DraftSaveAsync(maker.Context, Key("reserve-1-reduced"),
                RefundDraft("1000.00") with { PaymentId = first.Resource.Id, ExpectedVersion = revised.Resource!.Version }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, reduced.Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await maker.Service.DraftSaveAsync(maker.Context, Key("reserve-3"),
                RefundDraft("250.50"), CancellationToken.None)).Outcome);
        }

        await using var verify = run.Context();
        Assert.Equal(2, await verify.ManualBankPayments.CountAsync());
    }

    [Fact]
    public async Task A_customer_refund_of_cash_a_shipment_used_is_refused_at_approval_and_at_record_with_409_and_writes_no_money_event()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "7250.50");
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: new HeldPort("0")))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("refund-draft"), RefundDraft("1250.50"), CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        // A shipment now uses 6 000.01 of the 7 250.50: the 1 250.50 request no longer fits (6 000 would).
        var held = new HeldPort("6000.01");
        ManualBankPaymentCommandResult refusedApproval;
        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: held))
        {
            refusedApproval = await checker.Service.ApproveAsync(checker.Context, Key("refund-approve-refused"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.VersionConflict, "money.amount", FinanceCustomerRefundCashUseGuard.ExceedsCode),
            (refusedApproval.Outcome, Assert.Single(refusedApproval.Issues).Field, refusedApproval.Issues[0].Code));

        // Exactly at the limit (6 000 used): approved; the use then grows: the record refuses, the payment stays approved.
        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: new HeldPort("6000")))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("refund-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        await using (var recorder = run.Scope("checker", new AllowAll(), customerCashUses: held))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("refund-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, FinanceCustomerRefundCashUseGuard.ExceedsCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
        Assert.Equal(ManualBankPaymentStatuses.Approved, (await verify.ManualBankPayments.SingleAsync()).Status);
    }

    /// <summary>proje (23 Aralık): without the composed cash-use port a customer refund request is refused 503, never let through.</summary>
    [Fact]
    public async Task A_customer_refund_without_a_composed_cash_use_port_is_refused_503()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "5000.00");
        await using var maker = run.Scope("maker", new AllowAll());
        var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("uncomposed-draft"), RefundDraft("1.00"), CancellationToken.None);
        Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundCashUseGuard.UnavailableCode),
            (refused.Outcome, Assert.Single(refused.Issues).Code));
    }

    /// <summary>proje (23 Aralık, kural): an unknown shipment use refuses the refund 503 at draft save, approval and record.</summary>
    [Fact]
    public async Task An_unknown_shipment_cash_use_refuses_the_refund_503_at_draft_save_approval_and_record()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "5000.00");
        var unknown = new HeldPort(null);
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: unknown))
        {
            Assert.Equal(CommandOutcome.Unavailable, (await maker.Service.DraftSaveAsync(maker.Context, Key("unknown-draft"),
                RefundDraft("1.00"), CancellationToken.None)).Outcome);
        }

        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: new HeldPort("0")))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("known-draft"), RefundDraft("1.00"), CancellationToken.None);
        }

        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: unknown))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("unknown-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.Unavailable, FinanceCustomerRefundCashUseGuard.UnavailableCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: new HeldPort("0")))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("known-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }

        await using (var recorder = run.Scope("checker", new AllowAll(), customerCashUses: unknown))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("unknown-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, refused.Outcome);
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task A_supplier_payment_is_never_limited_by_a_customer_shipment_cash_use()
    {
        await using var run = await Run.StartAsync();
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: new HeldPort("6000")))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("supplier-draft"), Draft(), CancellationToken.None);
        }

        await using var checker = run.Scope("checker", new AllowAll(), customerCashUses: new HeldPort("6000"));
        var approved = await checker.Service.ApproveAsync(checker.Context, Key("supplier-approve"),
            new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
    }

    private static ManualBankPaymentDraftSaveRequest RefundDraft(string amount)
    {
        var request = Draft();
        return request with
        {
            Preparation = request.Preparation with
            {
                Money = new MoneyText(amount, Currency), Purpose = ManualBankPaymentPurpose.CustomerAdvanceRefund,
            },
        };
    }

    /// <summary>A SYNTHETIC recorded bank receipt of the customer: collected money a refund may give back.</summary>
    private static async Task SeedCollectedAsync(Run run, string amount)
    {
        await using var db = run.Context();
        var at = new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero);
        db.MoneyEvents.Add(new MoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = Guid.NewGuid(), Kind = MoneyEventKinds.ManualBankReceiptRecorded,
            PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Currency, AmountText = amount,
            ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = new DateOnly(2026, 9, 1), RecordedAtUtc = at,
            RecordedBy = "SENTETIK-seed", CorrelationId = "SENTETIK-seed",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A SYNTHETIC shipment owner: <c>held</c> used, or null = unreadable (CashUseUnknown).</summary>
    private sealed class HeldPort(string? held) : IFinanceCustomerCashUsePortV1
    {
        public string LockResource(Guid companyId, Guid companyAccountId) => $"SENTETIK:{companyId:N}:{companyAccountId:N}";

        public Task<FinanceCustomerCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<FinanceCustomerCashUseV1?>(held is null ? null : new(companyId, partyId, companyAccountId, currencyId, held, []));
    }
}
