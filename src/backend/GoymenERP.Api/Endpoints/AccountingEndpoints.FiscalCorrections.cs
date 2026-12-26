using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;
public sealed record AccountingFiscalCorrectionSourceWireV1(Guid CompanyId, Guid SourceId, Guid SourceLineId, string SourceVersion,
    Guid JournalId, int SourceLineNumber, string SourceQuantity, string SourceNet, string SelectedQuantity, string SelectedValue,
    string PreviouslyCorrectedQuantity, string PreviouslyCorrectedValue, Guid CurrencyId, int MoneyScale, string CurrentPurpose,
    string TargetPurpose, Guid CurrentAccountId, Guid TargetAccountId, string TargetMappingVersion, string PreparationVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingFiscalCorrectionOriginWireV1? Origin = null);
public sealed record AccountingFiscalCorrectionOriginWireV1(AccountingFiscalCorrectionOriginSelectionV1 Selection,
    string Quantity, string Net, string PreviouslyCorrectedQuantity, string PreviouslyCorrectedValue);
public sealed record AccountingFiscalCorrectionWireV1(Guid ProposalId, string Version, string Status, AccountingFiscalCorrectionSourceWireV1 Source,
    Guid PeriodId, DateOnly AccountingDate, string Reason, string PreparedBy, DateTimeOffset PreparedAtUtc, string? DecidedBy,
    DateTimeOffset? DecidedAtUtc, string? DecisionReason, Guid? CorrectionJournalId, string ExternalReconciliationState, string OriginalCorrelationId);
