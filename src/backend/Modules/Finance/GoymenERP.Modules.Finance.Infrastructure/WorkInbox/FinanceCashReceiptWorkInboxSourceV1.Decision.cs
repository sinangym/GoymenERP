using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

internal sealed partial class FinanceCashReceiptWorkInboxSourceV1
{
    /// <summary>FNS-D263: the chosen purpose, labelled with who chose it; and the account's open advances' total.</summary>
    public const string CustomerReceiptRole = "receipt-purpose-customer";
    public const string AdvanceRefundRole = "receipt-purpose-advance-refund";
    public const string ReturnRefundRole = "receipt-purpose-return-refund";
    public const string OpenAdvanceRole = "open-supplier-advance";

    /// <summary>
    /// The approver's role of a purpose. A new purpose needs its role here, in the decision host and on the screen (one parity
    /// test compares the three); until then its receipt is unavailable here, never shown as another purpose.
    /// </summary>
    internal static string RoleOf(ManualReceiptPurposeV1 purpose) => purpose switch
    {
        ManualReceiptPurposeV1.CustomerReceipt => CustomerReceiptRole,
        ManualReceiptPurposeV1.SupplierAdvanceRefund => AdvanceRefundRole,
        ManualReceiptPurposeV1.SupplierReturnRefund => ReturnRefundRole,
        _ => throw new InvalidOperationException("Cash receipt approval source is unavailable."),
    };

    // Purpose read only. A decided receipt (Approved / Rejected) is retained so the native command can replay its original
    // answer; only a Pending receipt is offered for a new decision. A bank receipt, a draft or a reversal source is not this
    // kind's item (not found).
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(
        WorkInboxSourceContextV1 context, Guid itemId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        var row = await dbContext.ReceiptDrafts.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == context.CompanyId && r.Id == itemId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null || row is null
            || row.TreasuryKind != TreasuryKinds.Cash || row.Stage != ReceiptStages.Recorded || row.ApprovalStatus is null)
            return null;
        var cashNames = await CashNamesAsync(context.CompanyId, [row.TreasuryAccountId], token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        if (row.Version < 1 || row.Version == long.MaxValue
            || row.ApprovalStatus is not (ReceiptApprovalStatuses.Pending or ReceiptApprovalStatuses.Approved
                or ReceiptApprovalStatuses.Rejected)
            || Item(row, cashNames) is not { } item)
            throw new InvalidOperationException("Cash receipt approval source is unavailable.");
        // FNS-D263 (b): the second person decides with the chosen purpose, who chose it and the account's open advances now.
        if (await FinanceAdvanceRefundsV1.OpenAdvancesAsync(dbContext, row.CompanyId, row.CompanyAccountId, row.CurrencyId, token)
                is not { } advances)
            throw new InvalidOperationException("Cash receipt approval source is unavailable.");
        var facts = new List<WorkApprovalReferenceV1>(item.References);
        if (row.Purpose is { } purpose && row.PurposeChosenBy is { } chosenBy)
            facts.Add(new(RoleOf((ManualReceiptPurposeV1)purpose), chosenBy, row.RefundsAdvanceId ?? row.RefundsReturnId, null));
        if (FinanceAdvanceRefundsV1.Left(advances) is { IsZero: false } open)
            facts.Add(new(OpenAdvanceRole, open.Text, row.CurrencyId, null));
        item = item with { References = facts };
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        return new(context.CompanyId, item, row.Version.ToString(CultureInfo.InvariantCulture),
            row.ApprovalStatus == ReceiptApprovalStatuses.Pending);
    }
}
