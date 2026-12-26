using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D265 (temporary General Manager hold): a cost correction whose account the user chooses needs the General Manager at
/// any amount. The invoice line COGS correction, the inventory cost (a line whose account a person chose) and the manufacturing cost
/// difference (selected debit/credit accounts) approvals have no General Manager step yet (THROW 52697, a go-live lock), so
/// each refuses with <see cref="AccountingErrorCodes.CostCorrectionGeneralManagerPending"/> after its own approval checks:
/// no journal, the proposal stays Prepared and listed, its amount and accounts unchanged. An inventory cost whose two
/// accounts came from approved rules is an ordinary voucher and does not ask.
/// </summary>
internal static class AccountingCostCorrectionGeneralManagerHoldV1
{
    private static readonly AsyncLocal<bool> SyntheticDecision = new();

    public static AccountingDomainException Refusal() => new(AccountingErrorCodes.CostCorrectionGeneralManagerPending,
        "Hesabı kullanıcının seçtiği maliyet düzeltmesi Genel Müdür onayı ister; Genel Müdür adımı devreye alınana kadar fiş yazılmaz.");

    /// <summary>Refuses unless a synthetic General Manager decision is in scope (tests only; production never sets one).</summary>
    public static void RefuseUntilGeneralManagerStep()
    {
        if (!SyntheticDecision.Value) throw Refusal();
    }

    /// <summary>
    /// TEST STAND-IN ONLY for the later General Manager step (52697): existing facts that prove what an approval does after
    /// the General Manager's decision (posting shape, races, receipts, cleanup) run inside this scope on their own async flow.
    /// No production code calls it; it is internal and visible only to the test assemblies (InternalsVisibleTo).
    /// </summary>
    internal static IDisposable SyntheticGeneralManagerDecisionForTests()
    {
        var prior = SyntheticDecision.Value;
        SyntheticDecision.Value = true;
        return new Restore(prior);
    }

    private sealed class Restore(bool prior) : IDisposable
    {
        public void Dispose() => SyntheticDecision.Value = prior;
    }
}
