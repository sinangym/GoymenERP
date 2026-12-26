using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D249: a payment made to an employee and rejected after its record does not
/// come back into the cash or bank account; its exact amount becomes the employee's receivable on the rejection day. The
/// receivable is a row of the employee advance ledger (approved when written, no advance policy) with one opening movement of
/// kind <see cref="FinanceEmployeeAdvanceMovementKinds.Receivable"/> that moves no money. It then closes like a paid advance:
/// by a later claim's offset or a refund. One receivable per rejected payment (a unique index on its source); it is written in
/// the rejection's own Serializable save, never on its own.
/// </summary>
internal static class FinanceEmployeeReceivables
{
    internal static FinanceEmployeeAdvanceRow Open(FinanceDbContext database, FinanceContext context, int sourceKind, Guid sourceId,
        Guid employeeId, Guid? employeeUserId, Guid currencyId, string amount, DateOnly day, DateTimeOffset now,
        int treasurySourceKind, Guid treasuryAccountId, string documentNumber, string documentNumberFormatVersion)
    {
        if (sourceKind is not (FinanceEmployeeReceivableSources.ClaimPayment or FinanceEmployeeReceivableSources.ExpensePayment)
            || sourceId == Guid.Empty || employeeId == Guid.Empty || currencyId == Guid.Empty || string.IsNullOrWhiteSpace(amount)
            || string.IsNullOrWhiteSpace(documentNumber) || string.IsNullOrWhiteSpace(documentNumberFormatVersion))
            throw new InvalidOperationException("Çalışan alacağı kaynağı, çalışanı, tutarı ve belge numarasıyla açılır.");
        var advance = new FinanceEmployeeAdvanceRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, Version = 1, EmployeeId = employeeId, EmployeeUserId = employeeUserId,
            CurrencyId = currencyId, AmountText = amount, RemainingText = amount, Description = documentNumber,
            Purpose = (int)FinanceEmployeeAdvancePurposeV1.Business, Status = FinanceEmployeeAdvanceStatuses.Approved,
            PreparedBy = context.ActorId, PreparedAtUtc = now, LastSavedBy = context.ActorId, LastSavedAtUtc = now,
            ApprovedBy = context.ActorId, ApprovedAtUtc = now, ApprovedOn = day,
            ReceivableSourceKind = sourceKind, ReceivableSourceId = sourceId,
        };
        database.EmployeeAdvances.Add(advance);
        database.EmployeeAdvanceMovements.Add(new FinanceEmployeeAdvanceMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, AdvanceId = advance.Id, Version = 2,
            Kind = FinanceEmployeeAdvanceMovementKinds.Receivable, SourceKind = treasurySourceKind, TreasuryAccountId = treasuryAccountId,
            CurrencyId = currencyId, AmountText = amount, OccurredOn = day, DocumentNumber = documentNumber,
            DocumentNumberFormatVersion = documentNumberFormatVersion, Status = FinanceEmployeeAdvanceMovementStatuses.Approved,
            RecordedBy = context.ActorId, RecordedAtUtc = now, DecidedBy = context.ActorId, DecidedAtUtc = now,
        });
        return advance;
    }

    /// <summary>
    /// The TL side of the receivable: a TL payment is its own TL amount; a foreign-currency payment has no documented TL amount
    /// in Finance (Missing) and Accounting waits — no rate is chosen here.
    /// </summary>
    internal static FinanceReceivableTlEquivalentV1 TlEquivalent(Guid currencyId, string amount) =>
        currencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            ? new FinanceReceivableTlEquivalentV1(FinanceReceivableTlEquivalentV1.NotApplicable, amount)
            : new FinanceReceivableTlEquivalentV1(FinanceReceivableTlEquivalentV1.Missing, null);
}
