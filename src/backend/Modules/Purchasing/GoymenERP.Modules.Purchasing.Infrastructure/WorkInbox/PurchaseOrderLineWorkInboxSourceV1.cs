using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;

/// <summary>
/// AG-031 (ALS-D140): the order lines waiting for one approval step, while the company decides its orders line by line; nothing is listed
/// while the setting is off. One kind per step, because each step has its own permission and an immutable retry must name the same step.
/// A step is listed for the people <see cref="PurchaseOrderLineApproverRuleV1"/> lets take it; the maker, everybody else who
/// prepared or revised the document, a line's earlier decider and, on
/// an investment line's first step, the second manager are excluded deciders. A line whose approver or limit is not defined waits for the setting and is
/// shown on the order, not here.
/// </summary>
internal abstract class PurchaseOrderLineWorkInboxSourceV1(PurchasingDbContext dbContext, IPurchasingStore store, PurchasingWorkInboxFence fence,
    PurchaseOrderLineWorkStepV1 step, IPurchaseOrderLineApprovalPolicyPortV1? policies) : IWorkApprovalDecisionSourceV1
{
    public string Module => PurchaseOrderWorkInboxSourceV1.ModuleName;
    public string Kind => step.WorkKind;
    public string ApproverPermission => step.Permission;

    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, cancellationToken) is not null) return null;
        if (await fence.RecordVisibilityAsync(context, cancellationToken) is not { } visibility)
            throw new InvalidOperationException("Kayıt görünürlüğü ölçülemedi.");
        var orderId = await dbContext.OrderLines.AsNoTracking().Where(row => row.CompanyId == context.CompanyId && row.LineId == itemId)
            .Select(row => (Guid?)row.OrderId).SingleOrDefaultAsync(cancellationToken) ?? await ServiceLineOrderAsync(context.CompanyId, itemId, cancellationToken);
        // ROL-D60: a line is seen with its order.
        var stored = orderId is { } id && await dbContext.Orders.AsNoTracking().VisibleTo(visibility).AnyAsync(row => row.CompanyId == context.CompanyId && row.Id == id, cancellationToken)
            ? await store.FindOrderWithServiceLinesAsync(id, cancellationToken) : null;
        var policy = await ReadPolicyAsync(context, cancellationToken);
        if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is not null || stored is null) return null;
        var line = stored.Order.FindApprovalLine(itemId);
        // The line stays readable after its decision, so an authorized retry reaches the owner's receipt.
        if (line is null || !step.Fits(PurchaseOrderLineWorkStepV1.KindOf(line))) return null;
        return new(context.CompanyId, Item(stored, line, policy, await fence.PricesDisclosedAsync(context, cancellationToken)), stored.Order.Version.ToString(CultureInfo.InvariantCulture),
            policy.Enabled && Waits(stored.Order, line, policy, context.UserId));
    }

    public async Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is { } refused) return refused;
        if (await fence.RecordVisibilityAsync(context, cancellationToken) is not { } visibility) return WorkInboxSourceResultV1.Unavailable();
        var items = new List<WorkInboxItemV1>();
        try
        {
            var policy = await ReadPolicyAsync(context, cancellationToken);
            if (policy.Enabled)
            {
                var prices = await fence.PricesDisclosedAsync(context, cancellationToken);
                var draft = (int)PurchaseOrderStatus.Draft;
                var drafts = await dbContext.Orders.AsNoTracking().VisibleTo(visibility)
                    .Where(row => row.CompanyId == context.CompanyId && row.Status == draft && row.RejectedBy == null)
                    .Select(row => row.Id).ToListAsync(cancellationToken);
                foreach (var id in drafts)
                {
                    if (await store.FindOrderWithServiceLinesAsync(id, cancellationToken) is not { } stored) continue;
                    items.AddRange(stored.Order.ApprovalLines().Where(line => Waits(stored.Order, line, policy, context.UserId)).Select(line => Item(stored, line, policy, prices)));
                }
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return await fence.CheckAsync(context, ApproverPermission, cancellationToken) ?? WorkInboxSourceResultV1.Unavailable();
        }

        if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is { } afterRead) return afterRead;
        if (await fence.RecordVisibilityAsync(context, cancellationToken) != visibility) return WorkInboxSourceResultV1.Unavailable();
        return WorkInboxSourceResultV1.Found(context.CompanyId,
            [.. items.OrderBy(item => item.WaitingSinceUtc).ThenBy(item => item.ItemId).Take(maxCount)], items.Count > maxCount);
    }

    private async Task<PurchaseOrderLineApprovalPolicyV1> ReadPolicyAsync(WorkInboxSourceContextV1 context, CancellationToken cancellationToken)
    {
        if (policies is null) return PurchaseOrderLineApprovalPolicyV1.Disabled(context.CompanyId);
        var policy = await policies.ReadAsync(context.CompanyId, cancellationToken);
        return policy.CompanyId == context.CompanyId ? policy : throw new InvalidOperationException("Satır onayı ayarı başka şirketin.");
    }

    /// <summary>
    /// The order whose bound service order has the line. A Draft service order can get a line after it was bound, so its revisions are
    /// searched; the text only narrows the search, the caller looks the line up in the order it reads.
    /// </summary>
    private async Task<Guid?> ServiceLineOrderAsync(Guid companyId, Guid lineId, CancellationToken cancellationToken)
    {
        var text = lineId.ToString("D");
        return await (from member in dbContext.OrderServiceMemberships.AsNoTracking()
                      join revision in dbContext.ServiceOrderRevisions.AsNoTracking()
                          on new { member.CompanyId, OrderId = member.ServiceOrderId } equals new { revision.CompanyId, revision.OrderId }
                      where member.CompanyId == companyId && revision.SnapshotJson.Contains(text)
                      select (Guid?)member.OrderId).Distinct().SingleOrDefaultAsync(cancellationToken);
    }

    private bool Waits(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy, string userId)
    {
        if (order.Status != PurchaseOrderStatus.Draft || order.Rejection is not null
            || !step.Fits(PurchaseOrderLineWorkStepV1.KindOf(line)) || (line.IsService && policy.Limits is null)) return false;
        try
        {
            return order.NextLineApprovalStep(line.Id, policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira) == step.Step
                && PurchaseOrderLineApproverRuleV1.Of(order, line, step.Step, policy, userId).MayDecide;
        }
        catch (PurchasingRuleException)
        {
            return false; // A kind, price or rate is missing: the line waits for its preparer, not for an approver.
        }
    }

    /// <summary>The approver sees what the preparer said the line is: its kind, its department and its money (YOL-D72), the amounts only
    /// with the price permission. A line marked with the wrong kind is refused here with a reason.</summary>
    private WorkInboxItemV1 Item(StoredPurchaseOrder stored, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy, bool prices)
    {
        var order = stored.Order;
        var earlier = order.DecisionsOn(line);
        var since = new[] { order.CreatedAtUtc }
            .Concat(order.SupplierRevisions.Select(item => item.RecordedAtUtc))
            .Concat(order.SupplierRevisionPrices.Where(item => item.LineId == line.Id).Select(item => item.RecordedAtUtc))
            .Concat(order.ServicePriceRevisions.Select(item => item.RecordedAtUtc))
            .Concat(order.LineClassifications.Where(item => item.LineId == line.Id).Select(item => item.ClassifiedAtUtc))
            .Concat(earlier.Where(item => item.Step < step.Step).Select(item => item.DecidedAtUtc)).Max().ToUniversalTime();
        var excluded = earlier.Where(item => item.Step < step.Step).Select(item => item.DecidedBy)
            .Concat(order.AuthorsOf(line).Where(author => author != order.PreparedBy))
            .Concat(policy.SecondManagerId is { } second && step.Step == PurchaseOrderLineApprovalStep.GeneralManager
                && !PurchaseOrderLineApproverRuleV1.Of(order, line, step.Step, policy, second).MayDecide ? [second] : [])
            // The rest is still refused by the decision itself; more people than an item carries would lose the item for everybody.
            .Distinct(StringComparer.Ordinal).Take(WorkInboxRulesV1.MaxExcludedDecidersPerItem).ToArray();
        var number = order.ApprovalLines().TakeWhile(item => item.Id != line.Id).Count() + 1;
        var label = PurchasingWorkInboxFence.OrderLabel(order.Id, stored.DocumentNumber);
        return new(Module, Kind, line.Id, $"{label} / {number.ToString(CultureInfo.InvariantCulture)}", since, $"/onaylarim/{Kind}/{line.Id:D}",
            order.PreparedBy, Rules(order, line, policy, prices),
            [new(PurchaseOrderLineWorkStepV1.OrderRole, label, order.Id, PurchasingWorkInboxFence.Link(PurchasingWorkInboxFence.OrderScreenPath, order.Id)),
                new("supplier", PurchasingWorkInboxFence.ShortReference(order.SupplierPartyId), order.SupplierPartyId, null),
                .. line.DepartmentId is { } department
                    ? (WorkApprovalReferenceV1[])[new(PurchaseOrderLineWorkStepV1.DepartmentRole,
                        policy.DepartmentNames?.GetValueOrDefault(department) ?? PurchasingWorkInboxFence.ShortReference(department), department, null)]
                    : []],
            excluded.Length == 0 ? null : excluded);
    }

    private static IReadOnlyList<WorkApprovalRuleResultV1> Rules(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy,
        bool prices)
    {
        var kind = PurchaseOrderLineWorkStepV1.KindOf(line)!.Value;
        var limit = kind switch
        {
            PurchaseOrderLineApprovalKind.Department => policy.Limits?.DepartmentLimit,
            PurchaseOrderLineApprovalKind.Investment => policy.Limits?.InvestmentUpperLimit,
            _ => null,
        };
        var total = prices && limit is not null ? Amount(() => order.LineApprovalAmount(kind, SettingsCurrencyIdentitiesV1.TurkishLira)) : null;
        var amount = prices ? Amount(() => order.LineNetAmount(line.Id, SettingsCurrencyIdentitiesV1.TurkishLira)) : null;
        var rule = PurchaseOrderLineWorkStepV1.RuleOf(kind);
        return
        [
            total is null ? new(rule, null, null, null, null) : new(rule, Text(limit!.Value), total, null, PurchaseOrderLineWorkStepV1.AmountUnit),
            .. amount is null ? (WorkApprovalRuleResultV1[])[]
                : [new(PurchaseOrderLineWorkStepV1.AmountRule, null, amount, null, PurchaseOrderLineWorkStepV1.AmountUnit)],
            // ALS-D158: the approver is told before refusing, not after.
            .. order.RefusalDropsWholeDocument(line) ? (WorkApprovalRuleResultV1[])[new(PurchaseOrderLineWorkStepV1.WholeSubcontractRule, null, null, null, null)] : [],
        ];

        // A missing price or rate shows no figure; the approval itself refuses it by name.
        static string? Amount(Func<decimal> read)
        {
            try { return Text(read()); }
            catch (PurchasingRuleException) { return null; }
        }

        static string Text(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
    }
}

