using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class NormalJournalDraftLifecycleV1Tests
{
    private static readonly Guid Company = Guid.Parse("a0000000-0000-4000-8000-0000000000a1");
    private static readonly Guid Actor = Guid.Parse("a0000000-0000-4000-8000-0000000000b1");

    [Fact]
    public async Task Create_only_authority_never_approves_a_normal_draft()
    {
        var store = new MemoryStore(Record());
        var service = Service(store, new PermissionAuthority(create: Granted(), approve: PermissionScope.Denied));

        var result = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "key-create-only");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Equal(0, store.Approvals);
    }

    [Fact]
    public async Task The_preparer_may_not_approve_the_normal_draft_even_with_the_narrow_approval_grant()
    {
        // ROL-D14 / FNS-D136 (S25): the grant does not let the preparer approve their own draft.
        var store = new MemoryStore(Record());
        var service = Service(store, new PermissionAuthority(create: Granted(), approve: Granted()));

        var result = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "key-self-approve");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
        Assert.Equal(0, store.Approvals);
    }

    [Fact]
    public async Task Another_user_with_the_narrow_approval_grant_approves_the_normal_draft()
    {
        var anotherPreparer = Guid.Parse("a0000000-0000-4000-8000-0000000000b2");
        var store = new MemoryStore(Record() with { PreparedByUserId = anotherPreparer });
        var service = Service(store, new PermissionAuthority(create: Granted(), approve: Granted()));

        var result = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "key-other-approve");

        Assert.Equal(AccountingApiStatus.Ok, result.Status);
        Assert.Equal(Actor, result.Resource!.ApprovedByUserId);
        Assert.Equal("Approved", result.Resource.Status);
        Assert.Equal(1, store.Approvals);
    }

    [Theory]
    [InlineData(NormalJournalDraftSourceStateV1.Stands, AccountingApiStatus.Ok, null)]
    [InlineData(NormalJournalDraftSourceStateV1.Changed, AccountingApiStatus.Conflict, NormalJournalDraftPreparationCodesV1.VersionConflict)]
    [InlineData(NormalJournalDraftSourceStateV1.Unavailable, AccountingApiStatus.Unavailable, null)]
    public async Task Approval_posts_a_sourced_draft_only_while_its_source_stands_and_gives_the_source_back_after_its_transaction(
        NormalJournalDraftSourceStateV1 state, AccountingApiStatus status, string? code)
    {
        var store = new MemoryStore(Sourced());
        var approvalsAtRelease = -1;
        var source = new SyntheticSourceHold(state) { OnRelease = () => approvalsAtRelease = store.Approvals };

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), source)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "key-source-state");

        Assert.Equal((status, code), (result.Status, result.Code));
        var posted = status == AccountingApiStatus.Ok ? 1 : 0;
        Assert.Equal((posted, posted, 1, 1), (store.Approvals, approvalsAtRelease, source.Asked, source.Released));
    }

    [Fact]
    public async Task Approval_refuses_a_sourced_draft_whose_source_is_unreadable_or_reversed_and_leaves_a_draft_without_a_source_route_alone()
    {
        var authority = new PermissionAuthority(create: Granted(), approve: Granted());
        var sourced = new MemoryStore(Sourced());
        var plain = new MemoryStore(Record() with { PreparedByUserId = Guid.Parse("a0000000-0000-4000-8000-0000000000b3") });

        var refused = await Service(sourced, authority).ApproveAsync(sourced.Record.Id, 1, Guid.NewGuid(), "key-unreadable");
        var approved = await Service(plain, authority).ApproveAsync(plain.Record.Id, 1, Guid.NewGuid(), "key-plain");

        Assert.Equal((AccountingApiStatus.Unavailable, 0), (refused.Status, sourced.Approvals));
        Assert.Equal((AccountingApiStatus.Ok, 1), (approved.Status, plain.Approvals));
    }

    /// <summary>A sourced draft prepared by another user, so the approver is never its preparer (S25 / FNS-D136).</summary>
    private static NormalJournalDraftRecordV1 Sourced()
    {
        var record = Record() with { PreparedByUserId = Guid.Parse("a0000000-0000-4000-8000-0000000000b3") };
        return record with { Request = record.Request with { Consumer = NormalJournalDraftPublicServiceV1.Consumer } };
    }

    [Fact]
    public async Task A_saved_normal_draft_can_be_reopened_but_not_approved_by_its_preparer()
    {
        var draft = Draft();
        var store = new MemoryStore(Record());
        var authority = new PermissionAuthority(create: Granted(), approve: Granted());

        var created = await Service(store, authority).CreateAsync(draft, "key-save-close");

        Assert.Equal(AccountingApiStatus.Created, created.Status);
        Assert.Equal(draft.Id, created.Resource!.DraftId);
        Assert.Equal(1, created.Resource.Version);
        Assert.Equal("Draft", created.Resource.Status);
        Assert.Equal(Actor, created.Resource.PreparedByUserId);

        // A new service instance represents closing and reopening the client while retaining the durable store.
        var reopened = await store.FindNormalDraftAsync(draft.Id);
        Assert.NotNull(reopened);
        Assert.Equal(draft.Id, reopened.Id);
        Assert.Equal(1, reopened.Version);
        Assert.Equal(NormalJournalDraftStatusV1.Draft, reopened.Status);

        var periodId = Guid.Parse("e0000000-0000-4000-8000-000000000001");
        var approved = await Service(store, authority).ApproveAsync(
            reopened.Id, reopened.Version, periodId, "key-reopen-approve");

        Assert.Equal(AccountingApiStatus.Denied, approved.Status);
        Assert.Null(approved.Resource);
        Assert.Equal(1, store.Creates);
        Assert.Equal(0, store.Approvals);
        Assert.Equal(NormalJournalDraftStatusV1.Draft, (await store.FindNormalDraftAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task Create_authority_reads_only_its_own_draft_while_approve_authority_reads_company_drafts()
    {
        var anotherPreparer = Guid.Parse("a0000000-0000-4000-8000-0000000000b2");
        var store = new MemoryStore(Record() with { PreparedByUserId = anotherPreparer });

        var createOnly = await Service(store,
            new PermissionAuthority(create: Granted(), approve: PermissionScope.Denied))
            .ReadAsync(store.Record.Id);
        var approver = await Service(store,
            new PermissionAuthority(create: PermissionScope.Denied, approve: Granted()))
            .ReadAsync(store.Record.Id);

        Assert.Equal(AccountingApiStatus.Denied, createOnly.Status);
        Assert.Equal(AccountingApiStatus.Ok, approver.Status);
        Assert.Equal(store.Record.Id, approver.Resource!.DraftId);
    }

    [Fact]
    public async Task Approval_authority_lost_at_the_final_store_fence_is_refused()
    {
        var answers = Enumerable.Repeat(Granted(), 5).Append(PermissionScope.Denied).ToArray();
        var store = new MemoryStore(Record());
        var service = Service(store, new SequencedAuthority(answers));

        var result = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "key-revoked");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Equal(0, store.Approvals);
        Assert.Equal(NormalJournalDraftStatusV1.Draft, store.Record.Status);
    }

    [Fact]
    public async Task Create_authority_lost_after_the_owner_read_is_refused_without_effects()
    {
        var draft = Draft();
        var store = new MemoryStore(Record());
        var service = Service(store, new SequencedAuthority(Granted(), Granted(), PermissionScope.Denied));

        var result = await service.CreateAsync(draft, "key-create-revoked");

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Equal(0, store.Creates);
        Assert.Equal(0, store.Completions);
    }

    [Fact]
    public async Task Reordered_lines_with_the_same_idempotency_key_are_refused_and_preserve_the_first_snapshot()
    {
        var store = new MemoryStore(Record());
        var service = Service(store, new PermissionAuthority(create: Granted(), approve: Granted()));

        var first = await service.CreateAsync(Draft(), "key-line-order");
        var reordered = await service.CreateAsync(Draft(reverseLines: true), "key-line-order");

        Assert.Equal(AccountingApiStatus.Created, first.Status);
        Assert.Equal(AccountingApiStatus.Conflict, reordered.Status);
        Assert.Equal(AccountingApiCodes.IdempotencyConflict, reordered.Code);
        Assert.Equal(1, store.Creates);
        Assert.Equal(1, store.Completions);
        Assert.Collection(store.Record.Request.Lines,
            line => Assert.Equal("debit", line.MappingKey),
            line => Assert.Equal("credit", line.MappingKey));
    }

    [Fact]
    public async Task Prepared_v2_replay_is_answered_from_the_command_log_and_changed_fingerprint_conflicts()
    {
        var draft = Draft();
        var command = PreparedCommand(draft, new string('a', 64));
        var store = new MemoryStore(Record());
        var authority = new PermissionAuthority(create: Granted(), approve: Granted());
        var service = Service(store, authority);

        var first = await service.CreatePreparedAsync(draft, command, "prepared-v2-key");
        var replay = await Service(store, authority)
            .TryReplayPreparedCreateAsync(command, "prepared-v2-key");
        var conflict = await Service(store, authority).TryReplayPreparedCreateAsync(
            command with { ExpectedPreparationVersion = new string('b', 64) }, "prepared-v2-key");

        Assert.Equal(AccountingApiStatus.Created, first.Status);
        Assert.NotNull(replay);
        Assert.Equal(AccountingApiStatus.Created, replay!.Status);
        Assert.True(replay.IsReplay);
        Assert.NotNull(conflict);
        Assert.Equal(AccountingApiStatus.Conflict, conflict!.Status);
        Assert.Equal(AccountingApiCodes.IdempotencyConflict, conflict.Code);
        Assert.Equal(1, store.Creates);
        Assert.Equal(1, store.Completions);
    }

    [Fact]
    public async Task Prepared_v2_replay_requires_fresh_create_authority()
    {
        var draft = Draft();
        var command = PreparedCommand(draft, new string('a', 64));
        var store = new MemoryStore(Record());
        var granted = new PermissionAuthority(create: Granted(), approve: Granted());
        await Service(store, granted).CreatePreparedAsync(draft, command, "prepared-authority-key");

        var denied = await Service(store,
            new PermissionAuthority(create: PermissionScope.Denied, approve: Granted()))
            .TryReplayPreparedCreateAsync(command, "prepared-authority-key");

        Assert.NotNull(denied);
        Assert.Equal(AccountingApiStatus.Denied, denied!.Status);
    }

    private static NormalJournalDraftServiceV1 Service(
        MemoryStore store,
        IErpAuthorityRevalidationService authority,
        INormalJournalDraftSourceHoldPortV1? sources = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        var user = new FixedUser();
        var binding = new NormalJournalPermissionBindingV1();
        return new NormalJournalDraftServiceV1(
            store,
            store,
            new NormalJournalDraftApprovalPolicyV1(binding, authority, company, user),
            binding,
            authority,
            company,
            user,
            new FixedCorrelation(),
            sources ?? new SyntheticSourceHold(NormalJournalDraftSourceStateV1.Unavailable));
    }

    private static NormalJournalPreparedCreateCommandV2 PreparedCommand(
        NormalJournalDraftV1 draft,
        string preparationVersion) => new(
            draft.Id,
            draft.Request.Source.SourceId,
            draft.Request.Dates.TransactionDate,
            draft.Request.Dates.AccountingDate,
            draft.Request.Dates.ValueDate,
            preparationVersion,
            [.. draft.Request.Lines.Select(line => new NormalJournalPreparedCreateLineV2(
                line.Account!.Value.AccountId, line.Side, line.Amount!.Value))]);

    private static NormalJournalDraftRecordV1 Record()
        => Record(Draft());

    private static NormalJournalDraftRecordV1 Record(NormalJournalDraftV1 draft)
    {
        return new NormalJournalDraftRecordV1(
            draft.Id,
            draft.CompanyId,
            draft.Version,
            NormalJournalDraftStatusV1.Draft,
            draft.PreparedByUserId,
            draft.Request.Dates.RecordedAtUtc,
            null,
            null,
            null,
            null,
            draft.Rule.Mirror.SourceVersion,
            draft.Rule.Mirror.SourceSha256,
            draft.Rule.Mirror.ApprovedByUserId,
            draft.Rule.Mirror.ApprovedAtUtc,
            draft.Rule.ApprovedByUserId,
            draft.Rule.ApprovedAtUtc,
            draft.Request);
    }

    private static NormalJournalDraftV1 Draft(bool reverseLines = false)
    {
        var at = DateTimeOffset.Parse("2026-09-24T15:00:00Z");
        var debit = new AccountRef(Company, Guid.Parse("b0000000-0000-4000-8000-000000000001"));
        var credit = new AccountRef(Company, Guid.Parse("b0000000-0000-4000-8000-000000000002"));
        var mirror = new AccountPlanMirrorV1(Company, "synthetic-plan-v1", new string('a', 64), Actor, at,
        [
            new AccountPlanMirrorRowV1(debit, "SYNTHETIC-001", "Synthetic debit"),
            new AccountPlanMirrorRowV1(credit, "SYNTHETIC-002", "Synthetic credit"),
        ]);
        var rule = new NormalJournalPostingRuleV1(mirror, "synthetic-purpose", "synthetic-rule-v1", Actor, at,
        [
            new NormalJournalMappingV1("debit", PostingSide.Debit, debit),
            new NormalJournalMappingV1("credit", PostingSide.Credit, credit),
        ]);
        ProposedLine[] lines =
        [
            new ProposedLine("debit", debit, PostingSide.Debit, 10m),
            new ProposedLine("credit", credit, PostingSide.Credit, 10m),
        ];
        if (reverseLines) Array.Reverse(lines);

        var request = new PostingRequest(
            "synthetic-consumer",
            "synthetic-message",
            Guid.Parse("c0000000-0000-4000-8000-000000000001"),
            new SourceReference(Company, Guid.Parse("c0000000-0000-4000-8000-000000000002"),
                "synthetic-purpose"),
            "synthetic-rule-v1",
            Guid.Parse("d0000000-0000-4000-8000-000000000001"),
            new PostingDates(new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 24), null, at),
            lines);
        return Assert.IsType<NormalJournalDraftV1>(
            NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, Actor, mirror, rule).Draft);
    }

    private static PermissionScope Granted() => new(
        true,
        true,
        new HashSet<string>(["SYNTHETIC-ACCOUNTING-APPROVER"], StringComparer.Ordinal),
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid>());

    private sealed class PermissionAuthority(PermissionScope create, PermissionScope approve) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(
            string permission,
            Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == NormalJournalPermissionNamesV1.DraftCreate ? create : approve);
    }

    private sealed class SequencedAuthority(params PermissionScope[] answers) : IErpAuthorityRevalidationService
    {
        private int index;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(
            string permission,
            Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(answers[Math.Min(index++, answers.Length - 1)]);
    }

    private sealed class MemoryStore(NormalJournalDraftRecordV1 record)
        : IAccountingNormalJournalDraftStore, IAccountingCommandLog
    {
        // Explicit synthetic native protocol port. No relational transaction or Audit rollback claim.
        public async Task<AccountingApiResult<NormalJournalDraftViewV1>> RunNormalApprovalAsync(
            Func<bool, Task<AccountingApiResult<NormalJournalDraftViewV1>>> attempt,
            Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            try { return await attempt(false); }
            catch (NormalJournalApprovalRaceException race)
            {
                var result = await attempt(true);
                return !result.IsReplay && (result.Code == AccountingStoreCodes.ConcurrentChange
                    || race.NoWinnerCode == NormalJournalDraftStoreCodesV1.PostingConflict && result.Code == AccountingApiCodes.IdempotencyConflict)
                    ? result with { Code = race.NoWinnerCode } : result;
            }
        }
        private readonly List<AccountingCommandRecord> commands = [];
        public NormalJournalDraftRecordV1 Record { get; private set; } = record;
        public int Approvals { get; private set; }
        public int Creates { get; private set; }
        public int Completions { get; private set; }

        public async Task<(NormalJournalDraftRecordV1 Record, AccountingWriteOutcome Outcome)> CreateNormalDraftAsync(
            NormalJournalDraftV1 draft,
            Func<CancellationToken, Task> freshAuthorityFence,
            AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            await freshAuthorityFence(cancellationToken);
            Creates++;
            Record = NormalJournalDraftLifecycleV1Tests.Record(draft);
            if (metadata.Completion?.Invoke(Record) is { } command)
            {
                commands.Add(command);
                Completions++;
            }

            return (Record, AccountingWriteOutcome.Recorded);
        }

        public Task<NormalJournalDraftRecordV1?> FindNormalDraftAsync(
            Guid draftId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<NormalJournalDraftRecordV1?>(draftId == Record.Id ? Record : null);

        public async Task<NormalJournalDraftRecordV1> ApproveAndPostNormalDraftAsync(
            Guid draftId,
            long expectedVersion,
            Guid periodId,
            Guid approvedByUserId,
            Func<CancellationToken, Task> freshAuthorityFence,
            AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            await freshAuthorityFence(cancellationToken);
            await Task.Yield();
            await freshAuthorityFence(cancellationToken);
            Record = Record with
            {
                Version = 2,
                Status = NormalJournalDraftStatusV1.Approved,
                ApprovedByUserId = approvedByUserId,
                ApprovedAtUtc = DateTimeOffset.Parse("2026-09-24T17:00:00Z"),
                PeriodId = periodId,
                PostedJournalId = draftId,
            };
            Approvals++;
            if (metadata.Completion?.Invoke(Record) is { } command)
            {
                commands.Add(command);
                Completions++;
            }
            return Record;
        }

        /// <summary>
        /// How many original-key reads the owned key applock refuses first (SENTETIK). The real lock
        /// (<c>AccountingStore.SerializeOwnedCommandKeyAsync</c>) throws this race for every negative sp_getapplock answer:
        /// -1 timeout, -2 cancel, -3 deadlock victim.
        /// </summary>
        public int KeyLockRefusals { get; set; }

        public int KeyReads { get; private set; }

        public Task<AccountingCommandRecord?> FindCommandAsync(
            string commandName,
            string idempotencyKeyHash,
            CancellationToken cancellationToken = default)
        {
            KeyReads++;
            if (KeyLockRefusals > 0)
            {
                KeyLockRefusals--;
                throw new NormalJournalApprovalRaceException(AccountingStoreCodes.ConcurrentChange,
                    new InvalidOperationException("Owned approval key lock was refused: -3"));
            }

            return Task.FromResult(commands.SingleOrDefault(command =>
                command.CommandName == commandName && command.IdempotencyKeyHash == idempotencyKeyHash));
        }

        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken cancellationToken = default)
        {
            commands.Add(record);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([Company]);
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class FixedCorrelation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "synthetic-normal-journal";
        public string? CausationId => null;
        public string SourceChannel => "UnitTest";
        public string? ClientIpAddress => null;
        public string? UserAgent => null;
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) =>
            throw new NotSupportedException();
    }
}
