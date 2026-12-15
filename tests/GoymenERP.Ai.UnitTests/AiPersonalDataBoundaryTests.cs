using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Ai.UnitTests;

// AI-D78 (SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP S1/S10/S11/S12): personal data is masked inside the company,
// counterparty titles become CARI-n, amounts/quantities/dates go as they are unless a switch is closed, and the residual
// check fails closed. Synthetic values only (SENTETIK); no real person, company or amount.
public sealed class AiPersonalDataBoundaryTests
{
    private static readonly Guid SyntheticLegalParty = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SyntheticSoleProprietor = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static AiPersonalDataDictionaryV1 Dictionary() => new(
        ["Sentetik Yetkiliadı"],
        [
            new AiCounterpartyDictionaryEntryV1(SyntheticLegalParty, "Sentetik Örnek Metal Sanayi A.Ş.", false, null),
            new AiCounterpartyDictionaryEntryV1(SyntheticSoleProprietor, "Örnekadı Sentetikoğlu Ticaret", true, "1234567890"),
        ]);

    private static AiPersonalDataMaskingSessionV1 Session(params AiEgressContentTypeV1[] closed) =>
        new(Dictionary(), new AiEgressContentSwitchesV1(closed, "SENTETIK-POLICY"));

    [Fact]
    public void Amounts_quantities_products_units_and_dates_go_as_they_are()
    {
        using var session = Session();
        const string text = "SENTETIK-URUN-7 icin 1.250,50 TL birim fiyatla 2.000 adet, 12.01.2027 teslim, iskonto %5";

        var masked = session.MaskFreeText(text);

        Assert.Equal(text, masked);
    }