internal sealed class PurchaseOrderStockLineWorkInboxSourceV1(PurchasingDbContext db, IPurchasingStore store, PurchasingWorkInboxFence fence,
    IPurchaseOrderLineApprovalPolicyPortV1? policies = null) : PurchaseOrderLineWorkInboxSourceV1(db, store, fence, PurchaseOrderLineWorkStepV1.Stock, policies);

internal sealed class PurchaseOrderDepartmentLineWorkInboxSourceV1(PurchasingDbContext db, IPurchasingStore store, PurchasingWorkInboxFence fence,
    IPurchaseOrderLineApprovalPolicyPortV1? policies = null) : PurchaseOrderLineWorkInboxSourceV1(db, store, fence, PurchaseOrderLineWorkStepV1.Department, policies);

internal sealed class PurchaseOrderGeneralManagerLineWorkInboxSourceV1(PurchasingDbContext db, IPurchasingStore store, PurchasingWorkInboxFence fence,
    IPurchaseOrderLineApprovalPolicyPortV1? policies = null) : PurchaseOrderLineWorkInboxSourceV1(db, store, fence, PurchaseOrderLineWorkStepV1.GeneralManager, policies);

internal sealed class PurchaseOrderSecondManagerLineWorkInboxSourceV1(PurchasingDbContext db, IPurchasingStore store, PurchasingWorkInboxFence fence,
    IPurchaseOrderLineApprovalPolicyPortV1? policies = null) : PurchaseOrderLineWorkInboxSourceV1(db, store, fence, PurchaseOrderLineWorkStepV1.SecondManager, policies);
