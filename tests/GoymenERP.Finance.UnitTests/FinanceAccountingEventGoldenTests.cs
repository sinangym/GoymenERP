using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// The golden payloads Accounting consumes (Golden/AccountingEvents): each file is the exact <c>PayloadJson</c> the real
/// Finance outbox writer stores for a fixed, fully synthetic input (SENTETIK data only). Without
/// <c>GOYMEN_ERP_UPDATE_GOLDEN=1</c> the test only compares; with it, the test writes the files to the source tree.
/// A party movement event id is <c>Guid.NewGuid()</c> in production, so that one value is replaced by
/// <see cref="StableEventId"/> before the comparison; every other byte is the writer's own output.
/// </summary>
public sealed class FinanceAccountingEventGoldenTests
{
    private const string UpdateVariable = "GOYMEN_ERP_UPDATE_GOLDEN";
    private const string StableEventId = "e0e0e0e0-0000-4000-8000-000000000000";

    // Actors are user ids (lowercase "D" GUIDs), as production writes them (ErpClaimsTransformation: UserId.ToString("D")).
    private const string Recorder = "c1500000-0000-4000-8000-0000000000aa";
    private const string Preparer = "c1500000-0000-4000-8000-0000000000ab";
    private const string OffsetProposer = "c1500000-0000-4000-8000-0000000000ac";
    private const string ReversalProposer = "c1500000-0000-4000-8000-0000000000ad";

