using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// AG-043 (FNS-D144/D157): the Onaylarım source over Finance's pending supplier advance offsets, on SYNTHETIC rows. Only
/// pending proposals are listed; the admission's actor is the maker and the advance's preparer an excluded decider; the link
/// is the supplier advances screen (no decision from the inbox); the rule carries the stored proposed amount; the follow-up
/// facts of the shared contract hold.
/// </summary>
public sealed class FinanceSupplierAdvanceOffsetWorkInboxSourceV1Tests : FinanceWorkInboxSourceContractTests
{
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");

    private protected override string ExpectedKind => "finance.supplier-advance-offset.v1";

    private protected override string ExpectedPermission => FinanceSupplierAdvancePermissionsV1.ApproveOffset;

    private protected override bool ExpectsFollowUp => true;

    // No decision from the inbox: the item opens the supplier advances screen.
    private protected override string ExpectedFollowUpLink(Guid itemId) => FinanceSupplierAdvanceOffsetWorkInboxSourceV1.ScreenPath;

    private protected override IWorkInboxSourceV1 Create(FinanceDbContext db, FinanceWorkInboxFence fence) =>
        new FinanceSupplierAdvanceOffsetWorkInboxSourceV1(db, fence);

    private protected override Guid AddPending(FinanceDbContext db, Guid company, DateTimeOffset at, string maker)
    {
        var payment = Payment(company, at, maker);
        var row = Proposal(company, payment.Id, at, maker, SupplierAdvanceOffsetProposalStatuses.Pending);
        db.ManualBankPayments.Add(payment);
        db.SupplierAdvanceOffsetProposals.Add(row);
        return row.Id;
    }

    private protected override void AddNotPending(FinanceDbContext db, Guid company, DateTimeOffset at)
    {
        var payment = Payment(company, at, Maker);
        db.ManualBankPayments.Add(payment);
        db.SupplierAdvanceOffsetProposals.AddRange(
            Proposal(company, payment.Id, at, Maker, SupplierAdvanceOffsetProposalStatuses.Approved),
            Proposal(company, payment.Id, at, Maker, SupplierAdvanceOffsetProposalStatuses.Rejected));
    }

    private protected override void AddInvalid(FinanceDbContext db, Guid company, DateTimeOffset at) =>
        // Its advance payment cannot be read: the excluded preparer is unknown, so the item is unavailable.
        db.SupplierAdvanceOffsetProposals.Add(Proposal(company, Guid.NewGuid(), at, Maker, SupplierAdvanceOffsetProposalStatuses.Pending));

    private protected override (Guid Id, string Decision, DateTimeOffset DecidedAtUtc) AddDecided(FinanceDbContext db, Guid company,
        DateTimeOffset at)
    {
        var payment = Payment(company, at, Maker);
        var row = Proposal(company, payment.Id, at, Maker, SupplierAdvanceOffsetProposalStatuses.Rejected);
        row.DecidedAtUtc = at.AddHours(2);
        db.ManualBankPayments.Add(payment);
        db.SupplierAdvanceOffsetProposals.Add(row);
        return (row.Id, WorkInboxDecisionsV1.Rejected, at.AddHours(2).ToUniversalTime());
    }

    [Fact]
    public async Task The_item_links_to_the_supplier_advances_screen_and_excludes_the_advances_preparer()
    {
        var payment = Payment(Company, Start, "SENTETIK-avans-hazirlayan");
        var proposal = Proposal(Company, payment.Id, Start, Maker, SupplierAdvanceOffsetProposalStatuses.Pending);

        var result = await ListAsync(db => { db.ManualBankPayments.Add(payment); db.SupplierAdvanceOffsetProposals.Add(proposal); });

        var item = Assert.Single(result.Items!);
        Assert.Equal("/finans/tedarikci-avanslari", item.Link);
        Assert.Equal(proposal.InvoiceId.ToString("D")[..8], item.DocumentLabel);
        Assert.Equal(Maker, item.PreparedBy);
        Assert.Equal(["SENTETIK-avans-hazirlayan"], item.ExcludedDeciders);
        Assert.True(item.Excludes("SENTETIK-avans-hazirlayan"));
        Assert.False(item.Excludes(Caller));
        Assert.Equal(
            [new WorkApprovalRuleResultV1(FinanceSupplierAdvanceOffsetWorkInboxSourceV1.ApprovalRequiredRule, null, "50000.25", null, null)],
            item.Rules);
        Assert.Contains(item.References, reference => reference.Role == "manual-bank-payment" && reference.RecordId == payment.Id);
        Assert.Contains(item.References, reference => reference.Role == "invoice" && reference.RecordId == proposal.InvoiceId);
    }

    private static ManualBankPaymentRow Payment(Guid company, DateTimeOffset at, string preparedBy) => new()
    {
        Id = Guid.NewGuid(), CompanyId = company, Version = 3, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
        TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = "200000", ProfileId = "SENTETIK-profile",
        ProfileVersion = "1", OccurredOn = new DateOnly(2026, 11, 19), Status = ManualBankPaymentStatuses.Recorded,
        PreparedBy = preparedBy, PreparedAtUtc = at.AddDays(-1), ApprovedBy = Caller, ApprovedAtUtc = at.AddDays(-1),
        RecordedBy = Caller, RecordedAtUtc = at.AddDays(-1), BankResultConfirmed = true,
    };

    private static SupplierAdvanceOffsetProposalRow Proposal(Guid company, Guid paymentId, DateTimeOffset at, string proposedBy,
        int status) => new()
    {
        Id = Guid.NewGuid(), CompanyId = company, PaymentId = paymentId, OpenItemId = Guid.NewGuid(), InvoiceId = Guid.NewGuid(),
        PurchaseOrderId = Guid.NewGuid(), PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), CurrencyId = Try,
        ProposedAmountText = "50000.25", Status = status,
        ApprovedAmountText = status == SupplierAdvanceOffsetProposalStatuses.Approved ? "50000.25" : null,
        AllocationId = status == SupplierAdvanceOffsetProposalStatuses.Approved ? Guid.NewGuid() : null,
        ProposedBy = proposedBy, ProposedAtUtc = at,
        DecidedBy = status == SupplierAdvanceOffsetProposalStatuses.Pending ? null : Caller,
        DecidedAtUtc = status == SupplierAdvanceOffsetProposalStatuses.Pending ? null : at,
        DecisionReason = status == SupplierAdvanceOffsetProposalStatuses.Rejected ? "SENTETIK-ret" : null, Version = 1,
    };
}
