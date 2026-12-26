using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1b against a REAL SQL Server and the real host: a purchase invoice is posted by the real source-voucher path
/// (stock account 150 debit), the same goods enter Inventory through the real store with their synthetic purchase cost
/// proof (part of them dispatched, in transit), and the reconciliation read over HTTP compares the ledger with Inventory's
/// CURRENT stock value, rounded once to the ledger scale, under the real permission ports (no raw SQL writes a fact;
/// decision: sub-kuruş rounding, TL only with USD shown, in transit at the dispatch cost). Every account, amount, product and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid StockValueProduct = Guid.Parse("e0420000-0000-4000-8000-0000000005a1");
    private static readonly Guid StockValueLot = Guid.Parse("e0420000-0000-4000-8000-0000000005a2");
    private static readonly DateTimeOffset StockValueReceivedAt = new(2026, 11, 8, 9, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task The_stock_row_compares_the_posted_stock_account_with_the_current_inventory_value_under_inventory_cost_permission()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(purchase: true);
        await OpenVoucherPeriod(run);
        // The book currency is the Settings TRY identity, the identity Inventory values its base-currency pools in.
        // Only the 1000 stock line is invoiced: a service line would hold the whole invoice (AG-078).
        var fiscal = FiscalSqlPurchase();
        var purchase = fiscal with
        {
            CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
            DocumentTotals = new("1000", "200", "0", "1200"),
            FunctionalTotals = new("1000", "200", "0", "1200"),
            Lines = [fiscal.Lines[0]],
        };
        var admission = await run.AdmitAsync(CompanyA, purchase);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admission.Outcome);
        Assert.Equal("Posted", (await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask,
            functionalCurrency: SettingsCurrencyIdentitiesV1.TurkishLira)).Status);
        var posted = await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
            ("@c", CompanyA), ("@a", Inventory150));
        Assert.Equal(1000m, posted);

        // Inventory: the same 10 kg enter through the real store (8 + 2 kg) at a synthetic 100.0004 TL/kg cost proof
        // (exact value 1000.004), and the 2 kg label is dispatched to another own warehouse: "in transit" at its dispatch
        // cost. TL total = 800.0032 + 200.0008, rounded once to the ledger scale (2): 1000.00.
        await using var inventory = await StockValueInventory.StartAsync(run);
        var location = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) Id FROM organization.Locations WHERE CompanyId = @c ORDER BY Id", ("@c", CompanyA));
        var target = await run.ScalarAsync<Guid>(
            "SELECT Id FROM organization.Locations WHERE CompanyId = @c ORDER BY Id OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY",
            ("@c", CompanyA));
        var label = await inventory.ReceiveAsync(location, 8m, 100.0004m, 4m);
        var moving = await inventory.ReceiveAsync(location, 2m, 100.0004m, 4m);
        await inventory.DispatchAsync(location, target, moving, "2");

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve);
        // FNS-D140: the stock row is prepared by one person and approved by another before it is compared.
        var stockRow = await CreateControlAccountAsync(run, "stock",
            new { accountId = Inventory150, subledgerKind = AccountingSubledgerKindsV1.Stock });
        await ApproveControlAccountAsync(run, stockRow, "stock");

        // Without Inventory's own cost-disclosure grant the stock side is Denied: the row is Unavailable, never zero.
        var hidden = Assert.Single((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA)).Lines);
        Assert.Equal(("1000", (string?)null, AccountingSubledgerReconciliationStatusesV1.Unavailable,
                AccountingSubledgerUnavailableReasonsV1.Denied, AccountingSubledgerValuationBasesV1.Current),
            (hidden.TrialBalance, hidden.Subledger, hidden.Status, hidden.UnavailableReason, hidden.ValuationBasis));

        await run.GrantAsync(ReconciliationReader, ErpPermissions.InventoryAverageCostRead);
        var before = DateTimeOffset.UtcNow;
        var equal = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA);
        var line = Assert.Single(equal.Lines);
        Assert.Equal((AccountingSubledgerKindsV1.Stock, SettingsCurrencyIdentitiesV1.TurkishLira, "1000", "1000", "0",
                AccountingSubledgerReconciliationStatusesV1.Equal, AccountingSubledgerValuationBasesV1.Current),
            (line.SubledgerKind, line.CurrencyId!.Value, line.TrialBalance, line.Subledger, line.Difference, line.Status,
                line.ValuationBasis));
        Assert.Equal([Inventory150], line.AccountIds);
        Assert.InRange(line.SubledgerReadAtUtc!.Value, before.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        // The exact figure, its parts and the parallel USD valuation are shown; only the rounded TL figure is compared.
        var detail = line.StockDetail!;
        Assert.Equal(("1000.004", "1000", 2), (detail.Compared.ExactTotal, detail.RoundedTotal, detail.Scale));
        Assert.Equal([(AccountingStockValuePartsV1.OnHand, "800.0032"), (AccountingStockValuePartsV1.HeldElsewhere, "0"),
            (AccountingStockValuePartsV1.InTransit, "200.0008")], detail.Compared.Parts.Select(part => (part.Part, part.Amount!)));
        var usd = Assert.Single(detail.ParallelValuations);
        Assert.Equal(("Value", "40"), (usd.Status, usd.ExactTotal));
        Assert.DoesNotContain(equal.Lines, other => other.CurrencyId == usd.CurrencyId);

        // An issue of 2.5 kg without its voucher: the ledger still says 1000, the current stock value is
        // 5.5 × 100.0004 + 200.0008 = 750.003, compared as 750.
        await inventory.IssueAsync(location, label, 2.5m);
        var difference = Assert.Single((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA)).Lines);
        Assert.Equal(("1000", "750", "250", AccountingSubledgerReconciliationStatusesV1.Difference),
            (difference.TrialBalance, difference.Subledger, difference.Difference, difference.Status));

        // An asOf before the purchase: the ledger is 0 there, the stock side is still the current value and says so.
        var early = Assert.Single((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, new DateOnly(2026, 11, 1))).Lines);
        Assert.Equal(("0", "750", "-750", AccountingSubledgerValuationBasesV1.Current),
            (early.TrialBalance, early.Subledger, early.Difference, early.ValuationBasis));

        // Company B sees none of company A's control accounts, ledger or stock.
        await run.GrantAsync(ReconciliationReader, CompanyB, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            ErpPermissions.InventoryAverageCostRead);
        Assert.Empty((await ReadReconciliationAsync(run, ReconciliationReader, CompanyB)).Lines);
    }

    /// <summary>The real Inventory store of company A over the host's database, migrated here as the Inventory suite does.</summary>
    private sealed class StockValueInventory : IAsyncDisposable
    {
        private readonly Run run;
        private readonly Guid actor = Guid.NewGuid();

        private StockValueInventory(Run run) => this.run = run;

        public static async Task<StockValueInventory> StartAsync(Run run)
        {
            var inventory = new StockValueInventory(run);
            await using (var context = inventory.Context())
            {
                await context.Database.MigrateAsync();
            }

            await inventory.WithStoreAsync(store =>
                store.SaveLotAsync(new MaterialLot(StockValueLot, CompanyA, StockValueProduct), [], inventory.Metadata()));
            return inventory;
        }

        public async Task<MaterialLabel> ReceiveAsync(Guid location, decimal kilograms, decimal tl, decimal usd)
        {
            var label = new MaterialLabel(Guid.NewGuid(), CompanyA, $"SENTETIK-STOK-{Guid.NewGuid():N}", StockValueProduct,
                StockValueLot, "product-v1");
            var acceptance = Guid.NewGuid();
            await WithStoreAsync(async store =>
            {
                await store.SaveLabelAsync(label, Metadata());
                var movement = new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.Receipt, StockValueReceivedAt,
                    new StockSourceReference(InventoryGoodsReceiptContractV1.SourceKind, acceptance),
                    [new StockMovementLine(Position(location, label), StockDirection.In, Kilograms.Positive(kilograms))]);
                store.UseReceiptCost(movement.Id, new(CompanyA, acceptance, Guid.NewGuid(), Guid.NewGuid(), null, null, tl, usd,
                    new(InventoryIssueCostCurrencyStatusV1.FunctionalCurrency, null, null, null, "SENTETIK-entry-v1", null),
                    "SENTETIK-cost-v1", "{}", null, null));
                await store.RecordMovementAsync(movement, Metadata());
            });
            return label;
        }

        /// <summary>The real plan and dispatch of one whole label to another own warehouse; it stays in transit.</summary>
        public async Task DispatchAsync(Guid source, Guid target, MaterialLabel label, string kilograms)
        {
            long version;
            await using (var context = Context())
            {
                version = await context.Labels.AsNoTracking().Where(row => row.Id == label.Id).Select(row => row.Version).SingleAsync();
            }

            var plan = new PlanInventoryTransferV1(Guid.NewGuid(), source, "Company", CompanyA, target, "Company", CompanyA,
                StockValueReceivedAt.AddHours(1),
                [new(Guid.NewGuid(), label.Id, version.ToString(System.Globalization.CultureInfo.InvariantCulture), kilograms)]);
            await WithStoreAsync(store => store.PlanAsync(plan, Metadata(), _ => Task.CompletedTask));
            var dispatch = new DispatchInventoryTransferV1("1", StockValueReceivedAt.AddHours(2), Guid.NewGuid(), "1");
            await WithStoreAsync(store => store.DispatchAsync(plan.TransferId, dispatch,
                new InventoryTransferOutgoingDocumentOwnerSnapshotV1(CompanyA, plan.TransferId, dispatch.OutgoingDocumentId, 1,
                    [.. plan.Lines.Select(line => line.LineId)]),
                InventoryTransferSourceScaleSetting.Off, Metadata(), _ => Task.CompletedTask));
        }

        /// <summary>
        /// Q-19 v2.2: the real issue of part of a stored label (the opening batch made it): the movement costing prices it from
        /// the position's cost source. Returns the movement id.
        /// </summary>
        public async Task<Guid> IssueLabelAsync(Guid location, Guid labelId, decimal kilograms)
        {
            MaterialLabel label;
            await using (var context = Context())
            {
                var row = await context.Labels.AsNoTracking().SingleAsync(candidate => candidate.Id == labelId);
                label = new MaterialLabel(row.Id, CompanyA, row.Code, row.ProductId, row.LotId);
            }

            var movement = new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.Issue, DateTimeOffset.UtcNow,
                new StockSourceReference("synthetic.source", Guid.NewGuid()),
                [new StockMovementLine(Position(location, label), StockDirection.Out, Kilograms.Positive(kilograms))]);
            await WithStoreAsync(store => store.RecordMovementAsync(movement, Metadata()));
            return movement.Id;
        }

        public Task IssueAsync(Guid location, MaterialLabel label, decimal kilograms) =>
            WithStoreAsync(store => store.RecordMovementAsync(new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.Issue,
                StockValueReceivedAt.AddDays(1), new StockSourceReference("synthetic.source", Guid.NewGuid()),
                [new StockMovementLine(Position(location, label), StockDirection.Out, Kilograms.Positive(kilograms))]), Metadata()));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static StockPosition Position(Guid location, MaterialLabel label) =>
            new(CompanyA, new StockOwner(StockPartyKind.Company, CompanyA), new StockCustodian(StockPartyKind.Company, CompanyA),
                location, label, BlockState.Free);

        private InventoryCommandMetadata Metadata() => new(actor.ToString("D"), "synthetic.inventory.test-write",
            ["SENTETIK-STOCK-VALUE"], $"stock-value-{Guid.NewGuid():N}", CausationId: null,
            IdempotencyKey: Guid.NewGuid().ToString("N"), SourceChannel: "Web");

        private InventoryDbContext Context(AuditSaveChangesInterceptor? audit = null)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var options = new DbContextOptionsBuilder<InventoryDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema));
            if (audit is not null)
            {
                options.AddInterceptors(audit);
            }

            return new InventoryDbContext(options.Options, company);
        }

        private async Task WithStoreAsync(Func<InventoryStore, Task> action)
        {
            using var scope = run.Factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var company = new CompanyContext();
            company.Set(CompanyA);
            var collector = scope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            await using var context = Context(new AuditSaveChangesInterceptor(collector, company));
            var settings = new ApprovedSettingsPrerequisiteProvider(company, new StockValueUser(actor));
            var store = new InventoryStore(context, company, collector, new InventoryKilogramScale(settings), TimeProvider.System,
                lossDecisionAuditWriter: writer);
            await action(store);
        }
    }

    private sealed class StockValueUser(Guid actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
