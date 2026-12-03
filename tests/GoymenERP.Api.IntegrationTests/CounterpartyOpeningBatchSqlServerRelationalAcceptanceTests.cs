using System.Net;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, YOL-D54, YOL-D55, YOL-D61, DEC-MIG-001, KIM-D60–D62, KIM-D65) on real SQL. The
/// service is composed over the migrated database with its own DbContext and audit collector; only the actor and the
/// permission answers are the test's (the approve name is registered, never granted to a role: human gate). SENTETIK
/// names and synthetic tax numbers only.
/// </summary>
public sealed class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string MappedTaxNumber = "1234567890";
    private const string LinkedTaxNumber = "9876543217";
    private const string NewTaxNumber = "4567890128";
    private const string StaleTaxNumber = "1111111114";
    private static readonly Guid MappedParty = Guid.Parse("72000000-0000-0000-0000-000000000001");
    private static readonly Guid LinkedParty = Guid.Parse("72000000-0000-0000-0000-000000000002");
    private static readonly Guid StaleParty = Guid.Parse("72000000-0000-0000-0000-000000000003");
    private static readonly Guid MappedAccount = Guid.Parse("72000000-0000-0000-0000-000000000011");
    private static readonly Guid Preparer = Guid.Parse("72000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Approver = Guid.Parse("72000000-0000-0000-0000-0000000000a2");
    private static readonly Guid SecondApprover = Guid.Parse("72000000-0000-0000-0000-0000000000a3");

    /// <summary>
    /// A preview writes nothing and names every refused line; the submitted batch stores its lines but opens no Cari, and
    /// its key replays as a replay; the preparer cannot decide it; a stale version is refused; another approver approves
    /// it at the version and hash they saw and every tax number group is recorded once: a new card with merged roles and
    /// the later address as a delivery address (KIM-D61/D62), the registered card of another company linked to this one,
    /// the existing account mapped with the missing role added (none removed), foreign and identity-free cards opened; the
    /// ERP codes come from the sequence and the old codes stay as unique integration codes (KIM-D60); each source record is
    /// stored once (DEC-MIG-001) and cannot be loaded again in this company, while company B neither sees the batch nor is
    /// blocked by its source records; and the migration's Down refuses (52541) once a batch exists.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_is_previewed_submitted_approved_by_another_person_and_opens_links_and_maps_once()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            var guard = Assert.IsType<SqlOperation>(new AddCounterpartyOpeningBatches().DownOperations[0]).Sql;
            await ExecuteAsync(connection, guard);
            await SeedAsync(connection);
            var file = Csv(
                "MIKRO,M-1,ESKI-001,Company,SENTETIK YENI CARI A.S.,SENTETIK YENI,4567890128,Kadikoy,,,Customer,billing,SENTETIK Cad. 1,,Kadikoy,Istanbul,34000,TR,02120000000,",
                "MIKRO,M-2,,Company,SENTETIK YENI CARI A.S.,,4567890128,,,,Supplier,billing,SENTETIK Depo 2,,Tuzla,Istanbul,,TR,,",
                "MIKRO,M-3,ESKI-003,Company,SENTETIK ESKI MUSTERI A.S.,,1234567890,,,,Supplier,,,,,,,,,",
                "MIKRO,M-4,,Company,SENTETIK GRUP TEDARIKCI LTD,,9876543217,,,,Customer,,,,,,,,,",
                "STOKERP,S-1,ESKI-Y1,Company,SENTETIK YABANCI GMBH,,,,DE,DE123456789,Customer,,,,,,,,,",
                "STOKERP,S-2,,Person,SENTETIK KISI,,,,,,Customer,,,,,,,,,");

            CounterpartyOpeningBatchPreviewV1 preview;
            await using (var scope = Service(factory, Preparer))
                preview = await scope.Service.PreviewAsync("SENTETIK-cariler.csv", file, default);
            Assert.Empty(preview.Issues);
            Assert.Equal((6, 5, 3, 1, 1), (preview.LineCount, preview.GroupCount, preview.CreateCount, preview.LinkCount, preview.MapCount));
            Assert.Contains(preview.Warnings, warning => (warning.LineNumber, warning.Code, warning.PartyCode)
                == (4, CounterpartyOpeningBatchCodesV1.RolesAdded, "CAR-990101"));

            var refused = Csv(
                "MIKRO,R-1,,Company,SENTETIK YER TUTUCU,,1111111111,,,,Customer,,,,,,,,,",
                "MIKRO,R-2,,Company,SENTETIK VERGI DAIRESI,,,Kadikoy,,,Customer,,,,,,,,,",
                "MIKRO,R-3,,Company,SENTETIK TR YABANCI,,,,TR,123,Customer,,,,,,,,,",
                "MIKRO,R-4,,Company,SENTETIK ROL,,,,,,Buyer,,,,,,,,,",
                "MIKRO,R-5,,Company,SENTETIK ADRES,,,,,,Customer,billing,,,,,,,,",
                "MIKRO,R-7,,Person,SENTETIK KISI A,,,,,,Customer,,,,,,,,,",
                "MIKRO,R-7,,Person,SENTETIK KISI B,,,,,,Customer,,,,,,,,,");
            await using (var scope = Service(factory, Preparer))
            {
                var bad = await scope.Service.PreviewAsync("SENTETIK-hatali.csv", refused, default);
                Assert.Equal([
                        (2, "taxId", CounterpartyOpeningBatchCodesV1.TaxIdentityPlaceholder),
                        (3, "taxOffice", CounterpartyOpeningBatchCodesV1.TaxOfficeRequiresTaxIdentity),
                        (4, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.ForeignCountryInvalid),
                        (5, "roles", CounterpartyOpeningBatchCodesV1.RolesInvalid),
                        (6, "addressLine1", CounterpartyOpeningBatchCodesV1.AddressIncomplete),
                        (6, "countryCode", CounterpartyOpeningBatchCodesV1.AddressIncomplete),
                        (8, "sourceId", CounterpartyOpeningBatchCodesV1.Duplicate)],
                    bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal(422, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(() => scope.Service.SubmitAsync(
                    "SENTETIK-hatali.csv", refused, bad.ContentSha256, Metadata(Preparer, "bad"), default))).Status);
                Assert.Equal((400, CounterpartyOpeningBatchCodesV1.HeaderInvalid), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.PreviewAsync("SENTETIK-baslik.csv", Encoding.UTF8.GetBytes("sourceSystem,sourceId,code\nMIKRO,1,X\n"), default))));
            }

            Assert.Equal((0, 0, 3), (await CountAsync(connection, "counterparty.OpeningBatches"),
                await CountAsync(connection, "counterparty.OpeningBatchLines"), await CountAsync(connection, "counterparty.Parties")));

            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                Assert.Equal(CounterpartyOpeningBatchCodesV1.HashMismatch, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.SubmitAsync("SENTETIK-cariler.csv", file, new string('0', 64), Metadata(Preparer, "submit"), default))).Code);
                var first = await scope.Service.SubmitAsync("SENTETIK-cariler.csv", file, preview.ContentSha256, Metadata(Preparer, "submit"), default);
                Assert.Equal((false, null), (first.Replayed, first.OriginalCorrelationId));
                submitted = first.View;
                var replay = await scope.Service.SubmitAsync("SENTETIK-cariler.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "submit") with { CorrelationId = "corr-submit-again" }, default);
                Assert.Equal((true, "corr-submit", submitted.BatchId), (replay.Replayed, replay.OriginalCorrelationId, replay.View.BatchId));
            }

            Assert.Equal((CounterpartyOpeningBatchStatusesV1.Submitted, 1L, 6, 0), (submitted.Status, submitted.Version, submitted.LineCount, submitted.AppliedLines));
            Assert.Equal((6, 3, 0), (await CountAsync(connection, "counterparty.OpeningBatchLines"), await CountAsync(connection, "counterparty.Parties"),
                await CountAsync(connection, "counterparty.PartySourceIdentities")));

            var approve = new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            await using (var scope = Service(factory, Preparer, approves: true))
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.SelfDecision), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Preparer, "self"), default))));
            await using (var scope = Service(factory, Approver, approves: true))
            {
                Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.VersionConflict), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 7 }, Metadata(Approver, "stale"), default))));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.HashMismatch), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve with { ContentSha256 = new string('1', 64) }, Metadata(Approver, "hash"), default))));
            }

            await using (var scope = Service(factory, Approver, approves: true))
            {
                var approved = await scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "approve"), default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, 2L, 6, 6, null, false),
                    (approved.Result.Batch.Status, approved.Result.Batch.Version, approved.Result.AppliedLines, approved.Result.TotalLines,
                        approved.Result.Batch.ApplyFailureCode, approved.Replayed));
                var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "approve") with { CorrelationId = "corr-again" }, default);
                Assert.Equal((true, "corr-approve"), (replay.Replayed, replay.OriginalCorrelationId));
                Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
                var lines = await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default);
                Assert.Equal([
                        (2, CounterpartyOpeningBatchActionsV1.Create), (3, CounterpartyOpeningBatchActionsV1.Create),
                        (4, CounterpartyOpeningBatchActionsV1.Map), (5, CounterpartyOpeningBatchActionsV1.Link),
                        (6, CounterpartyOpeningBatchActionsV1.Create), (7, CounterpartyOpeningBatchActionsV1.Create)],
                    lines.Items.Select(line => (line.LineNumber, line.Action)));
                Assert.All(lines.Items, line => Assert.Equal(CounterpartyOpeningBatchLineStatesV1.Applied, line.State));
                Assert.Equal(lines.Items[0].PartyCode, lines.Items[1].PartyCode);
                Assert.Equal(("CAR-990101", "CAR-990102"), (lines.Items[2].PartyCode, lines.Items[3].PartyCode));
                Assert.All(new[] { lines.Items[0], lines.Items[4], lines.Items[5] }, line => Assert.Matches("^CAR-[0-9]{6}$", line.PartyCode!));
            }

            // One card per tax number group, created in company A with merged roles; the later address is a delivery address.
            Assert.Equal(6, await CountAsync(connection, "counterparty.Parties"));
            Assert.Equal(("Kadikoy", 3), (await ScalarAsync<string>(connection,
                    "SELECT TaxOffice FROM counterparty.Parties WHERE TaxIdentityNumber = @tax", ("@tax", NewTaxNumber)),
                await ScalarAsync<int>(connection, """
                    SELECT a.Roles FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                    WHERE p.TaxIdentityNumber = @tax AND a.CompanyId = @company
                    """, ("@tax", NewTaxNumber), ("@company", TestCompanyIds.CompanyA))));
            Assert.Equal("ESKI-001", await ScalarAsync<string>(connection, """
                SELECT a.ExternalIntegrationCode FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                WHERE p.TaxIdentityNumber = @tax
                """, ("@tax", NewTaxNumber)));
            Assert.Equal(("DE", "DE123456789"), (await ScalarAsync<string>(connection,
                    "SELECT ForeignTaxCountryCode FROM counterparty.Parties WHERE LegalName = N'SENTETIK YABANCI GMBH'"),
                await ScalarAsync<string>(connection, "SELECT ForeignTaxNumber FROM counterparty.Parties WHERE LegalName = N'SENTETIK YABANCI GMBH'")));
            // The mapped account keeps its role and gains the file's (none removed); its old code is now the integration code.
            Assert.Equal((3, "ESKI-003"), (await ScalarAsync<int>(connection, "SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE Id = @id", ("@id", MappedAccount)),
                await ScalarAsync<string>(connection, "SELECT ExternalIntegrationCode FROM counterparty.CompanyPartyAccounts WHERE Id = @id", ("@id", MappedAccount))));
            // The registered card of company B is linked to company A; company B keeps its own account untouched.
            Assert.Equal((1, 1), (await ScalarAsync<int>(connection, "SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE PartyId = @party AND CompanyId = @company",
                    ("@party", LinkedParty), ("@company", TestCompanyIds.CompanyA)),
                await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.CompanyPartyAccounts WHERE PartyId = @party AND CompanyId = @company",
                    ("@party", LinkedParty), ("@company", TestCompanyIds.CompanyB))));
            Assert.Equal(6, await CountAsync(connection, "counterparty.PartySourceIdentities"));
            Assert.True(await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id",
                ("@id", submitted.BatchId.ToString("D"))) >= 2);

            // DEC-MIG-001: the same source record cannot come in again in this company; company B is not blocked by it.
            var again = Csv("MIKRO,M-1,,Company,SENTETIK BASKA,,,,,,Customer,,,,,,,,,");
            await using (var scope = Service(factory, Preparer))
                Assert.Equal([(2, "sourceId", CounterpartyOpeningBatchCodesV1.SourceAlreadyLoaded)],
                    (await scope.Service.PreviewAsync("SENTETIK-tekrar.csv", again, default)).Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            await using (var scope = Service(factory, Approver, approves: true, company: TestCompanyIds.CompanyB))
            {
                Assert.Empty((await scope.Service.PreviewAsync("SENTETIK-tekrar.csv", again, default)).Issues);
                Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
                Assert.Equal((404, CounterpartyOpeningBatchCodesV1.NotFound), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))));
            }

            var refusedDown = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection, guard));
            Assert.Equal(52541, refusedDown.Number);
            Assert.Equal(1, await CountAsync(connection, "counterparty.OpeningBatches"));
        });
    }

    /// <summary>
    /// The approval re-plans the stored lines first: a card linked to this company after the submit makes the approval
    /// 409 stale with the line, and nothing changes; a rejection needs a reason, opens nothing and releases the lines so the
    /// same source records load again; a card the reader cannot read in another company is a line issue, never a link.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_approval_refuses_a_stale_plan_and_a_rejection_releases_the_source_records()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            var file = Csv("MIKRO,T-1,,Company,SENTETIK BAYAT LINK,,1111111114,,,,Supplier,,,,,,,,,",
                "MIKRO,T-2,,Person,SENTETIK BAYAT KISI,,,,,,Customer,,,,,,,,,");

            // A reader without parties.read in company B cannot link its card: the line names it, nothing is linked.
            await using (var scope = Service(factory, Preparer, readsCompanyB: false))
                Assert.Equal([(2, "taxId", CounterpartyOpeningBatchCodesV1.PartyNotVisible)],
                    (await scope.Service.PreviewAsync("SENTETIK-bayat.csv", file, default)).Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));

            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-bayat.csv", file, default);
                Assert.Equal((1, 1, 0), (preview.CreateCount, preview.LinkCount, preview.MapCount));
                submitted = (await scope.Service.SubmitAsync("SENTETIK-bayat.csv", file, preview.ContentSha256, Metadata(Preparer, "stale-submit"), default)).View;
            }

            // Another user links the card to company A after the submit.
            await ExecuteAsync(connection, """
                INSERT INTO counterparty.CompanyPartyAccounts ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                VALUES (NEWID(), @company, @party, 2, NULL, 1, 1, SYSUTCDATETIME(), SYSUTCDATETIME())
                """, ("@company", TestCompanyIds.CompanyA), ("@party", StaleParty));
            var approve = new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var stale = await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "stale-approve"), default));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.Stale), Problem(stale));
                Assert.Equal([2], stale.Issues.Select(issue => issue.LineNumber));
                var unchanged = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Submitted, 1L), (unchanged.Status, unchanged.Version));
                Assert.Equal(0, await CountAsync(connection, "counterparty.PartySourceIdentities"));

                var reject = new DecideCounterpartyOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, " ");
                Assert.Equal(CounterpartyOpeningBatchCodesV1.ReasonRequired, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, reject, Metadata(Approver, "reject-blank"), default))).Code);
                var rejected = await scope.Service.DecideAsync(submitted.BatchId, reject with { Reason = "SENTETIK bayat plan" },
                    Metadata(Approver, "reject"), default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Rejected, 2L, 0), (rejected.Result.Batch.Status, rejected.Result.Batch.Version, rejected.Result.AppliedLines));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.AlreadyDecided), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 2 }, Metadata(Approver, "late"), default))));
            }

            Assert.Equal((3, 2), (await CountAsync(connection, "counterparty.Parties"),
                await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.OpeningBatchLines WHERE Released = 1")));
            // The released source records load again (the card is now mapped, no longer linked).
            await using (var scope = Service(factory, Preparer))
            {
                var corrected = await scope.Service.PreviewAsync("SENTETIK-bayat-duzeltilmis.csv", file, default);
                Assert.Empty(corrected.Issues);
                Assert.Equal((1, 0, 1), (corrected.CreateCount, corrected.LinkCount, corrected.MapCount));
            }
        });
    }

    /// <summary>
    /// YOL-D55/YOL-D61: an approved batch larger than one apply call stays approved and incomplete, its pending lines name
    /// no block, and another approver excludes the rest with a reason (the excluded lines release their source records); a
    /// replayed exclusion records nothing more and a complete batch refuses further exclusions.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_over_one_apply_stays_incomplete_and_an_approver_excludes_the_rest_with_a_reason()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            var groups = CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply + 2;
            var file = Csv([.. Enumerable.Range(1, groups).Select(number => $"MIKRO,B-{number:D4},,Person,SENTETIK KISI {number:D4},,,,,,Customer,,,,,,,,,")]);
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-buyuk.csv", file, default);
                Assert.Empty(preview.Issues);
                submitted = (await scope.Service.SubmitAsync("SENTETIK-buyuk.csv", file, preview.ContentSha256, Metadata(Preparer, "big"), default)).View;
            }

            var approve = new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var first = await scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "big-approve"), default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply, groups),
                    (first.Result.Batch.Status, first.Result.AppliedLines, first.Result.TotalLines));
                Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            }

            await using (var scope = Service(factory, SecondApprover, approves: true))
            {
                var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
                Assert.Equal([groups, groups + 1], pending.Items.Select(line => line.LineNumber));
                Assert.All(pending.Items, line => Assert.Empty(line.Blocks));
                var exclude = new ExcludeCounterpartyOpeningBatchLinesV1(pending.Version, submitted.ContentSha256, [groups + 1], "SENTETIK eski kayit");
                Assert.Equal(CounterpartyOpeningBatchCodesV1.ReasonRequired, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude with { Reason = " " }, Metadata(SecondApprover, "exc-blank"), default))).Code);
                var excluded = await scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude, Metadata(SecondApprover, "exc"), default);
                Assert.Equal((1, false), (excluded.Result.Batch.ExcludedLines, excluded.Replayed));
                var replay = await scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude, Metadata(SecondApprover, "exc") with { CorrelationId = "corr-again" }, default);
                Assert.Equal((true, "corr-exc"), (replay.Replayed, replay.OriginalCorrelationId));

                // The remaining line is applied by the next continuation at the current version.
                var current = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
                var done = await scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = current.Version },
                    Metadata(SecondApprover, "big-continue"), default);
                Assert.Equal((groups - 1, 1), (done.Result.Batch.AppliedLines, done.Result.Batch.ExcludedLines));
                Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.NotIncomplete), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude with { ExpectedVersion = done.Result.Batch.Version, LineNumbers = [2] },
                        Metadata(SecondApprover, "exc-late"), default))));
            }

            Assert.Equal((groups - 1, groups - 1), (await CountAsync(connection, "counterparty.PartySourceIdentities"),
                await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.Parties WHERE LegalName LIKE N'SENTETIK KISI %'")));
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT COUNT(*) FROM counterparty.OpeningBatchLines WHERE Released = 1 AND SourceId = @source", ("@source", $"B-{groups:D4}")));
        });
    }

    private static (int, string) Problem(CounterpartyOpeningBatchException exception) => (exception.Status, exception.Code);

    private static byte[] Csv(params string[] lines) =>
        Encoding.UTF8.GetBytes(string.Join(',', CounterpartyOpeningBatchFormatV1.Columns) + "\n" + string.Concat(lines.Select(line => line + "\n")));

    private static CounterpartyCommandMetadata Metadata(Guid actor, string key, Guid? company = null) =>
        new(company ?? TestCompanyIds.CompanyA, actor.ToString("D"), "corr-" + key, null, "Web", null, null, "opening-" + key);

    /// <summary>
    /// The batch service over the migrated database: the module's own DbContext, company context and audit collector from a
    /// fresh scope; the actor, its companies and its permission answers are the test's.
    /// </summary>
    private static ServiceScope Service(SqlServerRelationalApiFactory factory, Guid actor, bool approves = false,
        bool readsCompanyB = true, Guid? company = null)
    {
        var scope = factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var companyId = company ?? TestCompanyIds.CompanyA;
        var context = Assert.IsType<CompanyContext>(provider.GetRequiredService<ICompanyContext>());
        context.Set(companyId);
        var user = new TestUser(actor.ToString("D"), new HashSet<Guid> { TestCompanyIds.CompanyA, TestCompanyIds.CompanyB });
        var permissions = new TestPermissions(approves, readsCompanyB);
        var service = new CounterpartyOpeningBatchService(provider.GetRequiredService<CounterpartyDbContext>(), context, user,
            permissions, permissions, provider.GetRequiredService<IAuditEventCollector>(), TimeProvider.System);
        return new ServiceScope(scope, service);
    }

    private sealed class ServiceScope(AsyncServiceScope scope, CounterpartyOpeningBatchService service) : IAsyncDisposable
    {
        public CounterpartyOpeningBatchService Service => service;

        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }

    private sealed class TestUser(string actorId, IReadOnlySet<Guid> companies) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actorId;
        public IReadOnlySet<Guid> AllowedCompanyIds => companies;
        public bool CanAccessCompany(Guid companyId) => companies.Contains(companyId);
    }

    /// <summary>parties.create and parties.read company-wide; the approve name only when <c>approves</c>; any other name is a test fault.</summary>
    private sealed class TestPermissions(bool approves, bool readsCompanyB) : IErpAuthorityRevalidationService, IErpAuthorizationService
    {
        private static PermissionScope Granted => new(true, true, new HashSet<string>(StringComparer.Ordinal) { "SENTETIK-OPENING" },
            new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[]
            {
                ErpPermissions.CounterpartyPartiesCreate, ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyOpeningBatchesApprove,
            });
            return Task.FromResult(permission == ErpPermissions.CounterpartyOpeningBatchesApprove && !approves ? PermissionScope.Denied : Granted);
        }

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal([ErpPermissions.CounterpartyPartiesRead], permissions);
            var granted = companyId != TestCompanyIds.CompanyB || readsCompanyB;
            return Task.FromResult(new AuthorizationSnapshot("SENTETIK", new HashSet<Guid> { companyId },
                new Dictionary<string, PermissionScope> { [ErpPermissions.CounterpartyPartiesRead] = granted ? Granted : PermissionScope.Denied }));
        }

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static async Task SeedAsync(SqlConnection connection)
    {
        await ExecuteAsync(connection, """
            INSERT INTO [counterparty].[Parties]
                ([Id], [Code], [Kind], [LegalName], [TradeName], [TaxIdentityNumber], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
            VALUES
                (@Mapped, N'CAR-990101', N'LegalEntity', N'SENTETIK ESKI MUSTERI A.S.', NULL, @MappedTax, 1, 1, @Now, @Now),
                (@Linked, N'CAR-990102', N'LegalEntity', N'SENTETIK GRUP TEDARIKCI LTD', NULL, @LinkedTax, 1, 1, @Now, @Now),
                (@Stale, N'CAR-990103', N'LegalEntity', N'SENTETIK BAYAT LINK', NULL, @StaleTax, 1, 1, @Now, @Now);

            INSERT INTO [counterparty].[CompanyPartyAccounts]
                ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
            VALUES
                (@MappedAccount, @CompanyA, @Mapped, 1, NULL, 1, 1, @Now, @Now),
                (NEWID(), @CompanyB, @Linked, 2, NULL, 1, 1, @Now, @Now),
                (NEWID(), @CompanyB, @Stale, 2, NULL, 1, 1, @Now, @Now);
            """,
            ("@Mapped", MappedParty), ("@Linked", LinkedParty), ("@Stale", StaleParty), ("@MappedAccount", MappedAccount),
            ("@MappedTax", MappedTaxNumber), ("@LinkedTax", LinkedTaxNumber), ("@StaleTax", StaleTaxNumber),
            ("@CompanyA", TestCompanyIds.CompanyA), ("@CompanyB", TestCompanyIds.CompanyB),
            ("@Now", new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)));
    }

    private static Task<int> CountAsync(SqlConnection connection, string table) =>
        ScalarAsync<int>(connection, $"SELECT COUNT(*) FROM {table}");

    private static async Task<T> ScalarAsync<T>(SqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task WithDatabaseAsync(Func<SqlServerRelationalApiFactory, SqlConnection, Task> scenario)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnectionString);
        try
        {
            using var healthClient = factory.CreateClient();
            using var health = await healthClient.GetAsync("/health/live");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await scenario(factory, connection);
        }
        finally
        {
            await factory.DisposeAsync();
            using (var poolKey = new SqlConnection(factory.DatabaseConnectionString)) SqlConnection.ClearPool(poolKey);
            var builder = new SqlConnectionStringBuilder(baseConnectionString) { InitialCatalog = "master" };
            await using var cleanup = new SqlConnection(builder.ConnectionString);
            await cleanup.OpenAsync();
            // Only the factory-generated disposable database name is interpolated.
            await ExecuteAsync(cleanup, $"""
                IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{factory.DatabaseName}];
                END;
                """);
        }
    }
}
