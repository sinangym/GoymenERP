# SENTETIK açılış veri seti (deneme ve prova için)

Bu dosyalardaki bütün firmalar, kimlikler, bakiyeler ve stoklar **uydurmadır**. Her firma adı "SENTETIK" ile başlar. VKN, TCKN ve IBAN numaraları 9 ile başlar; kontrol haneleri geçerlidir. Gerçek kullanıma geçerken bu veriler silinir ve gerçek dökümler girilir.

| Dosya | İçerik | Kontrol sonucu |
|---|---|---|
| `SENTETIK_Acilis_cari_GDC.xlsx` | 31 firma, 33 satır: 18 müşteri, 7 tedarikçi, hem müşteri hem tedarikçi 3 firma (ikişer satır, aynı VKN), 1 gerçek kişi (TCKN), 1 yurt dışı (DE). Hepsinde fatura adresi, telefon ve e-posta var. | Hata 0; 6 bilgi notu (aynı VKN tek cariye bağlanır, beklenen) |
| `SENTETIK_Acilis_cari_HATALI_test.xlsx` | Kontrolü denemek için bilerek hatalı 8 satır. | 8 hatanın 8'i yakalandı |
| `SENTETIK_Acilis_finans_GDC.xlsx` | Ayrıntısı aşağıda. | Hata 0 |
| `SENTETIK_Acilis_kredi_limiti_GDC.xlsx` | 23 müşteri: 5 vadeli müşteride limit, 1 yurt dışı müşteride EUR limit, kalanı 0 (peşinler dahil). | Hata 0 |
| `SENTETIK_Acilis_stok_sayim_maliyet_GDC.xlsx` | Ayrıntısı aşağıda. | Hata 0 |

**Finans dosyası:**
- 47 açık alacak satırı: TRY, USD ve EUR faturalar; kısmi ödenmiş olanlar ve 2 müşteri avansı dahil.
- 16 açık borç satırı: 1 tedarikçi avansı dahil.
- 8 çek/senet: 5 alınan, 3 verilen.
- 5 banka/kasa hesabı ve bakiyeleri: 2 SENTETIK banka (TRY, USD, EUR hesaplarıyla) ve 1 kasa.
- 2 kredi.

**Stok dosyası:**
- 45 etiket, 22 S-2 kartı, 5 iç lokasyon.
- 2 dış depo satırı (ekstreyle) ve 1 emanet satırı (müşteri malı).
- Uzun ürünlerde kg = kg/m × boy × adet; bu satırlar teorik kg olarak işaretli.
- Bir Mikro kodu birden çok karta düşüyor (KIM-D90).
- 38 lokasyon × Mikro kodu maliyet satırı.

**Dosyalar arası tutarlılık (denetlendi, sorun yok):**
- Alacakların müşterisi müşteri carisi, borçların tedarikçisi tedarikçi carisi.
- Çek/senet ve emanet sahibi cari dosyasında var.
- Bakiye hesap kodları banka/kasa hesap listesinde var.
- Her müşterinin bir limit satırı var.
- Her sayım satırının (lokasyon + Mikro kodu) bir maliyeti var.

**Açılış tarihi:** Denemede 2026-11-30 kullanıldı. Provada provanın kesim tarihi yazılacak.