    private static readonly Guid Company = Guid.Parse("c1500000-0000-4000-8000-000000000001");
    private static readonly FinanceContext Context = new(Company, Recorder, "SENTETIK-correlation", "SENTETIK-cause");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 23);
    private static readonly DateOnly ReleaseDay = new(2026, 12, 24);
    private static readonly Guid Lira = SettingsCurrencyIdentitiesV1.TurkishLira;

    private static readonly Guid Party = Guid.Parse("c1500000-0000-4000-8000-000000000101");
    private static readonly Guid Account = Guid.Parse("c1500000-0000-4000-8000-000000000102");
    private static readonly Guid Treasury = Guid.Parse("c1500000-0000-4000-8000-000000000103");
    private static readonly Guid Receipt = Guid.Parse("c1500000-0000-4000-8000-000000000201");
    private static readonly Guid Payment = Guid.Parse("c1500000-0000-4000-8000-000000000202");
    private static readonly Guid RefundedAdvance = Guid.Parse("c1500000-0000-4000-8000-000000000203");
    private static readonly Guid RefundedReturn = Guid.Parse("c1500000-0000-4000-8000-000000000205");
    private static readonly Guid MoneyEvent = Guid.Parse("c1500000-0000-4000-8000-000000000204");
    private static readonly Guid Allocation = Guid.Parse("c1500000-0000-4000-8000-000000000301");
    private static readonly Guid Offset = Guid.Parse("c1500000-0000-4000-8000-000000000302");
    private static readonly Guid OffsetReversal = Guid.Parse("c1500000-0000-4000-8000-000000000303");
    private static readonly Guid SalesItem = Guid.Parse("c1500000-0000-4000-8000-000000000401");
    private static readonly Guid SalesInvoice = Guid.Parse("c1500000-0000-4000-8000-000000000402");
    private static readonly Guid PurchaseItem = Guid.Parse("c1500000-0000-4000-8000-000000000403");
    private static readonly Guid PurchaseInvoice = Guid.Parse("c1500000-0000-4000-8000-000000000404");
    private static readonly Guid OpeningSupplierAdvanceItem = Guid.Parse("c1500000-0000-4000-8000-000000000405");
    private static readonly Guid OpeningCustomerAdvanceItem = Guid.Parse("c1500000-0000-4000-8000-000000000406");

    public static TheoryData<string, string> Cases => new()
    {
        { "advance-allocation-applied.customer-advance", FinanceAdvanceAllocationEventsV1.Applied },
        { "advance-allocation-released.customer-advance", FinanceAdvanceAllocationEventsV1.Released },
        { "advance-allocation-applied.supplier-advance", FinanceAdvanceAllocationEventsV1.Applied },
        { "advance-allocation-released.supplier-advance", FinanceAdvanceAllocationEventsV1.Released },
        { "advance-allocation-applied.advance-refund-excess", FinanceAdvanceAllocationEventsV1.Applied },
        { "advance-allocation-released.advance-refund-excess", FinanceAdvanceAllocationEventsV1.Released },
        { "advance-allocation-applied.return-refund-excess", FinanceAdvanceAllocationEventsV1.Applied },
        { "advance-allocation-released.return-refund-excess", FinanceAdvanceAllocationEventsV1.Released },
        { "party-receipt-recorded.customer-receipt", FinancePartyMovementEventsV1.PartyReceiptRecorded },
        { "party-payment-recorded.supplier-advance", FinancePartyMovementEventsV1.PartyPaymentRecorded },
        { "party-receipt-recorded.supplier-advance-refund", FinancePartyMovementEventsV1.PartyReceiptRecorded },
        { "party-receipt-recorded.supplier-return-refund", FinancePartyMovementEventsV1.PartyReceiptRecorded },
        { "party-receipt-recorded.receipt-under-review", FinancePartyMovementEventsV1.PartyReceiptRecorded },
        { "party-offset-approved.no-advance-side", FinancePartyMovementEventsV1.PartyOffsetApproved },
        { "party-offset-approved.advance-side-receivable", FinancePartyMovementEventsV1.PartyOffsetApproved },
        { "party-offset-approved.advance-side-payable", FinancePartyMovementEventsV1.PartyOffsetApproved },
        { "party-offset-approved.advance-side-both", FinancePartyMovementEventsV1.PartyOffsetApproved },
        { "advance-allocation-applied.offset-advance-side-receivable", FinanceAdvanceAllocationEventsV1.Applied },
        { "advance-allocation-applied.offset-advance-side-payable", FinanceAdvanceAllocationEventsV1.Applied },
        { "party-offset-reversal-approved.no-advance-side", FinancePartyMovementEventsV1.PartyOffsetReversalApproved },
        { "party-offset-reversal-approved.advance-side-receivable", FinancePartyMovementEventsV1.PartyOffsetReversalApproved },
        { "party-offset-reversal-approved.advance-side-payable", FinancePartyMovementEventsV1.PartyOffsetReversalApproved },
        { "advance-allocation-released.offset-reversal-advance-side-receivable", FinanceAdvanceAllocationEventsV1.Released },
        { "advance-allocation-released.offset-reversal-advance-side-payable", FinanceAdvanceAllocationEventsV1.Released },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_real_outbox_writer_produces_exactly_the_golden_payload_accounting_consumes(string name,
        string eventType)
    {
        var row = await ProduceAsync(name);
        Assert.Equal((eventType, 1), (row.EventType, row.SchemaVersion));
        var payload = row.PayloadJson;
        if (row.EventType.StartsWith("finance.advance-allocation.", StringComparison.Ordinal))
        {
            // The advance allocation event id is derived from the allocation, its version and the kind: stable as written.
            Assert.Contains($"\"eventId\":\"{row.Id}\"", payload, StringComparison.Ordinal);
        }
        else
        {
            // A party movement event id is random in production; that one value (exactly once) is pinned for the file.
            var id = $"\"eventId\":\"{row.Id}\"";
            Assert.Equal(1, Occurrences(payload, row.Id.ToString()));
            Assert.Contains(id, payload, StringComparison.Ordinal);
            payload = payload.Replace(id, $"\"eventId\":\"{StableEventId}\"", StringComparison.Ordinal);
        }

        var path = Path.Combine(GoldenDirectory(), name + ".json");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, payload, new System.Text.UTF8Encoding(false));
            return;
        }
        Assert.True(File.Exists(path), $"Golden file missing: {path}. Regenerate with {UpdateVariable}=1.");
        Assert.Equal(await File.ReadAllTextAsync(path), payload);
    }

    private static async Task<FinanceOutboxRow> ProduceAsync(string name)
    {
        using var db = Database();
        switch (name)
        {
            case "advance-allocation-applied.customer-advance":
                FinanceAdvanceAllocationOutboxV1.Applied(db, Context,
                    new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.ReceiptSource, Receipt, "2"),
                    FinanceAdvanceAllocationEventsV1.CustomerAdvance, Allocation, 1, SalesInvoiceItem(), "600.00", Lira, Day,
                    Now);
                break;
            case "advance-allocation-released.customer-advance":
                FinanceAdvanceAllocationOutboxV1.ReceiptReleased(db, Context, Receipt, 2,
                    (int)ManualReceiptPurposeV1.CustomerReceipt, ReceiptAllocation("600.00"), SalesInvoiceItem(), Now);
                break;
            case "advance-allocation-applied.supplier-advance":
                FinanceAdvanceAllocationOutboxV1.Applied(db, Context,
                    new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.PaymentSource, Payment, "3"),
                    FinanceAdvanceAllocationEventsV1.SupplierAdvance, Allocation, 1, PurchaseInvoiceItem(), "750.00", Lira,
                    Day, Now);
                break;
            case "advance-allocation-released.supplier-advance":
                FinanceAdvanceAllocationOutboxV1.PaymentReleased(db, Context, Payment, 3, PaymentAllocation("750.00"),
                    PurchaseInvoiceItem(), Now);
                break;
            case "advance-allocation-applied.advance-refund-excess":
            {
                var allocation = ReceiptAllocation(null);
                allocation.Version = 1;
                allocation.ReleaseEconomicDate = null;
                await FinanceAdvanceAllocationOutboxV1.ReceiptAppliedAsync(db, Context, RefundReceipt(), allocation,
                    SalesInvoiceItem(), Now, CancellationToken.None);
                break;
            }
            case "advance-allocation-released.advance-refund-excess":
                FinanceAdvanceAllocationOutboxV1.ReceiptReleased(db, Context, Receipt, 2,
                    (int)ManualReceiptPurposeV1.SupplierAdvanceRefund, ReceiptAllocation("100.00"), SalesInvoiceItem(), Now);
                break;
            case "advance-allocation-applied.return-refund-excess":
            {
                var allocation = ReceiptAllocation(null);
                allocation.Version = 1;
                allocation.ReleaseEconomicDate = null;
                await FinanceAdvanceAllocationOutboxV1.ReceiptAppliedAsync(db, Context, ReturnRefundReceipt(), allocation,
                    SalesInvoiceItem(), Now, CancellationToken.None);
                break;
            }
            case "advance-allocation-released.return-refund-excess":
                FinanceAdvanceAllocationOutboxV1.ReceiptReleased(db, Context, Receipt, 2,
                    (int)ManualReceiptPurposeV1.SupplierReturnRefund, ReceiptAllocation("100.00"), SalesInvoiceItem(), Now);
                break;
            case "party-receipt-recorded.customer-receipt":
            {
                var receipt = RecordedReceipt("500.00", (int)ManualReceiptPurposeV1.CustomerReceipt);
                FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, receipt, ReceiptMoney(receipt));
                break;
            }
            case "party-payment-recorded.supplier-advance":
            {
                var payment = new ManualBankPaymentRow
                {
                    Id = Payment, CompanyId = Company, Version = 3, Status = ManualBankPaymentStatuses.Recorded,
                    RecordedAtUtc = Now, RecordedBy = Context.ActorId, Purpose = (int)ManualBankPaymentPurpose.SupplierPayment,
                    AmountText = "750.00", CurrencyId = Lira, PartyId = Party, CompanyAccountId = Account, PreparedBy = Preparer,
                };
                FinancePartyMovementOutboxV1.PaymentRecorded(db, Context, payment, new OutgoingMoneyEventRow
                {
                    Id = MoneyEvent, CompanyId = Company, PaymentId = Payment, PartyId = Party, CompanyAccountId = Account,
                    TreasuryKind = TreasuryKinds.Bank, TreasuryAccountId = Treasury, AmountText = "750.00", CurrencyId = Lira,
                    OccurredOn = Day, RecordedAtUtc = Now, RecordedBy = Context.ActorId, ProfileId = "SENTETIK-profil",
                    ProfileVersion = "1", CorrelationId = Context.CorrelationId,
                });
                break;
            }
            case "party-receipt-recorded.supplier-advance-refund":
            {
                var receipt = RefundReceipt();
                receipt.AdvanceAmountText = "400.00";
                FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, receipt, ReceiptMoney(receipt));
                break;
            }
            case "party-receipt-recorded.supplier-return-refund":
            {
                var receipt = ReturnRefundReceipt();
                FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, receipt, ReceiptMoney(receipt));
                Assert.Equal("400.00", receipt.AdvanceAmountText);
                break;
            }
            case "party-receipt-recorded.receipt-under-review":
            {
                var receipt = RecordedReceipt("500.00", null);
                FinancePartyMovementOutboxV1.ReceiptRecorded(db, Context, receipt, ReceiptMoney(receipt), "300.00");
                break;
            }
            case "party-offset-approved.no-advance-side":
                return ApproveOffset(db, SalesInvoiceItem(), PurchaseInvoiceItem(), null, FinancePartyMovementEventsV1.PartyOffsetApproved);
            case "party-offset-approved.advance-side-receivable":
                return ApproveOffset(db, OpeningSupplierAdvance(), PurchaseInvoiceItem(), FinancePartyOffsetAdvanceSidesV1.Receivable,
                    FinancePartyMovementEventsV1.PartyOffsetApproved);
            case "party-offset-approved.advance-side-payable":
                return ApproveOffset(db, SalesInvoiceItem(), OpeningCustomerAdvance(), FinancePartyOffsetAdvanceSidesV1.Payable,
                    FinancePartyMovementEventsV1.PartyOffsetApproved);
            case "party-offset-approved.advance-side-both":
                return ApproveOffset(db, OpeningSupplierAdvance(), OpeningCustomerAdvance(), FinancePartyOffsetAdvanceSidesV1.Both,
                    FinancePartyMovementEventsV1.PartyOffsetApproved);
            case "advance-allocation-applied.offset-advance-side-receivable":
                return ApproveOffset(db, OpeningSupplierAdvance(), PurchaseInvoiceItem(), FinancePartyOffsetAdvanceSidesV1.Receivable,
                    FinanceAdvanceAllocationEventsV1.Applied);
            case "advance-allocation-applied.offset-advance-side-payable":
                return ApproveOffset(db, SalesInvoiceItem(), OpeningCustomerAdvance(), FinancePartyOffsetAdvanceSidesV1.Payable,
                    FinanceAdvanceAllocationEventsV1.Applied);
            case "party-offset-reversal-approved.no-advance-side":
                return ReverseOffset(db, SalesInvoiceItem(), PurchaseInvoiceItem(), null,
                    FinancePartyMovementEventsV1.PartyOffsetReversalApproved);
            case "party-offset-reversal-approved.advance-side-receivable":
                return ReverseOffset(db, OpeningSupplierAdvance(), PurchaseInvoiceItem(), FinancePartyOffsetAdvanceSidesV1.Receivable,
                    FinancePartyMovementEventsV1.PartyOffsetReversalApproved);
            case "party-offset-reversal-approved.advance-side-payable":
                return ReverseOffset(db, SalesInvoiceItem(), OpeningCustomerAdvance(), FinancePartyOffsetAdvanceSidesV1.Payable,
                    FinancePartyMovementEventsV1.PartyOffsetReversalApproved);
            case "advance-allocation-released.offset-reversal-advance-side-receivable":
                return ReverseOffset(db, OpeningSupplierAdvance(), PurchaseInvoiceItem(), FinancePartyOffsetAdvanceSidesV1.Receivable,
                    FinanceAdvanceAllocationEventsV1.Released);
            case "advance-allocation-released.offset-reversal-advance-side-payable":
                return ReverseOffset(db, SalesInvoiceItem(), OpeningCustomerAdvance(), FinancePartyOffsetAdvanceSidesV1.Payable,
                    FinanceAdvanceAllocationEventsV1.Released);
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown golden case.");
        }
        return Assert.Single(db.OutboxMessages.Local);
    }

    /// <summary>The approval save's two writers, in the order the offset service calls them (FinancePartyOffsetServiceV1).</summary>
    private static FinanceOutboxRow ApproveOffset(FinanceDbContext db, FinanceOpenItemRow receivable, FinanceOpenItemRow payable,
        string? expectedSide, string eventType)
    {
        var offset = ApprovedOffset(receivable, payable);
        var side = FinanceAdvanceAllocationOutboxV1.OffsetSide(receivable, payable);
        Assert.Equal(expectedSide, side);
        FinancePartyMovementOutboxV1.OffsetApproved(db, Context, offset, [], side);
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, receivable, payable, side, Now);
        var applied = side is FinancePartyOffsetAdvanceSidesV1.Receivable or FinancePartyOffsetAdvanceSidesV1.Payable ? 1 : 0;
        Assert.Equal(applied, db.OutboxMessages.Local.Count(x => x.EventType == FinanceAdvanceAllocationEventsV1.Applied));
        return Assert.Single(db.OutboxMessages.Local, x => x.EventType == eventType);
    }

    /// <summary>
    /// The reversal approval save's two writers, in the order FinancePartyOffsetServiceV1.Reversals calls them: the counter
    /// event, then the release of the opening advance the offset bound (none without one advance side).
    /// </summary>
    private static FinanceOutboxRow ReverseOffset(FinanceDbContext db, FinanceOpenItemRow receivable, FinanceOpenItemRow payable,
        string? expectedSide, string eventType)
    {
        var offset = ApprovedOffset(receivable, payable);
        var reversal = new FinancePartyOffsetReversalRow
        {
            Id = OffsetReversal, CompanyId = Company, OffsetId = Offset, OccurredOn = ReleaseDay, Reason = "SENTETIK-mahsup-iptal",
            Status = FinancePartyOffsetStatuses.Approved, ProposedBy = ReversalProposer, ProposedAtUtc = Now.AddHours(-1),
            DecidedBy = Context.ActorId, DecidedAtUtc = Now, DecisionReason = "SENTETIK-iptal-onay", Version = 2,
        };
        var side = FinanceAdvanceAllocationOutboxV1.OffsetSide(receivable, payable);
        Assert.Equal(expectedSide, side);
        FinancePartyMovementOutboxV1.OffsetReversalApproved(db, Context, reversal, offset, []);
        FinanceAdvanceAllocationOutboxV1.OffsetApplied(db, Context, offset, receivable, payable, side, Now, releasedOn: reversal.OccurredOn);
        var released = side is FinancePartyOffsetAdvanceSidesV1.Receivable or FinancePartyOffsetAdvanceSidesV1.Payable ? 1 : 0;
        Assert.Equal(released, db.OutboxMessages.Local.Count(x => x.EventType == FinanceAdvanceAllocationEventsV1.Released));
        Assert.DoesNotContain(db.OutboxMessages.Local, x => x.EventType == FinanceAdvanceAllocationEventsV1.Applied);
        return Assert.Single(db.OutboxMessages.Local, x => x.EventType == eventType);
    }

    private static FinancePartyOffsetRow ApprovedOffset(FinanceOpenItemRow receivable, FinanceOpenItemRow payable) =>
        new()
        {
            Id = Offset, CompanyId = Company, PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira,
            ReceivableOpenItemId = receivable.Id, PayableOpenItemId = payable.Id, AmountText = "250.00", OccurredOn = Day,
            Reason = "SENTETIK-mahsup", Status = FinancePartyOffsetStatuses.Approved, ProposedBy = OffsetProposer,
            ProposedAtUtc = Now.AddHours(-1), DecidedBy = Context.ActorId, DecidedAtUtc = Now, DecisionReason = "SENTETIK-onay",
            Version = 2,
        };

    private static ReceiptDraftRow RecordedReceipt(string amount, int? purpose) => new()
    {
        Id = Receipt, CompanyId = Company, Version = 2, PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Treasury,
        CurrencyId = Lira, AmountText = amount, ProfileId = "SENTETIK-profil", ProfileVersion = "1", OccurredOn = Day,
        CreatedAtUtc = Now, CreatedBy = Preparer, UpdatedAtUtc = Now, UpdatedBy = Preparer,
        Stage = ReceiptStages.Recorded, RecordedAtUtc = Now, RecordedBy = Context.ActorId, TreasuryKind = TreasuryKinds.Bank,
        Purpose = purpose,
    };

    /// <summary>FNS-D263: a receipt of 500.00 marked as a supplier's advance refund, 400.00 of it measured as the refund.</summary>
    private static ReceiptDraftRow RefundReceipt()
    {
        var receipt = RecordedReceipt("500.00", (int)ManualReceiptPurposeV1.SupplierAdvanceRefund);
        receipt.RefundsAdvanceId = RefundedAdvance;
        receipt.AdvanceAmountText = "400.00";
        return receipt;
    }

    /// <summary>FNS-D312: a receipt of 500.00 marked as paying for returned goods, 400.00 of it measured as the return's.</summary>
    private static ReceiptDraftRow ReturnRefundReceipt()
    {
        var receipt = RecordedReceipt("500.00", (int)ManualReceiptPurposeV1.SupplierReturnRefund);
        receipt.RefundsReturnId = RefundedReturn;
        receipt.AdvanceAmountText = "400.00";
        return receipt;
    }

    private static MoneyEventRow ReceiptMoney(ReceiptDraftRow receipt) => new()
    {
        Id = MoneyEvent, CompanyId = Company, SourceId = receipt.Id, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
        PartyId = receipt.PartyId, CompanyAccountId = receipt.CompanyAccountId, TreasuryAccountId = receipt.TreasuryAccountId,
        CurrencyId = receipt.CurrencyId, AmountText = receipt.AmountText, ProfileId = receipt.ProfileId,
        ProfileVersion = receipt.ProfileVersion, OccurredOn = receipt.OccurredOn, RecordedAtUtc = Now,
        RecordedBy = Context.ActorId, CorrelationId = Context.CorrelationId, TreasuryKind = receipt.TreasuryKind,
    };

    /// <summary>A receipt allocation at version 2 (the release), holding the advance part it took.</summary>
    private static FinanceAllocationRow ReceiptAllocation(string? advance) => new()
    {
        Id = Allocation, CompanyId = Company, SourceId = Receipt, OpenItemId = SalesItem, CurrencyId = Lira,
        AmountText = advance ?? "100.00", AdvanceAmountText = advance, Reason = "SENTETIK-dagitim",
        Status = FinanceAllocationStatuses.Active, Version = 2, CreatedBy = Context.ActorId, CreatedAtUtc = Now,
        EconomicDate = Day, ReleaseEconomicDate = ReleaseDay,
    };

    private static FinancePaymentAllocationRow PaymentAllocation(string advance) => new()
    {
        Id = Allocation, CompanyId = Company, PaymentId = Payment, OpenItemId = PurchaseItem, CurrencyId = Lira,
        AmountText = advance, AdvanceAmountText = advance, Reason = "SENTETIK-dagitim", Status = FinanceAllocationStatuses.Active,
        Version = 2, CreatedBy = Context.ActorId, CreatedAtUtc = Now, EconomicDate = Day, ReleaseEconomicDate = ReleaseDay,
    };

    private static FinanceOpenItemRow SalesInvoiceItem() => Item(SalesItem, FinanceOpenItemDirectionCodes.Receivable,
        FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, SalesInvoice);

    private static FinanceOpenItemRow PurchaseInvoiceItem() => Item(PurchaseItem, FinanceOpenItemDirectionCodes.Payable,
        FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, PurchaseInvoice);

    private static FinanceOpenItemRow OpeningSupplierAdvance() => Item(OpeningSupplierAdvanceItem,
        FinanceOpenItemDirectionCodes.Receivable, FinanceOpenItemSourceKinds.OpeningSupplierAdvance, OpeningSupplierAdvanceItem);

    private static FinanceOpenItemRow OpeningCustomerAdvance() => Item(OpeningCustomerAdvanceItem,
        FinanceOpenItemDirectionCodes.Payable, FinanceOpenItemSourceKinds.OpeningCustomerAdvance, OpeningCustomerAdvanceItem);

    private static FinanceOpenItemRow Item(Guid id, int direction, string kind, Guid source) => new()
    {
        Id = id, CompanyId = Company, Direction = direction, SourceKind = kind, SourceId = source, PartyId = Party,
        CompanyAccountId = Account, CurrencyId = Lira, OriginalAmountText = "1000.00", OutstandingAmountText = "1000.00",
        Version = 4,
    };

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>The source folder of the golden files: found from the test output upwards (the project file's folder).</summary>
    private static string GoldenDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.Finance.UnitTests.csproj")))
                return Path.Combine(directory.FullName, "Golden", "AccountingEvents");
            var nested = Path.Combine(directory.FullName, "tests", "GoymenERP.Finance.UnitTests");
            if (File.Exists(Path.Combine(nested, "GoymenERP.Finance.UnitTests.csproj")))
                return Path.Combine(nested, "Golden", "AccountingEvents");
        }
        throw new DirectoryNotFoundException("The GoymenERP.Finance.UnitTests source folder was not found above the test output.");
    }

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
