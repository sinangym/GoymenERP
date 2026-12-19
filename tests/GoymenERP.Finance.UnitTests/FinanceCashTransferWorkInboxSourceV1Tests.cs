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
/// FNS-D208, FNS-D210: the Work inbox source over recorded virmans waiting for the second person, on SYNTHETIC rows. Only a
/// virman recorded under the rule and without a decision is listed; the recorder is the maker; the rule carries the stored
/// amount; the account names label the source and target references; a decided virman is still read for the replay, never
/// offered as pending; a currency exchange or a virman recorded before the rule is not this kind's item.
/// </summary>
public sealed class FinanceCashTransferWorkInboxSourceV1Tests : FinanceWorkInboxSourceContractTests
{
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");

    private protected override string ExpectedKind => "finance.cash-transfer.v1";

    private protected override string ExpectedPermission => FinancePermissionNames.CashTransferApprove;

    private protected override IWorkInboxSourceV1 Create(FinanceDbContext db, FinanceWorkInboxFence fence) =>
        new FinanceCashTransferWorkInboxSourceV1(db, fence);

    private protected override Guid AddPending(FinanceDbContext db, Guid company, DateTimeOffset at, string maker)
    {
        var row = Transfer(company, at, maker, "100");
        db.CashTransfers.Add(row);
        return row.Id;
    }

    private protected override void AddNotPending(FinanceDbContext db, Guid company, DateTimeOffset at)
    {
        foreach (var decision in new[] { CashTransferDecisions.Approved, CashTransferDecisions.Rejected })
        {
            var decided = Transfer(company, at, Maker, "100");
            db.CashTransfers.Add(decided);
            db.CashTransferDecisions.Add(Decision(decided, decision));
        }

        // A virman and a currency exchange recorded before the rule (FNS-D222): neither waits.
        var legacy = Transfer(company, at, Maker, "100");
        legacy.RequiresApproval = false;
        var exchange = Transfer(company, at, Maker, "100");
        exchange.RequiresApproval = false;
        exchange.Kind = CashTransferKinds.CurrencyExchange;
        db.CashTransfers.AddRange(legacy, exchange);
    }

    private protected override void AddInvalid(FinanceDbContext db, Guid company, DateTimeOffset at) =>
        // A waiting virman whose stored amount is not the owner's exact decimal.
        db.CashTransfers.Add(Transfer(company, at, Maker, "1,5"));

