using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1b host adapter (#1189 7874504093): only the TL total is compared, rounded once with the shared money rounding to
/// the ledger currency's Settings journal-amount scale; the parts and the USD valuation are carried for information.
/// Every amount and identity is SENTETIK.
/// </summary>
public sealed class InventoryAccountingStockValueReadPortV1Tests
{
    private static readonly Guid Company = Guid.Parse("5e0c1a8f-3333-4c2b-9a10-000000000001");
    private static readonly Guid Dollar = Guid.Parse("5e0c1a8f-3333-4c2b-9a10-0000000000a2");
    private static readonly Guid Lira = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly DateTimeOffset At = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid HeldLocation = Guid.Parse("5e0c1a8f-3333-4c2b-9a10-0000000000c1");
    private static readonly Guid HeldProduct = Guid.Parse("5e0c1a8f-3333-4c2b-9a10-0000000000c2");

    [Fact]
    public async Task A_sub_kurus_total_is_rounded_once_to_the_ledger_scale_and_usd_is_shown_but_not_compared()
    {
        var port = Port(Answer(Valuation(Lira, true, 900.004m, 60m, 40m), Valuation(Dollar, false, 60m, 4m, 2.6667m)));

        var answer = await port.ReadCurrentAsync(Company);

        Assert.Equal((AccountingSubledgerReadOutcomeV1.Found, (DateTimeOffset?)At), (answer.Outcome, answer.ReadAtUtc));
        Assert.Equal(new AccountingSubledgerBalanceV1(Lira, 1000.00m), Assert.Single(answer.Balances));
        var detail = answer.StockDetail!;
        Assert.Equal(("1000", 2, "1000.004", "Value"), (detail.RoundedTotal, detail.Scale, detail.Compared.ExactTotal, detail.Compared.Status));
        Assert.Equal([(AccountingStockValuePartsV1.OnHand, "900.004"), (AccountingStockValuePartsV1.HeldElsewhere, "60"),
            (AccountingStockValuePartsV1.InTransit, "40")], detail.Compared.Parts.Select(part => (part.Part, part.Amount!)));
        var usd = Assert.Single(detail.ParallelValuations);
        Assert.Equal((Dollar, "66.6667"), (usd.CurrencyId, usd.ExactTotal));
    }

    [Theory]
    [InlineData("10.005", "10.01")]
    [InlineData("10.0049", "10")]
    public async Task Rounding_is_the_shared_half_away_from_zero_money_rule(string exact, string rounded)
    {
        var amount = decimal.Parse(exact, System.Globalization.CultureInfo.InvariantCulture);
        var answer = await Port(Answer(Valuation(Lira, true, amount, 0m, 0m))).ReadCurrentAsync(Company);

        Assert.Equal(rounded, answer.StockDetail!.RoundedTotal);
        Assert.Equal(decimal.Parse(rounded, System.Globalization.CultureInfo.InvariantCulture), Assert.Single(answer.Balances).Amount);
    }

    [Fact]
    public async Task An_unreadable_part_or_scale_is_unavailable_with_the_parts_shown_and_a_refusal_is_denied()
    {
        var held = InventoryCompanyStockValuationV1.Of(Lira, true,
        [
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.OnHand, 10m, 1),
            InventoryCompanyStockValueComponentV1.ForUnavailable(InventoryCompanyStockValuePartV1.HeldElsewhere,
                InventoryCompanyStockValueUnavailableCodesV1.HeldElsewhereCostUnknown, HeldLocation, HeldProduct, 1),
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.InTransit, 0m, 0),
        ]);
        var unavailable = await Port(Answer(held)).ReadCurrentAsync(Company);
        Assert.Equal((AccountingSubledgerReadOutcomeV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
            (unavailable.Outcome, unavailable.Reason));
        Assert.Empty(unavailable.Balances);
        Assert.Equal(("Unavailable", InventoryCompanyStockValueUnavailableCodesV1.HeldElsewhereCostUnknown, (string?)null),
            (unavailable.StockDetail!.Compared.Status, unavailable.StockDetail.Compared.UnavailableCode,
                unavailable.StockDetail.RoundedTotal));
        // Where the owner found it is carried to the detail (the valuation and its part).
        Assert.Equal(((Guid?)HeldLocation, (Guid?)HeldProduct), (unavailable.StockDetail.Compared.UnavailableLocationId,
            unavailable.StockDetail.Compared.UnavailableProductId));
        var heldPart = unavailable.StockDetail.Compared.Parts.Single(part => part.Part == AccountingStockValuePartsV1.HeldElsewhere);
        Assert.Equal(((Guid?)HeldLocation, (Guid?)HeldProduct), (heldPart.UnavailableLocationId, heldPart.UnavailableProductId));

        // The owner saw its state move during the read (twice): Unavailable with its own reason, never a figure.
        var moved = await Port(InventoryCompanyStockValueAnswerV1.ConcurrentChange(Company, At)).ReadCurrentAsync(Company);
        Assert.Equal((AccountingSubledgerReadOutcomeV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.StockValueConcurrentChange,
            (AccountingStockValueDetailV1?)null), (moved.Outcome, moved.Reason, moved.StockDetail));

        var noScale = await Port(Answer(Valuation(Lira, true, 1m, 0m, 0m)), scaleCode: "settings_access_denied")
            .ReadCurrentAsync(Company);
        Assert.Equal(AccountingSubledgerUnavailableReasonsV1.StockValueScaleUnavailable, noScale.Reason);

        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await Port(InventoryCompanyStockValueAnswerV1.Denied()).ReadCurrentAsync(Company)).Outcome);
        // Another company's answer is never taken.
        Assert.Equal(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable,
            (await Port(Answer(Valuation(Lira, true, 1m, 0m, 0m))).ReadCurrentAsync(Guid.NewGuid())).Reason);
    }

    private static InventoryAccountingStockValueReadPortV1 Port(InventoryCompanyStockValueAnswerV1 answer, string? scaleCode = null) =>
        new(new FixedInventory(answer), new AccountingAmountScaleVerifier(new Profiles(scaleCode)));

    private static InventoryCompanyStockValueAnswerV1 Answer(params InventoryCompanyStockValuationV1[] valuations) =>
        InventoryCompanyStockValueAnswerV1.Found(Company, At, valuations);

    private static InventoryCompanyStockValuationV1 Valuation(Guid currency, bool isBase, decimal onHand, decimal elsewhere,
        decimal transit) =>
        InventoryCompanyStockValuationV1.Of(currency, isBase,
        [
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.OnHand, onHand, 1),
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.HeldElsewhere, elsewhere, 1),
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.InTransit, transit, 1),
        ]);

    private sealed class FixedInventory(InventoryCompanyStockValueAnswerV1 answer) : IInventoryCompanyStockValueReadPortV1
    {
        public Task<InventoryCompanyStockValueAnswerV1> ReadCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(answer);
    }

    /// <summary>A SYNTHETIC Settings money profile at scale 2 for the journal-amount key, or the owner's refusal.</summary>
    private sealed class Profiles(string? refusal) : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(AccountingMoneyOperations.JournalAmountV1, operation);
            Assert.Equal(DateOnly.FromDateTime(At.UtcDateTime), effectiveOn);
            return refusal is not null
                ? throw new SettingsPrerequisiteException(refusal)
                : Task.FromResult(new MoneyProfileV1(Company, currencyId, "SYN", operation,
                    new ProfileVersionV1(Guid.Parse("5e0c1a8f-3333-4c2b-9a10-0000000000f1"), 1), 2, IsActive: true,
                    EffectiveFrom: new DateOnly(2026, 1, 1), EffectiveThrough: null));
        }

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
