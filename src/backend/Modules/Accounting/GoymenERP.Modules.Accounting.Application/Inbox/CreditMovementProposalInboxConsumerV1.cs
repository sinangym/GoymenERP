using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed class CreditMovementProposalInboxConsumerV1(ICreditMovementProposalStoreV1 store) : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken) => store.AcceptAsync(envelope, cancellationToken);
    public static CreditMovementSourceV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != envelope.CompanyId
            || envelope.SourceName != CreditMovementProposalInboxV1.SourceName || envelope.EventType != CreditMovementProposalInboxV1.EventType
            || envelope.Version != 1 || envelope.EventId == Guid.Empty || envelope.OccurredAtUtc == default || envelope.OccurredAtUtc.Offset != TimeSpan.Zero
            || !Text(envelope.CorrelationId, 128) || envelope.CausationId is { Length: > 128 }) throw Invalid();
        CreditMovementSourceV1? value;
        try { value = JsonSerializer.Deserialize<CreditMovementSourceV1>(envelope.PayloadJson, Json); }
        catch (JsonException) { throw Invalid(); }
        if (value is null || value.CompanyId != envelope.CompanyId || value.EventId != envelope.EventId
            || value.MovementId == Guid.Empty || value.CreditAccountId == Guid.Empty || value.CurrencyId == Guid.Empty
            || value.Kind is not ("Drawdown" or "Repayment" or "InterestAccrual" or "OpeningBalance" or "NonCashCompensation" or "NonCashRepayment")
            || value.SourceDocument is not { } source || !Text(source.Reference, 200) || !Text(source.Revision, 100) || source.DocumentDate == default
            || value.TransactionDate == default || value.AccountingDate == default || !Text(value.ApprovedBy, 128) || !Text(value.Reason, 1000)
            || value.Components is not { Count: > 0 and <= 7 } || value.Components.Any(x => x is null)) throw Invalid();
        if (value.Components.Select(x => x.Kind).Distinct(StringComparer.Ordinal).Count() != value.Components.Count) throw Invalid();
        foreach (var part in value.Components)
            if (part.Kind is not ("principal" or "interest" or "bsmv" or "kkdf" or "commission" or "fee" or "vat") || !Amount(part.Amount)
                || part.FunctionalAmount is { } functional && !Amount(functional)) throw Invalid();
        if (!value.Components.Any(x => x.Amount.Any(c => c is >= '1' and <= '9'))
            || value.Kind is "Drawdown" or "OpeningBalance" && !value.Components.Any(x => x.Kind == "principal" && x.Amount.Any(c => c is >= '1' and <= '9'))
            || value.Kind == "InterestAccrual" && value.Components.Any(x => x.Kind == "principal")) throw Invalid();
        if (value.ReversesMovementId is { } reverse && (reverse != value.MovementId || value.Kind != "OpeningBalance")) throw Invalid();
        if (value.BankEffect is { } bank && (value.Kind is not ("Drawdown" or "Repayment" or "NonCashCompensation" or "NonCashRepayment") || bank.BankAccountId == Guid.Empty
            || !Amount(bank.Amount) || !bank.Amount.Any(c => c is >= '1' and <= '9') || !Text(bank.SourceReference, 200))) throw Invalid();
        if (!ValidNonCashShape(value)) throw Invalid();
        return value;
    }
    // Funding/debt identity is recorded source evidence, never a drawdown or inferred bank movement.
    internal static bool ValidNonCashShape(CreditMovementSourceV1 value)
    {
        if (value.Kind is not ("NonCashCompensation" or "NonCashRepayment")) return value.NonCashActual is null;
        if (value.NonCashActual is not { } actual || !Text(actual.OccurrenceReference, 200)
            || value.ReversesMovementId is not null) return false;
        if (value.Kind == "NonCashRepayment")
            return actual.Funding is null && actual.PrincipalSettledAtCompensation is null
                && actual.OriginalDebt is { } debt && debt.CompensationMovementId != Guid.Empty
                && debt.CompensationMovementId != value.MovementId && Version(debt.ExpectedCompensationVersion)
                && ValidBank(value.BankEffect);
        if (actual.OriginalDebt is not null || value.Components is null) return false;
        var principals = value.Components.Where(x => x is not null && x.Kind == "principal").ToArray();
        if (principals.Length != 1 || !Amount(principals[0].Amount)
            || !principals[0].Amount.Any(c => c is >= '1' and <= '9')) return false;
        return actual.Funding switch
        {
            "BankOwnFunds" => value.BankEffect is null && actual.PrincipalSettledAtCompensation is null,
            "CompanyDirectDebit" => ValidBank(value.BankEffect) && Amount(actual.PrincipalSettledAtCompensation)
                && AmountAtMost(actual.PrincipalSettledAtCompensation!, principals[0].Amount)
                && AmountAtMost(actual.PrincipalSettledAtCompensation!, value.BankEffect!.Amount),
            _ => false,
        };
    }
    private static bool ValidBank(CreditMovementSourceBankV1? bank) => bank is not null && bank.BankAccountId != Guid.Empty
        && Amount(bank.Amount) && bank.Amount.Any(c => c is >= '1' and <= '9') && Text(bank.SourceReference, 200);
    private static bool Version(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
        && version > 0 && version.ToString(CultureInfo.InvariantCulture) == value;
    // Compare validated source text losslessly; journal Decimal representability is a later gate.
    private static bool AmountAtMost(string value, string maximum)
    {
        var left = value.Split('.'); var right = maximum.Split('.');
        var wholeLeft = left[0].TrimStart('0'); var wholeRight = right[0].TrimStart('0');
        if (wholeLeft.Length != wholeRight.Length) return wholeLeft.Length < wholeRight.Length;
        var whole = string.CompareOrdinal(wholeLeft, wholeRight);
        if (whole != 0) return whole < 0;
        var fractionLeft = left.Length == 2 ? left[1] : "";
        var fractionRight = right.Length == 2 ? right[1] : "";
        var scale = Math.Max(fractionLeft.Length, fractionRight.Length);
        return string.CompareOrdinal(fractionLeft.PadRight(scale, '0'), fractionRight.PadRight(scale, '0')) <= 0;
    }
    private static bool Text(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();
    private static bool Amount(string? value)
    {
        if (value is null || value.Length is < 1 or > 128 || value.Any(c => c is not (>= '0' and <= '9') && c != '.')) return false;
        var parts = value.Split('.');
        return parts.Length <= 2 && parts.All(x => x.Length > 0);
    }
    private static OutboxPermanentFailureException Invalid() => new("credit_movement_source_invalid", "Kredi hareketinin değişmez kaynağı doğrulanamadı.");
}
