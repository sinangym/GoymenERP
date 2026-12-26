using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// Q-19 küçük paket (a): the opening cutoff date definition (maker ≠ checker, change refusals). Every date, person and count
/// is SENTETIK.
/// </summary>
public sealed class AccountingOpeningCutoffDateV1Tests
{
    private static readonly Guid Company = Guid.Parse("7a000000-0000-0000-0000-000000000001");
    private static readonly Guid Maker = Guid.Parse("7a000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Checker = Guid.Parse("7a000000-0000-0000-0000-0000000000b2");
    private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly First = new(2026, 12, 31);
    private static readonly DateOnly Second = new(2027, 1, 31);

    [Fact]
    public void The_rules_tell_unchanged_proposals_and_changes_of_an_approved_date()
    {
        Assert.False(AccountingOpeningCutoffRulesV1.IsUnchanged(null, First));
        Assert.False(AccountingOpeningCutoffRulesV1.ChangesApprovedDate(null, First));
        var proposed = Record(null, AccountingOpeningCutoffStatusesV1.Proposed, First, Maker);
        Assert.True(AccountingOpeningCutoffRulesV1.IsUnchanged(proposed, First));
        Assert.False(AccountingOpeningCutoffRulesV1.IsUnchanged(proposed, Second));
        Assert.False(AccountingOpeningCutoffRulesV1.ChangesApprovedDate(proposed, Second));
        Assert.Null(AccountingOpeningCutoffRulesV1.Effective(proposed));

        var approved = Record(First, AccountingOpeningCutoffStatusesV1.Approved, First, Maker, Checker);
        Assert.True(AccountingOpeningCutoffRulesV1.IsUnchanged(approved, First));
        Assert.True(AccountingOpeningCutoffRulesV1.ChangesApprovedDate(approved, Second));
        Assert.Equal(First, AccountingOpeningCutoffRulesV1.Effective(approved));

        // A change waits: the approved date stays effective, and proposing the approved date again is a change back.
        var changing = Record(First, AccountingOpeningCutoffStatusesV1.Proposed, Second, Maker, Checker);
        Assert.Equal(First, AccountingOpeningCutoffRulesV1.Effective(changing));
        Assert.True(AccountingOpeningCutoffRulesV1.IsUnchanged(changing, Second));
        Assert.False(AccountingOpeningCutoffRulesV1.IsUnchanged(changing, First));
    }

    [Fact]
    public void Finances_answer_refuses_unknown_inconsistent_and_dependent_invoices()
    {
        Assert.Equal(AccountingApiStatus.Unavailable, AccountingOpeningCutoffRulesV1.Dependence(null)!.Value.Status);
        Assert.Equal(AccountingApiStatus.Unavailable,
            AccountingOpeningCutoffRulesV1.Dependence(AccountingOpeningCutoffDependenceAnswerV1.Unknown)!.Value.Status);
        Assert.Equal(AccountingApiStatus.Unavailable, AccountingOpeningCutoffRulesV1.Dependence(
            new AccountingOpeningCutoffDependenceAnswerV1(true, 2, First, null))!.Value.Status);
        // YOL-D259: invoices without a stored document date are counted but have no range: still a 409.
        Assert.Equal(new AccountingOpeningCutoffDependenceV1(2, null, null), AccountingOpeningCutoffRulesV1.Dependence(
            new AccountingOpeningCutoffDependenceAnswerV1(true, 2, null, null))!.Value.Dependence);
        Assert.Equal(AccountingApiStatus.Unavailable, AccountingOpeningCutoffRulesV1.Dependence(
            new AccountingOpeningCutoffDependenceAnswerV1(true, 0, First, First))!.Value.Status);
        Assert.Equal(AccountingApiStatus.Unavailable, AccountingOpeningCutoffRulesV1.Dependence(
            new AccountingOpeningCutoffDependenceAnswerV1(true, 1, Second, First))!.Value.Status);
        Assert.Null(AccountingOpeningCutoffRulesV1.Dependence(new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null)));

        var refused = AccountingOpeningCutoffRulesV1.Dependence(new AccountingOpeningCutoffDependenceAnswerV1(true, 3, First, Second))!.Value;
        Assert.Equal(AccountingApiStatus.Conflict, refused.Status);
        Assert.Equal(new AccountingOpeningCutoffDependenceV1(3, First, Second), refused.Dependence);
    }

