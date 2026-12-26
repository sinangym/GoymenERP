using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Reporting.Infrastructure.Lists;

/// <summary>
/// One column of an exported list. With a <paramref name="Permission"/> (a price or amount) the whole column is left out for a reader
/// who does not hold it: neither its header nor a hint of it reaches the file.
/// </summary>
public sealed record ListExportColumn<TRow>(string Id, string Header, ReportingColumnKindV1 Kind, Func<TRow, string?> Value, string? Permission = null);

/// <summary>
/// The list as its screen asks for it. <paramref name="Read"/> is the OWNER's authorized read with the screen's filters: it returns the
/// rows this reader may see, at most the given number, and null when the owner could not answer. <paramref name="HoldsReadRight"/> is only
/// for an owner whose read right is not in the permission catalogue (Product's group-wide assignment): it is measured in place of
/// <paramref name="ReadPermission"/>, which then only names the right in the audit event. <paramref name="ExportPermission"/> is for a list
/// whose export is a right of its own (KLN-D158): it is asked in addition to the read right and is the one the audit event names.
/// </summary>
public sealed record ListExportRequest<TRow>(string ListId, string Title, string? Format, string ReadPermission,
    IReadOnlyDictionary<string, string> Filters, IReadOnlyList<ListExportColumn<TRow>> Columns,
    Func<int, CancellationToken, Task<IReadOnlyList<TRow>?>> Read, Func<CancellationToken, Task<bool>>? HoldsReadRight = null,
    string? ExportPermission = null);

public static class ListExportLimits
{
    /// <summary>A longer list is refused, never cut: the reader narrows the filters.</summary>
    public const int MaximumRows = 10_000;

    public const string TooLargeCode = "list_export_too_large";
}

public interface IListExportService
{
    Task<ReportingFileV1> ExportAsync<TRow>(ListExportRequest<TRow> request, CancellationToken cancellationToken = default);
}

