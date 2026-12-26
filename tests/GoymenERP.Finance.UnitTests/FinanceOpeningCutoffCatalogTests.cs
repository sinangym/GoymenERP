using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D259: the opening cut-off catalog names every Finance row type exactly once, and every dated row lists its book
/// dates on purpose. A new row type, or a new date column on a dated row, makes these facts red until it is classified.
/// </summary>
public sealed class FinanceOpeningCutoffCatalogTests
{
    private static readonly Guid Company = Guid.Parse("8f1c0000-0000-4000-8000-0000000000a1");

    /// <summary>
    /// Date columns of dated rows that are not book dates: value dates (valör), due dates, rate days, the opening marker
    /// of an instrument, a carry's source period end and an allocation's release (judged through its release date).
    /// Listing one here is a decision, reviewed like the catalog.
    /// </summary>
    private static readonly IReadOnlyDictionary<Type, string[]> NotBookDates = new Dictionary<Type, string[]>
    {
        // FNS-D310: the ledger day and the cut-off it was derived from are on or after the cut-off by the row's own check.
        [typeof(FinanceOpenItemRow)] = [nameof(FinanceOpenItemRow.DueOn), nameof(FinanceOpenItemRow.LedgerOn),
            nameof(FinanceOpenItemRow.OpeningCutoffOn)],
        [typeof(FinanceAllocationRow)] = [nameof(FinanceAllocationRow.RateDay)],
        [typeof(FinancePaymentAllocationRow)] = [nameof(FinancePaymentAllocationRow.RateDay)],
        [typeof(CustomerInstrumentAllocationRow)] = [nameof(CustomerInstrumentAllocationRow.RateDay)],
        [typeof(MoneyEventRow)] = [nameof(MoneyEventRow.ValueOn)],
        [typeof(OutgoingMoneyEventRow)] = [nameof(OutgoingMoneyEventRow.ValueOn)],
        [typeof(ManualBankPaymentRow)] = [nameof(ManualBankPaymentRow.ValueOn)],
        [typeof(ExpensePaymentRow)] = [nameof(ExpensePaymentRow.ValueOn)],
        [typeof(CashTransferRow)] = [nameof(CashTransferRow.ValueOn)],
        [typeof(CustomerInstrumentRow)] = [nameof(CustomerInstrumentRow.DueOn), nameof(CustomerInstrumentRow.OpeningOn)],
        // The verifying document's own date (FNS-D276): the step is booked on its OccurredOn.
        [typeof(CustomerInstrumentMovementRow)] = [nameof(CustomerInstrumentMovementRow.EvidenceDocumentOn)],
        [typeof(GivenInstrumentRow)] = [nameof(GivenInstrumentRow.DueOn), nameof(GivenInstrumentRow.OpeningOn)],
        [typeof(GivenInstrumentMovementRow)] = [nameof(GivenInstrumentMovementRow.ValueOn)],
        [typeof(FinanceCompanyCardStatementRow)] = [nameof(FinanceCompanyCardStatementRow.DueDate)],
        [typeof(FinancePeriodCarryVoucherRow)] = [nameof(FinancePeriodCarryVoucherRow.SourceEndsOn)],
    };

    [Fact]
    public void Every_Finance_row_type_is_classified_exactly_once_for_the_opening_cutoff()
    {
        using var database = Context();
        var mapped = database.Model.GetEntityTypes().Where(type => !type.IsOwned()).Select(type => type.ClrType).ToHashSet();

        Assert.Empty(mapped.Where(type => !FinanceOpeningCutoffCatalog.Rules.ContainsKey(type)).Select(type => type.Name));
        Assert.Empty(FinanceOpeningCutoffCatalog.Rules.Keys.Where(type => !mapped.Contains(type)).Select(type => type.Name));
        Assert.Equal(mapped.Count, FinanceOpeningCutoffCatalog.Rules.Count);
    }

