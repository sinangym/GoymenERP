using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 account limit with carried-over (opening) payables, on kural figures (SENTETIK data only): a 480,000.00 purchase
/// invoice with 42,000.00 waiting to go back leaves 438,000.00; an open opening payable of 100,000.00 of the same supplier
/// account and currency raises it to 538,000.00; after 30,000.00 of that opening is paid (its outstanding is 70,000.00) it is
/// 508,000.00. A cancelled opening, one in another currency or of another account never counts, and the purchase invoice is
/// never counted twice. An opening batch that is not approved writes no open item at all (FinanceOpenItemOpeningBatchService
/// writes the item only for an approved batch's line), so the limit stays 438,000.00 for it by construction.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG080_Sinans_figures_with_a_100000_opening_payable_give_538000_then_508000_after_30000_of_it_is_paid()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 480000m, vat: 0m, withholding: 0m);
        await StoreRecordedReturnAsync(run, receipt, 0.35m, 0.35m);
        await AcknowledgeOriginalAsync(run, original.Id);
        var admittedVersion = await run.ScalarAsync<long>("SELECT TOP (1) CAST(JSON_VALUE(SnapshotJson, '$.finalizedVersion') AS bigint) "
            + "FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId = @id ORDER BY Version DESC", ("@id", original.Id));
        await AdmitBridgeAsync(run, original.Id, admittedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "240000.00", "240000.00");
        Assert.Equal(42000m, (await PendingAsync(run, original.Id)).PendingPayable);

        async Task LimitAsync(string usable, string over)
        {
            await using var scope = BridgeScope(run);
            var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var bridge = scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnPendingPortV1>();
            Assert.True(await AccountAsync(database, bridge, usable) is null, $"{usable} must pass");
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, (await AccountAsync(database, bridge, over))?.Issue.Code);
        }

        await LimitAsync("438000.00", "438000.01");

        // Openings that never count: cancelled, another currency, another account of the supplier.
        await SeedOpeningAsync(run, "50000.00", FinanceOpenItemStatuses.Cancelled, SettingsCurrencyIdentitiesV1.TurkishLira, AcceptanceAccount);
        await SeedOpeningAsync(run, "50000.00", FinanceOpenItemStatuses.Open, Guid.Parse("a9000000-0000-4000-8000-0000000000d1"),
            AcceptanceAccount);
        await SeedOpeningAsync(run, "50000.00", FinanceOpenItemStatuses.Open, SettingsCurrencyIdentitiesV1.TurkishLira,
            Guid.Parse("a9000000-0000-4000-8000-0000000000a2"));
        await LimitAsync("438000.00", "438000.01");

        // An approved, open opening payable of 100,000.00 of the same account and currency.
        var opening = await SeedOpeningAsync(run, "100000.00", FinanceOpenItemStatuses.Open, SettingsCurrencyIdentitiesV1.TurkishLira,
            AcceptanceAccount);
        await LimitAsync("538000.00", "538000.01");

        // 30,000.00 of the opening paid: only what is still outstanding counts.
        await run.ExecuteAsync("UPDATE finance.OpenItems SET OutstandingAmountText = N'70000.00', Version = Version + 1 WHERE Id = @id",
            ("@id", opening));
        await LimitAsync("508000.00", "508000.01");

        // An opening whose outstanding cannot be read is never guessed: the whole answer is unavailable.
        await SeedOpeningAsync(run, "unreadable", FinanceOpenItemStatuses.Open, SettingsCurrencyIdentitiesV1.TurkishLira, AcceptanceAccount);
        await using (var scope = BridgeScope(run))
        {
            var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var bridge = scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnPendingPortV1>();
            Assert.Equal((CommandOutcome.Unavailable, FinanceSupplierReturnPaymentCap.UnavailableCode),
                await AccountAsync(database, bridge, "0.01") is { } refused ? (refused.Outcome, refused.Issue.Code) : default);
        }
    }

    /// <summary>One SENTETIK opening payable (the kind an approved opening batch line writes) of the given state.</summary>
    private static async Task<Guid> SeedOpeningAsync(Run run, string amount, int status, Guid currency, Guid account)
    {
        var (company, collector) = BridgeCompany();
        await using var database = BridgeFinance(run, company, collector);
        var now = DateTimeOffset.UtcNow;
        var batch = await database.OpenItems.Select(x => x.SourceBatchId).FirstAsync();
        var id = Guid.NewGuid();
        database.OpenItems.Add(new FinanceOpenItemRow
        {
            Id = id, CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.OpeningPayableInvoice,
            Direction = FinanceOpenItemDirectionCodes.Payable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
            PartyId = AcceptanceSupplier, CompanyAccountId = account, CurrencyId = currency,
            OriginalAmountText = amount, OutstandingAmountText = amount, EconomicDate = new DateOnly(2025, 12, 31),
            LedgerOn = new DateOnly(2025, 12, 31), OpeningCutoffOn = new DateOnly(2025, 12, 31),
            DueOn = new DateOnly(2026, 1, 31), Status = status, Version = 1, CreatedBy = "SENTETIK-opening",
            CreatedAtUtc = now, UpdatedBy = "SENTETIK-opening", UpdatedAtUtc = now,
        });
        await database.SaveChangesAsync();
        return id;
    }
}
