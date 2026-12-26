using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>FNS-D254: the two-person declaration, under the cancellation's own permission; the two people must differ.</summary>
public sealed partial class SalesOfficialInvoiceCancellationServiceV1 : ISalesOfficialCancellationDeclarationServiceV1
{
    private ISalesOfficialCancellationDeclarationStoreV1 Declarations =>
        declarations ?? throw Error(503, "official_cancellation_source_unavailable");

    async Task<SalesOfficialCancellationDeclarationViewV1> ISalesOfficialCancellationDeclarationServiceV1.GetAsync(
        SalesOfficialInvoiceKindV1 kind, Guid invoiceId, CancellationToken cancellationToken)
    {
        var scope = await Require(cancellationToken);
        if (!Enum.IsDefined(kind) || invoiceId == Guid.Empty) throw Error(400, "validation_failed");
        var found = await Read(() => Declarations.FindActiveDeclarationAsync(kind, invoiceId, cancellationToken), scope, cancellationToken)
            ?? throw Error(404, "not_found");
        return View(found, scope.ActorId);
    }

    public async Task<SalesOfficialCancellationDeclarationResultV1> EnterAsync(SalesOfficialInvoiceKindV1 kind, Guid invoiceId,
        EnterSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        var scope = await Require(cancellationToken);
        ArgumentNullException.ThrowIfNull(request);
        Validate(metadata);
        if (!Enum.IsDefined(kind) || invoiceId == Guid.Empty || request.CancelledOn == default
            || !Text(request.DocumentReference, SalesOfficialCancellationDeclaration.MaximumDocumentReferenceLength))
            throw Error(400, "validation_failed");
        var command = SalesOfficialCancellationDeclarationCommandsV1.Enter;
        var hash = Hash(new { kind, invoiceId, request });
        var envelope = Envelope(scope, metadata);
        var replay = await Read(() => Declarations.FindDeclarationReplayAsync(envelope, hash, command, cancellationToken), scope, cancellationToken);
        if (replay is not null) return Result(replay, scope.ActorId);
        var now = DateTimeOffset.UtcNow;
        if (request.CancelledOn > DeclaredSalesOfficialCancellationEvidenceReadPortV1.TodayInTurkey(now))
            throw Error(409, SalesOfficialCancellationDeclarationCodesV1.DateInFuture);
        var target = await Read(() => store.ReadTargetAsync(kind, invoiceId, t => Still(scope, t), cancellationToken), scope, cancellationToken)
            ?? throw Error(404, "not_found");
        if (await Read(() => Declarations.FindActiveDeclarationAsync(kind, invoiceId, cancellationToken), scope, cancellationToken) is not null)
            throw Error(409, SalesOfficialCancellationDeclarationCodesV1.AlreadyDeclared);
        var declaration = SalesOfficialCancellationDeclaration.Enter(Guid.NewGuid(), scope.CompanyId, invoiceId, (int)kind,
            target.OfficialInvoiceNo, target.Ettn, request.CancelledOn, request.DocumentReference, scope.ActorId, now);
        await Still(scope, cancellationToken);
        return Result(await Write(() => Declarations.EnterDeclarationAsync(envelope, hash, declaration, t => Still(scope, t), cancellationToken), scope,
            cancellationToken), scope.ActorId);
    }

    public Task<SalesOfficialCancellationDeclarationResultV1> ConfirmAsync(Guid declarationId,
        ConfirmSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return DecideAsync(declarationId, request.ExpectedVersion, SalesOfficialCancellationDeclarationCommandsV1.Confirm,
            new { declarationId, request }, (item, version, actor, now) => item.Confirm(version, actor, now), metadata, cancellationToken);
    }

    public Task<SalesOfficialCancellationDeclarationResultV1> WithdrawAsync(Guid declarationId,
        WithdrawSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Text(request.Reason, SalesOfficialCancellationDeclaration.MaximumReasonLength)) throw Error(400, "validation_failed");
        return DecideAsync(declarationId, request.ExpectedVersion, SalesOfficialCancellationDeclarationCommandsV1.Withdraw,
            new { declarationId, request }, (item, version, actor, now) => item.Withdraw(version, actor, request.Reason, now),
            metadata, cancellationToken);
    }

    private async Task<SalesOfficialCancellationDeclarationResultV1> DecideAsync<T>(Guid declarationId, string expectedVersion,
        string command, T content, Action<SalesOfficialCancellationDeclaration, long, string, DateTimeOffset> decide,
        SalesCommandMetadata metadata, CancellationToken cancellationToken)
    {
        var scope = await Require(cancellationToken);
        Validate(metadata);
        if (declarationId == Guid.Empty || !Version(expectedVersion, out var version)) throw Error(400, "validation_failed");
        var hash = Hash(content);
        var envelope = Envelope(scope, metadata);
        var stored = await Write(() => Declarations.DecideDeclarationAsync(envelope, hash, command, declarationId,
            (item, now) => decide(item, version, scope.ActorId, now), t => Still(scope, t), cancellationToken), scope, cancellationToken)
            ?? throw Error(404, "not_found");
        return Result(stored, scope.ActorId);
    }

    /// <summary>A committed write is answered as written; only the refusals are translated.</summary>
    private async Task<T> Write<T>(Func<Task<T>> operation, Scope scope, CancellationToken token)
    {
        try { return await operation(); }
        catch (SalesVersionConflictException) { await Still(scope, token); throw Error(409, SalesDraftProblemCodesV1.VersionConflict); }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.StateConflict or SalesRuleCodes.InvoiceSelfApproval)
        {
            await Still(scope, token);
            throw Error(409, exception.Code == SalesRuleCodes.StateConflict ? SalesDraftProblemCodesV1.StateConflict : exception.Code);
        }
        catch (SalesDraftStoreException exception) { await Still(scope, token); throw Map(exception); }
    }

    private static SalesOfficialCancellationDeclarationViewV1 View(SalesOfficialCancellationDeclaration item, string actorId) => new(
        item.Id, item.InvoiceId, (SalesOfficialInvoiceKindV1)item.Kind, item.OfficialInvoiceNo, item.Ettn, item.CancelledOn,
        item.DocumentReference, item.Status.ToString(), item.Version.ToString(CultureInfo.InvariantCulture), item.EnteredBy,
        item.EnteredAtUtc, item.ConfirmedBy, item.ConfirmedAtUtc, !item.CanBeConfirmedBy(actorId));

    private static SalesOfficialCancellationDeclarationResultV1 Result(SalesStoredCancellationDeclarationV1 stored, string actorId) =>
        new(View(stored.Declaration, actorId), stored.IsReplay, stored.CorrelationId);
}
