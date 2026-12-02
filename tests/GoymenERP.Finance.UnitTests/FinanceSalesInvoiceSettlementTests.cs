using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceSalesInvoiceSettlementTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Invoice = Guid.NewGuid();
    private static readonly Guid Batch = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Currency = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    [Fact]
    public void Every_installment_is_required_and_shared_invoice_scope_is_preserved()
    {
        var proof = Proof("0", "10");
        var open = Project(proof);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, open.Status);
        Assert.Equal(Batch, open.ScopeId);
        Assert.Equal("invoice:v4", open.SourceVersion);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(Proof("0", "0")).Status);
        // No order ID or order-specific portion is accepted by the owner port.
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown,
            Project(proof with { Items = [proof.Items[0]] }).Status);
    }

    [Theory]
    [InlineData("missing-admission")]
    [InlineData("cancelled")]
    [InlineData("cancellation-receipt")]
    [InlineData("missing-event")]
    [InlineData("unrecorded")]
    [InlineData("released")]
    [InlineData("reversed")]
    [InlineData("wrong-company")]
    [InlineData("wrong-version")]
    [InlineData("projection-only")]
    [InlineData("bad-receipt")]
    [InlineData("unknown-kind")]
    [InlineData("wrong-source-party")]
    [InlineData("wrong-source-account")]
    [InlineData("overallocated-other-invoice")]
    [InlineData("missing-source-state")]
    public void Ambiguous_or_invalid_owner_evidence_never_settles(string fault)
    {
        var proof = Proof("0");
        switch (fault)
        {
            case "missing-admission": proof = proof with { Admissions = [] }; break;
            case "cancelled": proof.Items[0].Status = FinanceOpenItemStatuses.Cancelled; break;
            case "cancellation-receipt": proof = proof with { Cancellations = [new() { InvoiceId = Invoice }] }; break;
            case "missing-event": proof = proof with { Events = [] }; break;
            case "unrecorded": proof.Sources[0].Stage = ReceiptStages.Draft; break;
            case "released": proof.Allocations[0].Status = FinanceAllocationStatuses.Released; break;
            case "reversed": proof = proof with { Reversals = [new() { OriginalSourceId = proof.Sources[0].Id,
                CompanyId = Company, Status = ReversalProposalStatuses.Approved }] }; break;
            case "wrong-company": proof.Items[0].CompanyId = Guid.NewGuid(); break;
            case "wrong-version": proof.Items[0].SourceVersion = "invoice:v5"; break;
            case "projection-only": proof = proof with { Allocations = [] }; break;
            case "bad-receipt": proof.Admissions[0].ResultJson = "{}"; break;
            case "unknown-kind": proof.Items[0].SourceKind = "unrecognized.v1"; break;
            case "wrong-source-party": proof.Sources[0].PartyId = Guid.NewGuid(); proof.Events[0].PartyId = proof.Sources[0].PartyId; break;
            case "wrong-source-account": proof.Sources[0].CompanyAccountId = Guid.NewGuid(); proof.Events[0].CompanyAccountId = proof.Sources[0].CompanyAccountId; break;
            case "overallocated-other-invoice": proof = proof with { Allocations = [.. proof.Allocations,
                new() { Id = Guid.NewGuid(), CompanyId = Company, SourceId = proof.Sources[0].Id, OpenItemId = Guid.NewGuid(),
                    CurrencyId = Currency, AmountText = "1", Status = FinanceAllocationStatuses.Active, Version = 1 }] }; break;
            case "missing-source-state": proof = proof with { States = [] }; break;
        }
        var result = Project(proof);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, result.Status);
        Assert.Null(result.ScopeId);
    }

    [Fact]
    public void Explicit_existing_balance_transfer_resolves_both_captured_beneficiaries()
    {
        var proof = Proof("0");
        var priorParty = Guid.NewGuid();
        var priorAccount = Guid.NewGuid();
        proof.Sources[0].PartyId = priorParty;
        proof.Sources[0].CompanyAccountId = priorAccount;
        proof.Events[0].PartyId = priorParty;
        proof.Events[0].CompanyAccountId = priorAccount;
        proof.Allocations[0].AllocationPartyId = Party;
        proof.Allocations[0].AllocationAccountId = Account;
        var assignment = new FinancePartyBalanceAssignmentRow
        {
            CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.Receipt, SourceId = proof.Sources[0].Id,
            OriginalPartyId = priorParty, OriginalAccountId = priorAccount, CurrentPartyId = Party, CurrentAccountId = Account,
            CurrencyId = Currency, AvailableAmountText = "0", LastTransferId = Guid.NewGuid(), Version = 2,
        };
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled,
            Project(proof with { Assignments = [assignment] }).Status);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(proof).Status);
    }

    [Fact]
    public void Future_unrecorded_collection_remains_open_and_no_bank_match_is_required_for_recorded_collection()
    {
        var planned = Proof("10");
        planned.Items[0].DueOn = new DateOnly(2027, 6, 1);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, Project(planned).Status);
        var recorded = Proof("0"); // No statement, statement line or match exists in the evidence model.
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(recorded).Status);
    }

    [Fact]
    public void Existing_return_credit_is_verified_and_orphan_reduction_fails_closed()
    {
        var proof = Proof("0");
        var id = Guid.NewGuid();
        var item = proof.Items[0];
        var credit = new FinanceCustomerReturnCreditRow
        {
            Id = id, CompanyId = Company, SourceKind = FinanceCustomerReturnCreditRules.SourceKind,
            OriginalInvoiceId = Invoice, OriginalInvoiceVersion = item.SourceVersion,
            PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency,
            AmountText = "10", AppliedAmountText = "10", AdvanceAmountText = "0",
            ResultJson = JsonSerializer.Serialize(new FinanceInvoiceAcceptanceResultV2(CommandOutcome.Succeeded,
                id, [new(item.Id, "10")], "0", false, "SENTETIK", []), Json),
        };
        proof = proof with { Allocations = [], Sources = [], Events = [], Credits = [credit],
            Reductions = [new() { CompanyId = Company, CreditId = id, OpenItemId = item.Id, ReducedAmountText = "10" }] };
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(proof).Status);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown,
            Project(proof with { Credits = [] }).Status);
    }

    [Fact]
    public async Task Server_actor_company_and_required_consumer_fence_fail_before_database_access()
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().Options, company);
        var reader = new FinanceSalesInvoiceSettlementReaderV1(db, company, new User());
        var context = new FinanceContext(Company, "SENTETIK", "SENTETIK-correlation", null);
        var fences = 0;
        Task Reject(CancellationToken _) { fences++; throw new UnauthorizedAccessException(); }
        Assert.Equal(ReadOutcome.Denied, (await reader.ReadAsync(context with { ActorId = "other" }, [Invoice], Reject)).Outcome);
        Assert.Equal(ReadOutcome.Denied, (await reader.ReadAsync(context with { CompanyId = Guid.NewGuid() }, [Invoice], Reject)).Outcome);
        Assert.Equal(0, fences);
        Assert.Equal(ReadOutcome.Unavailable, (await reader.ReadAsync(context, [Invoice], Reject)).Outcome);
        Assert.Equal(1, fences);
        Assert.Equal(ReadOutcome.Unavailable, (await reader.ReadAsync(context, [Invoice], null!)).Outcome);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(context, [Invoice], Reject, cancelled.Token));
    }

    [Fact]
    public void Public_response_contains_scope_and_state_without_amount_or_currency_fields()
    {
        var response = new FinanceSalesInvoiceSettlementBatchV1(Company, [Project(Proof("0"))]);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(response, Json));
        var row = document.RootElement.GetProperty("invoices")[0];
        Assert.Equal(new[] { "invoiceId", "status", "scopeId", "sourceVersion" },
            row.EnumerateObject().Select(x => x.Name));
    }

    [Theory]
    [InlineData(CustomerInstrumentKind.Cheque)]
    [InlineData(CustomerInstrumentKind.PromissoryNote)]
    public void Native_collected_instrument_and_its_bank_claim_settle_the_allocated_invoice(CustomerInstrumentKind kind)
    {
        var proof = CollectedInstrument(kind);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(proof).Status);
        // Collection uses the profile current on collection day, not necessarily the earlier portfolio profile.
        proof.Instruments![0].ProfileVersion = "earlier-profile";
        proof.InstrumentMovements![0].FromStatus = (int)CustomerInstrumentStatus.AtBankForCollection;
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(proof).Status);
    }

    [Theory]
    [InlineData("instrument")]
    [InlineData("movement")]
    [InlineData("claim")]
    [InlineData("duplicate-instrument")]
    [InlineData("duplicate-movement")]
    [InlineData("duplicate-claim")]
    [InlineData("company")]
    [InlineData("portfolio")]
    [InlineData("instrument-kind")]
    [InlineData("amount")]
    [InlineData("currency")]
    [InlineData("bank")]
    [InlineData("date")]
    [InlineData("actor")]
    [InlineData("version")]
    [InlineData("from-status")]
    [InlineData("source")]
    [InlineData("event-date")]
    [InlineData("event-profile")]
    [InlineData("claim-company")]
    [InlineData("claim-kind")]
    [InlineData("claim-direction")]
    [InlineData("claim-bank")]
    [InlineData("claim-amount")]
    [InlineData("claim-currency")]
    [InlineData("claim-date")]
    [InlineData("claim-evidence")]
    [InlineData("claim-identity")]
    public void Kind_three_without_matching_native_collection_evidence_remains_unknown(string fault)
    {
        var proof = CollectedInstrument(CustomerInstrumentKind.Cheque);
        var instrument = proof.Instruments![0];
        var movement = proof.InstrumentMovements![0];
        var claim = proof.BankClaims![0];
        switch (fault)
        {
            case "instrument": proof = proof with { Instruments = [] }; break;
            case "movement": proof = proof with { InstrumentMovements = [] }; break;
            case "claim": proof = proof with { BankClaims = [] }; break;
            case "duplicate-instrument": proof = proof with { Instruments = [instrument, instrument] }; break;
            case "duplicate-movement": proof = proof with { InstrumentMovements = [movement, movement] }; break;
            case "duplicate-claim": proof = proof with { BankClaims = [claim, claim] }; break;
            case "company": instrument.CompanyId = Guid.NewGuid(); break;
            case "portfolio": instrument.Status = (int)CustomerInstrumentStatus.InPortfolio; break;
            case "instrument-kind": instrument.Kind = 99; break;
            case "amount": instrument.AmountText = "11"; break;
            case "currency": instrument.CurrencyId = Guid.NewGuid(); break;
            case "bank": instrument.TreasuryAccountId = Guid.NewGuid(); break;
            case "date": instrument.StatusChangedOn = instrument.StatusChangedOn.AddDays(1); break;
            case "actor": movement.RecordedBy = "other"; break;
            case "version": movement.Version++; break;
            case "from-status": movement.FromStatus = (int)CustomerInstrumentStatus.Bounced; break;
            case "source": movement.CollectionSourceId = Guid.NewGuid(); break;
            case "event-date": proof.Events[0].OccurredOn = default; break;
            case "event-profile": proof.Events[0].ProfileVersion = "other"; break;
            case "claim-company": claim.CompanyId = Guid.NewGuid(); break;
            case "claim-kind": claim.SourceKind = (int)FinanceBankSourceV1.Receipt; break;
            case "claim-direction": claim.Direction = (int)FinanceBankDirectionV1.Outgoing; break;
            case "claim-bank": claim.BankAccountId = Guid.NewGuid(); break;
            case "claim-amount": claim.AmountText = "11"; break;
            case "claim-currency": claim.CurrencyId = Guid.NewGuid(); break;
            case "claim-date": claim.TransactionOn = claim.TransactionOn.AddDays(1); break;
            case "claim-evidence": claim.EvidenceId = Guid.Empty; break;
            case "claim-identity": claim.IdentityHash = "unverified"; break;
        }
        var result = Project(proof);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, result.Status);
        Assert.Null(result.ScopeId);
    }

    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot CollectedInstrument(CustomerInstrumentKind kind)
    {
        var proof = Proof("0");
        var source = proof.Sources[0];
        var money = proof.Events[0];
        var bank = Guid.NewGuid();
        source.TreasuryAccountId = money.TreasuryAccountId = bank;
        source.OccurredOn = money.OccurredOn = new(2026, 11, 27);
        source.ProfileId = money.ProfileId = "SENTETIK-profile";
        source.ProfileVersion = money.ProfileVersion = "v2";
        money.Kind = MoneyEventKinds.CustomerInstrumentCollected;
        money.CorrelationId = "SENTETIK-collect";
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = (int)kind,
            Status = (int)CustomerInstrumentStatus.Collected, PartyId = Party, CompanyAccountId = Account,
            CurrencyId = Currency, AmountText = "10", TreasuryAccountId = bank, CollectionSourceId = source.Id,
            StatusChangedOn = source.OccurredOn, UpdatedAtUtc = Now, UpdatedBy = "SENTETIK",
        };
        return proof with
        {
            Instruments = [instrument],
            InstrumentMovements = [new() { Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id,
                Version = 2, FromStatus = (int)CustomerInstrumentStatus.InPortfolio,
                ToStatus = (int)CustomerInstrumentStatus.Collected, CollectionSourceId = source.Id,
                TreasuryAccountId = bank, OccurredOn = source.OccurredOn, RecordedAtUtc = Now,
                RecordedBy = "SENTETIK", CorrelationId = money.CorrelationId }],
            BankClaims = [new() { CompanyId = Company, BankAccountId = bank, SourceId = instrument.Id,
                SourceKind = (int)FinanceBankSourceV1.InstrumentCollection, CurrencyId = Currency, AmountText = "10",
                TransactionOn = source.OccurredOn, Direction = (int)FinanceBankDirectionV1.Incoming,
                IdentityHash = new string('A', 64), EvidenceId = Guid.NewGuid(), EvidenceVersion = "v1" }],
        };
    }

    private static FinanceSalesInvoiceSettlementV1 Project(FinanceSalesInvoiceSettlementReaderV1.Snapshot proof) =>
        FinanceSalesInvoiceSettlementReaderV1.Project(Company, Invoice, proof);

    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot Proof(params string[] outstanding)
    {
        var items = outstanding.Select(value => new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = Invoice, SourceLineId = Guid.NewGuid(),
            SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            Direction = FinanceOpenItemDirectionCodes.Receivable, SourceBatchId = Batch,
            SourceVersion = "invoice:v4", SourceBatchVersion = "invoice:v4", SourceBatchChecksum = new string('a', 64),
            PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency, OriginalAmountText = "10",
            OutstandingAmountText = value, Status = value == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open,
            Version = 2,
        }).ToArray();
        var sources = items.Where(x => x.Status == FinanceOpenItemStatuses.Closed).Select(_ => new ReceiptDraftRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PartyId = Party, CompanyAccountId = Account,
            CurrencyId = Currency, AmountText = "10", Stage = ReceiptStages.Recorded, RecordedAtUtc = Now, RecordedBy = "SENTETIK",
        }).ToArray();
        var closed = items.Where(x => x.Status == FinanceOpenItemStatuses.Closed).ToArray();
        var allocations = sources.Select((source, index) => new FinanceAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = source.Id, OpenItemId = closed[index].Id,
            CurrencyId = Currency, AmountText = "10", Status = FinanceAllocationStatuses.Active, Version = 1,
        }).ToArray();
        var events = sources.Select(source => new MoneyEventRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceId = source.Id, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
            PartyId = Party, CompanyAccountId = Account, CurrencyId = Currency, AmountText = "10", RecordedAtUtc = Now, RecordedBy = "SENTETIK",
        }).ToArray();
        var admission = new FinanceOpenItemSourceBatchRow
        {
            Id = Batch, CompanyId = Company, SourceKind = items[0].SourceKind, SourceVersion = "invoice:v4",
            SourceChecksum = new string('a', 64), PayloadHash = new string('a', 64),
            ResultJson = JsonSerializer.Serialize(new FinanceOpenItemAdmissionResult(CommandOutcome.Succeeded,
                items.Select(x => x.Id).ToArray(), false, "SENTETIK", []), Json),
        };
        var states = sources.Select(source => new FinanceSourceAllocationStateRow
        {
            CompanyId = Company, SourceId = source.Id, CurrencyId = Currency, OriginalAmountText = "10",
            UnallocatedAmountText = "0", Version = 1,
        }).ToArray();
        return new(items, [admission], allocations, sources, events, [], [], [], [], states, []);
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
