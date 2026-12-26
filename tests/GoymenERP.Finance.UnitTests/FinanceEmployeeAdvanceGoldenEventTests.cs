using System.Runtime.CompilerServices;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// inceleme (FNS-D284 package): the golden employee advance payloads Accounting reads, each the exact <c>PayloadJson</c> the real
/// Finance outbox writer produces (no hand-written or re-formatted JSON). Only the random event id is replaced by a fixed one.
/// <c>GOYMEN_ERP_WRITE_GOLDEN=1</c> rewrites the files; otherwise every file must equal the writer's output byte for byte.
/// A cancelled advance publishes no event (FNS-D252: no money, no event), so it has no golden file; neither does a rejected refund
///. Actors are user ids (GUIDs) and the
/// currency is the real Turkish lira identity, as in production (Accounting's request). SENTETIK.
/// </summary>
public sealed class FinanceEmployeeAdvanceGoldenEventTests
{
    private static readonly Guid Company = Guid.Parse("5e284000-0000-4000-8000-000000000001");
    private static readonly Guid Employee = Guid.Parse("5e284000-0000-4000-8000-000000000002");
    private static readonly Guid Currency = GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Cash = Guid.Parse("5e284000-0000-4000-8000-000000000004");
    private static readonly Guid Bank = Guid.Parse("5e284000-0000-4000-8000-000000000005");
    private static readonly Guid Advance = Guid.Parse("5e284000-0000-4000-8000-000000000006");
    private static readonly Guid Receivable = Guid.Parse("5e284000-0000-4000-8000-000000000007");
    private static readonly Guid ClaimPayment = Guid.Parse("5e284000-0000-4000-8000-000000000008");
    private static readonly Guid Claim = Guid.Parse("5e284000-0000-4000-8000-000000000009");
    private static readonly Guid Movement = Guid.Parse("5e284000-0000-4000-8000-00000000000a");
    private static readonly Guid Item = Guid.Parse("5e284000-0000-4000-8000-00000000000b");
    private static readonly Guid CostCenter = Guid.Parse("5e284000-0000-4000-8000-00000000000c");
    private static readonly Guid Department = Guid.Parse("5e284000-0000-4000-8000-00000000000d");
    private const string FixedEventId = "5e284000-0000-4000-8000-0000000000ee";
    private const string Recorder = "c1500000-0000-4000-8000-0000000000aa";
    private const string Decider = "c1500000-0000-4000-8000-0000000000ab";
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DecidedAt = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 22);
    private static readonly DateOnly DecisionDay = new(2026, 12, 23);

    public static TheoryData<string> Files => new()
    {
        "claim-offset-advance.json", "claim-offset-claim-payment.json", "refund-recorded-advance.json",
        "refund-recorded-claim-payment.json", "refund-recorded-bank.json", "payment-recorded-cash.json", "payment-recorded-bank.json",
        "payment-rejected-money-kept-bank.json", "payment-rejected-money-kept-cash.json",
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void The_golden_payload_is_exactly_what_the_finance_outbox_writes(string file)
    {
        using var db = Database();
        var (eventType, aggregateVersion) = Write(db, file);
        var row = Assert.Single(db.OutboxMessages.Local);
        Assert.Equal((eventType, aggregateVersion), (row.EventType, row.AggregateVersion));
        Assert.Contains($"\"eventId\":\"{row.Id:D}\"", row.PayloadJson, StringComparison.Ordinal);
        var payload = row.PayloadJson.Replace(row.Id.ToString("D"), FixedEventId, StringComparison.Ordinal);
        var path = Path.Combine(GoldenDirectory(), file);
        if (Environment.GetEnvironmentVariable("GOYMEN_ERP_WRITE_GOLDEN") == "1") File.WriteAllText(path, payload);
        Assert.Equal(File.ReadAllText(path), payload);
    }

    private static (string EventType, long Version) Write(FinanceDbContext db, string file)
    {
        var recorder = new FinanceContext(Company, Recorder, "SENTETIK-correlation", "SENTETIK-cause");
        var decider = recorder with { ActorId = Decider };
        var advanceSource = new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null);
        var claimSource = new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, ClaimPayment);
        switch (file)
        {
            case "claim-offset-advance.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceOffset(db, recorder, Offset(Advance, "4000", "1000", advanceSource));
                return (FinanceFinancialMovementEventsV1.EmployeeAdvanceClaimOffset, 1);
            case "claim-offset-claim-payment.json":
                // FNS-D285: the claim's second offset, against the receivable of its own rejected payment.
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceOffset(db, recorder, Offset(Receivable, "6000", "0", claimSource), "2");
                return (FinanceFinancialMovementEventsV1.EmployeeAdvanceClaimOffset, 2);
            // kural: a refund's event is written at its independent approval (version 2, status Approved, by the approver).
            case "refund-recorded-advance.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, decider, Employee,
                    Approved(View(Advance, FinanceEmployeeAdvanceMovementKindV1.Refund, ExpensePaymentSourceKind.Cash, Cash, "4000")),
                    FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, DecidedAt, advanceSource);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, 2);
            case "refund-recorded-claim-payment.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, decider, Employee,
                    Approved(View(Receivable, FinanceEmployeeAdvanceMovementKindV1.Refund, ExpensePaymentSourceKind.Cash, Cash, "2000")
                        with { RecordReason = "SENTETIK çalışan getirdi" }),
                    FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, DecidedAt, claimSource);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, 2);
            case "refund-recorded-bank.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, decider, Employee,
                    Approved(View(Advance, FinanceEmployeeAdvanceMovementKindV1.Refund, ExpensePaymentSourceKind.Bank, Bank, "4000")),
                    FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, DecidedAt, advanceSource);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, 2);
            case "payment-recorded-cash.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, recorder, Employee,
                    View(Advance, FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Cash, Cash, "10000"),
                    FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded, RecordedAt);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded, 1);
            case "payment-recorded-bank.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, recorder, Employee,
                    View(Advance, FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Bank, Bank, "10000"),
                    FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded, RecordedAt);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded, 1);
            case "payment-rejected-money-kept-bank.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, decider, Employee,
                    Decided(View(Advance, FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Bank, Bank, "10000"))
                        with { MoneyKept = new(DecisionDay, FinanceEmployeeAdvanceMoneyKeptBasisV1.BankNumberConfirmed) },
                    FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept, DecidedAt);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept, 2);
            case "payment-rejected-money-kept-cash.json":
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(db, decider, Employee,
                    Decided(View(Advance, FinanceEmployeeAdvanceMovementKindV1.Payment, ExpensePaymentSourceKind.Cash, Cash, "10000"))
                        with { MoneyKept = new(DecisionDay, FinanceEmployeeAdvanceMoneyKeptBasisV1.CashPaymentRecorded) },
                    FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept, DecidedAt);
                return (FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept, 2);
            default:
                throw new ArgumentOutOfRangeException(nameof(file), file, null);
        }
    }

    private static FinanceEmployeeAdvanceOffsetViewV1 Offset(Guid advance, string amount, string remainingAfter,
        FinanceEmployeeAdvanceClosingSourceV1 source) =>
        new(Claim, Employee, Currency, amount, amount, "0", [new(advance, amount, remainingAfter, source)], Recorder, RecordedAt,
            AccountingPending: true, [new(1, Item, CostCenter, Day, amount, null, Department, "Production")], Day);

    private static FinanceEmployeeAdvanceMovementViewV1 View(Guid advance, FinanceEmployeeAdvanceMovementKindV1 kind,
        ExpensePaymentSourceKind source, Guid account, string amount) =>
        new(Movement, advance, "1", kind, source, account, Currency, amount, Day, "SNT-000001",
            FinanceEmployeeAdvanceMovementStatusV1.Pending, Recorder, RecordedAt, null, null, null, null, AccountingPending: true);

    private static FinanceEmployeeAdvanceMovementViewV1 Approved(FinanceEmployeeAdvanceMovementViewV1 view) =>
        view with { Version = "2", Status = FinanceEmployeeAdvanceMovementStatusV1.Approved, DecidedBy = Decider, DecidedAtUtc = DecidedAt };

    private static FinanceEmployeeAdvanceMovementViewV1 Decided(FinanceEmployeeAdvanceMovementViewV1 view) =>
        view with { Version = "2", Status = FinanceEmployeeAdvanceMovementStatusV1.Rejected, DecidedBy = Decider, DecidedAtUtc = DecidedAt,
            RejectionReason = "SENTETIK ret" };

    private static string GoldenDirectory([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Golden", "FinanceEmployeeAdvance");

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
