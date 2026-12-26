using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using FixedAuthority = GoymenERP.Finance.UnitTests.FinancePartyCreditLimitWorkInboxSourceV1Tests.FixedAuthority;
using FixedUser = GoymenERP.Finance.UnitTests.FinancePartyCreditLimitWorkInboxSourceV1Tests.FixedUser;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// E-35 (FNS-D207, FNS-D210): the Work inbox source over recorded cash receipts waiting for the second person, on SYNTHETIC
/// rows. Only a Recorded, Cash, Pending receipt is listed; the recorder is the maker; the rule carries the stored amount; the
/// cash account's name labels the <c>cash-account</c> reference; a decided receipt is still read for the replay, never
/// offered as pending; a bank receipt or a draft is not this kind's item.
/// </summary>
public sealed class FinanceCashReceiptWorkInboxSourceV1Tests : FinanceWorkInboxSourceContractTests
{
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");

    private protected override string ExpectedKind => "finance.cash-receipt.v1";

    private protected override string ExpectedPermission => FinancePermissionNames.ReceiptApprove;

    private protected override IWorkInboxSourceV1 Create(FinanceDbContext db, FinanceWorkInboxFence fence) =>
        new FinanceCashReceiptWorkInboxSourceV1(db, fence);

    private protected override Guid AddPending(FinanceDbContext db, Guid company, DateTimeOffset at, string maker)
    {
        var row = Receipt(company, at, maker, ReceiptApprovalStatuses.Pending, "100");
        db.ReceiptDrafts.Add(row);
        return row.Id;
    }

    private protected override void AddNotPending(FinanceDbContext db, Guid company, DateTimeOffset at)
    {
        db.ReceiptDrafts.Add(Receipt(company, at, Maker, ReceiptApprovalStatuses.Approved, "100"));
        db.ReceiptDrafts.Add(Receipt(company, at, Maker, ReceiptApprovalStatuses.Rejected, "100"));
        // A bank receipt, and a cash draft not yet recorded.
        var bank = Receipt(company, at, Maker, null, "100");
        bank.TreasuryKind = TreasuryKinds.Bank;
        db.ReceiptDrafts.Add(bank);
        var draft = Receipt(company, at, Maker, ReceiptApprovalStatuses.Pending, "100");
        draft.Stage = ReceiptStages.Draft;
        draft.RecordedAtUtc = null;
        draft.RecordedBy = null;
        db.ReceiptDrafts.Add(draft);
    }

    private protected override void AddInvalid(FinanceDbContext db, Guid company, DateTimeOffset at) =>
        // A pending cash receipt whose stored amount is not the owner's exact decimal.
        db.ReceiptDrafts.Add(Receipt(company, at, Maker, ReceiptApprovalStatuses.Pending, "1,5"));

    [Fact]
    public async Task The_rule_carries_the_stored_amount_and_the_cash_account_name_labels_its_reference()
    {
        var cash = new CashAccountRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = Try, DisplayName = "SENTETIK merkez kasa", Status = 2,
            Version = 2, ProposedBy = "SENTETIK-kasa-oneren", ProposedAtUtc = Start, DecidedBy = "SENTETIK-kasa-onaylayan",
            DecidedAtUtc = Start, UpdatedAtUtc = Start,
        };
        var receipt = Receipt(Company, Start, Maker, ReceiptApprovalStatuses.Pending, "75.10", "SENTETIK-KTH-1");
        receipt.TreasuryAccountId = cash.Id;

        var result = await ListAsync(db =>
        {
            db.CashAccounts.Add(cash);
            db.ReceiptDrafts.Add(receipt);
        });