    [Theory]
    [InlineData("sentetik@example.invalid adresine yaz", "[[eposta:1]]")]
    [InlineData("TR00 0000 0000 0000 0000 0000 00 hesabina", "[[iban:1]]")]
    [InlineData("0 500 000 00 00 numarasini ara", "[[telefon:1]]")]
    [InlineData("+90 500 000 00 00 numarasini ara", "[[telefon:1]]")]
    [InlineData("kimlik 10000000146 olan", "[[kimlik-no:1]]")]
    [InlineData("Ahmet Örnekoğlu siparisi", "[[kisi:1]]")]
    [InlineData("Sayın Örnekoğlu, siparis ekte", "[[kisi:1]]")]
    [InlineData("Örnekoğlu Bey aradi", "[[kisi:1]]")]
    public void Personal_data_shapes_become_tokens(string text, string expectedToken)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.Contains(expectedToken, masked, StringComparison.Ordinal);
        Assert.True(session.Inspect(masked).IsClean);
    }

    [Fact]
    public void An_address_line_is_masked_as_a_whole()
    {
        using var session = Session();

        var masked = session.MaskFreeText("Teslim yeri:\nSentetik Mah. Örnek Cad. No: 5 Merkez\n100 adet");

        Assert.NotNull(masked);
        Assert.DoesNotContain("Sentetik Mah.", masked, StringComparison.Ordinal);
        Assert.Contains("[[adres:1]]", masked, StringComparison.Ordinal);
        Assert.Contains("100 adet", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void Dictionary_names_and_titles_are_masked_and_titles_decode_only_locally()
    {
        using var session = Session();

        var masked = session.MaskFreeText(
            "SENTETIK ÖRNEK METAL SANAYİ A.Ş. adina Sentetik Yetkiliadı 50 adet istedi; Örnekadı Sentetikoğlu Ticaret vergi no 1234567890");

        Assert.NotNull(masked);
        Assert.DoesNotContain("Metal", masked, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Yetkiliadı", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("Sentetikoğlu", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("1234567890", masked, StringComparison.Ordinal);
        Assert.Contains("CARI-1", masked, StringComparison.Ordinal);
        Assert.Contains("50 adet", masked, StringComparison.Ordinal);
        Assert.True(session.TryResolveCounterparty("CARI-1", out var first));
        Assert.True(session.TryResolveCounterparty("CARI-2", out var second));
        Assert.Equal(new[] { SyntheticLegalParty, SyntheticSoleProprietor }.Order(), new[] { first, second }.Order());
        Assert.False(session.TryResolveCounterparty("CARI-99", out _));
    }

    [Fact]
    public void The_same_value_gets_the_same_token_and_restore_puts_raw_values_back_on_the_server()
    {
        using var session = Session();

        var masked = session.MaskFreeText("sentetik@example.invalid ve yine sentetik@example.invalid")!;
        var restored = session.Restore(masked + " [[eposta:9]]");

        Assert.Equal("[[eposta:1]] ve yine [[eposta:1]]", masked);
        Assert.Equal("sentetik@example.invalid ve yine sentetik@example.invalid [[eposta:9]]", restored.Text);
        Assert.Equal(1, restored.UnknownTokenCount);
    }

    [Fact]
    public void Restore_json_keeps_the_document_valid()
    {
        using var session = Session();
        var token = session.MaskFreeText("Sayın \"Örnekoğlu\"")!;

        var json = session.RestoreJson("{\"note\":\"" + token.Replace("\"", "\\\"", StringComparison.Ordinal) + "\",\"n\":3}", out var unknown);

        Assert.Equal(0, unknown);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(3, document.RootElement.GetProperty("n").GetInt32());
    }

    [Fact]
    public void A_closed_free_text_switch_refuses_free_text()
    {
        using var session = Session(AiEgressContentTypeV1.FreeText);

        Assert.Null(session.MaskFreeText("SENTETIK 10 adet"));
    }

    [Theory]
    [InlineData(AiEgressContentTypeV1.Amount)]
    [InlineData(AiEgressContentTypeV1.Quantity)]
    [InlineData(AiEgressContentTypeV1.Product)]
    [InlineData(AiEgressContentTypeV1.Unit)]
    [InlineData(AiEgressContentTypeV1.Date)]
    [InlineData(AiEgressContentTypeV1.Ratio)]
    [InlineData(AiEgressContentTypeV1.Margin)]
    [InlineData(AiEgressContentTypeV1.ContractPrice)]
    [InlineData(AiEgressContentTypeV1.Balance)]
    [InlineData(AiEgressContentTypeV1.FreeText)]
    public void A_closed_text_type_keeps_every_text_in_and_the_gate_check_refuses_it(AiEgressContentTypeV1 closed)
    {
        using var session = Session(closed);

        Assert.Null(session.MaskFreeText("SENTETIK toplam 12.500, marj 0,25, 40 adet"));
        Assert.Null(session.MaskValue("SENTETIK-URUN-7"));
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect("SENTETIK 40 adet").Findings);
    }

    [Fact]
    public void A_closed_image_type_does_not_stop_text()
    {
        using var session = Session(AiEgressContentTypeV1.Image);

        Assert.Equal("SENTETIK 40 adet", session.MaskFreeText("SENTETIK 40 adet"));
    }

    [Theory]
    [InlineData("tel05000000000 ara")]
    [InlineData("05000000000den ara")]
    [InlineData("0500 000 00 00 ara")]
    [InlineData("0500	000	00	00 ara")]
    [InlineData("0500  000 00 00 ara")]
    [InlineData("0500–000–00–00 ara")]
    [InlineData("500 000 00 00 ara")]
    [InlineData("5.000.000.000 numara")]
    [InlineData("kimlik 10.000.000.146")]
    [InlineData("TCKN10000000146")]
    [InlineData("0​5​0​0 000 00 00")]
    public void Contact_and_identity_numbers_are_masked_in_common_written_forms(string text)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.DoesNotMatch(@"[0-9]{3}", System.Text.RegularExpressions.Regex.Replace(masked, @"\[\[[a-z-]+:[0-9]+\]\]", string.Empty));
    }

    [Theory]
    [InlineData("TR00  0000 0000 0000 0000 0000 00 hesap")]
    [InlineData("TR00 0000 0000 0000 0000 0000 00 hesap")]
    [InlineData("IBANTR000000000000000000000000 hesap")]
    [InlineData("tr00 0000 0000 0000 0000 0000 00 hesap")]
    public void Iban_is_masked_in_common_written_forms(string text)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.DoesNotContain("0000", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_product_code_with_letters_and_digits_is_not_taken_for_an_iban()
    {
        using var session = Session();

        Assert.Equal("KU40 kutu profil 40x40x2 10 adet", session.MaskFreeText("KU40 kutu profil 40x40x2 10 adet"));
    }

    [Theory]
    [InlineData("12.01.2027 2.000 adet")]
    [InlineData("1 250 000 TL")]
    [InlineData("2026-12-31 teslim 40 adet")]
    public void Dates_and_amounts_next_to_each_other_still_go_as_they_are(string text)
    {
        using var session = Session();

        Assert.Equal(text, session.MaskFreeText(text));
    }

    [Theory]
    [InlineData("0 500 000 00 00")]
    [InlineData("tel 0500-000-00-00")]
    [InlineData("500.000.00.00")]
    [InlineData("10000000146")]
    [InlineData("444 00 00")]
    [InlineData("hesap 1234567890123")]
    public void The_gate_check_is_never_looser_than_the_legacy_digit_screen(string text)
    {
        Assert.Contains(AiOutboundTextFindingV1.DigitSequence, AiOutboundTextScreenV1.Screen(text).Findings);
        using var session = Session();

        Assert.False(session.Inspect(text).IsClean);
        var masked = session.MaskFreeText(text);
        Assert.True(masked is null || session.Inspect(masked).IsClean);
    }

    [Theory]
    [InlineData("AHMET ÖRNEKOĞLU siparisi")]
    [InlineData("ahmet örnekoğlu siparisi")]
    [InlineData("siparisi Ahmet verdi")]
    [InlineData("SAYIN ÖRNEKOĞLU")]
    [InlineData("örnekoğlu hanım aradı")]
    [InlineData("Ah\u200Bmet Örnekoğlu")]
    public void Person_name_shapes_are_masked_in_any_letter_case(string text)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.Contains("[[kisi:", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_decomposed_dictionary_name_is_still_found()
    {
        using var session = Session();
        var decomposed = "Sentetik Yetkiliadı".Normalize(System.Text.NormalizationForm.FormD);

        Assert.DoesNotContain("Yetkiliad", session.MaskFreeText(decomposed + " aradi")!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sentetik Mh. Örnek Cd. 5")]
    [InlineData("SENTETİK MAHALLESİ ÖRNEK CADDESİ")]
    [InlineData("Örnek Sokağı 5")]
    [InlineData("Örnek Sok 5")]
    [InlineData("Örnek Sk 5")]
    public void Address_markers_are_found_in_abbreviated_and_upper_case_forms(string line)
    {
        using var session = Session();

        var masked = session.MaskFreeText("Teslim:\n" + line + "\n10 adet")!;

        Assert.Contains("[[adres:1]]", masked, StringComparison.Ordinal);
        Assert.Contains("10 adet", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void Title_suffixes_are_stripped_repeatedly_so_the_short_name_is_coded_too()
    {
        var aliases = AiTurkishTextV1.TitleAliases("Sentetik Örnek Metal San. ve Tic. Ltd. Şti.");

        Assert.Contains("sentetik ornek metal", aliases);
    }

    [Fact]
    public void Restore_json_keeps_turkish_letters_unescaped()
    {
        using var session = Session();
        var token = session.MaskFreeText("Sayın Örnekoğlu")!;

        var json = session.RestoreJson("{\"n\":\"" + token + "\"}", out _);

        Assert.Contains("Örnekoğlu", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.250.000,00")]
    [InlineData("1,250,000.00")]
    [InlineData("250000")]
    [InlineData("12.01.2027")]
    [InlineData("2027-01-12")]
    public void Amount_and_date_shapes_are_not_contact_numbers(string run)
    {
        Assert.Null(AiPersonalDataPatternsV1.ClassifyNumberRun(run));
    }

    [Theory]
    [InlineData("05000000000", AiPersonalDataKindV1.Phone)]
    [InlineData("10000000146", AiPersonalDataKindV1.NationalId)]
    [InlineData("444 00 00", AiPersonalDataKindV1.UnclassifiedNumber)]
    [InlineData("1234567890", AiPersonalDataKindV1.Phone)]
    [InlineData("1.234.567.890", AiPersonalDataKindV1.Phone)]
    public void Long_number_runs_that_are_not_amounts_are_masked(string run, AiPersonalDataKindV1 expected)
    {
        Assert.Equal(expected, AiPersonalDataPatternsV1.ClassifyNumberRun(run));
    }

    [Fact]
    public void The_residual_check_finds_a_raw_value_the_session_masked_elsewhere()
    {
        using var session = Session();
        session.MaskFreeText("Sentetik Yetkiliadı aradi");

        var inspection = session.Inspect("{\"q\":\"sentetik yetkiliadi\"}");

        Assert.False(inspection.IsClean);
        Assert.Contains(AiPersonalDataKindV1.PersonName, inspection.Findings);
    }

    [Fact]
    public void The_session_is_never_rendered_and_is_cleared_on_dispose()
    {
        var session = Session();
        session.MaskFreeText("sentetik@example.invalid");

        Assert.Equal(nameof(AiPersonalDataMaskingSessionV1), session.ToString());
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Restore("[[eposta:1]]"));
    }

    [Fact]
    public void Switches_are_open_by_default_and_a_closed_type_stays_closed()
    {
        var open = AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY");
        var closed = new AiEgressContentSwitchesV1([AiEgressContentTypeV1.Margin], "SENTETIK-POLICY");

        Assert.All(Enum.GetValues<AiEgressContentTypeV1>(), type => Assert.True(open.IsOpen(type)));
        Assert.False(closed.IsOpen(AiEgressContentTypeV1.Margin));
        Assert.True(closed.IsOpen(AiEgressContentTypeV1.Amount));
        Assert.Throws<ArgumentException>(() => new AiEgressContentSwitchesV1([(AiEgressContentTypeV1)99], "SENTETIK-POLICY"));
    }

    [Fact]
    public void The_policy_carries_open_switches_unless_given_closed_ones()
    {
        var policy = new AiExternalEgressPolicyV1(true, [], false, "SENTETIK-POLICY");

        Assert.True(policy.ContentSwitches.IsOpen(AiEgressContentTypeV1.ContractPrice));
    }
}