public sealed record AccountingFiscalCorrectionWriteWireV1(AccountingFiscalCorrectionWireV1 Proposal, bool IsReplay, string OriginalCorrelationId);
public sealed record AccountingFiscalCorrectionPageWireV1(IReadOnlyList<AccountingFiscalCorrectionWireV1> Items, int? NextOffset);
public static partial class AccountingEndpoints
{
    private static readonly JsonSerializerOptions FiscalCorrectionJson = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = false };
    public static IEndpointRouteBuilder MapAccountingFiscalCorrectionsV1(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/accounting/fiscal-corrections").RequireCompanyContext().WithTags("Accounting");
        group.MapGet("/sources", async (int? offset, HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Keys.Any(x => x != "offset") || http.Request.Query["offset"].Count > 1) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.CandidatesAsync(offset ?? 0, token), null);
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.PreparePermission).WithName("ListAccountingFiscalCorrectionSourcesV1")
            .Produces<AccountingFiscalCorrectionCandidatesV1>().WithFiscalCorrectionProblems();
        group.MapPost("/preview", async (HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<AccountingFiscalCorrectionSelectionV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, CorrectionMap(await service.PreviewAsync(input, token), CorrectionWire), null);
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.PreparePermission).WithName("PreviewAccountingFiscalCorrectionV1")
            .Accepts<AccountingFiscalCorrectionSelectionV1>("application/json").Produces<AccountingFiscalCorrectionSourceWireV1>().WithFiscalCorrectionProblems(sourceProof: true);
        group.MapPost("/", async (HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<ProposeAccountingFiscalCorrectionV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, async key => CorrectionMap(await service.ProposeAsync(input, key, token), CorrectionWire));
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.PreparePermission).WithName("ProposeAccountingFiscalCorrectionV1")
            .Accepts<ProposeAccountingFiscalCorrectionV1>("application/json").Produces<AccountingFiscalCorrectionWriteWireV1>().WithIdempotencyContract(200, 409).WithFiscalCorrectionProblems(sourceProof: true);
        group.MapGet("/pending", async (int? offset, HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Keys.Any(x => x != "offset") || http.Request.Query["offset"].Count > 1) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, CorrectionMap(await service.PendingAsync(offset ?? 0, token), page => new AccountingFiscalCorrectionPageWireV1(page.Items.Select(CorrectionWire).ToArray(), page.NextOffset)), null);
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.ApprovePermission).WithName("ListAccountingFiscalCorrectionsV1")
            .Produces<AccountingFiscalCorrectionPageWireV1>().WithFiscalCorrectionProblems();
        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            var result = await service.ReadAsync(id, token);
            if (result.Status == AccountingApiStatus.Ok && result.Resource is null) return Results.NotFound();
            return ToHttpResult(http, CorrectionMap(result, row => CorrectionWire(row!)), null);
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.ApprovePermission).WithName("GetAccountingFiscalCorrectionV1")
            .Produces<AccountingFiscalCorrectionWireV1>().WithFiscalCorrectionProblems(notFound: true);
        group.MapPost("/{id:guid}/decision", async (Guid id, HttpContext http, AccountingFiscalCorrectionServiceV1 service, CancellationToken token) => {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<DecideAccountingFiscalCorrectionV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, async key => CorrectionMap(await service.DecideAsync(id, input, key, token), CorrectionWire));
        }).RequireAuthorization(AccountingFiscalCorrectionRulesV1.ApprovePermission).WithName("DecideAccountingFiscalCorrectionV1")
            .Accepts<DecideAccountingFiscalCorrectionV1>("application/json").Produces<AccountingFiscalCorrectionWriteWireV1>().WithIdempotencyContract(200, 409).WithFiscalCorrectionProblems(sourceProof: true, decision: true);
        return endpoints;
    }
    private static RouteHandlerBuilder WithFiscalCorrectionProblems(this RouteHandlerBuilder builder, bool sourceProof = false, bool decision = false, bool notFound = false)
    {
        builder.ProducesErpBadRequest(BadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable()
            .ProducesErpConflict(decision ? [AccountingStoreCodes.ConcurrentChange, AccountingStoreCodes.PeriodNotFound, AccountingStoreCodes.ValueDoesNotFit]
                : [AccountingStoreCodes.ConcurrentChange]);
        if (sourceProof)
        {
            string[] monetary = [AccountingAmountScaleCodes.ProfileCompanyMismatch,AccountingAmountScaleCodes.ProfileInvalid,
                AccountingAmountScaleCodes.ProfileNotInEffect,AccountingAmountScaleCodes.ScaleExceeded,
                SettingsPrerequisiteCodesV1.MoneyProfileNotFound,"settings_access_denied","settings_provider_unavailable","settings_profile_invalid"];
            builder.ProducesErpUnprocessableEntity(decision ? [.. monetary,AccountingErrorCodes.InvalidReference,AccountingErrorCodes.CompanyMismatch,
                AccountingErrorCodes.JournalTooFewLines,AccountingErrorCodes.JournalLineInvalid,AccountingErrorCodes.JournalUnbalanced,
                AccountingErrorCodes.InvalidDates,AccountingErrorCodes.PeriodClosed,AccountingErrorCodes.PeriodDoesNotCover,
                AccountingErrorCodes.PeriodInvalid,AccountingErrorCodes.JournalNotFound,AccountingErrorCodes.CorrectionIdentityConflict,AccountingErrorCodes.CorrectionContentConflict,
                AccountingErrorCodes.ReopenedPeriodGeneralManagerPending] : monetary);
        }
        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }
    private static async Task<T?> CorrectionBody<T>(HttpContext http, CancellationToken token) where T : class
    {
        if (!http.Request.HasJsonContentType() || http.Request.Query.Count != 0) return null;
        try { using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
            RejectFiscalShareDuplicateMembers(doc.RootElement); return doc.RootElement.Deserialize<T>(FiscalCorrectionJson); }
        catch (JsonException) { return null; }
    }
    private static AccountingApiResult<TOut> CorrectionMap<TIn, TOut>(AccountingApiResult<TIn> value, Func<TIn, TOut> map)
        where TIn : class where TOut : class => new(value.Status, value.Resource is null ? null : map(value.Resource), value.IsReplay,
            value.Code, value.Field, value.ExpectedVersion, value.CurrentVersion, value.OriginalCorrelationId);
    private static string CorrectionNumber(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static AccountingFiscalCorrectionSourceWireV1 CorrectionWire(AccountingFiscalCorrectionSourceV1 s) => new(s.CompanyId, s.SourceId, s.SourceLineId,
        s.SourceVersion, s.JournalId, s.SourceLineNumber, CorrectionNumber(s.SourceQuantity), CorrectionNumber(s.SourceNet), CorrectionNumber(s.SelectedQuantity),
        CorrectionNumber(s.SelectedValue), CorrectionNumber(s.PreviouslyCorrectedQuantity), CorrectionNumber(s.PreviouslyCorrectedValue), s.CurrencyId, s.MoneyScale,
        s.CurrentPurpose, s.TargetPurpose, s.CurrentAccountId, s.TargetAccountId, s.TargetMappingVersion.ToString(CultureInfo.InvariantCulture), s.PreparationVersion,
        s.Origin is null ? null : new(s.Origin.Selection, CorrectionNumber(s.Origin.Quantity), CorrectionNumber(s.Origin.Net),
            CorrectionNumber(s.Origin.PreviouslyCorrectedQuantity), CorrectionNumber(s.Origin.PreviouslyCorrectedValue)));
    private static AccountingFiscalCorrectionWireV1 CorrectionWire(AccountingFiscalCorrectionViewV1 p) => new(p.ProposalId, p.Version.ToString(CultureInfo.InvariantCulture), p.Status,
        CorrectionWire(p.Source), p.PeriodId, p.AccountingDate, p.Reason, p.PreparedBy, p.PreparedAtUtc, p.DecidedBy, p.DecidedAtUtc,
        p.DecisionReason, p.CorrectionJournalId, p.ExternalReconciliationState, p.OriginalCorrelationId);
    private static AccountingFiscalCorrectionWriteWireV1 CorrectionWire(AccountingFiscalCorrectionWriteV1 p) => new(CorrectionWire(p.Proposal), p.IsReplay, p.OriginalCorrelationId);
}
