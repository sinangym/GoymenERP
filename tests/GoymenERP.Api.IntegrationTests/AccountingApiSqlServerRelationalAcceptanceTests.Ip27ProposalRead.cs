using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comment 7740303026 item 3, "Eksik servisi yaz"): the reopen read the M-04 reversal approval
/// screen stands on, <c>GET /api/v1/accounting/journal-reversal-proposals/{proposalId}</c>, against the real host and SQL
/// Server. It answers the context company's proposal only to a holder of the approve permission, writes nothing (no
/// command, audit or proposal change), is 404 for an unknown id and for another company's proposal, and follows the
/// proposal through its approval. Synthetic grants in this test's own database only.
/// </summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    private static readonly Guid SiteOfA = Guid.Parse("f1e11000-0000-4000-8000-0000000000a5");

    [SqlServerFact]
    public async Task The_reversal_proposal_read_answers_only_the_approver_of_its_company_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Preparer, CompanyA,
        [
            .. PreparerGrants,
            AccountingJournalReversalPermissionNamesV1.Propose,
        ]);
        await run.GrantAsync(Approver, CompanyA,
        [
            .. ApproverGrants,
            AccountingJournalReversalPermissionNamesV1.Approve,
        ]);
        await run.GrantAsync(Approver, CompanyB, AccountingJournalReversalPermissionNamesV1.Approve);
        await run.GrantAsync(TestUsers.SiteAuditReader, CompanyA, AccountingPermissionManifestV1.JournalsRead);
        // The approve name granted on a site only (not company-wide) answers nothing: the read fence is company-wide.
        await ShellCapabilitySyntheticGrants.GrantAsync(run.Factory, TestUsers.NoAssignment, CompanyA,
            AccountingJournalReversalPermissionNamesV1.Approve, AccessScopeType.Site, SiteOfA);
        using var maker = run.Client(Preparer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var checkerInB = run.Client(Approver, CompanyB);
        using var journalReader = run.Client(TestUsers.SiteAuditReader, CompanyA);
        using var siteApprover = run.Client(TestUsers.NoAssignment, CompanyA);

        var periodId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(
            PeriodsPath, "SENTETIK-ip27-read-period", Guid.NewGuid().ToString("N"),
            new ProposePeriodRequestV1(periodId, September1, September30)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await checker.SendAsync(
            Approval(periodId, "SENTETIK-ip27-read-period-approve", 1))).StatusCode);

        Journal sourceJournal;
        await using (var store = run.Store(CompanyA))
        {
            sourceJournal = (await store.Postings.ReceiveAsync(
                Request(Guid.NewGuid(), "SENTETIK-ip27-read-source", new AccountRef(CompanyA, Guid.NewGuid()),
                    new AccountRef(CompanyA, Guid.NewGuid()), 100m),
                periodId,
                run.Metadata())).Journal!;
        }

        var proposalId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(
            ReversalProposalsPath, "SENTETIK-ip27-read-propose", Guid.NewGuid().ToString("N"),
            new ProposeAccountingJournalReversalRequestV1(proposalId, sourceJournal.Id, periodId, "2026-09-23",
                "2026-09-24", null, "SENTETIK okuma servisi gerekçesi")))).StatusCode);

        var commandsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands");
        var proposalStateBefore = await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE Id = @p AND Status = 1 AND Version = 1",
            ("@p", proposalId));
        Assert.Equal(1, proposalStateBefore);

        // The approver of company A reads the pending proposal exactly as stored.
        using (var read = await checker.GetAsync($"{ReversalProposalsPath}/{proposalId:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Contains("no-store", read.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
            var view = await Json(read);
            Assert.Equal((proposalId, CompanyA, sourceJournal.Id, periodId, "Pending", 1),
                (view.GetProperty("proposalId").GetGuid(), view.GetProperty("companyId").GetGuid(),
                    view.GetProperty("sourceJournalId").GetGuid(), view.GetProperty("periodId").GetGuid(),
                    view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32()));
            Assert.Equal(JsonValueKind.Null, view.GetProperty("reversalJournalId").ValueKind);
            Assert.Equal(JsonValueKind.Null, view.GetProperty("decidedBy").ValueKind);
        }

        // Proposing is not approving, and reading the journals is not approving: both are refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await maker.GetAsync($"{ReversalProposalsPath}/{proposalId:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await journalReader.GetAsync($"{ReversalProposalsPath}/{proposalId:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await siteApprover.GetAsync($"{ReversalProposalsPath}/{proposalId:D}")).StatusCode);

        // The same approver in company B does not see company A's proposal; an unknown id is not found either.
        Assert.Equal(HttpStatusCode.NotFound, (await checkerInB.GetAsync($"{ReversalProposalsPath}/{proposalId:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await checker.GetAsync($"{ReversalProposalsPath}/{Guid.NewGuid():D}")).StatusCode);

        // Reading wrote nothing: no command, no proposal change.
        Assert.Equal(commandsBefore, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE Id = @p AND Status = 1 AND Version = 1",
            ("@p", proposalId)));

        // After the approval the read answers the decided proposal with its reversal journal.
        Guid reversalJournalId;
        using (var approved = await checker.SendAsync(ReversalApproval(proposalId, "SENTETIK-ip27-read-approve", 1)))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            reversalJournalId = (await Json(approved)).GetProperty("reversalJournalId").GetGuid();
        }

        using (var read = await checker.GetAsync($"{ReversalProposalsPath}/{proposalId:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var view = await Json(read);
            Assert.Equal(("Approved", 2, reversalJournalId),
                (view.GetProperty("status").GetString(), view.GetProperty("version").GetInt32(),
                    view.GetProperty("reversalJournalId").GetGuid()));
        }
    }
}
