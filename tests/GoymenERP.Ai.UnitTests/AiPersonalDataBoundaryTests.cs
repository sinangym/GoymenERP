using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Ai.UnitTests;

// AI-D78 (SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP S1/S10/S11/S12): personal data is masked inside the company,
// counterparty titles become CARI-n, amounts/quantities/dates go as they are unless a switch is closed (then the recognizable ones are masked), and the residual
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

    [Theory]
    [InlineData("SENTETIK 40 adet", AiEgressContentTypeV1.Unit)]
    [InlineData("SENTETIK Tel 0532 123 45 67", AiEgressContentTypeV1.Unit)]
    public void A_token_issued_by_an_earlier_call_never_splits_a_number_in_a_later_call(string first, AiEgressContentTypeV1 closed)
    {
        using var session = Session(closed);
        var issued = session.MaskFreeText(first);
        Assert.NotNull(issued);
        var token = Assert.Single(System.Text.RegularExpressions.Regex.Matches(issued, @"\[\[[a-z-]+:[0-9]+\]\]")).Value;

        foreach (var written in new[]
                 {
                     "5321" + token + "234567", "5321 " + token + " 234567", "53212" + token + "34567 TL",
                     "5321, " + token + " 234567", "53,21 " + token + " 23,45 " + token + " 67", "5321" + token + "234.567",
                     "5321" + token + "234-567", "053" + token + "2.123.456,7",
                 })
        {
            var text = "SENTETIK " + written;
            var masked = session.MaskFreeText(text);
            if (masked is null) continue;
            var digits = new string(masked.Replace(token, " ", StringComparison.Ordinal).Where(char.IsAsciiDigit).ToArray());
            Assert.DoesNotContain("3212345", digits, StringComparison.Ordinal);
            Assert.True(session.Inspect(masked).IsClean);
        }
    }

    [Theory]
    [InlineData("SENTETIK 40 adet 1.250,00 TL", "40", "1.250,00")]
    [InlineData("SENTETIK 100 adet 25.000 TL", "100", "25.000")]
    [InlineData("SENTETIK 500 kg 1.250.000 TL", "500", "1.250.000")]
    [InlineData("SENTETIK 1.250 adet, 2.500 adet", "1.250", "2.500")]
    [InlineData("SENTETIK 3 palet 2.400 kg 15.01.2027", "2.400", "15.01.2027")]
    [InlineData("SENTETIK 1 adet 1.250,00 TL", "1", "1.250,00")]
    [InlineData("Sevk 15.01.2027 100 adet 16.01.2027 200 adet", "100", "200")]
    public void With_the_unit_closed_an_order_line_goes_with_only_the_unit_masked_also_when_written_back(
        string text, string first, string second)
    {
        using var session = Session(AiEgressContentTypeV1.Unit);

        var masked = session.MaskFreeText(text);
        Assert.NotNull(masked);
        Assert.Contains(first, masked, StringComparison.Ordinal);
        Assert.Contains(second, masked, StringComparison.Ordinal);
        Assert.True(session.Inspect(masked).IsClean);

        // The model writes the masked line back in a later call of the same session: it still goes.
        var again = session.MaskFreeText(masked);
        Assert.Equal(masked, again);
        Assert.True(session.Inspect(again!).IsClean);
    }

    [Theory]
    [InlineData("Miktar 1.250 adet 2.500 adet")]
    [InlineData("Sayım 1.250 adet, 2.500 adet, 3.750 adet")]
    [InlineData("Sarf: 1.250 kg, 2.500 kg, 3.750 kg")]
    [InlineData("Paletler 1.200 kg 1.150 kg")]
    [InlineData("Sevk 24 palet, 12.480 kg")]
    [InlineData("Sevkiyat 16.01.2027 08.30 çıkış, 24 palet, 12.480 kg")]
    [InlineData("Siparişte 3 kalem var: 1.250 adet, 2.500 adet, 3.750 adet")]
    public void With_the_unit_closed_a_text_with_a_unit_between_quantities_is_never_refused(string text)
    {
        foreach (var closed in new[] { new[] { AiEgressContentTypeV1.Unit }, new[] { AiEgressContentTypeV1.Unit, AiEgressContentTypeV1.Amount } })
        {
            using var session = Session(closed);
            var masked = session.MaskFreeText(text);
            Assert.NotNull(masked);
            Assert.True(session.Inspect(masked).IsClean);
            Assert.NotNull(session.MaskFreeText(masked));
        }
    }

    [Fact]
    public void Plain_quantities_around_a_written_back_unit_are_masked_not_refused()
    {
        using var session = Session(AiEgressContentTypeV1.Unit);

        var masked = session.MaskFreeText("SENTETIK 1250 adet 2500 adet");
        Assert.NotNull(masked);
        Assert.Contains("1250", masked, StringComparison.Ordinal);
        // Written back, two plain groups around the unit read like one split number: masked (conscious loss), never refused.
        var again = session.MaskFreeText(masked);
        Assert.NotNull(again);
        Assert.DoesNotContain("1250", again, StringComparison.Ordinal);
        Assert.True(session.Inspect(again).IsClean);
    }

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
        Assert.DoesNotContain("Örnekoğlu", token, StringComparison.Ordinal);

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

    // P2-a answer (option B): a closed type is masked where it is recognizable, the rest of the text still leaves.
    [Theory]
    [InlineData(AiEgressContentTypeV1.Amount, "SENTETIK siparis 1.250,00 TL olsun", "1.250,00 TL")]
    [InlineData(AiEgressContentTypeV1.Amount, "SENTETIK toplam 900 yazilsin", "900")]
    [InlineData(AiEgressContentTypeV1.Balance, "SENTETIK bakiye: 4.000 kaldi", "4.000")]
    [InlineData(AiEgressContentTypeV1.ContractPrice, "SENTETIK sozlesme fiyati 75 olarak", "75")]
    [InlineData(AiEgressContentTypeV1.Ratio, "SENTETIK %18 uygulanir", "%18")]
    [InlineData(AiEgressContentTypeV1.Ratio, "SENTETIK iskonto 5 verilsin", "5")]
    [InlineData(AiEgressContentTypeV1.Margin, "SENTETIK marj 0,25 hedef", "0,25")]
    [InlineData(AiEgressContentTypeV1.Quantity, "SENTETIK 40 adet gelsin", "40")]
    [InlineData(AiEgressContentTypeV1.Unit, "SENTETIK 40 koli gelsin", "koli")]
    [InlineData(AiEgressContentTypeV1.Product, "SENTETIK AB120 kodlu parca", "AB120")]
    [InlineData(AiEgressContentTypeV1.Date, "SENTETIK 12.03.2027 gunu", "12.03.2027")]
    [InlineData(AiEgressContentTypeV1.Date, "SENTETIK 5 Mart teslim", "5 Mart")]
    public void A_closed_type_is_masked_where_it_is_recognized(AiEgressContentTypeV1 closed, string text, string value)
    {
        using var session = Session(closed);

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.DoesNotContain(value, masked, StringComparison.Ordinal);
        Assert.Contains("[[kapali-deger:", masked, StringComparison.Ordinal);
        Assert.StartsWith("SENTETIK", masked, StringComparison.Ordinal);
        Assert.Empty(session.Inspect(masked).Findings);
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect(text).Findings);
        Assert.Equal(text, session.Restore(masked).Text);
    }

    [Theory]
    [InlineData("SENTETIK 5 Mart 1250 adet", "SENTETIK [[kapali-deger:1]] 1250 adet")]
    [InlineData("SENTETIK 28 subat 125 koli", "SENTETIK [[kapali-deger:1]] 125 koli")]
    [InlineData("SENTETIK 5 Mart 2100 adet", "SENTETIK [[kapali-deger:1]] 2100 adet")]
    [InlineData("SENTETIK 5 Mart 40 adet", "SENTETIK [[kapali-deger:1]] 40 adet")]
    [InlineData("SENTETIK 1 Ocak 2000 TL", "SENTETIK [[kapali-deger:1]] 2000 TL")]
    [InlineData("SENTETIK 1 Ocak 1999 adet", "SENTETIK [[kapali-deger:1]] 1999 adet")]
    [InlineData("SENTETIK 3 Nisan 2027 40 adet", "SENTETIK [[kapali-deger:1]] 40 adet")]
    [InlineData("SENTETIK 12 aralik 26, 900 adet", "SENTETIK [[kapali-deger:1]], 900 adet")]
    public void A_count_after_a_closed_month_name_date_is_not_taken_as_its_year(string text, string expected)
    {
        using var session = Session(AiEgressContentTypeV1.Date);

        var masked = session.MaskFreeText(text);

        // The whole output: a real year stays inside the date token, a count or an amount stays outside it.
        Assert.Equal(expected, masked);
        Assert.Equal(expected, session.MaskFreeText(expected));
        Assert.Equal(text, session.Restore(expected).Text);
    }

    [Theory]
    [InlineData("SENTETIK 5 Mart 1250 adet")]
    [InlineData("SENTETIK 5 Mart 2100 adet")]
    [InlineData("SENTETIK 1 Ocak 2000 TL")]
    [InlineData("SENTETIK 3 Nisan 2027 40 adet")]
    [InlineData("SENTETIK 12 aralik 26, 900 adet")]
    public void A_month_name_date_and_the_count_after_it_go_unchanged_while_the_date_is_open(string text)
    {
        using var session = Session();

        Assert.Equal(text, session.MaskFreeText(text));
    }

    [Theory]
    [InlineData(AiEgressContentTypeV1.Amount, "SENTETIK siparisi yarin hazirla")]
    [InlineData(AiEgressContentTypeV1.Balance, "SENTETIK musteriyi aradik")]
    [InlineData(AiEgressContentTypeV1.ContractPrice, "SENTETIK teklif hazirlansin")]
    [InlineData(AiEgressContentTypeV1.Ratio, "SENTETIK siparis 3 kalem")]
    [InlineData(AiEgressContentTypeV1.Margin, "SENTETIK siparis 3 kalem")]
    [InlineData(AiEgressContentTypeV1.Quantity, "SENTETIK siparis acilsin")]
    [InlineData(AiEgressContentTypeV1.Unit, "SENTETIK siparis acilsin")]
    [InlineData(AiEgressContentTypeV1.Product, "SENTETIK parca istendi")]
    [InlineData(AiEgressContentTypeV1.Date, "SENTETIK en kisa zamanda")]
    public void An_unrecognized_text_still_leaves_while_a_type_is_closed(AiEgressContentTypeV1 closed, string text)
    {
        using var session = Session(closed);

        Assert.Equal(text, session.MaskFreeText(text));
        Assert.Empty(session.Inspect(text).Findings);
        Assert.Equal("SENTETIK-DEGER", session.MaskValue("SENTETIK-DEGER"));
    }

    [Fact]
    public void Personal_data_is_still_masked_while_a_content_type_is_closed()
    {
        using var session = Session(AiEgressContentTypeV1.Amount);

        var masked = session.MaskFreeText("SENTETIK 0500 000 00 00 ara, toplam 900");

        Assert.NotNull(masked);
        Assert.Contains("[[telefon:", masked, StringComparison.Ordinal);
        Assert.Contains("[[kapali-deger:", masked, StringComparison.Ordinal);
        Assert.Empty(session.Inspect(masked).Findings);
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

    public static TheoryData<string> GeneratedDigitRuns()
    {
        // Synthetic digit runs cut into groups that are neither thousands formatting nor dates,
        // joined by every separator the legacy screen knew. Each one is a legacy finding.
        int[][] groupings =
        [
            [3, 7], [4, 6], [1, 3, 7], [2, 3, 7], [3, 5, 2], [6, 5], [7, 4], [3, 3, 2, 2], [3, 4], [2, 2, 3], [5, 2], [4, 3],
            [1, 2, 4], [3, 2, 2], [2, 5], [3, 4, 4], [2, 3, 2, 2, 2], [1, 3, 3, 2, 2],
        ];
        var data = new TheoryData<string>();
        foreach (var grouping in groupings)
        {
            foreach (var separator in new[] { " ", "-", "/", " - " })
            {
                // Two families: later groups led by a zero, and groups with no leading zero at all (mixed digits).
                var zeroLed = grouping.Select((size, index) => (index == 0 ? "5" : "0") + new string('0', size - 1));
                var mixed = grouping.Select((size, index) =>
                    string.Concat(Enumerable.Range(0, size).Select(position => (char)('1' + (index + position) % 9))));
                foreach (var run in new[] { string.Join(separator, zeroLed), string.Join(separator, mixed) })
                {
                    // Calendar dates are a conscious exception (AI-D78: dates go out).
                    if (System.Text.RegularExpressions.Regex.IsMatch(run, @"\A[0-9]{1,2}[./-][0-9]{1,2}[./-][0-9]{2,4}\z")) continue;
                    data.Add(run);
                }
            }
        }

        return data;
    }

    // Review round on option B: written and signed currency forms, the type word on either side, fixed order,
    // structural identifiers, door/flat markers and mixed digit groups.
    [Theory]
    [InlineData("SENTETIK TL 1.250,00 odenecek", "1.250,00")]
    [InlineData("SENTETIK USD 500 gonderildi", "500")]
    [InlineData("SENTETIK 1.250 lira oldu", "1.250")]
    [InlineData("SENTETIK 500 dolar oldu", "500")]
    [InlineData("SENTETIK 300 euro oldu", "300")]
    [InlineData("SENTETIK 200 avro oldu", "200")]
    [InlineData("SENTETIK 50 sterlin oldu", "50")]
    [InlineData("SENTETIK 1.000 Türk lirası oldu", "1.000")]
    [InlineData("SENTETIK 1.250.-TL oldu", "1.250")]
    [InlineData("SENTETIK 5 bin TL oldu", "5 bin")]
    [InlineData("SENTETIK 1.250 tutarında fatura", "1.250")]
    [InlineData("SENTETIK 1.250 liralık fatura", "1.250")]
    [InlineData("SENTETIK 500 TL'lik fatura", "500")]
    [InlineData("SENTETIK 300 dolarlık fatura", "300")]
    [InlineData("SENTETIK 100 YTL eski fiyat", "100")]
    [InlineData("SENTETIK 200 euroya alındı", "200")]
    [InlineData("SENTETIK 300'lük tutar", "300")]
    [InlineData("SENTETIK 1.250'lik tutar", "1.250")]
    [InlineData("SENTETIK 1.250 YTL", "1.250")]
    [InlineData("SENTETIK 40 liranın yarısı", "40")]
    [InlineData("SENTETIK 40 lirada kaldı", "40")]
    [InlineData("SENTETIK 40 liralar", "40")]
    [InlineData("SENTETIK 40 liraları", "40")]
    [InlineData("SENTETIK 40 liralarla", "40")]
    [InlineData("SENTETIK 40 lirayla", "40")]
    [InlineData("SENTETIK 40 doların", "40")]
    [InlineData("SENTETIK 40 dolarla", "40")]
    [InlineData("SENTETIK 40 euroluk", "40")]
    [InlineData("SENTETIK 40 euronun", "40")]
    [InlineData("SENTETIK 40 avroluk", "40")]
    [InlineData("SENTETIK 40 sterlinlik", "40")]
    [InlineData("SENTETIK 2 bin 500 TL", "2 bin")]
    [InlineData("SENTETIK 10K TL", "10")]
    [InlineData("SENTETIK 40 lirasını ödedi", "40")]
    [InlineData("SENTETIK 40 lirasına aldı", "40")]
    [InlineData("SENTETIK 40 lirasından fazla", "40")]
    [InlineData("SENTETIK 40 liralığı geldi", "40")]
    [InlineData("SENTETIK 40 dolarlığa aldı", "40")]
    [InlineData("SENTETIK 40 liradır", "40")]
    [InlineData("SENTETIK 40 liraydı", "40")]
    [InlineData("SENTETIK 40 dolardı", "40")]
    [InlineData("SENTETIK 40 eurodur", "40")]
    [InlineData("SENTETIK 40 TLydi", "40")]
    [InlineData("SENTETIK 40 liraymış", "40")]
    [InlineData("SENTETIK 40 liralığına", "40")]
    [InlineData("SENTETIK 40 liralıktı", "40")]
    [InlineData("SENTETIK 40 liram kaldı", "40")]
    [InlineData("SENTETIK 40 liramız kaldı", "40")]
    [InlineData("SENTETIK 40 liranız kaldı", "40")]
    [InlineData("SENTETIK 40 Türk Lirasıdır", "40")]
    [InlineData("SENTETIK 40 TLyse tamam", "40")]
    [InlineData("SENTETIK 40 TLken aldık", "40")]
    [InlineData("SENTETIK 40 TLcik kaldı", "40")]
    [InlineData("SENTETIK 500  TL oldu", "500")]
    public void A_closed_amount_is_masked_in_its_written_and_signed_forms(string text, string value)
    {
        using var session = Session(AiEgressContentTypeV1.Amount);

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.DoesNotContain(value, masked, StringComparison.Ordinal);
        Assert.Empty(session.Inspect(masked).Findings);
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect(text).Findings);
    }

    [Theory]
    [InlineData("SENTETIK lirada bir artış var")]
    [InlineData("SENTETIK dolarda kur yükseldi")]
    [InlineData("SENTETIK 3 ayda biter")]
    [InlineData("SENTETIK 5 ya da 6 kalem")]
    [InlineData("SENTETIK kalem 40\n\nTL cinsinden")]
    public void A_currency_word_without_a_number_or_a_number_without_a_currency_still_goes(string text)
    {
        using var session = Session(AiEgressContentTypeV1.Amount);

        Assert.Equal(text, session.MaskFreeText(text));
    }

    [Fact]
    public void Json_escapes_of_an_emoji_or_a_line_break_are_not_taken_for_a_product_code()
    {
        using var session = Session(AiEgressContentTypeV1.Product);

        Assert.Empty(session.Inspect("{\"question\":\"SENTETIK \\ud83d\\ude00 siparis\\n5 adet\\t\\u0027x\"}").Findings);
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect("{\"question\":\"SENTETIK AB120\\n\"}").Findings);
    }

    [Theory]
    [InlineData("SENTETIK 7 bin 3 kalem")]
    [InlineData("SENTETIK 12.500 40")]
    public void A_count_beside_an_amount_still_goes_while_amount_is_closed(string text)
    {
        using var session = Session(AiEgressContentTypeV1.Amount);

        Assert.Equal(text, session.MaskFreeText(text));
    }

    [Theory]
    [InlineData("SENTETIK 12.01.2027 5 adet")]
    [InlineData("Teslim 15.01.2027 100 adet")]
    [InlineData("Sevk 15.01.2027 120 koli")]
    [InlineData("12.01.2027 15 adet eksik geldi")]
    [InlineData("Sevkiyat 2027-01-15 50 palet")]
    [InlineData("15.01.2027 1250 TL ödeme")]
    [InlineData("KUTU-40, 1.250,50 TL")]
    [InlineData("Miktarlar 1.250 2.500 3.750 adet")]
    [InlineData("Fiyatlar 12.50 13.40 14.30 USD")]
    [InlineData("12,50 13,40 14,30 TL")]
    [InlineData("Miktar 1.250 2.500 adet")]
    [InlineData("Ağırlık 12,5 13,4 14,3 kg")]
    [InlineData("Yükleme 15.01.2027 08:30")]
    [InlineData("2027-01-15 08:30 yükleme")]
    [InlineData("Yükleme 15.01.2027 08.30")]
    [InlineData("15.01.2027 12500 adet")]
    [InlineData("Ödeme 15.01.2027 12.500,00 TL")]
    [InlineData("Fatura tarihi 15.01.2027 1.250.000,00 TL")]
    [InlineData("12.01.2027 2.000.000 TL kredi")]
    [InlineData("15.01.2027 1.250.000 adet")]
    [InlineData("Vadeler 15.01.2027 15.02.2027")]
    [InlineData("Taksitler 15.01.2027 15.02.2027 15.03.2027")]
    [InlineData("2027-01-01 2027-12-31 dönemi")]
    [InlineData("15.01.2027 1.250 2.500 adet")]
    [InlineData("08:30, 1.250 adet")]
    [InlineData("15.01.2027 saat 08:30")]
    [InlineData("Saat 08:30 ile 17:30 arası")]
    [InlineData("%18 KDV ile 1.250 TL")]
    [InlineData("Oran 1:2")]
    [InlineData("Sipariş #1234 için 40 adet")]
    [InlineData("15.01.2027 08:30 yükleme 1.250 adet")]
    [InlineData("Fiyat 12,50 TL + %18 KDV")]
    [InlineData("Teslim 15.01.2027 08:30, 1.250 adet")]
    [InlineData("1.250 + 2.500 = 3.750 adet")]
    [InlineData("15.01.2027 08:30 100 adet")]
    [InlineData("Sevk 15.01.2027 08:30 24 palet")]
    [InlineData("2027-01-15 08:30, 3 palet")]
    [InlineData("15.01.2027 08:30, 1.250 adet")]
    [InlineData("15.01.2027 08:30 08:31")]
    [InlineData("Saat 14:00'te 3 palet")]
    [InlineData("Oran 1:2:3")]
    [InlineData("Toplam=1.250,00 TL")]
    [InlineData("Fiyatlar: 12,50; 13,40; 14,30 TL")]
    [InlineData("₺1.250 ₺2.400 ₺3.150")]
    [InlineData("Fiyat $12,50 ve $13,40")]
    [InlineData("1.250 TL [KDV dahil] 40 adet")]
    [InlineData("Toplam 1.250.000 €")]
    [InlineData("Bütçe 2.500.000 ₺")]
    [InlineData("Ödeme 1.250.000,00 $")]
    [InlineData("Bakiye 1.250.000,00 £")]
    [InlineData("Toplam 1.250.000€")]
    [InlineData("1.250.000 °C")]
    [InlineData("Fiyat 12,50 € 13,40 €")]
    [InlineData("Fiyat 1.250 € - 2.500 €")]
    [InlineData("1.250 ₺ + 2.500 ₺")]
    [InlineData("Tutar 1.250.000,00 (KDV dahil)")]
    [InlineData("Tutar 2.500.000 - KDV dahil")]
    [InlineData("Toplam: ₺1.250.000,00 (KDV dahil)")]
    [InlineData("Toplam: 1.250.000!")]
    [InlineData("Marj 1.250.000 % değil")]
    [InlineData("Tutar \"1.250.000\"")]
    [InlineData("Teslim 15.01.27 100 adet")]
    [InlineData("SENTETIK 1.250,00 3 kalem")]
    [InlineData("SENTETIK 7 bin 3 kalem")]
    [InlineData("SENTETIK 12.500 40")]
    public void A_short_count_next_to_a_date_or_an_amount_is_not_a_number(string text)
    {
        using var session = Session();

        Assert.Equal(text, session.MaskFreeText(text));
        Assert.Empty(session.Inspect(text).Findings);
    }

    [Fact]
    public void A_type_word_after_the_number_is_recognized_and_a_longer_word_is_not()
    {
        using var session = Session(AiEgressContentTypeV1.Margin);

        Assert.DoesNotContain("12", session.MaskFreeText("SENTETIK 12 marj hedef"), StringComparison.Ordinal);
        Assert.Equal("SENTETIK kargo 5 gunde gelir", session.MaskFreeText("SENTETIK kargo 5 gunde gelir"));
    }

    [Fact]
    public void Product_and_unit_closed_still_let_a_plain_question_go()
    {
        using var session = Session(AiEgressContentTypeV1.Product, AiEgressContentTypeV1.Unit);

        Assert.Equal("SENTETIK stok durumu nedir", session.MaskFreeText("SENTETIK stok durumu nedir"));
        Assert.Empty(session.Inspect("SENTETIK stok durumu nedir").Findings);
        Assert.DoesNotContain("AB120", session.MaskFreeText("SENTETIK urun: AB120 lazim"), StringComparison.Ordinal);
    }

    [Fact]
    public void Declared_structural_terms_are_not_taken_for_closed_values_but_personal_data_still_counts()
    {
        const string content = "{\"question\":\"SENTETIK\",\"tools\":[{\"toolId\":\"decisions.lookup.v1\",\"version\":\"v1\",\"fields\":[\"set\",\"kg\"]}]}";
        using var session = Session(AiEgressContentTypeV1.Product, AiEgressContentTypeV1.Unit);

        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect(content).Findings);
        session.DeclareStructuralTerms(["decisions.lookup.v1", "v1", "set", "kg"]);
        Assert.Empty(session.Inspect(content).Findings);
        Assert.Empty(session.Inspect("decisions.lookup.v1").Findings);
        Assert.Contains(AiPersonalDataKindV1.Phone, session.Inspect(content + " 0500 000 00 00").Findings);
        // In running text a declared term is still content.
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect("SENTETIK 40 kg gelsin").Findings);
    }

    [Fact]
    public void A_numeric_structural_term_never_hides_a_value()
    {
        using var session = Session(AiEgressContentTypeV1.Amount);
        session.DeclareStructuralTerms(["1", "900"]);

        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect("{\"question\":\"SENTETIK 900 TL\",\"version\":\"1\"}").Findings);
        // A declared term never hides a value from masking, whatever the order of the calls.
        Assert.DoesNotContain("900", session.MaskFreeText("SENTETIK 900 TL"), StringComparison.Ordinal);
        Assert.Contains(AiPersonalDataKindV1.ClosedContentValue, session.Inspect("SENTETIK toplam 900").Findings);
        Assert.DoesNotContain("900", session.MaskFreeText("SENTETIK toplam 900"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AiEgressContentTypeV1.Product, "SENTETIK urun 5 gelsin", "5")]
    [InlineData(AiEgressContentTypeV1.Unit, "SENTETIK birim 40 olsun", "40")]
    public void A_number_next_to_the_product_or_unit_word_is_masked(AiEgressContentTypeV1 closed, string text, string value)
    {
        using var session = Session(closed);

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.DoesNotContain(" " + value + " ", masked, StringComparison.Ordinal);
        Assert.Empty(session.Inspect(masked).Findings);
    }

    [Fact]
    public void A_plain_word_after_the_product_word_still_goes()
    {
        using var session = Session(AiEgressContentTypeV1.Product);

        Assert.Equal("SENTETIK urun vida lazim", session.MaskFreeText("SENTETIK urun vida lazim"));
    }

    [Fact]
    public void Quantity_and_unit_closed_together_mask_both_whatever_the_order()
    {
        using var forward = Session(AiEgressContentTypeV1.Quantity, AiEgressContentTypeV1.Unit);
        using var backward = Session(AiEgressContentTypeV1.Unit, AiEgressContentTypeV1.Quantity);

        foreach (var session in new[] { forward, backward })
        {
            var masked = session.MaskFreeText("SENTETIK 40 adet gelsin");
            Assert.NotNull(masked);
            Assert.DoesNotContain("40", masked, StringComparison.Ordinal);
            Assert.DoesNotContain("adet", masked, StringComparison.Ordinal);
            Assert.Empty(session.Inspect(masked).Findings);
        }
    }

    [Theory]
    [InlineData("Teslim 15.01.2027 12500 adet", "12500")]
    [InlineData("Miktar 1.250 2.500 adet", "2.500")]
    public void A_masked_unit_still_counts_as_the_unit_after_a_list(string text, string number)
    {
        using var session = Session(AiEgressContentTypeV1.Unit);

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.Contains(number, masked, StringComparison.Ordinal);
        Assert.DoesNotContain("adet", masked, StringComparison.Ordinal);
        Assert.Empty(session.Inspect(masked).Findings);
    }

    [Fact]
    public void A_masked_closed_value_seen_again_is_not_reported_as_a_name()
    {
        using var session = Session(AiEgressContentTypeV1.Amount);

        Assert.NotNull(session.MaskFreeText("SENTETIK toplam 900"));
        Assert.DoesNotContain(AiPersonalDataKindV1.PersonName, session.Inspect("SENTETIK 900 adet").Findings);
    }

    [Theory]
    [InlineData("Ankara Yolu No: 45 D: 3")]
    [InlineData("Ornek Koyu no:12")]
    [InlineData("Ankara Yolu No 45 Bursa")]
    [InlineData("Ankara Yolu, No 45 Bursa")]
    [InlineData("Bursa Asfaltı No 45")]
    [InlineData("Ankara Yolu,No 45")]
    [InlineData("Ankara Caddesi Kapı No 12")]
    public void Door_and_flat_markers_are_still_an_address(string text)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.Contains("[[adres:", masked, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sipariş No: 4512")]
    [InlineData("fatura no: 77")]
    [InlineData("Sipariş No 45")]
    [InlineData("Depo kapı no 3'ten yükleme")]
    [InlineData("Rampa/kapı no 4 sevk")]
    [InlineData("Çelik kapı no 12 model 40 adet")]
    public void A_document_number_marker_is_not_an_address(string text)
    {
        using var session = Session();

        Assert.DoesNotContain("[[adres:", session.MaskFreeText(text) ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("532 123 45.67")]
    [InlineData("212 444 55.66")]
    [InlineData("Hesap 12.345.678 901")]
    [InlineData("123 45.678 901")]
    [InlineData("532 1.234 567")]
    [InlineData("12.345 67 89")]
    [InlineData("45.67.8901 234")]
    [InlineData("123 45.67")]
    [InlineData("31.12.2026 5321 234")]
    [InlineData("532 12.34.567")]
    [InlineData("0 532 12.34.567")]
    [InlineData("Tel: 0 532 12.34.567")]
    [InlineData("90 532 12.34.567")]
    [InlineData("05.32.1234 567")]
    [InlineData("53 21.23.4567")]
    [InlineData("532 12/34/567")]
    [InlineData("1 23.45.6789")]
    [InlineData("12.12.2026 532 12.34.567")]
    [InlineData("123 4.567")]
    [InlineData("123 4.567,89")]
    [InlineData("12.12.2026 532 123")]
    [InlineData("532 123 12.12.2026")]
    [InlineData("12-12-2026 532 123")]
    [InlineData("532 12-34-567")]
    [InlineData("5321 23.45.67")]
    [InlineData("12345 67.89.01")]
    [InlineData("1234 56.78.901")]
    [InlineData("53 21 23.45.67")]
    [InlineData("123 45.67.8901")]
    [InlineData("12.01.2027 12 345")]
    [InlineData("555 12.34")]
    [InlineData("555 1.234")]
    [InlineData("532.123 456.789")]
    [InlineData("53.212.345 67.89")]
    [InlineData("12.12.202 5321 234")]
    [InlineData("532,12 34,56")]
    [InlineData("53.21 23.45.67")]
    [InlineData("5.321 234.567")]
    [InlineData("Tel 532.123 45.67")]
    [InlineData("31.12.2026 5.321 234.567")]
    [InlineData("5.3.2123 4567")]
    [InlineData("05.3.2123 4567")]
    [InlineData("2.12.5551 234")]
    [InlineData("12.3.4567 8901")]
    [InlineData("10.11.12 3456")]
    [InlineData("05.03.21 2345")]
    [InlineData("2.1.2456 7890")]
    [InlineData("555 1.11.2233")]
    [InlineData("5321 15.01.27")]
    [InlineData("Tel 5321 15.01.27")]
    [InlineData("532 11.5.0127")]
    [InlineData("53 2115-01-27")]
    [InlineData("532,12 345,67")]
    [InlineData("53,21 23,45 67,89")]
    [InlineData("5,32 12,34 56,78")]
    [InlineData("212,45 678,90")]
    [InlineData("555,11 122,33")]
    [InlineData("5.321,23 4.567,89")]
    [InlineData("0,53 212.345,67")]
    [InlineData("5.3.21 23.4567")]
    [InlineData("9.05.32 123.4567")]
    [InlineData("532 123, 45 67")]
    [InlineData("532, 123 45 67")]
    [InlineData("532 12, 34 567")]
    [InlineData("53, 2.123.456")]
    [InlineData("15.01.2027 05.32 12.34 56.78")]
    [InlineData("15.01.2027 08.30 12.34 56.78")]
    [InlineData("05.32 12.34 56.78 15.01.2027")]
    [InlineData("Vardiya 08.30 17.30")]
    [InlineData("16.01.27 1250 adet")]
    [InlineData("Miktarlar 1.250 2.500 3.750")]
    [InlineData("Fiyatlar 1.250,00 2.400,00 3.150,00")]
    [InlineData("Tutarlar 1.250,00 2.400,00 TL")]
    [InlineData("Sipariş 4512 → 1.250 adet")]
    [InlineData("Fiyat 12.500 → 13.750")]
    [InlineData("Stok 1.250 < 2.500")]
    [InlineData("Fırın 180° 1.250 adet")]
    [InlineData("₺1.250.000 ₺2.400.000")]
    [InlineData("Sipariş [4512] 1.250 adet")]
    [InlineData("Toplam 1.250.000, 40 adet")]
    [InlineData("15.01.2027 08:30 → 16.01.2027 17:00")]
    [InlineData("12,50 € * 2 = 25,00 €")]
    [InlineData("Ölçü 120*80*60 cm")]
    [InlineData("2*1.250,00=2.500,00 TL")]
    [InlineData("15.01.2027 08:30:00")]
    [InlineData("15.01.2027 08:30-17:30 arası")]
    [InlineData("1.250 + 2.500 = 3.750")]
    [InlineData("Ölçü 1200*800*150 mm")]
    [InlineData("Siparişler 4512; 4513; 4514")]
    [InlineData("08:30 17:30 arası")]
    [InlineData("1250, 2500, 3750 adet")]
    [InlineData("Vade 15.01.2027-20.01.2027")]
    [InlineData("05,32 123,45 678,90 TL")]
    [InlineData("0.532.123 456,78 90,00 adet")]
    [InlineData("15.01.2027 05,32 123,45 TL")]
    public void Plain_groups_mixed_with_formatted_ones_are_a_number(string run)
    {
        using var session = Session();

        Assert.False(session.Inspect("SENTETIK " + run).IsClean);
        var masked = session.MaskFreeText("SENTETIK " + run);
        Assert.NotNull(masked);
        Assert.Empty(session.Inspect(masked).Findings);
    }

    [Fact]
    public void A_word_starting_with_sn_is_not_an_honorific()
    {
        using var session = Session();

        Assert.Equal("SENTETIK snow test", session.MaskFreeText("SENTETIK snow test"));
    }

    [Fact]
    public void Digits_outside_the_basic_plane_count_as_digits()
    {
        var zero = char.ConvertFromUtf32(0x1E950);
        var five = char.ConvertFromUtf32(0x1E955);
        var run = zero + five + string.Concat(Enumerable.Repeat(zero, 9));
        using var session = Session();

        Assert.False(session.Inspect("SENTETIK " + run).IsClean);
    }

    [Fact]
    public void Restore_json_walks_objects_inside_arrays_and_objects()
    {
        using var session = Session();
        var masked = session.MaskFreeText("Sayın Örnekoğlu");
        Assert.NotNull(masked);

        var json = "{\"items\":[{\"name\":\"" + masked + "\",\"n\":null,\"q\":[1,{\"x\":\"" + masked + "\"}]}],\"o\":{\"k\":true}}";
        var restored = System.Text.Json.Nodes.JsonNode.Parse(session.RestoreJson(json, out var unknown))!;

        Assert.Equal(0, unknown);
        Assert.Equal("Sayın Örnekoğlu", restored["items"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("Sayın Örnekoğlu", restored["items"]![0]!["q"]![1]!["x"]!.GetValue<string>());
        Assert.True(restored["o"]!["k"]!.GetValue<bool>());
    }

    [Theory]
    [MemberData(nameof(GeneratedDigitRuns))]
    public void The_gate_is_never_looser_than_the_legacy_digit_screen_outside_amounts_and_dates(string run)
    {
        var text = "SENTETIK " + run + " sonu";
        Assert.Contains(AiOutboundTextFindingV1.DigitSequence, AiOutboundTextScreenV1.Screen(text).Findings);
        using var session = Session();

        Assert.False(session.Inspect(text).IsClean);
        var masked = session.MaskFreeText(text);
        Assert.NotNull(masked);
        Assert.DoesNotContain(AiOutboundTextFindingV1.DigitSequence,
            AiOutboundTextScreenV1.Screen(System.Text.RegularExpressions.Regex.Replace(masked, @"\[\[[a-z-]+:[0-9]+\]\]", " ")).Findings);
    }

    [Theory]
    [InlineData("12.01.2027 2.000 adet")]
    [InlineData("1.250.000,00 TL")]
    public void The_conscious_exceptions_are_formatted_amounts_and_dates(string text)
    {
        using var session = Session();

        Assert.Equal(text, session.MaskFreeText(text));
    }

    [Theory]
    [InlineData("0500,000,00,00")]
    [InlineData("0500_000_00_00")]
    [InlineData("0500\u00B7000\u00B700\u00B700")]
    [InlineData("\u0660\u0665\u0660\u0660\u0660\u0660\u0660\u0660\u0660\u0660\u0660")]
    [InlineData("0\u034F5\u034F0\u034F0 000 00 00")]
    [InlineData("0\uFE0F500 000 00 00")]
    public void Unusual_separators_digits_and_marks_do_not_hide_a_number(string run)
    {
        using var session = Session();

        var masked = session.MaskFreeText("SENTETIK " + run);

        Assert.NotNull(masked);
        Assert.DoesNotMatch(@"[0-9]{3}", System.Text.RegularExpressions.Regex.Replace(masked, @"\[\[[a-z-]+:[0-9]+\]\]", string.Empty));
    }

    [Theory]
    [InlineData("AHMET ÖRNEKOĞLU siparisi")]
    [InlineData("ahmet örnekoğlu siparisi")]
    [InlineData("siparisi Ahmet verdi")]
    [InlineData("SAYIN ÖRNEKOĞLU")]
    [InlineData("örnekoğlu hanım aradı")]
    [InlineData("Ah\u200Bmet Örnekoğlu")]
    [InlineData("Ahmetle görüştük")]
    [InlineData("Sn Örnekoğlu")]
    [InlineData("Sayın Dr. Örnekoğlu")]
    [InlineData("Sayın \"Örnekoğlu\"")]
    public void Person_name_shapes_are_masked_in_any_letter_case(string text)
    {
        using var session = Session();

        var masked = session.MaskFreeText(text);

        Assert.NotNull(masked);
        Assert.Contains("[[kisi:", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_given_name_takes_the_surname_with_it()
    {
        using var session = Session();

        var masked = session.MaskFreeText("Mehmet Ali Örnekoğlu aradı")!;

        Assert.DoesNotContain("Örnekoğlu", masked, StringComparison.Ordinal);
        Assert.Contains("aradı", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hyphenated_surname_and_an_honorific_never_nest_tokens()
    {
        using var session = Session();

        var masked = session.MaskFreeText("Mehmet-Örnekoğlu ve Mehmet Ali Örnekoğlu Bey aradı")!;

        Assert.DoesNotContain("Örnekoğlu", masked, StringComparison.Ordinal);
        Assert.Equal(0, session.Restore(masked).UnknownTokenCount);
        Assert.DoesNotMatch(@"\[\[[a-z-]+:[0-9]+\]\]", session.Restore(masked).Text);
    }

    [Fact]
    public void A_dictionary_name_with_a_turkish_ending_is_still_masked()
    {
        using var session = Session();

        Assert.DoesNotContain("Yetkiliad", session.MaskFreeText("Sentetik Yetkiliadıyla konuştuk")!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_number_line_is_not_taken_for_an_address()
    {
        using var session = Session();

        Assert.Equal("Sipariş No: SO-77", session.MaskFreeText("Sipariş No: SO-77"));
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
