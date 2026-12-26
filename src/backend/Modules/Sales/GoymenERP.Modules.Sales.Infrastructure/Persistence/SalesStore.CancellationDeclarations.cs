using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>FNS-D254 declarations. Each command writes one row and its audit record in one transaction.</summary>
public sealed partial class SalesStore : ISalesOfficialCancellationDeclarationStoreV1
{
    public async Task<SalesOfficialCancellationDeclaration?> FindActiveDeclarationAsync(SalesOfficialInvoiceKindV1 kind,
        Guid invoiceId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.OfficialCancellationDeclarations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Kind == (int)kind && x.InvoiceId == invoiceId && x.Status != 3, cancellationToken);
        return row is null ? null : Restore(row);
    }

    public async Task<SalesStoredCancellationDeclarationV1?> FindDeclarationReplayAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, CancellationToken cancellationToken = default)
    {
        RequireDeclarationCommand(envelope, requestHash);
        var key = IdempotencyKeyHash(envelope.IdempotencyKey);
        var rows = dbContext.OfficialCancellationDeclarations.AsNoTracking();
        var row = await (commandName switch
        {
            SalesOfficialCancellationDeclarationCommandsV1.Enter => rows.Where(x => x.EnterKeyHash == key),
            SalesOfficialCancellationDeclarationCommandsV1.Confirm => rows.Where(x => x.ConfirmKeyHash == key),
            _ => rows.Where(x => x.WithdrawKeyHash == key),
        }).FirstOrDefaultAsync(cancellationToken);
        if (row is null) return null;
        var (actor, hash) = commandName switch
        {
            SalesOfficialCancellationDeclarationCommandsV1.Enter => (row.EnteredBy, row.EnterRequestHash),
            SalesOfficialCancellationDeclarationCommandsV1.Confirm => (row.ConfirmedBy, row.ConfirmRequestHash),
            _ => (row.WithdrawnBy, row.WithdrawRequestHash),
        };
        if (actor != envelope.ActorId || hash != requestHash)
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch, "Aynı anahtarın aktörü veya içeriği değiştirilemez.");
        return new(Restore(row), true, row.CorrelationId);
    }

    public async Task<SalesStoredCancellationDeclarationV1> EnterDeclarationAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, SalesOfficialCancellationDeclaration declaration, Func<CancellationToken, Task> fence,
        CancellationToken cancellationToken = default)
    {
        RequireDeclarationCommand(envelope, requestHash);
        RequireCompany(declaration.CompanyId);
        var row = new OfficialCancellationDeclarationRow
        {
            CompanyId = declaration.CompanyId, DeclarationId = declaration.Id, InvoiceId = declaration.InvoiceId,
            Kind = declaration.Kind, OfficialInvoiceNo = declaration.OfficialInvoiceNo, Ettn = declaration.Ettn,
            CancelledOn = declaration.CancelledOn, DocumentReference = declaration.DocumentReference,
            EnteredBy = declaration.EnteredBy, EnteredAtUtc = declaration.EnteredAtUtc, Status = (int)declaration.Status,
            Version = declaration.Version, CorrelationId = envelope.CorrelationId,
            EnterKeyHash = IdempotencyKeyHash(envelope.IdempotencyKey), EnterRequestHash = requestHash,
        };
        return await OfficialTransaction(async () =>
        {
            dbContext.OfficialCancellationDeclarations.Add(row);
            DeclarationAudit(envelope, declaration, "Create", null, "{}");
            await SaveOfficialAudit(declaration.CompanyId, fence, cancellationToken);
            return new SalesStoredCancellationDeclarationV1(declaration, false, envelope.CorrelationId);
        }, fence, cancellationToken);
    }

    public async Task<SalesStoredCancellationDeclarationV1?> DecideDeclarationAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid declarationId,
        Action<SalesOfficialCancellationDeclaration, DateTimeOffset> decide, Func<CancellationToken, Task> fence,
        CancellationToken cancellationToken = default)
    {
        RequireDeclarationCommand(envelope, requestHash);
        return await OfficialTransaction(() => DecideDeclarationCoreAsync(envelope, requestHash, commandName, declarationId, decide,
            fence, cancellationToken), fence, cancellationToken);
    }

    private async Task<SalesStoredCancellationDeclarationV1?> DecideDeclarationCoreAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid declarationId,
        Action<SalesOfficialCancellationDeclaration, DateTimeOffset> decide, Func<CancellationToken, Task> fence,
        CancellationToken cancellationToken)
    {
        var replay = await FindDeclarationReplayAsync(envelope, requestHash, commandName, cancellationToken);
        if (replay is not null) return replay;
        var row = await dbContext.OfficialCancellationDeclarations
            .SingleOrDefaultAsync(x => x.DeclarationId == declarationId, cancellationToken);
        if (row is null) return null;
        if (await dbContext.OfficialInvoiceCancellations.AsNoTracking()
                .AnyAsync(x => x.Kind == row.Kind && x.InvoiceId == row.InvoiceId, cancellationToken))
            throw new SalesRuleException(SalesRuleCodes.StateConflict, "Fatura ERP'de iptal edildi.");
        var declaration = Restore(row);
        var before = JsonSerializer.Serialize(DeclarationFacts(declaration), Json);
        var version = declaration.Version;
        decide(declaration, timeProvider.GetUtcNow());
        row.ConfirmedBy = declaration.ConfirmedBy;
        row.ConfirmedAtUtc = declaration.ConfirmedAtUtc;
        row.WithdrawnBy = declaration.WithdrawnBy;
        row.WithdrawnAtUtc = declaration.WithdrawnAtUtc;
        row.WithdrawalReason = declaration.WithdrawalReason;
        row.Status = (int)declaration.Status;
        row.Version = declaration.Version;
        row.CorrelationId = envelope.CorrelationId;
        var confirm = commandName == SalesOfficialCancellationDeclarationCommandsV1.Confirm;
        if (confirm) (row.ConfirmKeyHash, row.ConfirmRequestHash) = (IdempotencyKeyHash(envelope.IdempotencyKey), requestHash);
        else (row.WithdrawKeyHash, row.WithdrawRequestHash) = (IdempotencyKeyHash(envelope.IdempotencyKey), requestHash);
        DeclarationAudit(envelope, declaration, confirm ? "Approve" : "Cancel", version, before);
        await SaveOfficialAudit(declaration.CompanyId, fence, cancellationToken);
        return new(declaration, false, envelope.CorrelationId);
    }

    private void RequireDeclarationCommand(SalesDraftWriteEnvelope envelope, string requestHash)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireResolvedCompany();
        if (envelope.PermissionCode != SalesPermissionManifestV1.InvoicesFinalize) throw InvalidOfficial();
    }

    private static SalesOfficialCancellationDeclaration Restore(OfficialCancellationDeclarationRow row) =>
        SalesOfficialCancellationDeclaration.Restore(row.DeclarationId, row.CompanyId, row.InvoiceId, row.Kind,
            row.OfficialInvoiceNo, row.Ettn, row.CancelledOn, row.DocumentReference, row.EnteredBy, row.EnteredAtUtc,
            row.ConfirmedBy, row.ConfirmedAtUtc, row.WithdrawnBy, row.WithdrawnAtUtc, row.WithdrawalReason, row.Status,
            row.Version);

    private static object DeclarationFacts(SalesOfficialCancellationDeclaration item) => new
    {
        item.Id, item.InvoiceId, item.Kind, item.OfficialInvoiceNo, item.Ettn, item.CancelledOn, item.DocumentReference,
        item.EnteredBy, item.ConfirmedBy, item.WithdrawnBy, item.WithdrawalReason, Status = item.Status.ToString(), item.Version,
    };

    private void DeclarationAudit(SalesDraftWriteEnvelope envelope, SalesOfficialCancellationDeclaration item, string operation,
        long? before, string beforeJson) =>
        auditEvents.Enqueue(new AuditEventDraft(item.CompanyId, "sales.invoice.official-cancellation.declaration.v1",
            "Sales.OfficialCancellationDeclaration", item.Id.ToString("D"), operation, before, item.Version, AuditActorTypes.User,
            envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes, beforeJson,
            JsonSerializer.Serialize(DeclarationFacts(item), Json), item.WithdrawalReason ?? item.DocumentReference, null,
            AuditAiInvolvement.None, null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey));
}
