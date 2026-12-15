using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215, FNS-D221: the recorded virmans (same-currency transfers and currency exchanges)
/// waiting for the second person,
/// as Finance lists them for the Work inbox. The money already moved when the virman was recorded (FNS-D11 at record time); a
/// virman waits while it was recorded under the record-then-approve rule (<see cref="CashTransferRow.RequiresApproval"/>)
/// and has no decision yet (the approve and reject commands accept only that). It is decided in Onaylarım by a holder of
/// <c>finance.cash-transfers.approve</c> who did not record it (the owner refuses the recorder; the recorder is the item's
/// maker, so Work also hides it from them). The owner's permission port answers only a company-wide grant. A virman recorded
/// before the rule never waits (FNS-D222).
/// <para>
/// The one rule carries the stored amount; no threshold exists. The source and target account names are the references'
/// labels. A rejection from Onaylarım writes the virman's reversal on the rejection day (FNS-D215); the inbox decides
/// nothing.
/// </para>
/// </summary>
internal sealed class FinanceCashTransferWorkInboxSourceV1(
    FinanceDbContext dbContext,
    FinanceWorkInboxFence fence) : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "finance";
    public const string KindName = "finance.cash-transfer.v1";
    public const string ScreenPath = "/onaylarim/finance.cash-transfer.v1";

    /// <summary>Every recorded virman needs one approval by someone other than its recorder (FNS-D208).</summary>
    public const string ApprovalRequiredRule = "finance.cash-transfer-approval-required";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => FinancePermissionNames.CashTransferApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.ListAsync(fence, context, ApproverPermission, maxCount, ReadAsync, Item, cancellationToken);

    private async Task<(List<CashTransferRow> Rows, IReadOnlyDictionary<Guid, string> Names)> ReadAsync(
        Guid companyId, int maxCount, CancellationToken cancellationToken)
    {
        var rows = await dbContext.CashTransfers.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.RequiresApproval
                && !dbContext.CashTransferDecisions.Any(decision => decision.CompanyId == companyId
                    && decision.TransferId == row.Id))
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id)
            .Take(maxCount + 1)
            .ToListAsync(cancellationToken);
        return (rows, await NamesAsync(companyId, rows.Take(maxCount).ToArray(), cancellationToken));
    }

    private async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(Guid companyId, CashTransferRow[] rows,
        CancellationToken cancellationToken)
    {
        var bankIds = rows.SelectMany(row => Accounts(row, CashTransferAccountKinds.Bank)).Distinct().ToArray();
        var cashIds = rows.SelectMany(row => Accounts(row, CashTransferAccountKinds.Cash)).Distinct().ToArray();
        var names = new Dictionary<Guid, string>();
        if (bankIds.Length > 0)
        {
            foreach (var bank in await dbContext.BankAccounts.AsNoTracking()
                         .Where(row => row.CompanyId == companyId && bankIds.Contains(row.Id))
                         .Select(row => new { row.Id, row.DisplayName }).ToListAsync(cancellationToken))
                names.TryAdd(bank.Id, bank.DisplayName);
        }

        if (cashIds.Length > 0)
        {
            foreach (var cash in await dbContext.CashAccounts.AsNoTracking()
                         .Where(row => row.CompanyId == companyId && cashIds.Contains(row.Id))
                         .Select(row => new { row.Id, row.DisplayName }).ToListAsync(cancellationToken))
                names.TryAdd(cash.Id, cash.DisplayName);
        }

        return names;

        static IEnumerable<Guid> Accounts(CashTransferRow row, int kind)
        {
            if (row.SourceKind == kind) yield return row.SourceAccountId;
            if (row.TargetKind == kind) yield return row.TargetAccountId;
        }
    }

    private static WorkInboxItemV1? Item(CashTransferRow row, IReadOnlyDictionary<Guid, string> names)
    {
        // FNS-D221: a currency exchange waits as well; its legs differ in currency (amounts and rate are the recorded ones).
        var exchange = row.Kind == CashTransferKinds.CurrencyExchange;
        if (row.Id == Guid.Empty || !row.RequiresApproval
            || row.Kind is not (CashTransferKinds.SameCurrency or CashTransferKinds.CurrencyExchange)
            || row.SourceAccountId == Guid.Empty || row.TargetAccountId == Guid.Empty
            || row.SourceCurrencyId == Guid.Empty || row.TargetCurrencyId == Guid.Empty
            || (exchange
                ? row.TargetCurrencyId == row.SourceCurrencyId || FinanceWorkInboxRead.Amount(row.TargetAmountText) is null
                : row.TargetCurrencyId != row.SourceCurrencyId || row.SourceAmountText != row.TargetAmountText)
            || row.SourceKind is not (CashTransferAccountKinds.Bank or CashTransferAccountKinds.Cash)
            || row.TargetKind is not (CashTransferAccountKinds.Bank or CashTransferAccountKinds.Cash)
            || string.IsNullOrWhiteSpace(row.RecordedBy) || row.RecordedAtUtc == default
            || FinanceWorkInboxRead.Amount(row.SourceAmountText) is not { } amount)
        {
            return null;
        }

        var label = FinanceWorkInboxRead.Label(row.DocumentNumber, row.Id);
        List<WorkApprovalReferenceV1> references =
        [
            FinanceWorkInboxRead.Reference("cash-transfer", row.Id, label),
            FinanceWorkInboxRead.Reference("source-account", row.SourceAccountId,
                FinanceWorkInboxRead.Name(names.GetValueOrDefault(row.SourceAccountId), row.SourceAccountId)),
            FinanceWorkInboxRead.Reference("target-account", row.TargetAccountId,
                FinanceWorkInboxRead.Name(names.GetValueOrDefault(row.TargetAccountId), row.TargetAccountId)),
            FinanceWorkInboxRead.Reference("currency", row.SourceCurrencyId),
        ];
        // The rule's actual is the source leg's amount in the source currency; an exchange also names the target currency.
        if (exchange) references.Add(FinanceWorkInboxRead.Reference("target-currency", row.TargetCurrencyId));
        return new WorkInboxItemV1(ModuleName, KindName, row.Id, label, row.RecordedAtUtc.ToUniversalTime(),
            FinanceWorkInboxFence.Link(ScreenPath, row.Id), row.RecordedBy,
            [new WorkApprovalRuleResultV1(ApprovalRequiredRule, null, amount, null, null)], references);
    }

    // Purpose read only. A decided virman (Approved / Rejected) is retained so the native command can replay its original
    // answer; only a waiting virman is offered for a new decision. A virman recorded before the rule is not this kind's
    // item (not found).
    public async Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(
        WorkInboxSourceContextV1 context, Guid itemId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (itemId == Guid.Empty || await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        var row = await dbContext.CashTransfers.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == context.CompanyId && r.Id == itemId, token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null || row is null || !row.RequiresApproval)
            return null;
        var decision = await dbContext.CashTransferDecisions.AsNoTracking()
            .SingleOrDefaultAsync(d => d.CompanyId == context.CompanyId && d.TransferId == itemId, token);
        var names = await NamesAsync(context.CompanyId, [row], token);
        if (await fence.CheckAsync(context, ApproverPermission, token) is not null) return null;
        if (row.Version != 1
            || decision is not null && decision.Decision is not (CashTransferDecisions.Approved or CashTransferDecisions.Rejected)
            || Item(row, names) is not { } item)
            throw new InvalidOperationException("Cash transfer approval source is unavailable.");
        var version = decision is null ? 1L : 2L;
        return new(context.CompanyId, item, version.ToString(CultureInfo.InvariantCulture), decision is null);
    }
}
