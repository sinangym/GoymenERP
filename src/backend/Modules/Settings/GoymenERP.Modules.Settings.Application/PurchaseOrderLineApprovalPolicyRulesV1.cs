using System.Globalization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Application;

/// <summary>What a line approval policy may contain. No limit, person or department is chosen here.</summary>
public static class PurchaseOrderLineApprovalPolicyRulesV1
{
    public const int MaximumReasonLength = 4000;
    public const int MaximumDepartments = 100;
    public const int MaximumDepartmentNameLength = 100;
    public const int AmountScale = 2;
    public const decimal MaximumAmount = 9_999_999_999_999_999.99m; // SQL decimal(18,2).

    /// <summary>An empty limit is "not entered"; anything else is an exact, non-negative amount with at most <see cref="AmountScale"/> decimals.</summary>
    public static bool TryLimit(string? text, out decimal? limit)
    {
        limit = null;
        if (text is null) return true;
        if (!PurchaseInvoiceVariancePolicyRulesV1.TryValue(text, out var value) || !IsLimit(value)) return false;
        limit = value;
        return true;
    }

    public static bool IsLimit(decimal? limit) =>
        limit is null || (limit is >= 0m and <= MaximumAmount && decimal.Round(limit.Value, AmountScale) == limit);

    /// <summary>Every department has its own identity and its own trimmed name; the responsible person may still be missing.</summary>
    public static bool AreDepartments(IReadOnlyList<SettingsPurchaseApprovalDepartmentV1> departments) =>
        departments.Count <= MaximumDepartments
        && departments.All(item => item is not null && item.DepartmentId != Guid.Empty && item.ResponsibleUserId != Guid.Empty
            && !string.IsNullOrWhiteSpace(item.Name) && item.Name.Length <= MaximumDepartmentNameLength && item.Name.Trim() == item.Name)
        && departments.Select(item => item.DepartmentId).Distinct().Count() == departments.Count
        && departments.Select(item => item.Name.ToUpper(CultureInfo.GetCultureInfo("tr-TR"))).Distinct(StringComparer.Ordinal).Count() == departments.Count;

    /// <summary>A policy may be on only when nobody would have to guess: both limits, the second manager and every department's person.</summary>
    public static bool IsComplete(decimal? departmentLimit, decimal? investmentUpperLimit, Guid? secondManagerUserId,
        IReadOnlyList<SettingsPurchaseApprovalDepartmentV1> departments) =>
        departmentLimit is not null && investmentUpperLimit is not null && secondManagerUserId is not null
        && departments.Count > 0 && departments.All(item => item.ResponsibleUserId is not null);

    public static bool TryVersion(string? text, out long version) => PurchaseInvoiceVariancePolicyRulesV1.TryVersion(text, out version);

    public static string? Text(decimal? limit) => limit?.ToString("0.##", CultureInfo.InvariantCulture);
    public static string Text(long version) => version.ToString(CultureInfo.InvariantCulture);
}