        var item = Assert.Single(result.Items!);
        Assert.Equal("SENTETIK-KTH-1", item.DocumentLabel);
        Assert.Equal("/onaylarim/finance.cash-receipt.v1/" + receipt.Id.ToString("D"), item.Link);
        Assert.Equal(Maker, item.PreparedBy);
        Assert.Equal(
            [new WorkApprovalRuleResultV1(FinanceCashReceiptWorkInboxSourceV1.ApprovalRequiredRule, null, "75.1", null, null)],
            item.Rules);
        Assert.Contains(item.References, reference => reference.Role == "cash-account" && reference.RecordId == cash.Id
            && reference.Label == "SENTETIK merkez kasa");
        Assert.Contains(item.References, reference => reference.Role == "manual-receipt" && reference.RecordId == receipt.Id
            && reference.Link == "/finans/tahsilatlar/" + receipt.Id.ToString("D"));
        Assert.Equal(["manual-receipt", "party", "company-account", "cash-account", "currency"],
            item.References.Select(reference => reference.Role));
    }

    [Fact]
    public async Task The_decision_read_offers_a_pending_receipt_keeps_a_decided_one_for_its_replay_and_ignores_a_bank_receipt()
    {
        var database = $"finance-cash-receipt-inbox-{Guid.NewGuid():N}";
        var pending = Receipt(Company, Start, Maker, ReceiptApprovalStatuses.Pending, "10");
        var approved = Receipt(Company, Start, Maker, ReceiptApprovalStatuses.Approved, "10");
        var bank = Receipt(Company, Start, Maker, null, "10");
        bank.TreasuryKind = TreasuryKinds.Bank;
        var company = new CompanyContext();
        company.Set(Company);
        await using (var seed = Db(database, company))
        {
            seed.ReceiptDrafts.AddRange(pending, approved, bank);
            await seed.SaveChangesAsync();
        }

        await using var db = Db(database, company);
        var source = new FinanceCashReceiptWorkInboxSourceV1(db, new FinanceWorkInboxFence(company,
            new FixedUser(Caller, [Company]), new FixedAuthority(true, true)));
        var context = Context();

        var offered = await source.ReadDecisionAsync(context, pending.Id, CancellationToken.None);
        var retained = await source.ReadDecisionAsync(context, approved.Id, CancellationToken.None);

        Assert.NotNull(offered);
        Assert.True(offered.Pending);
        Assert.Equal("2", offered.SourceVersion);
        Assert.Equal(Maker, offered.Item.PreparedBy);
        Assert.NotNull(retained);
        Assert.False(retained.Pending);
        Assert.Null(await source.ReadDecisionAsync(context, bank.Id, CancellationToken.None));
        Assert.Null(await source.ReadDecisionAsync(context, Guid.NewGuid(), CancellationToken.None));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task The_decision_read_shows_the_chosen_purpose_who_chose_it_and_the_accounts_open_advances()
    {
        // FNS-D263 (b): 500.00 is chosen as the customer's while the account still has a 200.00 supplier advance open.
        var receipt = Receipt(Company, Start, Maker, ReceiptApprovalStatuses.Pending, "500.00");
        (receipt.Purpose, receipt.PurposeChosenBy, receipt.ConfirmedOpenAdvanceText) =
            ((int)ManualReceiptPurposeV1.CustomerReceipt, "SENTETIK-secen", "200.00");
        var company = new CompanyContext();
        company.Set(Company);
        var database = $"finance-cash-receipt-inbox-{Guid.NewGuid():N}";
        await using (var seed = Db(database, company))
        {
            seed.ReceiptDrafts.Add(receipt);
            seed.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, Version = 3, PartyId = receipt.PartyId,
                CompanyAccountId = receipt.CompanyAccountId, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Try, AmountText = "200.00",
                ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = receipt.OccurredOn, Status = ManualBankPaymentStatuses.Recorded,
                PreparedBy = "a", PreparedAtUtc = Start, ApprovedBy = "b", ApprovedAtUtc = Start, RecordedBy = "c", RecordedAtUtc = Start,
                BankResultConfirmed = true, Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
            });
            await seed.SaveChangesAsync();
        }

        await using var db = Db(database, company);
        var source = new FinanceCashReceiptWorkInboxSourceV1(db, new FinanceWorkInboxFence(company,
            new FixedUser(Caller, [Company]), new FixedAuthority(true, true)));
        var read = await source.ReadDecisionAsync(Context(), receipt.Id, CancellationToken.None);
        Assert.Equal([("receipt-purpose-customer", "SENTETIK-secen"), ("open-supplier-advance", "200.00")],
            read!.Item.References.Skip(5).Select(reference => (reference.Role, reference.Label)));
        Assert.All(read.Item.References, reference => Assert.True(WorkInboxRulesV1.IsValidReference(reference)));
    }

    [Fact]
    public async Task Another_companys_receipt_and_cash_account_are_never_read_or_used_as_a_label()
    {
        // #1423 review P3-5: the list, the decision read and the cash-name read are all company-filtered.
        var database = $"finance-cash-receipt-inbox-{Guid.NewGuid():N}";
        var foreignCash = new CashAccountRow
        {
            Id = Guid.NewGuid(), CompanyId = OtherCompany, CurrencyId = Try, DisplayName = "SENTETIK yabanci kasa", Status = 2,
            Version = 2, ProposedBy = "SENTETIK-kasa-oneren", ProposedAtUtc = Start, DecidedBy = "SENTETIK-kasa-onaylayan",
            DecidedAtUtc = Start, UpdatedAtUtc = Start,
        };
        var foreign = Receipt(OtherCompany, Start.AddMinutes(-5), Maker, ReceiptApprovalStatuses.Pending, "10");
        var own = Receipt(Company, Start, Maker, ReceiptApprovalStatuses.Pending, "20");
        own.TreasuryAccountId = foreignCash.Id;
        var otherContext = new CompanyContext();
        otherContext.Set(OtherCompany);
        await using (var seed = Db(database, otherContext))
        {
            seed.CashAccounts.Add(foreignCash);
            seed.ReceiptDrafts.Add(foreign);
            await seed.SaveChangesAsync();
        }
        var company = new CompanyContext();
        company.Set(Company);
        await using (var seed = Db(database, company))
        {
            seed.ReceiptDrafts.Add(own);
            await seed.SaveChangesAsync();
        }

        await using var db = Db(database, company);
        var source = new FinanceCashReceiptWorkInboxSourceV1(db, new FinanceWorkInboxFence(company,
            new FixedUser(Caller, [Company]), new FixedAuthority(true, true)));
        var list = await source.ListPendingAsync(Context(), 10, CancellationToken.None);

        var item = Assert.Single(list.Items!);
        Assert.Contains(item.References, reference => reference.Role == "manual-receipt" && reference.RecordId == own.Id);
        Assert.DoesNotContain(item.References, reference => reference.Label == "SENTETIK yabanci kasa");
        Assert.Null(await source.ReadDecisionAsync(Context(), foreign.Id, CancellationToken.None));
    }

    private static FinanceDbContext Db(string database, ICompanyContext company) => new(
        new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);

    private static ReceiptDraftRow Receipt(Guid company, DateTimeOffset at, string recordedBy, int? approval, string amount,
        string? documentNumber = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            CompanyId = company,
            Version = 2,
            PartyId = Guid.NewGuid(),
            CompanyAccountId = Guid.NewGuid(),
            TreasuryAccountId = Guid.NewGuid(),
            CurrencyId = Try,
            AmountText = amount,
            ProfileId = "SENTETIK-profile",
            ProfileVersion = "1",
            OccurredOn = new DateOnly(2026, 11, 19),
            CreatedAtUtc = at.AddHours(-1),
            CreatedBy = recordedBy,
            UpdatedAtUtc = at,
            UpdatedBy = recordedBy,
            Stage = ReceiptStages.Recorded,
            RecordedAtUtc = at,
            RecordedBy = recordedBy,
            TreasuryKind = TreasuryKinds.Cash,
            ApprovalStatus = approval,
            ApprovedBy = approval == ReceiptApprovalStatuses.Approved ? Caller : null,
            ApprovedAtUtc = approval == ReceiptApprovalStatuses.Approved ? at.AddHours(1) : null,
            DocumentNumber = documentNumber,
            DocumentNumberFormatVersion = documentNumber is null ? null : "1",
        };
}
