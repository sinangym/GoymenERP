using System.Text.Json;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D276 through the real portfolio, party ledger and allocation service, in memory: the endorsement
/// settlement needs the document that verifies the endorsee's collection (single and bulk), the same document never verifies
/// a second instrument, and the revoked settlement re-opens both party sides, reverses NOTHING already used, removes the
/// unused right and opens one Finance review in its own save. SENTETIK / NOT_ENV; the SQL evidence is
/// <c>FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests</c> (SettlementEvidence partial).
/// </summary>
public sealed partial class CustomerInstrumentServiceTests
{
    private static readonly DateOnly SettledOn = new(2026, 10, 15);
    private static readonly DateOnly RevokedOn = new(2026, 10, 20);

    private static CustomerInstrumentSettlementEvidence Evidence(string reference,
        CustomerInstrumentSettlementEvidenceKind kind = CustomerInstrumentSettlementEvidenceKind.BankStatementLine) =>
        new(kind, reference, SettledOn);

    private static CustomerInstrumentStatusChangeRequest Settle(Guid id, string version,
        CustomerInstrumentSettlementEvidence? evidence) =>
        new(id, version, CustomerInstrumentTransition.SettleEndorsement, SettledOn, null, null, evidence);

    private static CustomerInstrumentStatusChangeRequest Revoke(Guid id, string version, string? reason) =>
        new(id, version, CustomerInstrumentTransition.RevokeEndorsementSettlement, RevokedOn, null, reason);

