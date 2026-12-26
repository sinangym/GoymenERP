using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// İP-08 / M1b host adapter: answers Accounting's <see cref="IAccountingStockValueReadPortV1"/> through Inventory's own
/// contract (<see cref="IInventoryCompanyStockValueReadPortV1"/>; no Inventory table is read and nothing is valued here).
/// Inventory measures its own cost-disclosure permission for the server's actor and reads only the server-resolved company.
/// decision:
/// <list type="bullet">
/// <item>(1) The company-base-currency (TL) total is rounded ONCE, before the comparison, with the shared money rounding
/// <see cref="Money.Round(decimal, Guid, int)"/> (SAT-D11, half away from zero) to the scale of the ledger currency's
/// Settings journal-amount profile (<see cref="AccountingAmountScaleVerifier.ReadProfileAsync"/>, the scale every journal
/// amount is checked against). No scale is guessed: an unreadable profile leaves the row Unavailable.</item>
/// <item>(2) Only TL is compared; every other cost-currency valuation (USD) is a parallel valuation of the SAME stock and
/// is carried in the detail for information only.</item>
/// <item>(3)(4) The total includes goods held elsewhere and in transit at Inventory's recorded costs; the parts are shown in
/// the detail. Any unreadable part makes the row Unavailable, never a smaller total.</item>
/// </list>
/// </summary>
public sealed class InventoryAccountingStockValueReadPortV1(
    IInventoryCompanyStockValueReadPortV1 inventory,
    AccountingAmountScaleVerifier scales) : IAccountingStockValueReadPortV1
{
    public async Task<AccountingSubledgerReadAnswerV1> ReadCurrentAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return AccountingSubledgerReadAnswerV1.Denied();
        }

        return await MapAsync(companyId, await inventory.ReadCurrentAsync(cancellationToken), scales, cancellationToken);
    }

    /// <summary>
    /// Inventory's stock value answer as the stock sub-ledger row reads it (Q-19 v2.4: the opening approval's fence re-read
    /// is mapped by this same rule, so the gate's figure and the fence's figure are comparable to the kuruş).
    /// </summary>
    internal static async Task<AccountingSubledgerReadAnswerV1> MapAsync(Guid companyId, InventoryCompanyStockValueAnswerV1? answer,
        AccountingAmountScaleVerifier scales, CancellationToken cancellationToken)
    {
        if (answer is null)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        if (answer.Outcome == InventoryCompanyStockValueOutcomeV1.Denied)
        {
            return AccountingSubledgerReadAnswerV1.Denied();
        }

        if (answer.Outcome == InventoryCompanyStockValueOutcomeV1.ConcurrentChange)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.StockValueConcurrentChange);
        }

        if (answer.Outcome != InventoryCompanyStockValueOutcomeV1.Found || answer.CompanyId != companyId
            || answer.ReadAtUtc is not { } readAt
            || answer.Valuations.Where(valuation => valuation.IsCompanyBaseCurrency).ToArray() is not [var book])
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        var compared = Valuation(book);
        var parallel = answer.Valuations.Where(valuation => !valuation.IsCompanyBaseCurrency).Select(Valuation).ToArray();
        if (book.Status != InventoryCompanyStockValuationStatusV1.Value || book.Amount is not { } exact || exact < 0m)
        {
            return AccountingSubledgerReadAnswerV1.UnavailableStock(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable,
                readAt, new AccountingStockValueDetailV1(compared, null, null, parallel));
        }

        int scale;
        try
        {
            scale = (await scales.ReadProfileAsync(companyId, book.CurrencyId, DateOnly.FromDateTime(readAt.UtcDateTime),
                cancellationToken)).Scale;
        }
        catch (AccountingAmountScaleException)
        {
            return AccountingSubledgerReadAnswerV1.UnavailableStock(
                AccountingSubledgerUnavailableReasonsV1.StockValueScaleUnavailable, readAt,
                new AccountingStockValueDetailV1(compared, null, null, parallel));
        }

        var rounded = Money.Round(exact, book.CurrencyId, scale).Amount;
        return AccountingSubledgerReadAnswerV1.Found([new AccountingSubledgerBalanceV1(book.CurrencyId, rounded)], readAt,
            new AccountingStockValueDetailV1(compared, Text(rounded), scale, parallel));
    }

    private static AccountingStockValuationV1 Valuation(InventoryCompanyStockValuationV1 valuation) =>
        new(valuation.CurrencyId, Status(valuation.Status), valuation.Amount is { } amount ? Text(amount) : null,
            valuation.UnavailableCode, valuation.UnavailableLocationId, valuation.UnavailableProductId,
            [.. valuation.Components.Select(component => new AccountingStockValuePartV1(Part(component.Part),
                Status(component.Status), component.Amount is { } value ? Text(value) : null, component.UnavailableCode,
                component.UnavailableLocationId, component.UnavailableProductId))]);

    private static string Part(InventoryCompanyStockValuePartV1 part) => part switch
    {
        InventoryCompanyStockValuePartV1.OnHand => AccountingStockValuePartsV1.OnHand,
        InventoryCompanyStockValuePartV1.HeldElsewhere => AccountingStockValuePartsV1.HeldElsewhere,
        InventoryCompanyStockValuePartV1.InTransit => AccountingStockValuePartsV1.InTransit,
        _ => throw new InvalidOperationException("Tanınmayan stok değeri parçası."),
    };

    private static string Status(InventoryCompanyStockValuationStatusV1 status) =>
        status == InventoryCompanyStockValuationStatusV1.Value ? "Value" : "Unavailable";

    private static string Text(decimal value) => AccountingSubledgerReconciliationServiceV1.AmountText(value);
}
