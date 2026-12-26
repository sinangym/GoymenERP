using System.Text.Json.Serialization;
using GoymenERP.Modules.Accounting.Domain.Journals;

namespace GoymenERP.Modules.Accounting.Application;

// KIM-D152/D153, SAT-D551: which stock account a product uses. The group template is a row of the approved posting account
// mapping (purpose product-stock); an approved product rule comes before it. Accounting proposes and approves (two people);
// the product card only reads. A change never touches a document, stock or voucher that already carries its account.

/// <summary>The four stock roles of a product. A role is also the account class its account must belong to.</summary>
public static class AccountingProductAccountRolesV1
{
    public const string RawMaterial = "150";
    public const string SemiFinished = "151";
    public const string FinishedGoods = "152";
    public const string TradeGoods = "153";

    public static IReadOnlyList<string> All { get; } = [RawMaterial, SemiFinished, FinishedGoods, TradeGoods];

    public static bool IsKnown(string? role) => role is RawMaterial or SemiFinished or FinishedGoods or TradeGoods;
}

public enum AccountingProductAccountEffectV1
{
    /// <summary>The product uses the named account in this role.</summary>
    Account = 1,

    /// <summary>The role does not apply to the product: an operation in it waits, it never moves to another role.</summary>
    NotApplicable = 2,

    /// <summary>The product rule ends on its first day; the next wider rule or the group template answers again.</summary>
    Ended = 3,
}

public enum AccountingRuleDecisionStatusV1
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,

    /// <summary>Another approved row of the same subject took its place; kept as history.</summary>
    Superseded = 4,
}

public static class AccountingProductAccountCodesV1
{
    public const string AccountUnknown = "accounting_product_account_unknown";
    public const string WrongClass = "accounting_product_account_wrong_class";
    public const string HasSubAccounts = "accounting_product_account_has_sub_accounts";
    public const string AccountClosed = "accounting_product_account_closed";
    public const string PlanUnavailable = "accounting_product_account_plan_unavailable";
    public const string NotPending = "accounting_product_account_not_pending";
    public const string SelfDecision = "accounting_product_account_self_decision";
    public const string DuplicateLine = "accounting_product_account_duplicate_line";

    // Why an operation waits (the reader's answer; never an HTTP refusal).
    public const string RuleMissing = "accounting_product_account_rule_missing";
    public const string RoleNotApplicable = "accounting_product_account_role_not_applicable";
    public const string GroupUnknown = "accounting_product_account_group_unknown";
    public const string MappingUnavailable = "accounting_product_account_mapping_unavailable";
    public const string QuestionInvalid = "accounting_product_account_question_invalid";
}

/// <summary>The account rules every answer and every proposal passes; pure, no code is guessed from a product.</summary>
public static class AccountingProductAccountRulesV1
{
    public const int MaximumLines = 200;
    public const int MaximumReasonLength = 500;

    /// <summary>
    /// Null when the account may carry the role: it is in the active plan, is the role's class or below it, and has no
    /// account under it (a parent takes no movement). The separator is whatever the plan uses.
    /// </summary>
    public static string? Issue(AccountPlanMirrorV1 plan, Guid accountId, string role, out string? code)
    {
        ArgumentNullException.ThrowIfNull(plan);
        code = plan.Lookup(new AccountRef(plan.CompanyId, accountId))?.Code;
        if (code is not { } own) return AccountingProductAccountCodesV1.AccountUnknown;
        if (!IsUnder(own, role) && own != role) return AccountingProductAccountCodesV1.WrongClass;
        return plan.Rows.Any(row => IsUnder(row.Code, own)) ? AccountingProductAccountCodesV1.HasSubAccounts : null;
    }

    private static bool IsUnder(string code, string parent) => code.Length > parent.Length
        && code.StartsWith(parent, StringComparison.Ordinal) && !char.IsLetterOrDigit(code[parent.Length]);

    /// <summary>
    /// The product rule in force on the day: the warehouse's, else the branch's, else the general one; in each the approved
    /// row with the latest first day. An ended rule hands over to the next wider one.
    /// </summary>
    public static AccountingProductAccountRuleV1? InForce(IEnumerable<AccountingProductAccountRuleV1> approved, DateOnly day,
        Guid? locationId, Guid? branchId)
    {
        ArgumentNullException.ThrowIfNull(approved);
        var rows = approved.Where(row => row.Status == AccountingRuleDecisionStatusV1.Approved && row.ValidFrom <= day).ToArray();
        foreach (var level in new[]
                 {
                     rows.Where(row => locationId is not null && row.LocationId == locationId),
                     rows.Where(row => branchId is not null && row.BranchId == branchId),
                     rows.Where(row => row.LocationId is null && row.BranchId is null),
                 })
        {
            if (level.MaxBy(row => row.ValidFrom) is { } rule && rule.Effect != AccountingProductAccountEffectV1.Ended) return rule;
        }

        return null;
    }
}

/// <summary>One stored product rule; a row is never edited except for its decision.</summary>
public sealed record AccountingProductAccountRuleV1(
    Guid Id, Guid ProductId, string Role, Guid? LocationId, Guid? BranchId, AccountingProductAccountEffectV1 Effect,
    Guid? AccountId, string? AccountCode, DateOnly ValidFrom, string Reason, AccountingRuleDecisionStatusV1 Status, long Version,
    Guid ProposedByUserId, DateTimeOffset ProposedAtUtc, Guid? DecidedByUserId, DateTimeOffset? DecidedAtUtc, string? DecisionNote);

