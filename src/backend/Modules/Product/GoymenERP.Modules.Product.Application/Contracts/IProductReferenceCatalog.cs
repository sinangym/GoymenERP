namespace GoymenERP.Modules.Product.Application.Contracts;

/// <summary>
/// Product-owned reference read port. Implementations resolve the currently
/// authorized, approved catalog; supplied UUIDs are never accepted by shape alone.
/// A missing catalog must reject supplied references rather than invent defaults.
/// </summary>
public interface IProductReferenceCatalog
{
    Task<ProductCodeGroup?> GetCodeGroupAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> IsClassificationValidAsync(Guid groupId, Guid? classId, Guid? familyId,
        CancellationToken cancellationToken);
    Task<bool> IsUnitValidAsync(Guid id, bool requiresKilogram, CancellationToken cancellationToken);
    /// <summary>Native released family decides whether the stock identity is non-steel. Legacy catalogs stay kg-only.</summary>
    Task<bool> IsStockUnitValidAsync(Guid id, Guid? familyId, CancellationToken cancellationToken) =>
        IsUnitValidAsync(id, requiresKilogram: true, cancellationToken);
    /// <summary>
    /// A sales or purchase unit of a service (HZM) card: a known identity among the service trade units (KIM-D125).
    /// A catalogue that cannot tell refuses (fail-closed).
    /// </summary>
    Task<bool> IsServiceTradeUnitValidAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
    Task<bool> IsTrackingPolicyValidAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<ProductFieldError>> ValidateTemplateAsync(Guid? familyId, ProductReferences references,
        CancellationToken cancellationToken);
}

public sealed record ProductCodeGroup(Guid Id, string Name, string Prefix);
public sealed record ProductFieldError(string Field, string Code);

public sealed class ProductValidationException(IReadOnlyList<ProductFieldError> errors)
    : Exception("Ürün alanları geçersiz.")
{
    public IReadOnlyList<ProductFieldError> Errors { get; } = errors;
}
