using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Domain.CustomerReceipts;

/// <summary>
/// Q-20261222-11 = A: a customer's goods that arrived without the dispatch document or without a verified weighing. It is a
/// note that they stand there and what is missing, never stock: it has no lot, label, movement or cost, and it does not allow
/// a dispatch without papers. <see cref="DeclaredQuantity"/> is only what the customer said. One receipt completes it, once.
/// </summary>
public sealed record CustomerGoodsArrival
{
    public const int MaximumReferenceLength = 64;
    public const int MaximumResponsibleLength = 128;
    public const int MaximumNoteLength = 1000;

    public CustomerGoodsArrival(Guid id, Guid companyId, Guid ownerPartyId, Guid locationId, DateTimeOffset arrivedAtUtc,
        string? temporaryReference, bool documentMissing, bool weighingMissing, string? responsiblePerson,
        Kilograms? declaredQuantity = null, string? note = null)
    {
        Id = StockIds.Require(id, "Bekleme kaydı");
        CompanyId = StockIds.Require(companyId, "Bekleme kaydının şirketi");
        OwnerPartyId = StockIds.Require(ownerPartyId, "Mal sahibi");
        LocationId = StockIds.Require(locationId, "Bekleme yeri");
        if (ownerPartyId == companyId)
        {
            throw Invalid("Müşteri malının sahibi şirketin kendisi olamaz.");
        }

        ArrivedAtUtc = arrivedAtUtc == default ? throw Invalid("Geliş zamanı zorunludur.") : arrivedAtUtc.ToUniversalTime();
        TemporaryReference = Text(temporaryReference, MaximumReferenceLength)
            ?? throw Invalid("Geçici referans zorunludur, en fazla 64 karakterdir.");
        ResponsiblePerson = Text(responsiblePerson, MaximumResponsibleLength)
            ?? throw Invalid("Sorumlu zorunludur, en fazla 128 karakterdir.");
        if (!documentMissing && !weighingMissing)
        {
            throw Invalid("Eksik unsur seçilmelidir; ikisi de tamamsa mal doğrudan kabul edilir.");
        }

        DocumentMissing = documentMissing;
        WeighingMissing = weighingMissing;
        DeclaredQuantity = declaredQuantity is { Value: <= 0m }
            ? throw Invalid("Beyan edilen miktar boş ya da sıfırdan büyüktür.") : declaredQuantity;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (Note?.Length > MaximumNoteLength)
        {
            throw Invalid("Not en fazla 1000 karakterdir.");
        }
    }

    public Guid Id { get; }

    public Guid CompanyId { get; }

    public Guid OwnerPartyId { get; }

    public Guid LocationId { get; }

    public DateTimeOffset ArrivedAtUtc { get; }

    /// <summary>What is written on the waiting goods; unique in the company, not a stock label.</summary>
    public string TemporaryReference { get; }

    public bool DocumentMissing { get; }

    public bool WeighingMissing { get; }

    public string ResponsiblePerson { get; }

    public Kilograms? DeclaredQuantity { get; }

    public string? Note { get; }

    private static string? Text(string? value, int maximum)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > maximum || trimmed.Any(char.IsControl) ? null : trimmed;
    }

    private static InventoryRuleException Invalid(string message) =>
        new(InventoryRuleCodes.InvalidCustomerReceipt, message);
}