/// <summary>An account's posting mark. No approved mark means its state was never verified, not that it is open.</summary>
public sealed record AccountingAccountPostingMarkV1(
    Guid Id, Guid AccountId, string AccountCode, bool IsClosed, string Reason, AccountingRuleDecisionStatusV1 Status, long Version,
    Guid ProposedByUserId, DateTimeOffset ProposedAtUtc, Guid? DecidedByUserId, DateTimeOffset? DecidedAtUtc, string? DecisionNote);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingProductAccountLineV1(
    [property: JsonRequired] Guid ProductId, [property: JsonRequired] string Role, [property: JsonRequired] string Effect,
    [property: JsonRequired] DateOnly ValidFrom, Guid? AccountId = null, Guid? LocationId = null, Guid? BranchId = null);

/// <summary>Several products at once (a group proposal): one reason, one row per line, each decided on its own.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProposeAccountingProductAccountsRequestV1(
    [property: JsonRequired] IReadOnlyList<AccountingProductAccountLineV1> Lines, [property: JsonRequired] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingRuleDecisionLineV1([property: JsonRequired] Guid Id, [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] bool Approve);

/// <summary>The lines the decider names; the others stay pending (a group may be approved in part).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideAccountingRulesRequestV1([property: JsonRequired] IReadOnlyList<AccountingRuleDecisionLineV1> Lines,
    string? Note = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingAccountPostingMarkLineV1([property: JsonRequired] Guid AccountId, [property: JsonRequired] bool IsClosed);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProposeAccountingAccountPostingMarksRequestV1(
    [property: JsonRequired] IReadOnlyList<AccountingAccountPostingMarkLineV1> Lines, [property: JsonRequired] string Reason);

public sealed record AccountingProductAccountRuleViewV1(
    Guid Id, Guid ProductId, string Role, Guid? LocationId, Guid? BranchId, string Effect, Guid? AccountId, string? AccountCode,
    DateOnly ValidFrom, string Reason, string Status, long Version, Guid ProposedByUserId, DateTimeOffset ProposedAtUtc,
    Guid? DecidedByUserId, DateTimeOffset? DecidedAtUtc, string? DecisionNote, bool? AccountVerified);

public sealed record AccountingAccountPostingMarkViewV1(
    Guid Id, Guid AccountId, string AccountCode, bool IsClosed, string Reason, string Status, long Version, Guid ProposedByUserId,
    DateTimeOffset ProposedAtUtc, Guid? DecidedByUserId, DateTimeOffset? DecidedAtUtc, string? DecisionNote);

public sealed record AccountingProductAccountRulesResultV1(IReadOnlyList<AccountingProductAccountRuleViewV1> Rules);

public sealed record AccountingAccountPostingMarksResultV1(IReadOnlyList<AccountingAccountPostingMarkViewV1> Marks);

/// <summary>
/// A product's four roles on a day: what answers, from where, or why nothing does; its rows newest first; and how many
/// accounts used by approved rules nobody verified yet (company-wide, for the go-live gate).
/// </summary>
public sealed record AccountingProductAccountsViewV1(Guid ProductId, DateOnly Day, IReadOnlyList<AccountingProductAccountAnswerV1> Roles,
    IReadOnlyList<AccountingProductAccountRuleViewV1> Rules, int UnverifiedAccountCount);

/// <summary>A document's question; the caller names the group and the place it knows, nothing is looked up for it.</summary>
public sealed record AccountingProductAccountQuestionV1(Guid ProductId, string Role, DateOnly Day, Guid? ProductFamilyId = null,
    Guid? LocationId = null, Guid? BranchId = null);

/// <summary>
/// The answer a document line stores: the account, the rule it came from and that rule's version. With a
/// <see cref="WaitingReason"/> only that operation waits. <see cref="AccountVerified"/> is false when nobody marked the
/// account open yet: shown, it stops nothing.
/// </summary>
public sealed record AccountingProductAccountAnswerV1(string Role, Guid? AccountId, string? AccountCode, string? Basis, Guid? RuleId,
    long? RuleVersion, bool AccountVerified, string? WaitingReason)
{
    public const string ProductRule = "product-rule";
    public const string GroupTemplate = "group-template";

    public static AccountingProductAccountAnswerV1 Waiting(string role, string reason, string? basis = null, Guid? rule = null, long? version = null) =>
        new(role, null, null, basis, rule, version, false, reason);
}

/// <summary>The one reader of product accounts. No voucher path reads the rule tables itself.</summary>
public interface IAccountingProductAccountReaderV1
{
    Task<IReadOnlyList<AccountingProductAccountAnswerV1>> ReadAsync(Guid companyId, IReadOnlyList<AccountingProductAccountQuestionV1> questions,
        CancellationToken cancellationToken = default);
}

public interface IAccountingProductAccountStoreV1
{
    Task<AccountingProductAccountsViewV1> ReadProductAsync(AccountingProductAccountQuestionV1 question, CancellationToken cancellationToken = default);

    /// <summary>The rows that wait for a decision and, for marks, the approved ones; oldest first.</summary>
    Task<IReadOnlyList<AccountingProductAccountRuleViewV1>> ListPendingRulesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountingAccountPostingMarkViewV1>> ListMarksAsync(CancellationToken cancellationToken = default);

    Task<AccountingProductAccountRulesResultV1> ProposeRulesAsync(IReadOnlyList<AccountingProductAccountLineV1> lines, string reason, Guid actor,
        DateTimeOffset now, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<AccountingProductAccountRulesResultV1> DecideRulesAsync(DecideAccountingRulesRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<AccountingAccountPostingMarksResultV1> ProposeMarksAsync(IReadOnlyList<AccountingAccountPostingMarkLineV1> lines, string reason, Guid actor,
        DateTimeOffset now, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<AccountingAccountPostingMarksResultV1> DecideMarksAsync(DecideAccountingRulesRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);
}
