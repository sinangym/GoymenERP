using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Collaboration;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Work.UnitTests;

public sealed partial class WorkCollaborationServiceTests
{
    [Fact]
    public async Task Scheduled_receipt_reads_native_recipient_digest_without_touching_or_impersonating_HTTP_user()
    {
        var harness = await MorningHarnessAsync(); await using var db = harness.Database();
        var company = new CompanyContext(); company.Set(Company); var authority = new ScheduledMorningAuthority();
        var records = new MorningRecords();
        var service = new WorkMorningSummaryReadV1(db, company, new NoHttpPrincipal(), new MorningPeople(), records,
            new FixedSchedule(MorningSchedule()), harness.Time, authority);
        var digest = Assert.Single(await db.InboxDigests.ToArrayAsync());
        var before = (await db.InboxDigests.CountAsync(), await db.InboxDigestItems.CountAsync(), harness.Audit.Events.Count);
        var result = await service.ReadAsync(new WorkScheduledMorningReadRequestV1(Company, Reader, digest.SlotUtc, digest.ScheduleVersion));
        Assert.NotNull(result); Assert.Equal(Reader, result.OwnerUserId); Assert.Equal(digest.Id, result.DigestId);
        Assert.Equal(2, authority.RecordReads); Assert.True(authority.OwnerReads >= 3); Assert.Equal(0, records.Calls);
        Assert.Equal(before, (await db.InboxDigests.CountAsync(), await db.InboxDigestItems.CountAsync(), harness.Audit.Events.Count));
        Assert.False(db.ChangeTracker.HasChanges());
        var grounding = await service.ReadGroundingAsync(new(Company, Reader, digest.SlotUtc, digest.ScheduleVersion));
        Assert.NotNull(grounding);
        Assert.Equal(digest.Id, grounding.DigestId);
        Assert.Equal(new WorkMorningSummaryCountV1("task-assigned", 1), Assert.Single(grounding.Counts));
        authority.Record = WorkRecordAccessOutcomeV1.NotReadable;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkCollaborationException>(() =>
            service.ReadGroundingAsync(new(Company, Reader, digest.SlotUtc, digest.ScheduleVersion)))).Status);
        Assert.Equal(before, (await db.InboxDigests.CountAsync(), await db.InboxDigestItems.CountAsync(), harness.Audit.Events.Count));
    }

    [Theory]
    [InlineData("revoked-owner",403)] [InlineData("revoked-record",403)] [InlineData("unknown",503)]
    [InlineData("foreign-company",403)] [InlineData("stale-slot",503)] [InlineData("missing-authority",503)]
    public async Task Scheduled_receipt_refuses_unknown_revoked_or_wrong_scope_evidence(string fault, int status)
    {
        var harness = await MorningHarnessAsync(); await using var db = harness.Database();
        var company = new CompanyContext(); company.Set(Company);
        var authority = new ScheduledMorningAuthority
        {
            Owner = fault == "revoked-owner" ? WorkPersonOutcomeV1.Denied : fault == "unknown" ? WorkPersonOutcomeV1.Unavailable : WorkPersonOutcomeV1.Found,
            Record = fault == "revoked-record" ? WorkRecordAccessOutcomeV1.NotReadable : WorkRecordAccessOutcomeV1.Readable
        };
        var service = new WorkMorningSummaryReadV1(db, company, new NoHttpPrincipal(), new MorningPeople(), new MorningRecords(),
            new FixedSchedule(MorningSchedule()), harness.Time, fault == "missing-authority" ? null : authority);
        var digest = Assert.Single(await db.InboxDigests.ToArrayAsync());
        var request = new WorkScheduledMorningReadRequestV1(fault == "foreign-company" ? OtherCompany : Company,
            Reader, fault == "stale-slot" ? digest.SlotUtc.AddDays(-1) : digest.SlotUtc, digest.ScheduleVersion);
        Assert.Equal(status, (await Assert.ThrowsAsync<WorkCollaborationException>(() => service.ReadAsync(request))).Status);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private sealed class ScheduledMorningAuthority : IWorkScheduledReadAuthorityV1
    {
        internal int OwnerReads, RecordReads;
        internal WorkPersonOutcomeV1 Owner = WorkPersonOutcomeV1.Found;
        internal WorkRecordAccessOutcomeV1 Record = WorkRecordAccessOutcomeV1.Readable;
        public Task<WorkPersonOutcomeV1> CheckOwnerAsync(Guid companyId, Guid ownerUserId, CancellationToken token = default)
        { Assert.Equal(Company, companyId); Assert.Equal(Reader, ownerUserId); OwnerReads++; return Task.FromResult(Owner); }
        public Task<WorkRecordAccessOutcomeV1> CheckRecordAsync(Guid companyId, Guid ownerUserId, WorkRecordRefV1 record, CancellationToken token = default)
        { Assert.Equal(Company, companyId); Assert.Equal(Reader, ownerUserId); Assert.Equal(Draft, record.RecordId); RecordReads++; return Task.FromResult(Record); }
    }
    private sealed class NoHttpPrincipal : ICurrentUser
    {
        public bool IsAuthenticated => throw new InvalidOperationException("System work cannot manufacture or read an HTTP principal.");
        public string? UserId => throw new InvalidOperationException("System work cannot manufacture or read an HTTP principal.");
        public IReadOnlySet<Guid> AllowedCompanyIds => throw new InvalidOperationException("System work cannot manufacture or read an HTTP principal.");
        public bool CanAccessCompany(Guid id) => throw new InvalidOperationException("System work cannot manufacture or read an HTTP principal.");
    }
}
