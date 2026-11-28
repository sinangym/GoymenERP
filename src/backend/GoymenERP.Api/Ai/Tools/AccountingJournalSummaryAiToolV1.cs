using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One immutable native journal, never a company queue or period list relabelled as this record.
/// The Accounting owner supplies every amount and line. No totals, balance, posting or correction is computed here.</summary>
public sealed class AccountingJournalSummaryAiToolV1(IAccountingOwnerReadV1? owner, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority) : IAiOwnerReadToolV1
{
    public const string ToolId = "accounting.journal-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "accounting.journal.summary";
    public const string JournalIdField = "journalId";
    private static readonly string[] Fields = [JournalIdField];
    private static readonly string[] Permissions = [AccountingPermissionManifestV1.JournalsRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Accounting", AiToolRiskClassV1.Read,
        AiDataClassV1.Confidential, Permissions, Fields, null,
        new("accounting.journal-summary.v1/input@1", "accounting.journal-summary.v1/output@1",
            "accounting.journal-summary.v1/native-amounts-no-free-text@1", "accounting.journal-summary.v1/exact-record@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+accounting.journals.read@1",
            "IAccountingOwnerReadV1.GetJournalAsync@v1", "accounting.journal-summary.v1/confidential-on-premises-only@1"),
        "Reads exactly one posted accounting journal by journalId through the native authorized owner. Amounts, currency, dates and source links are the owner's exact recorded facts. Never recomputes totals, balance, tax or profit; never implies a waiting draft, approval, payment or stock change. No personal names or free-text notes.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out var invalid)) return Invalid(invalid);
        if (!args.TryGuid(JournalIdField, out var journalId) || journalId is null) return Invalid(JournalIdField);
        if (owner is null || authority is null || company is null || user is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        AccountingApiResult<JournalDetailV1> result;
        try { result = await owner.GetJournalAsync(journalId.Value, token); }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(await Fence() ?? AiToolOutcomeV1.Unavailable); }
        token.ThrowIfCancellationRequested();
        if (!Current()) return new(AiToolOutcomeV1.Denied);
        if (result is null) return new(AiToolOutcomeV1.Unavailable);
        if (result.Status != AccountingApiStatus.Ok)
            return new(await Fence() ?? (result.Status switch { AccountingApiStatus.Denied => AiToolOutcomeV1.Denied,
                AccountingApiStatus.NotFound => AiToolOutcomeV1.NotFound, _ => AiToolOutcomeV1.Unavailable }));
        var detail = result.Resource;
        if (detail?.Journal is not { } journal || journal.JournalId != journalId || journal.SourceId == Guid.Empty
            || journal.CurrencyId == Guid.Empty || journal.PeriodId == Guid.Empty || journal.LinkedJournalId == Guid.Empty
            || journal.StoredAtUtc == default || journal.StoredAtUtc.Offset != TimeSpan.Zero
            || !AiExactDecimalV1.TryParse(journal.TotalDebit, out _) || !AiExactDecimalV1.TryParse(journal.TotalCredit, out _)
            || detail.Lines is null || detail.Lines.Count != journal.LineCount
            || detail.Lines.Any(line => line is null || line.LineNumber < 1 || line.AccountId == Guid.Empty
                || !AiExactDecimalV1.TryParse(line.Debit, out _) || !AiExactDecimalV1.TryParse(line.Credit, out _))
            || detail.Lines.Select(line => line.LineNumber).Distinct().Count() != detail.Lines.Count)
            return new(AiToolOutcomeV1.Unavailable);
        // Both records are immutable native DTOs; detach the outer collection before the final awaited fence.
        var snapshot = new JournalDetailV1(journal, detail.Lines.ToArray());
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(snapshot, Json));
        if (await Fence() is { } late) return new(late);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, journalId.Value,
            AccountingJournalSummaryAiTextV1.SourceTitle, AiSourceVersionV1.Of([json]), journal.StoredAtUtc, AiDataClassV1.Confidential));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            token.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, token);
            token.ThrowIfCancellationRequested();
            return Current() ? refusal : AiToolOutcomeV1.Denied;
        }
    }
    private static AiReadResultV1 Invalid(string field) => new(AiToolOutcomeV1.Invalid, invalidFields: [field]);
}
