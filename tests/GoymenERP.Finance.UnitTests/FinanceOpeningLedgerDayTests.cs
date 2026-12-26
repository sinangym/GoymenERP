using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D310: the stored ledger day, the late-day decision table, their migration guards (THROW 52791 up, 52790 down) and the
/// amounts the opening voucher reads (YOL-D103, YOL-D105). SENTETIK values only.
/// </summary>
public sealed class FinanceOpeningLedgerDayTests
{
    private static readonly Guid Company = Guid.Parse("8f1c0000-0000-4000-8000-0000000000d1");
    private static readonly Guid Usd = Guid.Parse("8f1c0000-0000-4000-8000-0000000000d2");
    private static readonly DateOnly Cutoff = new(2026, 12, 31);

    [Fact]
    public void Only_opening_batch_items_carry_a_ledger_day_and_a_late_decision_needs_a_second_person()
    {
        using var database = Context();
        var model = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions
            .GetService<IDesignTimeModel>(database).Model;
        var item = model.FindEntityType(typeof(FinanceOpenItemRow))!;
        Assert.Equal(FinanceDbContext.OpenItemLedgerDayCheck,
            Assert.Single(item.GetCheckConstraints(), check => check.Name == "CK_OpenItems_LedgerDay").Sql);
        Assert.All(new[] { nameof(FinanceOpenItemRow.LedgerOn), nameof(FinanceOpenItemRow.OpeningCutoffOn) }, name =>
        {
            Assert.Equal("date", item.FindProperty(name)!.GetColumnType());
            Assert.True(item.FindProperty(name)!.IsNullable);
        });
        // Every kind an opening batch records is listed; the receivable an instrument re-opens is a normal event.
        Assert.Equal(7, FinanceDbContext.OpeningBatchSourceKinds.Distinct(StringComparer.Ordinal).Count());
        Assert.All(FinanceDbContext.OpeningBatchSourceKinds, kind => Assert.Contains($"'{kind}'", FinanceDbContext.OpenItemLedgerDayCheck));
        Assert.DoesNotContain(FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable, FinanceDbContext.OpenItemLedgerDayCheck);

        var decision = model.FindEntityType(typeof(FinanceOpeningLateLedgerDecisionRow))!;
        Assert.Equal([FinanceDbContext.OpeningLateLedgerStateCheck, FinanceDbContext.OpeningLateLedgerTextCheck],
            decision.GetCheckConstraints().OrderBy(check => check.Name, StringComparer.Ordinal).Select(check => check.Sql));
        Assert.Contains("[DecidedBy] <> [ProposedBy]", FinanceDbContext.OpeningLateLedgerStateCheck);
        Assert.Contains("[DecidedBy] <> [BatchPreparedBy]", FinanceDbContext.OpeningLateLedgerStateCheck);
        Assert.Contains("[NotInOpening] = 1", FinanceDbContext.OpeningLateLedgerStateCheck);
        // The pinned last day and its setting version are both mandatory: one without the other cannot be stored.
        Assert.False(decision.FindProperty(nameof(FinanceOpeningLateLedgerDecisionRow.AppliedLastDay))!.IsNullable);
        Assert.False(decision.FindProperty(nameof(FinanceOpeningLateLedgerDecisionRow.AppliedLastDayVersion))!.IsNullable);
        Assert.Contains("[AppliedLastDayVersion] >= 0", FinanceDbContext.OpeningLateLedgerStateCheck);
        var open = Assert.Single(decision.GetIndexes(), index => index.GetDatabaseName() == FinanceDbContext.OpeningLateLedgerOpenProposalIndex);
        Assert.Equal((true, "[Status] = 1"), (open.IsUnique, open.GetFilter()));
        // One decision, one line: each line may have its own open proposal.
        Assert.Equal(["CompanyId", "BatchKind", "BatchId", "LineNumber"], open.Properties.Select(property => property.Name));
        Assert.Contains("[LineNumber] >= 1", FinanceDbContext.OpeningLateLedgerStateCheck);
        Assert.True(decision.FindProperty(nameof(FinanceOpeningLateLedgerDecisionRow.Version))!.IsConcurrencyToken);
        Assert.NotEmpty(decision.GetDeclaredQueryFilters());

        // A line taken out carries its reason, person and instant together, in both opening batches.
        foreach (var (row, name) in new[] { (typeof(FinanceOpenItemOpeningBatchLineRow), "CK_OpenItemOpeningBatchLines_Exclusion"),
                     (typeof(FinanceInstrumentOpeningBatchLineRow), "CK_InstrumentOpeningBatchLines_Exclusion") })
            Assert.Equal(FinanceDbContext.OpeningLineExclusionCheck,
                Assert.Single(model.FindEntityType(row)!.GetCheckConstraints(), check => check.Name == name).Sql);
    }

