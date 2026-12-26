using System.Globalization;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;

/// <summary>ALS-D133 derived information for actual company-wide control holders. Human assignment determines
/// the relevant department official; this reader neither invents a department id nor grants one.</summary>
public sealed class PurchaseUnorderedServiceFollowUpReadV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, IPurchaseUnorderedServiceControlV1 controls, IPurchasingRecordGateV1? records = null)
    : IPurchaseUnorderedServiceFollowUpReadV1
{
    private sealed record Cursor(Guid CompanyId, Guid AcceptanceId, Guid LineId);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public async Task<PurchaseUnorderedServiceFollowUpPageV1> ListMineAsync(string? cursor, CancellationToken token = default)
    {
        var scope = await Require(token); var after = ReadCursor(cursor, scope.Company);
        // ROL-D60: a receipt recorded by another person is followed up only by whoever sees all purchasing records.
        return await records.ReadVisibleAsync(scope.Company, scope.Actor, visibility => ListAsync(scope, after, visibility, token), token);
    }
    private async Task<PurchaseUnorderedServiceFollowUpPageV1> ListAsync((Guid Company, string Actor) scope, Cursor? after, RecordVisibilityV1 visibility,
        CancellationToken token)
    {
        if (db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null || db.ChangeTracker.HasChanges()) throw Failure(503);
        // Bounded immutable occurrence scan, not a broad material list or reservation. Empty pages remain navigable.
        var query = db.UnorderedAcceptances.AsNoTracking().Where(x => x.CompanyId == scope.Company);
        if (!PurchasingRecordVisibilityQueries.SeesAll(visibility))
        {
            var visible = db.UnorderedAcceptanceAttempts.AsNoTracking().VisibleTo(visibility);
            query = query.Where(x => visible.Any(own => own.CompanyId == x.CompanyId && own.AcceptanceId == x.AcceptanceId));
        }

        if (after is not null) query = query.Where(x => x.AcceptanceId.CompareTo(after.AcceptanceId) > 0
            || x.AcceptanceId == after.AcceptanceId && x.AcceptanceLineId.CompareTo(after.LineId) > 0);
        var rows = await query.OrderBy(x => x.AcceptanceId).ThenBy(x => x.AcceptanceLineId).Take(21).ToArrayAsync(token);
        await Fence(scope, token); var result = new List<PurchaseUnorderedServiceFollowUpV1>();
        foreach (var row in rows.Take(20))
        {
            var occurrence = PurchaseUnorderedAcceptanceStoreV1.Restore(row); var source = occurrence.Source;
            if (source.CompanyId != scope.Company) throw Failure(503);
            if (source.Subject is not PurchaseUnorderedServiceSubjectV1 service || WorkInboxRulesV1.SameUser(scope.Actor, occurrence.RecordedBy)) continue;
            if (source.Declaration is null) throw Failure(503); // Never invent the missing business day or a ready control.
            var control = await controls.ReadRecordedAsync(source.AcceptanceId, source.AcceptanceLineId, token);
            await Fence(scope, token);
            if (control is not null) continue; // Native read revalidates retained version/hash/profile before returning it.
            result.Add(new(source.AcceptanceId, source.AcceptanceLineId, source.Version.ToString(CultureInfo.InvariantCulture),
                service.ServiceTypeId, service.ServiceTypeVersion, source.UnitId, source.AcceptedQuantity, source.OccurredAtUtc));
        }
        await Fence(scope, token);
        var last = rows.Take(20).LastOrDefault();
        var next = rows.Length > 20 && last is not null ? Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Cursor(scope.Company, last.AcceptanceId, last.AcceptanceLineId), Json))) : null;
        return new(scope.Company, result, next);
    }
    private async Task<(Guid Company, string Actor)> Require(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw Failure(401);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Failure(403);
        var id = company.CompanyId; var actor = user.UserId!;
        var grant = await authority.RevalidatePermissionScopeAsync(PurchaseUnorderedServiceControlContractV1.Permission, id, token);
        token.ThrowIfCancellationRequested();
        if (grant is not { IsGranted: true, IsCompanyWide: true } || !company.IsResolved || company.CompanyId != id
            || !user.IsAuthenticated || user.UserId != actor || !user.CanAccessCompany(id)) throw Failure(403);
        return (id, actor);
    }
    private async Task Fence((Guid Company, string Actor) scope, CancellationToken token) { if (await Require(token) != scope) throw Failure(403); }
    private static Cursor? ReadCursor(string? value, Guid company)
    {
        if (value is null) return null;
        try
        {
            if (value.Length is 0 or > 2048) throw Failure(400);
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(value));
            using var parsed = JsonDocument.Parse(text);
            var names = parsed.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            if (names.Length != 3 || names.Distinct(StringComparer.Ordinal).Count() != 3
                || names.Any(x => x is not ("companyId" or "acceptanceId" or "lineId"))) throw Failure(400);
            var result = JsonSerializer.Deserialize<Cursor>(text, Json);
            if (result is null || result.CompanyId != company || result.AcceptanceId == Guid.Empty || result.LineId == Guid.Empty) throw Failure(400);
            return result;
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException) { throw Failure(400); }
    }
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed" : status is 401 or 403 ? "forbidden" : "service_unavailable");
}
