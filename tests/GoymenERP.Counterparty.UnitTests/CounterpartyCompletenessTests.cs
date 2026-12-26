using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyCompletenessTests
{
    private static CounterpartyCompletenessFactsV1 Facts(bool active = true, string? name = "SENTETIK", string? vkn = null,
        string? country = null, string? foreign = null, bool address = false, bool iban = false) =>
        new(active, name, vkn, country, foreign, address, iban);

    [Fact]
    public void A_draft_like_cari_without_identity_or_address_may_still_be_used_on_an_order()
    {
        Assert.Empty(CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.Order, Facts()));
        Assert.Equal(new[] { "accountActive" }, CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.Order, Facts(active: false)));
    }

    [Fact]
    public void An_official_document_needs_name_identity_and_address_and_lists_every_gap()
    {
        Assert.Equal(new[] { "legalName", "taxIdentity", "address" },
            CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, Facts(name: " ")));
        Assert.Empty(CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, Facts(vkn: "1234567890", address: true)));
    }

    [Fact]
    public void A_foreign_cari_needs_only_its_country_for_a_document()
    {
        Assert.Empty(CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, Facts(country: "DE", address: true)));
        Assert.Equal(new[] { "taxIdentity" },
            CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, Facts(foreign: "DE1", address: true)));
        Assert.Empty(CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument,
            Facts(country: "DE", foreign: "DE1", address: true)));
    }

    [Fact]
    public void A_supplier_payment_also_needs_a_valid_iban()
    {
        Assert.Equal(new[] { "iban" }, CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.SupplierPayment,
            Facts(vkn: "1234567890", address: true)));
        Assert.Empty(CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.SupplierPayment,
            Facts(vkn: "1234567890", address: true, iban: true)));
        Assert.Equal("counterparty_incomplete_for_supplier_payment", CounterpartyCompletenessFieldsV1.RefusalCode(CounterpartyCompletenessPurposeV1.SupplierPayment));
    }
}
