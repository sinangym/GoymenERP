# SENTETIK açılış veri seti (deneme ve prova için)

Bu dosyalardaki bütün firmalar, kimlikler, bakiyeler ve stoklar **uydurmadır**. Her firma adı "SENTETIK" ile başlar. VKN, TCKN ve IBAN numaraları 9 ile başlar; kontrol haneleri geçerlidir (sistem geçerli kontrol hanesi ister). 9 ile başlayan aralık ayrılmış bir test aralığı değildir; gerçek bir mükellefle rakam çakışması olasılığı düşük ama sıfır değildir, adlar SENTETIK olduğu için bağlantı kurulamaz. IBAN banka kodları 99001/99002 hiçbir bankaya ait değildir. Telefonlar `+90 000 000 00 NN` biçimindedir ve gerçek bir hatla çakışmaz; e-postalar `.invalid` alan adındadır. Gerçek kullanıma geçerken bu veriler silinir ve gerçek dökümler girilir (Sinan, 6 Aralık 2026; karar kaydı bekliyor).

**Bugün yüklenebilenler (CSV'ye dönüştürülerek):** cari (`counterparties`), stok `Sayim`, finans `Acik_Alacak`, `Acik_Borc` ve `Cek_Senet` (şablon v2), kredi limiti `Limitler`. Banka/kasa ve kredi sekmeleri, stok `Maliyet` ve `Dis_Depo` bugün yüklenmez; Kontrol sonuçları şablon kurallarına göredir.

| Dosya | İçerik | Kontrol sonucu |
|---|---|---|
| `SENTETIK_Acilis_cari_GDC.xlsx` | 30 firma, 33 satır: 18 müşteri, 7 tedarikçi, hem müşteri hem tedarikçi 3 firma (ikişer satır, aynı VKN), 1 gerçek kişi (TCKN), 1 yurt dışı (DE). Hepsinde fatura adresi, telefon ve e-posta var. | Hata 0; 6 turuncu satır (aynı VKN tek cariye bağlanır; sonraki 3 satırda ayrıca adres teslimat olur, telefon/e-posta alınmaz) |
| `SENTETIK_Acilis_cari_HATALI_test.xlsx` | Kontrolü denemek için bilerek hatalı 8 satır. | 8 satırın 8'i kırmızı (hata ile birlikte uyarı taşıyan satır da kırmızı) |
| `SENTETIK_Acilis_finans_GDC.xlsx` | Ayrıntısı aşağıda. `Acik_Alacak`, `Acik_Borc` ve `Cek_Senet` bugün yüklenebilir; öteki sekmeler hazırlık içindir. | Hata 0; `Cek_Senet`'te 2 turuncu satır (karşılıksız çek ve protestolu senedin vadesi açılış tarihinden önce; sistem de yalnız uyarır); `Acik_Alacak`'ta 1 turuncu satır (kısmen ödenmiş protestolu senet: ilk tutarla bağlama sistemde henüz yok) |
| `SENTETIK_Acilis_kredi_limiti_GDC.xlsx` | Bugün yüklenebilir (`Limitler`). 23 müşteri: 6 vadeli müşteride TL limit, 1 yurt dışı müşteride EUR limit, kalan 16 müşteride 0 = limit tanımsız (peşinler dahil; kayıt yazılmaz). | Hata 0; 16 turuncu bilgi (0 = limit tanımsız, kayıt yazılmaz) |
| `SENTETIK_Acilis_stok_sayim_maliyet_GDC.xlsx` | Ayrıntısı aşağıda. | Sayim, Dis_Depo ve Maliyet'te hata 0 |
| `SENTETIK_S-3_mikro_hesap_esleme_GDC.xlsx` | Uydurma hesap planı (Tekdüzen ana hesaplar + SENTETIK alt hesaplar), fatura/SMM eşleme satırları, 20 gider kalemi × 7 bölüm 7/A tablosu, leasing ve diğer hesaplar. | Hata 0; 1 uyarı (satışta tevkifat karşı hesabı karar bekliyor) |

**Finans dosyası:**
- 49 açık alacak satırı: TRY, USD ve EUR faturalar; kısmi ödenmiş olanlar, 2 müşteri avansı ve 2 `KarsiliksizEvrak` kalemi dahil. Dövizli satırlarda SENTETIK fatura kuru ve TL karşılığı (kalan × kur, kuruşa yarım yukarı; YOL-D103, YOL-D105, FNS-D164) yazılıdır.
- 16 açık borç satırı: 1 tedarikçi avansı dahil.
- 11 çek/senet (şablon v2): 8 alınan (2 portföyde, 1 bankada, 1 ciro edilmiş, 1 karşılıksız, 1 USD, 1 senet, 1 protestolu senet) ve 3 verilen (2 çek, 1 senet). Karşılıksız çekin ve protestolu senedin alacağı `Acik_Alacak`'ta `KarsiliksizEvrak` kalemidir (YOL-D115): belge no evrakın seri no'su, tutar evrak tutarı; protestolu senedin müşterisi açılıştan önce bir kısmını ödemiştir (açık tutar < ilk tutar, SINAN-CEVAP 7657376509 md.1). Bu satır Kontrol'de bilerek turuncu uyarı verir: ilk tutarla bağlama sistemde henüz yoktur, bugünkü sistem `opening_instrument_mismatch` verir ve evrakı bağlamaz. Banka hesabı kolonlarına `Banka_Kasa_Hesaplari` kısa kodları yazıldı (YOL-D118, SINAN-CEVAP 7657376509); sistemde kod alanı gelene kadar eşleşme hesap adıyla olduğundan, provada SENTETIK banka hesapları bu kodlar ad olarak verilerek tanımlanır.
- 5 banka/kasa hesabı ve bakiyeleri: 2 SENTETIK banka (TRY, USD, EUR hesaplarıyla) ve 1 kasa.
- 2 kredi.

**Stok dosyası:**
- `Sayim` (bugün yüklenebilir biçimde, stok açılış biçimi v2): 43 etiket; 42'si şirket malı (22 S-2 kartı, 5 iç lokasyon), 1'i emanet satırı (müşteri malı, `ownerPartyCode` = müşterinin Mikro cari kodu). Hepsinde kg ve `weightBasis` dolu; ERP ürün kodları uydurmadır (`URN-SNT-0001` …). CSV'si sözleşmenin 13 kolonudur. Her kartın kendi Mikro kodu vardır (22 kart, 22 kod).
- `Dis_Depo` (hazırlık, bugün yüklenmez): 2 dış depo satırı (EXT- lokasyon, ekstreyle). Sistem dış depo lokasyonunu henüz reddeder (`location_external`).
- Uzun ürünlerde kg = kg/m × boy × adet; bu satırlarda `weightBasis = Theoretical` ve hesap `note`'tadır; adet `pieceCount`'tadır.
- Bir Mikro kodunun birden çok karta düştüğü durum (KIM-D90) sette yoktur; v2 biçimde her satır kendi `productCode`'unu taşıdığı için yüklenebilir.
- 39 lokasyon × Mikro kodu maliyet satırı.

**Dosyalar arası tutarlılık (denetlendi, sorun yok):**
- Alacakların müşterisi müşteri carisi, borçların tedarikçisi tedarikçi carisi.
- Çek/senet ve emanet sahibi cari dosyasında var.
- Bakiye hesap kodları banka/kasa hesap listesinde var.
- Her müşterinin bir limit satırı var.
- Her sayım ve dış depo satırının (lokasyon + Mikro kodu) bir maliyeti var; emanet stok değerine girmez.

**Açılış tarihi:** Denemede 2026-11-30 kullanıldı. Provada provanın kesim tarihi yazılacak (Sinan, 6 Aralık 2026; karar kaydı bekliyor).
