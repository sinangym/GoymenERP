using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KLN-D119 / KIM-D128 over HTTP on real SQL: an order line of 40 pieces is allocated, instructed, loaded, shipped, put on a
/// dispatch note and invoiced through the real endpoints and owners. The scale reads 495 kg: stock leaves in both quantities, the
/// note carries both, the invoice bills the 40 ordered pieces and is finalized. The order, the opening label, the credit limit and
/// the official document are SENTETIK inputs; the vehicle's own weighbridge record and an excess that free stock does not cover
/// are not part of this test.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    // The company's piece profile is effective from 2026-11-21 (SAT-D434).
    private static readonly DateOnly PieceOrderDay = new(2026, 12, 15);
    private static readonly DateTimeOffset PieceOrderTime = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    // Tube: the label's last 40 pieces, booked with 500 kg.
    [SqlServerFact]
    public Task A_tube_order_in_pieces_ships_the_weighed_kilograms_and_is_invoiced_in_pieces() =>
        ShipAndInvoicePieceOrder("BORU", 500m, 40, "500", 5m, 0, "495", "0");

    // Flat bar: 40 of 100 pieces booked with 1.237,5 kg.
    [SqlServerFact]
    public Task A_flat_bar_order_in_pieces_ships_the_weighed_kilograms_and_is_invoiced_in_pieces() =>
        ShipAndInvoicePieceOrder("LAMA", 1237.5m, 100, "495", 742.5m, 60, "497", "2");

    private static async Task ShipAndInvoicePieceOrder(string shape, decimal bookKg, int bookPieces,
        string allocatedKg, decimal remainingKg, int remainingPieces, string scaleKg, string differenceKg)
    {
        var official = new SyntheticOfficialInvoices();
        await using var run = await Run.StartAsync(configure: services =>
        {
            services.RemoveAll<ISalesOfficialInvoiceReadPortV1>();
            services.AddSingleton<ISalesOfficialInvoiceReadPortV1>(official);
        });
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        var order = await CreatePieceOrder(run, party, account, shape);
        var orderLine = Assert.Single(order.Lines).Id;
        await SetPieceOrderLimit(run, order);
        var label = await SeedPieceOrderLabel(run, shape, bookKg, bookPieces);
        var worker = await run.GrantAsync(TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryPhysicalAllocationWrite, ErpPermissions.CounterpartyPartiesRead,
            LogisticsPermissionManifestV1.InstructionsCreate, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.LoadsRecord, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.DispatchNotesCreate, LogisticsPermissionManifestV1.WeighingDifferencesRecord,
            SalesPermissionManifestV1.InvoicesWrite,
            SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.InvoicesFinalize,
            SalesPermissionManifestV1.OrdersPriceRead);
        var checker = await run.GrantAsync(TestUsers.GroupAdmin, CompanyA, LogisticsPermissionManifestV1.DispatchNotesApprove,
            LogisticsPermissionManifestV1.InstructionsRead, SalesPermissionManifestV1.InvoicesApprove,
            SalesPermissionManifestV1.InvoicesMatch, SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead);
        using var client = run.Client(worker, CompanyA);
        using var approver = run.Client(checker, CompanyA);

        var allocation = Guid.NewGuid();
        await PostPieceStep(client, "/api/v1/inventory/physical-allocations", $"{shape}-allocate",
            new CreateInventoryPhysicalAllocationRequestV1(allocation, order.Id, orderLine, label, "1", allocatedKg, "SENTETIK adet tahsisi",
                null, PieceCount: 40));

        var line = Guid.NewGuid();
        var created = await PostPieceStep(client, LogisticsEndpoints.InstructionsPath, $"{shape}-instruct",
            new CreateLoadingInstructionRequest(party, account, PieceOrderDay,
                [new(line, order.Id, orderLine, SettingsUnitIdentitiesV1.Piece, "40")]));
        var instruction = PieceInstruction(created).GetProperty("id").GetGuid();
        var path = $"{LogisticsEndpoints.InstructionsPath}/{instruction:D}";
        var issued = await PostPieceStep(client, $"{path}/issue", $"{shape}-issue", new IssueLoadingInstructionRequest(PieceVersion(created)));
        var loaded = await PostPieceStep(client, $"{path}/lines/{line:D}/loads", $"{shape}-load",
            new RecordLoadRequest(PieceVersion(issued), Guid.NewGuid(), "40", "Measured", QuantityKg: "495"));

        var shipment = Guid.NewGuid();
        var labelVersion = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", label)))
            .ToString(CultureInfo.InvariantCulture);
        var shipped = await PostPieceStep(client, $"{path}/lines/{line:D}/shipments", $"{shape}-ship",
            new RecordShipmentRequest(PieceVersion(loaded), shipment, allocation, "1", labelVersion, Guid.NewGuid(), "40",
                PieceOrderTime.AddMinutes(10), QuantityKg: "495"));

        // Stock: 495 kg and 40 pieces left the label in one movement, and the allocation is used up.
        Assert.Equal((remainingKg, remainingPieces), (
            await run.ScalarAsync<decimal>("SELECT ISNULL(SUM(QuantityKg),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", label)),
            await run.ScalarAsync<int>("SELECT ISNULL(SUM(PieceCount),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", label))));
        Assert.Equal((0m, 0), (
            await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id=@id", ("@id", allocation)),
            await run.ScalarAsync<int>("SELECT RemainingPieces FROM inventory.Allocations WHERE Id=@id", ("@id", allocation))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id", ("@id", shipment)));

        // Dispatch note: 40 pieces and 495 kg, approved by another user.
        var note = Guid.NewGuid();
        var drafted = await PostPieceStep(client, $"{path}/dispatch-notes", $"{shape}-note",
            new CreateDispatchNoteRequest(PieceVersion(shipped), note, [shipment]));
        // SAT-D322 (1): the invoice waits for the note's scale record. 497 kg on a 495 kg note: free stock of the product covers
        // the 2 kg, so nothing waits for approval; the record gives the line 497 kg while the note keeps the shipped 495 kg.
        var scale = await PostPieceStep(client, "/api/v1/logistics/weighing-differences", $"{shape}-scale",
            new RecordDispatchKilogramsWire(Guid.NewGuid(), note, [new(Product, scaleKg)], null));
        var recorded = scale.GetProperty("record");
        Assert.Equal((differenceKg, "0", "NoExcess"), (recorded.GetProperty("differenceKg").GetString(),
            recorded.GetProperty("totalExcessKg").GetString(), recorded.GetProperty("decision").GetString()));
        Assert.Equal(scaleKg, Assert.Single(recorded.GetProperty("kilogramAllocation").GetProperty("lines").EnumerateArray())
            .GetProperty("kilograms").GetString());
        await PostPieceStep(approver, $"{path}/dispatch-notes/{note:D}/approve", $"{shape}-note-approve",
            new ApproveDispatchNoteRequest(PieceVersion(drafted)));
        Assert.Equal((40m, 495m), (
            await run.ScalarAsync<decimal>("SELECT Quantity FROM logistics.DispatchNoteLines WHERE DispatchNoteId=@id", ("@id", note)),
            await run.ScalarAsync<decimal>("SELECT QuantityKg FROM logistics.DispatchNoteLines WHERE DispatchNoteId=@id", ("@id", note))));

        // Invoice: the 40 pieces at the price per piece, whatever the scale read.
        var invoice = await PostPieceStep(client, SalesEndpoints.InvoicesPath, $"{shape}-invoice",
            new CreateSalesInvoiceRequest(account, [new(shipment)]));
        var invoiceId = invoice.GetProperty("id").GetGuid();
        Assert.Equal((40m, SettingsUnitIdentitiesV1.Piece), (
            await run.ScalarAsync<decimal>("SELECT Quantity FROM sales.InvoiceLines WHERE InvoiceId=@id", ("@id", invoiceId)),
            await run.ScalarAsync<Guid>("SELECT UnitId FROM sales.InvoiceLines WHERE InvoiceId=@id", ("@id", invoiceId))));
        Assert.Equal(400m, await run.ScalarAsync<decimal>("SELECT NetAmount FROM sales.InvoiceLines WHERE InvoiceId=@id", ("@id", invoiceId)));

        // Submission, another user's approval and official match, finalization: 400 + 20 % VAT. No step moves stock again.
        var invoicePath = $"{SalesEndpoints.InvoicesPath}/{invoiceId:D}";
        var submitted = await PostPieceStep(client, $"{invoicePath}/submission", $"{shape}-invoice-submit", new { expectedVersion = InvoiceVersion(invoice) });
        var approved = await PostPieceStep(approver, $"{invoicePath}/approval", $"{shape}-invoice-approve", new { expectedVersion = InvoiceVersion(submitted) });
        official.Facts = new("SENTETIK-" + shape, Guid.NewGuid().ToString("D"), party, SettingsCurrencyIdentitiesV1.TurkishLira, 480m, 480m,
            80m, 0m, PieceOrderDay, new(CompanyA, Guid.NewGuid(), "approved-import", "SENTETIK-v1", PieceOrderTime, null, null, null,
                Guid.NewGuid(), new string('a', 64), false));
        var matched = await PostPieceStep(approver, $"{invoicePath}/external-match", $"{shape}-invoice-match",
            new MatchSalesInvoiceRequest(InvoiceVersion(approved), official.Facts.OfficialNo, official.Facts.Ettn));
        var finalized = await PostPieceStep(client, $"{invoicePath}/finalization", $"{shape}-invoice-final", new { expectedVersion = InvoiceVersion(matched) });
        Assert.Equal("Finalized", finalized.GetProperty("state").GetString());
        Assert.Equal(40m, await run.ScalarAsync<decimal>("SELECT Quantity FROM sales.InvoiceLines WHERE InvoiceId=@id", ("@id", invoiceId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id", ("@id", shipment)));
    }

    private static string InvoiceVersion(JsonElement invoice) => invoice.GetProperty("version").GetString()!;

    /// <summary>The official document of the invoice (its import and approval belong to Finance and are not part of this test).</summary>
    private sealed class SyntheticOfficialInvoices : ISalesOfficialInvoiceReadPortV1
    {
        public SalesOfficialInvoiceFacts? Facts { get; set; }

        public Task<SalesOfficialInvoiceAnswerV1> LookupAsync(Guid companyId, string officialNo, string ettn, CancellationToken cancellationToken = default) =>
            Task.FromResult(Facts is { } facts && facts.OfficialNo == officialNo && facts.Ettn == ettn && companyId == CompanyA
                ? new SalesOfficialInvoiceAnswerV1(SalesOfficialInvoiceOutcomeV1.Found, facts)
                : SalesOfficialInvoiceAnswerV1.NotFound);
    }

    private static JsonElement PieceInstruction(JsonElement response) =>
        response.TryGetProperty("detail", out var detail) ? detail.GetProperty("instruction") : response.GetProperty("instruction");

    private static string PieceVersion(JsonElement response) => PieceInstruction(response).GetProperty("version").ToString();

    /// <summary>One command over HTTP; a refusal shows its body, so the failing step names itself.</summary>
    private static async Task<JsonElement> PostPieceStep<T>(HttpClient client, string path, string key, T body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", "piece-order-" + key);
        request.Headers.Add("X-Correlation-Id", "SENTETIK-piece-order-" + key);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{key}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<SalesOrderDraft> CreatePieceOrder(Run run, Guid party, Guid account, string shape)
    {
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        var piece = SettingsUnitIdentitiesV1.Piece;
        var pieceProfile = ApprovedUnitProfileCatalog.GdcPieceV1.ProfileId;
        await using var scope = run.SalesStore(CompanyA);
        var stored = await scope.Store.StoreDraftAsync(run.SalesEnvelope("piece-order-create"), Hash("piece-order-create"), number =>
        {
            var order = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, number,
                new(party, account, lira, PieceOrderDay, PieceOrderDay.AddDays(10), DueTerms: TestDueTerms.PointDue30),
                new(CompanyA, lira, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", PieceOrderDay, true, From, null, 2), PieceOrderTime);
            var unit = new UnitProfileSnapshot(CompanyA, piece, "adet", "count", pieceProfile, "1", false, 0, 0, true, From, null);
            var kilograms = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
            var pieces = new UnitBindingSnapshot(CompanyA, piece, pieceProfile, "1");
            var product = new ProductSnapshot(Product, "7", "SENTETIK-" + shape, "Sentetik " + shape, PieceOrderDay, kilograms, pieces, pieces);
            order.AddLine(order.Version, new(Guid.NewGuid(), product, unit, "40", 40m, PieceOrderDay.AddDays(3), Commercial:
                SalesOrderDraft.WithDiscountLimitCheck(new("10", piece, null), SalesDiscountLimit.Undefined, run.Actor, PieceOrderTime),
                Tax: PhysicalClosureTax()), PieceOrderTime);
            return order;
        });
        var line = Assert.Single(stored.Draft.Lines);
        var priced = await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("piece-order-price", "SENTETIK-price-checker"),
            Hash("piece-order-price"), SalesDraftCommands.ApproveDiscountExceptionsV1, stored.Draft.Id, (order, now) =>
            { order.ApproveDiscountExceptions(order.Version, [new(line.Id, "SENTETIK fiyat")], "SENTETIK-price-checker", now); return null; },
            new("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"), _ => Task.CompletedTask,
            default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection);
        var submitted = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("piece-order-submit"), Hash("piece-order-submit"),
            SalesDraftCommands.SubmitV1, stored.Draft.Id, (value, now) => value.Submit(priced!.Draft.Version, run.Actor, now), Submitted);
        return (await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("piece-order-approve", "SENTETIK-order-checker"),
            Hash("piece-order-approve"), SalesDraftCommands.ApproveV1, stored.Draft.Id,
            (value, now) => value.Approve(submitted!.Draft.Version, "SENTETIK-order-checker", now), Approved))!.Draft;
    }

    private static async Task<Guid> SeedPieceOrderLabel(Run run, string shape, decimal kilograms, int pieces)
    {
        var label = Guid.NewGuid();
        var lot = Guid.NewGuid();
        var location = await run.ScalarAsync<Guid>("SELECT TOP (1) Id FROM organization.Locations WHERE CompanyId=@company ORDER BY Id",
            ("@company", CompanyA));
        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema)).Options, company);
        db.Lots.Add(new LotRow { Id = lot, CompanyId = CompanyA, ProductId = Product, Version = 1, CreatedAtUtc = PieceOrderTime, CreatedBy = run.Actor });
        db.Labels.Add(new LabelRow { Id = label, CompanyId = CompanyA, Code = "SENTETIK-ADET-" + shape, ProductId = Product,
            ProductVersion = "7", LotId = lot, RequiredDocumentsJson = "[]", Version = 1, CreatedAtUtc = PieceOrderTime, UpdatedAtUtc = PieceOrderTime });
        db.Balances.Add(new BalanceRow { Id = Guid.NewGuid(), CompanyId = CompanyA, OwnerKind = (int)StockPartyKind.Company,
            OwnerId = CompanyA, CustodianKind = (int)StockPartyKind.Company, CustodianId = CompanyA, LocationId = location,
            LabelId = label, ProductId = Product, Block = (int)BlockState.Free, QuantityKg = kilograms, PieceCount = pieces });
        await db.SaveChangesAsync();
        return label;
    }

    private static async Task SetPieceOrderLimit(Run run, SalesOrderDraft draft)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var audit = new AuditEventCollector();
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        var inputs = new PhysicalClosureLimitInputs(draft, run.Actor);
        var owner = new FinancePartyCreditLimitService(db, company, new ClosureOwnerUser(run.Actor), inputs, new LiraCandidate(), inputs, audit,
            new(new("SENTETIK.limit.propose", [], "Web"), new("SENTETIK.limit.approve", [], "Web")), TimeProvider.System);
        // A limit is accepted only for a customer on credit working terms; the shipment gate reads the same record.
        await FinanceWorkingTermsTestSeed.CreditAsync(db, CompanyA, draft.Header.PartyId, draft.Header.CompanyAccountId);
        Assert.Equal(CommandOutcome.Succeeded, (await owner.SetAsync(new(CompanyA, run.Actor, run.Correlation, null), new("piece-order-limit"),
            new(draft.Header.PartyId, draft.Header.CompanyAccountId, SettingsCurrencyIdentitiesV1.TurkishLira, "800.00", "0"), default)).Outcome);
    }

    private sealed class LiraCandidate : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(SettingsCurrencyIdentitiesV1.TurkishLira, "TRY", "Türk lirası")]);
    }
}
