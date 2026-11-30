using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceOpenItemReadServiceTests
{
    [Theory]
    [InlineData("partial")][InlineData("source-version")][InlineData("position-version")][InlineData("unexplained-source-version")]
    [InlineData("owner-company")][InlineData("currency")][InlineData("snapshot-hash")][InlineData("position-fingerprint")]
    [InlineData("split-position")][InlineData("missing-position")]
    public async Task Historical_beneficiary_transfer_withholds_partial_chained_or_unproven_positions_instead_of_claiming_complete_history(string fault)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1); row.Version = fault == "unexplained-source-version" ? 3 : 2;
        await using var run = await Run.CreateAsync(row);
        var successor = Guid.NewGuid(); var successorAccount = Guid.NewGuid(); var transferId = Guid.NewGuid();
        var owner = new FinancePartyBalanceTransferOwnerProofV1(fault == "owner-company" ? OtherCompany : Company,
            row.PartyId, row.CompanyAccountId, "2", "2", "SENTETIK-before", "SENTETIK-before", successor, successorAccount,
            "1", "1", "SENTETIK-after", "SENTETIK-after", FinancePartyBalanceTransferLinkKindV1.Succession,
            new(2026,11,17), "SENTETIK legal proof", CreatedAtUtc);
        var sources = new[] { new FinanceBalanceTransferSourceFact(FinanceBalanceAssignmentKinds.OpenItem, row.Id,
            row.PartyId, row.CompanyAccountId, row.CurrencyId, fault == "source-version" ? 2 : 1, null,
            row.OriginalAmountText, row.OriginalAmountText, row.PartyId, row.CompanyAccountId, 0,
            fault == "position-fingerprint" ? null : FinancePartyBalanceTransferPolicy.Hash(Array.Empty<object>())) };
        var currencies = new[] { new FinancePartyBalanceTransferCurrencyV1(row.CurrencyId, PartyLedgerBalanceSide.Debit,
            row.OriginalAmountText, row.OriginalAmountText, "0") };
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        run.Db.PartyBalanceTransfers.Add(new FinancePartyBalanceTransferRow
        {
            Id = transferId, CompanyId = Company, PredecessorPartyId = row.PartyId, PredecessorAccountId = row.CompanyAccountId,
            SuccessorPartyId = successor, SuccessorAccountId = successorAccount, OwnerProofJson = JsonSerializer.Serialize(owner, json),
            CurrenciesJson = JsonSerializer.Serialize(currencies, json), AssignmentSnapshotJson = JsonSerializer.Serialize(sources, json),
            SnapshotVersion = fault == "snapshot-hash" ? new string('f',64) : FinancePartyBalanceTransferPolicy.SnapshotVersion(owner, currencies, sources),
            EvidenceJson = JsonSerializer.Serialize(new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(),1,new string('b',64)), json),
            OccurredOn = new(2026,11,17), Reason = "SENTETIK", RecordedBy = "SENTETIK", RecordedAtUtc = CreatedAtUtc.AddYears(5),
        });
        if (fault != "missing-position") run.Db.PartyBalanceAssignments.Add(new FinancePartyBalanceAssignmentRow
        {
            CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = row.Id,
            OriginalPartyId = row.PartyId, OriginalAccountId = row.CompanyAccountId, CurrentPartyId = successor,
            CurrentAccountId = successorAccount, CurrencyId = fault == "currency" ? Guid.NewGuid() : row.CurrencyId,
            AvailableAmountText = fault == "partial" ? "100.00" : fault == "split-position" ? "60.25" : row.OriginalAmountText,
            LastTransferId = transferId, Version = fault == "position-version" ? 2 : 1,
        });
        if (fault == "split-position") run.Db.PartyBalanceAssignments.Add(new FinancePartyBalanceAssignmentRow
        {
            CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = row.Id,
            OriginalPartyId = row.PartyId, OriginalAccountId = row.CompanyAccountId, CurrentPartyId = Guid.NewGuid(),
            CurrentAccountId = Guid.NewGuid(), CurrencyId = row.CurrencyId, AvailableAmountText = "65.25", LastTransferId = transferId, Version = 1,
        });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var read = await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026,11,30), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
        Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dated_native_positions_preserve_partial_settlement_transfer_and_each_captured_release_without_duplicate_sources(bool payment)
    {
        var row = DatedRow(); row.EconomicDate = new(2026, 11, 1); row.Version = 6;
        if (payment) { row.Direction = FinanceOpenItemDirectionCodes.Payable; row.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment; }
        await using var run = await Run.CreateAsync(row);
        var successor = Guid.NewGuid(); var account = Guid.NewGuid(); var transfer = Guid.NewGuid();
        AddDatedAllocation(run, row, payment, "25.25", new(2026, 11, 5), new(2026, 11, 15));
        AddDatedAllocation(run, row, payment, "20.00", new(2026, 11, 20), new(2026, 12, 5));
        if (payment)
        {
            var allocation = run.Db.PaymentAllocations.Local.Single(value => value.AmountText == "20.00");
            allocation.AllocationPartyId = successor; allocation.AllocationAccountId = account;
            var source = run.Db.ManualBankPayments.Local.Single(value => value.Id == allocation.PaymentId);
            source.PartyId = successor; source.CompanyAccountId = account;
            var outgoing = run.Db.OutgoingMoneyEvents.Local.Single(value => value.PaymentId == source.Id);
            outgoing.PartyId = successor; outgoing.CompanyAccountId = account;
        }
        else
        {
            var allocation = run.Db.Allocations.Local.Single(value => value.AmountText == "20.00");
            allocation.AllocationPartyId = successor; allocation.AllocationAccountId = account;
            var source = run.Db.ReceiptDrafts.Local.Single(value => value.Id == allocation.SourceId);
            source.PartyId = successor; source.CompanyAccountId = account;
        }
        AddPositionTransfer(run, row, successor, account, transfer, "100.25", 2);
        run.Db.PartyBalanceAssignments.Add(new FinancePartyBalanceAssignmentRow { CompanyId = Company,
            Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = row.Id, OriginalPartyId = row.PartyId,
            OriginalAccountId = row.CompanyAccountId, CurrentPartyId = successor, CurrentAccountId = account,
            CurrencyId = row.CurrencyId, AvailableAmountText = "100.25", LastTransferId = transfer, Version = 3 });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var direction = payment ? FinanceOpenItemDirectionV1.Payable : FinanceOpenItemDirectionV1.Receivable;
        foreach (var (date, original, successorAmount) in new[] {
            (new DateOnly(2026,11,8), "100.25", "0"), (new DateOnly(2026,11,12), "0", "100.25"),
            (new DateOnly(2026,11,16), "25.25", "100.25"), (new DateOnly(2026,11,25), "25.25", "80.25"),
            (new DateOnly(2026,12,6), "25.25", "100.25") })
        {
            var result = await run.Service(Company, "reader", Allowed(4)).ListPositionsAsOfAuthorizedAsync(Context(Company, "reader"),
                date, direction, new(null), default);
            Assert.Equal(ReadOutcome.Found, result.Outcome);
            var item = Assert.Single(result.Resource!.Items);
            Assert.Equal(row.Id, item.Id); Assert.Equal(row.PartyId, item.PartyId);
            Assert.Equal(row.OriginalAmountText, item.InitialAmount.Money!.Amount);
            var positions = item.HistoricalPositions!;
            Assert.Equal(original == "0" ? 0 : 1, positions.Count(value => value.CompanyAccountId == row.CompanyAccountId));
            Assert.Equal(successorAmount == "0" ? 0 : 1, positions.Count(value => value.CompanyAccountId == account));
            if (original != "0") Assert.True(FinanceExactDecimalText.Equal(original, positions.Single(value => value.CompanyAccountId == row.CompanyAccountId).OutstandingAmount.Money!.Amount));
            if (successorAmount != "0") Assert.True(FinanceExactDecimalText.Equal(successorAmount, positions.Single(value => value.CompanyAccountId == account).OutstandingAmount.Money!.Amount));
            Assert.False(run.Db.ChangeTracker.HasChanges());
        }
        // Legacy one-beneficiary contract must not silently attribute the split aggregate to either party.
        Assert.Equal(ReadOutcome.Unavailable, (await run.Service(Company, "reader", Allowed(4)).ListAsOfAuthorizedAsync(
            Context(Company, "reader"), new(2026,11,25), direction, new(null), default)).Outcome);
    }

    [Theory]
    [InlineData("unknown-date")][InlineData("same-day")][InlineData("foreign-beneficiary")]
    [InlineData("remaining")][InlineData("assignment-version")][InlineData("source-version")]
    public async Task Dated_transfer_positions_reject_unproven_dates_beneficiaries_versions_and_conservation(string fault)
    {
        var row = DatedRow(); row.EconomicDate = new(2026,11,1); row.Version = 4;
        await using var run = await Run.CreateAsync(row);
        var successor = Guid.NewGuid(); var account = Guid.NewGuid(); var transfer = Guid.NewGuid();
        AddDatedAllocation(run, row, false, "25.25", fault == "unknown-date" ? null : new(2026,11,5),
            fault == "same-day" ? new(2026,11,10) : new(2026,11,15));
        if (fault == "foreign-beneficiary")
        { var allocation = run.Db.Allocations.Local.Single(); allocation.AllocationPartyId = Guid.NewGuid(); allocation.AllocationAccountId = account; }
        AddPositionTransfer(run, row, successor, account, transfer, "100.25", fault == "source-version" ? 1 : 2);
        run.Db.PartyBalanceAssignments.Add(new FinancePartyBalanceAssignmentRow { CompanyId = Company,
            Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = row.Id, OriginalPartyId = row.PartyId,
            OriginalAccountId = row.CompanyAccountId, CurrentPartyId = successor, CurrentAccountId = account,
            CurrencyId = row.CurrencyId, AvailableAmountText = fault == "remaining" ? "100.24" : "100.25",
            LastTransferId = transfer, Version = fault == "assignment-version" ? 2 : 1 });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        var result = await run.Service(Company, "reader", Allowed(4)).ListPositionsAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026,11,30), FinanceOpenItemDirectionV1.Receivable, new(null), default);
        Assert.Equal(ReadOutcome.Unavailable, result.Outcome); Assert.Null(result.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Historical_position_read_excludes_a_different_company_without_reusing_its_real_source_identity()
    {
        var row = DatedRow(); row.CompanyId = OtherCompany;
        await using var run = await Run.CreateAsync(row);
        var read = await run.Service(Company, "reader", Allowed(4)).ListPositionsAsOfAuthorizedAsync(Context(Company, "reader"),
            new(2026,11,30), FinanceOpenItemDirectionV1.Receivable, new(null), default);
        Assert.Equal(ReadOutcome.Found, read.Outcome); Assert.Empty(read.Resource!.Items);
    }

    private static void AddPositionTransfer(Run run, FinanceOpenItemRow row, Guid successor, Guid account,
        Guid transfer, string amount, long sourceVersion)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var owner = new FinancePartyBalanceTransferOwnerProofV1(Company, row.PartyId, row.CompanyAccountId, "2", "2",
            "SENTETIK-before", "SENTETIK-before", successor, account, "1", "1", "SENTETIK-after", "SENTETIK-after",
            FinancePartyBalanceTransferLinkKindV1.Succession, new(2026,11,10), "SENTETIK legal proof", CreatedAtUtc);
        var sources = new[] { new FinanceBalanceTransferSourceFact(FinanceBalanceAssignmentKinds.OpenItem, row.Id,
            row.PartyId, row.CompanyAccountId, row.CurrencyId, sourceVersion, null, row.OriginalAmountText, amount,
            row.PartyId, row.CompanyAccountId, 0, FinancePartyBalanceTransferPolicy.Hash(Array.Empty<object>())) };
        var currencies = new[] { new FinancePartyBalanceTransferCurrencyV1(row.CurrencyId,
            PaymentSide(row), amount, row.Direction == FinanceOpenItemDirectionCodes.Receivable ? amount : "0",
            row.Direction == FinanceOpenItemDirectionCodes.Payable ? amount : "0") };
        run.Db.PartyBalanceTransfers.Add(new FinancePartyBalanceTransferRow { Id = transfer, CompanyId = Company,
            PredecessorPartyId = row.PartyId, PredecessorAccountId = row.CompanyAccountId, SuccessorPartyId = successor,
            SuccessorAccountId = account, OwnerProofJson = JsonSerializer.Serialize(owner, json),
            CurrenciesJson = JsonSerializer.Serialize(currencies, json), AssignmentSnapshotJson = JsonSerializer.Serialize(sources, json),
            SnapshotVersion = FinancePartyBalanceTransferPolicy.SnapshotVersion(owner, currencies, sources),
            EvidenceJson = JsonSerializer.Serialize(new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(),1,new string('b',64)), json),
            OccurredOn = new(2026,11,10), Reason = "SENTETIK", RecordedBy = "SENTETIK", RecordedAtUtc = CreatedAtUtc.AddYears(5) });
        static PartyLedgerBalanceSide PaymentSide(FinanceOpenItemRow item) => item.Direction == FinanceOpenItemDirectionCodes.Payable
            ? PartyLedgerBalanceSide.Credit : PartyLedgerBalanceSide.Debit;
    }
}
