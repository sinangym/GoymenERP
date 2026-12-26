using System.Globalization;

namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>C9: what a withdrawal restored — the pending revision it withdrew, the approved revision it restored and why.</summary>
public sealed record RevisionWithdrawalFacts(int WithdrawnRevision, int RestoredFromRevision, string WithdrawnBy,
    DateTimeOffset WithdrawnAtUtc, string Reason, IReadOnlyList<RevisionLineSnapshot> PendingLines);

public sealed partial class SalesOrderDraft
{
    /// <summary>
    /// C9 — option A: the person who opened a pending revision of an approved order withdraws it with a
    /// reason and the expected version; the last approved commercial content comes back and the order is Approved again under the
    /// approval it had. Withdrawal is not a rejection (no approver decides) and not a cancellation (a later, separate decision).
    /// <list type="bullet">
    /// <item><b>Only a pending revision:</b> lifecycle Draft, a revision after an approved one (Rev.N &gt; 0 with Rev.N−1 archived),
    /// internal approval Preparing / PendingApproval / Rejected. An order with no approved revision is the first submission's own case
    /// (its Withdraw, D2) and is refused here.</item>
    /// <item><b>Only its preparer:</b> the actor who opened the revision (the archive's <c>ArchivedBy</c>).</item>
    /// <item><b>What it restores:</b> every line's quantity, commercial fields and tax from the archived approved revision; the
    /// approval facts of that revision. The revision counter is NOT moved back (Rev.N stays; its content equals Rev.N−1) and the
    /// archive stays; the pending values are returned in <see cref="RevisionWithdrawalFacts.PendingLines"/> for the audit trail.</item>
    /// <item><b>Stops with a reason (nothing moves) when:</b> the revision changed the header or the line set (added/removed lines),
    /// the order needs a customer acceptance, or a restored quantity would be below what is already shipped, loaded or invoiced on
    /// the line (<paramref name="floors"/>, read by the caller from the owners; a missing floor is the caller's fail-closed 503).</item>
    /// <item><b>Kept:</b> shipments, invoices, allocations, independent lines and every movement in between — the pending revision
    /// never reached a consumer (SAT-D103: shipping went on under the last approved revision), so nothing outside is undone.</item>
    /// </list>
    /// One version step; a replay of the same key answers the stored result (the store); a race with the approval is decided by the
    /// version token (one wins).
    /// </summary>
    public RevisionWithdrawalFacts WithdrawPendingRevision(long expectedVersion, string actorId, string? reason,
        IReadOnlyDictionary<Guid, decimal> floors, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(floors);
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionReasonRequired, "Revizyonu geri çekme gerekçe ister.");
        }

        var text = reason.Trim();
        if (text.Length > MaximumRevisionReasonLength)
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionReasonTooLong,
                $"Gerekçe en fazla {MaximumRevisionReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
        }

        var approved = archivedRevisions.LastOrDefault();
        if (State != SalesDraftState.Draft || Revision == 0 || approved is null || approved.Revision != Revision - 1
            || ApprovalState is not (InternalApprovalState.Preparing or InternalApprovalState.PendingApproval
                or InternalApprovalState.Rejected))
        {
            throw StateConflict("Yalnız onaylı bir siparişin bekleyen revizyonu geri çekilir (ilk başvuru kendi geri çekmesiyle çekilir).");
        }

        if (!string.Equals(approved.ArchivedBy, actor, StringComparison.Ordinal))
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalNotPreparer,
                "Bekleyen revizyonu yalnız onu açan kişi geri çeker.");
        }

        if (CustomerAcceptanceRequired)
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalUnsupported,
                "Müşteri kabulü gereken siparişte revizyon geri çekme bu yolla yapılmaz (geri gelen onay müşteri kabulü taşımaz).");
        }

        if (approved.Header is not { } header || header.PartyId != Header.PartyId || header.CompanyAccountId != Header.CompanyAccountId
            || header.CurrencyId != Header.CurrencyId || !Equals(header.DeliveryAddress, Header.DeliveryAddress)
            || !Equals(header.Contact, Header.Contact) || header.SalesOwnerUserId != Header.SalesOwnerUserId
            || !Equals(header.DueTerms, Header.DueTerms) || !Equals(header.BuyerTax, Header.BuyerTax)
            || approved.MoneyProfileId != Money.ProfileId)
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalUnsupported,
                "Revizyon başlığı (müşteri, para birimi, adres, vade, vergi) değiştirdi; bu yolla geri çekilmez, onay yetkilisi reddeder.");
        }

        var approvedIds = approved.Lines.Select(line => line.LineId).ToHashSet();
        if (lines.Count != approved.Lines.Count || lines.Any(line => !approvedIds.Contains(line.Id)))
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalUnsupported,
                "Revizyon satır ekledi ya da kaldırdı; bu yolla geri çekilmez, onay yetkilisi reddeder.");
        }

        // Check every line before anything moves.
        var restores = new List<(SalesOrderDraftLine Line, RevisionLineSnapshot Approved, Quantity Quantity)>();
        foreach (var line in lines)
        {
            var was = approved.Lines.Single(item => item.LineId == line.Id);
            if (was.OrderUnitId != line.OrderUnit.UnitId || was.ProductId != line.Product.ProductId)
            {
                throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalUnsupported, "Revizyon satırın ürününü ya da birimini değiştirdi.");
            }

            var value = decimal.Parse(was.QuantityText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            var quantity = RequireQuantity(value, line.OrderUnit);
            if (floors.TryGetValue(line.Id, out var floor) && value < floor)
            {
                throw new SalesRuleException(SalesRuleCodes.RevisionWithdrawalBelowFloor,
                    "Son onaylı miktar, satırda sevk edilmiş, yüklenmiş ya da faturalanmış miktarın altında; geri çekme durdu.");
            }

            restores.Add((line, was, quantity));
        }

        var pending = lines.Select(line => new RevisionLineSnapshot(line.Id, line.LineNo, line.Product.ProductId, line.Product.ProductVersion,
            line.OrderUnit.UnitId, line.QuantityText, line.Commercial, line.Tax, line.CertificateRequest)).ToArray();
        foreach (var (line, was, quantity) in restores)
        {
            if (!string.Equals(line.QuantityText, was.QuantityText, StringComparison.Ordinal))
            {
                line.ReplaceQuantity(quantity, was.QuantityText);
            }

            if (line.Commercial != was.Commercial)
            {
                line.ReplaceCommercial(was.Commercial);
            }

            if (!Equals(line.Tax, was.Tax))
            {
                line.ReplaceTax(was.Tax);
            }

            // SAT-D556: the approved revision's certificate request comes back too ("Belirtilmedi" for an archive older than the field).
            var certificate = was.CertificateRequest ?? GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified;
            if (!string.Equals(line.CertificateRequest, certificate, StringComparison.Ordinal))
            {
                line.ReplaceCertificateRequest(certificate);
            }
        }

        var withdrawnRevision = Revision;
        ApprovalState = InternalApprovalState.Approved;
        Approval = approved.Approval;
        Touch(now);
        return new RevisionWithdrawalFacts(withdrawnRevision, approved.Revision, actor, now.ToUniversalTime(), text, pending);
    }
}
