using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D201 (E-41; FNS-D3, DEC-FIN-008): DBS line tracking in both directions. A line is a bank's DBS limit for a customer
/// account (collection) or for us (payment, optionally for one supplier account), in one currency.
/// <list type="bullet">
/// <item>Lines are opened, re-limited and closed only by a proposal another user approves (maker-checker; SINAN-CEVAP
/// Issue #1189 7872288211 item 2). The limit is the bank's figure: no rate, haircut or risk weight (OPEN-010).</item>
/// <item>An assignment (yansıtma) registers one open item's amount and the bank's due date on an active line. Usage is
/// the sum of the line's open assignments; above the limit the assignment is still recorded and the answer says so
/// (SINAN-CEVAP Issue #1189 7872288211 item 1: warn, never block).</item>
/// <item>No money moves here. The bank's DBS payment is recorded by the existing receipt or bank payment command and
/// allocated to the item; only that allocation (made after the assignment, from a bank movement, same item and amount)
/// settles the assignment (DEC-FIN-008: until the bank pays, DBS is not cash). A cancelled assignment releases its usage;
/// a settled one whose allocation is released uses the limit again.</item>
/// </list>
/// </summary>
public sealed class FinanceDbsServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IFinancePermissionPort permissions,
    ISettingsMoneyCandidateReaderV2 currencies,
    IFinanceCreditLenderPortV1? parties,
    IAuditEventCollector audit,
    FinanceDbsEnvelopes envelopes,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null) : IFinanceDbsServiceV1
{
    public const string ProposeCommand = "finance.dbs.propose";
    public const string ApproveCommand = "finance.dbs.approve";
    public const string RejectCommand = "finance.dbs.reject";
    public const string AssignCommand = "finance.dbs.assign";
    public const string SettleCommand = "finance.dbs.settle";
    public const string CancelCommand = "finance.dbs.cancel";
    /// <summary>The DBS line currency is one of the bank credit plan's Settings money currencies (the same bank-credit source).</summary>
    public const string CurrencyOperation = FinanceCreditAccountService.PlanMoneyOperation;
    private const string LineEntity = "Finance.DbsLine";
    private const string ProposalEntity = "Finance.DbsProposal";
    private const string AssignmentEntity = "Finance.DbsAssignment";
    private const int IdentityMaximumLength = 128;
    private const int ReasonMaximumLength = 1000;
    private const int AmountMaximumLength = 64;
    private const int ReferenceMaximumLength = 128;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ReadResult<FinanceDbsWorkspaceV1>> WorkspaceAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new ReadResult<FinanceDbsWorkspaceV1>(refused, null);
        var lines = await database.DbsLines.AsNoTracking().OrderBy(x => x.Direction).ThenBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var open = await OpenAssignmentsAsync(lines.Select(x => x.Id).ToArray(), cancellationToken);
        var pending = await database.DbsProposals.AsNoTracking().Where(x => x.Status == FinanceDbsStates.Proposed)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new ReadResult<FinanceDbsWorkspaceV1>(late, null);
        var views = new List<FinanceDbsLineViewV1>();
        foreach (var line in lines)
        {
            if (LineView(line, open.Where(x => x.LineId == line.Id)) is not { } view) return new ReadResult<FinanceDbsWorkspaceV1>(ReadOutcome.Unavailable, null);
            views.Add(view);
        }
        // DBS-2: the proposal form's currency list is the same candidate read the proposal is checked against. A caller Settings
        // refuses gets none (the proposal would be refused too); an unavailable Settings makes the workspace unavailable.
        IReadOnlyList<FinanceDbsCurrencyV1> currencyViews;
        try
        {
            currencyViews = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                    await currencies.GetMoneyCurrencyCandidatesAsync(CurrencyOperation, cancellationToken))
                .Select(x => new FinanceDbsCurrencyV1(x.CurrencyId, x.Code, x.DisplayLabel)).ToArray();
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_access_denied")
        {
            currencyViews = [];
        }
        catch (SettingsPrerequisiteException)
        {
            return new ReadResult<FinanceDbsWorkspaceV1>(ReadOutcome.Unavailable, null);
        }
        if (await ReadFenceAsync(context, cancellationToken) is { } fenced) return new ReadResult<FinanceDbsWorkspaceV1>(fenced, null);
        return new ReadResult<FinanceDbsWorkspaceV1>(ReadOutcome.Found, new FinanceDbsWorkspaceV1(views,
            pending.Select(x => ProposalView(x, context)).ToArray(), currencyViews, []));
    }

    public async Task<ReadResult<FinanceDbsLineDetailV1>> LineAsync(FinanceContext context, Guid lineId,
        CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new ReadResult<FinanceDbsLineDetailV1>(refused, null);
        var line = await database.DbsLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == lineId, cancellationToken);
        var assignments = line is null ? [] : await database.DbsAssignments.AsNoTracking().Where(x => x.LineId == lineId)
            .OrderBy(x => x.Status).ThenBy(x => x.DueDate).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var proposals = line is null ? [] : await database.DbsProposals.AsNoTracking().Where(x => x.LineId == lineId)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var used = line is null ? [] : await OpenAssignmentsAsync([line.Id], cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new ReadResult<FinanceDbsLineDetailV1>(late, null);
        if (line is null) return new ReadResult<FinanceDbsLineDetailV1>(ReadOutcome.NotFound, null);
        if (LineView(line, used) is not { } view)
            return new ReadResult<FinanceDbsLineDetailV1>(ReadOutcome.Unavailable, null);
        var (items, settlements, truncated) = await CandidatesAsync(context, line, assignments, cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } fenced) return new ReadResult<FinanceDbsLineDetailV1>(fenced, null);
        return new ReadResult<FinanceDbsLineDetailV1>(ReadOutcome.Found, new FinanceDbsLineDetailV1(view, assignments.Select(AssignmentView).ToArray(),
            proposals.Select(x => ProposalView(x, context)).ToArray(), items, settlements, truncated, [],
            used.Select(x => x.Id).Order().ToArray()));
    }

    /// <summary>
    /// DBS-2: what the assign and settle commands would accept on this line now, for a caller who may run them. The commands
    /// check every rule again; this read only spares the screen from guessing ids. Same rules as <c>AssignCoreAsync</c> and
    /// <c>CloseCoreAsync</c>: an open item of the line's direction, currency (and counterparty account when the line names one)
    /// with no live assignment; an active allocation on an assignment's item, for its amount, made after it, from a bank
    /// movement and not already settling another assignment.
    /// </summary>
    private async Task<(IReadOnlyList<FinanceDbsAssignableItemV1> Items, IReadOnlyList<FinanceDbsSettlementCandidateV1> Settlements,
        bool Truncated)> CandidatesAsync(FinanceContext context, FinanceDbsLineRow line,
        IReadOnlyList<FinanceDbsAssignmentRow> assignments, CancellationToken cancellationToken)
    {
        if (await permissions.CheckAsync(context, FinanceAction.ProposeDbs, null, cancellationToken) != PermissionDecision.Allowed)
            return ([], [], false);
        const int maximum = FinanceDbsLineDetailLimitsV1.MaximumCandidates;
        var truncated = false;
        var items = new List<FinanceDbsAssignableItemV1>();
        if (line.Status == FinanceDbsStates.LineActive)
        {
            var direction = line.Direction == FinanceDbsStates.Collection
                ? FinanceOpenItemDirectionCodes.Receivable : FinanceOpenItemDirectionCodes.Payable;
            var query = database.OpenItems.AsNoTracking().Where(x => x.Status == FinanceOpenItemStatuses.Open
                && x.Direction == direction && x.CurrencyId == line.CurrencyId);
            if (line.CounterpartyCompanyAccountId is { } account)
                query = query.Where(x => x.CompanyAccountId == account && x.PartyId == line.CounterpartyPartyId);
            query = query.Where(x => !database.DbsAssignments.Any(a => a.OpenItemId == x.Id
                && (a.Status == FinanceDbsStates.AssignmentOpen || (a.Status == FinanceDbsStates.AssignmentSettled
                    && !database.Allocations.Any(z => z.Id == a.SettlementAllocationId && z.Status == FinanceAllocationStatuses.Active)
                    && !database.PaymentAllocations.Any(z => z.Id == a.SettlementAllocationId && z.Status == FinanceAllocationStatuses.Active)))));
            var rows = await query.OrderBy(x => x.DueOn).ThenBy(x => x.Id).Take(maximum + 1).ToListAsync(cancellationToken);
            truncated = rows.Count > maximum;
            foreach (var row in rows.Take(maximum))
            {
                if (!FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var outstanding)) continue;
                if (outstanding.Text == "0") continue;
                items.Add(new FinanceDbsAssignableItemV1(row.Id, row.PartyId, row.CompanyAccountId, outstanding.Text, row.DueOn,
                    row.EconomicDate, row.Version.ToString(CultureInfo.InvariantCulture)));
            }
        }
        var settlements = new List<FinanceDbsSettlementCandidateV1>();
        var used = database.DbsAssignments.Where(x => x.SettlementAllocationId != null).Select(x => x.SettlementAllocationId);
        foreach (var assignment in assignments)
        {
            if (assignment.Status != FinanceDbsStates.AssignmentOpen && !await StaleSettlementAsync(assignment, cancellationToken)) continue;
            IReadOnlyList<(Guid Id, string Amount, DateTimeOffset At)> found;
            if (line.Direction == FinanceDbsStates.Collection)
                found = (await database.Allocations.AsNoTracking().Where(x => x.OpenItemId == assignment.OpenItemId
                        && x.Status == FinanceAllocationStatuses.Active && x.CreatedAtUtc >= assignment.CreatedAtUtc && !used.Contains(x.Id)
                        && database.ReceiptDrafts.Any(r => r.Id == x.SourceId && r.TreasuryKind == TreasuryKinds.Bank))
                    .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(maximum + 1).ToListAsync(cancellationToken))
                    .Select(x => (x.Id, FinanceAllocationSides.ItemAmount(x), x.CreatedAtUtc)).ToArray();
            else
                found = (await database.PaymentAllocations.AsNoTracking().Where(x => x.OpenItemId == assignment.OpenItemId
                        && x.Status == FinanceAllocationStatuses.Active && x.CreatedAtUtc >= assignment.CreatedAtUtc && !used.Contains(x.Id)
                        && database.ManualBankPayments.Any(p => p.Id == x.PaymentId && p.TreasuryKind == TreasuryKinds.Bank))
                    .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(maximum + 1).ToListAsync(cancellationToken))
                    .Select(x => (x.Id, FinanceAllocationSides.ItemAmount(x), x.CreatedAtUtc)).ToArray();
            truncated |= found.Count > maximum;
            foreach (var (id, amount, at) in found.Take(maximum))
            {
                if (!FinanceExactDecimalText.Equal(amount, assignment.AmountText)) continue;
                // #1494 review A P3: truncated only when a matching candidate is actually left out.
                if (settlements.Count == maximum) { truncated = true; break; }
                settlements.Add(new FinanceDbsSettlementCandidateV1(assignment.Id, id, assignment.AmountText, at));
            }
        }
        return (items, settlements, truncated);
    }

    public async Task<FinanceDbsCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinanceDbsLineV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposeDbs, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || !ValidProposal(request))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => ProposeCoreAsync(context, metadata, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public Task<FinanceDbsCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: true, cancellationToken);

    public Task<FinanceDbsCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: false, cancellationToken);

    public async Task<FinanceDbsCommandResultV1> AssignAsync(FinanceContext context, CommandMetadata metadata,
        AssignFinanceDbsV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposeDbs, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.AssignmentId == Guid.Empty || request.LineId == Guid.Empty
            || request.OpenItemId == Guid.Empty || !Version(request.OpenItemExpectedVersion, out _)
            || !Amount(request.Amount) || request.DueDate == default
            || (request.Reference is not null && !Text(request.Reference, ReferenceMaximumLength)))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => AssignCoreAsync(context, metadata, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public async Task<FinanceDbsCommandResultV1> SettleAsync(FinanceContext context, CommandMetadata metadata,
        Guid assignmentId, SettleFinanceDbsAssignmentV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposeDbs, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || assignmentId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || request.AllocationId == Guid.Empty)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => CloseCoreAsync(context, metadata, SettleCommand, assignmentId, request.ExpectedVersion, request, request.AllocationId,
                null, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public async Task<FinanceDbsCommandResultV1> CancelAsync(FinanceContext context, CommandMetadata metadata,
        Guid assignmentId, CancelFinanceDbsAssignmentV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposeDbs, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || assignmentId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || !Text(request.Reason, ReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => CloseCoreAsync(context, metadata, CancelCommand, assignmentId, request.ExpectedVersion, request, null,
                request.Reason, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> ProposeCoreAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinanceDbsLineV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(ProposeCommand, request);
        if (await PriorAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeDbs, cancellationToken) is { } prior)
            return prior;
        if (await database.DbsProposals.AsNoTracking().AnyAsync(x => x.Id == request.ProposalId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict);
        FinanceDbsProposalRow row;
        if (request.Kind == FinanceDbsProposalKindV1.Open)
        {
            if (await database.DbsLines.AsNoTracking().AnyAsync(x => x.Id == request.LineId, cancellationToken))
                return Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict);
            if (await CurrencyAsync(context, request.CurrencyId!.Value, FinanceAction.ProposeDbs, cancellationToken) is { } currency)
                return currency;
            if (await PartyAsync(context, request.BankPartyId!.Value, request.BankCompanyAccountId!.Value, cancellationToken) is { } bank)
                return bank;
            if (request.CounterpartyPartyId is { } counterparty
                && await PartyAsync(context, counterparty, request.CounterpartyCompanyAccountId!.Value, cancellationToken) is { } other)
                return other;
            var direction = (int)request.Direction!.Value;
            var counterpartyAccount = request.CounterpartyCompanyAccountId;
            if (await database.DbsLines.AsNoTracking().AnyAsync(x => x.Status == FinanceDbsStates.LineActive
                    && x.BankCompanyAccountId == request.BankCompanyAccountId && x.Direction == direction
                    && x.CounterpartyCompanyAccountId == counterpartyAccount && x.CurrencyId == request.CurrencyId, cancellationToken))
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineExists);
            row = NewProposal(context, request, direction, request.BankPartyId!.Value, request.BankCompanyAccountId!.Value,
                request.CounterpartyPartyId, request.CounterpartyCompanyAccountId, request.CurrencyId!.Value, null);
        }
        else
        {
            var line = await database.DbsLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.LineId, cancellationToken);
            if (line is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotFound);
            Version(request.LineExpectedVersion, out var expected);
            if (line.Version != expected)
                return await TerminalAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeDbs,
                    Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), cancellationToken);
            if (line.Status != FinanceDbsStates.LineActive)
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotActive);
            row = NewProposal(context, request, line.Direction, line.BankPartyId, line.BankCompanyAccountId, line.CounterpartyPartyId,
                line.CounterpartyCompanyAccountId, line.CurrencyId, expected);
        }
        if (await database.DbsProposals.AsNoTracking().AnyAsync(x => x.Status == FinanceDbsStates.Proposed && x.LineId == request.LineId,
                cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AlreadyPending);
        database.DbsProposals.Add(row);
        var result = new FinanceDbsCommandResultV1(CommandOutcome.Succeeded, null, ProposalView(row, context),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, ProposeCommand, payload, result);
        Audit(context, metadata, envelopes.Propose, ProposalEntity, row.Id, "finance.dbs.proposed.v1", "Propose", null, row.Version,
            "{}", JsonSerializer.Serialize(ProposalView(row, context) with { IsOwnProposal = false }, Json), null,
            "DBS hattı önerildi; onaya kadar hat değişmez");
        return await SaveAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeDbs, result, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, bool approve, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApproveDbs, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || proposalId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || (request.Reason is not null && !Text(request.Reason, ReasonMaximumLength)) || (!approve && request.Reason is null))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => DecideCoreAsync(context, metadata, proposalId, request, approve, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> DecideCoreAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceDbsProposalV1 request, bool approve, CancellationToken cancellationToken)
    {
        var command = approve ? ApproveCommand : RejectCommand;
        var payload = PayloadHash(command, new { proposalId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ApproveDbs, cancellationToken) is { } prior) return prior;
        var row = await database.DbsProposals.SingleOrDefaultAsync(x => x.Id == proposalId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ProposalNotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveDbs,
                Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), cancellationToken);
        if (row.Status != FinanceDbsStates.Proposed)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveDbs,
                Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.NotPending), cancellationToken);
        // The preparer never approves; a proposer may still reject (withdraw) their own proposal.
        if (approve && string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, FinanceDbsCodesV1.ApproverIsProposer);
        var now = clock.GetUtcNow();
        var before = JsonSerializer.Serialize(ProposalView(row, context) with { IsOwnProposal = false }, Json);
        var versionBefore = row.Version;
        FinanceDbsLineRow? line = null;
        if (approve)
        {
            if (row.Kind == FinanceDbsStates.Open)
            {
                if (await database.DbsLines.AsNoTracking().AnyAsync(x => x.Id == row.LineId || (x.Status == FinanceDbsStates.LineActive
                        && x.BankCompanyAccountId == row.BankCompanyAccountId && x.Direction == row.Direction
                        && x.CounterpartyCompanyAccountId == row.CounterpartyCompanyAccountId && x.CurrencyId == row.CurrencyId),
                        cancellationToken))
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineExists);
                line = new FinanceDbsLineRow
                {
                    Id = row.LineId, CompanyId = context.CompanyId, Direction = row.Direction, BankPartyId = row.BankPartyId,
                    BankCompanyAccountId = row.BankCompanyAccountId, CounterpartyPartyId = row.CounterpartyPartyId,
                    CounterpartyCompanyAccountId = row.CounterpartyCompanyAccountId, CurrencyId = row.CurrencyId,
                    LimitAmountText = row.LimitAmountText!, Status = FinanceDbsStates.LineActive, CreatedBy = context.ActorId,
                    CreatedAtUtc = now, UpdatedBy = context.ActorId, UpdatedAtUtc = now, Version = 1,
                };
                database.DbsLines.Add(line);
            }
            else
            {
                line = await database.DbsLines.SingleOrDefaultAsync(x => x.Id == row.LineId, cancellationToken);
                if (line is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
                if (line.Version != row.LineExpectedVersion)
                    return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveDbs,
                        Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), cancellationToken);
                if (line.Status != FinanceDbsStates.LineActive)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotActive);
                if (row.Kind == FinanceDbsStates.Close)
                {
                    // A line with open assignments stays: cancel or settle them first (usage would otherwise vanish).
                    if ((await OpenAssignmentsAsync([line.Id], cancellationToken)).Count != 0)
                        return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineHasOpenAssignments);
                    line.Status = FinanceDbsStates.LineClosed;
                }
                else line.LimitAmountText = row.LimitAmountText!;
                line.UpdatedBy = context.ActorId;
                line.UpdatedAtUtc = now;
                line.Version = checked(line.Version + 1);
            }
            row.Status = FinanceDbsStates.Approved;
        }
        else row.Status = FinanceDbsStates.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = request.Reason;
        row.Version = checked(row.Version + 1);
        var open = line is null ? [] : await OpenAssignmentsAsync([line.Id], cancellationToken);
        var lineView = line is null ? null : LineView(line, open);
        if (line is not null && lineView is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        var result = new FinanceDbsCommandResultV1(CommandOutcome.Succeeded, null, ProposalView(row, context), lineView,
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, command, payload, result);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = row.ProposedBy,
            decidedBy = context.ActorId,
            decision = approve ? "approved" : "rejected",
        }, Json);
        Audit(context, metadata, envelopes.Approve, ProposalEntity, row.Id, approve ? "finance.dbs.approved.v1" : "finance.dbs.rejected.v1",
            approve ? "Approve" : "Reject", versionBefore, row.Version, before,
            JsonSerializer.Serialize(ProposalView(row, context) with { IsOwnProposal = false }, Json), approval,
            approve ? "DBS önerisi onaylandı; hat güncellendi" : "DBS önerisi reddedildi; hat değişmedi");
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApproveDbs, result, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> AssignCoreAsync(FinanceContext context, CommandMetadata metadata,
        AssignFinanceDbsV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(AssignCommand, request);
        if (await PriorAsync(context, metadata, AssignCommand, payload, FinanceAction.ProposeDbs, cancellationToken) is { } prior)
            return prior;
        if (await database.DbsAssignments.AsNoTracking().AnyAsync(x => x.Id == request.AssignmentId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict);
        var line = await database.DbsLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.LineId, cancellationToken);
        if (line is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotFound);
        if (line.Status != FinanceDbsStates.LineActive)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.LineNotActive);
        var item = await database.OpenItems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.OpenItemId, cancellationToken);
        if (item is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemNotFound);
        Version(request.OpenItemExpectedVersion, out var itemVersion);
        if (item.Version != itemVersion)
            return await TerminalAsync(context, metadata, AssignCommand, payload, FinanceAction.ProposeDbs,
                Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), cancellationToken);
        var expectedDirection = line.Direction == FinanceDbsStates.Collection
            ? FinanceOpenItemDirectionCodes.Receivable : FinanceOpenItemDirectionCodes.Payable;
        if (item.Direction != expectedDirection)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemDirectionMismatch);
        if (item.Status != FinanceOpenItemStatuses.Open)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemNotOpen);
        if (line.CounterpartyCompanyAccountId is { } account && (item.CompanyAccountId != account || item.PartyId != line.CounterpartyPartyId))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemAccountMismatch);
        if (item.CurrencyId != line.CurrencyId)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemCurrencyMismatch);
        FinanceExactDecimalText.TryParsePositive(request.Amount, out var amount);
        if (!FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding)
            || amount.CompareTo(outstanding) > 0)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AmountExceedsOutstanding);
        if (item.EconomicDate is { } itemDay && request.DueDate < itemDay)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.DueBeforeItem);
        // One live assignment per item: an open one, or a settled one whose settling allocation was released (review A P2).
        if (await database.DbsAssignments.AsNoTracking().AnyAsync(x => x.OpenItemId == item.Id
                && (x.Status == FinanceDbsStates.AssignmentOpen || (x.Status == FinanceDbsStates.AssignmentSettled
                    && !database.Allocations.Any(a => a.Id == x.SettlementAllocationId && a.Status == FinanceAllocationStatuses.Active)
                    && !database.PaymentAllocations.Any(a => a.Id == x.SettlementAllocationId && a.Status == FinanceAllocationStatuses.Active))),
                cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.ItemAlreadyAssigned);
        var now = clock.GetUtcNow();
        var row = new FinanceDbsAssignmentRow
        {
            Id = request.AssignmentId, CompanyId = context.CompanyId, LineId = line.Id, OpenItemId = item.Id, AmountText = amount.Text,
            DueDate = request.DueDate, Reference = request.Reference, Status = FinanceDbsStates.AssignmentOpen,
            CreatedBy = context.ActorId, CreatedAtUtc = now, Version = 1,
        };
        database.DbsAssignments.Add(row);
        var open = await OpenAssignmentsAsync([line.Id], cancellationToken);
        var lineView = LineView(line, open.Append(row));
        if (lineView is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        var result = new FinanceDbsCommandResultV1(CommandOutcome.Succeeded, null, null, lineView, AssignmentView(row),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, AssignCommand, payload, result);
        Audit(context, metadata, envelopes.Propose, AssignmentEntity, row.Id, "finance.dbs.assigned.v1", "Assign", null, row.Version, "{}",
            JsonSerializer.Serialize(AssignmentView(row), Json), null,
            lineView.ExceedsLimit ? "Açık kalem DBS'ye yansıtıldı; hat limiti aşıldı (uyarı)" : "Açık kalem DBS'ye yansıtıldı");
        return await SaveAsync(context, metadata, AssignCommand, payload, FinanceAction.ProposeDbs, result, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> CloseCoreAsync<T>(FinanceContext context, CommandMetadata metadata, string command,
        Guid assignmentId, string expectedVersion, T request, Guid? allocationId, string? reason, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(command, new { assignmentId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ProposeDbs, cancellationToken) is { } prior) return prior;
        var row = await database.DbsAssignments.SingleOrDefaultAsync(x => x.Id == assignmentId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AssignmentNotFound);
        Version(expectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ProposeDbs,
                Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.VersionConflict), cancellationToken);
        // Review A (#1470 86725de) P2: a settled assignment whose settling allocation was released is open again: a new bank
        // allocation re-settles it, or it is cancelled. Any other closed assignment stays closed.
        if (row.Status != FinanceDbsStates.AssignmentOpen && !await StaleSettlementAsync(row, cancellationToken))
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ProposeDbs,
                Refused(context, CommandOutcome.VersionConflict, FinanceDbsCodesV1.AssignmentNotOpen), cancellationToken);
        var line = await database.DbsLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == row.LineId, cancellationToken);
        if (line is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        if (allocationId is { } allocation)
        {
            // DEC-FIN-008: only the allocation that recorded the bank's payment on this item, for this amount, settles it:
            // made after the assignment (review B P1) and from a bank receipt or bank payment, never a cash movement.
            string? allocated;
            DateTimeOffset allocatedAt;
            int? treasuryKind;
            if (line.Direction == FinanceDbsStates.Collection)
            {
                var receipt = await database.Allocations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == allocation, cancellationToken);
                allocated = receipt is { Status: FinanceAllocationStatuses.Active } && receipt.OpenItemId == row.OpenItemId
                    ? FinanceAllocationSides.ItemAmount(receipt) : receipt is null ? null : string.Empty;
                allocatedAt = receipt?.CreatedAtUtc ?? default;
                treasuryKind = receipt is null ? null : await database.ReceiptDrafts.AsNoTracking().Where(x => x.Id == receipt.SourceId)
                    .Select(x => (int?)x.TreasuryKind).SingleOrDefaultAsync(cancellationToken);
            }
            else
            {
                var payment = await database.PaymentAllocations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == allocation, cancellationToken);
                allocated = payment is { Status: FinanceAllocationStatuses.Active } && payment.OpenItemId == row.OpenItemId
                    ? FinanceAllocationSides.ItemAmount(payment) : payment is null ? null : string.Empty;
                allocatedAt = payment?.CreatedAtUtc ?? default;
                treasuryKind = payment is null ? null : await database.ManualBankPayments.AsNoTracking().Where(x => x.Id == payment.PaymentId)
                    .Select(x => (int?)x.TreasuryKind).SingleOrDefaultAsync(cancellationToken);
            }
            if (allocated is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AllocationNotFound);
            if (allocated.Length == 0 || !FinanceExactDecimalText.Equal(allocated, row.AmountText))
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AllocationMismatch);
            if (allocatedAt < row.CreatedAtUtc)
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AllocationBeforeAssignment);
            if (treasuryKind != TreasuryKinds.Bank)
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AllocationNotBank);
            if (await database.DbsAssignments.AsNoTracking().AnyAsync(x => x.SettlementAllocationId == allocation, cancellationToken))
                return Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.AllocationMismatch);
        }
        var now = clock.GetUtcNow();
        var before = JsonSerializer.Serialize(AssignmentView(row), Json);
        var versionBefore = row.Version;
        row.Status = allocationId is null ? FinanceDbsStates.AssignmentCancelled : FinanceDbsStates.AssignmentSettled;
        row.SettlementAllocationId = allocationId;
        row.CancelReason = reason;
        row.ClosedBy = context.ActorId;
        row.ClosedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var open = await OpenAssignmentsAsync([line.Id], cancellationToken);
        var lineView = LineView(line, open.Where(x => x.Id != row.Id));
        if (lineView is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        var result = new FinanceDbsCommandResultV1(CommandOutcome.Succeeded, null, null, lineView, AssignmentView(row),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, command, payload, result);
        Audit(context, metadata, envelopes.Propose, AssignmentEntity, row.Id,
            allocationId is null ? "finance.dbs.cancelled.v1" : "finance.dbs.settled.v1", allocationId is null ? "Cancel" : "Settle",
            versionBefore, row.Version, before, JsonSerializer.Serialize(AssignmentView(row), Json), null,
            allocationId is null ? "DBS yansıtması iptal edildi; hat kullanımı geri geldi"
                : "DBS yansıtması banka ödemesinin dağıtımıyla kapandı");
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ProposeDbs, result, cancellationToken);
    }

    private FinanceDbsProposalRow NewProposal(FinanceContext context, ProposeFinanceDbsLineV1 request, int direction, Guid bankParty,
        Guid bankAccount, Guid? counterpartyParty, Guid? counterpartyAccount, Guid currency, long? expected) => new FinanceDbsProposalRow()
    {
        Id = request.ProposalId, CompanyId = context.CompanyId, LineId = request.LineId, Kind = (int)request.Kind,
        Direction = direction, BankPartyId = bankParty, BankCompanyAccountId = bankAccount, CounterpartyPartyId = counterpartyParty,
        CounterpartyCompanyAccountId = counterpartyAccount, CurrencyId = currency, LineExpectedVersion = expected,
        LimitAmountText = request.Kind == FinanceDbsProposalKindV1.Close ? null : Canonical(request.LimitAmount!),
        Reason = request.Reason, Status = FinanceDbsStates.Proposed, ProposedBy = context.ActorId,
        ProposedAtUtc = clock.GetUtcNow(), Version = 1,
    };

    private static string Canonical(string amount)
    {
        FinanceExactDecimalText.TryParsePositive(amount, out var parsed);
        return parsed.Text;
    }

    private static bool ValidProposal(ProposeFinanceDbsLineV1 request)
    {
        if (request.ProposalId == Guid.Empty || request.LineId == Guid.Empty || !Enum.IsDefined(request.Kind)
            || !Text(request.Reason, ReasonMaximumLength)) return false;
        return request.Kind switch
        {
            FinanceDbsProposalKindV1.Open => request.LineExpectedVersion is null && request.Direction is { } direction
                && Enum.IsDefined(direction) && request.BankPartyId is { } bank && bank != Guid.Empty
                && request.BankCompanyAccountId is { } bankAccount && bankAccount != Guid.Empty
                && request.CurrencyId is { } currency && currency != Guid.Empty && Amount(request.LimitAmount)
                && (request.CounterpartyPartyId is null) == (request.CounterpartyCompanyAccountId is null)
                && request.CounterpartyPartyId != Guid.Empty && request.CounterpartyCompanyAccountId != Guid.Empty
                // FNS-D3 collection: the customer's line names the customer account; a payment line may name a supplier.
                && (direction == FinanceDbsDirectionV1.Payment || request.CounterpartyPartyId is not null),
            FinanceDbsProposalKindV1.ChangeLimit => Version(request.LineExpectedVersion, out _) && Amount(request.LimitAmount)
                && LineFieldsAbsent(request),
            FinanceDbsProposalKindV1.Close => Version(request.LineExpectedVersion, out _) && request.LimitAmount is null
                && LineFieldsAbsent(request),
            _ => false,
        };
    }

    private static bool LineFieldsAbsent(ProposeFinanceDbsLineV1 request) => request.Direction is null && request.BankPartyId is null
        && request.BankCompanyAccountId is null && request.CounterpartyPartyId is null && request.CounterpartyCompanyAccountId is null
        && request.CurrencyId is null;

    /// <summary>A settled assignment whose settling allocation is no longer active (released or cancelled afterwards).</summary>
    private async Task<bool> StaleSettlementAsync(FinanceDbsAssignmentRow row, CancellationToken cancellationToken) =>
        row.Status == FinanceDbsStates.AssignmentSettled && row.SettlementAllocationId is { } allocation
        && !await database.Allocations.AsNoTracking().AnyAsync(a => a.Id == allocation && a.Status == FinanceAllocationStatuses.Active,
            cancellationToken)
        && !await database.PaymentAllocations.AsNoTracking().AnyAsync(a => a.Id == allocation
            && a.Status == FinanceAllocationStatuses.Active, cancellationToken);

    /// <summary>
    /// The assignments that use a line's limit: the open ones and (review A/B P2) a settled one whose settling allocation was
    /// released afterwards, since the bank's payment is then no longer recorded on the item.
    /// </summary>
    private async Task<List<FinanceDbsAssignmentRow>> OpenAssignmentsAsync(Guid[] lineIds, CancellationToken cancellationToken) =>
        lineIds.Length == 0 ? [] : await database.DbsAssignments.AsNoTracking()
            .Where(x => lineIds.Contains(x.LineId) && (x.Status == FinanceDbsStates.AssignmentOpen
                || (x.Status == FinanceDbsStates.AssignmentSettled
                    && !database.Allocations.Any(a => a.Id == x.SettlementAllocationId && a.Status == FinanceAllocationStatuses.Active)
                    && !database.PaymentAllocations.Any(a => a.Id == x.SettlementAllocationId && a.Status == FinanceAllocationStatuses.Active))))
            .ToListAsync(cancellationToken);

    /// <summary>Usage and remaining limit; null when a stored figure is not exact decimal text (fail-closed).</summary>
    internal static FinanceDbsLineViewV1? LineView(FinanceDbsLineRow line, IEnumerable<FinanceDbsAssignmentRow> openAssignments)
    {
        if (!FinanceExactDecimalText.TryParsePositive(line.LimitAmountText, out var limit)
            || !FinanceExactDecimalText.TryParseNonNegative("0", out var used)) return null;
        var count = 0;
        DateOnly? next = null;
        foreach (var assignment in openAssignments)
        {
            if (assignment.LineId != line.Id || assignment.Status is not (FinanceDbsStates.AssignmentOpen or FinanceDbsStates.AssignmentSettled)
                || !FinanceExactDecimalText.TryParsePositive(assignment.AmountText, out var amount)) return null;
            used = used.Add(amount);
            count++;
            if (next is null || assignment.DueDate < next) next = assignment.DueDate;
        }
        var exceeds = used.CompareTo(limit) > 0;
        var remaining = exceeds ? "-" + used.Subtract(limit).Text : limit.Subtract(used).Text;
        return new FinanceDbsLineViewV1(line.Id, line.CompanyId, (FinanceDbsDirectionV1)line.Direction, line.BankPartyId,
            line.BankCompanyAccountId, line.CounterpartyPartyId, line.CounterpartyCompanyAccountId, line.CurrencyId, limit.Text,
            used.Text, remaining, exceeds, count, next, (FinanceDbsLineStatusV1)line.Status,
            line.Version.ToString(CultureInfo.InvariantCulture));
    }

    internal static FinanceDbsProposalViewV1 ProposalView(FinanceDbsProposalRow row, FinanceContext context) => new FinanceDbsProposalViewV1(row.Id,
        row.CompanyId, row.LineId, (FinanceDbsProposalKindV1)row.Kind, (FinanceDbsDirectionV1)row.Direction, row.BankPartyId,
        row.BankCompanyAccountId, row.CounterpartyPartyId, row.CounterpartyCompanyAccountId, row.CurrencyId, row.LimitAmountText,
        row.LineExpectedVersion?.ToString(CultureInfo.InvariantCulture), row.Reason, (FinanceDbsProposalStatusV1)row.Status,
        string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal), row.ProposedAtUtc, row.DecidedAtUtc,
        row.DecisionReason, row.Version.ToString(CultureInfo.InvariantCulture));

    internal static FinanceDbsAssignmentViewV1 AssignmentView(FinanceDbsAssignmentRow row) => new FinanceDbsAssignmentViewV1(row.Id, row.CompanyId, row.LineId,
        row.OpenItemId, row.AmountText, row.DueDate, row.Reference, (FinanceDbsAssignmentStatusV1)row.Status,
        row.SettlementAllocationId, row.CancelReason, row.CreatedAtUtc, row.ClosedAtUtc,
        row.Version.ToString(CultureInfo.InvariantCulture));

    private async Task<FinanceDbsCommandResultV1?> CurrencyAsync(FinanceContext context, Guid currencyId, FinanceAction action,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> candidates;
        try
        {
            candidates = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                await currencies.GetMoneyCurrencyCandidatesAsync(CurrencyOperation, cancellationToken));
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, cancellationToken) is { } fenced) return Refused(context, fenced);
            return exception.Code == "settings_access_denied" ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        }
        if (await FenceAsync(context, action, cancellationToken) is { } after) return Refused(context, after);
        return candidates.Any(x => x.CurrencyId == currencyId) ? null
            : Refused(context, CommandOutcome.ValidationFailed, "currency_not_a_candidate");
    }

    /// <summary>The bank's or the counterparty's party account, read through Counterparty ownership (fail-closed).</summary>
    private async Task<FinanceDbsCommandResultV1?> PartyAsync(FinanceContext context, Guid partyId, Guid accountId,
        CancellationToken cancellationToken)
    {
        if (parties is null) return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        FinanceCreditLenderAnswerV1? answer;
        try { answer = await parties.ReadAsync(context.CompanyId, partyId, accountId, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException) { answer = null; }
        if (await FenceAsync(context, FinanceAction.ProposeDbs, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (answer is null || answer.CompanyId != context.CompanyId || answer.PartyId != partyId
            || answer.CompanyPartyAccountId != accountId || answer.Status == FinanceCreditLenderStatusV1.Unavailable)
            return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable);
        return answer.Status == FinanceCreditLenderStatusV1.Available ? null
            : Refused(context, CommandOutcome.ValidationFailed, FinanceDbsCodesV1.BankNotAvailable);
    }

    private async Task<FinanceDbsCommandResultV1?> PriorAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var key = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await database.DbsCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.KeyHash == key, cancellationToken);
        if (prior is null) return null;
        if (await FenceAsync(context, action, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(context, CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceDbsCommandResultV1>(prior.ResultJson, Json) ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException) { return Refused(context, CommandOutcome.Unavailable, FinanceDbsCodesV1.Unavailable); }
    }

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payload,
        FinanceDbsCommandResultV1 result) =>
        database.DbsCommands.Add(new FinanceDbsCommandRow
        {
            CompanyId = context.CompanyId, CommandName = command, KeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId, PayloadHash = payload, ResultJson = JsonSerializer.Serialize(result, Json),
        });

    private async Task<FinanceDbsCommandResultV1> TerminalAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, FinanceDbsCommandResultV1 refusal, CancellationToken cancellationToken)
    {
        // A state refusal is durable: the same key replays it rather than deciding again.
        database.ChangeTracker.Clear();
        AddCommand(context, metadata, command, payload, refusal);
        return await SaveAsync(context, metadata, command, payload, action, refusal, cancellationToken);
    }

    private async Task<FinanceDbsCommandResultV1> SaveAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, FinanceDbsCommandResultV1 result, CancellationToken cancellationToken)
    {
        // Measure the permission again immediately before the write; a revoked grant persists nothing.
        if (await FenceAsync(context, action, cancellationToken) is { } fenced)
        {
            database.ChangeTracker.Clear();
            return Refused(context, fenced);
        }
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, command, payload, action, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, "concurrent_change");
        }
        return result;
    }

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, string entity, Guid id,
        string eventType, string operation, long? versionBefore, long versionAfter, string before, string after,
        string? approvalContextJson, string reason) =>
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventType, entity, id.ToString("D"), operation, versionBefore,
            versionAfter, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes, before, after, reason,
            approvalContextJson, AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress,
            envelope.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    /// <summary>Every command needs its own name plus the party ledger amount reads (lines show amounts of party items).</summary>
    private async Task<CommandOutcome?> FenceAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return CommandOutcome.Denied;
        foreach (var required in new[] { action, FinanceAction.ReadDbs, FinanceAction.ReadPartyLedger, FinanceAction.ReadPartyLedgerAmount }
                     .Distinct())
        {
            var decision = await permissions.CheckAsync(context, required, null, cancellationToken);
            if (!Same(context)) return CommandOutcome.Denied;
            if (decision != PermissionDecision.Allowed)
                return decision == PermissionDecision.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable;
        }
        return null;
    }

    private async Task<ReadOutcome?> ReadFenceAsync(FinanceContext context, CancellationToken cancellationToken) =>
        await FenceAsync(context, FinanceAction.ReadDbs, cancellationToken) switch
        {
            null => null,
            CommandOutcome.Denied => ReadOutcome.Denied,
            _ => ReadOutcome.Unavailable,
        };

    private bool Same(FinanceContext context) => context is not null && company.IsResolved
        && company.CompanyId == context.CompanyId && context.CompanyId != Guid.Empty && user.IsAuthenticated
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId)
        && Text(context.ActorId, IdentityMaximumLength) && Text(context.CorrelationId, IdentityMaximumLength)
        && (context.CausationId is null || Text(context.CausationId, IdentityMaximumLength));

    private static bool Key(CommandMetadata? metadata) => metadata is not null && Text(metadata.IdempotencyKey, IdentityMaximumLength);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();

    private static bool Amount(string? value) =>
        value is { Length: > 0 and <= AmountMaximumLength } && FinanceExactDecimalText.TryParsePositive(value, out _);

    /// <summary>Canonical positive int64 text.</summary>
    private static bool Version(string? text, out long version)
    {
        version = 0;
        return text is { Length: > 0 and <= 19 } && text[0] != '0' && text.All(char.IsAsciiDigit)
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1;
    }

    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private static FinanceDbsCommandResultV1 Refused(FinanceContext context, CommandOutcome outcome, string? code = null) =>
        new FinanceDbsCommandResultV1(outcome, code, OriginalCorrelationId: context?.CorrelationId);
}

public sealed record FinanceDbsEnvelopes(FinanceAuditEnvelope Propose, FinanceAuditEnvelope Approve);
