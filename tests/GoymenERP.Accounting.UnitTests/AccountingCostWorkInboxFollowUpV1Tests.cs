using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the remaining Accounting Onaylarim sources (inventory cost kinds,
/// manufacturing cost difference, inventory cost cancellation, invoice line COGS correction, posting account mapping,
/// approved source catalog, fiscal correction) as Work's follow-up cycle reads them, on SYNTHETIC rows: the same items as the
/// screen list, only under the resolved company, and each owner's decision at its own stored time.
/// </summary>
public sealed class AccountingCostWorkInboxFollowUpV1Tests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Every_remaining_accounting_onaylarim_source_is_a_follow_up_source()
    {
        foreach (var type in new[]
        {
            typeof(AccountingInvoicedShipmentCostWorkInboxSourceV1), typeof(AccountingPurchaseCostDifferenceWorkInboxSourceV1),
            typeof(AccountingManufacturingCostDifferenceWorkInboxSourceV1), typeof(AccountingInventoryCostCancellationWorkInboxSourceV1),
            typeof(AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1), typeof(AccountingPostingAccountMappingWorkInboxSourceV1),
            typeof(AccountingApprovedSourceCatalogWorkInboxSourceV1), typeof(AccountingFiscalCorrectionWorkInboxSourceV1),
        })
            Assert.True(typeof(IWorkInboxFollowUpSourceV1).IsAssignableFrom(type), type.Name);
    }

    // ---- Inventory cost (invoiced shipment, purchase cost difference) ----

    [Fact]
    public async Task Inventory_cost_follow_up_equals_the_screen_list_for_both_kinds_and_is_company_bound()
    {
        await using var kit = new Kit();
        var shipment = CostSource(1);
        var purchase = CostSource(2);
        var older = CostVersions(shipment, Kit.Start, "-12.3400", "SENTETIK-FTR-1");
        var newer = CostVersions(shipment, Kit.Start.AddHours(1), "5", null);
        var bought = CostVersions(purchase, Kit.Start.AddMinutes(-5), "7", null);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.InventoryCostSources.AddRange(shipment, purchase);
            db.InventoryCostProposals.AddRange(older.Concat(newer).Concat(bought));
        });
        var purchases = With(kit, (db, fence) => new AccountingPurchaseCostDifferenceWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));
        var shipments = With(kit, (db, fence) => new AccountingInvoicedShipmentCostWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));

        var followUp = await shipments.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await shipments.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([older[1].Id, newer[1].Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal("SENTETIK-FTR-1", followUp.Items![0].DocumentLabel);
        var bought1 = await purchases.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await purchases.ListPendingAsync(Kit.Context(), 10, default), bought1);
        Assert.Equal([bought[1].Id], bought1.Items!.Select(item => item.ItemId));
        // A proposal of the other kind is never this kind's decision.
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await purchases.ReadDecisionAsync(Kit.Company, older[1].Id, older[1].RecordedAtUtc, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, shipments, older[1].Id, older[1].RecordedAtUtc);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("posted")]
    [InlineData("rounded-no-cost")]
    [InlineData("re-prepared")]
    [InlineData("stale")]
    [InlineData("invoice-cancelled")]
    [InlineData("posted-without-time")]
    [InlineData("posted-by-preparer")]
    [InlineData("another-cycle")]
    public async Task An_inventory_cost_decision_is_the_next_versions_stored_approval_or_an_end_without_decision(string scenario)
    {
        await using var kit = new Kit();
        var shipment = CostSource(1);
        var versions = CostVersions(shipment, Kit.Start, "5", null).ToList();
        var prepared = versions[1];
        var approvedAt = Kit.Start.AddMinutes(45).ToUniversalTime();
        switch (scenario)
        {
            case "posted" or "posted-without-time" or "posted-by-preparer":
                versions.Add(CostVersion(prepared.Id, shipment, 3, 3, Kit.Maker, prepared.PeriodId, "5",
                    approvedAt.AddSeconds(1), scenario == "posted-by-preparer" ? Kit.Maker : Kit.Caller, Guid.NewGuid(),
                    scenario == "posted-without-time" ? null : approvedAt));
                break;
            case "rounded-no-cost":
                versions.Add(CostVersion(prepared.Id, shipment, 3, 6, Kit.Maker, prepared.PeriodId, "5", approvedAt.AddSeconds(1),
                    Kit.Caller, null, approvedAt));
                break;
            case "re-prepared":
                versions.Add(CostVersion(prepared.Id, shipment, 3, 2, Kit.Caller, Guid.NewGuid(), "6", approvedAt));
                break;
            case "stale":
                versions.Add(CostVersion(prepared.Id, shipment, 3, 7, Kit.Maker, prepared.PeriodId, "5", approvedAt));
                break;
        }

        await kit.SeedAsync(Kit.Company, db =>
        {
            db.InventoryCostSources.Add(shipment);
            db.InventoryCostProposals.AddRange(versions);
            if (scenario == "invoice-cancelled") db.SourceInvoiceCancellations.Add(Cancellation(shipment));
        });
        var source = With(kit, (db, fence) => new AccountingInvoicedShipmentCostWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));
        var asked = scenario == "another-cycle" ? prepared.RecordedAtUtc.AddDays(-1) : prepared.RecordedAtUtc;

        var answer = await source.ReadDecisionAsync(Kit.Company, prepared.Id, asked, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "posted" or "rounded-no-cost" => WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            "re-prepared" or "stale" or "invoice-cancelled" or "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, asked));
    }

    /// <summary>SAT-D544: a purchase difference Inventory took back leaves the queue without a decision; one that stands keeps waiting.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_purchase_difference_taken_back_by_Inventory_ends_without_a_decision(bool takenBack)
    {
        await using var kit = new Kit();
        var purchase = CostSource(2);
        var versions = CostVersions(purchase, Kit.Start, "5", null);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.InventoryCostSources.Add(purchase);
            db.InventoryCostProposals.AddRange(versions);
            db.PurchaseCostReversals.Add(AccountingInventoryCostWorkInboxSourcesV1Tests.Reversal(takenBack ? purchase.EventId : Guid.NewGuid()));
        });
        var source = With(kit, (db, fence) => new AccountingPurchaseCostDifferenceWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));

        var answer = await source.ReadDecisionAsync(Kit.Company, versions[1].Id, versions[1].RecordedAtUtc, default);
        var pending = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        Assert.Equal(takenBack ? WorkInboxDecisionAnswerV1.NoDecisionRecorded() : WorkInboxDecisionAnswerV1.StillPending(), answer);
        Assert.Equal(takenBack ? 0 : 1, pending.Items!.Count);
    }

    [Fact]
    public async Task A_re_prepared_inventory_cost_proposal_answers_each_cycle_by_its_own_recorded_time()
    {
        await using var kit = new Kit();
        var shipment = CostSource(1);
        var versions = CostVersions(shipment, Kit.Start, "5", null).ToList();
        var first = versions[1];
        var second = CostVersion(first.Id, shipment, 3, 2, Kit.Caller, Guid.NewGuid(), "6", Kit.Start.AddHours(2));
        var approvedAt = Kit.Start.AddHours(3).ToUniversalTime();
        versions.AddRange([second, CostVersion(first.Id, shipment, 4, 3, Kit.Caller, second.PeriodId, "6", approvedAt, Kit.Maker,
            Guid.NewGuid(), approvedAt)]);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.InventoryCostSources.Add(shipment);
            db.InventoryCostProposals.AddRange(versions);
        });
        var source = With(kit, (db, fence) => new AccountingInvoicedShipmentCostWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));

        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, first.Id, first.RecordedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, first.Id, second.RecordedAtUtc, default));
    }

    // ---- Manufacturing cost difference ----

    [Fact]
    public async Task Manufacturing_differences_follow_up_equals_the_screen_list_and_reads_the_stored_approval()
    {
        await using var kit = new Kit();
        var waiting = Difference(Kit.Start, 2);
        var newer = Difference(Kit.Start.AddMinutes(5), 2);
        var posted = Difference(Kit.Start.AddDays(-1), 3);
        (posted.ApprovedBy, posted.ApprovedAtUtc, posted.JournalId) = (Kit.Caller, Kit.Start.AddHours(-2).ToUniversalTime(), Guid.NewGuid());
        var postedByPreparer = Difference(Kit.Start.AddDays(-2), 3);
        (postedByPreparer.ApprovedBy, postedByPreparer.ApprovedAtUtc, postedByPreparer.JournalId) =
            (Kit.Maker, Kit.Start.AddHours(-3).ToUniversalTime(), Guid.NewGuid());
        var awaitingPreparation = Difference(Kit.Start.AddDays(-3), 1);
        (awaitingPreparation.PreparedBy, awaitingPreparation.PreparedAtUtc) = (null, null);
        await kit.SeedAsync(Kit.Company, db => db.ManufacturingCostDifferences.AddRange(newer, waiting, posted, postedByPreparer, awaitingPreparation));
        var source = With(kit, (db, fence) => new AccountingManufacturingCostDifferenceWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([waiting.Id, newer.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            await source.ReadDecisionAsync(Kit.Company, waiting.Id, waiting.PreparedAtUtc!.Value, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(posted.ApprovedAtUtc.Value, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, posted.Id, posted.PreparedAtUtc!.Value, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, posted.Id, posted.PreparedAtUtc.Value.AddMinutes(-1), default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Kit.Company, postedByPreparer.Id, postedByPreparer.PreparedAtUtc!.Value, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Kit.Company, awaitingPreparation.Id, Kit.Start, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waiting.Id, waiting.PreparedAtUtc.Value);
    }

    // ---- Inventory cost cancellation ----

    [Fact]
    public async Task Cancellations_follow_up_equals_the_screen_list_and_the_decision_follows_the_versions()
    {
        await using var kit = new Kit();
        var waiting = CancellationVersion(Guid.NewGuid(), Guid.NewGuid(), 1, 1, Kit.Start);
        var approvedProposal = Guid.NewGuid();
        var approvedStep = Guid.NewGuid();
        var approvedAt = Kit.Start.AddHours(-1).ToUniversalTime();
        var preparedThenApproved = CancellationVersion(approvedProposal, approvedStep, 1, 1, Kit.Start.AddDays(-1));
        var approved = CancellationVersion(approvedProposal, approvedStep, 2, 2, approvedAt.AddSeconds(1), Kit.Caller, approvedAt);
        approved.CancellationId = preparedThenApproved.CancellationId;
        var redoneProposal = Guid.NewGuid();
        var firstPreparation = CancellationVersion(redoneProposal, Guid.NewGuid(), 1, 1, Kit.Start.AddDays(-2));
        var secondPreparation = CancellationVersion(redoneProposal, Guid.NewGuid(), 2, 1, Kit.Start.AddMinutes(-30));
        await kit.SeedAsync(Kit.Company, db => db.InventoryCostCancellationVersions.AddRange(
            waiting, preparedThenApproved, approved, firstPreparation, secondPreparation));
        var source = With(kit, (db, fence) => new AccountingInventoryCostCancellationWorkInboxSourceV1(db, fence));

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([redoneProposal, waiting.InventoryCostProposalId], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            await source.ReadDecisionAsync(Kit.Company, waiting.InventoryCostProposalId, waiting.RecordedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, approvedProposal, preparedThenApproved.RecordedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, redoneProposal, firstPreparation.RecordedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            await source.ReadDecisionAsync(Kit.Company, redoneProposal, secondPreparation.RecordedAtUtc, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waiting.InventoryCostProposalId, waiting.RecordedAtUtc);
    }

    [Fact]
    public async Task An_approved_cancellation_version_without_its_stored_time_is_unavailable()
    {
        await using var kit = new Kit();
        var proposal = Guid.NewGuid();
        var step = Guid.NewGuid();
        var prepared = CancellationVersion(proposal, step, 1, 1, Kit.Start);
        var approved = CancellationVersion(proposal, step, 2, 2, Kit.Start.AddHours(1), Kit.Caller, null);
        approved.CancellationId = prepared.CancellationId;
        await kit.SeedAsync(Kit.Company, db => db.InventoryCostCancellationVersions.AddRange(prepared, approved));
        var source = With(kit, (db, fence) => new AccountingInventoryCostCancellationWorkInboxSourceV1(db, fence));

        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, proposal, prepared.RecordedAtUtc, default));
    }

    // ---- Invoice line COGS correction ----

    [Fact]
    public async Task Cogs_corrections_follow_up_equals_the_screen_list_and_the_decision_is_the_approved_revision()
    {
        await using var kit = new Kit();
        var invoice = Guid.NewGuid();
        var line = Guid.NewGuid();
        var approvedProposal = CogsProposal(invoice, line, 0, Kit.Start.AddDays(-2));
        var stale = CogsProposal(invoice, line, 0, Kit.Start.AddDays(-1));
        var waiting = CogsProposal(invoice, line, 1, Kit.Start);
        var approvedAt = Kit.Start.AddDays(-2).AddHours(1).ToUniversalTime();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.InvoiceLineCogsProposals.AddRange(approvedProposal, stale, waiting);
            db.InvoiceLineCogsRevisions.Add(new InvoiceLineCogsRevisionRow
            {
                CompanyId = Kit.Company, InvoiceId = invoice, InvoiceLineId = line, Version = 1, ProposalId = approvedProposal.Id,
                PreparedBy = Kit.Maker, ApprovedBy = Kit.Caller, ApprovedAtUtc = approvedAt, ViewJson = "{}", RevisionJson = "{}",
            });
        });
        var source = With(kit, (db, fence) => new AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1(db, fence, voucherOwners: new SyntheticVoucherOwner()));

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([waiting.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Kit.Company, waiting.Id, waiting.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, approvedProposal.Id, approvedProposal.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, stale.Id, stale.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, approvedProposal.Id, approvedProposal.PreparedAtUtc.AddMinutes(-1), default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waiting.Id, waiting.PreparedAtUtc);
    }

    // ---- Posting account mapping ----

    [Fact]
    public async Task Posting_mappings_follow_up_equals_the_screen_list_and_the_decision_is_the_stored_activation()
    {
        await using var kit = new Kit();
        var waiting = Mapping(2, 1, Kit.Start);
        var active = Mapping(1, 2, Kit.Start.AddDays(-1));
        (active.Version, active.ActivatedByUserId, active.ActivatedAtUtc) = (2, Kit.Caller, Kit.Start.AddHours(-1).ToUniversalTime());
        await kit.SeedAsync(Kit.Company, db => db.PostingAccountMappingVersions.AddRange(waiting, active));
        var source = With(kit, (db, fence) => new AccountingPostingAccountMappingWorkInboxSourceV1(db, fence));
        var waitingId = AccountingPostingAccountMappingDecisionBindingV1.ToWorkItemId(2);
        var activeId = AccountingPostingAccountMappingDecisionBindingV1.ToWorkItemId(1);

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([waitingId], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Kit.Company, waitingId, waiting.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(active.ActivatedAtUtc.Value, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, activeId, active.PreparedAtUtc, default));
        // A Work id that is not a mapping version carrier never reaches the table.
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Kit.Company, Guid.Parse("ac530000-0000-8000-8000-010000000000"), waiting.PreparedAtUtc, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waitingId, waiting.PreparedAtUtc);
    }

    // ---- Approved source catalog ----

    [Fact]
    public async Task Catalog_packages_follow_up_equals_the_screen_list_and_the_decision_is_the_stored_activation()
    {
        await using var kit = new Kit();
        var waiting = Package(Kit.Start);
        var active = Package(Kit.Start.AddDays(-1));
        (active.Status, active.Version, active.CatalogVersion, active.ActivatedByUserId, active.ActivatedAtUtc) =
            (2, 2, 1, Kit.Maker, Kit.Start.AddHours(-1).ToUniversalTime());
        var activeWithoutCatalog = Package(Kit.Start.AddDays(-2));
        (activeWithoutCatalog.Status, activeWithoutCatalog.Version, activeWithoutCatalog.ActivatedByUserId, activeWithoutCatalog.ActivatedAtUtc) =
            (2, 2, Kit.Caller, Kit.Start.AddHours(-2).ToUniversalTime());
        await kit.SeedAsync(Kit.Company, db => db.ApprovedSourceCatalogs.AddRange(waiting, active, activeWithoutCatalog));
        var source = With(kit, (db, fence) => new AccountingApprovedSourceCatalogWorkInboxSourceV1(db, fence));

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([waiting.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Kit.Company, waiting.Id, waiting.PreparedAtUtc, default));
        // The native activation permits the preparer (Work's own exception): the preparer's activation is still the decision.
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(active.ActivatedAtUtc.Value, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, active.Id, active.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Kit.Company, activeWithoutCatalog.Id, activeWithoutCatalog.PreparedAtUtc, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waiting.Id, waiting.PreparedAtUtc);
    }

    // ---- Fiscal correction ----

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("another-cycle")]
    public async Task A_fiscal_corrections_decision_is_its_stored_decision_time(string scenario)
    {
        await using var kit = new Kit();
        var row = Correction(Kit.Start);
        var decidedAt = Kit.Start.AddHours(2).ToUniversalTime();
        await kit.SeedAsync(Kit.Company, db => db.FiscalCorrections.Add(row));
        if (scenario is "approved" or "rejected") await DecideAsync(kit, row, scenario == "approved", decidedAt);
        var source = With(kit, (db, fence) => new AccountingFiscalCorrectionWorkInboxSourceV1(db, fence));
        var since = Kit.Start.ToUniversalTime();
        var asked = scenario == "another-cycle" ? since.AddMinutes(-1) : since;

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, asked, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Approved),
            "rejected" => WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Rejected),
            "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
    }

    [Fact]
    public async Task Fiscal_corrections_follow_up_equals_the_screen_list_and_is_company_bound()
    {
        await using var kit = new Kit();
        var first = Correction(Kit.Start);
        var second = Correction(Kit.Start.AddMinutes(10));
        var decided = Correction(Kit.Start.AddMinutes(-10));
        await kit.SeedAsync(Kit.Company, db => db.FiscalCorrections.AddRange(first, second, decided));
        await DecideAsync(kit, decided, false, Kit.Start.ToUniversalTime());
        var source = With(kit, (db, fence) => new AccountingFiscalCorrectionWorkInboxSourceV1(db, fence));

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), followUp.Items!.Select(item => item.ItemId).Order());
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, first.Id, Kit.Start.ToUniversalTime());
    }

    /// <summary>
    /// S26c: one pending correction whose frozen record cannot be restored no longer drops the Onaylarım page. It stays listed
    /// from its own columns (maker, source journal) waiting since the fixed unreadable time, its decision read is unavailable and
    /// the owner's command refuses it (Restore); the valid correction beside it is listed, pending and followed (screen =
    /// follow-up). The owner's write guard refuses to store such a row, so the rows are given to the source's own fence, follow-up
    /// kit and item builder directly, as its pending read would return them.
    /// </summary>
    [Theory]
    [InlineData("hash")]
    [InlineData("json")]
    [InlineData("version")]
    public async Task S26c_an_unrestorable_fiscal_correction_stays_listed_undecidable_beside_a_pending_one(string fault)
    {
        await using var kit = new Kit();
        var good = Correction(Kit.Start);
        var bad = Correction(Kit.Start.AddMinutes(10));
        switch (fault)
        {
            case "hash": bad.SnapshotHash = new string('0', 64); break;
            case "json":
                bad.SnapshotJson = "{";
                bad.SnapshotHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(bad.SnapshotJson)));
                break;
            default: bad.Version = 3; break;
        }

        var unreadable = Record.Exception(() => AccountingFiscalCorrectionStoreV1.Restore(bad));
        Assert.True(unreadable is AccountingStoreException or JsonException, unreadable?.GetType().Name);
        var fence = kit.Fence();
        var source = new AccountingFiscalCorrectionWorkInboxSourceV1(kit.Db, fence);
        IReadOnlyList<AccountingFiscalCorrectionRow> rows = new[] { good, bad }.OrderBy(row => row.Id).ToArray();
        (IReadOnlyList<WorkInboxItemV1>? Items, bool HasMore) Build(IReadOnlyList<AccountingFiscalCorrectionRow> page) =>
            AccountingWorkInboxFence.Page(page, 10, source.Item);

        var screen = await fence.ListAsync(Kit.Context(), source.ApproverPermission, 10, _ => Task.FromResult(rows), Build, default);
        var followUp = await WorkInboxFollowUpKitV1.ListAsync(Kit.Company, 10, fence.SameCompany, _ => Task.FromResult(rows), Build,
            default);

        Kit.AssertContractShape(screen, source.Kind);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal(rows.Select(row => row.Id), followUp.Items!.Select(item => item.ItemId));
        var listedBad = followUp.Items!.Single(item => item.ItemId == bad.Id);
        Assert.Equal(AccountingFiscalCorrectionWorkInboxSourceV1.UnreadableWaitingSinceUtc, listedBad.WaitingSinceUtc);
        Assert.Equal(Kit.Maker.ToString("D"), listedBad.PreparedBy);
        Assert.Equal(bad.SourceJournalId, Assert.Single(listedBad.References).RecordId);
        var listedGood = followUp.Items!.Single(item => item.ItemId == good.Id);
        Assert.Equal(Kit.Start.ToUniversalTime(), listedGood.WaitingSinceUtc);
        Assert.False(listedGood.Excludes(Kit.CallerText));

        // The decision reads, through the same follow-up kit as the source: the valid one is pending, the bad one unavailable.
        Task<WorkInboxDecisionAnswerV1> Decision(AccountingFiscalCorrectionRow row, DateTimeOffset since) =>
            WorkInboxFollowUpKitV1.ReadDecisionAsync(Kit.Company, row.Id, since, fence.SameCompany,
                _ => Task.FromResult(AccountingFiscalCorrectionWorkInboxSourceV1.DecisionFact(row)), default);
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await Decision(good, Kit.Start.ToUniversalTime()));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await Decision(bad, listedBad.WaitingSinceUtc));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await Decision(bad, Kit.Start.AddMinutes(10).ToUniversalTime()));
        Assert.False(kit.Db.ChangeTracker.HasChanges());
    }

    // ---- Synthetic rows ----

    /// <summary>The kit's fence opens the fresh read context the source must use, so the fence is made first.</summary>
    private static T With<T>(Kit kit, Func<AccountingDbContext, AccountingWorkInboxFence, T> make)
    {
        var fence = kit.Fence();
        return make(kit.Db, fence);
    }

    private static AccountingInventoryCostSourceRow CostSource(int kind) => new()
    {
        CompanyId = Kit.Company, EventId = Guid.NewGuid(), Kind = kind, InvoiceId = Guid.NewGuid(), InvoiceVersion = 1,
        AdmissionId = Guid.NewGuid(), PayloadHash = new string('a', 64), SourceJson = "{}",
        OccurredAtUtc = Kit.Start.AddDays(-5).ToUniversalTime(), ReceivedAtUtc = Kit.Start.AddDays(-5).ToUniversalTime(),
    };

    /// <summary>The awaiting version 1 and the Prepared version 2 the owner appends on preparation.</summary>
    private static AccountingInventoryCostProposalRow[] CostVersions(AccountingInventoryCostSourceRow source, DateTimeOffset preparedAt,
        string amount, string? invoiceNumber)
    {
        var id = Guid.NewGuid();
        return
        [
            CostVersion(id, source, 1, 1, null, null, null, preparedAt.AddDays(-1), invoiceNumber: invoiceNumber),
            CostVersion(id, source, 2, 2, Kit.Maker, Guid.NewGuid(), amount, preparedAt, invoiceNumber: invoiceNumber),
        ];
    }

    private static AccountingInventoryCostProposalRow CostVersion(Guid id, AccountingInventoryCostSourceRow source, long version, int status,
        Guid? preparedBy, Guid? period, string? amount, DateTimeOffset at, Guid? approvedBy = null, Guid? journal = null,
        DateTimeOffset? approvedAt = null, string? invoiceNumber = null) => new()
    {
        CompanyId = source.CompanyId, Id = id, Version = version, EventId = source.EventId, ComponentKey = "SENTETIK-component",
        Status = status, PreparedBy = preparedBy, PeriodId = period, ApprovedBy = approvedBy, JournalId = journal,
        ViewJson = JsonSerializer.Serialize(new
        {
            proposalId = id,
            invoiceId = source.InvoiceId,
            officialInvoiceNumber = invoiceNumber,
            status = status switch { 1 => "AwaitingPreparation", 2 => "Prepared", 3 => "Posted", 6 => "RoundedNoCost", _ => "Stale" },
            preparation = preparedBy is null ? null : new { preparedBy, periodId = period, signedAmount = amount },
            approvedBy,
            approvedAtUtc = approvedAt,
            journalId = journal,
        }, Json),
        RecordedAtUtc = at.ToUniversalTime(),
    };

    private static AccountingSourceInvoiceCancellationRow Cancellation(AccountingInventoryCostSourceRow source) => new()
    {
        CompanyId = Kit.Company, CancellationId = Guid.NewGuid(), DocumentKind = "sales-invoice", SourceDocumentId = source.AdmissionId,
        InvoiceId = source.InvoiceId, FinalizedVersion = 1, CancelledBy = Kit.Maker, CancelledAtUtc = Kit.Start.ToUniversalTime(),
        Reason = Kit.SyntheticReason, RequestHash = new string('f', 64), CorrelationId = "SENTETIK-correlation",
        RecordedAtUtc = Kit.Start.ToUniversalTime(),
    };

    private static ManufacturingCostDifferenceRow Difference(DateTimeOffset preparedAt, int status) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Kit.Company, ManufacturingOrderId = Guid.NewGuid(), GenerationId = Guid.NewGuid(),
        GenerationVersion = "1", SourceHash = new string('e', 64), SourceJson = "{}",
        SourceOccurredAtUtc = preparedAt.AddDays(-1).ToUniversalTime(), SourceCorrelationId = "SENTETIK-correlation",
        SignedTlDifference = "-12.5", Status = status, Version = 2, PeriodId = Guid.NewGuid(),
        AccountingDate = new DateOnly(2026, 11, 20), TransactionDate = new DateOnly(2026, 11, 20), CurrencyId = Guid.NewGuid(),
        DebitAccountId = Guid.NewGuid(), CreditAccountId = Guid.NewGuid(), PreparedBy = Kit.Maker,
        PreparedAtUtc = preparedAt.ToUniversalTime(), Reason = Kit.SyntheticReason,
    };

    private static InventoryCostCancellationVersionRow CancellationVersion(Guid proposal, Guid step, long version, int status,
        DateTimeOffset at, Guid? approvedBy = null, DateTimeOffset? approvedAt = null) => new()
    {
        CompanyId = Kit.Company, InventoryCostProposalId = proposal, Version = version, InitialProposalVersion = 3, Id = step,
        CancellationId = Guid.NewGuid(), Status = status, PeriodId = Guid.NewGuid(), PreparedBy = Kit.Maker, ApprovedBy = approvedBy,
        ViewJson = JsonSerializer.Serialize(new { id = step, inventoryCostProposalId = proposal, approvedBy, approvedAtUtc = approvedAt }, Json),
        Sha256 = new string('a', 64), RecordedAtUtc = at.ToUniversalTime(),
    };

    private static InvoiceLineCogsProposalRow CogsProposal(Guid invoice, Guid line, long expectedLineVersion, DateTimeOffset at) => new()
    {
        CompanyId = Kit.Company, Id = Guid.NewGuid(), InvoiceId = invoice, InvoiceLineId = line, ExpectedLineVersion = expectedLineVersion,
        PreparedBy = Kit.Maker, PreparedAtUtc = at.ToUniversalTime(), SourceJson = "{}", ViewJson = "{}",
    };

    private static AccountingPostingAccountMappingVersionRow Mapping(long mappingVersion, int status, DateTimeOffset at) => new()
    {
        CompanyId = Kit.Company, MappingVersion = mappingVersion, Status = status, Version = 1, EffectiveFrom = new DateOnly(2026, 11, 20),
        AccountPlanSourceVersion = "SENTETIK-prepared-plan", AccountPlanSourceSha256 = new string('A', 64),
        PreparedByUserId = Kit.Maker, PreparedAtUtc = at.ToUniversalTime(), CreatedAtUtc = at.ToUniversalTime(), UpdatedAtUtc = at.ToUniversalTime(),
    };

    private static ApprovedAccountingSourceCatalogRow Package(DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Kit.Company, Status = 1, Version = 1, TemplateVersion = ApprovedAccountingSourcePackageTemplateV1.Version,
        AccountPlanSourceVersion = "SENTETIK-catalog-v1", AccountsSourceSha256 = new string('A', 64), PostingMappingsSourceSha256 = new string('B', 64),
        PackageJson = "{}", PreparedByUserId = Kit.Maker, PreparedAtUtc = at.ToUniversalTime(), CreatedAtUtc = at.ToUniversalTime(), UpdatedAtUtc = at.ToUniversalTime(),
    };

    /// <summary>The owner's write guard accepts a decision only as the update of a pending correction.</summary>
    private static Task DecideAsync(Kit kit, AccountingFiscalCorrectionRow row, bool approve, DateTimeOffset decidedAt) =>
        kit.SeedAsync(Kit.Company, db =>
        {
            db.FiscalCorrections.Attach(row);
            (row.Status, row.Version, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason) =
                (approve ? 2 : 3, 2, Kit.Caller, decidedAt, Kit.SyntheticReason);
            row.CorrectionJournalId = approve ? Guid.NewGuid() : null;
        });

    private static AccountingFiscalCorrectionRow Correction(DateTimeOffset preparedAt)
    {
        var id = Guid.NewGuid();
        var journal = Guid.NewGuid();
        var line = Guid.NewGuid();
        var view = new AccountingFiscalCorrectionViewV1(id, 1, "Pending",
            new AccountingFiscalCorrectionSourceV1(Kit.Company, Guid.NewGuid(), Guid.NewGuid(), line, "SENTETIK-source-v1",
                new DateOnly(2026, 11, 20), 1, journal, 1, 1, 10m, 100m, Guid.NewGuid(), Guid.NewGuid(), 1, 2, Guid.NewGuid(), Guid.NewGuid(),
                1, 3, "SENTETIK-current", "SENTETIK-target", Guid.NewGuid(), Guid.NewGuid(), 1, 0m, 0m, 2m, 20m, new string('c', 64)),
            Guid.NewGuid(), new DateOnly(2026, 11, 20), Kit.SyntheticReason, Kit.Maker.ToString("D"), preparedAt.ToUniversalTime(),
            null, null, null, null, AccountingFiscalCorrectionRulesV1.ExternalPending, "SENTETIK-correlation");
        var json = JsonSerializer.Serialize(view, Json);
        return new AccountingFiscalCorrectionRow
        {
            CompanyId = Kit.Company, Id = id, SourceJournalId = journal, SourceLineId = line, PreparedBy = Kit.Maker,
            SnapshotJson = json, SnapshotHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))), Version = 1, Status = 1,
        };
    }
}
