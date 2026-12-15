using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.DocumentGeneration.Pdf;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace GoymenERP.Api.Endpoints;

public static partial class FinanceEndpoints
{
    public const string CustomerInstrumentSlipPdfPath = CustomerInstrumentsPath + "/slip-pdf";

    /// <summary>
    /// H-4: the portfolio slip ("Çek Giriş Bordrosu" for <c>direction=Entry</c>, "Çek Çıkış Bordrosu" for <c>Exit</c>) over
    /// an inclusive range of movement dates (exact ISO dates), as a PDF attachment. A read: nothing is stored, posted or
    /// numbered. The Finance read measures <c>ReadCustomerInstruments</c> (403) and the amount grant (amounts withheld).
    /// </summary>
    private static void MapCustomerInstrumentSlipEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(CustomerInstrumentSlipPdfPath, async (
                [FromQuery] CustomerInstrumentSlipDirection direction,
                [FromQuery] DateOnly from,
                [FromQuery] DateOnly to,
                HttpContext httpContext,
                ICustomerInstrumentListReader service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                IStringLocalizer<CustomerInstrumentSlipPdfComposer> texts,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var query = httpContext.Request.Query;
                if (query["direction"].Count != 1 || !string.Equals(Enum.GetName(direction), query["direction"][0], StringComparison.Ordinal)
                    || !OptionalIsoDate(query, "from", from) || !OptionalIsoDate(query, "to", to))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var context = Context(companyContext, currentUser, correlation);
                var result = await service.SlipAuthorizedAsync(context,
                    new CustomerInstrumentSlipRequest(direction, from, to), cancellationToken);
                if (result.Outcome != CustomerInstrumentSlipOutcome.Found || result.Slip is not { } slip)
                {
                    return result.Outcome switch
                    {
                        CustomerInstrumentSlipOutcome.Invalid => Results.Problem(statusCode: StatusCodes.Status400BadRequest),
                        CustomerInstrumentSlipOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                        CustomerInstrumentSlipOutcome.TooManyLines => Results.Problem(
                            statusCode: StatusCodes.Status422UnprocessableEntity,
                            extensions: new Dictionary<string, object?> { ["code"] = CustomerInstrumentListRules.SlipTooManyLinesCode }),
                        _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                    };
                }

                if (slip.CompanyId != context.CompanyId || slip.Direction != direction || slip.From != from || slip.To != to)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                GeneratedPdf pdf;
                try
                {
                    var codes = await SlipCurrencyCodesAsync(
                        httpContext.RequestServices.GetService<ISettingsMoneyCandidateReader>(), cancellationToken);
                    pdf = new DocumentPdfGenerator().Generate(new CustomerInstrumentSlipPdfComposer(texts).Compose(slip, codes));
                }
                catch (DocumentPdfPageLimitException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                        extensions: new Dictionary<string, object?> { ["code"] = CustomerInstrumentListRules.SlipTooLargeCode });
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
                httpContext.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                return Results.File(pdf.Content, pdf.MediaType, pdf.VisibleFileName);
            })
            .WithName("GetFinanceCustomerInstrumentSlipPdfV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<Stream>(StatusCodes.Status200OK, TechnicalPdfGenerator.PdfMediaType)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(CustomerInstrumentListRules.SlipTooManyLinesCode,
                CustomerInstrumentListRules.SlipTooLargeCode)
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// The display code per currency: the three published identities, then Settings' unrestricted candidates when they
    /// agree with them (formatting only; an unknown currency prints its id).
    /// </summary>
    private static async Task<IReadOnlyDictionary<Guid, string>> SlipCurrencyCodesAsync(
        ISettingsMoneyCandidateReader? candidates, CancellationToken cancellationToken)
    {
        var codes = new Dictionary<Guid, string>
        {
            [SettingsCurrencyIdentitiesV1.TurkishLira] = "TRY",
            [SettingsCurrencyIdentitiesV1.UnitedStatesDollar] = "USD",
            [SettingsCurrencyIdentitiesV1.Euro] = "EUR",
        };
        if (candidates is null)
        {
            return codes;
        }

        IReadOnlyList<MoneyCurrencyCandidateV1> listed;
        try
        {
            listed = MoneyCurrencyCandidatesV1.EnsureWellFormed(await candidates.GetMoneyCurrencyCandidatesAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return codes;
        }

        foreach (var candidate in listed)
        {
            var code = candidate.Code.Trim();
            if (ExchangeRateCurrencyIdentitiesV1.IsIsoCode(code) && !codes.ContainsKey(candidate.CurrencyId))
            {
                codes[candidate.CurrencyId] = code;
            }
        }

        return codes;
    }
}
