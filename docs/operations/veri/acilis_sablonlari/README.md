# Açılış şablonları ve SENTETIK deneme veri seti

Bu klasör, ilk kurulum ve açılış verisi toplama için hazırlanan Excel şablonlarını,
kısa doldurma notlarını, bunlarla prova yapmak için uydurulmuş SENTETIK veri setini ve
şablonları yeniden üreten Python betiklerini içerir.

## Amaç

- KAPANIS_PLANI **İP-24** kapsamındaki ilk kurulum hazırlığı.
- **S-1** (kişi–rol ve şirket kurulum formları) ve **S-2** (ürün kartı hazırlığı).
- **YOL-D54** açılış şablonları: cari, stok sayım ve maliyet, finans (açık alacak/borç,
  çek/senet, banka/kasa, krediler) ve müşteri kredi limiti.
- **S-3** Mikro hesap eşleme (FNS-D140, FNS-D141) ve **S-7** onay limitleri / eşik değerleri formu.

| Dosya | İçerik |
|---|---|
| `S-1a_kisi_rol_sablonu_GDC_v1.1.xlsx` | Kişi–rol atama şablonu (boş) |
| `S-1b_sirket_kurulum_formu_v1.xlsx` | Şirket, tesis, lokasyon, iş/masraf merkezi formu |
| `S-2_urun_karti_hazirlik_GDC_v1.xlsx` | Ürün kartı hazırlık şablonu (boş) |
| `Acilis_cari_GDC_sablon_v1.xlsx` | Cari açılış şablonu (boş) |
| `Acilis_stok_sayim_maliyet_GDC_v1.xlsx` | Açılış stok sayımı ve maliyeti (boş) |
| `Acilis_finans_GDC_v1.xlsx` | Finans açılış dosyaları (boş) |
| `Acilis_kredi_limiti_GDC_v1.xlsx` | Müşteri kredi limiti açılış listesi (boş) |
| `S-3_mikro_hesap_esleme_GDC_v1.xlsx` | Mikro hesap planı ve fatura/SMM hesap eşleme şablonu (boş) |
| `S-7_limit_esik_formu_GDC_v1.xlsx` | Onay limitleri ve eşik değerleri formu (yalnız boş form; değerler depoya girmez) |
| `*_nasil_doldurulur.md` | Kısa doldurma notları |
| `SENTETIK_*.xlsx`, `SENTETIK_veri_seti_ozeti.md` | Uydurma deneme verisi ve özeti |
| `uretici/` | Şablonları ve SENTETIK seti üreten betikler |

## Boş şablon ile SENTETIK veri farkı

- **Boş şablonlar** gerçek kullanımda doldurulacak dosyalardır; içlerinde yalnız başlık,
  açıklama, doğrulama ve en fazla bir `SENTETIK` örnek satır vardır.
- **SENTETIK dosyalar** tamamen uydurmadır; yalnız prova ve deneme içindir. Firma adları
  `SENTETIK` ile başlar. E-postalar `.invalid` alan adındadır; telefonlar gerçek bir hatla
  çakışmayan `+90 000 000 00 NN` biçimindedir.
  `SENTETIK_Acilis_cari_HATALI_test.xlsx` doğrulama formüllerini denemek için bilerek
  hatalı satırlar içerir.
- Gerçek kullanıma geçerken SENTETIK veriler silinir ve gerçek dökümler girilir
  (Sinan, 6 Aralık 2026; karar kaydı bekliyor).

## Depoya girmeyenler

Gerçek veri (doldurulmuş şablonlar, gerçek cari/stok/finans dökümleri), kişi–rol
eşlemesi ve S-7 limit/eşik değerleri bu depoya **girmez**. Depo herkese açıktır.

## Yükleme biçimi

Sistem açılış dosyalarını yalnız CSV olarak okur: UTF-8, virgül ayraçlı (RFC 4180); ekranlar yalnız
`.csv` kabul eder. xlsx dosyaları hazırlık ve kontrol içindir; xlsx olarak yüklenmez.

