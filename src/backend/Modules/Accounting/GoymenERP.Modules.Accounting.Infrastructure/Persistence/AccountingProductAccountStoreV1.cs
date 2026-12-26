using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingProductAccountCodesV1;
using Status = GoymenERP.Modules.Accounting.Application.AccountingRuleDecisionStatusV1;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// KIM-D152/D153: the product account rules and the posting marks of the active company, and the one reader over them and
/// the approved group template. Each command is one transaction: rows, the recorded attempt and one audit event per row.
/// </summary>
public sealed class AccountingProductAccountStoreV1(AccountingDbContext dbContext, AccountingPostingAccountMappingStoreV1 mapping,
    ICompanyContext companyContext, IAuditEventCollector auditEvents, TimeProvider timeProvider)
    : IAccountingProductAccountStoreV1, IAccountingProductAccountReaderV1
{
    private const int Proposed = (int)Status.Proposed;
    private const int Approved = (int)Status.Approved;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AccountingProductAccountAnswerV1>> ReadAsync(Guid companyId,
        IReadOnlyList<AccountingProductAccountQuestionV1> questions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(questions);
        if (!companyContext.IsResolved || companyId == Guid.Empty || companyContext.CompanyId != companyId)
            return [.. questions.Select(question => AccountingProductAccountAnswerV1.Waiting(question.Role, Codes.QuestionInvalid))];
        var products = questions.Select(question => question.ProductId).Distinct().ToArray();
        var rules = (await dbContext.ProductAccountRules.AsNoTracking().Where(row => row.Status == Approved && products.Contains(row.ProductId))
            .ToListAsync(cancellationToken)).Select(Rule).ToLookup(rule => (rule.ProductId, rule.Role));
        var template = await mapping.ReadProductStockTemplateAsync(cancellationToken);
        var plan = await mapping.ReadActivePlanAsync(cancellationToken);
        var marks = await MarksInForceAsync(cancellationToken);
        return [.. questions.Select(question => Answer(question, rules[(question.ProductId, question.Role)], template, plan, marks))];
    }

    private static AccountingProductAccountAnswerV1 Answer(AccountingProductAccountQuestionV1 question,
        IEnumerable<AccountingProductAccountRuleV1> rules, AccountingPostingAccountMappingStoreV1.ProductStockTemplate? template,
        AccountPlanMirrorV1? plan, IReadOnlyDictionary<Guid, bool> marks)
    {
        if (question.ProductId == Guid.Empty || question.Day == default || !AccountingProductAccountRolesV1.IsKnown(question.Role))
            return AccountingProductAccountAnswerV1.Waiting(question.Role, Codes.QuestionInvalid);
        string basis;
        Guid? ruleId = null;
        long version;
        Guid accountId;
        if (AccountingProductAccountRulesV1.InForce(rules, question.Day, question.LocationId, question.BranchId) is { } rule)
        {
            (basis, ruleId, version) = (AccountingProductAccountAnswerV1.ProductRule, rule.Id, rule.Version);
            if (rule.Effect == AccountingProductAccountEffectV1.NotApplicable) return Waiting(Codes.RoleNotApplicable);
            accountId = rule.AccountId!.Value;
        }
        else
        {
            if (template is null || question.Day < template.EffectiveFrom)
                return AccountingProductAccountAnswerV1.Waiting(question.Role, Codes.MappingUnavailable);
            (basis, version) = (AccountingProductAccountAnswerV1.GroupTemplate, template.MappingVersion);
            var rows = template.Rows.Where(row => row.Role == question.Role).ToArray();
            // An unknown group never falls to the general row while the company maps a group separately.
            if (question.ProductFamilyId is null && rows.Any(row => row.ProductFamilyId is not null)) return Waiting(Codes.GroupUnknown);
            var found = rows.SingleOrDefault(row => row.ProductFamilyId is not null && row.ProductFamilyId == question.ProductFamilyId)
                ?? rows.SingleOrDefault(row => row.ProductFamilyId is null);
            if (found is null) return Waiting(Codes.RuleMissing);
            accountId = found.AccountId;
        }

        if (plan is null) return Waiting(Codes.PlanUnavailable);
        if (AccountingProductAccountRulesV1.Issue(plan, accountId, question.Role, out var code) is { } issue) return Waiting(issue);
        var marked = marks.TryGetValue(accountId, out var closed);
        return marked && closed ? Waiting(Codes.AccountClosed)
            : new AccountingProductAccountAnswerV1(question.Role, accountId, code, basis, ruleId, version, marked, null);

        AccountingProductAccountAnswerV1 Waiting(string reason) =>
            AccountingProductAccountAnswerV1.Waiting(question.Role, reason, basis, ruleId, version);
    }

    public async Task<AccountingProductAccountsViewV1> ReadProductAsync(AccountingProductAccountQuestionV1 question,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        RequireCompany();
        var answers = await ReadAsync(companyContext.CompanyId, [.. AccountingProductAccountRolesV1.All.Select(role => question with { Role = role })],
            cancellationToken);
        var rows = await dbContext.ProductAccountRules.AsNoTracking().Where(row => row.ProductId == question.ProductId)
            .OrderByDescending(row => row.ProposedAtUtc).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        var marks = await MarksInForceAsync(cancellationToken);
        var used = await dbContext.ProductAccountRules.AsNoTracking().Where(row => row.Status == Approved && row.AccountId != null)
            .Select(row => row.AccountId!.Value).Distinct().ToListAsync(cancellationToken);
        var template = await mapping.ReadProductStockTemplateAsync(cancellationToken);
        var unverified = used.Concat(template?.Rows.Select(row => row.AccountId) ?? []).Distinct().Count(account => !marks.ContainsKey(account));
        return new AccountingProductAccountsViewV1(question.ProductId, question.Day, answers, [.. rows.Select(row => View(row, marks))], unverified);
    }

    public async Task<IReadOnlyList<AccountingProductAccountRuleViewV1>> ListPendingRulesAsync(CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var marks = await MarksInForceAsync(cancellationToken);
        return [.. (await dbContext.ProductAccountRules.AsNoTracking().Where(row => row.Status == Proposed)
            .OrderBy(row => row.ProposedAtUtc).ThenBy(row => row.Id).ToListAsync(cancellationToken)).Select(row => View(row, marks))];
    }

    public async Task<IReadOnlyList<AccountingAccountPostingMarkViewV1>> ListMarksAsync(CancellationToken cancellationToken = default)
    {
        RequireCompany();
        return [.. (await dbContext.AccountPostingMarks.AsNoTracking().Where(row => row.Status == Proposed || row.Status == Approved)
            .OrderBy(row => row.ProposedAtUtc).ThenBy(row => row.Id).ToListAsync(cancellationToken)).Select(View)];
    }

    public Task<AccountingProductAccountRulesResultV1> ProposeRulesAsync(IReadOnlyList<AccountingProductAccountLineV1> lines, string reason,
        Guid actor, DateTimeOffset now, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => WriteAsync(async token =>
    {
        var plan = await PlanAsync(token);
        var marks = await MarksInForceAsync(token);
        var seen = new HashSet<(Guid, string, Guid?, Guid?, DateOnly)>();
        var rows = new List<AccountingProductAccountRuleRow>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (!seen.Add((line.ProductId, line.Role, line.LocationId, line.BranchId, line.ValidFrom))) throw Refuse(Codes.DuplicateLine, $"lines[{index}]");
            string? code = null;
            if (line.AccountId is { } account) code = Usable(plan, marks, account, line.Role, $"lines[{index}].accountId");
            rows.Add(new AccountingProductAccountRuleRow
            {
                Id = Guid.NewGuid(), CompanyId = companyContext.CompanyId, ProductId = line.ProductId, Role = line.Role, LocationId = line.LocationId,
                BranchId = line.BranchId, Effect = (int)Enum.Parse<AccountingProductAccountEffectV1>(line.Effect), AccountId = line.AccountId,
                AccountCode = code, ValidFrom = line.ValidFrom, Reason = reason, Status = Proposed, Version = 1, ProposedByUserId = actor, ProposedAtUtc = now,
            });
        }

        dbContext.ProductAccountRules.AddRange(rows);
        foreach (var row in rows) Audit(metadata, row, "product-account", "Propose", null, null, View(row, marks));
        return new AccountingProductAccountRulesResultV1([.. rows.Select(row => View(row, marks))]);
    }, fence, metadata, cancellationToken);

    public Task<AccountingProductAccountRulesResultV1> DecideRulesAsync(DecideAccountingRulesRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) => WriteAsync(async token =>
    {
        var marks = await MarksInForceAsync(token);
        var rows = await PendingAsync(dbContext.ProductAccountRules, request.Lines, actor, token);
        var approved = request.Lines.Where(line => line.Approve).Select(line => rows[line.Id]).ToArray();
        if (approved.GroupBy(row => (row.ProductId, row.Role, row.LocationId, row.BranchId, row.ValidFrom)).Any(group => group.Count() > 1))
            throw Refuse(Codes.DuplicateLine, "lines");
        if (approved.Any(row => row.AccountId is not null))
        {
            var plan = await PlanAsync(token);
            foreach (var row in approved.Where(row => row.AccountId is not null)) Usable(plan, marks, row.AccountId!.Value, row.Role, "lines");
        }

        var products = approved.Select(row => row.ProductId).Distinct().ToArray();
        var standing = await dbContext.ProductAccountRules.Where(row => row.Status == Approved && products.Contains(row.ProductId)).ToListAsync(token);
        var replaced = standing.Where(old => approved.Any(row => row.ProductId == old.ProductId && row.Role == old.Role && row.LocationId == old.LocationId
            && row.BranchId == old.BranchId && row.ValidFrom == old.ValidFrom)).ToArray();
        foreach (var old in replaced) Change(metadata, old, "product-account", "Supersede", row => View(row, marks), row => row.Status = (int)Status.Superseded);
        // The unique index holds one approved row per first day, so the replaced one leaves it before the new one enters.
        if (replaced.Length > 0) await dbContext.SaveChangesAsync(token);
        foreach (var line in request.Lines) Decide(metadata, rows[line.Id], "product-account", line.Approve, request.Note, actor, now, row => View(row, marks));
        return new AccountingProductAccountRulesResultV1([.. request.Lines.Select(line => View(rows[line.Id], marks))]);
    }, fence, metadata, cancellationToken);

    public Task<AccountingAccountPostingMarksResultV1> ProposeMarksAsync(IReadOnlyList<AccountingAccountPostingMarkLineV1> lines, string reason,
        Guid actor, DateTimeOffset now, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default) => WriteAsync(async token =>
    {
        var plan = await PlanAsync(token);
        if (lines.Select(line => line.AccountId).Distinct().Count() != lines.Count) throw Refuse(Codes.DuplicateLine, "lines");
        var rows = lines.Select((line, index) => new AccountingAccountPostingMarkRow
        {
            Id = Guid.NewGuid(), CompanyId = companyContext.CompanyId, AccountId = line.AccountId, IsClosed = line.IsClosed, Reason = reason,
            AccountCode = plan.Lookup(new AccountRef(plan.CompanyId, line.AccountId))?.Code ?? throw Refuse(Codes.AccountUnknown, $"lines[{index}].accountId"),
            Status = Proposed, Version = 1, ProposedByUserId = actor, ProposedAtUtc = now,
        }).ToArray();
        dbContext.AccountPostingMarks.AddRange(rows);
        foreach (var row in rows) Audit(metadata, row, "account-posting-mark", "Propose", null, null, View(row));
        return new AccountingAccountPostingMarksResultV1([.. rows.Select(View)]);
    }, fence, metadata, cancellationToken);

    public Task<AccountingAccountPostingMarksResultV1> DecideMarksAsync(DecideAccountingRulesRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) => WriteAsync(async token =>
    {
        var rows = await PendingAsync(dbContext.AccountPostingMarks, request.Lines, actor, token);
        var accounts = request.Lines.Where(line => line.Approve).Select(line => rows[line.Id].AccountId).ToArray();
        if (accounts.Distinct().Count() != accounts.Length) throw Refuse(Codes.DuplicateLine, "lines");
        var replaced = await dbContext.AccountPostingMarks.Where(row => row.Status == Approved && accounts.Contains(row.AccountId)).ToListAsync(token);
        foreach (var old in replaced) Change(metadata, old, "account-posting-mark", "Supersede", View, row => row.Status = (int)Status.Superseded);
        if (replaced.Count > 0) await dbContext.SaveChangesAsync(token);
        foreach (var line in request.Lines) Decide(metadata, rows[line.Id], "account-posting-mark", line.Approve, request.Note, actor, now, View);
        return new AccountingAccountPostingMarksResultV1([.. request.Lines.Select(line => View(rows[line.Id]))]);
    }, fence, metadata, cancellationToken);

    private static async Task<Dictionary<Guid, TRow>> PendingAsync<TRow>(DbSet<TRow> set, IReadOnlyList<AccountingRuleDecisionLineV1> lines, Guid actor,
        CancellationToken token) where TRow : AccountingTwoPersonRuleRow
    {
        var ids = lines.Select(line => line.Id).ToArray();
        var rows = await set.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        for (var index = 0; index < lines.Count; index++)
        {
            if (!rows.TryGetValue(lines[index].Id, out var row)) throw Refuse(AccountingPostingAccountMappingCodesV1.NotFound, $"lines[{index}].id");
            if (row.Version != lines[index].ExpectedVersion) throw new AccountingVersionConflictException(lines[index].ExpectedVersion, row.Version);
            if (row.Status != Proposed) throw Refuse(Codes.NotPending, $"lines[{index}].id");
            if (row.ProposedByUserId == actor) throw Refuse(Codes.SelfDecision, $"lines[{index}].id");
        }

        return rows;
    }

    private void Decide<TRow, TView>(AccountingCommandMetadata metadata, TRow row, string subject, bool approve, string? note, Guid actor, DateTimeOffset now,
        Func<TRow, TView> view) where TRow : AccountingTwoPersonRuleRow =>
        Change(metadata, row, subject, approve ? "Approve" : "Reject", view, changed =>
        {
            changed.Status = approve ? Approved : (int)Status.Rejected;
            changed.DecidedByUserId = actor;
            changed.DecidedAtUtc = now;
            changed.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        });

    private void Change<TRow, TView>(AccountingCommandMetadata metadata, TRow row, string subject, string operation, Func<TRow, TView> view,
        Action<TRow> change) where TRow : AccountingTwoPersonRuleRow
    {
        var (before, version) = ((object?)view(row), row.Version);
        change(row);
        row.Version = checked(row.Version + 1);
        Audit(metadata, row, subject, operation, version, before, view(row));
    }

    private async Task<TResult> WriteAsync<TResult>(Func<CancellationToken, Task<TResult>> write, Func<CancellationToken, Task> fence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken) where TResult : class
    {
        RequireCompany();
        ArgumentNullException.ThrowIfNull(fence);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await fence(cancellationToken);
            var result = await write(cancellationToken);
            var completion = metadata.Completion?.Invoke(result) ?? throw new InvalidOperationException("Rule writes require an atomic command completion.");
            dbContext.Commands.Add(new AccountingCommandRow
            {
                CompanyId = companyContext.CompanyId, CommandName = completion.CommandName, IdempotencyKeyHash = completion.IdempotencyKeyHash,
                ActorId = completion.ActorId, PayloadHash = completion.RequestHash, ResultJson = completion.ResultJson,
                CorrelationId = completion.OriginalCorrelationId, RecordedAtUtc = timeProvider.GetUtcNow(),
            });
            await dbContext.SaveChangesAsync(cancellationToken);
            await fence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (exception is DbUpdateConcurrencyException || AccountingStore.IsPeriodTransactionDeadlock(exception)
                || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Another write changed the same rule first; nothing was stored.", exception);
            if (exception is DbUpdateException)
                throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable, "The rule write provider failed; nothing was stored.", exception);
            throw;
        }
    }

    private static string Usable(AccountPlanMirrorV1 plan, IReadOnlyDictionary<Guid, bool> marks, Guid account, string role, string field)
    {
        if (AccountingProductAccountRulesV1.Issue(plan, account, role, out var code) is { } issue) throw Refuse(issue, field);
        return marks.GetValueOrDefault(account) ? throw Refuse(Codes.AccountClosed, field) : code!;
    }

    private async Task<AccountPlanMirrorV1> PlanAsync(CancellationToken token) =>
        await mapping.ReadActivePlanAsync(token) ?? throw Refuse(Codes.PlanUnavailable, null);

    /// <summary>Account → closed; an account without an approved mark is not in it (never verified).</summary>
    private async Task<IReadOnlyDictionary<Guid, bool>> MarksInForceAsync(CancellationToken token) =>
        await dbContext.AccountPostingMarks.AsNoTracking().Where(row => row.Status == Approved).ToDictionaryAsync(row => row.AccountId, row => row.IsClosed, token);

    private static AccountingPostingAccountMappingRefusalException Refuse(string code, string? field) =>
        new AccountingPostingAccountMappingRefusalException(code, field);

    private static AccountingProductAccountRuleV1 Rule(AccountingProductAccountRuleRow row) =>
        new AccountingProductAccountRuleV1(row.Id, row.ProductId, row.Role, row.LocationId,
        row.BranchId, (AccountingProductAccountEffectV1)row.Effect, row.AccountId, row.AccountCode, row.ValidFrom, row.Reason, (Status)row.Status, row.Version,
        row.ProposedByUserId, row.ProposedAtUtc, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionNote);

    private static AccountingProductAccountRuleViewV1 View(AccountingProductAccountRuleRow row, IReadOnlyDictionary<Guid, bool> marks) =>
        new AccountingProductAccountRuleViewV1(row.Id,
        row.ProductId, row.Role, row.LocationId, row.BranchId, ((AccountingProductAccountEffectV1)row.Effect).ToString(), row.AccountId, row.AccountCode,
        row.ValidFrom, row.Reason, ((Status)row.Status).ToString(), row.Version, row.ProposedByUserId, row.ProposedAtUtc, row.DecidedByUserId,
        row.DecidedAtUtc, row.DecisionNote, row.AccountId is { } account ? marks.ContainsKey(account) : null);

    private static AccountingAccountPostingMarkViewV1 View(AccountingAccountPostingMarkRow row) =>
        new AccountingAccountPostingMarkViewV1(row.Id, row.AccountId, row.AccountCode, row.IsClosed,
        row.Reason, ((Status)row.Status).ToString(), row.Version, row.ProposedByUserId, row.ProposedAtUtc, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionNote);

    private void Audit(AccountingCommandMetadata metadata, AccountingTwoPersonRuleRow row, string subject, string operation, long? versionBefore,
        object? before, object? after) => auditEvents.Enqueue(new AuditEventDraft(row.CompanyId, $"accounting.{subject}.{operation.ToLowerInvariant()}.v1",
            subject == "product-account" ? "Accounting.ProductAccountRule" : "Accounting.AccountPostingMark", row.Id.ToString("D"), operation, versionBefore,
            row.Version, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, before is null ? "{}" : JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(after, Json), row.DecisionNote ?? row.Reason, null, AuditAiInvolvement.None, null, metadata.SourceChannel,
            metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

    private void RequireCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Product account rules require the active company context.");
    }
}