    [Fact]
    public async Task A_settlement_without_a_valid_document_is_refused_single_and_bulk_and_writes_nothing()
    {
        await using var run = new Run();
        var instrument = await EndorsedAsync(run, Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            async Task<CustomerInstrumentCommandResult> Try(string key, CustomerInstrumentStatusChangeRequest request) =>
                await clerk.Service.ChangeStatusAsync(clerk.Context, Key(key), request, CancellationToken.None);

            var missing = await Try("none", Settle(instrument.Id, "2", null));
            Assert.Equal((CommandOutcome.ValidationFailed, "evidence", CustomerInstrumentSettlementEvidenceRules.Required),
                (missing.Outcome, missing.Issues.Single().Field, missing.Issues.Single().Code));
            var after = await Try("after", Settle(instrument.Id, "2", Evidence("X-1") with { DocumentOn = SettledOn.AddDays(1) }));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.DocumentAfterSettlement, after.Issues.Single().Code);
            var before = await Try("before", Settle(instrument.Id, "2", Evidence("X-1") with { DocumentOn = new DateOnly(2026, 9, 25) }));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.DocumentBeforeEndorsement, before.Issues.Single().Code);
            var other = await Try("other", Settle(instrument.Id, "2",
                Evidence("X-1", CustomerInstrumentSettlementEvidenceKind.Other)));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.DescriptionRequired, other.Issues.Single().Code);
            var blank = await Try("blank", Settle(instrument.Id, "2", Evidence("   ")));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.ReferenceRequired, blank.Issues.Single().Code);
            var tooLong = await Try("long", Settle(instrument.Id, "2", Evidence(new string('A', 129))));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.ReferenceTooLong, tooLong.Issues.Single().Code);
            // Evidence on any other step is refused.
            var onDishonour = await Try("dishonour", new CustomerInstrumentStatusChangeRequest(instrument.Id, "2",
                CustomerInstrumentTransition.Dishonour, RevokedOn, null, null, Evidence("X-1")));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.NotApplicable, onDishonour.Issues.Single().Code);

            var bulk = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"),
                new CustomerInstrumentBulkSettleRequest(SettledOn, [new(instrument.Id, "2")], null), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CommandOutcome.ValidationFailed, CustomerInstrumentSettlementEvidenceRules.Required),
                (bulk.Outcome, bulk.Items.Single().Outcome, bulk.Items.Single().Issues.Single().Code));
        }

        await using var db = run.Context(Company);
        Assert.Equal((int)CustomerInstrumentStatus.Endorsed, (await db.CustomerInstruments.SingleAsync()).Status);
        Assert.Equal(0, await db.CustomerInstrumentMovements.CountAsync(row => row.EvidenceReferenceKey != null));
    }

    [Fact]
    public async Task A_verified_settlement_stores_its_document_once_and_the_same_document_never_verifies_another_instrument()
    {
        await using var run = new Run();
        var first = await EndorsedAsync(run, Receive());
        var second = await EndorsedAsync(run, Receive() with { SerialNumber = "SENTETIK-CEK-0002" });
        var third = await EndorsedAsync(run, Receive() with { SerialNumber = "SENTETIK-CEK-0003" });
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var settle = Settle(first.Id, "2", Evidence(" dk-12  /  2026 "));
            var settled = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle-1"), settle, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.EndorsementSettled),
                (settled.Outcome, settled.Resource!.Status));
            // The same key and request replays (no second check of the document against itself).
            var replay = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle-1"), settle, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true), (replay.Outcome, replay.IsReplay));

            // The same document (case and whitespace aside) for another instrument: 409, not recorded, nothing written.
            var reused = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle-2"),
                Settle(second.Id, "2", Evidence("DK-12 / 2026")), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, "evidence.reference", CustomerInstrumentSettlementEvidenceRules.Reused),
                (reused.Outcome, reused.Issues.Single().Field, reused.Issues.Single().Code));
            // In the bulk list too, as that item's own refusal.
            var bulk = await clerk.Service.SettleEndorsementsAsync(clerk.Context, Key("bulk"),
                new CustomerInstrumentBulkSettleRequest(SettledOn, [new(second.Id, "2", Evidence("dk-12 / 2026")),
                    new(third.Id, "2", Evidence("DK-13"))], null), CancellationToken.None);
            Assert.Equal([CommandOutcome.VersionConflict, CommandOutcome.Succeeded], bulk.Items.Select(item => item.Outcome));
            Assert.Equal(CustomerInstrumentSettlementEvidenceRules.Reused, bulk.Items[0].Issues.Single().Code);
            // The same reference as ANOTHER kind of document is another document.
            var otherKind = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle-2b"),
                Settle(second.Id, "2", Evidence("DK-12 / 2026", CustomerInstrumentSettlementEvidenceKind.EndorseeWrittenConfirmation)),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, otherKind.Outcome);

            var detail = (await clerk.Service.DetailAuthorizedAsync(clerk.Context, first.Id, CancellationToken.None)).Resource!;
            Assert.Equal(new CustomerInstrumentSettlementEvidence(CustomerInstrumentSettlementEvidenceKind.BankStatementLine,
                "dk-12  /  2026", SettledOn), detail.Movements.Single(step => step.ToStatus == CustomerInstrumentStatus.EndorsementSettled).Evidence);
            Assert.All(detail.Movements.Where(step => step.ToStatus != CustomerInstrumentStatus.EndorsementSettled),
                step => Assert.Null(step.Evidence));
            Assert.Equal([CustomerInstrumentAction.RevokeEndorsementSettlement], detail.AvailableActions);
        }

        await using var db = run.Context(Company);
        Assert.Equal(["1:DK-12 / 2026", "2:DK-12 / 2026", "2:DK-13"], (await db.CustomerInstrumentMovements
            .Where(row => row.EvidenceReferenceKey != null).Select(row => row.EvidenceReferenceKey!).ToListAsync()).Order());
        Assert.Contains(await db.Set<AuditEvent>().ToListAsync(), audit => audit.EventType == "finance.customer-instrument.status-changed.v1"
            && audit.Reason.StartsWith("Ciro tahsili belgeyle teyit edildi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_revoked_settlement_reopens_both_sides_keeps_the_used_part_and_opens_one_review()
    {
        await using var run = new Run();
        var item = await SeedItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, Account, Currency, "30000.00");
        var instrument = await EndorsedAsync(run, Receive() with { Money = new MoneyText("100000.00", Currency) });
        await using (var allocator = run.EndorsementAllocations("allocator"))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await allocator.Service.CreateAsync(allocator.Context, Key("allocate"),
                Allocate(instrument.Id, item, "1", "30000.00"), CancellationToken.None)).Outcome);
        }

        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle"),
                Settle(instrument.Id, "2", Evidence("SENTETIK-EKSTRE-1")), CancellationToken.None)).Outcome);
            // Only from a settlement: never from Endorsed, and the reason is required.
            var noReason = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke-no-reason"),
                Revoke(instrument.Id, "3", null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "note", CustomerInstrumentSettlementEvidenceRules.RevokeReasonRequired),
                (noReason.Outcome, noReason.Issues.Single().Field, noReason.Issues.Single().Code));
        }

        var closed = await run.Instruments("clerk", Company, period: new ClosedPeriod()).UseAsync(scope =>
            scope.Service.ChangeStatusAsync(scope.Context, Key("revoke-closed"), Revoke(instrument.Id, "3", "SENTETIK karşılıksız"),
                CancellationToken.None));
        Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode), (closed.Outcome, closed.Issues.Single().Code));

        long stateBefore;
        await using (var before = run.Context(Company))
        {
            stateBefore = (await before.CustomerInstrumentAllocationStates.SingleAsync()).Version;
        }

        CustomerInstrumentCommandResult revoked;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            revoked = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke"),
                Revoke(instrument.Id, "3", "SENTETIK banka karşılıksız bildirdi"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Bounced, "4"),
                (revoked.Outcome, revoked.Resource!.Status, revoked.Resource.Version));
            var replay = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke"),
                Revoke(instrument.Id, "3", "SENTETIK banka karşılıksız bildirdi"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true), (replay.Outcome, replay.IsReplay));
            var again = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke-again"),
                Revoke(instrument.Id, "4", "SENTETIK ikinci"), CancellationToken.None);
            Assert.Equal(CustomerInstrumentRules.TransitionNotAllowed, again.Issues.Single().Code);
        }

        // Both party sides re-open (the endorsed dishonour's rows); nothing used is reversed: the allocation stays active and
        // the invoice item stays closed by it.
        var customer = await LedgerAsync(run, Party, Account);
        Assert.Equal([PartyLedgerEntryKind.CustomerInstrumentEndorsement, PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal],
            customer.Entries.Where(entry => entry.Kind is PartyLedgerEntryKind.CustomerInstrumentEndorsement
                or PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal).Select(entry => entry.Kind));
        var supplier = await LedgerAsync(run, SupplierParty, SupplierAccount);
        Assert.Equal([PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal],
            supplier.Entries.Select(entry => entry.Kind));

        await using var db = run.Context(Company);
        var allocation = await db.CustomerInstrumentAllocations.SingleAsync();
        Assert.Equal((FinanceAllocationStatuses.Active, "30000.00"), (allocation.Status, allocation.AmountText));
        Assert.Equal(FinanceOpenItemStatuses.Closed, (await db.OpenItems.SingleAsync(row => row.Id == item)).Status);
        // The state (the allocations' race fence) was touched once by the revocation; nothing released.
        var state = await db.CustomerInstrumentAllocationStates.SingleAsync();
        Assert.Equal(("70000.00", stateBefore + 1), (state.UnallocatedAmountText, state.Version));

        var review = await db.CustomerInstrumentSettlementReviews.SingleAsync();
        Assert.Equal((instrument.Id, 4L, "30000", "70000", "SENTETIK banka karşılıksız bildirdi", RevokedOn,
                (int)CustomerInstrumentSettlementReviewStatus.Open, "clerk"),
            (review.InstrumentId, review.InstrumentVersion, review.UsedAmountText, review.UnusedAmountText, review.Reason,
                review.RevokedOn, review.Status, review.RecordedBy));

        // The revocation step names the endorsee and carries the endorsement's frozen purpose and advance part (FNS-D166),
        // and the party movement event publishes them.
        var step = await db.CustomerInstrumentMovements.SingleAsync(row => row.Version == 4);
        var endorsement = await db.CustomerInstrumentMovements.SingleAsync(row => row.ToStatus == (int)CustomerInstrumentStatus.Endorsed);
        Assert.Equal(((int?)CustomerInstrumentStatus.EndorsementSettled, (Guid?)SupplierParty, endorsement.Purpose, endorsement.AdvanceAmountText),
            (step.FromStatus, step.EndorseePartyId, step.Purpose, step.AdvanceAmountText));
        Assert.NotNull(step.Purpose);
        var published = await db.OutboxMessages.SingleAsync(row => row.AggregateId == instrument.Id && row.AggregateVersion == 4);
        var payload = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(published.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.NotNull(payload.Purpose);
        Assert.Equal(("EndorsementSettled", "Bounced"), (payload.Instrument!.FromStatus, payload.Instrument.ToStatus));

        var audits = await db.Set<AuditEvent>().ToListAsync();
        Assert.Contains(audits, audit => audit.EventType == "finance.customer-instrument.settlement-review.opened.v1"
            && audit.EntityId == review.Id.ToString("D"));
        Assert.Contains(audits, audit => audit.EventType == "finance.customer-instrument.status-changed.v1"
            && audit.Operation == nameof(CustomerInstrumentTransition.RevokeEndorsementSettlement));
        Assert.Empty(await db.MoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task A_settlement_recorded_without_a_document_is_not_verified_and_its_revocation_removes_no_right()
    {
        await using var run = new Run();
        var instrument = await EndorsedAsync(run, Receive());
        // A settlement before this slice (or an opening one): the step without evidence.
        await using (var seed = run.Context(Company))
        {
            var row = await seed.CustomerInstruments.SingleAsync();
            row.Status = (int)CustomerInstrumentStatus.EndorsementSettled;
            row.Version = 3;
            row.StatusChangedOn = SettledOn;
            seed.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = row.Id, Version = 3,
                FromStatus = (int)CustomerInstrumentStatus.Endorsed, ToStatus = (int)CustomerInstrumentStatus.EndorsementSettled,
                OccurredOn = SettledOn, RecordedBy = "SENTETIK-eski", RecordedAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = "SENTETIK-eski",
            });
            await seed.SaveChangesAsync();
            Assert.False(await FinanceEndorsementRevocation.IsVerifiedAsync(seed, row.Id, CancellationToken.None));
        }

        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke"),
                Revoke(instrument.Id, "3", "SENTETIK karşılıksız"), CancellationToken.None)).Outcome);
        }

        await using var db = run.Context(Company);
        var review = await db.CustomerInstrumentSettlementReviews.SingleAsync();
        Assert.Equal(("0", "0"), (review.UsedAmountText, review.UnusedAmountText));
    }

    [Fact]
    public async Task The_review_list_is_company_scoped_and_shows_amounts_only_with_the_amount_grant()
    {
        await using var run = new Run();
        var instrument = await EndorsedAsync(run, Receive());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("settle"),
                Settle(instrument.Id, "2", Evidence("SENTETIK-EKSTRE-1")), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("revoke"),
                Revoke(instrument.Id, "3", "SENTETIK karşılıksız"), CancellationToken.None)).Outcome);
        }

        async Task<ReadResult<CustomerInstrumentSettlementReviewPage>> ListAsync(Guid company, IFinancePermissionPort permissions)
        {
            await using var db = run.Context(company);
            var companyContext = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
            companyContext.Set(company);
            return await new CustomerInstrumentSettlementReviewService(db, companyContext, new User("reader", company), permissions)
                .ListAuthorizedAsync(new FinanceContext(company, "reader", "reviews", null), CancellationToken.None);
        }

        var page = await ListAsync(Company, new AllowAll());
        var view = Assert.Single(page.Resource!.Items);
        Assert.Equal((instrument.Id, "SENTETIK-CEK-0001", "1000.00", "0", "1000", CustomerInstrumentSettlementReviewStatus.Open),
            (view.InstrumentId, view.SerialNumber, view.FaceAmount.Money!.Amount, view.UsedAmount.Money!.Amount,
                view.UnusedAmount.Money!.Amount, view.Status));
        var redacted = await ListAsync(Company, new DenyAmount());
        Assert.All([redacted.Resource!.Items.Single().FaceAmount, redacted.Resource.Items.Single().UsedAmount,
            redacted.Resource.Items.Single().UnusedAmount], amount => Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null),
            (amount.Disclosure, amount.Money)));
        Assert.Empty((await ListAsync(OtherCompany, new AllowAll())).Resource!.Items);
        Assert.Equal(ReadOutcome.Denied, (await ListAsync(Company, new DenyAll())).Outcome);
        Assert.Equal(ReadOutcome.Unavailable, (await ListAsync(Company, new UnavailableAll())).Outcome);
    }

    [Theory]
    [InlineData(CustomerInstrumentKind.Cheque, CustomerInstrumentStatus.Bounced)]
    [InlineData(CustomerInstrumentKind.PromissoryNote, CustomerInstrumentStatus.Protested)]
    public void The_revocation_is_the_kinds_own_dishonour_from_a_settlement_only_and_a_party_step(CustomerInstrumentKind kind,
        CustomerInstrumentStatus dishonoured)
    {
        Assert.Equal(dishonoured, CustomerInstrumentRules.Target(kind, CustomerInstrumentStatus.EndorsementSettled,
            CustomerInstrumentTransition.RevokeEndorsementSettlement));
        Assert.Null(CustomerInstrumentRules.Target(kind, CustomerInstrumentStatus.Endorsed,
            CustomerInstrumentTransition.RevokeEndorsementSettlement));
        Assert.True(CustomerInstrumentRules.IsEndorsementPartyStep(CustomerInstrumentStatus.EndorsementSettled, dishonoured));
        Assert.True(CustomerInstrumentRules.IsSettlementRevocation(CustomerInstrumentStatus.EndorsementSettled, dishonoured));
        Assert.False(CustomerInstrumentRules.IsSettlementRevocation(CustomerInstrumentStatus.Endorsed, dishonoured));
        Assert.False(CustomerInstrumentRules.IsEndorsementPartyStep(CustomerInstrumentStatus.Endorsed,
            CustomerInstrumentStatus.EndorsementSettled));
        Assert.Equal([CustomerInstrumentAction.RevokeEndorsementSettlement],
            CustomerInstrumentRules.StateActions(kind, CustomerInstrumentStatus.EndorsementSettled));
    }

    [Fact]
    public void An_evidence_kind_outside_the_closed_list_is_refused() =>
        Assert.Equal(CustomerInstrumentSettlementEvidenceRules.KindInvalid, CustomerInstrumentSettlementEvidenceRules.Validate(
            new((CustomerInstrumentSettlementEvidenceKind)9, "X-1", SettledOn), SettledOn.AddDays(-10), SettledOn).Single().Code);

    [Theory]
    [InlineData(CustomerInstrumentSettlementEvidenceKind.BankStatementLine, " dk-12  /\t2026 ", "2:DK-12 / 2026")]
    [InlineData(CustomerInstrumentSettlementEvidenceKind.EndorseeWrittenConfirmation, "yazı-7", "1:YAZI-7")]
    [InlineData(CustomerInstrumentSettlementEvidenceKind.Other, "A", "3:A")]
    public void The_reuse_key_is_the_kind_and_the_trimmed_collapsed_upper_case_reference(
        CustomerInstrumentSettlementEvidenceKind kind, string reference, string expected) =>
        Assert.Equal(expected, CustomerInstrumentSettlementEvidenceRules.ReferenceKey(kind, reference));
}
