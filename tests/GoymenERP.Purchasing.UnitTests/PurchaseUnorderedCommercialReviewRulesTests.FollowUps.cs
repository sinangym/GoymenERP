using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedCommercialReviewRulesTests
{
    [Fact]
    public async Task Derived_owner_information_reuses_native_candidates_without_new_approval_amounts_or_assigned_task()
    {
        await using var f = await FollowUpFixture.StartAsync();
        var page = await f.Reader.ListMineAsync(null);
        var item = Assert.Single(page.Items);
        Assert.Equal(f.Snapshot.CompanyId, page.CompanyId); Assert.Null(page.NextCursor);
        Assert.Equal((f.Snapshot.Id, f.Snapshot.Lines[0].Id, "1", 1, "SENTETIK-NOPO"),
            (item.InvoiceId, item.InvoiceLineId, item.InvoiceVersion, item.InvoiceLineNumber, item.InvoiceNumber));
        Assert.Equal(1, f.Candidates.Reads); Assert.False(f.Db.ChangeTracker.HasChanges());
        Assert.False(typeof(IWorkInboxSourceV1).IsAssignableFrom(typeof(PurchaseUnorderedCommercialFollowUpReadV1)));
        var json = JsonSerializer.Serialize(page, PurchasingJson.Options);
        Assert.DoesNotContain("amount", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dueAt", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("assignee", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("approval", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("invoice")] [InlineData("occurrence")] [InlineData("physical")]
    public async Task Native_commercial_makers_are_not_presented_as_current_responsible_reviewers(string maker)
    {
        await using var f = await FollowUpFixture.StartAsync();
        var facts = f.Candidates.Facts;
        f.Candidates.Facts = maker switch
        {
            "invoice" => facts with { InvoicePreparedBy = f.User.UserId },
            "occurrence" => facts with { PhysicalReceipt = facts.PhysicalReceipt with
                { Occurrence = facts.PhysicalReceipt.Occurrence with { RecordedBy = f.User.UserId } } },
            _ => facts with { PhysicalReceipt = facts.PhysicalReceipt with { RecordedBy = f.User.UserId } },
        };
        Assert.Empty((await f.Reader.ListMineAsync(null)).Items);
        Assert.Equal(1, f.Candidates.Reads);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Denied_or_late_revoked_decide_authority_never_releases_current_owner_information(bool late)
    {
        await using var f = await FollowUpFixture.StartAsync();
        if (late) f.Candidates.AfterRead = () => f.Authority.Granted = false;
        else f.Authority.Granted = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => f.Reader.ListMineAsync(null))).Status);
        Assert.Equal(late ? 1 : 0, f.Candidates.Reads);
    }

    [Theory]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Accepted)]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Refused)]
    public async Task Existing_native_commercial_decision_removes_pending_owner_work_without_a_second_task_close_command(PurchaseUnorderedCommercialDecisionV1 decision)
    {
        await using var f = await FollowUpFixture.StartAsync();
        var request = f.Request with { Decision = decision };
        var record = PurchaseUnorderedCommercialReviewRulesV1.Prepare(f.Snapshot, f.Candidates.Facts.PhysicalReceipt,
            request, Guid.NewGuid().ToString("D"), Now);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        f.Db.Set<PurchaseUnorderedCommercialReviewRow>().Add(new()
        {
            CompanyId = f.Snapshot.CompanyId, ReviewId = request.ReviewId, InvoiceId = request.InvoiceId,
            InvoiceLineId = request.InvoiceLineId, InvoiceVersion = 1, AcceptanceId = request.AcceptanceId,
            AcceptanceLineId = request.AcceptanceLineId, AcceptanceVersion = 1, KeyHash = new string('a', 64),
            RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(request, PurchasingJson.Options)),
            RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = record.ReviewedBy,
            CorrelationId = "SENTETIK-review",
        });
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        // Synthetic candidate deliberately returns the pre-decision snapshot; the owner rechecks native current result.
        Assert.Empty((await f.Reader.ListMineAsync(null)).Items);
        Assert.False(f.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Empty_filtered_native_candidate_page_keeps_its_real_cursor_and_invoice_version_is_revalidated_on_resume()
    {
        await using var f = await FollowUpFixture.StartAsync();
        f.Candidates.Empty = true; f.Candidates.HasNext = true;
        var page = await f.Reader.ListMineAsync(null);
        Assert.Empty(page.Items); Assert.NotNull(page.NextCursor);
        f.Candidates.HasNext = false;
        var next = await f.Reader.ListMineAsync(page.NextCursor);
        Assert.Empty(next.Items); Assert.Null(next.NextCursor); Assert.Equal(1, f.Candidates.LastPage);
        var currentCursorJson = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(page.NextCursor!));
        Assert.Contains("\"invoiceVersion\":\"1\"", currentCursorJson, StringComparison.Ordinal);
        var staleCursor = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(currentCursorJson.Replace(
            "\"invoiceVersion\":\"1\"", "\"invoiceVersion\":\"2\"", StringComparison.Ordinal)));
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => f.Reader.ListMineAsync(staleCursor))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() => f.Reader.ListMineAsync("not-a-native-cursor"))).Status);
        var foreign = new CompanyContext(); foreign.Set(Guid.NewGuid());
        await using var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseInMemoryDatabase("SENTETIK-follow-up-foreign-" + Guid.NewGuid()).Options, foreign);
        var reader = new PurchaseUnorderedCommercialFollowUpReadV1(db, foreign, new FollowUpUser(foreign.CompanyId), f.Authority, f.Candidates);
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() => reader.ListMineAsync(page.NextCursor))).Status);
    }

    private sealed class FollowUpFixture : IAsyncDisposable
    {
        public required PurchasingDbContext Db { get; init; }
        public required PurchaseIncomingInvoiceSnapshot Snapshot { get; init; }
        public required RecordPurchaseUnorderedCommercialReviewV1 Request { get; init; }
        public required FollowUpUser User { get; init; }
        public FollowUpAuthority Authority { get; } = new();
        public required FollowUpCandidates Candidates { get; init; }
        public PurchaseUnorderedCommercialFollowUpReadV1 Reader { get; private set; } = null!;
        public static async Task<FollowUpFixture> StartAsync()
        {
            var world = World(); var company = new CompanyContext(); company.Set(world.Invoice.CompanyId);
            var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
                .UseInMemoryDatabase("SENTETIK-owner-follow-up-" + Guid.NewGuid()).Options, company);
            db.IncomingInvoiceRevisions.Add(new() { CompanyId = company.CompanyId, InvoiceId = world.Invoice.Id,
                Version = world.Invoice.Version, Status = (int)world.Invoice.Status,
                SnapshotJson = JsonSerializer.Serialize(world.Invoice, PurchasingJson.Options), RecordedAtUtc = Now });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var facts = PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(world.Invoice, world.Receipt,
                PurchaseUnorderedCommercialReviewContractV1.Subject(world.Request));
            var fixture = new FollowUpFixture { Db = db, Snapshot = world.Invoice, Request = world.Request,
                User = new(company.CompanyId), Candidates = new() { Facts = facts } };
            fixture.Reader = new(db, company, fixture.User, fixture.Authority, fixture.Candidates); return fixture;
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
    private sealed class FollowUpUser(Guid companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId { get; } = Guid.NewGuid().ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { companyId };
        public bool CanAccessCompany(Guid id) => id == companyId;
    }
    private sealed class FollowUpAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Assert.Equal(PurchaseUnorderedCommercialReviewContractV1.Permission, permission);
            return Task.FromResult(new PermissionScope(Granted, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
    private sealed class FollowUpCandidates : IPurchaseUnorderedCommercialReviewServiceV1
    {
        public required PurchaseUnorderedCommercialFactsV1 Facts;
        public bool Empty; public bool HasNext; public int Reads; public int LastPage; public Action? AfterRead;
        public Task<PurchaseUnorderedCommercialCandidatesV1> ReadCandidatesAsync(PurchaseUnorderedCommercialCandidateRequestV1 request, CancellationToken token = default)
        {
            Reads++; LastPage = request.PageIndex; AfterRead?.Invoke();
            return Task.FromResult(new PurchaseUnorderedCommercialCandidatesV1(Facts.CompanyId, request.InvoiceId,
                request.InvoiceLineId, request.ExpectedInvoiceVersion, request.PageIndex, HasNext, Empty ? [] : [Facts]));
        }
        public Task<PurchaseUnorderedCommercialFactsV1> ReadPreviewAsync(PurchaseUnorderedCommercialReviewSubjectV1 subject, CancellationToken token = default) => throw new NotSupportedException();
        public Task<PurchaseUnorderedCommercialReviewWriteV1> RecordAsync(RecordPurchaseUnorderedCommercialReviewV1 request, PurchasingCommandMetadata metadata, CancellationToken token = default) => throw new NotSupportedException();
    }
}
