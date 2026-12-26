using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 v2.2 (P1-1) against a REAL SQL Server and the real host, the whole opening stock chain: two Product cards (the
/// synthetic technical template, the kilogram stock unit, created and activated over HTTP), the opening count file over
/// <c>/api/v1/inventory/opening-batches</c> (preview, submit, decided by another person) at a real Organization location
/// code, the kilogram opening cost over <c>/api/v1/inventory/opening-costs</c> (entered by one person, approved by
/// another), then the opening journal draft, its check and its approval by a different approver. Every card, code,
/// amount and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningBatchesPath = "/api/v1/inventory/opening-batches";
    private static readonly DateOnly OpeningCountedOn = new(2026, 11, 30);

    [SqlServerFact]
    public async Task Opening_stock_from_the_real_batch_and_two_person_costs_is_one_million_and_the_first_issue_uses_the_opening_cost()
    {
        await using var run = await OpeningRunAsync(withProducts: true);
        var stock = await OpeningStockChain.StartAsync(run);
        // Product A 8000 kg, product B 2000 kg at one location, both counted through the real batch: no cost yet.
        await stock.CountAsync(("SYN-ACF-A1", stock.ProductA.Code, "8000"), ("SYN-ACF-B1", stock.ProductB.Code, "2000"));
        var costA = await SubmitOpeningCostAsync(run, stock.Location, stock.ProductA.Id);
        var costB = await SubmitOpeningCostAsync(run, stock.Location, stock.ProductB.Id);
        await DecideOpeningCostAsync(run, costA);
        await MapStockAccountsAsync(run);
        // YOL-D151: production input → 150, resale → 153 (the active purchase mapping), one purpose per Mikro code, chosen
        // before the drafts by someone who does not approve them.
        await ConfigureOpeningStockMappingAsync(run);
        await ChoosePurposesAsync(run, PurposeChooser, ("MIKRO-ACF-1", AccountingOpeningStockPurposesV1.ProductionInput, "0"),
            ("MIKRO-ACF-2", AccountingOpeningStockPurposesV1.Resale, "0"));
        Assert.Equal(0, await NonOpeningMovementsAsync(run));
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-stock-million", true,
            new CreateNormalJournalDraftLineRequestV1(Inventory150, "Debit", "800000.00"),
            new CreateNormalJournalDraftLineRequestV1(TradeGoods153, "Debit", "200000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1000000.00"));
        var kurus = await CreateOpeningDraftAsync(run, OpeningSourceTlSecond, "1000.00", "opening-stock-kurus", false,
            new CreateNormalJournalDraftLineRequestV1(Inventory150, "Debit", "800000.00"),
            new CreateNormalJournalDraftLineRequestV1(TradeGoods153, "Debit", "199999.99"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "999999.99"));

        // Product B's cost is entered but not approved: its stock has no value (never zero), the total cannot be told and the
        // approval stops; the report and the 409 name product B and its location.
        var uncosted = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(uncosted.Refusals.SequenceEqual([AccountingOpeningJournalCodesV1.SubledgerUnavailable]),
            JsonSerializer.Serialize(uncosted, ReconciliationJson));
        var unavailable = Assert.Single(uncosted.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Unavailable, unavailable.Status);
        Assert.Equal(stock.ProductB.Id, AccountingOpeningJournalStockDetailV1.Unvalued(unavailable.StockDetail).ProductId);
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-stock-uncosted")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            var item = Assert.Single(OpeningRefusal(body).Items, item => item.SubledgerKind == AccountingSubledgerKindsV1.Stock);
            Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Unavailable, (Guid?)stock.ProductB.Id, (Guid?)stock.Location),
                (item.Status, item.UnavailableProductId, item.UnavailableLocationId));
        }

        // Approving B's cost: Inventory's value is 8000 × 100 + 2000 × 100 = 1.000.000,00, each position counted once.
        await DecideOpeningCostAsync(run, costB);
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, JsonSerializer.Serialize(check, ReconciliationJson));
        Assert.Equal(AccountingOpeningStockMovementStatusesV1.None, check.StockMovement.Status);
        var valued = Assert.Single(check.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal(("1000000", "1000000", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (valued.TrialBalance, valued.Subledger, valued.Difference, valued.Status));
        Assert.Equal(
            [
                new AccountingOpeningJournalStockAccountV1(Inventory150, "150.01", "800000", "800000", "0",
                    AccountingOpeningStockAccountStatusesV1.Equal, QuantityKg: "8000", OtherUnitPositions: 0),
                new AccountingOpeningJournalStockAccountV1(TradeGoods153, "153.01", "200000", "200000", "0",
                    AccountingOpeningStockAccountStatusesV1.Equal, QuantityKg: "2000", OtherUnitPositions: 0),
            ],
            check.StockAccounts);

        // 999.999,99: one kuruş short of the total stops the approval (409), nothing recorded; per account 153 is −0,01 too.
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference, AccountingOpeningJournalCodesV1.StockAccountDifference],
            (await CheckOpeningAsync(run, kurus.DraftId)).Refusals);
        using (var refused = await ApproveOpeningAsync(run, Checker, kurus.DraftId, Key("opening-stock-kurus")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains(OpeningRefusal(body).Items, item => (item.SubledgerKind, item.Status, item.Difference)
                == (AccountingSubledgerKindsV1.Stock, AccountingSubledgerReconciliationStatusesV1.Difference, "-0.01"));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-stock-million")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        Assert.Equal(800000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
            ("@c", CompanyA), ("@a", Inventory150)));
        Assert.Equal(200000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
            ("@c", CompanyA), ("@a", TradeGoods153)));

        // The first issue after the approval (1500 kg of A) is costed at the approved opening cost (100 TL/kg): 150.000,00.
        // It writes A's pool, which then governs; the remaining value is 1.000.000 − 150.000, counted once.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CompanyId = @c", ("@c", CompanyA)));
        Guid issue;
        await using (var inventory = await StockValueInventory.StartAsync(run))
        {
            issue = await inventory.IssueLabelAsync(stock.Location, await stock.LabelAsync("SYN-ACF-A1"), 1500m);
        }

        // The stamp keeps its figures as canonical decimal text.
        async Task<decimal> StampAsync(string column) => decimal.Parse(await run.ScalarAsync<string>(
            $"SELECT {column} FROM inventory.MovementCostStamps WHERE MovementId = @m AND CurrencyId = @t",
            ("@m", issue), ("@t", SettingsCurrencyIdentitiesV1.TurkishLira)), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((100m, 150000m), (await StampAsync("UnitCostPerKg"), await StampAsync("Amount")));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CompanyId = @c AND ProductId = @p",
            ("@c", CompanyA), ("@p", stock.ProductA.Id)));
        var after = Assert.Single((await ReadReconciliationAsync(run, Checker, CompanyA)).Lines,
            line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock);
        Assert.Equal(("1000000", "850000", "150000", AccountingSubledgerReconciliationStatusesV1.Difference),
            (after.TrialBalance, after.Subledger, after.Difference, after.Status));
    }

    /// <summary>
    /// The host services of the opening stock chain: the Product runtime on the host's own database (the synthetic issuer
    /// binding of the bootstrap group admin, as the Product SQL suite uses it). No Product decision or grant is real.
    /// </summary>
    private static void ProductRuntime(IServiceCollection services, string connection)
    {
        services.RemoveAll<ProductRuntimeOptions>();
        services.AddSingleton(new ProductRuntimeOptions(connection,
            new ProductPilotIssuerBinding(OpeningStockChain.CardActor, OpeningStockChain.CardActorExternalId),
            Enumerable.Range(1, 32).Select(value => (byte)value).ToArray()));
        // SENTETIK: this disposable host records no Settings opening period; the period gate has its own facts.
        services.RemoveAll<IInventoryOpeningPeriodReaderV1>();
        services.AddSingleton<IInventoryOpeningPeriodReaderV1>(new SyntheticOpenInventoryOpeningPeriod());
    }

    /// <summary>
    /// Q-19 v2.2: the setup of the real opening stock chain, kept to this suite. Product: the synthetic technical registry
    /// (its family and template), the master assignments of the synthetic card actor and two cards created and activated over
    /// HTTP with the kilogram stock unit. Organization: the location's own code. Inventory: the opening count file over the
    /// batch routes, submitted by the preparer and decided by the checker.
    /// </summary>
    private sealed class OpeningStockChain
    {
        public static readonly Guid CardActor = Guid.Parse("20000000-0000-0000-0000-000000000003");
        public static readonly Guid CardActorExternalId = Guid.Parse("21000000-0000-0000-0000-000000000003");
        private readonly Run run;

        private OpeningStockChain(Run run, Guid location, string locationCode, Card productA, Card productB)
        {
            this.run = run;
            Location = location;
            LocationCode = locationCode;
            ProductA = productA;
            ProductB = productB;
        }

        public Guid Location { get; }
        public string LocationCode { get; }
        public Card ProductA { get; }
        public Card ProductB { get; }

        public static async Task<OpeningStockChain> StartAsync(Run run)
        {
            await EnsureProductRegistryAsync(run);
            await AssignCardActorAsync(run);
            var productA = await CreateCardAsync(run, "SENTETIK açılış sac A", "acf-card-a", 1.000m);
            var productB = await CreateCardAsync(run, "SENTETIK açılış sac B", "acf-card-b", 2.000m);
            var location = await run.ScalarAsync<Guid>(
                "SELECT TOP (1) Id FROM organization.Locations WHERE CompanyId = @c ORDER BY Id", ("@c", CompanyA));
            var code = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
            await run.GrantAsync(Preparer, ErpPermissions.InventoryOpeningStockRecord, ErpPermissions.ProductOperationalSelectionRead,
                ErpPermissions.InventoryOpeningCostSubmit);
            await run.GrantAsync(Checker, ErpPermissions.InventoryOpeningStockApprove, ErpPermissions.ProductOperationalSelectionRead,
                ErpPermissions.InventoryOpeningCostApprove);
            return new OpeningStockChain(run, location, code, productA, productB);
        }

        /// <summary>Preview (no issue), submit by the preparer, approve by the checker: every line is recorded.</summary>
        public async Task CountAsync(params (string Label, string ProductCode, string Kg)[] lines)
        {
            var file = Encoding.UTF8.GetBytes(string.Join(',', InventoryOpeningBatchFormatV1.Columns) + "\n"
                + string.Concat(lines.Select((line, index) =>
                    $"STOKERP,ACF-{index + 1},{LocationCode},{line.Label},{line.ProductCode},MIKRO-ACF-{index + 1},,,{line.Kg},,Weighed,,,\n")));
            using var preparer = run.Client(Preparer);
            InventoryOpeningBatchPreviewV1 preview;
            using (var previewed = await preparer.PostAsJsonAsync($"{OpeningBatchesPath}/preview",
                       new PreviewInventoryOpeningBatchV1("SENTETIK-acilis.csv", OpeningCountedOn, file)))
            {
                var body = await previewed.Content.ReadAsStringAsync();
                Assert.True(previewed.StatusCode == HttpStatusCode.OK, body);
                preview = JsonSerializer.Deserialize<InventoryOpeningBatchPreviewV1>(body, ReconciliationJson)!;
            }

            Assert.Empty(preview.Issues);
            using var submit = Command(HttpMethod.Post, OpeningBatchesPath, Key("acf-batch"));
            submit.Content = JsonContent.Create(new SubmitInventoryOpeningBatchV1("SENTETIK-acilis.csv", OpeningCountedOn, file,
                preview.ContentSha256));
            InventoryOpeningBatchViewV1 batch;
            using (var submitted = await preparer.SendAsync(submit))
            {
                var body = await submitted.Content.ReadAsStringAsync();
                Assert.True(submitted.StatusCode == HttpStatusCode.Created, body);
                batch = JsonSerializer.Deserialize<InventoryOpeningBatchViewV1>(body, ReconciliationJson)!;
            }

            using var checker = run.Client(Checker);
            using var decide = Command(HttpMethod.Post, $"{OpeningBatchesPath}/{batch.BatchId:D}/decision", Key("acf-batch-decision"));
            decide.Content = JsonContent.Create(new DecideInventoryOpeningBatchV1(true, batch.Version, batch.ContentSha256, null));
            using var decided = await checker.SendAsync(decide);
            var answer = await decided.Content.ReadAsStringAsync();
            Assert.True(decided.StatusCode == HttpStatusCode.OK, answer);
            var result = JsonSerializer.Deserialize<InventoryOpeningBatchDecisionResultV1>(answer, ReconciliationJson)!;
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, lines.Length, lines.Length),
                (result.Batch.Status, result.RecordedPieces, result.TotalPieces));
        }

        public Task<Guid> LabelAsync(string code) => run.ScalarAsync<Guid>(
            "SELECT Id FROM inventory.Labels WHERE CompanyId = @c AND Code = @code", ("@c", CompanyA), ("@code", code));

        private static async Task EnsureProductRegistryAsync(Run run)
        {
            await using var context = new ProductDbContext(new DbContextOptionsBuilder<ProductDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "product"))
                .Options);
            await context.Database.MigrateAsync();
            var services = new ServiceCollection();
            services.AddSingleton(context);
            services.AddProductTechnicalCardFixtureStore();
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IProductTechnicalCardFixtureStore>().EnsureAsync(CancellationToken.None);
        }

        /// <summary>The synthetic card actor's Product master operations (not a Sinan or production grant).</summary>
        private static async Task AssignCardActorAsync(Run run)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            foreach (var operation in Enum.GetValues<ProductMasterOperation>())
            {
                identity.Set<ProductMasterAssignment>().Add(new ProductMasterAssignment(Guid.NewGuid(), CardActor,
                    Guid.Parse("30000000-0000-0000-0000-000000000003"), operation, CardActor, CardActorExternalId, Guid.NewGuid(),
                    "SENTETIK isolated SQL fixture; not a Sinan or production grant", DateTimeOffset.UtcNow.AddMinutes(-1), null));
            }

            await identity.SaveChangesAsync();
        }

        /// <summary>A card of the stockable SAC group on the synthetic family and template, kilogram stock unit, activated. Two active cards of one
        /// family never carry the same measures (KIM-D130), so each card has its own thickness.</summary>
        private static async Task<Card> CreateCardAsync(Run run, string name, string key, decimal thickness)
        {
            using var client = run.Client(TestUsers.GroupAdmin);
            var kilogram = SettingsUnitIdentitiesV1.Kilogram;
            using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
            {
                Content = JsonContent.Create(new CreateProductDraftRequest(name, ProductInitialCodeGroupV1.SacGroupId,
                    FamilyId: ProductTechnicalCardFixture.FamilyId,
                    References: new ProductReferences(ProductTechnicalCardFixture.TemplateId, "1",
                        new Dictionary<string, JsonElement>
                        {
                            ["syn-thickness-mm"] = JsonSerializer.SerializeToElement(thickness),
                            ["syn-width-mm"] = JsonSerializer.SerializeToElement(1000.000m),
                            ["syn-grade"] = JsonSerializer.SerializeToElement("SYN-A"),
                            ["syn-coating"] = JsonSerializer.SerializeToElement("syn-none"),
                        }, new ProductUnitReferences(Stock: kilogram, Sales: kilogram)))),
            };
            create.Headers.Add(ProductApiV1.IdempotencyHeader, key);
            ProductMutationResponse created;
            using (var response = await client.SendAsync(create))
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.Created, body);
                created = JsonSerializer.Deserialize<ProductMutationResponse>(body, ReconciliationJson)!;
            }

            using var activate = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/products/{created.Card.Product.Id:D}/activation")
            {
                Content = JsonContent.Create(new ActivateProductRequest(created.Card.Product.Version)),
            };
            activate.Headers.Add(ProductApiV1.IdempotencyHeader, key + "-activate");
            using var activated = await client.SendAsync(activate);
            var answer = await activated.Content.ReadAsStringAsync();
            Assert.True(activated.StatusCode == HttpStatusCode.OK, answer);
            var card = JsonSerializer.Deserialize<ProductMutationResponse>(answer, ReconciliationJson)!.Card.Product;
            Assert.Equal("Active", card.Lifecycle);
            return new Card(card.Id, card.Code);
        }
    }

    private sealed record Card(Guid Id, string Code);
}
