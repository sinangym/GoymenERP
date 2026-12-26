namespace GoymenERP.BuildingBlocks.Certificates;

/// <summary>
/// Which material certificate (EN 10204) a document LINE asks for (ALS-D169, SAT-D556). Quote, sales order, purchase
/// request and purchase order lines store the same four codes, and dispatch shows them read-only. This is only the
/// REQUEST: the certificate that was received or handed over is a separate record of the module that owns it.
/// <para>A request never blocks a dispatch by itself.</para>
/// </summary>
public static class MaterialCertificateRequestsV1
{
    /// <summary>Belirtilmedi — nobody chose yet. Lines written before the field existed read as this value.</summary>
    public const string NotSpecified = "NotSpecified";

    /// <summary>İstenmiyor — an explicit choice, never the default.</summary>
    public const string NotRequired = "NotRequired";

    /// <summary>EN 10204 3.1.</summary>
    public const string Type31 = "Type31";

    /// <summary>EN 10204 3.2.</summary>
    public const string Type32 = "Type32";

    /// <summary>Every code, in screen order. A module's CHECK constraint lists exactly these.</summary>
    public static IReadOnlyList<string> All { get; } = [NotSpecified, NotRequired, Type31, Type32];

    /// <summary>The longest code; column length for the modules that store it.</summary>
    public const int MaxLength = 16;

    /// <summary>Exact match only: no trimming, no case folding, and null is not a code.</summary>
    public static bool IsKnown(string? code) => code is not null && All.Contains(code, StringComparer.Ordinal);
}
