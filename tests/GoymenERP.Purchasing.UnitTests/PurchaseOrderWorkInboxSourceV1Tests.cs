using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using static GoymenERP.Purchasing.UnitTests.PurchasingWorkInboxTestWorld;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// W1-A (AI-D31/AI-D32): the purchase order Work inbox source lists the company's Draft orders only (what the approve command
/// accepts), oldest first, the maker's own included, with no invented threshold; it answers Denied without the company-wide
/// approve permission or for another company's context. SENTETIK / NOT_ENV.
/// </summary>
public sealed class PurchaseOrderWorkInboxSourceV1Tests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Only_draft_orders_of_the_caller_company_are_listed_oldest_first_with_the_order_screen_link()
    {
        var world = new PurchasingWorkInboxTestWorld();
        var older = Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO-1");
        var newer = Order(CompanyA, PurchaseOrderStatus.Draft, Start.AddHours(2), null);
        await world.SeedAsync(CompanyA, db => db.Orders.AddRange(newer, older,
            Order(CompanyA, PurchaseOrderStatus.Approved, Start.AddMinutes(-5), "SENTETIK-PO-APPROVED"),
            Order(CompanyA, PurchaseOrderStatus.Cancelled, Start.AddMinutes(-6), "SENTETIK-PO-CANCELLED")));
        await world.SeedAsync(CompanyB, db => db.Orders.Add(Order(CompanyB, PurchaseOrderStatus.Draft, Start.AddMinutes(-9), "SENTETIK-PO-B")));

        var result = await Source(world).ListPendingAsync(world.Caller(CompanyA), 10, CancellationToken.None);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, result.Outcome);
        Assert.Equal(CompanyA, result.CompanyId);
        Assert.False(result.HasMore);
        Assert.Equal([older.Id, newer.Id], result.Items!.Select(item => item.ItemId));
        var first = result.Items![0];
        AssertContractShape("purchasing", first);
        Assert.Equal("purchasing.order.v1", first.Kind);
        Assert.Equal("SENTETIK-PO-1", first.DocumentLabel);
        Assert.Equal("/onaylarim/purchasing.order.v1/" + older.Id.ToString("D"), first.Link);
        Assert.Equal(Start, first.WaitingSinceUtc);
        Assert.Equal("…" + newer.Id.ToString("D")[^8..], result.Items![1].DocumentLabel);
        Assert.Equal(PurchasingPermissionManifestV1.OrdersApprove, world.LastPermission);
    }

    [Fact]
    public async Task The_makers_own_draft_is_returned_and_the_rule_carries_no_invented_numbers()
    {
        var world = new PurchasingWorkInboxTestWorld { UserId = Maker };
        var own = Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO-OWN");
        await world.SeedAsync(CompanyA, db => db.Orders.Add(own));

        var item = Assert.Single((await Source(world).ListPendingAsync(world.Caller(CompanyA), 5, CancellationToken.None)).Items!);

        Assert.Equal(Maker, item.PreparedBy);
        var rule = Assert.Single(item.Rules);
        Assert.Equal(new WorkApprovalRuleResultV1(PurchaseOrderWorkInboxSourceV1.ApprovalRequiredRule, null, null, null, null), rule);
        Assert.Equal("supplier", Assert.Single(item.References).Role);
    }

    [Fact]
    public async Task A_draft_reopened_by_a_supplier_revision_waits_from_the_revision_and_names_the_revision_preparer()
    {
        var world = new PurchasingWorkInboxTestWorld();
        var revisedAt = Start.AddDays(3);
        var row = Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO-REV");
        var previousSupplier = Guid.NewGuid();
        row.CurrentPreparedBy = "SENTETIK-reviser";
        row.SupplierRevisionHistoryJson = JsonSerializer.Serialize(new PurchaseSupplierRevisionHistory(CompanyA, row.Id,
            [new PurchaseSupplierRevision(1, 3, previousSupplier, row.SupplierPartyId, Maker,
                new PurchaseOrderApproval(Approver, Start.AddDays(1)), 2, [], "SENTETIK-reviser", "SENTETIK neden", revisedAt)],
            [], null));
        await world.SeedAsync(CompanyA, db => db.Orders.Add(row));

        var item = Assert.Single((await Source(world).ListPendingAsync(world.Caller(CompanyA), 5, CancellationToken.None)).Items!);

        Assert.Equal(revisedAt, item.WaitingSinceUtc);
        Assert.Equal("SENTETIK-reviser", item.PreparedBy);
        Assert.Equal([PurchaseOrderWorkInboxSourceV1.ApprovalRequiredRule, PurchaseOrderWorkInboxSourceV1.SupplierRevisedRule],
            item.Rules.Select(rule => rule.RuleCode));
    }

    [Fact]
    public async Task More_drafts_than_requested_set_has_more_and_return_only_the_oldest()
    {
        var world = new PurchasingWorkInboxTestWorld();
        var rows = Enumerable.Range(0, 3).Select(index => Order(CompanyA, PurchaseOrderStatus.Draft, Start.AddMinutes(index), null)).ToArray();
        await world.SeedAsync(CompanyA, db => db.Orders.AddRange(rows));

        var result = await Source(world).ListPendingAsync(world.Caller(CompanyA), 2, CancellationToken.None);

        Assert.True(result.HasMore);
        Assert.Equal([rows[0].Id, rows[1].Id], result.Items!.Select(item => item.ItemId));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Without_the_company_wide_approve_permission_the_source_is_denied_without_items(bool granted, bool companyWide)
    {
        var world = new PurchasingWorkInboxTestWorld { Granted = granted, CompanyWide = companyWide };
        await world.SeedAsync(CompanyA, db => db.Orders.Add(Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO")));

        var result = await Source(world).ListPendingAsync(world.Caller(CompanyA), 5, CancellationToken.None);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.Items);
    }

    [Fact]
    public async Task A_context_of_another_company_than_the_resolved_one_is_denied()
    {
        var world = new PurchasingWorkInboxTestWorld();
        await world.SeedAsync(CompanyB, db => db.Orders.Add(Order(CompanyB, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO-B")));

        var result = await Source(world).ListPendingAsync(world.Caller(CompanyB), 5, CancellationToken.None);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, result.Outcome);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.Draft, true)]
    [InlineData(PurchaseOrderStatus.Approved, false)]
    [InlineData(PurchaseOrderStatus.Cancelled, false)]
    public async Task Purpose_snapshot_retains_terminal_owner_version_without_a_browse_or_price_grant(PurchaseOrderStatus status, bool pending)
    {
        var world = new PurchasingWorkInboxTestWorld();
        var row = Order(CompanyA, status, Start, "SENTETIK-purpose");
        await world.SeedAsync(CompanyA, db => db.Orders.Add(row));
        var snapshot = await Source(world).ReadDecisionAsync(world.Caller(CompanyA), row.Id, default);
        Assert.NotNull(snapshot);
        Assert.Equal(pending, snapshot.Pending);
        Assert.Equal(row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), snapshot.SourceVersion);
        Assert.Equal(Maker, snapshot.Item.PreparedBy);
        Assert.Equal(PurchasingPermissionManifestV1.OrdersApprove, world.LastPermission);
    }

    [Fact]
    public async Task Purpose_snapshot_refuses_foreign_records_and_revoked_authority()
    {
        var world = new PurchasingWorkInboxTestWorld();
        var own = Order(CompanyA, PurchaseOrderStatus.Draft, Start, null);
        var foreign = Order(CompanyB, PurchaseOrderStatus.Draft, Start, null);
        await world.SeedAsync(CompanyA, db => db.Orders.Add(own));
        await world.SeedAsync(CompanyB, db => db.Orders.Add(foreign));
        Assert.Null(await Source(world).ReadDecisionAsync(world.Caller(CompanyA), foreign.Id, default));
        world.Granted = false;
        Assert.Null(await Source(world).ReadDecisionAsync(world.Caller(CompanyA), own.Id, default));
    }

    [Fact]
    public async Task A_rejected_draft_is_neither_listed_nor_decidable_until_its_mark_is_cleared()
    {
        // KLN-D130: the rejection returned the draft to its preparer; it is back in the inbox once a change or a resubmission clears the mark.
        var world = new PurchasingWorkInboxTestWorld();
        var rejected = Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-PO-REJECTED");
        rejected.Version = 3;
        rejected.RejectedBy = Approver;
        rejected.RejectedAtUtc = Start.AddHours(1);
        rejected.RejectionReason = "SENTETIK gerekce";
        rejected.ApprovalReturnHistoryJson =
            "[{\"orderVersionAfter\":3,\"kind\":1,\"recordedBy\":\"SENTETIK-approver\",\"recordedAtUtc\":\"2026-11-02T09:00:00+00:00\",\"reason\":\"SENTETIK gerekce\"}]";
        var waiting = Order(CompanyA, PurchaseOrderStatus.Draft, Start.AddHours(2), "SENTETIK-PO-WAITING");
        await world.SeedAsync(CompanyA, db => db.Orders.AddRange(rejected, waiting));

        var listed = await Source(world).ListPendingAsync(world.Caller(CompanyA), 10, CancellationToken.None);
        var decision = await Source(world).ReadDecisionAsync(world.Caller(CompanyA), rejected.Id, default);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, listed.Outcome);
        Assert.Equal([waiting.Id], listed.Items!.Select(item => item.ItemId));
        Assert.NotNull(decision);
        Assert.False(decision.Pending);
        Assert.Equal("3", decision.SourceVersion);
    }

    private static PurchaseOrderWorkInboxSourceV1 Source(PurchasingWorkInboxTestWorld world) =>
        new(world.Context(CompanyA), world.Fence(CompanyA));

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Mixed_service_price_revision_waits_from_its_own_latest_version_with_or_without_a_supplier_revision(bool supplierRevised)
    {
        var world = new PurchasingWorkInboxTestWorld();
        var row = Order(CompanyA, PurchaseOrderStatus.Draft, Start, "SENTETIK-MIXED-PRICE");
        row.CurrentPreparedBy = "SENTETIK-price-reviser"; row.Version = 5;
        var revisedAt = Start.AddDays(3);
        row.SupplierRevisionHistoryJson = JsonSerializer.Serialize(new PurchaseSupplierRevisionHistory(CompanyA, row.Id,
            supplierRevised ? [new(1, 3, Guid.NewGuid(), row.SupplierPartyId, Maker,
                new(Approver, Start.AddDays(1)), 2, [], "SENTETIK-supplier-reviser", "SENTETIK supplier", Start.AddDays(2))] : [],
            [], null, [new(4, 5, supplierRevised ? "SENTETIK-supplier-reviser" : Maker,
                new(Approver, Start.AddDays(2)), 4, row.CurrentPreparedBy, "SENTETIK price", revisedAt)]));
        await world.SeedAsync(CompanyA, db => db.Orders.Add(row));
        var listed = await Source(world).ListPendingAsync(world.Caller(CompanyA), 5, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, listed.Outcome);
        var item = Assert.Single(listed.Items!);
        Assert.Equal(revisedAt, item.WaitingSinceUtc); Assert.Equal(row.CurrentPreparedBy, item.PreparedBy);
        Assert.Contains(item.Rules, x => x.RuleCode == PurchaseOrderWorkInboxSourceV1.ServicePriceRevisedRule);
        Assert.DoesNotContain(item.Rules, x => x.RuleCode == PurchaseOrderWorkInboxSourceV1.SupplierRevisedRule);
        var decision = await Source(world).ReadDecisionAsync(world.Caller(CompanyA), row.Id, default);
        Assert.NotNull(decision); Assert.True(decision.Pending); Assert.Equal(revisedAt, decision.Item.WaitingSinceUtc);
    }

    private static PurchaseOrderRow Order(Guid company, PurchaseOrderStatus status, DateTimeOffset createdAt, string? number) => new()
    {
        Id = Guid.NewGuid(), CompanyId = company, SupplierPartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
        Status = (int)status, Version = 1, RowVersion = [1], EffectiveOn = new DateOnly(2026, 11, 2), CreatedAtUtc = createdAt,
        UpdatedAtUtc = createdAt, CreatedBy = Maker, CorrelationId = "SENTETIK-correlation", DocumentNumber = number,
    };
}
