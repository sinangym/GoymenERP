using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed class FinanceFinancialMovementOutboxTests
{
    private static readonly Guid Company = Guid.Parse("c0280000-0000-4000-8000-000000000001");
    private static readonly Guid Currency = Guid.Parse("c0280000-0000-4000-8000-000000000002");
    private static readonly Guid SourceAccount = Guid.Parse("c0280000-0000-4000-8000-000000000003");
    private static readonly Guid TargetAccount = Guid.Parse("c0280000-0000-4000-8000-000000000004");
    private static readonly DateTimeOffset RecordedAt = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly FinanceContext Context = new(Company, "SENTETIK-recorder", "SENTETIK-correlation", "SENTETIK-cause");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Expense_event_preserves_exact_owner_money_profile_approval_and_causation_without_a_second_movement()
    {
        using var db = Database();
        var source = Expense();
        FinanceFinancialMovementOutboxV1.Expense(db, Context, source);
        var row = Assert.Single(db.OutboxMessages.Local);
        var payload = JsonSerializer.Deserialize<FinanceExpensePaymentRecordedV1>(row.PayloadJson, Json)!;
        Assert.Equal(row.Id, payload.EventId);
        Assert.Equal(source, payload.Source);
        Assert.Equal((source.Id, 3L, Company, RecordedAt), (row.AggregateId, row.AggregateVersion, row.CompanyId, row.OccurredAtUtc));
        Assert.Equal((Context.CorrelationId, Context.CausationId), (row.CorrelationId, row.CausationId));
        Assert.Equal(FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, row.EventType);
        Assert.Equal(1, row.SchemaVersion);
        Assert.Equal("1250.50", payload.Source.Preparation.Money.Amount);
        using var json = JsonDocument.Parse(row.PayloadJson);
        Assert.Equal(new[] { "eventId", "source" }, json.RootElement.EnumerateObject().Select(x => x.Name));
        var wire = json.RootElement.GetProperty("source");
        Assert.Equal(new[] { "id", "companyId", "status", "preparation", "preparedBy", "preparedAtUtc",
            "approvedBy", "approvedAtUtc", "recordedBy", "recordedAtUtc", "paymentConfirmed", "version" },
            wire.EnumerateObject().Select(x => x.Name));
        Assert.Equal("Recorded", wire.GetProperty("status").GetString());
        Assert.Equal("3", wire.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.String, wire.GetProperty("preparation").GetProperty("money").GetProperty("amount").ValueKind);
        Assert.Single(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Transfer_event_keeps_both_legs_on_the_one_canonical_source_and_does_not_publish_currency_exchange()
    {
        using var db = Database();
        var source = Transfer();
        FinanceFinancialMovementOutboxV1.Transfer(db, Context, source);
        var row = Assert.Single(db.OutboxMessages.Local);
        var payload = JsonSerializer.Deserialize<FinanceCashTransferRecordedV1>(row.PayloadJson, Json)!;
        Assert.Equal(source, payload.Source);
        Assert.Equal(row.Id, payload.EventId);
        Assert.Equal(FinanceFinancialMovementEventsV1.CashTransferRecorded, row.EventType);
        Assert.Equal(SourceAccount, payload.Source.Preparation.SourceAccountId);
        Assert.Equal(TargetAccount, payload.Source.Preparation.TargetAccountId);
        using var json = JsonDocument.Parse(row.PayloadJson);
        var preparation = json.RootElement.GetProperty("source").GetProperty("preparation");
        Assert.Equal("SameCurrency", preparation.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, preparation.GetProperty("rate").ValueKind);
        Assert.Equal("1250.50", preparation.GetProperty("sourceMoney").GetProperty("amount").GetString());
        Assert.Equal("1250.50", preparation.GetProperty("targetMoney").GetProperty("amount").GetString());
        db.ChangeTracker.Clear();
        var exchange = source with { Preparation = source.Preparation with { Kind = CashTransferKind.CurrencyExchange, Rate = "2" } };
        Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.Transfer(db, Context, exchange));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void A_waiting_virman_is_published_by_its_recorder_and_a_decided_one_is_never_published_as_recorded()
    {
        // FNS-D220: the recorded event leaves with the record, while the virman waits (Pending); never again later.
        using var db = Database();
        var pending = Transfer() with { Approval = new(CashTransferApprovalStatusV1.Pending, null, null, null, null) };
        var approved = pending with { Approval = new(CashTransferApprovalStatusV1.Approved, "SENTETIK-checker",
            RecordedAt.AddHours(1), null, null) };
        var rejected = pending with { Approval = new(CashTransferApprovalStatusV1.Rejected, "SENTETIK-checker",
            RecordedAt.AddHours(1), "SENTETIK ret", new DateOnly(2026, 11, 18)) };
        foreach (var source in new[] { approved, rejected })
            Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.Transfer(db, Context, source));
        Assert.Empty(db.ChangeTracker.Entries());

        FinanceFinancialMovementOutboxV1.Transfer(db, Context, pending);
        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal((pending.Id, 1L, RecordedAt, FinanceFinancialMovementEventsV1.CashTransferRecorded),
            (row.AggregateId, row.AggregateVersion, row.OccurredAtUtc, row.EventType));
        Assert.Equal(pending, JsonSerializer.Deserialize<FinanceCashTransferRecordedV1>(row.PayloadJson, Json)!.Source);
    }

    [Fact]
    public void A_rejected_same_currency_virman_publishes_one_counter_event_with_its_recorded_legs_and_this_contract_refuses_an_exchange()
    {
        // FNS-D220: recorded by "SENTETIK-treasurer", rejected by the context actor; the counter event is the aggregate's
        // second fact at the decision instant and carries the recorded legs. A rejected exchange has its own contract.
        using var db = Database();
        var decidedAt = RecordedAt.AddDays(1);
        var recorded = Transfer() with { RecordedBy = "SENTETIK-treasurer" };
        var rejected = recorded with { Approval = new(CashTransferApprovalStatusV1.Rejected, Context.ActorId, decidedAt,
            "SENTETIK ret", new DateOnly(2026, 11, 18)) };
        foreach (var source in new[]
                 {
                     recorded with { Approval = new(CashTransferApprovalStatusV1.Pending, null, null, null, null) },
                     recorded with { Approval = new(CashTransferApprovalStatusV1.Approved, Context.ActorId, decidedAt, null, null) },
                     recorded,
                     rejected with { Approval = rejected.Approval! with { DecidedBy = "SENTETIK-treasurer" } },
                     rejected with { RecordedBy = Context.ActorId },
                     rejected with { Approval = rejected.Approval! with { ReversalOccurredOn = new DateOnly(2026, 11, 16) } },
                     rejected with { TransferConfirmed = false },
                     rejected with { CompanyId = Guid.NewGuid() },
                     rejected with { Preparation = rejected.Preparation with { Rate = "2" } },
                     Exchange() with { RecordedBy = "SENTETIK-treasurer", Approval = rejected.Approval },
                 })
            Assert.Throws<InvalidOperationException>(() =>
                FinanceFinancialMovementOutboxV1.TransferRejectionReversed(db, Context, source));
        Assert.Empty(db.ChangeTracker.Entries());

        FinanceFinancialMovementOutboxV1.TransferRejectionReversed(db, Context, rejected);
        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal((rejected.Id, 2L, decidedAt, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed),
            (row.AggregateId, row.AggregateVersion, row.OccurredAtUtc, row.EventType));
        var payload = JsonSerializer.Deserialize<FinanceCashTransferRejectionReversedV1>(row.PayloadJson, Json)!;
        Assert.Equal(row.Id, payload.EventId);
        Assert.Equal(rejected, payload.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_rejected_exchange_publishes_one_counter_event_with_its_recorded_rate_and_TL_references_and_its_approved_book_value(
        bool withBookValue)
    {
        // FNS-D221/D223: the exchange's counter event mirrors the recorded legs, rate and TL references (no new rate, no
        // exchange difference) and names the approved book value that the same rejection turned around.
        using var db = Database();
        var decidedAt = RecordedAt.AddDays(1);
        var recorded = Exchange() with { RecordedBy = "SENTETIK-treasurer" };
        var rejected = recorded with { Approval = new(CashTransferApprovalStatusV1.Rejected, Context.ActorId, decidedAt,
            "SENTETIK ret", new DateOnly(2026, 11, 18)) };
        var bookValue = new CashExchangeBookValueViewV1(Guid.NewGuid(), Company, rejected.Id, "1", new string('a', 64), "1000.00",
            new CashExchangeBookValueEvidenceV1(Guid.NewGuid(), 1, new string('d', 64)), "SENTETIK defter", "SENTETIK-maker",
            RecordedAt, CashExchangeBookValueStatusV1.Approved, "2", "SENTETIK-checker", decidedAt, null);
        foreach (var (source, value) in new (CashTransferView, CashExchangeBookValueViewV1?)[]
                 {
                     (recorded with { Approval = new(CashTransferApprovalStatusV1.Pending, null, null, null, null) }, null),
                     (rejected with { Approval = rejected.Approval! with { DecidedBy = "SENTETIK-treasurer" } }, null),
                     (rejected with { Exchange = null }, null),
                     (Transfer() with { RecordedBy = "SENTETIK-treasurer", Approval = rejected.Approval }, null),
                     (rejected, bookValue with { Status = CashExchangeBookValueStatusV1.Pending }),
                     (rejected, bookValue with { TransferId = Guid.NewGuid() }),
                     (rejected, bookValue with { CompanyId = Guid.NewGuid() }),
                 })
            Assert.Throws<InvalidOperationException>(() =>
                FinanceFinancialMovementOutboxV1.ExchangeRejectionReversed(db, Context, source, value));
        Assert.Empty(db.ChangeTracker.Entries());

        FinanceFinancialMovementOutboxV1.ExchangeRejectionReversed(db, Context, rejected, withBookValue ? bookValue : null);
        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal((rejected.Id, 2L, decidedAt, FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed),
            (row.AggregateId, row.AggregateVersion, row.OccurredAtUtc, row.EventType));
        var payload = JsonSerializer.Deserialize<FinanceCashExchangeRejectionReversedV1>(row.PayloadJson, Json)!;
        Assert.Equal(row.Id, payload.EventId);
        Assert.Equal(rejected, payload.Source);
        Assert.Equal(recorded.Exchange, payload.Source.Exchange);
        Assert.Equal(withBookValue ? bookValue : null, payload.ReversedBookValue);
    }

    [Fact]
    public void Unrecorded_unapproved_other_company_and_unconfirmed_sources_cannot_stage_an_event()
    {
        using var db = Database();
        foreach (var source in new[] { Expense() with { Status = ExpensePaymentStatus.Approved },
                     Expense() with { ApprovedBy = "SENTETIK-maker" }, Expense() with { RecordedAtUtc = null },
                     Expense() with { CompanyId = Guid.NewGuid() }, Expense() with { PaymentConfirmed = false } })
            Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.Expense(db, Context, source));
        Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.Transfer(db, Context,
            Transfer() with { TransferConfirmed = false }));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Fns_d224_record_first_pending_expense_is_published_at_record_and_its_rejection_publishes_one_counter_event()
    {
        var pending = Expense() with
        {
            ApprovedBy = null, ApprovedAtUtc = null,
            RecordApproval = new(ExpensePaymentRecordApprovalStatusV1.Pending, null, null, null, null)
        };
        using (var db = Database())
        {
            FinanceFinancialMovementOutboxV1.Expense(db, Context, pending);
            var row = Assert.Single(db.OutboxMessages.Local);
            Assert.Equal((FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, RecordedAt), (row.EventType, row.OccurredAtUtc));
            Assert.Equal(pending, JsonSerializer.Deserialize<FinanceExpensePaymentRecordedV1>(row.PayloadJson, Json)!.Source);
        }

        // A record-first source never names an approver at the record; an awaiting or decided one is not this event.
        foreach (var invalid in new[]
                 {
                     pending with { ApprovedBy = "SENTETIK-checker", ApprovedAtUtc = RecordedAt },
                     pending with { RecordApproval = new(ExpensePaymentRecordApprovalStatusV1.AwaitingRecord, null, null, null, null) },
                     pending with { RecordApproval = new(ExpensePaymentRecordApprovalStatusV1.Approved, "SENTETIK-checker", RecordedAt, null, null) }
                 })
        {
            using var db = Database();
            Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.Expense(db, Context, invalid));
            Assert.Empty(db.OutboxMessages.Local);
        }

        var decidedAt = RecordedAt.AddDays(1);
        var rejecter = Context with { ActorId = "SENTETIK-checker" };
        var rejected = pending with
        {
            Version = "4",
            RecordApproval = new(ExpensePaymentRecordApprovalStatusV1.Rejected, rejecter.ActorId, decidedAt, "SENTETIK ret",
                new DateOnly(2026, 11, 18))
        };
        using (var db = Database())
        {
            FinanceFinancialMovementOutboxV1.ExpenseRejectionReversal(db, rejecter, rejected);
            var row = Assert.Single(db.OutboxMessages.Local);
            Assert.Equal((FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed, decidedAt, 4L, rejected.Id),
                (row.EventType, row.OccurredAtUtc, row.AggregateVersion, row.AggregateId));
            var payload = JsonSerializer.Deserialize<FinanceExpensePaymentRejectionReversedV1>(row.PayloadJson, Json)!;
            Assert.Equal((row.Id, rejected), (payload.EventId, payload.Source));
        }

        // Only another person's rejection, with its reason and reversal day, is a counter event.
        foreach (var (actor, invalid) in new[]
                 {
                     (Context, rejected with { RecordApproval = rejected.RecordApproval! with { DecidedBy = Context.ActorId } }),
                     (rejecter, rejected with { RecordApproval = rejected.RecordApproval! with { ReversalOn = null } }),
                     (rejecter, pending),
                     (rejecter, rejected with { ApprovedBy = "SENTETIK-checker" })
                 })
        {
            using var db = Database();
            Assert.Throws<InvalidOperationException>(() => FinanceFinancialMovementOutboxV1.ExpenseRejectionReversal(db, actor, invalid));
            Assert.Empty(db.OutboxMessages.Local);
        }
    }

    private static ExpensePaymentView Expense() => new(Guid.NewGuid(), Company, ExpensePaymentStatus.Recorded,
        new(ExpensePaymentSourceKind.Bank, SourceAccount, Guid.Parse("c0280000-0000-4000-8000-000000000005"),
            new("1250.50", Currency), new("SENTETIK-profile", "7"), new(2026, 11, 17), null, "SENTETIK-reference", "SENTETIK masraf"),
        "SENTETIK-maker", RecordedAt.AddHours(-2), "SENTETIK-checker", RecordedAt.AddHours(-1), Context.ActorId, RecordedAt, true, "3");
    private static CashTransferView Transfer() => new(Guid.NewGuid(), Company,
        new(CashTransferKind.SameCurrency, CashTransferAccountKind.Bank, SourceAccount, new("1250.50", Currency),
            new("SENTETIK-source-profile", "7"), CashTransferAccountKind.Cash, TargetAccount, new("1250.50", Currency),
            new("SENTETIK-target-profile", "9"), null, new(2026, 11, 17), null, null, "SENTETIK virman"),
        Context.ActorId, RecordedAt, true, "1");
    private static readonly Guid Euro = Guid.Parse("c0280000-0000-4000-8000-000000000006");

    private static CashTransferView Exchange()
    {
        var transfer = Transfer();
        MoneyText source = new("1000.00", Currency), target = new("25.00", Euro);
        var comparison = new CashTransferComparisonSourceV1(Euro, "40.000000", new DateOnly(2026, 11, 17), "Tcmb",
            Guid.Parse("c0280000-0000-4000-8000-000000000007"), "1", new DateOnly(2026, 11, 16), "SENTETIK-tcmb");
        var identity = new CashTransferComparisonSourceV1(Currency, "1", new DateOnly(2026, 11, 17), "FunctionalCurrency",
            null, null, null, null);
        var snapshot = CashTransferExchangeCalculatorV1.Calculate(Company, new DateOnly(2026, 11, 17), source, target,
            new("SENTETIK-source-profile", "7"), new("SENTETIK-target-profile", "9"), identity, comparison);
        return transfer with
        {
            Preparation = transfer.Preparation with { Kind = CashTransferKind.CurrencyExchange, SourceMoney = source,
                TargetMoney = target, Rate = "40" },
            Exchange = snapshot,
        };
    }

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
