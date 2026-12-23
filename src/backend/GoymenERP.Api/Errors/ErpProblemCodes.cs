namespace GoymenERP.Api.Errors;

public static class ErpProblemCodes
{
    public const string AuthenticationRequired = "authentication_required";

    public const string CompanyContextInvalid = "company_context_invalid";

    public const string CorrelationMetadataInvalid = "correlation_metadata_invalid";

    public const string Forbidden = "forbidden";

    public const string InternalError = "internal_error";

    public const string ServiceUnavailable = "service_unavailable";

    /// <summary>SQL Server rolled the transaction back to end a lock cycle: retry with the same idempotency key.</summary>
    public const string TransientConflict = "erp_transient_conflict";
}
