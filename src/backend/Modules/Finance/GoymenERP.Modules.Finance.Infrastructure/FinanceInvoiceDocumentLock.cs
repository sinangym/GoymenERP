using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D293: one invoice document as both ways into the books see it — an admitted invoice and an opening
/// invoice line. Company, direction, issuer and the number in its comparison form; the date is deliberately not part of it.
/// The issuer of a receivable is the company itself, so a sales number is one document company-wide whichever Cari it is
/// written on; a payable's issuer is the supplier, so two suppliers' equal numbers are two documents.
/// </summary>
internal readonly record struct FinanceInvoiceDocumentIdentity
{
    private FinanceInvoiceDocumentIdentity(Guid companyId, bool receivable, Guid issuerId, string number) =>
        (CompanyId, Receivable, IssuerId, Number) = (companyId, receivable, issuerId, number);

    internal Guid CompanyId { get; }
    internal bool Receivable { get; }
    internal Guid IssuerId { get; }
    internal string Number { get; }

    /// <summary>Null when the number is empty in its comparison form: such a document has no identity to compare or lock.</summary>
    internal static FinanceInvoiceDocumentIdentity? Of(Guid companyId, bool receivable, Guid partyId, string? number) =>
        FinanceInvoiceDocumentNumber.Normalize(number) is { } normalised
            ? new(companyId, receivable, receivable ? companyId : partyId, normalised)
            : null;

    /// <summary>The application lock's name; the number is hashed because a resource name is limited to 255 characters.</summary>
    internal string LockResource => FinanceInvoiceDocumentLock.ResourcePrefix + CompanyId.ToString("D") + ":"
        + (Receivable ? "R" : "P") + ":" + Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(IssuerId.ToString("D") + "|" + Number)));
}

/// <summary>
/// FNS-D293: the SQL application lock that serializes the two ways of booking one invoice. Both the admission save and the
/// opening line's apply take it Exclusive in their own transaction, after the opening cut-off lock (its first step), and
/// then read the other side again; the loser of a race sees the winner's committed row. The cut-off lock alone does not do
/// this: both writers hold it Shared.
/// </summary>
internal static class FinanceInvoiceDocumentLock
{
    internal const string ResourcePrefix = "finance.invoice-document:";
    internal const int LockTimeoutMilliseconds = 15000;

    private const string LockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    /// <summary>
    /// Locks every document until the current transaction ends, in ordinal order of the lock names (two callers with the same
    /// documents never wait for each other in a circle). False: not all were granted, or no transaction is open; the
    /// caller writes nothing. A non-relational provider (synthetic service fixtures) has nothing to lock.
    /// </summary>
    internal static Task<bool> AcquireAsync(FinanceDbContext dbContext, IEnumerable<FinanceInvoiceDocumentIdentity> documents,
        CancellationToken cancellationToken) =>
        AcquireAsync(dbContext, documents.Select(document => document.LockResource), cancellationToken);

    /// <summary>The same for lock names of another document kind (KT-16: one customer return).</summary>
    internal static async Task<bool> AcquireAsync(FinanceDbContext dbContext, IEnumerable<string> lockResources,
        CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational()) return true;
        var resources = lockResources.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (resources.Length == 0) return true;
        if (dbContext.Database.CurrentTransaction?.GetDbTransaction() is not { Connection: { } connection } transaction) return false;
        foreach (var name in resources)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = LockStatement;
            command.CommandTimeout = LockTimeoutMilliseconds / 1000 + 5;
            Add(command, "@resource", DbType.String, name);
            Add(command, "@timeout", DbType.Int32, LockTimeoutMilliseconds);
            try
            {
                if (await command.ExecuteScalarAsync(cancellationToken) is not int code || code < 0) return false;
            }
            catch (DbException)
            {
                return false;
            }
        }

        return true;
    }

    private static void Add(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
