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
}