    [Fact]
    public void Every_listed_date_is_a_mapped_date_column_and_every_other_date_of_a_dated_row_is_decided()
    {
        using var database = Context();
        foreach (var (type, rule) in FinanceOpeningCutoffCatalog.Rules)
        {
            var entity = database.Model.FindEntityType(type)!;
            foreach (var date in rule.Dates)
            {
                var property = entity.FindProperty(date);
                Assert.True(property is not null, $"{type.Name}.{date} is not mapped.");
                var clr = Nullable.GetUnderlyingType(property!.ClrType) ?? property.ClrType;
                Assert.True(clr == typeof(DateOnly) || clr == typeof(DateTimeOffset), $"{type.Name}.{date} is not a date.");
            }

            if (rule.Class == FinanceOpeningCutoffCatalog.RowClass.NoBalance)
            {
                Assert.Empty(rule.Dates);
                continue;
            }

            Assert.False(rule.Today && rule.Dates.Count > 0, $"{type.Name} is dated twice.");
            Assert.True(rule.Today || rule.Dates.Count > 0, $"{type.Name} has no date to judge.");
            var decided = rule.Dates.Concat(NotBookDates.GetValueOrDefault(type, [])).ToHashSet(StringComparer.Ordinal);
            var undecided = entity.GetProperties()
                .Where(property => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateOnly))
                .Select(property => property.Name)
                .Where(name => !decided.Contains(name));
            Assert.Empty(undecided.Select(name => $"{type.Name}.{name}"));
        }
    }

    /// <summary>proje kuralı: the classes of the records that joined the guard with the shared head.</summary>
    [Fact]
    public void Advance_claim_and_virman_rows_carry_their_decided_book_dates_and_headers_commands_and_evidence_none()
    {
        Assert.Equal(["OccurredOn", "ReversalOn", "MoneyKeptOn"], Dates<FinanceEmployeeAdvanceMovementRow>());
        Assert.Equal(["RecordedAtUtc"], Dates<FinanceEmployeeAdvanceOffsetRow>());
        Assert.Equal(["OccurredOn", "ReversalOn", "ReceivableOn"], Dates<FinanceExpenseClaimCashPaymentRow>());
        Assert.Equal(["SpentOn"], Dates<FinanceExpenseClaimLineRow>());
        Assert.Equal(["ReversalOccurredOn"], Dates<CashTransferDecisionRow>());
        Assert.Equal(["ReversalOccurredOn"], Dates<CashExchangeBookValueReversalRow>());
        // An added row without its date is 503, never silently passed; only a virman approval carries none on purpose.
        Assert.All(new[]
        {
            typeof(FinanceEmployeeAdvanceMovementRow), typeof(FinanceEmployeeAdvanceOffsetRow), typeof(FinanceExpenseClaimCashPaymentRow),
            typeof(FinanceExpenseClaimLineRow), typeof(CashExchangeBookValueReversalRow),
        }, type => Assert.True(FinanceOpeningCutoffCatalog.RuleFor(type)!.DateRequired));
        Assert.False(FinanceOpeningCutoffCatalog.RuleFor(typeof(CashTransferDecisionRow))!.DateRequired);
        Assert.All(new[]
        {
            typeof(CustomerInstrumentSettlementReviewRow), typeof(FinanceBankConfirmationRow), typeof(FinanceBankConfirmationCommandRow),
            typeof(FinanceEmployeeAdvanceRow), typeof(FinanceEmployeeAdvanceCommandRow), typeof(FinanceExpenseClaimRow),
            typeof(FinanceExpenseClaimCommandRow), typeof(PartyWorkingTermsRow), typeof(PartyWorkingTermsCommandRow),
        }, type => Assert.Equal(FinanceOpeningCutoffCatalog.RowClass.NoBalance, FinanceOpeningCutoffCatalog.RuleFor(type)!.Class));

        static IReadOnlyList<string> Dates<T>()
        {
            var rule = FinanceOpeningCutoffCatalog.RuleFor(typeof(T))!;
            Assert.Equal(FinanceOpeningCutoffCatalog.RowClass.Dated, rule.Class);
            return rule.Dates;
        }
    }

    [Fact]
    public void Only_the_opening_balance_movement_is_an_opening_class_row_and_value_and_due_dates_are_never_book_dates()
    {
        Assert.Equal([typeof(OpeningBalanceMovementRow)], FinanceOpeningCutoffCatalog.Rules
            .Where(pair => pair.Value.Class == FinanceOpeningCutoffCatalog.RowClass.Opening).Select(pair => pair.Key));
        Assert.DoesNotContain(FinanceOpeningCutoffCatalog.Rules.Values.SelectMany(rule => rule.Dates),
            date => date is "ValueOn" or "DueOn" or "DueDate" or "RateDay");
    }

    [Fact]
    public async Task A_dated_row_that_reaches_the_guard_outside_a_transaction_is_refused_unavailable_before_the_database_is_reached()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var database = Context(new FinanceOpeningCutoffGuard(services));
        database.MoneyEvents.Add(DatedMoneyEvent());

        // Finance saves asynchronously; only a synchronous save has no transaction opened for it.
        var refused = Assert.Throws<FinanceOpeningCutoffViolationException>(() => database.SaveChanges());

        Assert.True(refused.IsUnavailable);
        Assert.Equal(FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, refused.Code);
        Assert.Null(refused.Field);
        Assert.Equal(nameof(MoneyEventRow), refused.Row);
    }

    [Fact]
    public async Task An_asynchronous_save_opens_its_own_transaction_for_a_dated_row_and_for_no_other_row()
    {
        await using var database = Context();
        Assert.False(FinanceOpeningCutoffSave.WritesDatedRows(database));
        database.Add(new CashAccountCommandRow { CompanyId = Company, CommandName = "SENTETIK", IdempotencyKeyHash = "SENTETIK" });
        Assert.False(FinanceOpeningCutoffSave.WritesDatedRows(database));
        var row = database.MoneyEvents.Add(DatedMoneyEvent());
        Assert.True(FinanceOpeningCutoffSave.WritesDatedRows(database));
        row.State = Microsoft.EntityFrameworkCore.EntityState.Unchanged;
        Assert.False(FinanceOpeningCutoffSave.WritesDatedRows(database));
    }

    private static MoneyEventRow DatedMoneyEvent() => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, OccurredOn = new DateOnly(2027, 1, 4), RecordedAtUtc = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public void Dates_are_read_as_book_days_and_an_instant_by_its_istanbul_business_day()
    {
        Assert.True(FinanceOpeningCutoffCatalog.TryDateOf(new DateOnly(2026, 12, 31), out var date));
        Assert.Equal(new DateOnly(2026, 12, 31), date);
        Assert.True(FinanceOpeningCutoffCatalog.TryDateOf(null, out var none));
        Assert.Null(none);
        // 21:30 UTC on 31 December is already 1 January in Europe/Istanbul (UTC+3).
        Assert.True(FinanceOpeningCutoffCatalog.TryDateOf(new DateTimeOffset(2026, 12, 31, 21, 30, 0, TimeSpan.Zero), out var day));
        Assert.Equal(new DateOnly(2027, 1, 1), day);
        Assert.False(FinanceOpeningCutoffCatalog.TryDateOf("2026-12-31", out _));
    }

    private static FinanceDbContext Context(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var company = new CompanyContext();
        company.Set(Company);
        var builder = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;");
        if (interceptors.Length > 0) builder.AddInterceptors(interceptors);
        return new FinanceDbContext(builder.Options, company);
    }
}