    [Fact]
    public async Task The_rule_carries_the_stored_amount_and_the_account_names_label_the_source_and_target_references()
    {
        var bank = new BankAccountRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = Try, DisplayName = "SENTETIK vadesiz", Status = 2,
            Version = 2,
        };
        var cash = new CashAccountRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CurrencyId = Try, DisplayName = "SENTETIK merkez kasa", Status = 2,
            Version = 2, ProposedBy = "SENTETIK-kasa-oneren", ProposedAtUtc = Start, DecidedBy = "SENTETIK-kasa-onaylayan",
            DecidedAtUtc = Start, UpdatedAtUtc = Start,
        };
        var transfer = Transfer(Company, Start, Maker, "75.10", "SENTETIK-VRM-1");
        transfer.SourceAccountId = bank.Id;
        transfer.TargetAccountId = cash.Id;

        var result = await ListAsync(db =>
        {
            db.BankAccounts.Add(bank);
            db.CashAccounts.Add(cash);
            db.CashTransfers.Add(transfer);
        });

        var item = Assert.Single(result.Items!);
        Assert.Equal("SENTETIK-VRM-1", item.DocumentLabel);
        Assert.Equal("/onaylarim/finance.cash-transfer.v1/" + transfer.Id.ToString("D"), item.Link);
        Assert.Equal(Maker, item.PreparedBy);
        Assert.Equal(
            [new WorkApprovalRuleResultV1(FinanceCashTransferWorkInboxSourceV1.ApprovalRequiredRule, null, "75.1", null, null)],
            item.Rules);
        Assert.Equal(["cash-transfer", "source-account", "target-account", "currency"],
            item.References.Select(reference => reference.Role));
        Assert.Contains(item.References, reference => reference.Role == "source-account" && reference.RecordId == bank.Id
            && reference.Label == "SENTETIK vadesiz");
        Assert.Contains(item.References, reference => reference.Role == "target-account" && reference.RecordId == cash.Id
            && reference.Label == "SENTETIK merkez kasa");
    }

    [Fact]
    public async Task A_waiting_currency_exchange_is_offered_with_its_source_amount_and_names_its_target_currency()
    {
        // FNS-D221: an exchange recorded under the rule waits as well; the rule's actual is the source leg's amount.
        var euro = Guid.Parse("c0280000-0000-4000-8000-0000000000e1");
        var exchange = Transfer(Company, Start, Maker, "1000.00");
        exchange.Kind = CashTransferKinds.CurrencyExchange;
        exchange.TargetCurrencyId = euro;
        exchange.TargetAmountText = "25.00";
        exchange.RateText = "40";
        var sameCurrencyBroken = Transfer(Company, Start.AddMinutes(1), Maker, "10");
        sameCurrencyBroken.TargetCurrencyId = euro;

        // A same-currency row whose legs differ in currency is unreadable: the source fails closed.
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable,
            (await ListAnyAsync(db => db.CashTransfers.Add(sameCurrencyBroken))).Outcome);

        var result = await ListAsync(db => db.CashTransfers.Add(exchange));

        var item = Assert.Single(result.Items!);
        Assert.Equal(exchange.Id, item.ItemId);
        Assert.Equal("1000", Assert.Single(item.Rules).Actual);
        Assert.Equal(["cash-transfer", "source-account", "target-account", "currency", "target-currency"],
            item.References.Select(reference => reference.Role));
        Assert.Equal((Try, euro), (item.References[3].RecordId, item.References[4].RecordId));
    }

    [Fact]
    public async Task The_decision_read_offers_a_waiting_virman_keeps_a_decided_one_for_its_replay_and_ignores_a_legacy_exchange()
    {
        var database = $"finance-cash-transfer-inbox-{Guid.NewGuid():N}";
        var pending = Transfer(Company, Start, Maker, "10");
        var approved = Transfer(Company, Start, Maker, "10");
        var exchange = Transfer(Company, Start, Maker, "10");
        exchange.RequiresApproval = false;
        exchange.Kind = CashTransferKinds.CurrencyExchange;
        var company = new CompanyContext();
        company.Set(Company);
        await using (var seed = Db(database, company))
        {
            seed.CashTransfers.AddRange(pending, approved, exchange);
            seed.CashTransferDecisions.Add(Decision(approved, CashTransferDecisions.Approved));
            await seed.SaveChangesAsync();
        }

        await using var db = Db(database, company);
        var source = new FinanceCashTransferWorkInboxSourceV1(db, new FinanceWorkInboxFence(company,
            new FixedUser(Caller, [Company]), new FixedAuthority(true, true)));
        var context = Context();

        var offered = await source.ReadDecisionAsync(context, pending.Id, CancellationToken.None);
        var retained = await source.ReadDecisionAsync(context, approved.Id, CancellationToken.None);

        Assert.NotNull(offered);
        Assert.Equal((true, "1", Maker), (offered.Pending, offered.SourceVersion, offered.Item.PreparedBy));
        Assert.NotNull(retained);
        Assert.Equal((false, "2"), (retained.Pending, retained.SourceVersion));
        Assert.Null(await source.ReadDecisionAsync(context, exchange.Id, CancellationToken.None));
        Assert.Null(await source.ReadDecisionAsync(context, Guid.NewGuid(), CancellationToken.None));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private static FinanceDbContext Db(string database, ICompanyContext company) => new(
        new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);

    private static CashTransferDecisionRow Decision(CashTransferRow transfer, int decision) => new()
    {
        Id = Guid.NewGuid(), CompanyId = transfer.CompanyId, TransferId = transfer.Id, Decision = decision,
        RecordedBy = transfer.RecordedBy, DecidedBy = Caller, DecidedAtUtc = transfer.RecordedAtUtc.AddHours(1),
        ReversalOccurredOn = decision == CashTransferDecisions.Rejected ? new DateOnly(2026, 11, 20) : null,
        Reason = decision == CashTransferDecisions.Rejected ? "SENTETIK ret" : null, CorrelationId = "SENTETIK",
    };

    private static CashTransferRow Transfer(Guid company, DateTimeOffset at, string recordedBy, string amount,
        string? documentNumber = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = company,
        Version = 1,
        Kind = CashTransferKinds.SameCurrency,
        SourceKind = CashTransferAccountKinds.Bank,
        SourceAccountId = Guid.NewGuid(),
        SourceCurrencyId = Try,
        SourceAmountText = amount,
        SourceProfileId = "SENTETIK-profile",
        SourceProfileVersion = "1",
        TargetKind = CashTransferAccountKinds.Cash,
        TargetAccountId = Guid.NewGuid(),
        TargetCurrencyId = Try,
        TargetAmountText = amount,
        TargetProfileId = "SENTETIK-profile",
        TargetProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 11, 19),
        TransferConfirmed = true,
        RecordedBy = recordedBy,
        RecordedAtUtc = at,
        RequiresApproval = true,
        DocumentNumber = documentNumber,
        DocumentNumberFormatVersion = documentNumber is null ? null : "1",
    };
}
