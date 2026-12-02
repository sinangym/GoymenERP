using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingFiscalEffectiveVoucherLinesV1Tests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Exact_retained_revision_composes_only_net_debit_and_never_rewrites_original_tax_payable_or_rows(bool tiny)
    {
        var f = new Fixture(tiny); await using var db = f.Db;
        await db.FiscalClassificationRevisions.AddAsync(f.Stored()); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var result = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, f.Voucher, f.Lines, default);
        Assert.Equal(f.Net, result.Lines.Where(x => x.MappingKey == "inventory").Sum(x => x.Amount));
        Assert.Equal(f.Tax, Assert.Single(result.Lines, x => x.MappingKey == "vat-input").Amount);
        Assert.Equal(f.Net + f.Tax, Assert.Single(result.Lines, x => x.MappingKey == "payable").Amount);
        Assert.All(result.Lines, line => Assert.True(line.Amount > 0));
        Assert.Equal(0m, result.Lines.Sum(x => x.Side == 1 ? x.Amount : -x.Amount));
        Assert.Equal(Enumerable.Range(1, result.Lines.Count), result.Lines.Select(x => x.LineNumber));
        Assert.Equal(f.OriginalAccount, f.Lines[0].AccountId); Assert.Equal(f.Net, f.Lines[0].Amount);
        Assert.Single(result.Snapshots); Assert.False(db.ChangeTracker.HasChanges());
        Assert.Empty(await db.Journals.ToArrayAsync());
    }

    [Fact]
    public async Task Multiple_source_lines_compose_exact_pointer_versions_and_ignore_a_later_unconsumed_revision()
    {
        var f = new Fixture(false); await using var db = f.Db;
        var secondId = Guid.NewGuid(); var first = f.Record;
        var secondSource = first.Source with { SourceLineId = secondId, SourceLineNumber = 2,
            QuantityProof = first.Source.QuantityProof! with { SourceLineId = secondId },
            PostingState = first.Source.PostingState! with { VoucherVersion = 2 } };
        var second = first with { Source = secondSource, Shares = [new("production-input", 100m)],
            EffectiveNet = first.EffectiveNet! with { VoucherVersionBefore = 2, SourceLineNumber = 2, SourceNet = 50m,
                Lines = [new(f.OtherAccount, 50m)] } };
        var later = first with { Version = 2, Source = first.Source with
            { PostingState = first.Source.PostingState! with { VoucherVersion = 2 } }, Shares = [new("production-input", 100m)],
            EffectiveNet = first.EffectiveNet! with { VoucherVersionBefore = 2, Lines = [new(f.OriginalAccount, 100m)] } };
        db.FiscalClassificationRevisions.AddRange(f.Stored(first), f.Stored(second), f.Stored(later));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        f.Voucher.Version = 3;
        f.Voucher.FiscalClassificationVersionsJson = JsonSerializer.Serialize(new Dictionary<Guid, long>
            { [first.Source.SourceLineId] = 1, [secondId] = 1 });
        f.Lines[2].Amount += 50m;
        var originals = f.Lines.Append(new AccountingSourceDocumentVoucherDraftLineRow
        { CompanyId = f.Voucher.CompanyId, DraftId = f.Voucher.Id, LineNumber = 4, MappingKey = "inventory", Side = 1,
            AccountId = f.OriginalAccount, Amount = 50m, SourceLineNumber = 2 }).ToArray();
        var result = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, f.Voucher, originals, default);
        Assert.Equal(new[] { 1m, 99m }, result.Lines.Where(x => x.MappingKey == "inventory" && x.SourceLineNumber == 1).Select(x => x.Amount));
        Assert.Equal(50m, Assert.Single(result.Lines, x => x.MappingKey == "inventory" && x.SourceLineNumber == 2).Amount);
        Assert.Equal(170m, Assert.Single(result.Lines, x => x.MappingKey == "payable").Amount);
        Assert.Equal(20m, Assert.Single(result.Lines, x => x.MappingKey == "vat-input").Amount);
        Assert.Equal(2, result.Snapshots.Count); Assert.Equal(100m, originals[0].Amount);
    }

    [Theory]
    [InlineData("missing-revision")] [InlineData("foreign-company")] [InlineData("wrong-voucher")]
    [InlineData("wrong-mapping")] [InlineData("wrong-line")] [InlineData("net-change")] [InlineData("unadvanced-cas")]
    public async Task Effective_view_refuses_missing_foreign_or_unbound_snapshot_without_falling_back_to_original_net(string fault)
    {
        var f = new Fixture(false); await using var db = f.Db;
        var record = f.Record;
        record = fault switch
        {
            "wrong-voucher" => record with { EffectiveNet = record.EffectiveNet! with { VoucherId = Guid.NewGuid() } },
            "wrong-mapping" => record with { EffectiveNet = record.EffectiveNet! with { MappingVersion = 2 } },
            "wrong-line" => record with { Source = record.Source with { SourceLineNumber = 2 }, EffectiveNet = record.EffectiveNet! with { SourceLineNumber = 2 } },
            "net-change" => record with { EffectiveNet = record.EffectiveNet! with { SourceNet = 110m, Lines = [new(f.OtherAccount, 110m)] } },
            _ => record,
        };
        if (fault == "wrong-voucher")
        {
            Assert.Throws<AccountingStoreException>(() => AccountingFiscalClassificationSharesStoreV1.Restore(f.Stored(record)));
            return;
        }
        if (fault != "missing-revision")
        {
            if (fault == "foreign-company")
            {
                var foreign = new CompanyContext(); foreign.Set(Guid.NewGuid());
                await using var foreignDb = f.Open(foreign);
                record = record with { Source = record.Source with { CompanyId = foreign.CompanyId,
                    PostingState = record.Source.PostingState! with { CompanyId = foreign.CompanyId } } };
                foreignDb.FiscalClassificationRevisions.Add(f.Stored(record));
                await foreignDb.SaveChangesAsync(); foreignDb.ChangeTracker.Clear();
                Assert.NotNull(await foreignDb.FiscalClassificationRevisions.SingleOrDefaultAsync());
                await Assert.ThrowsAsync<AccountingStoreException>(() => AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db,
                    f.Voucher, f.Lines, default));
                return;
            }
            var stored = f.Stored(record);
            db.FiscalClassificationRevisions.Add(stored); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        }
        if (fault == "unadvanced-cas") f.Voucher.Version = 1;
        await Assert.ThrowsAsync<AccountingStoreException>(() => AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, f.Voucher, f.Lines, default));
    }

    [Theory]
    [InlineData("{}", true)] [InlineData(null, true)]
    [InlineData("{\"00000000-0000-0000-0000-000000000000\":1}", false)]
    [InlineData("{\"e1410000-0000-4000-8000-000000000001\":1,\"e1410000-0000-4000-8000-000000000001\":2}", false)]
    [InlineData("{\"e1410000-0000-4000-8000-000000000001\":-1}", false)]
    public void Native_pointer_reader_preserves_legacy_absence_but_refuses_ambiguous_or_invalid_revisions(string? json, bool valid)
    {
        if (valid) Assert.Empty(AccountingFiscalEffectiveVoucherLinesV1.ReadVersions(json));
        else Assert.Throws<AccountingStoreException>(() => AccountingFiscalEffectiveVoucherLinesV1.ReadVersions(json));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Native_header_guard_allows_only_unposted_pointer_and_CAS_revision_not_source_amount_or_posted_rewrites(bool posted)
    {
        var f = new Fixture(false); await using var db = f.Db;
        f.Voucher.FiscalClassificationVersionsJson = null; f.Voucher.Version = 1;
        if (posted)
        {
            f.Voucher.Status = 2; f.Voucher.JournalId = f.Voucher.Id; f.Voucher.PeriodId = Guid.NewGuid();
            f.Voucher.ApprovedBy = Guid.NewGuid(); f.Voucher.ApprovedAtUtc = DateTimeOffset.UtcNow;
        }
        db.SourceDocumentVoucherDrafts.Add(f.Voucher); await db.SaveChangesAsync();
        f.Voucher.Version = 2; f.Voucher.FiscalClassificationVersionsJson = JsonSerializer.Serialize(new Dictionary<Guid, long> { [f.Record.Source.SourceLineId] = 1 });
        if (posted) await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        else
        {
            await db.SaveChangesAsync();
            f.Voucher.Version = 3; f.Voucher.FunctionalNet += 1;
            f.Voucher.FiscalClassificationVersionsJson = JsonSerializer.Serialize(new Dictionary<Guid, long> { [f.Record.Source.SourceLineId] = 2 });
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public void Optional_voucher_version_and_effective_snapshot_leave_legacy_canonical_payload_and_hash_unchanged()
    {
        var f = new Fixture(false);
        try
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var request = new RecordAccountingFiscalClassificationSharesV1(f.Record.Source.SourceId, f.Record.Source.SourceLineId,
                "6", 1, 0, f.Record.Shares);
            var legacyRequest = new { request.SourceId, request.SourceLineId, request.ExpectedSourceVersion,
                request.ExpectedAdmissionVersion, request.ExpectedClassificationVersion, request.Shares };
            var nativeJson = JsonSerializer.Serialize(request, options);
            var legacyJson = JsonSerializer.Serialize(legacyRequest, options);
            Assert.Equal(legacyJson, nativeJson);
            Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(legacyJson)), SHA256.HashData(Encoding.UTF8.GetBytes(nativeJson)));
            var waiting = f.Record with { Source = f.Record.Source with
                { SourceLineNumber = null, SourceInvoiceNumber = null, PostingState = f.Record.Source.PostingState! with
                    { State = "AdmissionWaiting", VoucherId = null, VoucherVersion = null } }, EffectiveNet = null };
            var legacyRevision = new { waiting.Source, waiting.Version, waiting.Shares, waiting.RecordedBy,
                waiting.RecordedAtUtc, waiting.OriginalCorrelationId };
            Assert.Equal(JsonSerializer.Serialize(legacyRevision, options), JsonSerializer.Serialize(waiting, options));
            Assert.DoesNotContain("sourceLineNumber", JsonSerializer.Serialize(waiting, options), StringComparison.Ordinal);
            Assert.DoesNotContain("sourceInvoiceNumber", JsonSerializer.Serialize(waiting, options), StringComparison.Ordinal);
        }
        finally { f.Db.Dispose(); }
    }

    private sealed class Fixture
    {
        private readonly InMemoryDatabaseRoot root = new();
        private readonly string database = "SENTETIK-effective-fiscal-" + Guid.NewGuid();
        public CompanyContext Company { get; } = new();
        public AccountingDbContext Db { get; }
        public Guid OriginalAccount { get; } = Guid.NewGuid();
        public Guid OtherAccount { get; } = Guid.NewGuid();
        public decimal Net { get; }
        public decimal Tax { get; }
        public AccountingSourceDocumentVoucherDraftRow Voucher { get; }
        public AccountingSourceDocumentVoucherDraftLineRow[] Lines { get; }
        public AccountingFiscalClassificationRevisionV1 Record { get; }
        public Fixture(bool tiny)
        {
            Company.Set(Guid.NewGuid()); Net = tiny ? .01m : 100m; Tax = tiny ? .01m : 20m;
            Db = Open(Company);
            var lineId = Guid.NewGuid(); var document = Guid.NewGuid(); var invoice = Guid.NewGuid(); var voucherId = Guid.NewGuid();
            var proof = new AccountingSourceDocumentQuantityProofV1(lineId, Guid.NewGuid(), Guid.NewGuid(), 100m, Guid.NewGuid(), 1, 3);
            var state = new AccountingFiscalClassificationPostingStateV1(Company.CompanyId, invoice, 5, document, 1, "AwaitingPosting", voucherId, 1, null);
            var source = new AccountingFiscalClassificationSourceV1(Company.CompanyId, invoice, lineId, "6", proof.UnitId,
                proof.UnitProfileId, 1, 3, 100m, new(2026, 11, 28), "goods", "production-input", document, 5, state, proof, 1, "SENTETIK-FAT-1");
            var currency = Guid.NewGuid();
            var amounts = AccountingFiscalQuantityAllocationV1.Allocate(Net, currency, 2, 100m, [1m, 99m]);
            var snapshot = new AccountingFiscalEffectiveNetSnapshotV1(voucherId, 1, 1, 1, Net, currency, Guid.NewGuid(), 1, 2,
                amounts.Where(x => x > 0).Select(x => new AccountingFiscalEffectiveNetLineV1(OtherAccount, x)).ToArray());
            Record = new(source, 1, [new("production-input", 1m), new("resale", 99m)], "SENTETIK-classifier",
                DateTimeOffset.Parse("2026-11-28T08:00:00Z"), "SENTETIK-correlation", snapshot);
            Voucher = new() { CompanyId = Company.CompanyId, Id = voucherId, SourceDocumentId = document, InvoiceId = invoice,
                FinalizedVersion = 5, DocumentKind = "purchase-invoice", Status = 1, Version = 2, MappingVersion = 1,
                FiscalClassificationVersionsJson = JsonSerializer.Serialize(new Dictionary<Guid, long> { [lineId] = 1 }) };
            Lines = [Line(1, "inventory", 1, Net, 1), Line(2, "vat-input", 1, Tax, null), Line(3, "payable", 2, Net + Tax, null)];
        }
        public AccountingDbContext Open(ICompanyContext company) => new(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseInMemoryDatabase(database, root).Options, company);
        private AccountingSourceDocumentVoucherDraftLineRow Line(int no, string key, int side, decimal amount, int? sourceLine) => new()
        { CompanyId = Company.CompanyId, DraftId = Voucher.Id, LineNumber = no, MappingKey = key, Side = side,
            AccountId = OriginalAccount, Amount = amount, SourceLineNumber = sourceLine };
        public AccountingFiscalClassificationRevisionRow Stored(AccountingFiscalClassificationRevisionV1? record = null)
        {
            var value = record ?? Record; var json = JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return new() { CompanyId = value.Source.CompanyId, SourceDocumentId = value.Source.SourceDocumentId!.Value,
                SourceLineId = value.Source.SourceLineId, Version = value.Version, RecordJson = json,
                RecordHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant() };
        }
    }
}
