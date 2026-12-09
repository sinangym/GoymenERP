namespace GoymenERP.BuildingBlocks.Security;

/// <summary>
/// Stable technical identifiers for explicitly accepted ERP personas. These constants do not
/// create roles, seed assignments or grant permissions; Identity remains the owner of stored role
/// definitions and human-approved assignments.
/// </summary>
public static class ErpPersonaRoleCodes
{
    /// <summary>Sinan D2: the sales-support persona that may prepare orders but may not decide its own order.</summary>
    public const string SalesSupport = "SALES_SUPPORT";

    // ROL-D1/D4: technical IDs of the existing role proposal templates. These create no stored role or assignment.
    public const string GeneralManager = "GM";
    public const string SalesManager = "SATM";
    public const string PurchasingManager = "ALMM";
    public const string OperationsManager = "OPM";
    public const string FinanceManager = "FINM";
    public const string AccountingManager = "MUHM";
    // ROL-D4 names the System Administrator "SYS"; its stored role code is SYSTEM_ADMINISTRATOR (setup file role builder,
    // product master assignment, seed). The short template id never matched a stored role, so ROL-D4's "no SYS recipient"
    // check could not fire; the persona id now equals the stored code.
    public const string SystemAdministrator = "SYSTEM_ADMINISTRATOR";

    public static IReadOnlySet<string> ModuleManagers { get; } = new HashSet<string>([
        SalesManager, PurchasingManager, OperationsManager, FinanceManager, AccountingManager], StringComparer.Ordinal);
}
