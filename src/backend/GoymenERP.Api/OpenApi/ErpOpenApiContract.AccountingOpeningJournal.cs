using GoymenERP.Modules.Accounting.Application;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace GoymenERP.Api.OpenApi;

public static partial class ErpOpenApiContract
{
    /// <summary>
    /// Q-19 v2: the normal draft approval's 409 is the shared coded problem plus an optional <c>openingJournal</c> member
    /// (an opening draft's gate refusal). Same status, same stable codes as <see cref="ProducesErpConflict"/>; a client that
    /// ignores the member reads the answer as before.
    /// </summary>
    public static RouteHandlerBuilder ProducesAccountingOpeningJournalApprovalConflict(
        this RouteHandlerBuilder builder, params string[] stableCodes)
    {
        if (stableCodes.Length == 0)
        {
            throw new InvalidOperationException("Coded 409 OpenAPI responses require at least one stable code.");
        }

        builder.Produces<AccountingOpeningJournalApprovalConflictProblemContract>(StatusCodes.Status409Conflict,
            "application/problem+json");
        AddProblemCodeMetadata(builder, StatusCodes.Status409Conflict, stableCodes);
        return builder;
    }

    /// <summary>
    /// Q-19 küçük paket (a): the opening cutoff commands' 409 is the shared coded problem plus an optional
    /// <c>openingCutoffDependence</c> member (the Finance records that refuse the day).
    /// </summary>
    public static RouteHandlerBuilder ProducesAccountingOpeningCutoffConflict(
        this RouteHandlerBuilder builder, params string[] stableCodes)
    {
        if (stableCodes.Length == 0)
        {
            throw new InvalidOperationException("Coded 409 OpenAPI responses require at least one stable code.");
        }

        builder.Produces<AccountingOpeningCutoffConflictProblemContract>(StatusCodes.Status409Conflict,
            "application/problem+json");
        AddProblemCodeMetadata(builder, StatusCodes.Status409Conflict, stableCodes);
        return builder;
    }

    private static Task TransformAccountingOpeningJournalSchemaAsync(OpenApiSchema schema,
        OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(AccountingOpeningJournalApprovalConflictProblemContract))
        {
            SetIntegerProperty(schema, "status", nullable: false);
            schema.Description = "The normal draft approval's 409 problem, with unchanged stable codes. openingJournal is "
                + "optional: it is present only on a fresh opening-journal gate refusal and absent on every other refusal, "
                + "on replays and from older servers. Nothing of a refusal is recorded.";
        }
        else if (type == typeof(AccountingOpeningCutoffConflictProblemContract))
        {
            SetIntegerProperty(schema, "status", nullable: false);
            schema.Description = "The opening cutoff command's 409 problem. openingCutoffDependence is optional: it is present "
                + "only when Finance's records refuse the day: accounting_opening_cutoff_finance_acceptances_depend (accepted "
                + "invoices), finance_opening_cutoff_change_dated_records (records dated on or before the new day) and "
                + "finance_opening_cutoff_change_approved_openings (openings approved as of the day in force). It holds their "
                + "count and, where known, their date range. Absent otherwise and on replays. Nothing of it is recorded.";
        }
        else if (type == typeof(AccountingOpeningJournalRefusalV1))
        {
            schema.Description = "What stops the opening approval: the gate's codes in order and the items that are not "
                + "Equal. Without accounting.subledger-reconciliation.read (figuresVisible false) every item carries only "
                + "subledgerKind and status; scope, currency and amounts are null.";
        }

        return Task.CompletedTask;
    }
}

// Documentation only. Runtime still writes Results.Problem through the host problem writer; this mirrors
// ErpProblemDetailsContract member for member and adds the optional openingJournal member of the approval's 409.
public sealed class AccountingOpeningJournalApprovalConflictProblemContract
{
    public required string Type { get; init; }

    public required string Title { get; init; }

    public required int Status { get; init; }

    public required string Detail { get; init; }

    public required string Code { get; init; }

    public string? CorrelationId { get; init; }

    public ErpVersionConflictContract? Conflict { get; init; }

    public AccountingOpeningJournalRefusalV1? OpeningJournal { get; init; }
}

// Documentation only, like AccountingOpeningJournalApprovalConflictProblemContract: the shared problem members plus the
// optional openingCutoffDependence member of the opening cutoff commands' 409.
public sealed class AccountingOpeningCutoffConflictProblemContract
{
    public required string Type { get; init; }

    public required string Title { get; init; }

    public required int Status { get; init; }

    public required string Detail { get; init; }

    public required string Code { get; init; }

    public string? CorrelationId { get; init; }

    public ErpVersionConflictContract? Conflict { get; init; }

    public AccountingOpeningCutoffDependenceV1? OpeningCutoffDependence { get; init; }
}