/// <summary>
/// AG-039: the one way a list leaves the system as a file. KLN-D152: who may read the list may export it, no separate export permission
/// is asked, except for a list that names one (KLN-D158: the Cari list). The list's own read permission is measured before the read and again before and after the record is saved; which records
/// that person sees is decided by the owner's read, as on the screen. One append-only export record and its audit event (who, which list, which filters, which columns, how many rows, content hash) are written before the bytes leave.
/// </summary>
public sealed class ListExportService(
    ReportingDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider time) : IListExportService
{
    private const string SpreadsheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int FiltersMaximumLength = 4000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record ReadRight(string Name, Func<CancellationToken, Task<bool>>? Holds, string? Export);

    private sealed record Actor(Guid CompanyId, string ActorId, Guid ActorUserId);

    public async Task<ReportingFileV1> ExportAsync<TRow>(ListExportRequest<TRow> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var actor = RequireActor();
        var right = new ReadRight(request.ReadPermission, request.HoldsReadRight, request.ExportPermission);
        var roles = await RequireAsync(actor, right, new HashSet<string>(), cancellationToken);
        if (request.Format is not (ReportingApiV1.FormatCsv or ReportingApiV1.FormatXlsx))
        {
            throw new ReportingException(400, ReportingProblemCodesV1.FormatInvalid);
        }

        var filters = JsonSerializer.Serialize(new SortedDictionary<string, string>(request.Filters.ToDictionary(), StringComparer.Ordinal), Json);
        if (filters.Length > FiltersMaximumLength)
        {
            throw new ReportingException(400, ReportingProblemCodesV1.ParameterInvalid);
        }

        var columns = new List<ListExportColumn<TRow>>();
        var columnPermissions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in request.Columns)
        {
            if (column.Permission is null || columnPermissions.Contains(column.Permission) || await HoldsAsync(actor, column.Permission, cancellationToken))
            {
                columns.Add(column);
                if (column.Permission is not null) columnPermissions.Add(column.Permission);
            }
        }

        var read = await request.Read(ListExportLimits.MaximumRows + 1, cancellationToken)
            ?? throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        RequireStill(actor);
        if (read.Count > ListExportLimits.MaximumRows)
        {
            throw new ReportingException(422, ListExportLimits.TooLargeCode);
        }

        // The writer prints a column id it does not know as it is, so the list's own Turkish header goes in as the id.
        var sheet = columns.Select(column => new ReportingSheetColumnV1(column.Header, column.Kind)).ToArray();
        var rows = read.Select(row => (IReadOnlyList<string?>)columns.Select(column => column.Value(row)).ToArray()).ToArray();
        var content = request.Format == ReportingApiV1.FormatCsv
            ? ReportingFileWritersV1.Csv(sheet, rows)
            : ReportingFileWritersV1.Xlsx(request.Title, sheet, rows);

        // What decided the content is measured again: losing a price permission meanwhile must not let the price column out.
        var now = time.GetUtcNow();
        var record = new ReportingExportRow
        {
            CompanyId = actor.CompanyId, Id = Guid.NewGuid(), ActorUserId = actor.ActorUserId, Kind = ReportingExportKindsV1.ReportPage,
            ReportId = "list." + request.ListId, Format = request.Format, ParametersJson = filters,
            ColumnsJson = JsonSerializer.Serialize(columns.Select(column => column.Id), Json), Page = 1, PageSize = ListExportLimits.MaximumRows,
            RowCount = rows.Length, ByteLength = content.Length, ContentSha256 = ReportingFileWritersV1.Sha256(content), RecordedAtUtc = now,
            CorrelationId = correlation.IsResolved ? correlation.CorrelationId : Guid.NewGuid().ToString("N"),
            CausationId = correlation.IsResolved ? correlation.CausationId : null,
        };
        await RecordAsync(actor, record, roles, right, columnPermissions, cancellationToken);
        return new ReportingFileV1(record.Id,
            string.Create(CultureInfo.InvariantCulture, $"{request.ListId}-{now:yyyyMMdd'T'HHmmss'Z'}.{request.Format}"),
            request.Format == ReportingApiV1.FormatCsv ? "text/csv; charset=utf-8" : SpreadsheetType, content, record.ContentSha256, rows.Length);
    }

    private async Task RecordAsync(Actor actor, ReportingExportRow record, IReadOnlyList<string> roles, ReadRight right,
        IReadOnlySet<string> columnPermissions, CancellationToken cancellationToken)
    {
        var after = JsonSerializer.Serialize(new
        {
            listId = record.ReportId, format = record.Format, filters = JsonSerializer.Deserialize<JsonElement>(record.ParametersJson),
            columns = JsonSerializer.Deserialize<JsonElement>(record.ColumnsJson), rowCount = record.RowCount, byteLength = record.ByteLength,
            contentSha256 = record.ContentSha256,
        }, Json);
        var auditEvent = new AuditEventDraft(actor.CompanyId, "reporting.list.exported.v1", "Reporting.Export", record.Id.ToString("D"), "Export",
            null, 1, AuditActorTypes.User, actor.ActorId, right.Export ?? right.Name, roles, "{}", after, "Liste dışa aktarıldı.", null,
            AuditAiInvolvement.None, null, correlation.IsResolved ? correlation.SourceChannel : SourceChannels.Web,
            correlation.IsResolved ? correlation.ClientIpAddress : null, correlation.IsResolved ? correlation.UserAgent : null,
            record.CorrelationId, record.CausationId, "list-export:" + record.Id.ToString("D"));
        try
        {
            await using var transaction = database.Database.IsRelational()
                ? await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                : null;
            await RequireAsync(actor, right, columnPermissions, cancellationToken);
            database.Exports.Add(record);
            audit.Enqueue(auditEvent);
            await database.SaveChangesAsync(cancellationToken);
            await RequireAsync(actor, right, columnPermissions, cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Without its record nothing leaves the system.
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    // ---- Authority fence -------------------------------------------------------------------------------------------------

    private Actor RequireActor()
    {
        if (!user.IsAuthenticated || !Guid.TryParse(user.UserId, out var actorUserId) || actorUserId == Guid.Empty)
        {
            throw new ReportingException(401, "unauthenticated");
        }

        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
        {
            throw new ReportingException(403, "forbidden");
        }

        return new Actor(company.CompanyId, user.UserId!, actorUserId);
    }

    private void RequireStill(Actor actor)
    {
        if (!user.IsAuthenticated || user.UserId != actor.ActorId || !company.IsResolved || company.CompanyId != actor.CompanyId
            || !user.CanAccessCompany(actor.CompanyId))
        {
            throw new ReportingException(403, "forbidden");
        }
    }

    /// <summary>A read limited to some records is enough for the list; a price column needs its permission for the whole company.</summary>
    private async Task<IReadOnlyList<string>> RequireAsync(Actor actor, ReadRight right, IReadOnlySet<string> columnPermissions,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> roles = [];
        if (right.Holds is null)
        {
            var read = await MeasureAsync(actor, right.Name, cancellationToken);
            if (!read.IsGranted) throw new ReportingException(403, "forbidden");
            roles = [.. read.RoleCodes.Order(StringComparer.Ordinal)];
        }
        else if (!await right.Holds(cancellationToken))
        {
            throw new ReportingException(403, "forbidden");
        }

        if (right.Export is not null)
        {
            var export = await MeasureAsync(actor, right.Export, cancellationToken);
            if (export is not { IsGranted: true, IsCompanyWide: true }) throw new ReportingException(403, "forbidden");
            roles = [.. export.RoleCodes.Order(StringComparer.Ordinal)];
        }

        RequireStill(actor);
        foreach (var permission in columnPermissions)
        {
            if (!await HoldsAsync(actor, permission, cancellationToken)) throw new ReportingException(403, "forbidden");
        }

        return roles;
    }

    private async Task<bool> HoldsAsync(Actor actor, string permission, CancellationToken cancellationToken) =>
        await MeasureAsync(actor, permission, cancellationToken) is { IsGranted: true, IsCompanyWide: true };

    private async Task<PermissionScope> MeasureAsync(Actor actor, string permission, CancellationToken cancellationToken)
    {
        if (!ErpPermissions.IsKnown(permission)) throw new ReportingException(503, ReportingProblemCodesV1.PermissionUnregistered);
        var granted = await authority.RevalidatePermissionScopeAsync(permission, actor.CompanyId, cancellationToken);
        RequireStill(actor);
        return granted;
    }
}
