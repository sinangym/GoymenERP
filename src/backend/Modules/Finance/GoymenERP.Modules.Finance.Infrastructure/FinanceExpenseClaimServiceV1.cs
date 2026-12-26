using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 / FNS-D142: the expense claim ("masraf beyanı"). An employee declares expense lines with
/// a receipt each; finance may enter a claim on behalf of an employee with no ERP user. This slice holds the draft, its
/// submission and its withdrawal; the decision and the payment preparation are separate slices.
/// <list type="bullet">
/// <item><b>Authority</b>: <see cref="FinanceExpenseClaimPermissionsV1.SubmitOwn"/> for the caller's own linked employee,
/// <see cref="FinanceExpenseClaimPermissionsV1.Manage"/> for any active employee (both company-wide, granted to no role);
/// measured fresh first and again before every save.</item>
/// <item><b>Lines</b>: an active Settings expense type; an active line/plant cost center only (FNS-D145, kural
/// 7872297477); an amount exact at the Settings money profile of <see cref="FinanceExpenseClaimMoneyV1.Operation"/> for the
/// currency and the spending date (never rounded; no profile means no amount); a receipt of THIS claim's vault owner,
/// required for every line at submission.</item>
/// <item><b>Every command</b>: one Idempotency-Key (the stored answer replays, another body under the key is an
/// idempotency conflict), the expected version for an existing claim, one SERIALIZABLE save with its receipt and one audit
/// event. A refusal changes nothing and is not stored. Nothing is deleted: a revision writes a new set of lines, a claim
/// is withdrawn.</item>
/// </list>
/// </summary>
public sealed partial class FinanceExpenseClaimServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    FinancePermissionPort permissions,
    IFinanceExpenseClaimEmployeePortV1 employees,
    IFinanceExpenseClaimReceiptPortV1 receipts,
    IFinanceExpenseItemCatalog expenseItems,
    ISettingsCostCenterReaderV1 costCenters,
    ISettingsPrerequisiteProvider settings,
    ISettingsFinanceApprovalPolicyProviderV1 approvals,
    IFinanceExpenseClaimCurrencyPortV1 currencies,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceOpeningCutoffDateReadPortV1? openingCutoff = null) : IFinanceExpenseClaimServiceV1
{
    private const string SaveCommand = "finance.expense-claim.save-draft.v1";
    private const string SubmitCommand = "finance.expense-claim.submit.v1";
    private const string WithdrawCommand = "finance.expense-claim.withdraw.v1";
    private const string ReturnCommand = "finance.expense-claim.return-to-draft.v1";
    private const string EntityType = "Finance.ExpenseClaim";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    // ---------------------------------------------------------------- reads

    public async Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimListViewV1>> ListAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return ReadRefused<FinanceExpenseClaimListViewV1>(refusal);
        Guid? own = null;
        if (!authority.CanManage)
        {
            var mine = await OwnEmployeeAsync(context, cancellationToken);
            if (mine.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable)
                return new(ReadOutcome.Unavailable, null);
            if (mine.Employee is null) return new(ReadOutcome.Found, new FinanceExpenseClaimListViewV1([]));
            own = mine.Employee.Id;
        }

        var rows = await database.ExpenseClaims.AsNoTracking()
            .Where(row => own == null || row.EmployeeId == own)
            .OrderByDescending(row => row.PreparedAtUtc).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var names = await EmployeeNamesAsync(context, rows.Select(row => row.EmployeeId), cancellationToken);
        if (names is null) return new(ReadOutcome.Unavailable, null);
        if (await LateRefusalAsync(context, authority, cancellationToken) is { } late) return ReadRefused<FinanceExpenseClaimListViewV1>(late);
        return new(ReadOutcome.Found, new FinanceExpenseClaimListViewV1(rows.Select(row =>
        {
            var name = names[row.EmployeeId];
            return new FinanceExpenseClaimSummaryV1(row.Id, row.EmployeeId, name.Code, name.Name, row.CurrencyId, Status(row.Status),
                row.TotalText, Text(row.Version), row.PreparedAtUtc);
        }).ToArray()));
    }

    public async Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimViewV1>> GetAsync(FinanceContext context, Guid claimId,
        CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return ReadRefused<FinanceExpenseClaimViewV1>(refusal);
        var row = await database.ExpenseClaims.AsNoTracking().SingleOrDefaultAsync(x => x.Id == claimId, cancellationToken);
        if (row is null) return new(ReadOutcome.NotFound, null);
        var access = await CanAccessAsync(context, authority, row, cancellationToken);
        if (access != ReadOutcome.Found) return new(access, null);
        var view = await ViewAsync(context, row, cancellationToken);
        if (await LateRefusalAsync(context, authority, cancellationToken) is { } late) return ReadRefused<FinanceExpenseClaimViewV1>(late);
        return view is null ? new(ReadOutcome.Unavailable, null) : new(ReadOutcome.Found, view);
    }

    public async Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimChoicesV1>> ChoicesAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return ReadRefused<FinanceExpenseClaimChoicesV1>(refusal);
        IReadOnlyList<FinanceExpenseClaimChoiceV1> people;
        if (authority.CanManage)
        {
            var active = await employees.ListActiveAsync(context.CompanyId, cancellationToken);
            if (active is null) return new(ReadOutcome.Unavailable, null);
            people = active.Select(employee => new FinanceExpenseClaimChoiceV1(employee.Id, employee.Code, employee.Name)).ToArray();
        }
        else
        {
            var mine = await OwnEmployeeAsync(context, cancellationToken);
            if (mine.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable) return new(ReadOutcome.Unavailable, null);
            people = mine is { Outcome: FinanceExpenseClaimEmployeeOutcomeV1.Found, Employee: { } employee }
                ? [new FinanceExpenseClaimChoiceV1(employee.Id, employee.Code, employee.Name)]
                : [];
        }

        var items = await expenseItems.ReadAsync(context, cancellationToken);
        if (items.Outcome != ReadOutcome.Found || items.Resource is not { } catalog) return new(ReadOutcome.Unavailable, null);
        IReadOnlyList<SettingsCostCenterV1>? lines;
        try
        {
            lines = await costCenters.ListActiveLinesAsync(context.CompanyId, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            return new(ReadOutcome.Unavailable, null);
        }

        if (lines is null) return new(ReadOutcome.Unavailable, null);
        if (await LateRefusalAsync(context, authority, cancellationToken) is { } late) return ReadRefused<FinanceExpenseClaimChoicesV1>(late);
        return new(ReadOutcome.Found, new FinanceExpenseClaimChoicesV1(authority.CanManage, people,
            catalog.Items.Select(item => new FinanceExpenseClaimChoiceV1(item.Id, item.Code, item.DisplayName ?? item.Code)).ToArray(),
            lines.Select(line => new FinanceExpenseClaimChoiceV1(line.Id, line.Code, line.Name)).ToArray(),
            currencies.Currencies));
    }

    // ---------------------------------------------------------------- commands

    public async Task<FinanceExpenseClaimCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata,
        SaveFinanceExpenseClaimDraftV1 request, CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return Refused(refusal);
        if (!KeyValid(metadata) || !Shape(request, out var lines))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid);
        long? expected = null;
        if (request.ExpectedVersion is not null)
        {
            if (!TryVersion(request.ExpectedVersion, out var parsed))
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid);
            expected = parsed;
        }

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { request.ClaimId, Expected = expected, request.EmployeeId, request.CurrencyId,
            Description = request.Description.Trim(), Lines = lines });
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => SaveCoreAsync(context, authority, metadata, request, expected, lines, keyHash, payload, cancellationToken),
            () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public Task<FinanceExpenseClaimCommandResultV1> SubmitAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) =>
        ChangeStateAsync(context, metadata, request, SubmitCommand, cancellationToken);

    public Task<FinanceExpenseClaimCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) =>
        ChangeStateAsync(context, metadata, request, WithdrawCommand, cancellationToken);

    public Task<FinanceExpenseClaimCommandResultV1> ReturnToDraftAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) =>
        ChangeStateAsync(context, metadata, request, ReturnCommand, cancellationToken);

    private async Task<FinanceExpenseClaimCommandResultV1> SaveCoreAsync(FinanceContext context, Authority authority,
        CommandMetadata metadata, SaveFinanceExpenseClaimDraftV1 request, long? expected, LineShape[] lines, string keyHash,
        string payload, CancellationToken cancellationToken)
    {
        if (await ReplayAsync(context, SaveCommand, keyHash, payload, cancellationToken) is { } replay) return replay;

        var existing = await database.ExpenseClaims.SingleOrDefaultAsync(x => x.Id == request.ClaimId, cancellationToken);
        if (expected is null && existing is not null) return Refused(CommandOutcome.VersionConflict);
        if (expected is not null)
        {
            if (existing is null) return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.NotFound);
            var access = await CanAccessAsync(context, authority, existing, cancellationToken);
            if (access != ReadOutcome.Found) return Refused(access == ReadOutcome.Denied ? CommandOutcome.Denied
                : access == ReadOutcome.NotFound ? CommandOutcome.ValidationFailed : CommandOutcome.Unavailable,
                access == ReadOutcome.NotFound ? FinanceExpenseClaimCodesV1.NotFound : null);
            if (existing.Version != expected) return Refused(CommandOutcome.VersionConflict);
            if (existing.Status != FinanceExpenseClaimStatuses.Draft)
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid);
            if (request.EmployeeId is { } changed && changed != existing.EmployeeId)
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.EmployeeInvalid);
        }

        var employee = await EmployeeForAsync(context, authority, request.EmployeeId ?? existing?.EmployeeId, cancellationToken);
        if (employee.Refusal is { } employeeRefusal) return employeeRefusal;

        if (await LinesRefusalAsync(context, request.ClaimId, request.CurrencyId, lines, cancellationToken) is { } lineRefusal)
            return lineRefusal;
        var resolved = lines;
        if (TryTotal(resolved.Select(line => line.Amount)) is not { } total)
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid);

        if (await LateRefusalAsync(context, authority, cancellationToken) is { } late) return Refused(late);
        var now = clock.GetUtcNow();
        FinanceExpenseClaimRow row;
        string before;
        if (existing is null)
        {
            row = new FinanceExpenseClaimRow
            {
                Id = request.ClaimId, CompanyId = context.CompanyId, Version = 1, LinesRevision = 1,
                EmployeeId = employee.Employee!.Id, EmployeeUserId = employee.Employee.UserId, CurrencyId = request.CurrencyId,
                Description = request.Description.Trim(), Status = FinanceExpenseClaimStatuses.Draft, TotalText = total,
                PreparedBy = context.ActorId, PreparedAtUtc = now, LastSavedBy = context.ActorId, LastSavedAtUtc = now,
            };
            database.ExpenseClaims.Add(row);
            before = "{}";
        }
        else
        {
            row = existing;
            before = JsonSerializer.Serialize(Image(row), Json);
            row.Version = checked(row.Version + 1);
            row.LinesRevision = row.Version;
            row.EmployeeUserId = employee.Employee!.UserId;
            row.CurrencyId = request.CurrencyId;
            row.Description = request.Description.Trim();
            row.TotalText = total;
            row.LastSavedBy = context.ActorId;
            row.LastSavedAtUtc = now;
        }

        var lineRows = resolved.Select((line, index) => new FinanceExpenseClaimLineRow
        {
            CompanyId = context.CompanyId, ClaimId = row.Id, Revision = row.LinesRevision, LineNo = index + 1,
            ExpenseItemId = line.ExpenseItemId, CostCenterId = line.CostCenterId, SpentOn = line.SpentOn, AmountText = line.Amount,
            Description = line.Description, ProfileId = line.ProfileId!, ProfileVersion = line.ProfileVersion!,
            ReceiptDocumentId = line.Receipt?.DocumentId, ReceiptVersionNo = line.Receipt?.VersionNo,
            ReceiptSha256 = line.Receipt?.Sha256.ToUpperInvariant(),
        }).ToArray();
        database.ExpenseClaimLines.AddRange(lineRows);
        var view = Present(row, lineRows, employee.Employee);
        return await CompleteAsync(context, AuditPermission(authority), metadata, SaveCommand, keyHash, payload, row,
            existing is null ? "finance.expense-claim.created.v1" : "finance.expense-claim.revised.v1",
            existing is null ? "Create" : "Revise", existing is null ? null : row.Version - 1, before, view,
            existing is null ? "Masraf beyanı taslağı açıldı" : "Masraf beyanı taslağı değiştirildi", cancellationToken);
    }

    private async Task<FinanceExpenseClaimCommandResultV1> ChangeStateAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, string command, CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return Refused(refusal);
        var reason = request?.Reason?.Trim() ?? string.Empty;
        if (!KeyValid(metadata) || request is null || request.ClaimId == Guid.Empty
            || !TryVersion(request.ExpectedVersion, out var expected)
            || reason.Length is 0 or > FinanceExpenseClaimLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = command, request.ClaimId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, command, keyHash, payload, cancellationToken) is { } replay) return replay;
            var row = await database.ExpenseClaims.SingleOrDefaultAsync(x => x.Id == request.ClaimId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.NotFound);
            var access = await CanAccessAsync(context, authority, row, cancellationToken);
            if (access != ReadOutcome.Found) return Refused(access == ReadOutcome.Denied ? CommandOutcome.Denied
                : access == ReadOutcome.NotFound ? CommandOutcome.ValidationFailed : CommandOutcome.Unavailable,
                access == ReadOutcome.NotFound ? FinanceExpenseClaimCodesV1.NotFound : null);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            var lines = await database.ExpenseClaimLines.AsNoTracking()
                .Where(x => x.ClaimId == row.Id && x.Revision == row.LinesRevision).OrderBy(x => x.LineNo)
                .ToListAsync(cancellationToken);
            var submitting = command == SubmitCommand;
            var returning = command == ReturnCommand;
            if (submitting ? row.Status != FinanceExpenseClaimStatuses.Draft
                    : returning ? row.Status is not (FinanceExpenseClaimStatuses.Submitted or FinanceExpenseClaimStatuses.FirstApproved)
                    : row.Status is not (FinanceExpenseClaimStatuses.Draft or FinanceExpenseClaimStatuses.Submitted
                        or FinanceExpenseClaimStatuses.FirstApproved))
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid);
            if (submitting)
            {
                if (lines.Count == 0 || lines.Any(line => line.ReceiptDocumentId is null))
                    return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptRequired);
                foreach (var line in lines)
                {
                    var checkedReceipt = await receipts.CheckAsync(context, row.Id,
                        new FinanceExpenseClaimReceiptV1(line.ReceiptDocumentId!.Value, line.ReceiptVersionNo!.Value, line.ReceiptSha256!),
                        cancellationToken);
                    if (checkedReceipt != ReadOutcome.Found) return ReceiptRefused(checkedReceipt);
                }

                if (await ReceiptReusedAsync(row.Id, lines.Select(line => line.ReceiptSha256!).ToArray(), cancellationToken))
                    return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptReused);
            }

            var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
            if (employee.Employee is null) return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
            if (await LateRefusalAsync(context, authority, cancellationToken) is { } late) return Refused(late);
            var before = JsonSerializer.Serialize(Image(row), Json);
            var now = clock.GetUtcNow();
            row.Version = checked(row.Version + 1);
            if (submitting)
            {
                row.Status = FinanceExpenseClaimStatuses.Submitted;
                row.SubmittedBy = context.ActorId;
                row.SubmittedAtUtc = now;
            }
            else if (returning)
            {
                // The approval starts over: the submission, the first approval and its recorded matrix are cleared; the
                // receipts, revisers, commands and audit stay.
                row.Status = FinanceExpenseClaimStatuses.Draft;
                row.SubmittedBy = null;
                row.SubmittedAtUtc = null;
                row.FirstApprovedBy = null;
                row.FirstApprovedAtUtc = null;
                row.ApprovalPolicyId = null;
                row.ApprovalPolicyVersion = null;
            }
            else
            {
                row.Status = FinanceExpenseClaimStatuses.Withdrawn;
                row.WithdrawnBy = context.ActorId;
                row.WithdrawnAtUtc = now;
                row.WithdrawReason = reason;
            }

            var view = Present(row, lines, employee.Employee);
            return await CompleteAsync(context, AuditPermission(authority), metadata, command, keyHash, payload, row,
                submitting ? "finance.expense-claim.submitted.v1"
                    : returning ? "finance.expense-claim.returned-to-draft.v1" : "finance.expense-claim.withdrawn.v1",
                submitting ? "Submit" : returning ? "ReturnToDraft" : "Withdraw", row.Version - 1, before, view, reason,
                cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    /// <summary>Stores the command's answer with the change and its audit event in one save.</summary>
    private (string Name, IReadOnlyCollection<string> Roles) AuditPermission(Authority authority) => authority.CanManage
        ? (FinanceExpenseClaimPermissionsV1.Manage, permissions.RoleCodesOf(FinanceAction.ManageExpenseClaims))
        : (FinanceExpenseClaimPermissionsV1.SubmitOwn, permissions.RoleCodesOf(FinanceAction.SubmitOwnExpenseClaim));

    private async Task<FinanceExpenseClaimCommandResultV1> CompleteAsync(FinanceContext context,
        (string Name, IReadOnlyCollection<string> Roles) granted,
        CommandMetadata metadata, string command, string keyHash, string payload, FinanceExpenseClaimRow row, string eventName,
        string action, long? versionBefore, string before, FinanceExpenseClaimViewV1 view, string reason,
        CancellationToken cancellationToken)
    {
        var result = new FinanceExpenseClaimCommandResultV1(CommandOutcome.Succeeded, view, null, false, context.CorrelationId);
        database.ExpenseClaimCommands.Add(new FinanceExpenseClaimCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId, PayloadHash = payload, ClaimId = row.Id, ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId, RecordedAtUtc = clock.GetUtcNow(),
        });
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventName, EntityType, row.Id.ToString("D"), action, versionBefore,
            row.Version, AuditActorTypes.User, context.ActorId, granted.Name, granted.Roles, before, JsonSerializer.Serialize(Image(row), Json), reason, null,
            AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // House rule (FinanceTreasuryTransaction): never convert a conflict that may hide a partially executed save.
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return Refused(CommandOutcome.VersionConflict);
        }

        return result;
    }

    // ---------------------------------------------------------------- rules

    /// <summary>
    /// YOL-D259: a spending date on or before the approved opening cut-off is refused here with the claim's own code, before the
    /// save; <see cref="FinanceOpeningCutoffGuard"/> judges the same rows again under the cut-off lock. A cut-off that is not
    /// approved yet or cannot be read is Unavailable. Null port (a service built without the host): the guard alone decides.
    /// </summary>
    private async Task<FinanceExpenseClaimCommandResultV1?> SpentBeforeCutoffRefusalAsync(FinanceContext context, LineShape[] lines,
        CancellationToken cancellationToken)
    {
        if (openingCutoff is null) return null;
        FinanceOpeningCutoffDateAnswerV1? answer;
        try
        {
            answer = await openingCutoff.ReadAsync(context.CompanyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = null;
        }

        if (answer is not { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cutoff })
            return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
        return lines.Any(line => line.SpentOn <= cutoff)
            ? Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SpentBeforeOpeningCutoff)
            : null;
    }

    private async Task<FinanceExpenseClaimCommandResultV1?> LinesRefusalAsync(FinanceContext context, Guid claimId,
        Guid currencyId, LineShape[] lines, CancellationToken cancellationToken)
    {
        // S19: a spending date is today or earlier, today being the
        // company business day (Europe/Istanbul) of the server clock; when the zone cannot be resolved nothing is guessed.
        if (!FinanceBusinessDay.TryToday(clock, out var today))
            return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
        if (lines.Any(line => line.SpentOn > today))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SpentOnFuture);
        if (await SpentBeforeCutoffRefusalAsync(context, lines, cancellationToken) is { } beforeCutoff) return beforeCutoff;
        var items = await expenseItems.ReadAsync(context, cancellationToken);
        if (items.Outcome != ReadOutcome.Found || items.Resource is not { } catalog)
            return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
        var activeItems = catalog.Items.Select(item => item.Id).ToHashSet();
        if (lines.Any(line => !activeItems.Contains(line.ExpenseItemId)))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ExpenseItemInvalid);

        foreach (var costCenterId in lines.Select(line => line.CostCenterId).Distinct())
        {
            SettingsCostCenterLookupV1 lookup;
            try
            {
                lookup = await costCenters.GetAsync(context.CompanyId, costCenterId, cancellationToken);
            }
            catch (SettingsPrerequisiteException)
            {
                return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
            }

            if (lookup.Outcome == SettingsCostCenterLookupOutcomeV1.Unavailable)
                return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
            // FNS-D145 / kural: an expense line carries the line/plant level; a department total is derived.
            if (lookup is not { Outcome: SettingsCostCenterLookupOutcomeV1.Found, CostCenter.Level: SettingsCostCenterLevelV1.Line })
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.CostCenterInvalid);
        }

        foreach (var line in lines)
        {
            MoneyProfileV1 profile;
            try
            {
                profile = await settings.GetMoneyProfileAsync(currencyId, FinanceExpenseClaimMoneyV1.Operation, line.SpentOn,
                    cancellationToken);
            }
            catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_access_denied")
            {
                return Refused(CommandOutcome.Denied);
            }
            catch (SettingsPrerequisiteException)
            {
                // "Not authored yet" and "cannot be read" are one code at the Settings owner; neither is stored.
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.MoneyProfileUnavailable);
            }

            if (profile.CompanyId != context.CompanyId || profile.CurrencyId != currencyId || !profile.IsActive
                || !string.Equals(profile.Operation, FinanceExpenseClaimMoneyV1.Operation, StringComparison.Ordinal)
                || profile.Scale is < 0 or > Money.MaximumScale)
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.MoneyProfileUnavailable);
            var amount = decimal.Parse(line.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            if (!Money.TryOf(amount, currencyId, profile.Scale, out _))
                return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.AmountScaleInvalid);
            line.ProfileId = profile.Profile.ProfileId.ToString("D");
            line.ProfileVersion = profile.Profile.Version.ToString(CultureInfo.InvariantCulture);

            if (line.Receipt is { } receipt)
            {
                var checkedReceipt = await receipts.CheckAsync(context, claimId, receipt, cancellationToken);
                if (checkedReceipt != ReadOutcome.Found) return ReceiptRefused(checkedReceipt);
            }
        }

        var hashes = lines.Where(line => line.Receipt is not null).Select(line => line.Receipt!.Sha256).ToArray();
        if (hashes.Length != hashes.Distinct(StringComparer.Ordinal).Count()
            || await ReceiptReusedAsync(claimId, hashes, cancellationToken))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptReused);
        return null;
    }

    /// <summary>
    /// Whether one of these receipt hashes is on a line of ANOTHER claim in the company, in any of its revisions and every
    /// state (kural, #1189 via the proje, 20 December: a receipt that was once on a claim stays bound to it — a
    /// withdrawn, rejected or returned claim, or a later revision that dropped the receipt, never frees it for another
    /// claim). Read under the command's SERIALIZABLE transaction over the (CompanyId, ReceiptSha256) index, so a concurrent
    /// claim with the same receipt waits or deadlocks (Unavailable).
    /// </summary>
    private Task<bool> ReceiptReusedAsync(Guid claimId, IReadOnlyCollection<string> hashes, CancellationToken cancellationToken) =>
        hashes.Count == 0
            ? Task.FromResult(false)
            : database.ExpenseClaimLines
                .Where(line => line.ClaimId != claimId && line.ReceiptSha256 != null && hashes.Contains(line.ReceiptSha256))
                .AnyAsync(cancellationToken);

    private async Task<(FinanceExpenseClaimCommandResultV1? Refusal, FinanceExpenseClaimEmployeeV1? Employee)> EmployeeForAsync(
        FinanceContext context, Authority authority, Guid? employeeId, CancellationToken cancellationToken)
    {
        if (employeeId is { } requested && authority.CanManage)
        {
            var answer = await employees.GetAsync(context.CompanyId, requested, cancellationToken);
            return answer.Outcome switch
            {
                FinanceExpenseClaimEmployeeOutcomeV1.Found when answer.Employee is { Active: true } found => (null, found),
                FinanceExpenseClaimEmployeeOutcomeV1.Unavailable => (Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable), null),
                _ => (Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.EmployeeInvalid), null),
            };
        }

        // Finance (Manage only) must name the employee; a person without Manage has only their own claims.
        if (!authority.CanSubmitOwn)
            return (authority.CanManage ? Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.EmployeeInvalid)
                : Refused(CommandOutcome.Denied), null);
        var own = await OwnEmployeeAsync(context, cancellationToken);
        if (own.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable)
            return (Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable), null);
        if (own is not { Outcome: FinanceExpenseClaimEmployeeOutcomeV1.Found, Employee: { Active: true } mine })
            return (Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.OwnEmployeeMissing), null);
        // Without Manage a person enters claims only for the employee linked to their own user.
        return employeeId is { } other && other != mine.Id
            ? (Refused(CommandOutcome.Denied), null)
            : (null, mine);
    }

    private async Task<ReadOutcome> CanAccessAsync(FinanceContext context, Authority authority, FinanceExpenseClaimRow row,
        CancellationToken cancellationToken)
    {
        if (authority.CanManage) return ReadOutcome.Found;
        var own = await OwnEmployeeAsync(context, cancellationToken);
        if (own.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable) return ReadOutcome.Unavailable;
        // Another employee's claim is answered as not found (non-disclosing).
        return own.Employee is { } mine && mine.Id == row.EmployeeId ? ReadOutcome.Found : ReadOutcome.NotFound;
    }

    private async Task<FinanceExpenseClaimEmployeeAnswerV1> OwnEmployeeAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(context.ActorId, out var userId) || userId == Guid.Empty)
            return new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null);
        return await employees.FindByUserAsync(context.CompanyId, userId, cancellationToken);
    }

    private async Task<Dictionary<Guid, (string Code, string Name)>?> EmployeeNamesAsync(FinanceContext context,
        IEnumerable<Guid> employeeIds, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, (string Code, string Name)>();
        foreach (var employeeId in employeeIds.Distinct())
        {
            var answer = await employees.GetAsync(context.CompanyId, employeeId, cancellationToken);
            if (answer.Employee is not { } employee) return null;
            names[employeeId] = (employee.Code, employee.Name);
        }

        return names;
    }

    private async Task<FinanceExpenseClaimViewV1?> ViewAsync(FinanceContext context, FinanceExpenseClaimRow row,
        CancellationToken cancellationToken)
    {
        var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
        if (employee.Employee is null) return null;
        var lines = await database.ExpenseClaimLines.AsNoTracking()
            .Where(x => x.ClaimId == row.Id && x.Revision == row.LinesRevision).OrderBy(x => x.LineNo)
            .ToListAsync(cancellationToken);
        return Present(row, lines, employee.Employee);
    }

    internal static FinanceExpenseClaimViewV1 Present(FinanceExpenseClaimRow row, IEnumerable<FinanceExpenseClaimLineRow> lines,
        FinanceExpenseClaimEmployeeV1 employee) =>
        new(row.Id, row.EmployeeId, employee.Code, employee.Name, row.CurrencyId, row.Description, Status(row.Status),
            row.TotalText, Text(row.Version), row.PreparedBy, row.PreparedAtUtc, row.SubmittedAtUtc,
            lines.Select(line => new FinanceExpenseClaimLineViewV1(line.LineNo, line.ExpenseItemId, line.CostCenterId, line.SpentOn,
                line.AmountText, line.Description, line.ReceiptDocumentId is { } documentId
                    ? new FinanceExpenseClaimReceiptV1(documentId, line.ReceiptVersionNo!.Value, line.ReceiptSha256!)
                    : null)).ToArray());

    private static object Image(FinanceExpenseClaimRow row) => new
    {
        row.Id, row.EmployeeId, row.CurrencyId, row.Description, Status = Status(row.Status).ToString(), row.TotalText,
        row.Version, row.LinesRevision, row.FirstApprovedBy, row.ApprovedBy, row.RejectedBy, row.ApprovalPolicyId,
        row.ApprovalPolicyVersion,
    };

    private async Task<FinanceExpenseClaimCommandResultV1?> ReplayAsync(FinanceContext context, string command, string keyHash,
        string payload, CancellationToken cancellationToken)
    {
        var prior = await database.ExpenseClaimCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        var authority = await AuthorityAsync(context, cancellationToken);
        if (authority.Refusal is { } refusal) return Refused(refusal);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceExpenseClaimCommandResultV1>(prior.ResultJson, Json)
                ?? throw new JsonException();
            // A person who lost Manage does not replay another employee's claim (review: the fence keeps the class).
            if (!authority.CanManage && stored.Resource is { } claim)
            {
                var own = await OwnEmployeeAsync(context, cancellationToken);
                if (own.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable)
                    return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
                if (own.Employee?.Id != claim.EmployeeId) return Refused(CommandOutcome.Denied);
            }

            return stored with { Replayed = true };
        }
        catch (JsonException)
        {
            return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
        }
    }

    // ---------------------------------------------------------------- authority

    private sealed record Authority(CommandOutcome? Refusal, bool CanSubmitOwn, bool CanManage);

    /// <summary>
    /// Fresh measurement of both names in the request's own company and actor: at least one must be granted. "Cannot
    /// tell" is Unavailable, never a refusal.
    /// </summary>
    private async Task<Authority> AuthorityAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return new Authority(CommandOutcome.Denied, false, false);
        var own = await permissions.CheckAsync(context, FinanceAction.SubmitOwnExpenseClaim, null, cancellationToken);
        var manage = await permissions.CheckAsync(context, FinanceAction.ManageExpenseClaims, null, cancellationToken);
        if (!Same(context)) return new Authority(CommandOutcome.Denied, false, false);
        if (own == PermissionDecision.Unavailable || manage == PermissionDecision.Unavailable)
            return new Authority(CommandOutcome.Unavailable, false, false);
        return own == PermissionDecision.Allowed || manage == PermissionDecision.Allowed
            ? new Authority(null, own == PermissionDecision.Allowed, manage == PermissionDecision.Allowed)
            : new Authority(CommandOutcome.Denied, false, false);
    }

    /// <summary>
    /// The fence before a save or an answer: the authority is measured again and the class the decision used must still be
    /// held (a person who lost Manage but kept SubmitOwn is refused, not let through on the first measurement).
    /// </summary>
    private async Task<CommandOutcome?> LateRefusalAsync(FinanceContext context, Authority first, CancellationToken cancellationToken)
    {
        var late = await AuthorityAsync(context, cancellationToken);
        if (late.Refusal is { } refusal) return refusal;
        return (first.CanManage && !late.CanManage) || (first.CanSubmitOwn && !late.CanSubmitOwn) ? CommandOutcome.Denied : null;
    }

    private bool Same(FinanceContext context) => context is not null && company.IsResolved && company.CompanyId == context.CompanyId
        && context.CompanyId != Guid.Empty && user.IsAuthenticated && user.UserId == context.ActorId
        && user.CanAccessCompany(context.CompanyId) && Text(context.ActorId, 128) && Text(context.CorrelationId, 128)
        && (context.CausationId is null || Text(context.CausationId, 128));

    // ---------------------------------------------------------------- shape

    /// <summary>One validated input line; the money profile it is exact at is filled by the line rules.</summary>
    private sealed class LineShape
    {
        public Guid ExpenseItemId { get; init; }
        public Guid CostCenterId { get; init; }
        public DateOnly SpentOn { get; init; }
        public string Amount { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public FinanceExpenseClaimReceiptV1? Receipt { get; init; }
        [System.Text.Json.Serialization.JsonIgnore] public string? ProfileId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public string? ProfileVersion { get; set; }
    }

    private static bool Shape(SaveFinanceExpenseClaimDraftV1? request, out LineShape[] lines)
    {
        lines = [];
        if (request is null || request.ClaimId == Guid.Empty || request.CurrencyId == Guid.Empty
            || request.EmployeeId == Guid.Empty || request.Lines is null
            || request.Lines.Count is 0 or > FinanceExpenseClaimLimitsV1.MaximumLines
            || !Text(request.Description?.Trim(), FinanceExpenseClaimLimitsV1.DescriptionMaximumLength))
            return false;
        var shaped = new List<LineShape>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            if (line is null || line.ExpenseItemId == Guid.Empty || line.CostCenterId == Guid.Empty || line.SpentOn == default
                || !Text(line.Description?.Trim(), FinanceExpenseClaimLimitsV1.LineDescriptionMaximumLength)
                || !TryAmount(line.Amount, out var amount))
                return false;
            if (line.Receipt is { } receipt && (receipt.DocumentId == Guid.Empty || receipt.VersionNo < 1
                    || receipt.Sha256 is not { Length: 64 } hash || hash.Any(c => !Uri.IsHexDigit(c))))
                return false;
            shaped.Add(new LineShape
            {
                ExpenseItemId = line.ExpenseItemId, CostCenterId = line.CostCenterId, SpentOn = line.SpentOn, Amount = amount,
                Description = line.Description!.Trim(),
                Receipt = line.Receipt is { } pinned ? pinned with { Sha256 = pinned.Sha256.ToUpperInvariant() } : null,
            });
        }

        lines = shaped.ToArray();
        return true;
    }

    /// <summary>A positive plain decimal text that decimal holds exactly (never rounded); answered in canonical form.</summary>
    private static bool TryAmount(string? text, out string canonical)
    {
        canonical = string.Empty;
        if (text is null || text.Length is 0 or > FinanceExpenseClaimLimitsV1.AmountMaximumLength
            || !System.Text.RegularExpressions.Regex.IsMatch(text, "^[0-9]+(\\.[0-9]+)?$")
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || value <= 0m)
            return false;
        var normalized = (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var integer = (dot < 0 ? text : text[..dot]).TrimStart('0');
        var fraction = dot < 0 ? string.Empty : text[(dot + 1)..].TrimEnd('0');
        var expected = (integer.Length == 0 ? "0" : integer) + (fraction.Length == 0 ? string.Empty : "." + fraction);
        if (!string.Equals(normalized, expected, StringComparison.Ordinal)) return false;
        canonical = normalized;
        return true;
    }

    /// <summary>The exact claim total, or null when the sum leaves the decimal range (refused as invalid, never a 500).</summary>
    private static string? TryTotal(IEnumerable<string> amounts)
    {
        try
        {
            return Total(amounts);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static string Total(IEnumerable<string> amounts)
    {
        var total = amounts.Aggregate(0m, (sum, amount) => checked(sum + decimal.Parse(amount, CultureInfo.InvariantCulture)));
        return (total / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
    }

    private static bool KeyValid(CommandMetadata? metadata) =>
        metadata is not null && Text(metadata.IdempotencyKey, 128);

    private static bool TryVersion(string? text, out long version) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1
        && string.Equals(version.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);

    private static string Hash(object payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static FinanceExpenseClaimStatusV1 Status(int status) => status switch
    {
        FinanceExpenseClaimStatuses.Draft => FinanceExpenseClaimStatusV1.Draft,
        FinanceExpenseClaimStatuses.Submitted => FinanceExpenseClaimStatusV1.Submitted,
        FinanceExpenseClaimStatuses.Withdrawn => FinanceExpenseClaimStatusV1.Withdrawn,
        FinanceExpenseClaimStatuses.FirstApproved => FinanceExpenseClaimStatusV1.FirstApproved,
        FinanceExpenseClaimStatuses.Approved => FinanceExpenseClaimStatusV1.Approved,
        FinanceExpenseClaimStatuses.Rejected => FinanceExpenseClaimStatusV1.Rejected,
        _ => throw new InvalidOperationException("Masraf beyanı durumu tanınmıyor."),
    };

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim() && !value.Any(char.IsControl);

    private static FinanceExpenseClaimReadResultV1<T> ReadRefused<T>(CommandOutcome refusal) =>
        new(refusal == CommandOutcome.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable, default);

    private static FinanceExpenseClaimCommandResultV1 ReceiptRefused(ReadOutcome outcome) => outcome switch
    {
        ReadOutcome.Denied => Refused(CommandOutcome.Denied),
        ReadOutcome.NotFound => Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptInvalid),
        _ => Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable),
    };

    internal static FinanceExpenseClaimCommandResultV1 Refused(CommandOutcome outcome, string? code = null) =>
        new(outcome, null, code);
}
