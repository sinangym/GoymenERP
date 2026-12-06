# Açılış şablonları ve SENTETIK deneme veri seti

Bu klasör, ilk kurulum ve açılış verisi toplama için hazırlanan Excel şablonlarını,
kısa doldurma notlarını, bunlarla prova yapmak için uydurulmuş SENTETIK veri setini ve
şablonları yeniden üreten Python betiklerini içerir.

## Amaç

- KAPANIS_PLANI **İP-24** kapsamındaki ilk kurulum hazırlığı.
- **S-1** (kişi–rol ve şirket kurulum formları) ve **S-2** (ürün kartı hazırlığı).
- **YOL-D54** açılış şablonları: cari, stok sayım ve maliyet, finans (açık alacak/borç,
  çek/senet, banka/kasa, krediler) ve müşteri kredi limiti.

| Dosya | İçerik |
|---|---|
| `S-1a_kisi_rol_sablonu_GDC_v1.1.xlsx` | Kişi–rol atama şablonu (boş) |
| `S-1b_sirket_kurulum_formu_v1.xlsx` | Şirket, tesis, lokasyon, iş/masraf merkezi formu |
| `S-2_urun_karti_hazirlik_GDC_v1.xlsx` | Ürün kartı hazırlık şablonu (boş) |
| `Acilis_cari_GDC_sablon_v1.xlsx` | Cari açılış şablonu (boş) |
| `Acilis_stok_sayim_maliyet_GDC_v1.xlsx` | Açılış stok sayımı ve maliyeti (boş) |
| `Acilis_finans_GDC_v1.xlsx` | Finans açılış dosyaları (boş) |
| `Acilis_kredi_limiti_GDC_v1.xlsx` | Müşteri kredi limiti açılış listesi (boş) |
| `*_nasil_doldurulur.md` | Kısa doldurma notları |
| `SENTETIK_*.xlsx`, `SENTETIK_veri_seti_ozeti.md` | Uydurma deneme verisi ve özeti |
| `uretici/` | Şablonları ve SENTETIK seti üreten betikler |

## Boş şablon ile SENTETIK veri farkı

- **Boş şablonlar** gerçek kullanımda doldurulacak dosyalardır; içlerinde yalnız başlık,
  açıklama, doğrulama ve en fazla bir `SENTETIK` örnek satır vardır.
- **SENTETIK dosyalar** tamamen uydurmadır; yalnız prova ve deneme içindir. Firma adları
  `SENTETIK` ile başlar, telefon/e-posta `.invalid` alan adlarındadır.
  `SENTETIK_Acilis_cari_HATALI_test.xlsx` doğrulama formüllerini denemek için bilerek
  hatalı satırlar içerir.
- Gerçek kullanıma geçerken SENTETIK veriler silinir ve gerçek dökümler girilir
  (Sinan, 6 Aralık 2026).

## Depoya girmeyenler

Gerçek veri (doldurulmuş şablonlar, gerçek cari/stok/finans dökümleri) ve kişi–rol
eşlemesi bu depoya **girmez**. Depo herkese açıktır.

## Hazırlık biçimindeki alanlar

Bazı alanlar backend'de henüz yoktur; bu yüzden ilgili dosyalar veya kolonlar hazırlık
biçimindedir ve sistem kolonu sayılmaz:

- Stok açılışında **adet**, **sahip cari**, **dış depo** ve **ERP ürün kartı** kolonu.
- **Kredi limiti** dosya türü (YOL-D76).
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
python3 gen_sentetik.py ..
```

- `gen_s2.py` girdi olarak `docs/operations/veri/kgm_baslangic_tablosu_v1.csv` okur.
- `gen_s1b.py` ve `gen_acilis.py` girdi olarak
  `src/backend/GoymenERP.Api/Seed/organization-seed.json` okur.
- `gen_sentetik.py` boş şablonları (ve S-2 dosyasını) okuyup `SENTETIK_*.xlsx` dosyalarını
  aynı klasöre yazar; önce diğer üreticiler çalıştırılmalıdır.
