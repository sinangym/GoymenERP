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
  (Sinan, 6 Aralık 2026).

## Depoya girmeyenler

Gerçek veri (doldurulmuş şablonlar, gerçek cari/stok/finans dökümleri), kişi–rol
eşlemesi ve S-7 limit/eşik değerleri bu depoya **girmez**. Depo herkese açıktır.

## Yükleme biçimi: CSV

Sistem açılış dosyalarını yalnız CSV olarak okur: UTF-8, virgül ayraçlı (RFC 4180). Cari açılış
ekranı yalnız `.csv` dosyası kabul eder. xlsx dosyaları hazırlık ve kontrol içindir; xlsx olarak
yüklenmez.

- **Cari:** yüklemeden önce yalnız ilk sayfa (`counterparties`) CSV'ye dönüştürülür.
- **Stok, finans, limit:** her sekme ayrı CSV'ye dönüştürülür. Hazırlık kolonları (kahverengi
  başlık) ve `Kontrol` sütunu dönüştürmede kullanılmaz (`--hazirlik-haric`).
- Türkçe Excel'in "Farklı kaydet → CSV" çıktısı `;` ayraçlı olur; sistem bu dosyayı reddeder.

```
cd docs/operations/veri/acilis_sablonlari/uretici
python3 xlsx_to_csv.py <dolu_cari.xlsx> counterparties <cari.csv>
python3 xlsx_to_csv.py <dolu_stok.xlsx> Sayim <sayim.csv> --hazirlik-haric
```

Araç UTF-8 (BOM'suz), virgül ayraçlı CSV yazar; yalnız dolu satırları yazar, tarihleri
YYYY-MM-DD, ondalıkları noktalı yazar. Yazılacak kolonda formül varsa durur.

## Hazırlık biçimindeki alanlar

Bazı alanlar backend'de henüz yoktur; bu yüzden ilgili dosyalar veya kolonlar hazırlık
biçimindedir ve sistem kolonu sayılmaz:

- Stok açılışında **adet**, **sahip cari**, **dış depo** ve **ERP ürün kartı** kolonu.
- **Kredi limiti** dosya türü (YOL-D76). CSV'si `Limitler` sekmesinin 7 kolonudur, `Kontrol`
  alınmaz. `creditLimit = 0` limit tanımsız demektir: satır reddedilmez, uyarıyla atlanır ve kayıt
  yazılmaz; gerçek 0 limit desteklenmez. Limiti tanımsız müşteride açık riskli sevk "limit tanımlı
  değil" (`CreditLimitNotSet`) üzerinden istisna onayına gider (FNS-D30; Sinan, 6 Aralık 2026).
  Aynı `partyCode` iki satırda olursa reddedilir; para birimi Ayarlar'da tanımlı olmalıdır;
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