| Dosya / sekme | Bugün yüklenir mi? | Nasıl |
|---|---|---|
| Cari (`counterparties`) | Evet | İlk sayfa CSV'ye dönüştürülür (20 kolon). |
| Stok `Sayim` | Evet, yalnız 1 Mikro kodu = 1 ERP kartı olan satırlar | `--hazirlik-haric` ile CSV'ye dönüştürülür (10 kolon, `InventoryOpeningBatchFormatV1`). `productLegacyCode`, ürün kartına kayıtlı eski kod olmalıdır. Birden çok karta düşen Mikro kodlarının satırları (KIM-D90) açılış biçimine ERP ürün kodu kolonu eklenince yüklenir. |
| Stok `Dis_Depo_Emanet` | Hayır | Hazırlık sekmesi; v1 sistem dış depo (`location_external`) ve emanet (`owner_party_not_supported`) kabul etmez. Alanlar eklenince yüklenir. |
| Stok `Maliyet` | Hayır | Açılış maliyeti sistemde tek tek, onaylı girilir (toplu yol P2-b). |
| Finans `Acik_Alacak`, `Acik_Borc` | Evet | `--hazirlik-haric` ile CSV'ye dönüştürülür (12 kolon, açık kalem açılışı; YOL-D52, YOL-D81). Dövizli satırda `faturaKuru` ve `tlKarsiligi` zorunlu, TL satırda boştur (YOL-D103, YOL-D105). TL karşılığını ERP hesaplar; dosyadaki değer yalnız karşılaştırmadır, tutmazsa uyarı verir (FNS-D164). |
| Finans `Cek_Senet` | Hayır | Çek/senet açılış dosya türü yapılıyor (P2-f). Sekme hazırlık içindir. |
| Finans `Banka_Kasa_Hesaplari`, `Kasa_Banka_Bakiye`, `Krediler` | Hayır | Banka/kasa hesabı, bakiye ve kredi tek tek, onaylı girilir. `Banka_Kasa_Hesaplari` hiç CSV'ye çevrilmez: hesaplar sistemde tek tek tanımlanır. Cari açılış bakiyesi tek tutar olarak girilmez; cari açılışı yalnız açık kalemlerledir. |
| Kredi limiti `Limitler` | Evet | `--hazirlik-haric` ile CSV'ye dönüştürülür (7 kolon; YOL-D76). `creditLimit = 0` limit tanımsız demektir. |

- Türkçe Excel'in "Farklı kaydet → CSV" çıktısı `;` ayraçlı olur; sistem bu dosyayı reddeder.
- Stok `Sayim` sekmesinde bugün sistemin reddettiği satırları Kontrol kırmızı gösterir: dolu
  `baseQuantity` (`base_unit_not_supported`), dolu `ownerPartyCode` (`owner_party_not_supported`),
  `EXT-` dış depo lokasyonu (`location_external`), boş veya sıfır `quantityKg` (`quantity_invalid`).
  Adet yalnız hazırlık kolonudur.
- Sistem sayım satırının ürününü yalnız `productLegacyCode` ile bulur; bir eski kod tek bir karta
  kayıtlıdır (ürün içe aktarımı aynı eski kodu ikinci karta vermez). `erpUrunKarti` hazırlık kolonu
  olduğu için CSV'ye yazılmaz. Bu yüzden aynı Mikro kodu sekmede farklı ERP kartlarıyla geçiyorsa
  (KIM-D90) Kontrol bu satırların hepsini kırmızı gösterir: bugün sistem ayıramaz, ya
  `product_unknown` ile reddedilir ya da iki ölçünün stoğu aynı karta yazılır. Bu satırlar açılış
  biçimine ERP ürün kodu kolonu eklenince yüklenir.

```
cd docs/operations/veri/acilis_sablonlari/uretici
python3 xlsx_to_csv.py <dolu_cari.xlsx> counterparties <cari.csv>
python3 xlsx_to_csv.py <dolu_stok.xlsx> Sayim <sayim.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_finans.xlsx> Acik_Alacak <alacak.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_finans.xlsx> Acik_Borc <borc.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_limit.xlsx> Limitler <limit.csv> --hazirlik-haric
```

