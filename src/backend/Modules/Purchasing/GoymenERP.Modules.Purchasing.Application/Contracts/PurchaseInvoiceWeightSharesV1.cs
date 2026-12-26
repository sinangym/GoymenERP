using GoymenERP.BuildingBlocks.Security;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public enum PurchaseInvoiceWeightShareOutcomeV1 { Found = 1, NotFound = 2, Unavailable = 3 }

/// <summary><see cref="GoodsAcceptanceLineId"/> is set only for a receipt without an order. <see cref="QuantityKg"/> is set only for <see cref="PurchaseInvoiceWeightBasis.DocumentedWeight"/>; 0 = no decision was needed or made.
/// <see cref="ShareKg"/> is the share's kilograms whatever their basis, the figure on screen (three decimals); null while it is not known. No reader computes it again.</summary>
public sealed record PurchaseInvoiceWeightShareV1(Guid InvoiceLineId, Guid GoodsAcceptanceId, PurchaseInvoiceWeightBasis Basis,
    decimal? QuantityKg, int DecisionNo, Guid? GoodsAcceptanceLineId = null, decimal? ShareKg = null);

public sealed record PurchaseInvoiceWeightShareAnswerV1(PurchaseInvoiceWeightShareOutcomeV1 Outcome, Guid InvoiceId, long InvoiceVersion,
    IReadOnlyList<PurchaseInvoiceWeightShareV1> Shares);

