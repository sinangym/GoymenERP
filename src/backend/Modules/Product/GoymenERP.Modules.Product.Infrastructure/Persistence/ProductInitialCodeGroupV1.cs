namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// The source-stamped Product code groups approved for normal authoring. Every technical id is
/// UUIDv5(namespace, lower-case prefix), where namespace is UUIDv5(URL,
/// <c>https://github.com/sinangym/GoymenERP/product/code-groups</c>); <c>Sac</c>/<c>SAC</c> is
/// UUIDv5(namespace, <c>sac</c>). An id is assigned once; it is not a business code and must never be
/// reused for another group. Groups are global (group-shared master data, no CompanyId), as SAC.
/// </summary>
public static class ProductInitialCodeGroupV1
{
    public const string SourceRef = "issue66-5979389135";

    /// <summary>
    /// KIM-D89/KIM-D106 (BRP, INS, HAD opened by migration like SAC) and KIM-D108 (HRD, HZM opened the
    /// same way). Display names follow the scope words of KIM-D89 and KIM-D108.
    /// </summary>
    public const string OpeningGroupsSourceRef = "KIM-D106+KIM-D108";

    public static readonly Guid NamespaceId = Guid.Parse("4a97dc56-91c7-57f3-bf78-0652ab82b266");
    public static readonly Guid SacGroupId = Guid.Parse("829e576d-c635-502a-97b8-9d5074c9d6a0");
    public static readonly Guid BrpGroupId = Guid.Parse("7cc2cccb-1ae9-50da-bd96-9a36e630a785");
    public static readonly Guid InsGroupId = Guid.Parse("7ced2162-4fec-51f4-ad79-1b86b0591adb");
    public static readonly Guid HadGroupId = Guid.Parse("c24b6c61-c6e6-55b6-a9e9-fe856080916f");
    public static readonly Guid HrdGroupId = Guid.Parse("f8d0e107-caca-552b-ac23-8117f4d80f4a");
    /// <summary>HZM; its card rules (no stock unit, no family) live in <c>ProductServiceCodeGroupV1</c>.</summary>
    public static readonly Guid HzmGroupId = Application.ProductServiceCodeGroupV1.HzmGroupId;

    public static ProductCodeGroupRow Sac() => ProductCodeGroupRow.Define(SacGroupId, "Sac", "SAC");
    public static ProductCodeGroupRow Brp() => ProductCodeGroupRow.Define(BrpGroupId, "Boru ve profil", "BRP");
    public static ProductCodeGroupRow Ins() =>
        ProductCodeGroupRow.Define(InsGroupId, "İnşaat demiri ve çelik hasır", "INS");
    public static ProductCodeGroupRow Had() => ProductCodeGroupRow.Define(HadGroupId, "Hadde profili", "HAD");
    public static ProductCodeGroupRow Hrd() => ProductCodeGroupRow.Define(HrdGroupId, "Hurda", "HRD");
    public static ProductCodeGroupRow Hzm() => ProductCodeGroupRow.Define(HzmGroupId, "Hizmet", "HZM");

    /// <summary>The five groups released by <c>ReleaseOpeningProductCodeGroups</c>, in migration order.</summary>
    public static IReadOnlyList<ProductCodeGroupRow> OpeningGroups() => [Brp(), Ins(), Had(), Hrd(), Hzm()];

    /// <summary>
    /// The stockable groups whose cards cannot be activated while they have no family (SINAN-CEVAP 2026-12-09 on
    /// Issue #1189, "Aile gelmeden aktif olmasın": SAC, BRP, INS, HAD; KIM-D108, DEC-PRD-010). Such a card is still
    /// created (and imported) as a draft and waits there until its family is assigned. HRD and HZM are not listed:
    /// the decision names only the four stockable groups.
    /// </summary>
    public static IReadOnlySet<Guid> FamilyRequiredForActivationGroupIds { get; } =
        new HashSet<Guid> { SacGroupId, BrpGroupId, InsGroupId, HadGroupId };

    /// <summary>Every released group after the latest code-group migration: SAC plus the opening groups.</summary>
    public static IReadOnlyList<ProductCodeGroupRow> Released() => [Sac(), .. OpeningGroups()];
}
