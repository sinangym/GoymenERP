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
/// FNS-D208, FNS-D210: the Work inbox source over record-first expense payments waiting, after their record, for the second
/// person, on SYNTHETIC rows. Only a Recorded payment whose after-record approval is Pending is listed; the recorder is the
/// maker and a preparer other than the recorder is an excluded decider; the rule carries the stored amount; a decided
/// payment is still read for the replay, never offered as pending; a draft or a payment approved before its record is not
/// this kind's item.
/// </summary>
public sealed class FinanceRecordedExpensePaymentWorkInboxSourceV1Tests : FinanceWorkInboxSourceContractTests
{
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");

    private protected override string ExpectedKind => "finance.recorded-expense-payment.v1";

    private protected override string ExpectedPermission => FinancePermissionNames.ExpensePaymentApprove;

    private protected override IWorkInboxSourceV1 Create(FinanceDbContext db, FinanceWorkInboxFence fence) =>
        new FinanceRecordedExpensePaymentWorkInboxSourceV1(db, fence);

    private protected override Guid AddPending(FinanceDbContext db, Guid company, DateTimeOffset at, string maker)
    {
        var row = Payment(company, at, maker, ExpensePaymentRecordApprovals.Pending, "100");
        db.ExpensePayments.Add(row);
        return row.Id;
    }

    private protected override void AddNotPending(FinanceDbContext db, Guid company, DateTimeOffset at)
    {
        db.ExpensePayments.Add(Payment(company, at, Maker, ExpensePaymentRecordApprovals.Approved, "100"));
        db.ExpensePayments.Add(Payment(company, at, Maker, ExpensePaymentRecordApprovals.Rejected, "100"));
        // A record-first draft not yet recorded, and a payment recorded after its approval (the order before FNS-D208).
        var draft = Payment(company, at, Maker, ExpensePaymentRecordApprovals.AwaitingRecord, "100");
        draft.Status = ExpensePaymentStatuses.Draft;
        draft.RecordedBy = null;
        draft.RecordedAtUtc = null;
        draft.PaymentConfirmed = false;
        db.ExpensePayments.Add(draft);
        db.ExpensePayments.Add(Payment(company, at, Maker, null, "100"));
    }

    private protected override void AddInvalid(FinanceDbContext db, Guid company, DateTimeOffset at) =>
        // A pending payment whose stored amount is not the owner's exact decimal.
        db.ExpensePayments.Add(Payment(company, at, Maker, ExpensePaymentRecordApprovals.Pending, "1,5"));

    [Fact]
    public async Task The_recorder_is_the_maker_the_preparer_is_excluded_and_the_rule_carries_the_stored_amount()
    {
        var cash = new CashAccountRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = Try, DisplayName = "SENTETIK merkez kasa", Status = 2,
            Version = 2, ProposedBy = "SENTETIK-kasa-oneren", ProposedAtUtc = Start, DecidedBy = "SENTETIK-kasa-onaylayan",
            DecidedAtUtc = Start, UpdatedAtUtc = Start,
        };
        var payment = Payment(Company, Start, Maker, ExpensePaymentRecordApprovals.Pending, "75.10", "SENTETIK-MSF-1");
        payment.PreparedBy = "SENTETIK-hazirlayan";
        payment.TreasuryAccountId = cash.Id;

        var result = await ListAsync(db =>
        {
            db.CashAccounts.Add(cash);
            db.ExpensePayments.Add(payment);
        });

        var item = Assert.Single(result.Items!);
        Assert.Equal("SENTETIK-MSF-1", item.DocumentLabel);
        Assert.Equal("/onaylarim/finance.recorded-expense-payment.v1/" + payment.Id.ToString("D"), item.Link);
        Assert.Equal(Maker, item.PreparedBy);
        Assert.Equal(["SENTETIK-hazirlayan"], item.ExcludedDeciders);
        Assert.Equal(
            [new WorkApprovalRuleResultV1(FinanceRecordedExpensePaymentWorkInboxSourceV1.ApprovalRequiredRule, null, "75.1", null, null)],
            item.Rules);
        Assert.Contains(item.References, reference => reference.Role == "cash-account" && reference.RecordId == cash.Id
            && reference.Label == "SENTETIK merkez kasa");
        Assert.Contains(item.References, reference => reference.Role == "expense-payment" && reference.RecordId == payment.Id
            && reference.Link == "/finans/masraf-odemeleri/" + payment.Id.ToString("D"));
        Assert.Equal(["expense-payment", "cash-account", "expense-item", "currency"],
            item.References.Select(reference => reference.Role));
    }

    [Fact]
    public async Task The_decision_read_offers_a_pending_payment_keeps_a_decided_one_and_ignores_the_legacy_order()
    {
        var database = $"finance-recorded-expense-inbox-{Guid.NewGuid():N}";
        var pending = Payment(Company, Start, Maker, ExpensePaymentRecordApprovals.Pending, "10");
        var rejected = Payment(Company, Start, Maker, ExpensePaymentRecordApprovals.Rejected, "10");
        var legacy = Payment(Company, Start, Maker, null, "10");
        var company = new CompanyContext();
        company.Set(Company);
        await using (var seed = Db(database, company))
        {
            seed.ExpensePayments.AddRange(pending, rejected, legacy);
            await seed.SaveChangesAsync();
        }

        await using var db = Db(database, company);
        var source = new FinanceRecordedExpensePaymentWorkInboxSourceV1(db, new FinanceWorkInboxFence(company,
            new FixedUser(Caller, [Company]), new FixedAuthority(true, true)));
        var context = Context();

        var offered = await source.ReadDecisionAsync(context, pending.Id, CancellationToken.None);
        var retained = await source.ReadDecisionAsync(context, rejected.Id, CancellationToken.None);

        Assert.NotNull(offered);
        Assert.True(offered.Pending);
        Assert.Equal("2", offered.SourceVersion);
        Assert.Equal(Maker, offered.Item.PreparedBy);
        Assert.NotNull(retained);
        Assert.False(retained.Pending);
        Assert.Null(await source.ReadDecisionAsync(context, legacy.Id, CancellationToken.None));
        Assert.Null(await source.ReadDecisionAsync(context, Guid.NewGuid(), CancellationToken.None));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private static FinanceDbContext Db(string database, ICompanyContext company) => new(
        new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);

    private static ExpensePaymentRow Payment(Guid company, DateTimeOffset at, string recordedBy, int? approval, string amount,
        string? documentNumber = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            CompanyId = company,
            Version = 2,
            SourceKind = ExpensePaymentSourceKinds.Cash,
            TreasuryAccountId = Guid.NewGuid(),
            ExpenseItemId = Guid.NewGuid(),
            CurrencyId = Try,
            AmountText = amount,
            ProfileId = "SENTETIK-profile",
            ProfileVersion = "1",
            OccurredOn = new DateOnly(2026, 11, 19),
            Description = "SENTETIK gider",
            Status = ExpensePaymentStatuses.Recorded,
            PreparedBy = recordedBy,
            PreparedAtUtc = at.AddHours(-1),
            ApprovedBy = approval is null or ExpensePaymentRecordApprovals.Approved ? Caller : null,
            ApprovedAtUtc = approval is null or ExpensePaymentRecordApprovals.Approved ? at.AddHours(1) : null,
            RecordedBy = recordedBy,
            RecordedAtUtc = at,
            PaymentConfirmed = true,
            RecordApproval = approval,
            DocumentNumber = documentNumber,
            DocumentNumberFormatVersion = documentNumber is null ? null : "1",
        };
}
