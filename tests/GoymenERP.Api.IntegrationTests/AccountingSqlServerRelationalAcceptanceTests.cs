using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ACC-3 against a REAL SQL Server: Accounting's own migration on top of the host's migrated and
/// seeded database, and Audit's real save interceptor. Every identity below is synthetic test data
/// in this test's own database; no chart of accounts, currency, rule or period is seeded anywhere.
/// ACC-V0: a period is proposed and then approved by ANOTHER actor (Ö4) before it takes postings; the
/// ledger's amounts are checked against a SYNTHETIC scale-2 money profile here (these cases are about the
/// ledger, not the Settings source — the Settings answer itself is proven in the ACC-V0 cases).
/// </summary>
public sealed partial class AccountingSqlServerRelationalAcceptanceTests(ITestOutputHelper output)
{
    private const string Consumer = "synthetic-accounting-consumer";
    private const string Purpose = "synthetic-purpose-a";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Currency = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly DateTimeOffset RecordedAt = new DateTimeOffset(2026, 9, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly PostingDates InSeptember =
        new PostingDates(new DateOnly(2026, 9, 14), new DateOnly(2026, 9, 15), null, RecordedAt);

    [SqlServerFact]
    public async Task A_normal_draft_is_reopened_posted_once_and_a_late_fence_refusal_rolls_everything_back()
    {
        var phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_startup";
        try
        {
            await using var run = await Run.StartAsync();
            var period = await run.OpenSeptemberAsync(CompanyA);
            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_create";
            var draft = NormalDraft(run, "normal-draft-1");
            await using (var scope = run.Store(CompanyA))
            {
                var created = await scope.Drafts.CreateNormalDraftAsync(draft,
                    static _ => Task.CompletedTask,
                    Metadata(run, Completion(run, NormalJournalCommandNamesV1.CreateDraft, "create-1")));
                Assert.Equal(AccountingWriteOutcome.Recorded, created.Outcome);
                Assert.Equal(NormalJournalDraftStatusV1.Draft, created.Record.Status);
            }

            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_restore";
            var reordered = NormalDraft(run, "normal-draft-1", draft, reverseLines: true);
            await using (var scope = run.Store(CompanyA))
            {
                var conflict = await Assert.ThrowsAsync<AccountingStoreException>(() =>
                    scope.Drafts.CreateNormalDraftAsync(
                        reordered,
                        static _ => Task.CompletedTask,
                        Metadata(run)));
                Assert.Equal(NormalJournalDraftStoreCodesV1.ContentConflict, conflict.Code);
                var preserved = (await scope.Drafts.FindNormalDraftAsync(draft.Id))!;
                Assert.Collection(preserved.Request.Lines,
                    line => Assert.Equal("synthetic-debit-key", line.MappingKey),
                    line => Assert.Equal("synthetic-credit-key", line.MappingKey));
            }

            await using (var reopened = run.Store(CompanyA))
            {
                Assert.Equal(draft.Id, (await reopened.Drafts.FindNormalDraftAsync(draft.Id))!.Id);
            }

            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_approve";
            await using (var scope = run.Store(CompanyA))
            {
                var approved = await scope.Drafts.ApproveAndPostNormalDraftAsync(
                    draft.Id,
                    1,
                    period,
                    run.Actor,
                    _ => Task.CompletedTask,
                    Metadata(run, Completion(run, NormalJournalCommandNamesV1.ApproveDraft, "approve-1")));
                Assert.Equal(NormalJournalDraftStatusV1.Approved, approved.Status);
                Assert.Equal(draft.Id, approved.PostedJournalId);
            }

            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_reopen";
            await using (var reopened = run.Store(CompanyA))
            {
                var stored = (await reopened.Drafts.FindNormalDraftAsync(draft.Id))!;
                Assert.Equal(2, stored.Version);
                Assert.Equal(NormalJournalDraftStatusV1.Approved, stored.Status);
                Assert.Equal(run.Actor, stored.ApprovedByUserId);
                Assert.Equal(draft.Id, stored.PostedJournalId);
                Assert.Equal(draft.Id, (await reopened.Postings.FindJournalAsync(draft.Id))!.Id);
            }

            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Id = @id", ("@id", draft.Id)));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @id", ("@id", draft.Id)));
            Assert.Equal(2, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Commands WHERE CommandName LIKE N'accounting.normal-journal-draft.%'"));

            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_late_fence";
            var refused = NormalDraft(run, "normal-draft-refused");
            await using (var scope = run.Store(CompanyA))
            {
                await scope.Drafts.CreateNormalDraftAsync(refused, static _ => Task.CompletedTask, Metadata(run));
            }

            await using (var scope = run.Store(CompanyA))
            {
                var calls = 0;
                await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Drafts.ApproveAndPostNormalDraftAsync(
                    refused.Id,
                    1,
                    period,
                    run.Actor,
                    _ => ++calls == 2 ? throw new InvalidOperationException("synthetic authority revoked") : Task.CompletedTask,
                    Metadata(run, Completion(run, NormalJournalCommandNamesV1.ApproveDraft, "approve-refused"))));
                Assert.Equal(2, calls);
            }

            Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM accounting.NormalJournalDrafts WHERE Id = @id",
                ("@id", refused.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Id = @id", ("@id", refused.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = @m",
                ("@m", refused.Request.MessageId)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = @n AND CorrelationId = @c",
                ("@n", NormalJournalCommandNamesV1.ApproveDraft), ("@c", run.Correlation)));