    [Fact]
    public void The_migration_stops_before_any_change_when_opening_items_exist_and_its_Down_stops_first_while_days_or_proposals_exist()
    {
        var migration = new AddOpeningLedgerDay();
        var up = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
        Assert.Contains("THROW 52791", up);
        Assert.Contains($"[SourceKind] IN ({FinanceDbContext.OpeningBatchSourceKindList})", up);
        Assert.Single(migration.UpOperations.OfType<SqlOperation>());
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52790", down);
        Assert.Contains("[OpeningLateLedgerDecisions]", down);
        Assert.Contains("[LedgerOn] IS NOT NULL OR [OpeningCutoffOn] IS NOT NULL", down);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("[OpenItemOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ExcludedReason] IS NOT NULL", down);
        Assert.Contains("[InstrumentOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ExcludedReason] IS NOT NULL", down);
        Assert.Equal(["LedgerOn", "OpeningCutoffOn", "ExcludedAtUtc", "ExcludedBy", "ExcludedReason", "ExcludedAtUtc", "ExcludedBy", "ExcludedReason"],
            migration.UpOperations.OfType<AddColumnOperation>().Select(column => column.Name));
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>(), column => Assert.True(column.IsNullable));
        Assert.Equal("OpeningLateLedgerDecisions", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
    }

    [Fact]
    public void A_late_decision_counts_only_when_approved_and_only_for_the_content_it_was_made_on()
    {
        string content = new('a', 64), other = new('b', 64);
        foreach (var status in new[] { FinanceOpeningLateLedgerDecisionRow.Proposed, FinanceOpeningLateLedgerDecisionRow.Approved,
                     FinanceOpeningLateLedgerDecisionRow.Rejected })
        {
            var decision = new FinanceOpeningLateLedgerDecisionRow { LineNumber = 2, ContentSha256 = content, Status = status };
            Assert.Equal(status == FinanceOpeningLateLedgerDecisionRow.Approved, decision.IsApprovedFor(content));
            Assert.False(decision.IsApprovedFor(other));
        }
    }

    [Fact]
    public void Each_foreign_item_is_valued_at_its_own_rate_and_rounded_before_it_is_added()
    {
        Guid party = Guid.NewGuid(), account = Guid.NewGuid();
        var answer = FinanceOpeningVoucherSourceReadPortV1.Amounts(Cutoff,
        [
            Item(party, account, Usd, "1000", "40"), Item(party, account, Usd, "500", "42"),
            Item(party, account, SettingsCurrencyIdentitiesV1.TurkishLira, "100000", null),
        ])!;
        Assert.Equal((FinanceOpeningVoucherSourceStatusV1.Read, Cutoff), (answer.Status, answer.CutoffDate));
        Assert.Empty(answer.MissingRates);
        Assert.Equal(61000m, answer.Amounts.Where(group => group.CurrencyId == Usd)
            .Sum(group => decimal.Parse(group.LocalAmount!, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal((null, "100000"), answer.Amounts.Where(group => group.CurrencyId != Usd)
            .Select(group => (group.ExchangeRate, group.LocalAmount)).Single());

        // 0.01 x 0.5 = 0.005 rounds to 0.01 for each item: two items are 0.02, not 0.01. "0.5" and "0.50" are one rate.
        var small = Assert.Single(FinanceOpeningVoucherSourceReadPortV1.Amounts(Cutoff,
            [Item(party, account, Usd, "0.01", "0.5"), Item(party, account, Usd, "0.01", "0.50")])!.Amounts);
        Assert.Equal((2, "0.5", "0.02"), (small.Items, small.ExchangeRate, small.LocalAmount));
    }

    [Fact]
    public void A_missing_rate_is_listed_and_never_assumed_and_an_unreadable_amount_answers_nothing()
    {
        Guid party = Guid.NewGuid(), account = Guid.NewGuid();
        var item = Item(party, account, Usd, "700", null);
        var answer = FinanceOpeningVoucherSourceReadPortV1.Amounts(Cutoff, [item, Item(party, account, Usd, "1000", "40")])!;
        Assert.Equal([(null, "700", null), ("40", "1000", "40000.00")],
            answer.Amounts.OrderBy(group => group.ExchangeRate, StringComparer.Ordinal).Select(group => (group.ExchangeRate, group.Amount, group.LocalAmount)));
        var missing = Assert.Single(answer.MissingRates);
        Assert.Equal((item.Id, account, Usd, "700"), (missing.OpenItemId, missing.CompanyAccountId, missing.CurrencyId, missing.Amount));
        Assert.Null(FinanceOpeningVoucherSourceReadPortV1.Amounts(Cutoff, [Item(party, account, Usd, "yedi yuz", "40")]));
    }

    private static FinanceOpeningVoucherSourceReadPortV1.Item Item(Guid party, Guid account, Guid currency, string amount, string? rate) =>
        new(Guid.NewGuid(), FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemDirectionCodes.Receivable, party, account,
            currency, amount, rate);

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=SENTETIK;Connect Timeout=1").Options, company);
    }
}