Araç UTF-8 (BOM'suz), virgül ayraçlı CSV yazar; yalnız dolu satırları yazar, tarihleri
YYYY-MM-DD, ondalıkları noktalı yazar. Yazılacak kolonda formül varsa durur. `counterparties`,
`Sayim`, `Acik_Alacak`, `Acik_Borc` ve `Limitler` için başlığı sözleşmeyle (sıra dahil) birebir doğrular; uymazsa exit 1 verir.
`Dis_Depo_Emanet` ve `Banka_Kasa_Hesaplari` sekmelerini çevirmez (exit 1).

## Hazırlık biçimindeki alanlar

Bazı alanlar backend'de henüz yoktur; bu yüzden ilgili dosyalar veya kolonlar hazırlık
biçimindedir ve sistem kolonu sayılmaz:

- Stok açılışında **adet** ve **ERP ürün kartı** kolonu; **dış depo** ve **emanet** stoğu
  (`Dis_Depo_Emanet` sekmesi).
- **Finans** `Cek_Senet` sekmesi (çek/senet açılış dosya türü, P2-f) ile banka/kasa bakiyesi ve kredi
  sekmeleri (tek tek, onaylı girilir).
- **Kredi limiti** dosyası (`Limitler`, YOL-D76) yüklenir; şablonun işaretlediği kurallar: `creditLimit = 0`
  limit tanımsız demektir (turuncu bilgi; kayıt yazılmaz, gerçek 0 limit desteklenmez); limiti tanımsız
  müşteride açık riskli sevk "limit tanımlı değil" (`CreditLimitNotSet`) üzerinden istisna onayına gider
  (FNS-D30). Aynı `partyCode` iki satırda kırmızıdır; para birimi Ayarlar'da tanımlı olmalıdır;
  `belirleyen` en çok 128, `gerekce` en çok 500 karakter; ondalık ayıracı noktadır.
- **Ürün grupları/aileleri**, **GTİP** ve **sefer birimi**.

## Üreticileri çalıştırma

Gerekenler: `python3` ve `openpyxl`. Komutlar betik klasörü içinden çağrılır (`common.py` aynı klasörden içe aktarılır):

```
cd docs/operations/veri/acilis_sablonlari/uretici
python3 gen_s1a.py ../S-1a_kisi_rol_sablonu_GDC_v1.1.xlsx ../../../../delivery/ROL_YETKI_TASLAGI_v1.csv
python3 gen_s1b.py ../S-1b_sirket_kurulum_formu_v1.xlsx ../../../../../src/backend/GoymenERP.Api/Seed/organization-seed.json
python3 gen_s2.py ../S-2_urun_karti_hazirlik_GDC_v1.xlsx ../../kgm_baslangic_tablosu_v1.csv
python3 gen_cari.py ../Acilis_cari_GDC_sablon_v1.xlsx
python3 gen_acilis.py .. ../../../../../src/backend/GoymenERP.Api/Seed/organization-seed.json
python3 gen_limit.py ../Acilis_kredi_limiti_GDC_v1.xlsx
python3 gen_s3.py ..
python3 gen_s7.py ../S-7_limit_esik_formu_GDC_v1.xlsx
python3 gen_sentetik.py ..
```

- `gen_s2.py` girdi olarak `docs/operations/veri/kgm_baslangic_tablosu_v1.csv` okur.
- `gen_s1b.py` ve `gen_acilis.py` girdi olarak
  `src/backend/GoymenERP.Api/Seed/organization-seed.json` okur.
- `gen_s3.py` boş S-3 şablonunu ve `SENTETIK_S-3_mikro_hesap_esleme_GDC.xlsx` dosyasını yazar.
- `gen_s7.py` yalnız boş S-7 formunu yazar; değer sütunu boştur.
- `gen_sentetik.py` boş şablonları (ve S-2 dosyasını) okuyup diğer `SENTETIK_*.xlsx` dosyalarını
  aynı klasöre yazar; önce diğer üreticiler çalıştırılmalıdır.
- `xlsx_to_csv.py` doldurulmuş bir xlsx sayfasını yükleme CSV'sine dönüştürür (yukarıda).
