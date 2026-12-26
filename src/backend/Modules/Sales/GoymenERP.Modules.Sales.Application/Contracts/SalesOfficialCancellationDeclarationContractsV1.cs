using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Modules.Sales.Application.Contracts;

public sealed record EnterSalesOfficialCancellationDeclarationV1(DateOnly CancelledOn, string DocumentReference);
public sealed record ConfirmSalesOfficialCancellationDeclarationV1(string ExpectedVersion);
public sealed record WithdrawSalesOfficialCancellationDeclarationV1(string ExpectedVersion, string Reason);

/// <param name="ViewerEntered">The asking user entered it, so cannot confirm it.</param>
public sealed record SalesOfficialCancellationDeclarationViewV1(Guid DeclarationId, Guid InvoiceId, SalesOfficialInvoiceKindV1 Kind,
    string OfficialInvoiceNo, string Ettn, DateOnly CancelledOn, string DocumentReference, string Status, string Version,
    string EnteredBy, DateTimeOffset EnteredAtUtc, string? ConfirmedBy, DateTimeOffset? ConfirmedAtUtc, bool ViewerEntered);

public sealed record SalesOfficialCancellationDeclarationResultV1(SalesOfficialCancellationDeclarationViewV1 Declaration,
    bool IsReplay, string OriginalCorrelationId);

public static class SalesOfficialCancellationDeclarationCodesV1
{
    public const string AlreadyDeclared = "official_cancellation_declaration_exists";
    public const string DateInFuture = "official_cancellation_date_in_future";
}

public static class SalesOfficialCancellationDeclarationCommandsV1
{
    public const string Enter = "sales.invoice.official-cancellation.declaration-enter.v1";
    public const string Confirm = "sales.invoice.official-cancellation.declaration-confirm.v1";
    public const string Withdraw = "sales.invoice.official-cancellation.declaration-withdraw.v1";
}

public sealed record SalesStoredCancellationDeclarationV1(SalesOfficialCancellationDeclaration Declaration, bool IsReplay,
    string CorrelationId);

public interface ISalesOfficialCancellationDeclarationStoreV1
{
    /// <summary>The not-withdrawn declaration of the invoice, if any.</summary>
    Task<SalesOfficialCancellationDeclaration?> FindActiveDeclarationAsync(SalesOfficialInvoiceKindV1 kind, Guid invoiceId,
        CancellationToken cancellationToken = default);

    Task<SalesStoredCancellationDeclarationV1?> FindDeclarationReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken = default);

    Task<SalesStoredCancellationDeclarationV1> EnterDeclarationAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        SalesOfficialCancellationDeclaration declaration, Func<CancellationToken, Task> fence, CancellationToken cancellationToken = default);

    /// <summary>Null: no such declaration in the company. Refuses once the invoice is cancelled in the ERP.</summary>
    Task<SalesStoredCancellationDeclarationV1?> DecideDeclarationAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid declarationId, Action<SalesOfficialCancellationDeclaration, DateTimeOffset> decide,
        Func<CancellationToken, Task> fence, CancellationToken cancellationToken = default);
}

public interface ISalesOfficialCancellationDeclarationServiceV1
{
    Task<SalesOfficialCancellationDeclarationViewV1> GetAsync(SalesOfficialInvoiceKindV1 kind, Guid invoiceId,
        CancellationToken cancellationToken = default);
    Task<SalesOfficialCancellationDeclarationResultV1> EnterAsync(SalesOfficialInvoiceKindV1 kind, Guid invoiceId,
        EnterSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOfficialCancellationDeclarationResultV1> ConfirmAsync(Guid declarationId,
        ConfirmSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<SalesOfficialCancellationDeclarationResultV1> WithdrawAsync(Guid declarationId,
        WithdrawSalesOfficialCancellationDeclarationV1 request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);
}

/// <summary>FNS-D254: until a provider reads the official system, a two-person declaration is the cancellation evidence.</summary>
public sealed class DeclaredSalesOfficialCancellationEvidenceReadPortV1(ISalesOfficialCancellationDeclarationStoreV1 declarations)
    : ISalesOfficialCancellationEvidenceReadPortV1
{
    public const string SourceKind = "two_person_declaration";
    private static readonly TimeSpan Turkey = TimeSpan.FromHours(3);

    public static DateOnly TodayInTurkey(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(Turkey).DateTime);

    public async Task<SalesOfficialCancellationEvidenceAnswerV1> ReadAsync(Guid companyId, SalesOfficialInvoiceKindV1 kind,
        Guid invoiceId, string officialInvoiceNo, string ettn, CancellationToken cancellationToken = default)
    {
        var declaration = await declarations.FindActiveDeclarationAsync(kind, invoiceId, cancellationToken);
        if (declaration is not { Status: SalesOfficialCancellationDeclarationStatus.Confirmed } || declaration.CompanyId != companyId
            || declaration.OfficialInvoiceNo != officialInvoiceNo || declaration.Ettn != ettn)
        {
            return new(SalesOfficialCancellationEvidenceOutcomeV1.NotFound, null);
        }

        var content = string.Join('\n', declaration.Id.ToString("D"), officialInvoiceNo, ettn,
            declaration.CancelledOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            declaration.DocumentReference, declaration.EnteredBy, declaration.ConfirmedBy);
        return new(SalesOfficialCancellationEvidenceOutcomeV1.Available, new SalesOfficialInvoiceCancellationEvidenceV1(
            companyId, invoiceId, officialInvoiceNo, ettn, SourceKind, declaration.Id.ToString("D"),
            declaration.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))),
            new DateTimeOffset(declaration.CancelledOn.ToDateTime(TimeOnly.MinValue), Turkey).ToUniversalTime()));
    }
}