    [Fact]
    public async Task A_proposed_date_becomes_effective_only_with_another_persons_approval()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        var none = await Service(store, commands, Maker).ReadAsync();
        Assert.Equal((AccountingApiStatus.Ok, false, "0"), (none.Status, none.Resource!.Configured, none.Resource.Version));

        var proposed = await Service(store, commands, Maker).ProposeAsync(new(First, 0), "propose");
        Assert.Equal((AccountingApiStatus.Ok, (DateOnly?)null, (DateOnly?)First, AccountingOpeningCutoffStatusesV1.Proposed, "1"),
            (proposed.Status, proposed.Resource!.CutoffDate, proposed.Resource.PendingCutoffDate, proposed.Resource.Status,
                proposed.Resource.Version));
        Assert.Equal(NormalJournalPermissionNamesV1.DraftCreate, store.LastMetadata!.PermissionCode);

        var self = await Service(store, commands, Maker).ApproveAsync(new(1), "self");
        Assert.Equal((AccountingApiStatus.Denied, AccountingApiCodes.AuthorityDenied), (self.Status, self.Code));
        Assert.Single(commands.Records); // the 403 stores nothing under its key

        var denied = await Service(store, commands, Checker, new Authority(grant: false)).ApproveAsync(new(1), "no-name");
        Assert.Equal(AccountingApiStatus.Denied, denied.Status);

        var approval = Service(store, commands, Checker, finance: new FakeFinance(Clear));
        var approved = await approval.ApproveAsync(new(1), "approve");
        Assert.Equal((AccountingApiStatus.Ok, (DateOnly?)First, (DateOnly?)null, (Guid?)Checker, (Guid?)Maker, "2"),
            (approved.Status, approved.Resource!.CutoffDate, approved.Resource.PendingCutoffDate,
                approved.Resource.ApprovedByUserId, approved.Resource.ApprovedProposedByUserId, approved.Resource.Version));
        Assert.Equal(NormalJournalPermissionNamesV1.DraftApprove, store.LastMetadata!.PermissionCode);
        var replay = await approval.ApproveAsync(new(1), "approve");
        Assert.True(replay.IsReplay);
        Assert.Equal(approved.Resource, replay.Resource);

