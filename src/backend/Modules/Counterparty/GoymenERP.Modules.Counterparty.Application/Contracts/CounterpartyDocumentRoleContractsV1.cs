using GoymenERP.Modules.Counterparty.Domain.Accounts;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// KIM-D112/D115/D116 (SINAN_KARARLARI_2026-12-05_ACILIS_DOSYALARI_EK2): the role a cari gets by itself when its first
/// document in that direction is approved or finalized (never on a draft). Only Counterparty writes the role; Sales,
/// Purchasing and Manufacturing call this port from their own approval. A role is never removed (KIM-D117).
/// </summary>
public enum CounterpartyDocumentRoleSourceV1
{
    SalesOrderApproved = 1,
    SalesInvoiceFinalizedWithoutOrder = 2,
    PurchaseOrderApproved = 3,
    PurchaseInvoiceFinalizedWithoutOrder = 4,
    TollingOrderApproved = 5,
}

public static class CounterpartyDocumentRoleV1
{
    public const string CommandName = "counterparty.company-account.roles.document-added.v1";
    public const string EventType = "counterparty.company-account.roles.added.v1";
    public const string AuditOperation = "AddRolesFromDocument";
    /// <summary>The audit reason marks the addition as automatic ("kendiliğinden").</summary>
    public const string Reason = "Rol kendiliğinden eklendi: ilk onaylanan belge";

    /// <summary>
    /// The roles a source may add. Sales → Müşteri, purchasing → Tedarikçi; a tolling order adds Fason together with the
    /// direction role its own direction needs (KIM-D116 with KIM-D103/D104), which the caller names.
    /// </summary>
    public static bool IsAllowed(CounterpartyDocumentRoleSourceV1 source, PartyRole roles) => source switch
    {
        CounterpartyDocumentRoleSourceV1.SalesOrderApproved or CounterpartyDocumentRoleSourceV1.SalesInvoiceFinalizedWithoutOrder
            => roles == PartyRole.Customer,
        CounterpartyDocumentRoleSourceV1.PurchaseOrderApproved or CounterpartyDocumentRoleSourceV1.PurchaseInvoiceFinalizedWithoutOrder
            => roles == PartyRole.Supplier,
        CounterpartyDocumentRoleSourceV1.TollingOrderApproved
            => roles is (PartyRole.Tolling | PartyRole.Customer) or (PartyRole.Tolling | PartyRole.Supplier),
        _ => false,
    };

    /// <summary>
    /// A (26 Dec): one source document adds a cari's roles once. The key is the document AND the cari (and the roles), never
    /// the approver: a second or different approver, or a revision approval, finds the role already there and returns
    /// calmly; a revision that moves the document to another cari adds the role to that cari and never removes it from the
    /// first.
    /// </summary>
    public static string IdempotencyKey(CounterpartyDocumentRoleSourceV1 source, Guid sourceDocumentId, Guid partyId, PartyRole roles) =>
        $"document-role:{(int)source}:{sourceDocumentId:N}:{partyId:N}:{(int)roles}";
}

/// <param name="SourcePermission">The approval permission the caller measured (recorded in the audit, never widened).</param>
public sealed record AddCounterpartyRolesFromDocumentV1(Guid PartyId, PartyRole Roles, CounterpartyDocumentRoleSourceV1 Source,
    Guid SourceDocumentId, string SourcePermission, IReadOnlyList<string> SourceRoleCodes);

public enum CounterpartyDocumentRoleOutcomeV1 { Added = 1, AlreadyHeld = 2, AccountNotFound = 3, Conflict = 4 }

public sealed record CounterpartyDocumentRoleResultV1(CounterpartyDocumentRoleOutcomeV1 Outcome, PartyRole RolesAfter, bool IsReplay);

/// <summary>
/// Caller rules: call AFTER the document's approval is final (committed). The role is recorded separately,
/// in Counterparty's own transaction, and is never taken back if the approval later falls away (KIM-D117: a role is never
/// removed). A <see cref="CounterpartyDocumentRoleOutcomeV1.Conflict"/> answer is not swallowed: retry the call (the same key is
/// safe) or show a warning; it never undoes the document's approval.
/// </summary>
public interface ICounterpartyDocumentRoleWriterV1
{
    Task<CounterpartyDocumentRoleResultV1> AddRolesFromDocumentAsync(AddCounterpartyRolesFromDocumentV1 command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken = default);
}
