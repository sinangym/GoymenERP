namespace GoymenERP.Modules.Reporting.Domain;

/// <summary>WP14 problem codes. A code is a wire name; the screen holds the Turkish text.</summary>
public static class ReportingProblemCodesV1
{
    public const string ParameterUnknown = "reporting_parameter_unknown";
    public const string ParameterRequired = "reporting_parameter_required";
    public const string ParameterInvalid = "reporting_parameter_invalid";
    public const string PageInvalid = "reporting_page_invalid";
    public const string FormatInvalid = "reporting_format_invalid";
    public const string PermissionUnregistered = "reporting_permission_unregistered";
    public const string SourceUnavailable = "reporting_source_unavailable";
    public const string SourceNotConnected = "reporting_source_not_connected";
    public const string SourceNotFound = "reporting_source_not_found";
    public const string SourceWindowFull = "reporting_source_window_full";

    /// <summary>YOL-D143: the company has more party accounts than one party balance list run may read (refused, never cut).</summary>
    public const string SourceTooManyAccounts = "reporting_source_too_many_accounts";

    /// <summary>YOL-D144: the company has more stocked labels than one ready-stock run may read (refused, never cut).</summary>
    public const string SourceTooManyLabels = "reporting_source_too_many_labels";

    /// <summary>
    /// YOL-D143 (Sevkiyat raporu): the company has more open order lines than one shipment report run may read, or an order group
    /// too large for the open-order measurement; (İrsaliye satış/alış/fark) the period has more document lines than one run may read
    /// (refused, never cut).
    /// </summary>
    public const string SourceTooManyLines = "reporting_source_too_many_lines";
    public const string TimeZoneUnavailable = "reporting_time_zone_unavailable";
    public const string CommandMetadataInvalid = "reporting_command_metadata_invalid";
    public const string SameKeyPayloadMismatch = "reporting_same_key_payload_mismatch";
    public const string ConcurrentChange = "reporting_concurrent_change";
    public const string VersionMismatch = "reporting_version_mismatch";
    public const string SavedViewInvalid = "reporting_saved_view_invalid";
    public const string SavedViewNameTaken = "reporting_saved_view_name_taken";
    public const string SavedViewPassive = "reporting_saved_view_passive";
    public const string SavedViewLimit = "reporting_saved_view_limit";
}

/// <summary>The closed failure channel of the report centre. Denials disclose no data or company facts.</summary>
public sealed class ReportingException(int statusCode, string code, string? field = null, bool isReplay = false,
    string? originalCorrelationId = null) : Exception(code)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public string? Field { get; } = field;
    public bool IsReplay { get; } = isReplay;
    public string? OriginalCorrelationId { get; } = originalCorrelationId;
}