        var again = await Service(store, commands, Checker).ApproveAsync(new(2), "again");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningCutoffCodesV1.NoPendingProposal), (again.Status, again.Code));
        var unchanged = await Service(store, commands, Maker).ProposeAsync(new(First, 2), "same");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningCutoffCodesV1.Unchanged), (unchanged.Status, unchanged.Code));
        var stale = await Service(store, commands, Maker).ProposeAsync(new(Second, 1), "stale");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict, (long?)2),
            (stale.Status, stale.Code, stale.CurrentVersion));
        var otherRequest = await approval.ApproveAsync(new(2), "approve");
        Assert.Equal(AccountingApiCodes.IdempotencyConflict, otherRequest.Code);
    }

    [Fact]
    public async Task Changing_an_approved_date_needs_finances_answer_and_no_posted_opening_journal()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        await Service(store, commands, Maker).ProposeAsync(new(First, 0), "p1");
        await Service(store, commands, Checker, finance: new FakeFinance(Clear)).ApproveAsync(new(1), "a1");

        // No Finance answer (a host without the port, or Known = false): 503, nothing written or recorded.
        var recorded = commands.Records.Count;
        var unknown = await Service(store, commands, Maker, finance: null).ProposeAsync(new(Second, 2), "p2");
        Assert.Equal(AccountingApiStatus.Unavailable, unknown.Status);
        var notKnown = await Service(store, commands, Maker, finance: new FakeFinance(AccountingOpeningCutoffDependenceAnswerV1.Unknown))
            .ProposeAsync(new(Second, 2), "p2");
        Assert.Equal(AccountingApiStatus.Unavailable, notKnown.Status);
        Assert.Equal((recorded, 2L), (commands.Records.Count, store.Current!.Version));

        // Dependent invoices: 409 with their count and document date range; not recorded, the same key is judged again.
        var dependent = new FakeFinance(new AccountingOpeningCutoffDependenceAnswerV1(true, 4, new(2026, 12, 2), new(2026, 12, 30)));
        var refused = await Service(store, commands, Maker, finance: dependent).ProposeAsync(new(Second, 2), "p2");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend), (refused.Status, refused.Code));
        Assert.Equal(new AccountingOpeningCutoffDependenceV1(4, new(2026, 12, 2), new(2026, 12, 30)), refused.OpeningCutoffDependence);
        Assert.Equal(recorded, commands.Records.Count);
        Assert.Equal(Company, dependent.Companies.Single());

        // Finance clear: the change waits for another person's approval; the approved date stays effective meanwhile.
        var clear = new FakeFinance(new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null));
        var proposed = await Service(store, commands, Maker, finance: clear).ProposeAsync(new(Second, 2), "p2");
        Assert.Equal((AccountingApiStatus.Ok, (DateOnly?)First, (DateOnly?)Second), (proposed.Status, proposed.Resource!.CutoffDate,
            proposed.Resource.PendingCutoffDate));

        // Finance changed its mind before the approval: the approval asks again.
        var approvalRefused = await Service(store, commands, Checker, finance: dependent).ApproveAsync(new(3), "a2");
        Assert.Equal(AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend, approvalRefused.Code);

        // An opening journal was posted meanwhile: the store refuses the change (409, not recorded).
        store.OpeningJournalPosted = true;
        var posted = await Service(store, commands, Checker, finance: clear).ApproveAsync(new(3), "a2");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningCutoffCodesV1.OpeningJournalPosted), (posted.Status, posted.Code));
        Assert.Equal((First, 3L), (store.Current!.CutoffDate!.Value, store.Current.Version));
        var proposeAfter = await Service(store, commands, Maker, finance: clear).ProposeAsync(new(new DateOnly(2027, 2, 28), 3), "p3");
        Assert.Equal(AccountingOpeningCutoffCodesV1.OpeningJournalPosted, proposeAfter.Code);

        store.OpeningJournalPosted = false;
        var changed = await Service(store, commands, Checker, finance: clear).ApproveAsync(new(3), "a2");
        Assert.Equal((AccountingApiStatus.Ok, (DateOnly?)Second), (changed.Status, changed.Resource!.CutoffDate));
    }

    [Fact]
    public async Task A_change_approval_asks_finance_again_inside_the_store_transaction_and_decides_on_that_answer()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        var clear = new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null);
        await Service(store, commands, Maker).ProposeAsync(new(First, 0), "p1");
        await Service(store, commands, Checker, finance: new FakeFinance(Clear)).ApproveAsync(new(1), "a1");
        await Service(store, commands, Maker, finance: new FakeFinance(clear)).ProposeAsync(new(Second, 2), "p2");
        var recorded = commands.Records.Count;

        // Before the lock Finance answers 0; inside the store (after the lock) it answers 2: 409, nothing written or recorded.
        var late = new SequenceFinance(clear, new AccountingOpeningCutoffDependenceAnswerV1(true, 2, First, First));
        var refused = await Service(store, commands, Checker, finance: late).ApproveAsync(new(3), "a2");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend), (refused.Status, refused.Code));
        Assert.Equal(new AccountingOpeningCutoffDependenceV1(2, First, First), refused.OpeningCutoffDependence);
        Assert.Equal((2, recorded, (DateOnly?)First, 3L), (late.Calls, commands.Records.Count, store.Current!.CutoffDate, store.Current.Version));

        // Finance cannot tell under the lock: 503, not recorded.
        var unknown = new SequenceFinance(clear, AccountingOpeningCutoffDependenceAnswerV1.Unknown);
        Assert.Equal(AccountingApiStatus.Unavailable, (await Service(store, commands, Checker, finance: unknown).ApproveAsync(new(3), "a2")).Status);
        Assert.Equal((recorded, 3L), (commands.Records.Count, store.Current!.Version));

        // Clear both times: the change is approved, Finance asked exactly twice.
        var both = new SequenceFinance(clear, clear);
        var approved = await Service(store, commands, Checker, finance: both).ApproveAsync(new(3), "a2");
        Assert.Equal((AccountingApiStatus.Ok, (DateOnly?)Second, 2), (approved.Status, approved.Resource!.CutoffDate, both.Calls));
    }

    [Fact]
    public async Task A_first_approval_asks_finance_before_and_under_the_lock_and_waits_while_records_stand_in_the_way()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        await Service(store, commands, Maker).ProposeAsync(new(First, 0), "p1");
        var recorded = commands.Records.Count;

        // No port, or Finance cannot tell: 503, nothing written or recorded.
        Assert.Equal(AccountingApiStatus.Unavailable, (await Service(store, commands, Checker).ApproveAsync(new(1), "a1")).Status);
        Assert.Equal(AccountingApiStatus.Unavailable, (await Service(store, commands, Checker,
            finance: new FakeFinance(AccountingOpeningCutoffDependenceAnswerV1.Unknown)).ApproveAsync(new(1), "a1")).Status);

        // Finance's own refusals keep Finance's code, count and range; the same key is judged again.
        foreach (var answer in new[]
                 {
                     new AccountingOpeningCutoffDependenceAnswerV1(true, 2, First, First, AccountingOpeningCutoffCodesV1.FinanceDatedRecords),
                     new AccountingOpeningCutoffDependenceAnswerV1(true, 5, null, null, AccountingOpeningCutoffCodesV1.FinanceApprovedOpenings),
                 })
        {
            foreach (var finance in new IAccountingOpeningCutoffDependencePortV1[] { new FakeFinance(answer), new SequenceFinance(Clear, answer) })
            {
                var refused = await Service(store, commands, Checker, finance: finance).ApproveAsync(new(1), "a1");
                Assert.Equal((AccountingApiStatus.Conflict, answer.Code), (refused.Status, refused.Code));
                Assert.Equal(new AccountingOpeningCutoffDependenceV1(answer.Count, answer.EarliestDocumentDate, answer.LatestDocumentDate),
                    refused.OpeningCutoffDependence);
            }
        }

        Assert.Equal((recorded, 1L, (DateOnly?)null), (commands.Records.Count, store.Current!.Version, store.Current.CutoffDate));

        var clear = new FakeFinance(Clear);
        Assert.Equal(AccountingApiStatus.Ok, (await Service(store, commands, Checker, finance: clear).ApproveAsync(new(1), "a1")).Status);
        Assert.Equal([(null, First), (null, First)], clear.Days);

        // A change names the day in force and the new one.
        var change = new FakeFinance(Clear);
        await Service(store, commands, Maker, finance: change).ProposeAsync(new(Second, 2), "p2");
        Assert.Equal([((DateOnly?)First, Second)], change.Days);
    }

    [Theory]
    [InlineData(0, AccountingOpeningCutoffCodesV1.FinanceDatedRecords)]
    [InlineData(1, "another_code")]
    public void An_answer_with_a_code_but_no_record_or_with_an_unknown_code_is_not_trusted(int count, string code) =>
        Assert.Equal(AccountingApiStatus.Unavailable, AccountingOpeningCutoffRulesV1.Dependence(
            new AccountingOpeningCutoffDependenceAnswerV1(true, count, null, null, code))!.Value.Status);

    [Fact]
    public async Task A_missing_context_or_field_is_denied_or_invalid()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        Assert.Equal(AccountingApiStatus.Invalid, (await Service(store, commands, Maker).ProposeAsync(null, "x")).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await Service(store, commands, Maker).ProposeAsync(new(default, 0), "x")).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await Service(store, commands, Maker).ApproveAsync(new(0), "x")).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await Service(store, commands, Maker).ProposeAsync(new(Second, 2), " ")).Status);
        Assert.Equal(AccountingApiStatus.Denied, (await Service(store, commands, Maker, new Authority(grant: false)).ReadAsync()).Status);
    }

    [Fact]
    public void The_gate_panel_lists_every_date_that_differs_from_the_approved_cutoff_and_every_owner_it_could_not_read()
    {
        var currency = Guid.Parse("7a000000-0000-0000-0000-0000000000c1");
        var onDate = Guid.Parse("7a000000-0000-0000-0000-0000000000d1");
        var offDate = Guid.Parse("7a000000-0000-0000-0000-0000000000d2");
        var batch = Guid.Parse("7a000000-0000-0000-0000-0000000000e1");
        AccountingOpeningJournalPendingRowV1[] pending =
        [
            new(onDate, Guid.NewGuid(), currency, 1, First, Maker),
            new(offDate, Guid.NewGuid(), currency, 1, Second, Maker),
        ];
        var inventory = new AccountingOpeningCountDatesAnswerV1(true,
            [new AccountingOpeningCountDateV1(Guid.NewGuid(), First), new AccountingOpeningCountDateV1(batch, Second)]);

        // No approved date: nothing is compared (the approval refuses anyway); a waiting proposal is shown.
        var none = AccountingOpeningCutoffPanelV1.Build(Record(null, AccountingOpeningCutoffStatusesV1.Proposed, First, Maker), [],
            pending, inventory);
        Assert.Equal(((DateOnly?)null, (DateOnly?)First, 0), (none.CutoffDate, none.PendingCutoffDate, none.Rows.Count));

        var panel = AccountingOpeningCutoffPanelV1.Build(Record(First, AccountingOpeningCutoffStatusesV1.Approved, First, Maker, Checker),
            [], pending, inventory);
        Assert.Equal(First, panel.CutoffDate);
        Assert.Equal(
            [
                new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.OpeningDraft, offDate, currency, Second,
                    AccountingOpeningCutoffRowStatusesV1.Mismatch),
                new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.InventoryOpeningCount, batch, null, Second,
                    AccountingOpeningCutoffRowStatusesV1.Mismatch),
                new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.FinanceOpeningBatch, null, null, null,
                    AccountingOpeningCutoffRowStatusesV1.Unavailable),
            ],
            panel.Rows);

        // Inventory could not tell: listed as Unavailable, never as "no difference".
        var unknown = AccountingOpeningCutoffPanelV1.Build(Record(First, AccountingOpeningCutoffStatusesV1.Approved, First, Maker, Checker),
            [], [], AccountingOpeningCountDatesAnswerV1.Unknown);
        Assert.Contains(new AccountingOpeningCutoffMismatchV1(AccountingOpeningCutoffSourcesV1.InventoryOpeningCount, null, null, null,
            AccountingOpeningCutoffRowStatusesV1.Unavailable), unknown.Rows);
    }

    private static AccountingOpeningCutoffDependenceAnswerV1 Clear { get; } = new(true, 0, null, null);

    private static AccountingOpeningCutoffRecordV1 Record(DateOnly? approved, string status, DateOnly proposed, Guid proposer,
        Guid? approver = null) =>
        new(Company, approved, status, proposed, proposer, At, approver, approver is null ? null : At,
            approver is null ? null : Maker, 1, Maker, At, Maker, At);

    private static AccountingOpeningCutoffServiceV1 Service(FakeStore store, FakeCommands commands, Guid actor,
        Authority? authority = null, IAccountingOpeningCutoffDependencePortV1? finance = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        store.Sink = commands.Records.Add;
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-cutoff", null, SourceChannels.Web, null, null);
        return new(store, commands, new NormalJournalPermissionBindingV1(), authority ?? new Authority(), company,
            new User(actor), correlation, new FixedTime(), finance);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => At;
    }

    private sealed class User(Guid actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    /// <summary>SENTETIK authority: grants the names company-wide, or nothing. Not a grant of a real role.</summary>
    private sealed class Authority(bool grant = true) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(grant
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-ROLE" }, new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private sealed class FakeFinance(AccountingOpeningCutoffDependenceAnswerV1 answer) : IAccountingOpeningCutoffDependencePortV1
    {
        public List<Guid> Companies { get; } = [];
        public List<(DateOnly? InForce, DateOnly New)> Days { get; } = [];

        public Task<AccountingOpeningCutoffDependenceAnswerV1> ReadAsync(Guid companyId, DateOnly? inForce, DateOnly newCutoff,
            CancellationToken cancellationToken = default)
        {
            Companies.Add(companyId);
            Days.Add((inForce, newCutoff));
            return Task.FromResult(answer);
        }
    }

    /// <summary>SENTETIK Finance whose answers change between calls (the last one repeats).</summary>
    private sealed class SequenceFinance(params AccountingOpeningCutoffDependenceAnswerV1[] answers) : IAccountingOpeningCutoffDependencePortV1
    {
        public int Calls { get; private set; }

        public Task<AccountingOpeningCutoffDependenceAnswerV1> ReadAsync(Guid companyId, DateOnly? inForce, DateOnly newCutoff,
            CancellationToken cancellationToken = default) => Task.FromResult(answers[Math.Min(Calls++, answers.Length - 1)]);
    }

    private sealed class FakeCommands : IAccountingCommandLog
    {
        public List<AccountingCommandRecord> Records { get; } = [];

        public Task<AccountingCommandRecord?> FindCommandAsync(string commandName, string idempotencyKeyHash,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Records.SingleOrDefault(record => record.CommandName == commandName
                && record.IdempotencyKeyHash == idempotencyKeyHash));

        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken cancellationToken = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }
    }

    /// <summary>An in-memory store with the real store's refusals; the completion is recorded in the same "save".</summary>
    private sealed class FakeStore : IAccountingOpeningCutoffStoreV1
    {
        public AccountingOpeningCutoffRecordV1? Current { get; private set; }
        public bool OpeningJournalPosted { get; set; }
        public AccountingCommandMetadata? LastMetadata { get; private set; }
        public Action<AccountingCommandRecord>? Sink { get; set; }

        public Task<AccountingOpeningCutoffRecordV1?> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public async Task<AccountingOpeningCutoffRecordV1> ProposeAsync(DateOnly cutoffDate, long expectedVersion, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            if ((Current?.Version ?? 0) != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, Current?.Version ?? 0);
            }

            if (AccountingOpeningCutoffRulesV1.IsUnchanged(Current, cutoffDate))
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.Unchanged, "cutoffDate");
            }

            if (AccountingOpeningCutoffRulesV1.ChangesApprovedDate(Current, cutoffDate) && OpeningJournalPosted)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.OpeningJournalPosted);
            }

            await freshAuthorityFence(cancellationToken);
            var next = Current is null
                ? new AccountingOpeningCutoffRecordV1(Company, null, AccountingOpeningCutoffStatusesV1.Proposed, cutoffDate, actor,
                    now, null, null, null, 1, actor, now, actor, now)
                : Current with
                {
                    Status = AccountingOpeningCutoffStatusesV1.Proposed, ProposedCutoffDate = cutoffDate, ProposedByUserId = actor,
                    ProposedAtUtc = now, Version = Current.Version + 1, UpdatedByUserId = actor, UpdatedAtUtc = now,
                };
            return Save(next, metadata);
        }

        public async Task<AccountingOpeningCutoffRecordV1> ApproveAsync(long expectedVersion, Guid actor, DateTimeOffset now,
            Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            var current = Current ?? throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.NoPendingProposal);
            if (current.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, current.Version);
            }

            if (current.Status != AccountingOpeningCutoffStatusesV1.Proposed)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.NoPendingProposal);
            }

            if (current.ProposedByUserId == actor)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.SelfApproval);
            }

            if (AccountingOpeningCutoffRulesV1.ChangesApprovedDate(current, current.ProposedCutoffDate) && OpeningJournalPosted)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.OpeningJournalPosted);
            }

            await freshAuthorityFence(cancellationToken);
            return Save(current with
            {
                CutoffDate = current.ProposedCutoffDate, Status = AccountingOpeningCutoffStatusesV1.Approved,
                ApprovedByUserId = actor, ApprovedAtUtc = now, ApprovedProposedByUserId = current.ProposedByUserId,
                Version = current.Version + 1, UpdatedByUserId = actor, UpdatedAtUtc = now,
            }, metadata);
        }

        private AccountingOpeningCutoffRecordV1 Save(AccountingOpeningCutoffRecordV1 next, AccountingCommandMetadata metadata)
        {
            var completion = metadata.Completion!.Invoke(next);
            Current = next;
            LastMetadata = metadata;
            Sink?.Invoke(completion);
            return next;
        }
    }
}
