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
public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string MappedTaxNumber = "1234567890";
    private const string LinkedTaxNumber = "9876543217";
    private const string NewTaxNumber = "4567890128";
    private const string StaleTaxNumber = "1111111114";
    private static readonly Guid MappedParty = Guid.Parse("72000000-0000-0000-0000-000000000001");
    private static readonly Guid LinkedParty = Guid.Parse("72000000-0000-0000-0000-000000000002");
    private static readonly Guid StaleParty = Guid.Parse("72000000-0000-0000-0000-000000000003");
    private static readonly Guid MappedAccount = Guid.Parse("72000000-0000-0000-0000-000000000011");
    private static readonly Guid CodeHolderOne = Guid.Parse("72000000-0000-0000-0000-000000000004");
    private static readonly Guid CodeHolderTwo = Guid.Parse("72000000-0000-0000-0000-000000000005");
    private static readonly Guid CodeHolderOneAccount = Guid.Parse("72000000-0000-0000-0000-000000000014");
    private static readonly Guid CodeHolderTwoAccount = Guid.Parse("72000000-0000-0000-0000-000000000015");
    private static readonly Guid Preparer = Guid.Parse("72000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Approver = Guid.Parse("72000000-0000-0000-0000-0000000000a2");
    private static readonly Guid SecondApprover = Guid.Parse("72000000-0000-0000-0000-0000000000a3");

    /// <summary>
    /// A preview writes nothing and names every refused line; the submitted batch stores its lines but opens no Cari, and
    /// its key replays as a replay; the preparer cannot decide it; a stale version is refused; another approver approves
    /// it at the version and hash they saw and every tax number group is recorded once: a new card with merged roles and
    /// the later address as a delivery address (KIM-D61/D62), the registered card of another company linked to this one,
    /// the existing account mapped with the missing role added (none removed), a foreign card with its number and a foreign
    /// person with the country alone opened (KIM-D77); the
    /// ERP codes come from the sequence and the old codes stay as unique integration codes (KIM-D60); each source record is
    /// stored once (DEC-MIG-001) and cannot be loaded again in this company, while company B neither sees the batch nor is
    /// blocked by its source records; and the migrations' Down refuse (52541 once a batch exists, 52542 while a country
    /// stands without its number).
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
                "STOKERP,S-2,,Person,SENTETIK KISI,,,,us,,Customer,,,,,,,,,");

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
                "MIKRO,R-7,,Person,SENTETIK KISI B,,,,,,Customer,,,,,,,,,",
                "MIKRO,R-8,,Company,SENTETIK IKI KIMLIK,,4567890128,,DE,DE1,Customer,,,,,,,,,",
                // KIM-D114: Service is not a role any more, alone or beside a direction role.
                "MIKRO,R-9,,Company,SENTETIK HIZMET,,,,,,Service,,,,,,,,,",
                "MIKRO,R-10,,Company,SENTETIK HIZMET TEDARIKCI,,,,,,Supplier|Service,,,,,,,,,",
                // The source system column holds ASCII only: a Turkish letter is refused, never stored as another letter.
                "MİKRO,R-11,,Company,SENTETIK KAYNAK ADI,,,,,,Customer,,,,,,,,,");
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
                        (8, "sourceId", CounterpartyOpeningBatchCodesV1.Duplicate),
                        // KIM-D79: a VKN/TCKN and a foreign identity on one line are refused.
                        (9, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.TaxIdentityKindConflict),
                        (10, "roles", CounterpartyOpeningBatchCodesV1.RolesInvalid),
                        (11, "roles", CounterpartyOpeningBatchCodesV1.RolesInvalid),
                        (12, "sourceSystem", CounterpartyOpeningBatchCodesV1.SourceSystemNotAscii)],
                    bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal(422, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(() => scope.Service.SubmitAsync(
                    "SENTETIK-hatali.csv", refused, bad.ContentSha256, Metadata(Preparer, "bad"), default))).Status);
                Assert.Equal((400, CounterpartyOpeningBatchCodesV1.HeaderInvalid), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.PreviewAsync("SENTETIK-baslik.csv", Encoding.UTF8.GetBytes("sourceSystem,sourceId,code\nMIKRO,1,X\n"), default))));
            }

            // KIM-D65: the same country and foreign number twice is a warning, never a refusal. KIM-D77: the country alone
            // is accepted and warns about nothing (twice here); a number without a country is refused. KIM-D81: a placeholder
            // number counts as blank and warns.
            var foreign = Csv(
                "STOKERP,W-1,,Company,SENTETIK ALMAN BIR,,,,DE,DE999,Customer,,,,,,,,,",
                "STOKERP,W-2,,Company,SENTETIK ALMAN IKI,,,,DE,de999,Customer,,,,,,,,,",
                "STOKERP,W-3,,Company,SENTETIK INGILIZ BIR,,,,GB,1111111111,Customer,,,,,,,,,",
                "STOKERP,W-4,,Company,SENTETIK INGILIZ IKI,,,,gb,,Customer,,,,,,,,,",
                "STOKERP,W-5,,Company,SENTETIK INGILIZ UC,,,,GB,,Customer,,,,,,,,,",
                "STOKERP,W-6,,Company,SENTETIK ULKESIZ,,,,,GB123,Customer,,,,,,,,,");
            await using (var scope = Service(factory, Preparer))
            {
                var duplicates = await scope.Service.PreviewAsync("SENTETIK-yabanci.csv", foreign, default);
                Assert.Equal([(7, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.ForeignIdentityIncomplete)],
                    duplicates.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal(5, duplicates.GroupCount);
                Assert.Equal([(4, "foreignTaxNumber", (string?)null)], duplicates.Warnings
                    .Where(warning => warning.Code == CounterpartyOpeningBatchCodesV1.ForeignTaxNumberPlaceholderIgnored)
                    .Select(warning => (warning.LineNumber, warning.Field, warning.PartyCode)));
                Assert.Equal([(3, "foreignTaxNumber", (string?)null)], duplicates.Warnings
                    .Where(warning => warning.Code == CounterpartyOpeningBatchCodesV1.ForeignIdentityDuplicate)
                    .Select(warning => (warning.LineNumber, warning.Field, warning.PartyCode)));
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
            // KIM-D77: the foreign person came with the country alone; the line and the card keep the number empty.
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT COUNT(*) FROM counterparty.Parties WHERE LegalName = N'SENTETIK KISI' AND ForeignTaxCountryCode = 'US' AND ForeignTaxNumber IS NULL"));
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT COUNT(*) FROM counterparty.OpeningBatchLines WHERE SourceId = N'S-2' AND ForeignTaxCountryCode = 'US' AND ForeignTaxNumber IS NULL"));
            // The mapped account keeps its role and gains the file's (none removed); its old code came on a Supplier line, so it
            // is now the Mikro purchase code and the sales code stays blank (KIM-D92).
            Assert.Equal((3, "ESKI-003", 0), (await ScalarAsync<int>(connection, "SELECT Roles FROM counterparty.CompanyPartyAccounts WHERE Id = @id", ("@id", MappedAccount)),
                await ScalarAsync<string>(connection, "SELECT ExternalPurchaseIntegrationCode FROM counterparty.CompanyPartyAccounts WHERE Id = @id", ("@id", MappedAccount)),
                await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.CompanyPartyAccounts WHERE Id = @id AND ExternalIntegrationCode IS NOT NULL", ("@id", MappedAccount))));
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
            // KIM-D77: the lone country cannot go back under the pair rule either (52542).
            var relaxGuard = Assert.IsType<SqlOperation>(new AllowForeignTaxCountryWithoutNumber().DownOperations[0]).Sql;
            Assert.Equal(52542, (await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection, relaxGuard))).Number);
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
    /// YOL-D55/YOL-D61: an approved batch larger than one apply call stays approved and incomplete and its pending lines name
    /// no block, so none of them is excluded (a pending line nothing blocks waits for the next continuation). Once another
    /// card of the company takes two lines' integration codes, those lines name the code and the card that holds it. An
    /// exclusion that starts while a group of the batch is being applied (its serializable transaction holds the batch row)
    /// waits for it and then reads that line as applied, releasing nothing; another approver then excludes the other blocked
    /// line with a reason (it releases its source record) and the remaining line is applied at once. A replayed exclusion
    /// records nothing more and a complete batch refuses further exclusions.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_over_one_apply_stays_incomplete_and_an_approver_excludes_the_rest_with_a_reason()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            var groups = CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply + 3;
            // The last three lines stay pending; the first two of them carry integration codes.
            var file = Csv([.. Enumerable.Range(1, groups).Select(number =>
                $"MIKRO,B-{number:D4},{(number > groups - 3 && number < groups ? $"M-{number:D4}" : "")},Person,SENTETIK KISI {number:D4},,,,,,Customer,,,,,,,,,")]);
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

            int[] pendingLines = [groups - 1, groups, groups + 1];
            await using (var scope = Service(factory, SecondApprover, approves: true))
            {
                var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
                Assert.Equal(pendingLines, pending.Items.Select(line => line.LineNumber));
                Assert.All(pending.Items, line => Assert.Empty(line.Blocks));
                var unblocked = await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(submitted.BatchId,
                    new ExcludeCounterpartyOpeningBatchLinesV1(pending.Version, submitted.ContentSha256, [groups], "SENTETIK eski kayit"),
                    Metadata(SecondApprover, "exc-unblocked"), default));
                Assert.Equal((422, CounterpartyOpeningBatchCodesV1.LinesInvalid), Problem(unblocked));
                Assert.Equal([(groups, "lineNumbers", CounterpartyOpeningBatchCodesV1.LineNotBlocked)],
                    unblocked.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            }

            // Meanwhile two other cards of company A take the codes of the first two pending lines.
            await ExecuteAsync(connection, """
                INSERT INTO [counterparty].[Parties]
                    ([Id], [Code], [Kind], [LegalName], [TradeName], [TaxIdentityNumber], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                VALUES
                    (@One, N'CAR-990201', N'LegalEntity', N'SENTETIK KOD SAHIBI BIR', NULL, NULL, 1, 1, @Now, @Now),
                    (@Two, N'CAR-990202', N'LegalEntity', N'SENTETIK KOD SAHIBI IKI', NULL, NULL, 1, 1, @Now, @Now);
                INSERT INTO [counterparty].[CompanyPartyAccounts]
                    ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                VALUES
                    (@OneAccount, @CompanyA, @One, 1, @OneCode, 1, 1, @Now, @Now),
                    (@TwoAccount, @CompanyA, @Two, 1, @TwoCode, 1, 1, @Now, @Now);
                """,
                ("@One", CodeHolderOne), ("@Two", CodeHolderTwo), ("@OneAccount", CodeHolderOneAccount), ("@TwoAccount", CodeHolderTwoAccount),
                ("@OneCode", $"M-{groups - 2:D4}"), ("@TwoCode", $"M-{groups - 1:D4}"), ("@CompanyA", TestCompanyIds.CompanyA),
                ("@Now", new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero)));

            await using (var scope = Service(factory, SecondApprover, approves: true))
            {
                var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
                Assert.Equal(pendingLines, pending.Items.Select(line => line.LineNumber));
                Assert.Equal([
                        [("integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeTaken, (Guid?)CodeHolderOne, "CAR-990201")],
                        [("integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeTaken, (Guid?)CodeHolderTwo, "CAR-990202")],
                        []],
                    pending.Items.Select(line => line.Blocks.Select(block => (block.Field, block.Code, block.ConflictPartyId, block.ConflictPartyCode)).ToArray()));
            }

            // A group of the batch is being applied: its serializable transaction holds the batch row and maps the first pending
            // line's source record. The exclusion of that line waits for it, then reads the line as applied.
            await using (var applying = new SqlConnection(factory.DatabaseConnectionString))
            {
                await applying.OpenAsync();
                await using var group = (SqlTransaction)await applying.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                await using (var hold = new SqlCommand("""
                    SELECT [Version] FROM [counterparty].[OpeningBatches] WITH (HOLDLOCK) WHERE [Id] = @Batch;
                    INSERT INTO [counterparty].[PartySourceIdentities]
                        ([CompanyId], [SourceSystem], [SourceId], [PartyId], [CompanyPartyAccountId], [BatchId], [LineNumber], [IntegrationCode],
                         [RecordedBy], [RecordedAtUtc], [CorrelationId])
                    VALUES (@CompanyA, 'MIKRO', @Source, @One, @OneAccount, @Batch, @Line, NULL, N'synthetic-apply', SYSDATETIMEOFFSET(), N'corr-race-apply');
                    """, applying, group))
                {
                    foreach (var (name, value) in new (string, object)[]
                             {
                                 ("@Batch", submitted.BatchId), ("@CompanyA", TestCompanyIds.CompanyA), ("@Source", $"B-{groups - 2:D4}"),
                                 ("@One", CodeHolderOne), ("@OneAccount", CodeHolderOneAccount), ("@Line", groups - 1),
                             })
                        hold.Parameters.AddWithValue(name, value);
                    await hold.ExecuteNonQueryAsync();
                }

                int holderSession;
                await using (var session = new SqlCommand("SELECT @@SPID", applying, group))
                    holderSession = Convert.ToInt32(await session.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
                var version = await ScalarAsync<long>(connection, "SELECT [Version] FROM [counterparty].[OpeningBatches] WHERE [Id] = @Batch",
                    ("@Batch", submitted.BatchId));
                var racing = Task.Run(async () =>
                {
                    await using var scope = Service(factory, SecondApprover, approves: true);
                    return await scope.Service.ExcludeLinesAsync(submitted.BatchId, new ExcludeCounterpartyOpeningBatchLinesV1(version,
                        submitted.ContentSha256, [groups - 1], "SENTETIK kod baska caride"), Metadata(SecondApprover, "exc-race"), default);
                });
                for (var attempt = 0; ; attempt++)
                {
                    Assert.False(racing.IsCompleted, "The exclusion finished without waiting for the group's lock.");
                    Assert.True(attempt < 1200, "The exclusion never waited for the group's lock.");
                    if (await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @Holder",
                            ("@Holder", holderSession)) > 0)
                        break;
                    await Task.Delay(25);
                }

                await group.CommitAsync();
                var raced = await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(() => racing);
                Assert.Equal((422, CounterpartyOpeningBatchCodesV1.LinesInvalid), Problem(raced));
                Assert.Equal([(groups - 1, "lineNumbers", CounterpartyOpeningBatchCodesV1.LineNotPending)],
                    raced.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal((0, version), (
                    await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.OpeningBatchLines WHERE BatchId = @Batch AND Released = 1",
                        ("@Batch", submitted.BatchId)),
                    await ScalarAsync<long>(connection, "SELECT [Version] FROM [counterparty].[OpeningBatches] WHERE [Id] = @Batch",
                        ("@Batch", submitted.BatchId))));
            }

            await using (var scope = Service(factory, SecondApprover, approves: true))
            {
                var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
                Assert.Equal([groups, groups + 1], pending.Items.Select(line => line.LineNumber));
                var exclude = new ExcludeCounterpartyOpeningBatchLinesV1(pending.Version, submitted.ContentSha256, [groups], "SENTETIK eski kayit");
                Assert.Equal(CounterpartyOpeningBatchCodesV1.ReasonRequired, (await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude with { Reason = " " }, Metadata(SecondApprover, "exc-blank"), default))).Code);
                var excluded = await scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude, Metadata(SecondApprover, "exc"), default);
                // The remaining line is applied at once: the batch is complete.
                Assert.Equal((1, groups - 1, false), (excluded.Result.Batch.ExcludedLines, excluded.Result.Batch.AppliedLines, excluded.Replayed));
                var replay = await scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude, Metadata(SecondApprover, "exc") with { CorrelationId = "corr-again" }, default);
                Assert.Equal((true, "corr-exc"), (replay.Replayed, replay.OriginalCorrelationId));

                // A continuation at the current version finds nothing left to apply.
                var current = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
                var done = await scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = current.Version },
                    Metadata(SecondApprover, "big-continue"), default);
                Assert.Equal((groups - 1, 1), (done.Result.Batch.AppliedLines, done.Result.Batch.ExcludedLines));
                Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.NotIncomplete), Problem(await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude with { ExpectedVersion = done.Result.Batch.Version, LineNumbers = [2] },
                        Metadata(SecondApprover, "exc-late"), default))));
            }

            // The raced line is the group's (mapped to the code holder); the excluded line released its source record.
            Assert.Equal((groups - 1, groups - 2), (await CountAsync(connection, "counterparty.PartySourceIdentities"),
                await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM counterparty.Parties WHERE LegalName LIKE N'SENTETIK KISI %'")));
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT COUNT(*) FROM counterparty.OpeningBatchLines WHERE Released = 1 AND SourceId = @source", ("@source", $"B-{groups - 1:D4}")));
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'counterparty.opening-batch.lines-excluded.v1'",
                ("@id", submitted.BatchId.ToString("D"))));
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