/// <summary>
/// ALS-D162: the source of the kilograms of each piece share of one finalised or matched invoice, for the stock cost. Receipts with
/// and without an order follow the same rule. Kilogram lines and goods that were never weighed are not listed: they have no weight question.
/// <see cref="PurchaseInvoiceWeightBasis.Waiting"/> means that no ratio may be used and the cost waits. An unreadable record is Unavailable, never an empty list.
/// </summary>
public interface IPurchaseInvoiceWeightShareReadPortV1
{
    Task<PurchaseInvoiceWeightShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Written for a FINAL invoice when the kilograms of all its shares are known, again whenever one of them moves (Sequence 2, 3, …), and when
/// known kilograms stop being known (that share's <c>ShareKg</c> is null: the cost waits again). A decision on one invoice also moves later
/// invoices of the same receipt: each of them gets its own event. A decision made before finalisation needs no event: the finalisation event's
/// reader finds it in <see cref="IPurchaseInvoiceWeightShareReadPortV1"/>.
/// </summary>
public static class PurchaseInvoiceWeightShareDecidedEventV1
{
    public const string EventType = "purchasing.invoice.weight-share.decided.v1";
    public const int SchemaVersion = 1;
}

public sealed record PurchaseInvoiceWeightShareDecidedShareV1(Guid InvoiceLineId, Guid GoodsAcceptanceId, string Basis, decimal? QuantityKg, int DecisionNo,
    Guid? GoodsAcceptanceLineId, decimal? ShareKg);
public sealed record PurchaseInvoiceWeightShareDecidedPayloadV1(Guid CompanyId, Guid InvoiceId, long InvoiceVersion, int Sequence,
    DateTimeOffset DecidedAtUtc, IReadOnlyList<PurchaseInvoiceWeightShareDecidedShareV1> Shares);

/// <summary><see cref="ExpectedVersion"/>: the number of steps the person saw on this share, "0" before the first answer.
/// <see cref="AdjustmentId"/> (ALS-D159): the answer is the weight of that earlier return, not of the invoiced share.</summary>
public sealed record PurchaseInvoiceWeightAnswerRequestV1(string ExpectedVersion, Guid InvoiceLineId, Guid GoodsAcceptanceId, bool SameWeight,
    string? DocumentKg = null, string? ScaleKg = null, string? LabelKg = null, string? Source = null, string? Reason = null,
    Guid? GoodsAcceptanceLineId = null, Guid? AdjustmentId = null);
public sealed record PurchaseInvoiceWeightDecisionRequestV1(string ExpectedVersion, Guid InvoiceLineId, Guid GoodsAcceptanceId, bool Approve,
    string? Reason = null, Guid? GoodsAcceptanceLineId = null, Guid? AdjustmentId = null);

public sealed record PurchaseInvoiceWeightStepViewV1(int StepNo, int DecisionNo, string Kind, bool? SameWeight, string? DocumentKg, string? ScaleKg,
    string? LabelKg, string? Source, bool HasDifference, string? Reason, DateTimeOffset RecordedAtUtc);

/// <summary><see cref="CanDecide"/>: an approval is pending and the reader is not the person who entered it. The permission is checked by the command.
/// <see cref="BlockedCode"/>: why the pending weight cannot be approved now.</summary>
public sealed record PurchaseInvoiceWeightShareViewV1(Guid InvoiceLineId, Guid GoodsAcceptanceId, Guid? GoodsAcceptanceLineId, string Version, string State, string Basis,
    string Quantity, string AcceptedQuantity, string? ReceiptKg, string? ShareKg, string? EqualShareKg, bool SuggestDifferent, bool CanDecide,
    string? BlockedCode, IReadOnlyList<PurchaseInvoiceWeightStepViewV1> Steps, IReadOnlyList<PurchaseInvoiceReturnWeightViewV1> Returns);

/// <summary>ALS-D159: goods that left the receipt before the invoice without a recorded weight. <see cref="ReturnedKg"/>: the approved weight in use.</summary>
public sealed record PurchaseInvoiceReturnWeightViewV1(Guid AdjustmentId, string Version, string State, string Quantity, string? ReturnedKg, bool CanDecide,
    string? BlockedCode, IReadOnlyList<PurchaseInvoiceWeightStepViewV1> Steps);
public sealed record PurchaseInvoiceWeightSharesViewV1(Guid InvoiceId, string InvoiceVersion, IReadOnlyList<PurchaseInvoiceWeightShareViewV1> Shares);

/// <summary>The entered weights that wait for a second person, oldest first; <see cref="Truncated"/> when more wait than are listed.</summary>
public sealed record PurchaseInvoicePendingWeightsV1(bool Truncated, IReadOnlyList<PurchaseInvoicePendingWeightV1> Items);
public sealed record PurchaseInvoicePendingWeightV1(Guid InvoiceId, string OfficialNumber, Guid InvoiceLineId, int LineNo, Guid GoodsAcceptanceId,
    Guid? GoodsAcceptanceLineId, Guid? AdjustmentId, DateTimeOffset EnteredAtUtc, bool OwnEntry, string? BlockedCode);
public sealed record PurchaseInvoiceWeightShareCommandResponseV1(PurchaseInvoiceWeightSharesViewV1 Weights, bool IsReplay, string OriginalCorrelationId);

/// <summary>The owner's stored facts of one share. <see cref="IsCoil"/>: the receipt's label carries a coil number.</summary>
public sealed record PurchaseInvoiceWeightShareFactsV1(PurchaseInvoiceWeighedShare Share, PurchaseInvoiceResolvedWeight Resolved,
    PurchaseInvoiceWeightLedger Ledger, bool IsCoil, IReadOnlyList<PurchaseInvoiceWeighedShare> SameReceipt, string? BlockedCode = null,
    IReadOnlyList<PurchaseInvoiceReturnWeightFactsV1>? Returns = null)
{
    public decimal? EqualShareKg => Resolved.EqualKilograms?.Round(PurchaseInvoiceWeightLedger.WeightScale);

    /// <summary>Why the entry that waits cannot be approved now, or why the answer in force does not hold any more.</summary>
    public string? StopCode => Ledger.State == PurchaseInvoiceWeightState.ApprovalPending ? BlockedCode ?? Ledger.ApprovalStop(EqualShareKg)
        : PurchaseInvoiceWeightShareWireV1.State(this) == PurchaseInvoiceWeightState.AnswerMissing && Resolved.Contradicted
            ? PurchaseInvoiceWeightLedger.ContradictsEqualShare : null;
}
public sealed record PurchaseInvoiceReturnWeightFactsV1(PurchaseInvoiceReceiptAdjustment Adjustment, PurchaseInvoiceWeightLedger Ledger, string? BlockedCode);
public sealed record PurchaseInvoiceWeightSharesFactsV1(PurchaseIncomingInvoiceSnapshot Invoice, IReadOnlyList<PurchaseInvoiceWeightShareFactsV1> Shares);
public sealed record PurchaseInvoiceWeightShareWriteResultV1(PurchaseInvoiceWeightSharesFactsV1? Facts, PurchasingTerminalRefusal? Refusal,
    bool IsReplay, string OriginalCorrelationId);

public sealed record PurchaseInvoiceWeightShareKeyV1(Guid InvoiceLineId, Guid GoodsAcceptanceId, Guid? GoodsAcceptanceLineId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AdjustmentId = null)
{
    /// <summary>The history the key means: the share's own, or that of one return of it; null when the return is not asked about.</summary>
    public PurchaseInvoiceWeightLedger? Ledger(PurchaseInvoiceWeightShareFactsV1 share) => AdjustmentId is { } step
        ? share.Returns?.SingleOrDefault(item => item.Adjustment.AdjustmentId == step)?.Ledger : share.Ledger;

