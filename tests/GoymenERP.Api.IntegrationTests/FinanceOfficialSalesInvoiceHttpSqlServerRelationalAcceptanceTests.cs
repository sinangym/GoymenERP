using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static GoymenERP.Api.IntegrationTests.FinanceOfficialSalesInvoiceHttpAcceptanceTests;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// F-005 D1 and FNS-D39 decisions over HTTP on the relational owner (FNS-D17…FNS-D21, FNS-D26; ADR-011 §4/§7). The
/// guarded native decisions refuse a non-relational owner as unavailable, so the record → approve, reject and withdraw
/// flows, the maker/withdrawer refusals, the stored terminal refusals and their replays run here on SQL Server with
/// the same grants and synthetic owners as <see cref="FinanceOfficialSalesInvoiceHttpAcceptanceTests"/>. Every value
/// is SENTETIK test data on a disposable database; this is not a real invoice, grant or UAT.
/// </summary>
public sealed class FinanceOfficialSalesInvoiceHttpSqlServerRelationalAcceptanceTests
{
    private static string Path => FinanceOfficialSalesInvoiceHttpAcceptanceTests.Path;

    [SqlServerFact]
    public async Task Granted_actors_record_replay_refuse_the_maker_and_approve_by_a_second_person()
    {
        await using var run = await Run.StartAsync();
        var host = run.Host;
        using var recorder = Client(host, TestUsers.GroupAdmin);
        using var checker = Client(host, TestUsers.CompanyA);
        var invoiceId = await ReserveAsync(recorder);
        var request = Request(invoiceId);

        var recordKey = Key();
        var recordCorrelation = Correlation();
        using var recorded = await SendAsync(recorder, Path, request, recordKey, recordCorrelation);
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        PrivateNoStore(recorded);
        Assert.False(recorded.Headers.Contains(Replayed));
        var first = await ResultAsync(recorded);
        Assert.Equal((CommandOutcome.Succeeded, false, recordCorrelation), (first.Outcome, first.IsReplay,
            first.OriginalCorrelationId));
        Assert.Empty(first.Issues);
        var pending = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>(first.Resource);
        Assert.Equal((invoiceId, TestCompanyIds.CompanyA, request.OfficialNo, FinanceOfficialSalesInvoiceStatusV1.PendingApproval,
                "1", Recorder, (string?)null),
            (pending.InvoiceId, pending.CompanyId, pending.OfficialNo, pending.Status, pending.Version,
                pending.RecordedBy, pending.ApprovedBy));
        Assert.Equal((Pdf, 1, ShaFor(invoiceId)),
            (pending.PdfDocumentId, pending.PdfDocumentVersionNo, pending.PdfSha256));
        Assert.Null(first.ExistingOfficialNo);

        using var replayed = await SendAsync(recorder, Path, request, recordKey, Correlation());
        Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        AssertReplay(replayed, recordCorrelation);
        var replay = await ResultAsync(replayed);
        Assert.Equal((CommandOutcome.Succeeded, true), (replay.Outcome, replay.IsReplay));
        Assert.Equal(pending, replay.Resource);

        using var mismatch = await SendAsync(recorder, Path, request with { OfficialNo = request.OfficialNo + "X" },
            recordKey, Correlation());
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        var conflict = await ResultAsync(mismatch);
        Assert.Equal(CommandOutcome.IdempotencyConflict, conflict.Outcome);
        Assert.Null(conflict.Resource);
        Assert.Empty(conflict.Issues);

        // The maker as approver is a refusal on the merits: answered, never stored, so the same key answers it again.
        var selfKey = Key();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var self = await SendAsync(recorder, ApprovalPath(invoiceId), Approval(invoiceId), selfKey, Correlation());
            await AssertRefusalAsync(self, HttpStatusCode.UnprocessableEntity, CommandOutcome.ValidationFailed,
                "approver", "approver_must_differ_from_recorder");
            Assert.False(self.Headers.Contains(Replayed));
        }

        var approveKey = Key();
        var approveCorrelation = Correlation();
        using var approved = await SendAsync(checker, ApprovalPath(invoiceId), Approval(invoiceId), approveKey,
            approveCorrelation);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.False(approved.Headers.Contains(Replayed));
        var view = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>((await ResultAsync(approved)).Resource);
        Assert.Equal((FinanceOfficialSalesInvoiceStatusV1.Approved, "2", Recorder, Checker),
            (view.Status, view.Version, view.RecordedBy, view.ApprovedBy));
        AssertViewWithNoImportedSourceDifferences(pending with
        {
            Status = view.Status, Version = view.Version, ApprovedBy = view.ApprovedBy, ApprovedAtUtc = view.ApprovedAtUtc,
        }, view);
        using var approvedAgain = await SendAsync(checker, ApprovalPath(invoiceId), Approval(invoiceId), approveKey,
            Correlation());
        Assert.Equal(HttpStatusCode.OK, approvedAgain.StatusCode);
        AssertReplay(approvedAgain, approveCorrelation);
        AssertViewWithNoImportedSourceDifferences(view, (await ResultAsync(approvedAgain)).Resource);

