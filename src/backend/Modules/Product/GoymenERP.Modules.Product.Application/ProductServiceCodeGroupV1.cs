namespace GoymenERP.Modules.Product.Application;

/// <summary>
/// The service (HZM, "Hizmet") code group's own card rules. SINAN-CEVAP 2026-12-09 on Issue #1189 (comment
/// 7560369948; KIM-D67, KIM-D108, KIM-D125, DEC-PRD-010):
/// <list type="bullet">
/// <item>an HZM card has NO stock unit; it has only a sales and a purchase unit, each card picking its own from
/// kg, sefer, saat and adet (KIM-D125; SINAN-CEVAP 7568477609 replaced ton with kg; the identities are listed by the Product infrastructure, which reads
/// the Settings unit catalogue);</item>
/// <item>an HZM card has no family: "no stock, sellable and purchasable" comes from the code group itself, and
/// "no activation without a family" applies only to SAC/BRP/INS/HAD.</item>
/// </list>
/// The group id is the UUIDv5 the opening migration published (<c>ReleaseOpeningProductCodeGroups</c>); it is
/// assigned once and is the same value as <c>ProductInitialCodeGroupV1.HzmGroupId</c>, which reads it from here.
/// </summary>
public static class ProductServiceCodeGroupV1
{
    public static readonly Guid HzmGroupId = Guid.Parse("06c8b876-2a0c-5abd-a210-bcb78c66c1fa");

    /// <summary>Whether a card of this code group is a service card (no stock unit, no family).</summary>
    public static bool IsService(Guid groupId) => groupId == HzmGroupId;
}