    public bool Names(PurchaseInvoiceWeighedShare share) =>
        (InvoiceLineId, GoodsAcceptanceId, GoodsAcceptanceLineId) == (share.InvoiceLineId, share.GoodsAcceptanceId, share.GoodsAcceptanceLineId);
}

public static class PurchaseInvoiceWeightShareCommandsV1
{
    public const string Answer = "purchasing.incoming-invoice.weight-answer.v1";
    public const string Decide = "purchasing.incoming-invoice.weight-decision.v1";
}

public interface IPurchaseInvoiceWeightShareStoreV1
{
    Task<PurchaseInvoiceWeightSharesFactsV1?> ReadWeightSharesAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    /// <param name="reader">The person who reads: their own entries are marked.</param>
    Task<PurchaseInvoicePendingWeightsV1> ReadPendingWeightsAsync(string reader, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default);

    /// <summary>The invoice with the weight decisions in force; nothing is written.</summary>
    Task<PurchaseIncomingInvoiceSnapshot> WithWeightsAsync(PurchaseIncomingInvoiceSnapshot invoice, CancellationToken cancellationToken = default);

    Task<PurchaseInvoiceWeightShareWriteResultV1?> FindWeightAttemptAsync(Guid invoiceId, string command, PurchasingWriteEnvelope envelope,
        string requestHash, CancellationToken cancellationToken = default);

    /// <summary>Appends the step <paramref name="step"/> makes of the share it is given; null when the invoice does not exist.</summary>
    Task<PurchaseInvoiceWeightShareWriteResultV1?> AppendWeightStepAsync(Guid invoiceId, PurchaseInvoiceWeightShareKeyV1 key, string command,
        PurchasingWriteEnvelope envelope, string requestHash,
        Func<PurchaseIncomingInvoiceSnapshot, PurchaseInvoiceWeightShareFactsV1, PurchaseInvoiceWeightLedger, PurchaseInvoiceWeightStep> step,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);
}

public static class PurchaseInvoiceWeightShareWireV1
{
    public static PurchaseInvoiceWeightSharesViewV1 View(PurchaseInvoiceWeightSharesFactsV1 facts, string reader) => new(facts.Invoice.Id,
        facts.Invoice.Version.ToString(CultureInfo.InvariantCulture), [.. facts.Shares.Select(share => new PurchaseInvoiceWeightShareViewV1(
            share.Share.InvoiceLineId, share.Share.GoodsAcceptanceId, share.Share.GoodsAcceptanceLineId, share.Ledger.Version.ToString(CultureInfo.InvariantCulture), State(share).ToString(),
            share.Resolved.Basis.ToString(), Text(share.Share.Quantity), Text(share.Share.AcceptedQuantity),
            Text(share.Share.ReceiptKg), Text(share.Resolved.Kilograms?.Round(PurchaseInvoiceWeightLedger.WeightScale)),
            Text(share.EqualShareKg), share.IsCoil,
            State(share) == PurchaseInvoiceWeightState.ApprovalPending && share.Ledger.Latest!.ActorId != reader,
            share.StopCode, Steps(share.Ledger), [.. (share.Returns ?? []).Select(item => new PurchaseInvoiceReturnWeightViewV1(item.Adjustment.AdjustmentId,
                item.Ledger.Version.ToString(CultureInfo.InvariantCulture), item.Ledger.State.ToString(), Text(item.Adjustment.UndoQuantity),
                Text(item.Ledger.Decision?.DocumentedKg), item.Ledger.State == PurchaseInvoiceWeightState.ApprovalPending && item.Ledger.Latest!.ActorId != reader,
                item.BlockedCode, Steps(item.Ledger)))]))]);

