using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static GoymenERP.Modules.Finance.Infrastructure.FinancePartyWorkingTermsStore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Peşin müşteri kuralı, Adım 1 (SENTETIK onay kaydı 22 Aralık 2026, proje; proje 22 Aralık
/// düzeltmeleri): the account's working terms ("çalışma şekli") master, beside the credit limit master it shares its
/// fences, its party check and its audit envelopes with. It moves no money.
/// <list type="bullet">
/// <item><b>No default:</b> an account without an approved record is NotSelected; NotSelected is never a choice.</item>
/// <item><b>Authority (FNS-D27a (1), the limit's):</b> a holder of <c>finance.credit-limits.approve</c> decides in ONE step; a
/// holder of only <c>finance.credit-limits.propose</c> proposes and an approver other than the proposer approves or rejects.
/// No new permission name, no mandatory second approval.</item>
/// <item><b>Revision:</b> every change names the account's working terms revision ("0" before the first approved record);
/// an approved record takes the next one, unique per account. A stale revision is a recorded 409.</item>
/// <item><b>Credit → Cash:</b> refused while the account has a live (approved, set) credit limit or a pending limit
/// proposal (<c>working_terms_cash_has_credit_limit</c> / <c>working_terms_cash_has_limit_proposal</c>); checked again at
/// approval. A limit write racing the change loses or wins as a whole: the limit write bumps the effective record's
/// <c>LimitFence</c> (a concurrency token) and the change supersedes that record under the same token.</item>
/// <item><b>Audit (ADR-009):</b> who, when, the reason and the source (direct, proposal, opening file) with the old and the
/// new value; idempotency as the limit master (ADR-011).</item>
/// </list>
/// The commands are explicit interface members (<see cref="IFinancePartyWorkingTermsMaster"/>), so the credit limit
/// master's own <c>SetAsync</c>/<c>ProposeAsync</c>/… keep their unambiguous calls.
/// </summary>
public sealed partial class FinancePartyCreditLimitService : IFinancePartyWorkingTermsMaster
{
    public const string TermsSetCommand = "finance.working-terms.set";
    public const string TermsProposeCommand = "finance.working-terms.propose";
    public const string TermsApproveCommand = "finance.working-terms.approve";
    public const string TermsRejectCommand = "finance.working-terms.reject";
    private const string TermsEntityType = "Finance.PartyWorkingTerms";

    async Task<PartyWorkingTermsCommandResult> IFinancePartyWorkingTermsMaster.SetAsync(FinanceContext context,
        CommandMetadata metadata, PartyWorkingTermsSetRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveCreditLimit;
        if (await StartAsync(context, metadata, action, null, cancellationToken) is { } refused)
        {
            return ToTerms(refused);
        }

        if (TermsShapeRefusal(context, request.Terms, request.Reason, request.ExpectedRevision) is { } shape)
        {
            return shape;
        }

        var payloadHash = PayloadHash(TermsSetCommand, request);
        if (await PriorTermsAsync(context, metadata, action, TermsSetCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (TermsRequestRefusal(context, request.PartyId, request.CompanyAccountId, request.Terms, request.Reason,
                request.ExpectedRevision) is { } invalid)
        {
            return invalid;
        }

        if (await PartyRefusalAsync(context, action, request.PartyId, request.CompanyAccountId, requireActive: false,
                cancellationToken) is { } partyRefused)
        {
            return ToTerms(partyRefused);
        }

        var account = await TermsAccountAsync(request.CompanyAccountId, cancellationToken);
        if (await FenceAsync(context, action, null, cancellationToken) is { } afterRead)
        {
            return ToTerms(afterRead);
        }

        if (!string.Equals(VersionText(account.Revision), request.ExpectedRevision, StringComparison.Ordinal))
        {
            return await TerminalTermsAsync(context, metadata, action, TermsSetCommand, payloadHash, targetId: null,
                TermsRefused(context, CommandOutcome.VersionConflict, Issue("expectedRevision", "version_conflict")),
                cancellationToken);
        }

        var terms = StoredTerms(request.Terms);
        if (await TermsStateRefusalAsync(context, account, request.PartyId, request.CompanyAccountId, terms, cancellationToken)
            is { } stateRefused)
        {
            return stateRefused;
        }

        var now = timeProvider.GetUtcNow();
        var before = TermsAccountAudit(account.Effective, account.Pending);
        // A direct change by an approver supersedes the pending proposal too (it could never be approved after it).
        if (account.Pending is { } pending)
        {
            SupersedeTerms(pending, now);
        }

        if (account.Effective is { } effective)
        {
            SupersedeTerms(effective, now);
        }

        var row = NewApprovedTerms(context, request.PartyId, request.CompanyAccountId, terms, SourceDirect, sourceReference: null,
            request.Reason, account.Revision, now);
        dbContext.PartyWorkingTerms.Add(row);
        var result = TermsSucceeded(context, row);
        AddTermsCommand(context, metadata, TermsSetCommand, payloadHash, row.Id, result, now);
        var approval = JsonSerializer.Serialize(new { rule = "FNS-D27a(1)", decision = "Sinan 22.12.2026", approvedBy = context.ActorId, direct = true },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        TermsAudit(context, metadata, envelopes.Approve, row.Id, "finance.working-terms.set.v1", "Set", versionBefore: null,
            row.Version, before, TermsRecordAudit(row), approval,
            "Cari hesap çalışma şekli (onay yetkilisi tek adımda; para etkisi yok): " + request.Reason);
        return await SaveTermsAsync(context, metadata, action, TermsSetCommand, payloadHash, result, cancellationToken);
    }

    async Task<PartyWorkingTermsCommandResult> IFinancePartyWorkingTermsMaster.ProposeAsync(FinanceContext context,
        CommandMetadata metadata, PartyWorkingTermsProposeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ProposeCreditLimit;
        if (await StartAsync(context, metadata, action, null, cancellationToken) is { } refused)
        {
            return ToTerms(refused);
        }

        if (TermsShapeRefusal(context, request.Terms, request.Reason, request.ExpectedRevision) is { } shape)
        {
            return shape;
        }

        var payloadHash = PayloadHash(TermsProposeCommand, request);
        if (await PriorTermsAsync(context, metadata, action, TermsProposeCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (TermsRequestRefusal(context, request.PartyId, request.CompanyAccountId, request.Terms, request.Reason,
                request.ExpectedRevision) is { } invalid)
        {
            return invalid;
        }

        if (await PartyRefusalAsync(context, action, request.PartyId, request.CompanyAccountId, requireActive: false,
                cancellationToken) is { } partyRefused)
        {
            return ToTerms(partyRefused);
        }

        var account = await TermsAccountAsync(request.CompanyAccountId, cancellationToken);
        if (await FenceAsync(context, action, null, cancellationToken) is { } afterRead)
        {
            return ToTerms(afterRead);
        }

        if (!string.Equals(VersionText(account.Revision), request.ExpectedRevision, StringComparison.Ordinal))
        {
            return await TerminalTermsAsync(context, metadata, action, TermsProposeCommand, payloadHash, targetId: null,
                TermsRefused(context, CommandOutcome.VersionConflict, Issue("expectedRevision", "version_conflict")),
                cancellationToken);
        }

        if (account.Pending is not null)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed,
                Issue("companyAccountId", PartyWorkingTermsCodesV1.ProposalPending));
        }

        var terms = StoredTerms(request.Terms);
        if (await TermsStateRefusalAsync(context, account, request.PartyId, request.CompanyAccountId, terms, cancellationToken)
            is { } stateRefused)
        {
            return stateRefused;
        }

        var now = timeProvider.GetUtcNow();
        var row = new PartyWorkingTermsRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            PartyId = request.PartyId,
            CompanyAccountId = request.CompanyAccountId,
            Terms = terms,
            Status = Proposed,
            Source = SourceProposal,
            Reason = request.Reason,
            BaseRevision = account.Revision,
            Version = 1,
            ProposedBy = context.ActorId,
            ProposedAtUtc = now,
            UpdatedAtUtc = now,
        };
        dbContext.PartyWorkingTerms.Add(row);
        var result = TermsSucceeded(context, row);
        AddTermsCommand(context, metadata, TermsProposeCommand, payloadHash, row.Id, result, now);
        TermsAudit(context, metadata, envelopes.Propose, row.Id, "finance.working-terms.proposed.v1", "Propose",
            versionBefore: null, row.Version, TermsAccountAudit(account.Effective, null), TermsRecordAudit(row),
            approvalContextJson: null,
            "Cari hesap çalışma şekli önerisi (onaylanana kadar geçerli değer değişmez; para etkisi yok): " + request.Reason);
        return await SaveTermsAsync(context, metadata, action, TermsProposeCommand, payloadHash, result, cancellationToken);
    }

    async Task<PartyWorkingTermsCommandResult> IFinancePartyWorkingTermsMaster.ApproveAsync(FinanceContext context,
        CommandMetadata metadata, PartyWorkingTermsApproveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveCreditLimit;
        if (await StartAsync(context, metadata, action, request.ProposalId, cancellationToken) is { } refused)
        {
            return ToTerms(refused);
        }

        if (ProposalIdentityRefusal(context, request.ProposalId, request.ExpectedVersion) is { } malformed)
        {
            return ToTerms(malformed);
        }

        var payloadHash = PayloadHash(TermsApproveCommand, request);
        if (await PriorTermsAsync(context, metadata, action, TermsApproveCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await TermsDecisionTargetAsync(context, metadata, TermsApproveCommand, payloadHash,
            request.ProposalId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        if (await PartyRefusalAsync(context, action, row!.PartyId, row.CompanyAccountId, requireActive: false,
                cancellationToken) is { } partyRefused)
        {
            return ToTerms(partyRefused);
        }

        var account = await TermsAccountAsync(row.CompanyAccountId, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterRead)
        {
            return ToTerms(afterRead);
        }

        // The account moved since the proposal was made: approving it would overwrite a change its approver never saw.
        if (row.BaseRevision != account.Revision)
        {
            return await TerminalTermsAsync(context, metadata, action, TermsApproveCommand, payloadHash, row.Id,
                TermsRefused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", PartyWorkingTermsCodesV1.RevisionStale)),
                cancellationToken);
        }

        // The Cash rule is checked again at approval: a limit may have been set or proposed since the proposal.
        if (await TermsStateRefusalAsync(context, account with { Pending = null }, row.PartyId, row.CompanyAccountId, row.Terms,
                cancellationToken) is { } stateRefused)
        {
            return stateRefused;
        }

        var now = timeProvider.GetUtcNow();
        var before = TermsAccountAudit(account.Effective, row);
        if (account.Effective is { } effective)
        {
            SupersedeTerms(effective, now);
        }

        var versionBefore = row.Version;
        row.Status = Approved;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.AccountRevision = checked(account.Revision + 1);
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = TermsSucceeded(context, row);
        AddTermsCommand(context, metadata, TermsApproveCommand, payloadHash, row.Id, result, now);
        var approval = JsonSerializer.Serialize(
            new { rule = "FNS-D27a(1)", decision = "Sinan 22.12.2026", proposedBy = row.ProposedBy, approvedBy = context.ActorId },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        TermsAudit(context, metadata, envelopes.Approve, row.Id, "finance.working-terms.approved.v1", "Approve", versionBefore,
            row.Version, before, TermsRecordAudit(row), approval,
            "Cari hesap çalışma şekli öneri onayı (önerenden farklı tek onay; para etkisi yok): " + row.Reason);
        return await SaveTermsAsync(context, metadata, action, TermsApproveCommand, payloadHash, result, cancellationToken);
    }

    async Task<PartyWorkingTermsCommandResult> IFinancePartyWorkingTermsMaster.RejectAsync(FinanceContext context,
        CommandMetadata metadata, PartyWorkingTermsRejectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveCreditLimit;
        if (await StartAsync(context, metadata, action, request.ProposalId, cancellationToken) is { } refused)
        {
            return ToTerms(refused);
        }

        if (ProposalIdentityRefusal(context, request.ProposalId, request.ExpectedVersion) is { } malformed)
        {
            return ToTerms(malformed);
        }

        if (!IsCanonical(request.Reason))
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        }

        if (request.Reason.Length > ReasonMaximumLength)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"));
        }

        var payloadHash = PayloadHash(TermsRejectCommand, request);
        if (await PriorTermsAsync(context, metadata, action, TermsRejectCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await TermsDecisionTargetAsync(context, metadata, TermsRejectCommand, payloadHash,
            request.ProposalId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        var now = timeProvider.GetUtcNow();
        var versionBefore = row!.Version;
        var before = TermsRecordAudit(row);
        row.Status = Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.RejectionReason = request.Reason;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = TermsSucceeded(context, row);
        AddTermsCommand(context, metadata, TermsRejectCommand, payloadHash, row.Id, result, now);
        var decision = JsonSerializer.Serialize(new { rule = "FNS-D27a(1)", proposedBy = row.ProposedBy, rejectedBy = context.ActorId },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        TermsAudit(context, metadata, envelopes.Approve, row.Id, "finance.working-terms.rejected.v1", "Reject", versionBefore,
            row.Version, before, TermsRecordAudit(row), decision,
            "Cari hesap çalışma şekli öneri reddi (geçerli değer değişmez): " + request.Reason);
        return await SaveTermsAsync(context, metadata, action, TermsRejectCommand, payloadHash, result, cancellationToken);
    }

    public async Task<ReadResult<PartyWorkingTermsAccountView>> GetAccountAsync(FinanceContext context, Guid partyId,
        Guid companyAccountId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (await ReadFenceAsync(context, null, cancellationToken) is { } outcome)
        {
            return new ReadResult<PartyWorkingTermsAccountView>(outcome, null);
        }

        if (partyId == Guid.Empty || companyAccountId == Guid.Empty)
        {
            return new ReadResult<PartyWorkingTermsAccountView>(ReadOutcome.NotFound, null);
        }

        var party = await parties.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
        if (party.Outcome != ReadOutcome.Found || party.Resource is not { } resource)
        {
            return new ReadResult<PartyWorkingTermsAccountView>(
                party.Outcome is ReadOutcome.Denied or ReadOutcome.NotFound ? party.Outcome : ReadOutcome.Unavailable, null);
        }

        if (resource.CompanyId != context.CompanyId || resource.PartyId != partyId || resource.CompanyAccountId != companyAccountId)
        {
            return new ReadResult<PartyWorkingTermsAccountView>(ReadOutcome.NotFound, null);
        }

        var seesProposals = await SeesProposalsAsync(context, cancellationToken);
        var live = await dbContext.PartyWorkingTerms.AsNoTracking()
            .Where(row => row.CompanyAccountId == companyAccountId && (row.Status == Proposed || row.Status == Approved))
            .ToListAsync(cancellationToken);
        var revision = await RevisionAsync(dbContext, companyAccountId, cancellationToken);
        if (await ReadFenceAsync(context, null, cancellationToken) is { } again)
        {
            return new ReadResult<PartyWorkingTermsAccountView>(again, null);
        }

        // Records of another party on this account are never shown as this party's (Counterparty moved it): not found.
        if (live.Any(row => row.PartyId != partyId))
        {
            return new ReadResult<PartyWorkingTermsAccountView>(ReadOutcome.NotFound, null);
        }

        var effective = live.SingleOrDefault(row => row.Status == Approved);
        var pending = seesProposals ? live.SingleOrDefault(row => row.Status == Proposed) : null;
        return new ReadResult<PartyWorkingTermsAccountView>(ReadOutcome.Found, new PartyWorkingTermsAccountView(
            context.CompanyId, partyId, companyAccountId, TermsOf(effective?.Terms), effective is null ? null : TermsView(effective),
            pending is null ? null : TermsView(pending), VersionText(revision),
            pending is not null && string.Equals(pending.ProposedBy, context.ActorId, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Refusals that come before the payload hash: a reason or revision missing, or a terms value the enum serializer cannot
    /// write (no canonical payload text).
    /// </summary>
    private static PartyWorkingTermsCommandResult? TermsShapeRefusal(FinanceContext context, PartyWorkingTerms terms,
        string? reason, string? expectedRevision)
    {
        if (reason is null)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        }

        if (expectedRevision is null)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("expectedRevision", "identity_required"));
        }

        return Enum.IsDefined(terms)
            ? null
            : TermsRefused(context, CommandOutcome.ValidationFailed, Issue("terms", PartyWorkingTermsCodesV1.TermsInvalid));
    }

    private static PartyWorkingTermsCommandResult? TermsRequestRefusal(FinanceContext context, Guid partyId,
        Guid companyAccountId, PartyWorkingTerms terms, string reason, string expectedRevision)
    {
        if (AccountRefusal(context, partyId, companyAccountId, expectedRevision) is { } malformed)
        {
            return ToTerms(malformed);
        }

        if (terms is not (PartyWorkingTerms.Credit or PartyWorkingTerms.Cash))
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("terms", PartyWorkingTermsCodesV1.TermsInvalid));
        }

        if (!IsCanonical(reason))
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        }

        return reason.Length > ReasonMaximumLength
            ? TermsRefused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"))
            : null;
    }

    /// <summary>
    /// The state rules of a change to <paramref name="terms"/>: the records name this party, the value changes, and a change
    /// to Cash finds no live (approved, set) credit limit and no pending limit proposal.
    /// </summary>
    private async Task<PartyWorkingTermsCommandResult?> TermsStateRefusalAsync(FinanceContext context, TermsAccountState account,
        Guid partyId, Guid companyAccountId, int terms, CancellationToken cancellationToken)
    {
        if (account.OtherParty(partyId))
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("companyAccountId", "party_account_ineligible"));
        }

        if (account.Effective?.Terms == terms)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed, Issue("terms", PartyWorkingTermsCodesV1.Unchanged));
        }

        if (terms != Cash)
        {
            return null;
        }

        var (liveLimit, pendingProposal) = await LimitStateAsync(dbContext, companyAccountId, cancellationToken);
        if (liveLimit)
        {
            return TermsRefused(context, CommandOutcome.ValidationFailed,
                Issue("terms", PartyWorkingTermsCodesV1.CashHasCreditLimit));
        }

        return pendingProposal
            ? TermsRefused(context, CommandOutcome.ValidationFailed, Issue("terms", PartyWorkingTermsCodesV1.CashHasLimitProposal))
            : null;
    }

    private async Task<(PartyWorkingTermsRow? Row, PartyWorkingTermsCommandResult? Refusal)> TermsDecisionTargetAsync(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash, Guid proposalId,
        string expectedVersion, CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ApproveCreditLimit;
        var row = await dbContext.PartyWorkingTerms.SingleOrDefaultAsync(candidate => candidate.Id == proposalId,
            cancellationToken);
        if (row is null)
        {
            // Another company's record is not visible either: the same answer, nothing leaks.
            return (null, await TerminalTermsAsync(context, metadata, action, command, payloadHash, targetId: null,
                TermsRefused(context, CommandOutcome.ValidationFailed, Issue("proposalId", PartyWorkingTermsCodesV1.ProposalNotFound)),
                cancellationToken));
        }

        if (!string.Equals(VersionText(row.Version), expectedVersion, StringComparison.Ordinal))
        {
            return (null, await TerminalTermsAsync(context, metadata, action, command, payloadHash, row.Id,
                TermsRefused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken));
        }

        if (row.Status != Proposed || row.Source != SourceProposal)
        {
            return (null, TermsRefused(context, CommandOutcome.ValidationFailed, Issue("proposalId", PartyWorkingTermsCodesV1.NotProposed)));
        }

        return string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal)
            ? (null, TermsRefused(context, CommandOutcome.Denied, Issue("approval", "finance_approver_is_proposer")))
            : (row, null);
    }

    /// <summary>The account's live working terms rows (tracked, for a write), its revision and every party they name.</summary>
    private async Task<TermsAccountState> TermsAccountAsync(Guid companyAccountId, CancellationToken cancellationToken)
    {
        var live = await dbContext.PartyWorkingTerms
            .Where(row => row.CompanyAccountId == companyAccountId && (row.Status == Proposed || row.Status == Approved))
            .ToListAsync(cancellationToken);
        var revision = await RevisionAsync(dbContext, companyAccountId, cancellationToken);
        var other = await dbContext.PartyWorkingTerms.AsNoTracking()
            .Where(row => row.CompanyAccountId == companyAccountId)
            .Select(row => row.PartyId).Distinct().ToListAsync(cancellationToken);
        return new TermsAccountState(live.SingleOrDefault(row => row.Status == Approved),
            live.SingleOrDefault(row => row.Status == Proposed), revision, other);
    }

    private sealed record TermsAccountState(PartyWorkingTermsRow? Effective, PartyWorkingTermsRow? Pending, long Revision,
        IReadOnlyList<Guid> Parties)
    {
        public bool OtherParty(Guid partyId) => Parties.Any(party => party != partyId);
    }

    internal static PartyWorkingTermsRow NewApprovedTerms(FinanceContext context, Guid partyId, Guid companyAccountId, int terms,
        int source, string? sourceReference, string reason, long revision, DateTimeOffset now, Guid? id = null) =>
        new PartyWorkingTermsRow
        {
            Id = id ?? Guid.NewGuid(),
            CompanyId = context.CompanyId,
            PartyId = partyId,
            CompanyAccountId = companyAccountId,
            Terms = terms,
            Status = Approved,
            Source = source,
            SourceReference = sourceReference,
            Reason = reason,
            BaseRevision = revision,
            AccountRevision = checked(revision + 1),
            Version = 1,
            ProposedBy = context.ActorId,
            ProposedAtUtc = now,
            DecidedBy = context.ActorId,
            DecidedAtUtc = now,
            UpdatedAtUtc = now,
        };

    internal static void SupersedeTerms(PartyWorkingTermsRow row, DateTimeOffset now)
    {
        row.Status = Superseded;
        row.SupersededAtUtc = now;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
    }

    private static int StoredTerms(PartyWorkingTerms terms) => terms switch
    {
        PartyWorkingTerms.Credit => Credit,
        PartyWorkingTerms.Cash => Cash,
        _ => throw new InvalidOperationException("Çalışma şekli seçilmeden kaydedilmez."),
    };

    internal static PartyWorkingTermsRecordView TermsView(PartyWorkingTermsRow row) =>
        new PartyWorkingTermsRecordView(row.Id, row.CompanyId, row.PartyId, row.CompanyAccountId, TermsOf(row.Terms),
            row.Status switch
            {
                Proposed => PartyWorkingTermsStatus.Proposed,
                Approved => PartyWorkingTermsStatus.Approved,
                Rejected => PartyWorkingTermsStatus.Rejected,
                Superseded => PartyWorkingTermsStatus.Superseded,
                _ => throw new InvalidOperationException("Çalışma şekli kayıt durumu tanınmıyor."),
            },
            row.Source switch
            {
                SourceDirect => PartyWorkingTermsSource.Direct,
                SourceProposal => PartyWorkingTermsSource.Proposal,
                SourceOpeningBatch => PartyWorkingTermsSource.OpeningBatch,
                _ => throw new InvalidOperationException("Çalışma şekli kaynağı tanınmıyor."),
            },
            row.Reason, row.AccountRevision is { } revision ? VersionText(revision) : null, row.RejectionReason,
            row.ProposedAtUtc, row.DecidedAtUtc, row.SupersededAtUtc, VersionText(row.Version));

    private async Task<PartyWorkingTermsCommandResult?> PriorTermsAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.PartyWorkingTermsCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return TermsRefused(context, CommandOutcome.IdempotencyConflict);
        }

        if (await FenceAsync(context, action, prior.PartyWorkingTermsId, cancellationToken) is { } fenced)
        {
            return ToTerms(fenced);
        }

        var stored = JsonSerializer.Deserialize<PartyWorkingTermsCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı komut sonucu okunamadı.");
        return stored with { IsReplay = true };
    }

    private void AddTermsCommand(FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? targetId, PartyWorkingTermsCommandResult result, DateTimeOffset now) =>
        dbContext.PartyWorkingTermsCommands.Add(new PartyWorkingTermsCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            PartyWorkingTermsId = targetId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    /// <summary>One save, fenced again right before it; a lost race answers a same-key winner or <c>concurrent_change</c>.</summary>
    private async Task<PartyWorkingTermsCommandResult> SaveTermsAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, PartyWorkingTermsCommandResult result,
        CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, result.Resource?.Id, cancellationToken) is { } fenced)
        {
            dbContext.ChangeTracker.Clear();
            return ToTerms(fenced);
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsLostRace(exception))
        {
            dbContext.ChangeTracker.Clear();
            if (await PriorTermsAsync(context, metadata, action, command, payloadHash, cancellationToken) is { } prior)
            {
                return prior;
            }

            return TermsRefused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }

        return result;
    }

    /// <summary>ADR-011 §7: an authorized terminal refusal is recorded alone (no change, no audit) and answered.</summary>
    private Task<PartyWorkingTermsCommandResult> TerminalTermsAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, Guid? targetId, PartyWorkingTermsCommandResult refusal,
        CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        AddTermsCommand(context, metadata, command, payloadHash, targetId, refusal, timeProvider.GetUtcNow());
        return SaveTermsAsync(context, metadata, action, command, payloadHash, refusal, cancellationToken);
    }

    private void TermsAudit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, Guid recordId,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string? approvalContextJson, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, eventType, TermsEntityType, recordId.ToString("D"), operation, versionBefore, versionAfter,
            AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes, before, after,
            reason.Length > 1000 ? reason[..1000] : reason, approvalContextJson, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, context.CorrelationId, context.CausationId,
            metadata.IdempotencyKey));

    internal static string TermsAccountAudit(PartyWorkingTermsRow? effective, PartyWorkingTermsRow? other) =>
        JsonSerializer.Serialize(new
        {
            terms = TermsOf(effective?.Terms).ToString(),
            effective = effective is null ? null : TermsRecordAuditObject(effective),
            other = other is null ? null : TermsRecordAuditObject(other),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    internal static string TermsRecordAudit(PartyWorkingTermsRow row) =>
        JsonSerializer.Serialize(TermsRecordAuditObject(row), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static object TermsRecordAuditObject(PartyWorkingTermsRow row) => new
    {
        row.Id,
        version = VersionText(row.Version),
        terms = TermsOf(row.Terms).ToString(),
        status = row.Status,
        source = row.Source,
        row.SourceReference,
        row.PartyId,
        row.CompanyAccountId,
        row.Reason,
        baseRevision = VersionText(row.BaseRevision),
        accountRevision = row.AccountRevision is { } revision ? VersionText(revision) : null,
        row.ProposedBy,
        row.DecidedBy,
        row.RejectionReason,
    };

    private static PartyWorkingTermsCommandResult TermsSucceeded(FinanceContext context, PartyWorkingTermsRow row) =>
        new PartyWorkingTermsCommandResult(CommandOutcome.Succeeded, TermsView(row), IsReplay: false, context.CorrelationId, []);

    private static PartyWorkingTermsCommandResult TermsRefused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new PartyWorkingTermsCommandResult(outcome, null, IsReplay: false, context.CorrelationId, issues);

    private static PartyWorkingTermsCommandResult ToTerms(PartyCreditLimitCommandResult refusal) =>
        new PartyWorkingTermsCommandResult(refusal.Outcome, null, refusal.IsReplay, refusal.OriginalCorrelationId, refusal.Issues);

    /// <summary>
    /// A credit limit write's working terms rule (Set direct, Set proposal, Set approval): the account must be Credit, and
    /// the effective record's fence moves in this save. The caller saves at once.
    /// </summary>
    private async Task<PartyCreditLimitCommandResult?> LimitTermsRefusalAsync(FinanceContext context, Guid companyAccountId,
        CancellationToken cancellationToken) =>
        await RequireCreditAndFenceAsync(dbContext, companyAccountId, cancellationToken) is { } code
            ? Refused(context, CommandOutcome.ValidationFailed, Issue("companyAccountId", code))
            : null;
}
