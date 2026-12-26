using System.Net;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D264 A4 on real SQL Server: a manual normal draft without a supporting document waits for the General Manager below
/// the limit; with one it posts with the manager alone. The supporting document is all-or-none in the database and the
/// AddNormalJournalDraftSupportingDocument Down refuses (THROW 52708) while a draft carries one. Synthetic limits and data.
/// </summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    private const string FnsD264PreviousMigration = "20261223083714_AddEmployeeAdvanceFinanceRejectionReversalKind";

    [SqlServerFact]
    public async Task FNS_D264_a_manual_draft_without_a_supporting_document_waits_for_the_GM_below_the_limit_and_one_with_it_posts()
    {
        var limit = new S26cSwitchableLimit(100m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "d264");
        using var managerClient = run.Client(Approver, CompanyA);

        var bare = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
            withSupport: false);
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(bare, periodId, "SENTETIK-d264-bare")))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            var body = await Json(waiting);
            Assert.Equal("AwaitingGeneralManager", body.GetProperty("status").GetString());
            Assert.False(body.TryGetProperty("supportingDocument", out _));
        }
        Assert.Equal((0, 4), (await S26cJournalCountAsync(run, bare), await S26cDraftStatusAsync(run, bare)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND TotalDebit < LimitTl", ("@d", bare)));

        var supported = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var posted = await managerClient.SendAsync(S26cDraftApproval(supported, periodId, "SENTETIK-d264-supported")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            var body = await Json(posted);
            Assert.Equal("Approved", body.GetProperty("status").GetString());
            var support = body.GetProperty("supportingDocument");
            Assert.Equal(("SENTETIK fatura", "SENTETIK-S26C-1", "2026-09-20"), (support.GetProperty("documentType").GetString(),
                support.GetProperty("documentNumber").GetString(), support.GetProperty("documentDate").GetString()));
        }
        Assert.Equal((1, 2), (await S26cJournalCountAsync(run, supported), await S26cDraftStatusAsync(run, supported)));
    }

    /// <summary>
    /// FNS-D264 A2, part 1 (safe hold) for the Finance source draft, the one normal draft outside the General Manager step:
    /// approved into a closed-then-reopened period it is refused at the posting store's one write point with
    /// accounting_reopened_period_general_manager_pending (422), writes no journal, no step and no posting exception, and stays
    /// a readable Draft; a second approval with another key answers the same.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D264_safe_hold_a_finance_source_draft_into_a_reopened_period_is_refused_and_stays_a_draft()
    {
        var limit = new S26cSwitchableLimit(1_000_000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, _, periodId) = await S26cActorsAndPeriodAsync(run, "d264-hold");
        await AccountingPeriodCarrySqlFixture.ReopenAfterCloseAsync(run.Factory, CompanyA, periodId, preparer, manager);
        using var managerClient = run.Client(Approver, CompanyA);
        var journalsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA));

        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, "finance.expense-payment", NormalJournalDraftPublicServiceV1.Consumer);
        foreach (var key in new[] { "SENTETIK-d264-hold-1", "SENTETIK-d264-hold-2" })
        {
            using var refused = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, key));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal("accounting_reopened_period_general_manager_pending", Code(await Json(refused)));
        }
        Assert.Equal((0, 1), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        Assert.Equal(journalsBefore, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", draftId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PostingExceptions WHERE CompanyId = @c", ("@c", CompanyA)));
        using var read = await managerClient.GetAsync($"{NormalDraftsPath}/{draftId:D}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var body = await Json(read);
        Assert.Equal(("Draft", 1L), (body.GetProperty("status").GetString(), body.GetProperty("version").GetInt64()));
    }

    /// <summary>
    /// FNS-D264 C ("Gerekçe zorunludur") on real SQL Server: a manual draft without a supporting document and without a reason is
    /// refused at create and nothing is stored; with a support under the limit it posts without a reason; above the limit
    /// without a reason the manager's approval answers 400 reason_required (field reason), nothing is saved and the draft stays
    /// a Draft; with a reason it waits for the General Manager and the draft view carries the reason.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D264_C_a_reason_is_required_without_a_support_and_for_the_GM_step_and_optional_otherwise()
    {
        var limit = new S26cSwitchableLimit(50m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "d264-c");
        using var managerClient = run.Client(Approver, CompanyA);
        const string drafts = "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c";

        var before = await run.ScalarAsync<int>(drafts, ("@c", CompanyA));
        var missing = await Assert.ThrowsAsync<AccountingStoreException>(() => S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose,
            NormalJournalDraftPublicServiceV1.Consumer, withSupport: false, reason: null));
        Assert.Equal("reason_required", missing.Code);
        Assert.Equal(before, await run.ScalarAsync<int>(drafts, ("@c", CompanyA)));

        var supported = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
            reason: null);
        using (var posted = await managerClient.SendAsync(S26cDraftApproval(supported, periodId, "SENTETIK-d264-c-supported")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            var body = await Json(posted);
            Assert.Equal("Approved", body.GetProperty("status").GetString());
            Assert.False(body.TryGetProperty("reason", out _));
        }
        Assert.Equal((1, 2), (await S26cJournalCountAsync(run, supported), await S26cDraftStatusAsync(run, supported)));

        var above = await S26cCreateDraftAsync(run, preparer, 100m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
            reason: null);
        using (var refused = await managerClient.SendAsync(S26cDraftApproval(above, periodId, "SENTETIK-d264-c-above")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal(("reason_required", "reason"), (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal((0, 1), (await S26cJournalCountAsync(run, above), await S26cDraftStatusAsync(run, above)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", above)));

        var reasoned = await S26cCreateDraftAsync(run, preparer, 100m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(reasoned, periodId, "SENTETIK-d264-c-reasoned")))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        }
        using var read = await managerClient.GetAsync($"{NormalDraftsPath}/{reasoned:D}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(S26cSyntheticReason, (await Json(read)).GetProperty("reason").GetString());
        Assert.Equal(S26cSyntheticReason, await run.ScalarAsync<string>(
            "SELECT Reason FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", reasoned)));
    }

    [SqlServerFact]
    public async Task FNS_D264_supporting_document_migration_Down_passes_without_a_support_and_refuses_while_a_draft_carries_one()
    {
        var limit = new S26cSwitchableLimit(100m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, _) = await S26cActorsAndPeriodAsync(run, "d264-down");
        const string columns = "SELECT COUNT(*) FROM sys.columns WHERE [object_id] = OBJECT_ID(N'accounting.NormalJournalDrafts') "
            + "AND ([name] LIKE N'Supporting%' OR [name] = N'Reason')";

        // A draft without a support and without a reason (FNS-D264 C: a draft outside the manual scope needs none) is harmless:
        // Down rolls back, Up applies again.
        var bare = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, withSupport: false, reason: null);
        await using (var context = run.Context(CompanyA))
        {
            await context.GetService<IMigrator>().MigrateAsync(FnsD264PreviousMigration);
            Assert.Equal(0, await run.ScalarAsync<int>(columns));
            await context.Database.MigrateAsync();
            Assert.Equal(5, await run.ScalarAsync<int>(columns));
        }

        // FNS-D264 C: a reason alone (no support on any draft yet) is data the Down would lose, so it refuses (THROW 52708) and
        // the reason stays.
        var reasoned = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, withSupport: false);
        await using (var context = run.Context(CompanyA))
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(FnsD264PreviousMigration));
            Assert.Equal(52708, error.Number);
            await context.Database.MigrateAsync(); // K-95: later migrations of the joined line were rolled back before the refusal.
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Id = @d AND Reason = N'SENTETIK gerekce' AND SupportingDocumentType IS NULL",
            ("@d", reasoned)));

        // All or none in the database: a type without number and date is refused by the check constraint.
        var partial = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE accounting.NormalJournalDrafts SET SupportingDocumentType = N'belge yok' WHERE Id = @d; SELECT @@ROWCOUNT;",
            ("@d", bare)));
        Assert.Equal(547, partial.Number);

        var supported = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        var guard = Assert.IsType<SqlOperation>(new AddNormalJournalDraftSupportingDocument().DownOperations[0]).Sql;
        Assert.Contains("THROW 52708", guard, StringComparison.Ordinal);
        await using (var context = run.Context(CompanyA))
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(FnsD264PreviousMigration));
            Assert.Equal(52708, error.Number);
            Assert.EndsWith("_AddNormalJournalDraftSupportingDocument",
                (await context.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
            await context.Database.MigrateAsync();
        }
        Assert.Equal(5, await run.ScalarAsync<int>(columns));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Id = @d AND SupportingDocumentNumber = N'SENTETIK-S26C-1'",
            ("@d", supported)));
    }

    /// <summary>
    /// FNS-D264 B: makes <paramref name="request"/> the Sales invoice line COGS posting of an officially cancelled invoice
    /// (SourceId = InvoiceId, purpose bound to the cancelled finalized version), so its reversal is the automatic invoice
    /// cancellation reversal and keeps the one-step approval below the limit. Used by facts about the reversal mechanics.
    /// </summary>
    private static async Task<PostingRequest> FnsD264CancelledInvoiceSourceAsync(Run run, PostingRequest request)
    {
        var invoice = Guid.NewGuid();
        await using (var context = run.Context(request.Source.CompanyId))
        {
            var now = DateTimeOffset.UtcNow;
            context.SourceInvoiceCancellations.Add(new AccountingSourceInvoiceCancellationRow
            {
                CompanyId = request.Source.CompanyId, CancellationId = Guid.NewGuid(), DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice,
                SourceDocumentId = Guid.NewGuid(), InvoiceId = invoice, FinalizedVersion = 1, CancelledBy = Guid.NewGuid(),
                CancelledAtUtc = now, Reason = "SENTETIK iptal", RequestHash = new string('B', 64), CorrelationId = "SENTETIK",
                RecordedAtUtc = now,
            });
            await context.SaveChangesAsync();
        }
        return request with { Source = new SourceReference(request.Source.CompanyId, invoice, InvoiceLineCogsPostingTraceV1.For(Guid.NewGuid(), 1)) };
    }
}