    private static IReadOnlyList<PurchaseInvoiceWeightStepViewV1> Steps(PurchaseInvoiceWeightLedger ledger) => [.. ledger.Steps.Select(step =>
        new PurchaseInvoiceWeightStepViewV1(step.StepNo, step.DecisionNo, step.Kind.ToString(), step.Answer?.SameWeight, Text(step.Answer?.DocumentKg),
            Text(step.Answer?.ScaleKg), Text(step.Answer?.LabelKg), step.Answer?.Source?.ToString(), step.HasDifference, step.Reason, step.RecordedAtUtc))];

    /// <summary>A share that takes the whole receipt, or all that was left of it, is never asked; an answer given earlier stays readable.</summary>
    public static PurchaseInvoiceWeightState State(PurchaseInvoiceWeightShareFactsV1 share) =>
        share.Resolved.Basis is PurchaseInvoiceWeightBasis.WholeReceipt or PurchaseInvoiceWeightBasis.RemainingWeight
            ? PurchaseInvoiceWeightState.NotAsked
            : share.Resolved.Contradicted && share.Ledger.State == PurchaseInvoiceWeightState.Decided ? PurchaseInvoiceWeightState.AnswerMissing : share.Ledger.State;

    public static PurchaseInvoiceWeightAnswerRequestV1 ReadAnswer(string json)
    {
        var request = Read<PurchaseInvoiceWeightAnswerRequestV1>(json);
        _ = Version(request.ExpectedVersion); _ = Answer(request);
        if (request.InvoiceLineId == Guid.Empty || request.GoodsAcceptanceId == Guid.Empty || request.GoodsAcceptanceLineId == Guid.Empty
            || request.AdjustmentId == Guid.Empty) throw new JsonException("Share is required.");
        return request;
    }

    public static PurchaseInvoiceWeightDecisionRequestV1 ReadDecision(string json)
    {
        var request = Read<PurchaseInvoiceWeightDecisionRequestV1>(json);
        _ = Version(request.ExpectedVersion);
        if (request.InvoiceLineId == Guid.Empty || request.GoodsAcceptanceId == Guid.Empty || request.GoodsAcceptanceLineId == Guid.Empty
            || request.AdjustmentId == Guid.Empty) throw new JsonException("Share is required.");
        return request;
    }

    public static int Version(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && text == value.ToString(CultureInfo.InvariantCulture) ? value : throw new JsonException("Version is required.");

    public static PurchaseInvoiceWeightAnswer Answer(PurchaseInvoiceWeightAnswerRequestV1 request) => new(request.SameWeight,
        Kilograms(request.DocumentKg), Kilograms(request.ScaleKg), Kilograms(request.LabelKg), request.Source switch
        {
            null => null,
            nameof(PurchaseInvoiceWeightSource.Document) => PurchaseInvoiceWeightSource.Document,
            nameof(PurchaseInvoiceWeightSource.Scale) => PurchaseInvoiceWeightSource.Scale,
            nameof(PurchaseInvoiceWeightSource.Label) => PurchaseInvoiceWeightSource.Label,
            _ => throw new JsonException("Source is unknown."),
        }, request.Reason);

    private static decimal? Kilograms(string? text) => text is null ? null
        : decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value > 0m
            && PurchaseAcceptanceParticipantContractV1.FormatQuantity(value) == text ? value : throw new JsonException("Kilograms are not canonical.");

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");
    private static string? Text(decimal? value) => value is { } known ? Text(known) : null;
    private static string Text(decimal value) => PurchaseAcceptanceParticipantContractV1.FormatQuantity(value);
}
