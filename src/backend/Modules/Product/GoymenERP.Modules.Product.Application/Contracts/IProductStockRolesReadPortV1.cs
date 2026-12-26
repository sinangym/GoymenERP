namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Read port V1, owned by Product: the card's own "satılabilir" and "üretim girdisi" marks, so that Inventory can SUGGEST the stock class
/// of a production output. It decides nothing and needs no sales or product permission: the person recording the output reads it. Like
/// the other Product reference reads the consumer measures its own permission; the read requires current membership of the resolved company.
/// One answer per distinct product, in the order asked. More than <see cref="MaximumProducts"/> or an empty id is an
/// <see cref="ArgumentException"/>.
/// </summary>
public interface IProductStockRolesReadPortV1
{
    const int MaximumProducts = 200;

    Task<IReadOnlyList<ProductStockRolesAnswerV1>> ReadAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);
}

public enum ProductStockRolesOutcomeV1
{
    Found = 1,
    NotFound = 2,

    /// <summary>The card, or the reader's company, could not be read; never to be taken as "not marked".</summary>
    Unavailable = 3,
}

/// <summary>
/// <see cref="Sellable"/> and <see cref="ProductionInput"/> are null while nobody has evaluated the mark; that is not "false" and no
/// default is filled in. The version is given only for a card that was found.
/// </summary>
public sealed record ProductStockRolesAnswerV1(Guid ProductId, ProductStockRolesOutcomeV1 Outcome, string? ProductVersion = null,
    bool? Sellable = null, bool? ProductionInput = null);
