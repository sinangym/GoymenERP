using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;

/// <summary>Read-only projection of native commercial candidates. Deliberately NOT IWorkInboxSourceV1:
/// it registers no approval/rule/duration, assigns no person and persists nothing.</summary>
public sealed class PurchaseUnorderedCommercialFollowUpReadV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, IPurchaseUnorderedCommercialReviewServiceV1 commercial,
    IPurchasingRecordGateV1? records = null)
    : IPurchaseUnorderedCommercialFollowUpReadV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, PropertyNameCaseInsensitive = false };
    private sealed record Cursor(Guid CompanyId, Guid InvoiceId, string InvoiceVersion, int LineNumber, int CandidatePage);

    public async Task<PurchaseUnorderedCommercialFollowUpPageV1> ListMineAsync(string? cursor, CancellationToken token = default)
    {
        var scope = await RequireAsync(token);
        var continuation = ReadCursor(cursor, scope.Company);
        // ROL-D60: only the invoices the person sees are walked, so neither an item nor a cursor names another one.
        if (continuation is not null) await records.RequireVisibleAsync(PurchasingRecordKindV1.IncomingInvoice, scope.Company, scope.Actor, continuation.InvoiceId, token);
        return await records.ReadVisibleAsync(scope.Company, scope.Actor, visibility => ListAsync(scope, continuation, visibility, token), token);
    }

    private async Task<PurchaseUnorderedCommercialFollowUpPageV1> ListAsync((Guid Company, string Actor) scope, Cursor? continuation,
        RecordVisibilityV1 visibility, CancellationToken token)
    {
        if (db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null || db.ChangeTracker.HasChanges()) throw Failure(503);
        var snapshot = continuation is null ? await FirstAfterAsync(null, visibility, token)
            : await CurrentAsync(continuation.InvoiceId, token);
        await Fence(scope, token);
        if (snapshot is null)
        {
            if (continuation is not null) throw Failure(409);
            return new(scope.Company, [], null);
        }
        if (snapshot.CompanyId != scope.Company || continuation is not null && Text(snapshot.Version) != continuation.InvoiceVersion) throw Failure(409);
        var invoice = snapshot.Restore();
        var lines = invoice.Lines.Where(line => PurchaseUnorderedCommercialReviewRulesV1.SupportsCandidateLine(invoice, line))
            .OrderBy(line => line.LineNo).ToArray();
        var line = continuation is null ? lines.FirstOrDefault() : lines.SingleOrDefault(x => x.LineNo == continuation.LineNumber);
        if (continuation is not null && (line is null && continuation.LineNumber != 0
            || continuation.LineNumber == 0 && lines.Length != 0)) throw Failure(409);
        IReadOnlyList<PurchaseUnorderedCommercialFactsV1> candidates = [];
        string? next;
        if (line is null) next = await NextInvoiceAsync(invoice.Id, scope.Company, visibility, token);
        else
        {
            var page = await commercial.ReadCandidatesAsync(new(invoice.Id, line.Id, Text(invoice.Version), continuation?.CandidatePage ?? 0), token);
            await Fence(scope, token);
            if (page.CompanyId != scope.Company || page.InvoiceId != invoice.Id || page.InvoiceLineId != line.Id
                || page.InvoiceVersion != Text(invoice.Version) || page.PageIndex != (continuation?.CandidatePage ?? 0)
                || page.Items is null || page.Items.Count > 20) throw Failure(503);
            candidates = page.Items;
            var nextLine = lines.FirstOrDefault(x => x.LineNo > line.LineNo);
            next = page.HasNext ? Encode(new(scope.Company, invoice.Id, Text(invoice.Version), line.LineNo, checked(page.PageIndex + 1)))
                : nextLine is not null ? Encode(new(scope.Company, invoice.Id, Text(invoice.Version), nextLine.LineNo, 0))
                : await NextInvoiceAsync(invoice.Id, scope.Company, visibility, token);
        }
        var result = new List<PurchaseUnorderedCommercialFollowUpItemV1>();
        foreach (var facts in candidates)
        {
            var occurrence = facts.PhysicalReceipt.Occurrence.Source;
            if (facts.CompanyId != scope.Company || facts.InvoiceId != invoice.Id || facts.InvoiceVersion != invoice.Version
                || facts.InvoiceLineId != line!.Id || occurrence.CompanyId != scope.Company) throw Failure(503);
            if (WorkInboxRulesV1.SameUser(scope.Actor, facts.InvoicePreparedBy)
                || WorkInboxRulesV1.SameUser(scope.Actor, facts.PhysicalReceipt.Occurrence.RecordedBy)
                || WorkInboxRulesV1.SameUser(scope.Actor, facts.PhysicalReceipt.RecordedBy)) continue;
            // The owner may have decided after the candidate snapshot. Never release such an item as currently pending.
            if (await db.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking().AnyAsync(x => x.CompanyId == scope.Company
                && x.InvoiceId == facts.InvoiceId && x.InvoiceLineId == facts.InvoiceLineId && x.InvoiceVersion == facts.InvoiceVersion
                && x.AcceptanceId == occurrence.AcceptanceId && x.AcceptanceLineId == occurrence.AcceptanceLineId, token)) continue;
            result.Add(new(facts.InvoiceId, facts.InvoiceLineId, Text(facts.InvoiceVersion), line.LineNo,
                facts.OfficialSource.OfficialNumber, occurrence.AcceptanceId, occurrence.AcceptanceLineId, Text(occurrence.Version), snapshot.RecordedAtUtc));
        }
        var fresh = await CurrentAsync(invoice.Id, token);
        if (fresh is null || fresh.Version != snapshot.Version) throw Failure(409);
        await Fence(scope, token);
        return new(scope.Company, result.AsReadOnly(), next);
    }

    private async Task<PurchaseIncomingInvoiceSnapshot?> CurrentAsync(Guid id, CancellationToken token)
    {
        var row = await db.IncomingInvoiceRevisions.AsNoTracking().Where(x => x.InvoiceId == id)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        return row is null || row.Status != (int)PurchaseIncomingInvoiceStatus.Recorded ? null : Restore(row);
    }
    private async Task<PurchaseIncomingInvoiceSnapshot?> FirstAfterAsync(Guid? id, RecordVisibilityV1 visibility, CancellationToken token)
    {
        var query = db.IncomingInvoiceRevisions.AsNoTracking().Where(x => x.Status == (int)PurchaseIncomingInvoiceStatus.Recorded
            && x.Version == db.IncomingInvoiceRevisions.Where(other => other.CompanyId == x.CompanyId && other.InvoiceId == x.InvoiceId).Max(other => other.Version));
        if (!PurchasingRecordVisibilityQueries.SeesAll(visibility))
        {
            var visible = db.IncomingInvoices.AsNoTracking().VisibleTo(visibility, db);
            query = query.Where(x => visible.Any(invoice => invoice.InvoiceId == x.InvoiceId));
        }

        if (id is { } after) query = query.Where(x => x.InvoiceId.CompareTo(after) > 0);
        var row = await query.OrderBy(x => x.InvoiceId).FirstOrDefaultAsync(token);
        return row is null ? null : Restore(row);
    }
    private async Task<string?> NextInvoiceAsync(Guid id, Guid companyId, RecordVisibilityV1 visibility, CancellationToken token)
    {
        var next = await FirstAfterAsync(id, visibility, token);
        if (next is null) return null;
        var invoice = next.Restore();
        var first = invoice.Lines.Where(line => PurchaseUnorderedCommercialReviewRulesV1.SupportsCandidateLine(invoice, line))
            .OrderBy(line => line.LineNo).FirstOrDefault();
        // Zero marks a real invoice with no supported lines; its next page advances without claiming it ready.
        return Encode(new(companyId, invoice.Id, Text(invoice.Version), first?.LineNo ?? 0, 0));
    }
    private PurchaseIncomingInvoiceSnapshot Restore(PurchaseIncomingInvoiceRevisionRow row)
    {
        var value = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(row.SnapshotJson, PurchasingJson.Options) ?? throw Failure(503);
        if (value.CompanyId != company.CompanyId || value.Id != row.InvoiceId || value.Version != row.Version || (int)value.Status != row.Status) throw Failure(503);
        _ = value.Restore(); return value;
    }
    private async Task<(Guid Company, string Actor)> RequireAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId) || user.UserId != user.UserId.Trim()
            || user.UserId.Length > 128) throw Failure(401);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Failure(403);
        var id = company.CompanyId; var actorText = user.UserId!;
        var grant = await authority.RevalidatePermissionScopeAsync(PurchaseUnorderedCommercialReviewContractV1.Permission, id, token);
        token.ThrowIfCancellationRequested();
        if (grant is not { IsGranted: true, IsCompanyWide: true } || !company.IsResolved || company.CompanyId != id
            || !user.IsAuthenticated || user.UserId != actorText || !user.CanAccessCompany(id)) throw Failure(403);
        return (id, actorText);
    }
    private async Task Fence((Guid Company, string Actor) expected, CancellationToken token)
    { if (await RequireAsync(token) != expected) throw Failure(403); }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Encode(Cursor value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json)));
    private static Cursor? ReadCursor(string? value, Guid companyId)
    {
        if (value is null) return null;
        try
        {
            if (value.Length is 0 or > 2048) throw Failure(400);
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(value));
            using var document = JsonDocument.Parse(text);
            var fields = document.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            if (fields.Length != 5 || fields.Distinct(StringComparer.Ordinal).Count() != 5) throw Failure(400);
            var result = JsonSerializer.Deserialize<Cursor>(text, Json) ?? throw Failure(400);
            if (Encode(result) != value || result.CompanyId != companyId || result.InvoiceId == Guid.Empty
                || !PurchaseUnorderedCommercialReviewContractV1.TryNativeVersion(result.InvoiceVersion, out _)
                || result.LineNumber < 0 || result.CandidatePage is < 0 or > 10000 || result.LineNumber == 0 && result.CandidatePage != 0) throw Failure(400);
            return result;
        }
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException) { throw Failure(400); }
    }
    private static PurchasingServiceException Failure(int status) => new(status, "purchasing_unordered_follow_up_unavailable");
}