        using var detail = await checker.GetAsync(DetailPath(invoiceId));
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        PrivateNoStore(detail);
        AssertViewWithNoImportedSourceDifferences(view,
            await detail.Content.ReadFromJsonAsync<FinanceOfficialSalesInvoiceViewV1>(Json));
        using var list = await checker.GetAsync(Path + "?pendingOnly=true");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = Assert.IsType<FinanceOfficialSalesInvoicePageV1>(
            await list.Content.ReadFromJsonAsync<FinanceOfficialSalesInvoicePageV1>(Json));
        Assert.Equal(TestCompanyIds.CompanyA, page.CompanyId);
        Assert.DoesNotContain(page.Items, item => item.InvoiceId == invoiceId);
    }

    [SqlServerFact]
    public async Task Granted_actors_reject_with_a_reason_or_withdraw_their_own_pending_record_and_reuse_its_number()
    {
        await using var run = await Run.StartAsync();
        var host = run.Host;
        using var recorder = Client(host, TestUsers.GroupAdmin);
        using var checker = Client(host, TestUsers.CompanyA);
        var rejectedId = await ReserveAsync(recorder);
        var original = Request(rejectedId);
        using var recorded = await SendAsync(recorder, Path, original, Key(), Correlation());
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        var pending = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>((await ResultAsync(recorded)).Resource);

        // The maker as rejecter and a missing reason are refusals on the merits: answered, never stored.
        using var self = await SendAsync(recorder, RejectionPath(rejectedId), Rejection(rejectedId), Key(),
            Correlation());
        await AssertRefusalAsync(self, HttpStatusCode.UnprocessableEntity, CommandOutcome.ValidationFailed,
            "approver", "approver_must_differ_from_recorder");
        using var blank = await SendAsync(checker, RejectionPath(rejectedId),
            Rejection(rejectedId) with { Reason = " " }, Key(), Correlation());
        await AssertRefusalAsync(blank, HttpStatusCode.UnprocessableEntity, CommandOutcome.ValidationFailed,
            "reason", "reason_required");
        using var foreignWithdrawal = await SendAsync(checker, WithdrawalPath(rejectedId), Withdrawal(rejectedId),
            Key(), Correlation());
        await AssertRefusalAsync(foreignWithdrawal, HttpStatusCode.UnprocessableEntity,
            CommandOutcome.ValidationFailed, "withdrawer", "withdrawer_must_be_recorder");

        var rejectKey = Key();
        var rejectCorrelation = Correlation();
        using var rejected = await SendAsync(checker, RejectionPath(rejectedId), Rejection(rejectedId), rejectKey,
            rejectCorrelation);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        PrivateNoStore(rejected);
        Assert.False(rejected.Headers.Contains(Replayed));
        var rejectedView = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>((await ResultAsync(rejected)).Resource);
        Assert.Equal((FinanceOfficialSalesInvoiceStatusV1.Rejected, "2", Checker, Rejection(rejectedId).Reason),
            (rejectedView.Status, rejectedView.Version, rejectedView.RejectedBy, rejectedView.RejectionReason));
        Assert.NotNull(rejectedView.RejectedAtUtc);
        Assert.Equal(pending with
        {
            Status = rejectedView.Status, Version = rejectedView.Version, RejectedBy = rejectedView.RejectedBy,
            RejectedAtUtc = rejectedView.RejectedAtUtc, RejectionReason = rejectedView.RejectionReason,
        }, rejectedView);
        using var rejectedAgain = await SendAsync(checker, RejectionPath(rejectedId), Rejection(rejectedId),
            rejectKey, Correlation());
        Assert.Equal(HttpStatusCode.OK, rejectedAgain.StatusCode);
        AssertReplay(rejectedAgain, rejectCorrelation);
        Assert.Equal(rejectedView, (await ResultAsync(rejectedAgain)).Resource);

        // A rejected record never changes again: a recorded terminal conflict for the recorder's withdrawal too.
        using var late = await SendAsync(recorder, WithdrawalPath(rejectedId),
            Withdrawal(rejectedId) with { ExpectedVersion = "2" }, Key(), Correlation());
        await AssertRefusalAsync(late, HttpStatusCode.Conflict, CommandOutcome.VersionConflict, "expectedVersion",
            "version_conflict");

        // FNS-D39: the rejected record's official number and ETTN are free for a new record on a new reservation.
        var withdrawnId = await ReserveAsync(recorder);
        var reused = Request(withdrawnId) with { OfficialNo = original.OfficialNo, Ettn = original.Ettn };
        using var again = await SendAsync(recorder, Path, reused, Key(), Correlation());
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(FinanceOfficialSalesInvoiceStatusV1.PendingApproval,
            Assert.IsType<FinanceOfficialSalesInvoiceViewV1>((await ResultAsync(again)).Resource).Status);

        var withdrawKey = Key();
        var withdrawCorrelation = Correlation();
        using var withdrawn = await SendAsync(recorder, WithdrawalPath(withdrawnId), Withdrawal(withdrawnId),
            withdrawKey, withdrawCorrelation);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        PrivateNoStore(withdrawn);
        var withdrawnView = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>((await ResultAsync(withdrawn)).Resource);
        Assert.Equal((FinanceOfficialSalesInvoiceStatusV1.Withdrawn, "2", Recorder, (string?)null, (string?)null),
            (withdrawnView.Status, withdrawnView.Version, withdrawnView.WithdrawnBy, withdrawnView.ApprovedBy,
                withdrawnView.RejectedBy));
        Assert.NotNull(withdrawnView.WithdrawnAtUtc);
        using var withdrawnAgain = await SendAsync(recorder, WithdrawalPath(withdrawnId), Withdrawal(withdrawnId),
            withdrawKey, Correlation());
        Assert.Equal(HttpStatusCode.OK, withdrawnAgain.StatusCode);
        AssertReplay(withdrawnAgain, withdrawCorrelation);
        Assert.Equal(withdrawnView, (await ResultAsync(withdrawnAgain)).Resource);

        // Both stay readable with their trail; the pending list holds neither.
        using var detail = await checker.GetAsync(DetailPath(rejectedId));
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        AssertViewWithNoImportedSourceDifferences(rejectedView,
            await detail.Content.ReadFromJsonAsync<FinanceOfficialSalesInvoiceViewV1>(Json));
        using var list = await checker.GetAsync(Path + "?pendingOnly=true");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = Assert.IsType<FinanceOfficialSalesInvoicePageV1>(
            await list.Content.ReadFromJsonAsync<FinanceOfficialSalesInvoicePageV1>(Json));
        Assert.DoesNotContain(page.Items, item => item.InvoiceId == rejectedId || item.InvoiceId == withdrawnId);
    }

    [SqlServerFact]
    public async Task A_stale_version_and_an_unknown_record_are_stored_refusals_that_replay_under_their_key()
    {
        await using var run = await Run.StartAsync();
        var host = run.Host;
        using var recorder = Client(host, TestUsers.GroupAdmin);
        using var checker = Client(host, TestUsers.CompanyA);
        var invoiceId = await ReserveAsync(recorder);
        using var recorded = await SendAsync(recorder, Path, Request(invoiceId), Key(), Correlation());
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);

        var staleKey = Key();
        var staleCorrelation = Correlation();
        var stale = Approval(invoiceId) with { ExpectedVersion = "2" };
        using var refused = await SendAsync(checker, ApprovalPath(invoiceId), stale, staleKey, staleCorrelation);
        await AssertRefusalAsync(refused, HttpStatusCode.Conflict, CommandOutcome.VersionConflict, "expectedVersion",
            "version_conflict");
        Assert.False(refused.Headers.Contains(Replayed));
        using var refusedAgain = await SendAsync(checker, ApprovalPath(invoiceId), stale, staleKey, Correlation());
        await AssertRefusalAsync(refusedAgain, HttpStatusCode.Conflict, CommandOutcome.VersionConflict,
            "expectedVersion", "version_conflict");
        AssertReplay(refusedAgain, staleCorrelation);

        var unknownId = Guid.NewGuid();
        var unknownKey = Key();
        var unknownCorrelation = Correlation();
        using var missing = await SendAsync(checker, ApprovalPath(unknownId), Approval(unknownId), unknownKey,
            unknownCorrelation);
        await AssertRefusalAsync(missing, HttpStatusCode.UnprocessableEntity, CommandOutcome.ValidationFailed,
            "invoiceId", "invoice_not_found");
        using var missingAgain = await SendAsync(checker, ApprovalPath(unknownId), Approval(unknownId), unknownKey,
            Correlation());
        await AssertRefusalAsync(missingAgain, HttpStatusCode.UnprocessableEntity, CommandOutcome.ValidationFailed,
            "invoiceId", "invoice_not_found");
        AssertReplay(missingAgain, unknownCorrelation);

        // The stored refusal never touched the record: it is still pending at version 1.
        using var detail = await checker.GetAsync(DetailPath(invoiceId));
        var view = Assert.IsType<FinanceOfficialSalesInvoiceViewV1>(
            await detail.Content.ReadFromJsonAsync<FinanceOfficialSalesInvoiceViewV1>(Json));
        Assert.Equal((FinanceOfficialSalesInvoiceStatusV1.PendingApproval, "1"), (view.Status, view.Version));
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private readonly SqlServerRelationalApiFactory factory;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            this.factory = factory;
            Host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                GrantRealHost(services)));
        }

        public WebApplicationFactory<Program> Host { get; }

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var run = new Run(baseConnectionString, new SqlServerRelationalApiFactory(baseConnectionString));
            try
            {
                using var client = run.Host.CreateClient();
                using var health = await client.GetAsync("/health/live");
                health.EnsureSuccessStatusCode();
                await using var scope = run.Host.Services.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
                await scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database.MigrateAsync();
                return run;
            }
            catch
            {
                await run.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}