            // The approval race on real SQL Server, hosted in this inventoried normal-draft test so the central relational
            // inventory (tools/relational_inventory/accounting.txt and its guard pin) stays unchanged.
            phase = "CI_SAFE_DIAGNOSTIC:acc_normal_draft_race";
            await RacingNormalDraftApprovalsPostExactlyOneJournalAsync(run, period);
        }
        catch
        {
            output.WriteLine(phase);
            throw;
        }
    }

    /// <summary>
    /// #486 review follow-up: two approvals of one normal draft sent at once through the REAL owner lifecycle
    /// (<see cref="NormalJournalDraftServiceV1"/>, its approval policy and <see cref="AccountingStore"/>) on SQL Server,
    /// each in its own request scope, for five fresh drafts per shape. The interleaving is the database's, not the
    /// test's: nothing is forced, and only interleaving-independent invariants are asserted, each message naming its
    /// shape and iteration.
    /// <list type="bullet">
    /// <item><c>same-key</c> (same checker, key and expected version): both answers are 200 for the one approval, exactly
    /// one of them the replay, both naming the draft's one posted journal; one new approve command row.</item>
    /// <item><c>other-key</c> (same checker and expected version, two keys): exactly one 200, not a replay; the other is
    /// accepted only as one of the approve route's declared 409s for a lost race (posting conflict, which also covers a
    /// loss at the journal-id check; stale version; not pending; or a lost save's concurrent change). Any other answer,
    /// in particular the undeclared <c>accounting_journal_id_taken</c> or a 500, fails the case.</item>
    /// </list>
    /// Either way exactly one journal is posted for the draft (and one original for its fact), with one delivery of its
    /// message, the draft Approved v2 and linked to it, and exactly one posting's net effect on its accounts.
    /// </summary>
    private static async Task RacingNormalDraftApprovalsPostExactlyOneJournalAsync(Run run, Guid period)
    {
        string[] declaredLoserCodes =
        [
            NormalJournalDraftStoreCodesV1.PostingConflict,
            AccountingApiCodes.VersionConflict,
            NormalJournalDraftStoreCodesV1.NotPending,
            AccountingStoreCodes.ConcurrentChange,
        ];

        for (var iteration = 1; iteration <= 5; iteration++)
        {
            foreach (var shape in new[] { "same-key", "other-key" })
            {
                var label = $"normal-draft approval race, shape {shape}, iteration {iteration}";
                var draft = NormalDraft(run, $"normal-draft-race-{Guid.NewGuid():N}");
                await using (var scope = run.Store(CompanyA))
                {
                    await scope.Drafts.CreateNormalDraftAsync(draft, static _ => Task.CompletedTask, Metadata(run));
                }

                var approvalsBefore = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = @n",
                    ("@n", NormalJournalCommandNamesV1.ApproveDraft));
                var firstKey = $"normal-draft-race-a-{draft.Id:N}";
                var secondKey = shape == "same-key" ? firstKey : $"normal-draft-race-b-{draft.Id:N}";
                AccountingApiResult<NormalJournalDraftViewV1>[] answers;
                await using (var first = run.Store(CompanyA))
                await using (var second = run.Store(CompanyA))
                {
                    var firstLifecycle = Lifecycle(run, first, $"normal-draft-race-first-{iteration}");
                    var secondLifecycle = Lifecycle(run, second, $"normal-draft-race-second-{iteration}");
                    answers = await Task.WhenAll(
                        Task.Run(() => firstLifecycle.ApproveAsync(draft.Id, 1, period, firstKey)),
                        Task.Run(() => secondLifecycle.ApproveAsync(draft.Id, 1, period, secondKey)));
                }

                var seen = string.Join(", ", answers.Select(answer =>
                    $"{answer.Status}/{answer.Code ?? "-"}/replay={answer.IsReplay}"));
                var ok = answers.Where(answer => answer.Status == AccountingApiStatus.Ok).ToArray();
                if (shape == "same-key")
                {
                    Assert.True(ok.Length == 2, $"{label}: both answers must be 200; saw {seen}");
                    Assert.True(ok.Count(answer => answer.IsReplay) == 1, $"{label}: exactly one must be the replay; saw {seen}");
                }
                else
                {
                    Assert.True(ok.Length == 1 && !ok[0].IsReplay, $"{label}: exactly one fresh 200; saw {seen}");
                    var loser = answers.Single(answer => answer.Status != AccountingApiStatus.Ok);
                    Assert.True(
                        loser.Status == AccountingApiStatus.Conflict && loser.Code is { } code
                        && declaredLoserCodes.Contains(code, StringComparer.Ordinal),
                        $"{label}: the loser must be a declared approve 409; saw {seen}");
                }

                foreach (var answer in ok)
                {
                    Assert.True(
                        answer.Resource is { Status: "Approved", Version: 2 } view && view.PostedJournalId == draft.Id,
                        $"{label}: every 200 names the draft's one posted journal, Approved v2; saw "
                        + $"{answer.Resource?.Status}/v{answer.Resource?.Version}/{answer.Resource?.PostedJournalId}");
                }

                var journals = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND Id = @id",
                    ("@c", CompanyA), ("@id", draft.Id));
                Assert.True(journals == 1, $"{label}: one journal with the draft's id; found {journals}");
                var originals = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND Kind = 1 AND SourceId = @s",
                    ("@c", CompanyA), ("@s", draft.Request.Source.SourceId));
                Assert.True(originals == 1, $"{label}: one original for the draft's fact; found {originals}");
                var lines = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId = @c AND JournalId = @id",
                    ("@c", CompanyA), ("@id", draft.Id));
                Assert.True(lines == 2, $"{label}: the posted journal has its two lines; found {lines}");
                foreach (var line in draft.Request.Lines)
                {
                    var expected = line.Side == PostingSide.Debit ? line.Amount!.Value : -line.Amount!.Value;
                    var net = await run.ScalarAsync<decimal>(
                        "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
                        ("@c", CompanyA), ("@a", line.Account!.Value.AccountId));
                    Assert.True(net == expected,
                        $"{label}: account {line.MappingKey} moves by one posting ({expected}); found {net}");
                }

                var deliveries = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Deliveries WHERE CompanyId = @c AND Consumer = @k AND MessageId = @m",
                    ("@c", CompanyA), ("@k", draft.Request.Consumer), ("@m", draft.Request.MessageId));
                Assert.True(deliveries == 1, $"{label}: one delivery of the draft's message; found {deliveries}");
                var approvedDraft = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.NormalJournalDrafts "
                    + "WHERE Id = @id AND Status = 2 AND Version = 2 AND PostedJournalId = @id AND ApprovedByUserId = @a",
                    ("@id", draft.Id), ("@a", run.Actor));
                Assert.True(approvedDraft == 1, $"{label}: the draft is Approved v2 and linked to its journal");
                var recorded = await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = @n AND ResultJson LIKE @p",
                    ("@n", NormalJournalCommandNamesV1.ApproveDraft), ("@p", $"%{draft.Id:D}%"));
                Assert.True(recorded == 1, $"{label}: one recorded approval of the draft; found {recorded}");
                if (shape == "same-key")
                {
                    var approvalsAfter = await run.ScalarAsync<int>(
                        "SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = @n",
                        ("@n", NormalJournalCommandNamesV1.ApproveDraft));
                    Assert.True(approvalsAfter == approvalsBefore + 1,
                        $"{label}: one shared key records one command; {approvalsBefore} -> {approvalsAfter}");
                }
            }
        }
    }

    /// <summary>The owner lifecycle of one request scope, bound to the run's actor with the narrow grants.</summary>
    private static NormalJournalDraftServiceV1 Lifecycle(Run run, StoreScope scope, string correlation)
    {
        var companyContext = new CompanyContext();
        companyContext.Set(CompanyA);
        var user = new SyntheticActor(run.Actor, CompanyA);
        var binding = new NormalJournalPermissionBindingV1();
        var authority = new GrantedAuthority();
        return new NormalJournalDraftServiceV1(
            scope.GuardedDrafts,
            scope.Commands,
            new NormalJournalDraftApprovalPolicyV1(binding, authority, companyContext, user),
            binding,
            authority,
            companyContext,
            user,
            new SyntheticCorrelation(correlation),
            new SyntheticDraftSourceHoldPort(_ => NormalJournalDraftSourceStateV1.Unavailable));
    }

    [SqlServerFact]
    public async Task Queue_posting_and_replay_are_durable_audited_and_answer_from_stored_facts()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenSeptemberAsync(CompanyA);
        var source = Guid.NewGuid();
        var accounts = Accounts(CompanyA);

        await using (var a = run.Store(CompanyA))
        {
            var queued = await a.Postings.ReceiveAsync(Request(CompanyA, "m-1", source, accounts, mapCredit: false), period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.ExceptionQueued, queued.Kind);
        }

        await using (var a = run.Store(CompanyA))
        {
            var waiting = await a.Postings.ReceiveAsync(Request(CompanyA, "m-2", source, accounts, amount: null), period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.WaitingValuation, waiting.Kind);
            Assert.Empty(await a.Postings.ReadOpenExceptionsAsync());
            Assert.Equal(2, Assert.Single(await a.Postings.ReadPendingValuationsAsync()).LinesAwaitingAmount);
        }

        Journal posted;
        await using (var a = run.Store(CompanyA))
        {
            var outcome = await a.Postings.ReceiveAsync(Request(CompanyA, "m-3", source, accounts), period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.Posted, outcome.Kind);
            posted = outcome.Journal!;
            Assert.Empty(await a.Postings.ReadPendingValuationsAsync());
        }

        await using (var a = run.Store(CompanyA))
        {
            // The same message again answers what it recorded, with no second effect.
            var replay = await a.Postings.ReceiveAsync(Request(CompanyA, "m-3", source, accounts), period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.DuplicateMessage, replay.Kind);
            Assert.Equal(posted.Id, replay.Journal!.Id);
            // A queued message replayed returns its recorded queue entry, even though the fact is posted now.
            var queuedReplay = await a.Postings.ReceiveAsync(Request(CompanyA, "m-1", source, accounts, mapCredit: false), period,
                Metadata(run));
            Assert.Equal(PostingOutcomeKind.DuplicateMessage, queuedReplay.Kind);
            Assert.Equal(["synthetic-credit-key"], queuedReplay.Exception!.MissingMappingKeys);
            // ACC-4: the same message id with other content (the mapping filled in, another amount) is not
            // silently given the first answer: it is refused and records nothing.
            Assert.Equal(AccountingStoreCodes.DeliveryContentConflict, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => a.Postings.ReceiveAsync(Request(CompanyA, "m-1", source, accounts), period, Metadata(run)))).Code);
            Assert.Equal(AccountingStoreCodes.DeliveryContentConflict, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => a.Postings.ReceiveAsync(Request(CompanyA, "m-3", source, accounts, amount: 101m), period, Metadata(run)))).Code);
            // A new message for the posted fact: already posted, the stored original.
            var again = await a.Postings.ReceiveAsync(Request(CompanyA, "m-4", source, accounts, ruleVersion: "synthetic-rule-2"),
                period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.AlreadyPosted, again.Kind);
            Assert.Equal(posted.Id, again.Journal!.Id);
            var stored = (await a.Postings.FindJournalAsync(posted.Id))!;
            Assert.Equal((posted.TotalDebit, posted.TotalCredit, posted.Lines.Count), (stored.TotalDebit, stored.TotalCredit, stored.Lines.Count));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries"));
        // Every delivery keeps its 64-hex content hash, the database's own check included.
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE LEN(RequestHash) = 64"));
        // The database itself holds it: a delivery without a hash (515) or with a short one (547 on
        // CK_Deliveries_RequestHash) is refused, so no row can replay without a content check.
        foreach (var (hash, number) in new[] { ((string?)null, 515), (new string('a', 63), 547) })
        {
            await using var raw = run.Context(CompanyA);
            raw.Deliveries.Add(new DeliveryRow
            {
                CompanyId = CompanyA,
                Consumer = Consumer,
                MessageId = "raw-without-hash",
                RequestHash = hash!,
                OutcomeKind = (int)PostingOutcomeKind.Posted,
                JournalId = posted.Id,
                RecordedAtUtc = RecordedAt,
                CorrelationId = "synthetic-raw-writer",
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => raw.SaveChangesAsync());
            Assert.Equal(number, Assert.IsType<SqlException>(error.InnerException).Number);
        }

        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT Status FROM accounting.PostingExceptions WHERE SourceId = @s", ("@s", source)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT Status FROM accounting.PendingValuations WHERE SourceId = @s", ("@s", source)));
        // Audit: period proposed + approved (Ö4); exception queued; exception resolved + pending queued; pending
        // resolved + journal posted. Replays and the already-posted delivery write no audit event.
        Assert.Equal(7, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @c", ("@c", run.Correlation)));
    }

    [SqlServerFact]
    public async Task Each_company_sees_only_its_own_ledger_and_a_message_id_is_unique_per_company_only()
    {
        await using var run = await Run.StartAsync();
        var periodA = await run.OpenSeptemberAsync(CompanyA);
        var periodB = await run.OpenSeptemberAsync(CompanyB);
        var source = Guid.NewGuid();

        Journal journalA;
        await using (var a = run.Store(CompanyA))
        {
            journalA = (await a.Postings.ReceiveAsync(Request(CompanyA, "m-shared", source, Accounts(CompanyA)), periodA, Metadata(run))).Journal!;
        }

        await using (var b = run.Store(CompanyB))
        {
            // The same consumer + message id in another company is its own delivery (R4 key includes the company).
            var outcome = await b.Postings.ReceiveAsync(Request(CompanyB, "m-shared", source, Accounts(CompanyB)), periodB, Metadata(run));
            Assert.Equal(PostingOutcomeKind.Posted, outcome.Kind);
            // Company A's journal and period do not exist for B.
            Assert.Null(await b.Postings.FindJournalAsync(journalA.Id));
            Assert.Null(await b.Periods.FindPeriodAsync(periodA));
            // B cannot write a request of company A, nor post into A's period.
            Assert.Equal(AccountingStoreCodes.CompanyContextMismatch, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => b.Postings.ReceiveAsync(Request(CompanyA, "m-from-b", Guid.NewGuid(), Accounts(CompanyA)), periodA, Metadata(run)))).Code);
            Assert.Equal(AccountingStoreCodes.PeriodNotFound, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => b.Postings.ReceiveAsync(Request(CompanyB, "m-b-2", Guid.NewGuid(), Accounts(CompanyB)), periodA, Metadata(run)))).Code);
            // Reversing A's journal from B: not found.
            Assert.Equal(AccountingErrorCodes.JournalNotFound, (await Assert.ThrowsAsync<AccountingDomainException>(
                () => b.Postings.ReverseAsync(Consumer, "r-b", journalA.Id, Guid.NewGuid(), InSeptember, periodB, Metadata(run)))).Code);
        }

        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'm-shared'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Reversal_and_correction_identities_hold_in_the_store_and_in_the_database()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenSeptemberAsync(CompanyA);
        var accounts = Accounts(CompanyA);
        var correctionId = Guid.NewGuid();
        Journal original;
        Journal reversal;
        Journal correction;
        await using (var a = run.Store(CompanyA))
        {
            original = (await a.Postings.ReceiveAsync(Request(CompanyA, "m-1", Guid.NewGuid(), accounts), period, Metadata(run))).Journal!;
        }

        await using (var a = run.Store(CompanyA))
        {
            reversal = (await a.Postings.ReverseAsync(Consumer, "r-1", original.Id, Guid.NewGuid(), InSeptember, period, Metadata(run))).Journal!;
        }

        await using (var a = run.Store(CompanyA))
        {
            // ACC-4: "r-1" again with the same content (another proposed journal id) is its replay;
            // with other business dates it is refused.
            Assert.Equal(PostingOutcomeKind.DuplicateMessage,
                (await a.Postings.ReverseAsync(Consumer, "r-1", original.Id, Guid.NewGuid(), InSeptember, period, Metadata(run))).Kind);
            var otherDates = new PostingDates(new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 16), null, RecordedAt);
            Assert.Equal(AccountingStoreCodes.DeliveryContentConflict, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => a.Postings.ReverseAsync(Consumer, "r-1", original.Id, Guid.NewGuid(), otherDates, period, Metadata(run)))).Code);
            var again = await a.Postings.ReverseAsync(Consumer, "r-2", original.Id, Guid.NewGuid(), InSeptember, period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.AlreadyReversed, again.Kind);
            Assert.Equal(reversal.Id, again.Journal!.Id);
        }

        await using (var a = run.Store(CompanyA))
        {
            correction = (await a.Postings.CorrectAsync(Consumer, "c-1", correctionId, original.Id, Guid.NewGuid(), "synthetic-rule-2",
                InSeptember, Lines(accounts, 5m), period, Metadata(run))).Journal!;
        }

        await using (var a = run.Store(CompanyA))
        {
            var again = await a.Postings.CorrectAsync(Consumer, "c-2", correctionId, original.Id, Guid.NewGuid(), "synthetic-rule-2",
                InSeptember, Lines(accounts, 5m), period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.AlreadyPosted, again.Kind);
            Assert.Equal(correction.Id, again.Journal!.Id);
        }

        await using (var a = run.Store(CompanyA))
        {
            // ACC-2's content rule answered from what the database stored (decimal(38,18) read back):
            // another amount under the same correction id is refused and nothing is recorded...
            Assert.Equal(AccountingErrorCodes.CorrectionContentConflict, (await Assert.ThrowsAsync<AccountingDomainException>(
                () => a.Postings.CorrectAsync(Consumer, "c-3", correctionId, original.Id, Guid.NewGuid(), "synthetic-rule-2",
                    InSeptember, Lines(accounts, 6m), period, Metadata(run)))).Code);
            // ...while the same content in another line order, rule version and journal id is the same correction.
            var sameLines = Lines(accounts, 5.00m);
            var reordered = new[] { sameLines[1], sameLines[0] };
            var same = await a.Postings.CorrectAsync(Consumer, "c-4", correctionId, original.Id, Guid.NewGuid(), "synthetic-rule-3",
                InSeptember, reordered, period, Metadata(run));
            Assert.Equal(PostingOutcomeKind.AlreadyPosted, same.Kind);
            Assert.Equal(correction.Id, same.Journal!.Id);
        }

        await using (var a = run.Store(CompanyA))
        {
            // ACC-4: "c-1" again with another amount is refused before the correction rule is asked.
            Assert.Equal(AccountingStoreCodes.DeliveryContentConflict, (await Assert.ThrowsAsync<AccountingStoreException>(
                () => a.Postings.CorrectAsync(Consumer, "c-1", correctionId, original.Id, Guid.NewGuid(), "synthetic-rule-2",
                    InSeptember, Lines(accounts, 6m), period, Metadata(run)))).Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'c-3'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'c-1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'r-1'"));

        // The unique indexes hold even without the store's own checks (a racing writer).
        await using (var raw = run.Context(CompanyA))
        {
            raw.Journals.Add(RawJournal(Guid.NewGuid(), kind: 2, original.Id, correctionId: null, original.Source.SourceId, period));
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => raw.SaveChangesAsync());
            Assert.Contains("UX_Journals_Reversal", error.InnerException!.Message, StringComparison.Ordinal);
        }

        await using (var raw = run.Context(CompanyA))
        {
            raw.Journals.Add(RawJournal(Guid.NewGuid(), kind: 3, original.Id, correctionId, original.Source.SourceId, period));
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => raw.SaveChangesAsync());
            Assert.Contains("UX_Journals_Correction", error.InnerException!.Message, StringComparison.Ordinal);
        }

        await using (var raw = run.Context(CompanyA))
        {
            raw.Journals.Add(RawJournal(Guid.NewGuid(), kind: 1, linkedJournalId: null, correctionId: null, original.Source.SourceId, period));
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => raw.SaveChangesAsync());
            Assert.Contains("UX_Journals_Original", error.InnerException!.Message, StringComparison.Ordinal);
        }

        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
    }

    [SqlServerFact]
    public async Task Two_racing_deliveries_of_one_fact_store_one_original_and_the_loser_retries_to_already_posted()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenSeptemberAsync(CompanyA);
        var source = Guid.NewGuid();
        var accounts = Accounts(CompanyA);

        // Both writers read the same (empty) fact and the same period, then wait for each other at the save.
        var barrier = new Barrier(2);
        async Task<object> ReceiveAsync(string messageId)
        {
            await using var writer = run.Store(CompanyA, new BarrierInterceptor(barrier));
            try
            {
                return (await writer.Postings.ReceiveAsync(Request(CompanyA, messageId, source, accounts), period, Metadata(run))).Kind;
            }
            catch (AccountingStoreException exception)
            {
                return exception.Code;
            }
        }

        var results = await Task.WhenAll(Task.Run(() => ReceiveAsync("race-1")), Task.Run(() => ReceiveAsync("race-2")));

        Assert.Single(results, result => result is PostingOutcomeKind.Posted);
        Assert.Single(results, result => result is string code && code == AccountingStoreCodes.ConcurrentChange);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries"));

        // The loser's retry answers from what the winner stored.
        var loser = results[0] is string ? "race-1" : "race-2";
        await using (var a = run.Store(CompanyA))
        {
            Assert.Equal(PostingOutcomeKind.AlreadyPosted,
                (await a.Postings.ReceiveAsync(Request(CompanyA, loser, source, accounts), period, Metadata(run))).Kind);
        }
    }

    [SqlServerFact]
    public async Task A_closed_period_takes_no_posting_and_a_close_racing_a_posting_cannot_both_commit()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenSeptemberAsync(CompanyA);
        await AccountingPeriodCarrySqlFixture.PrepareAsync(run.Factory, CompanyA, period, run.Actor);
        var accounts = Accounts(CompanyA);

        long versionBeforeRace;
        await using (var a = run.Store(CompanyA))
        {
            versionBeforeRace = (await a.Periods.FindPeriodAsync(period))!.Version;
        }

        var barrier = new Barrier(2);
        async Task<object> PostAsync()
        {
            await using var writer = run.Store(CompanyA, new BarrierInterceptor(barrier));
            try
            {
                return (await writer.Postings.ReceiveAsync(Request(CompanyA, "race-post", Guid.NewGuid(), accounts), period, Metadata(run))).Kind;
            }
            catch (AccountingStoreException exception)
            {
                return exception.Code;
            }
        }

        async Task<object> CloseAsync()
        {
            await using var writer = run.Store(CompanyA, new BarrierInterceptor(barrier));
            try
            {
                await writer.Periods.ClosePeriodAsync(period, versionBeforeRace, run.Actor, Metadata(run) with
                    { ActorId = run.Actor.ToString("D"), PermissionCode = AccountingPermissionManifestV1.PeriodsClose });
                return "closed";
            }
            catch (AccountingStoreException exception)
            {
                return exception.Code;
            }
        }

        var results = await Task.WhenAll(Task.Run(PostAsync), Task.Run(CloseAsync));
        Assert.Single(results, result => result is string code && code == AccountingStoreCodes.ConcurrentChange);
        Assert.Equal(1, results.Count(result => result is PostingOutcomeKind.Posted || (result is string text && text == "closed")));

        // Whatever won, a close then makes the period refuse the next posting, and nothing is recorded for it.
        await using (var a = run.Store(CompanyA))
        {
            var current = (await a.Periods.FindPeriodAsync(period))!;
            if (current.Period.ClosedAtUtc is null)
            {
                await a.Periods.ClosePeriodAsync(period, current.Version, run.Actor, Metadata(run) with
                    { ActorId = run.Actor.ToString("D"), PermissionCode = AccountingPermissionManifestV1.PeriodsClose });
            }
        }

        var journals = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals");
        await using (var a = run.Store(CompanyA))
        {
            Assert.Equal(AccountingErrorCodes.PeriodClosed, (await Assert.ThrowsAsync<AccountingDomainException>(
                () => a.Postings.ReceiveAsync(Request(CompanyA, "after-close", Guid.NewGuid(), accounts), period, Metadata(run)))).Code);
        }

        Assert.Equal(journals, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'after-close'"));
    }

    [SqlServerFact]
    public async Task Two_racing_overlapping_period_openings_store_one_and_the_loser_retries_to_an_overlap()
    {
        await using var run = await Run.StartAsync();

        // Both writers read the same calendar (none yet, then an existing one) and no overlap, then
        // wait for each other at the save: the calendar row lets only one commit (SİPARİŞ INFO, ACC-4).
        async Task<object> OpenAsync(Barrier barrier, Guid id, DateOnly startsOn, DateOnly endsOn)
        {
            await using var writer = run.Store(CompanyA, new BarrierInterceptor(barrier));
            try
            {
                return (await writer.Periods.ProposePeriodAsync(id, startsOn, endsOn, run.Preparer, Metadata(run))).Outcome;
            }
            catch (AccountingStoreException exception)
            {
                return exception.Code;
            }
        }

        var rounds = new[]
        {
            (First: (Start: new DateOnly(2026, 9, 1), End: new DateOnly(2026, 9, 30)),
                Second: (Start: new DateOnly(2026, 9, 15), End: new DateOnly(2026, 10, 14))),
            (First: (Start: new DateOnly(2026, 11, 1), End: new DateOnly(2026, 11, 30)),
                Second: (Start: new DateOnly(2026, 11, 10), End: new DateOnly(2026, 12, 9))),
        };
        var stored = 0;
        foreach (var round in rounds)
        {
            var barrier = new Barrier(2);
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
            var results = await Task.WhenAll(
                Task.Run(() => OpenAsync(barrier, ids[0], round.First.Start, round.First.End)),
                Task.Run(() => OpenAsync(barrier, ids[1], round.Second.Start, round.Second.End)));

            Assert.Single(results, result => result is AccountingWriteOutcome.Recorded);
            Assert.Single(results, result => result is string code && code == AccountingStoreCodes.ConcurrentChange);
            stored++;
            Assert.Equal(stored, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Periods"));

            // The loser's retry now sees the winner's period: an overlap, and still nothing of its own.
            var loser = results[0] is string ? 0 : 1;
            var dates = loser == 0 ? round.First : round.Second;
            await using (var a = run.Store(CompanyA))
            {
                Assert.Equal(AccountingStoreCodes.PeriodOverlap, (await Assert.ThrowsAsync<AccountingStoreException>(
                    () => a.Periods.ProposePeriodAsync(ids[loser], dates.Start, dates.End, run.Preparer, Metadata(run)))).Code);
                Assert.Null(await a.Periods.FindPeriodAsync(ids[loser]));
            }
        }

        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Periods"));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM accounting.PeriodCalendars WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @c AND EventType = N'accounting.period.proposed.v1'",
            ("@c", run.Correlation)));
    }

    [SqlServerFact]
    public async Task A_save_that_fails_in_the_database_leaves_nothing_behind()
    {
        await using var run = await Run.StartAsync();
        // A company that Organization does not know: the foreign key to organization.Companies
        // refuses the save (547), and the calendar, the period and the audit event roll back together.
        var unknownCompany = Guid.NewGuid();
        await using (var store = run.Store(unknownCompany))
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => store.Periods.ProposePeriodAsync(Guid.NewGuid(),
                new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), run.Preparer, Metadata(run)));
            Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Periods"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PeriodCalendars"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Accounting.Period'"));

        // The same opening for a known company then succeeds: nothing was half-written.
        await run.OpenSeptemberAsync(CompanyA);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Periods"));
    }

    private static (AccountRef Debit, AccountRef Credit) Accounts(Guid company) =>
        (new AccountRef(company, Guid.NewGuid()), new AccountRef(company, Guid.NewGuid()));

    private static JournalLine[] Lines((AccountRef Debit, AccountRef Credit) accounts, decimal amount) =>
        [new JournalLine(accounts.Debit, amount, 0m), new JournalLine(accounts.Credit, 0m, amount)];

    private static PostingRequest Request(Guid company, string messageId, Guid source, (AccountRef Debit, AccountRef Credit) accounts,
        decimal? amount = 100m, string ruleVersion = "synthetic-rule-1", bool mapCredit = true,
        Guid? journalId = null, bool reverseLines = false)
    {
        ProposedLine[] lines =
        [
            new ProposedLine("synthetic-debit-key", accounts.Debit, PostingSide.Debit, amount),
            new ProposedLine("synthetic-credit-key", mapCredit ? accounts.Credit : null, PostingSide.Credit, amount),
        ];
        if (reverseLines) Array.Reverse(lines);

        return new PostingRequest(
            Consumer,
            messageId,
            journalId ?? Guid.NewGuid(),
            new SourceReference(company, source, Purpose),
            ruleVersion,
            Currency,
            InSeptember,
            lines);
    }

    private static NormalJournalDraftV1 NormalDraft(
        Run run,
        string messageId,
        NormalJournalDraftV1? snapshot = null,
        bool reverseLines = false)
    {
        var accounts = snapshot is null
            ? Accounts(CompanyA)
            : (
                Debit: snapshot.Request.Lines.Single(line => line.MappingKey == "synthetic-debit-key").Account!.Value,
                Credit: snapshot.Request.Lines.Single(line => line.MappingKey == "synthetic-credit-key").Account!.Value);
        var mirror = new AccountPlanMirrorV1(
            CompanyA,
            "synthetic-mikro-plan-v1",
            new string('a', 64),
            run.Actor,
            RecordedAt,
            [
                new AccountPlanMirrorRowV1(accounts.Debit, "100", "Synthetic debit"),
                new AccountPlanMirrorRowV1(accounts.Credit, "200", "Synthetic credit"),
            ]);
        var rule = new NormalJournalPostingRuleV1(
            mirror,
            Purpose,
            "synthetic-rule-1",
            run.Actor,
            RecordedAt,
            [
                new NormalJournalMappingV1("synthetic-debit-key", PostingSide.Debit, accounts.Debit),
                new NormalJournalMappingV1("synthetic-credit-key", PostingSide.Credit, accounts.Credit),
            ]);
        return NormalJournalDraftV1.Prepare(
            JournalKind.Original,
            Request(
                CompanyA,
                messageId,
                snapshot?.Request.Source.SourceId ?? Guid.NewGuid(),
                accounts,
                journalId: snapshot?.Id,
                reverseLines: reverseLines),
            1,
            // ROL-D14: the draft is prepared by another person than the approver (run.Actor).
            run.Preparer,
            mirror,
            rule).Draft!;
    }

    private static JournalRow RawJournal(Guid id, int kind, Guid? linkedJournalId, Guid? correctionId, Guid source, Guid period) =>
        new JournalRow
        {
            Id = id,
            CompanyId = CompanyA,
            Kind = kind,
            SourceId = source,
            PostingPurpose = Purpose,
            PostingRuleVersion = "synthetic-rule-raw",
            CurrencyId = Currency,
            TransactionDate = InSeptember.TransactionDate,
            AccountingDate = InSeptember.AccountingDate,
            RecordedAtUtc = RecordedAt,
            LinkedJournalId = linkedJournalId,
            CorrectionId = correctionId,
            PeriodId = period,
            StoredAtUtc = RecordedAt,
            StoredBy = "synthetic-actor",
            CorrelationId = "synthetic-raw-writer",
        };

    private static AccountingCommandMetadata Metadata(Run run, Func<object, AccountingCommandRecord>? completion = null) =>
        new AccountingCommandMetadata(
        run.Actor.ToString("D"), "synthetic.accounting.test-write", ["SYNTHETIC-ACCOUNTING-TEST"], run.Correlation,
        CausationId: null, IdempotencyKey: Guid.NewGuid().ToString("N"), SourceChannel: "Web", Completion: completion);

    private static Func<object, AccountingCommandRecord> Completion(Run run, string command, string key) => result =>
        new AccountingCommandRecord(
            command,
            Hex(key),
            run.Actor.ToString("D"),
            Hex(command + "|" + key),
            JsonSerializer.Serialize(result),
            run.Correlation);

    private static string Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public Guid Actor { get; } = Guid.NewGuid();

        /// <summary>Ö4: who proposes the test periods; <see cref="Actor"/> (someone else) approves them.</summary>
        public Guid Preparer { get; } = Guid.NewGuid();
        public string Correlation { get; } = $"acc3-{Guid.NewGuid():N}";

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString, SyntheticJournalGeneralManagerLimit.Register);
            var run = new Run(baseConnectionString, factory);
            // The host migrates and seeds Organization, Audit and the rest; Accounting's own
            // migration runs after it, as its foreign keys need Organization's tables.
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            await using var context = run.Context(CompanyA);
            await context.Database.MigrateAsync();
            return run;
        }

        /// <summary>An open September: proposed by <see cref="Preparer"/>, approved by <see cref="Actor"/> (Ö4).</summary>
        public async Task<Guid> OpenSeptemberAsync(Guid company)
        {
            var id = Guid.NewGuid();
            await using var store = Store(company);
            var (proposed, outcome) = await store.Periods.ProposePeriodAsync(id, new DateOnly(2026, 9, 1),
                new DateOnly(2026, 9, 30), Preparer, Metadata(this));
            Assert.Equal(AccountingWriteOutcome.Recorded, outcome);
            await store.Periods.ApprovePeriodAsync(id, proposed.Version, Actor, Metadata(this));
            return id;
        }

        public AccountingDbContext Context(Guid company, params IInterceptor[] interceptors)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var options = new DbContextOptionsBuilder<AccountingDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema))
                .AddInterceptors(interceptors)
                .Options;
            return new AccountingDbContext(options, companyContext);
        }

        public StoreScope Store(Guid company, params IInterceptor[] extra)
        {
            var auditScope = Factory.Services.CreateAsyncScope();
            var companyContext = auditScope.ServiceProvider.GetRequiredService<ICompanyContext>();
            companyContext.Set(company);
            var collector = (AuditEventCollector)auditScope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
            var interceptors = new List<IInterceptor> { new AuditSaveChangesInterceptor(collector, companyContext) };
            interceptors.AddRange(extra);
            var options = new DbContextOptionsBuilder<AccountingDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema))
                .AddInterceptors(interceptors)
                .Options;
            var dbContext = new AccountingDbContext(options, companyContext);
            return new StoreScope(dbContext, new AccountingStore(dbContext, companyContext, collector, TimeProvider.System,
                new AccountingAmountScaleVerifier(new SyntheticMoneyProfiles(company)),
                AccountingPeriodCarrySqlFixture.Port(dbContext, companyContext, collector,
                    auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), Actor, auditScope.ServiceProvider),
                auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), generalManagerLimits: SyntheticJournalGeneralManagerLimit.Limits(), generalManagerCurrencies: SyntheticJournalGeneralManagerLimit.Currencies(Currency)), auditScope);
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class StoreScope(AccountingDbContext dbContext, AccountingStore store, AsyncServiceScope auditScope) : IAsyncDisposable
    {
        public IAccountingPeriodStore Periods => store;
        public IAccountingPostingStore Postings => store;
        public IAccountingNormalJournalDraftStore Drafts => store; // Direct core store/protocol fixture path.
        public IAccountingNormalJournalDraftStore GuardedDrafts => store.WithNormalDraftApprovalSafety();
        public IAccountingCommandLog Commands => store;

        public async ValueTask DisposeAsync()
        {
            await dbContext.DisposeAsync();
            await auditScope.DisposeAsync();
        }
    }

    /// <summary>Grants the narrow normal-draft permissions company-wide (the race is about the store, not authority).</summary>
    private sealed class GrantedAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true,
                new HashSet<string>(["SYNTHETIC-ACCOUNTING-NORMAL-DRAFT"], StringComparer.Ordinal),
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed class SyntheticActor(Guid actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public string? UserId => actor.ToString("D");

        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };

        public bool CanAccessCompany(Guid companyId) => companyId == company;
    }

    private sealed class SyntheticCorrelation(string correlationId) : ICorrelationContext
    {
        public bool IsResolved => true;

        public string CorrelationId => correlationId;

        public string? CausationId => null;

        public string SourceChannel => "Web";

        public string? ClientIpAddress => null;

        public string? UserAgent => null;

        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress,
            string? userAgent) => throw new NotSupportedException();
    }

    /// <summary>
    /// A SYNTHETIC money profile source for the ledger cases: any currency at scale 2 for the store's own
    /// company and Accounting's operation key. Not Settings' approved data; the real Settings answer (and
    /// its fail-closed refusal without the key) is proven by the ACC-V0 cases.
    /// </summary>
    internal sealed class SyntheticMoneyProfiles(Guid company, int scale = 2) : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new MoneyProfileV1(company, currencyId, "SYN", operation,
                new ProfileVersionV1(Guid.Parse("5e1d2c3b-4a59-4687-9a0b-1c2d3e4f5a99"), 1), scale, IsActive: true,
                EffectiveFrom: new DateOnly(2026, 1, 1), EffectiveThrough: null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Holds each save until both writers have reached it, so both read the same state first.</summary>
    private sealed class BarrierInterceptor(Barrier barrier) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(30), cancellationToken))
                throw new TimeoutException("Concurrent save barrier timed out before both writers arrived.");
            return ValueTask.FromResult(result);
        }
    }
}
