using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class PaymentReversalProposalServiceTests
{
    [Fact]
    public async Task An_advance_with_a_marked_refund_in_force_is_not_reversed_until_that_refund_is()
    {
        // FNS-D263: reversing both sides of the same money would give the supplier account the refund twice.
        await using var run = await Run.StartAsync();
        var proposal = await run.ProposeAsync("maker");
        var refund = Guid.NewGuid();
        await using (var db = run.Context())
        {
            var payment = await db.ManualBankPayments.SingleAsync();
            db.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = refund, CompanyId = Company, Version = 2, PartyId = payment.PartyId, CompanyAccountId = payment.CompanyAccountId,
                TreasuryAccountId = payment.TreasuryAccountId, CurrencyId = payment.CurrencyId, AmountText = "250.50",
                ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = ReversalOn, Stage = ReceiptStages.Recorded,
                RecordedAtUtc = At, RecordedBy = "recorder", CreatedAtUtc = At, CreatedBy = "recorder", UpdatedAtUtc = At,
                UpdatedBy = "recorder", Purpose = (int)ManualReceiptPurposeV1.SupplierAdvanceRefund, RefundsAdvanceId = payment.Id,
                PurposeChosenBy = "recorder",
                AdvanceAmountText = "250.50",
            });
            await db.SaveChangesAsync();
        }

        await using (var checker = run.Scope("checker"))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("approve-refunded"),
                new ApprovePaymentReversalRequest(proposal, "1"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ManualReceiptPurposeCodesV1.PaymentHasRefund),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }
        await using (var db = run.Context())
        {
            Assert.Equal(0, await db.OutgoingMoneyEventReversals.CountAsync());
            db.ReversalProposals.Add(new ReversalProposalRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, OriginalSourceId = refund, OccurredOn = ReversalOn, Reason = "SENTETIK",
                Status = ReversalProposalStatuses.Approved, ProposedBy = "a", ProposedAtUtc = At, DecidedBy = "b", DecidedAtUtc = At,
                ReversalSourceId = Guid.NewGuid(), Version = 2,
            });
            await db.SaveChangesAsync();
        }

        await using var again = run.Scope("checker");
        Assert.Equal(CommandOutcome.Succeeded, (await again.Service.ApproveAsync(again.Context, Key("approve-after-refund-reversal"),
            new ApprovePaymentReversalRequest(proposal, "1"), CancellationToken.None)).Outcome);
    }
}
