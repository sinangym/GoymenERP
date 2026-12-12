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
| Stok `Sayim` | Evet (stok açılış biçimi v2) | `--hazirlik-haric` ile CSV'ye dönüştürülür (13 kolon). `productCode` ERP ürün kodudur (KIM-D90); `mikroStockCode` maliyet ve kg mutabakatı anahtarıdır, karta çözülmez. Emanet/fason stok sahip cari koduyla aynı sekmede ayrı satırdır (YOL-D82). |
| Stok `Dis_Depo` | Hayır | Hazırlık sekmesi; sistem dış depo lokasyonunu henüz kabul etmez (`location_external`). Dış depo açılışı eklenince yüklenir. |
| Stok `Maliyet` | Hayır | Açılış maliyeti sistemde tek tek, onaylı girilir (toplu yol P2-b). |
| Finans `Acik_Alacak`, `Acik_Borc` | Evet | `--hazirlik-haric` ile CSV'ye dönüştürülür (12 kolon, açık kalem açılışı; YOL-D52, YOL-D81). Dövizli satırda `faturaKuru` ve `tlKarsiligi` zorunlu, TL satırda boştur (YOL-D103, YOL-D105). TL karşılığını ERP hesaplar; dosyadaki değer yalnız karşılaştırmadır, tutmazsa uyarı verir (FNS-D164). `KarsiliksizEvrak` kalem türü yalnız `Acik_Alacak`'tadır (`Acik_Borc`'ta sistem reddeder: `item_kind_not_in_template`): belge no çek/senet seri no, `dueOn` karşılıksız/protesto günüdür ve zorunludur (YOL-D115). |
| Finans `Cek_Senet` | Evet (şablon v2, P2-f2) | `--hazirlik-haric` ile CSV'ye dönüştürülür (20 kolon, `FinanceInstrumentOpeningBatchFormatV1`). Alınan (müşteri) ve verilen (kendi) çek/senetler aynı sekmededir. Portföydeki ve bankadaki müşteri çeki/senedi ile verilen çek/senet cari bakiyeyi Mikro ile aynı bırakır (açılış kaydı yazılıp çekle kapanır; YOL-D107, YOL-D110). Ciro edilmiş evrak yalnız takip ve risk içindir; karşılıksız/protestolu evrakın alacağı `Acik_Alacak`'ta kalır (YOL-D111, YOL-D112, YOL-D115). Banka hesabı kolonlarına (`collectionBankAccountCode`, `ownBankAccountCode`) hesabın sistemdeki kısa kodu yazılır (YOL-D118, SINAN-CEVAP 7657376509); kod alanı sisteme eklenene kadar hesabın sistemdeki adı yazılır. Hesap önce tanımlanıp onaylanmış olmalıdır. Açılış bakiyeleri ekranında Finans önizler ve gönderir, başka bir yetkili onaylar; yanlış yüklenen evrakı yükleyen dışında bir yetkili ters kaydeder (YOL-D117). Karşılıksız/protestolu evrakın alacağı `Acik_Alacak`'a `KarsiliksizEvrak` kalem türüyle yazılır (aşağıdaki yükleme sırası notu). |
| Finans `Banka_Kasa_Hesaplari`, `Kasa_Banka_Bakiye`, `Krediler` | Hayır | Banka/kasa hesabı, bakiye ve kredi tek tek, onaylı girilir. `Banka_Kasa_Hesaplari` hiç CSV'ye çevrilmez: hesaplar sistemde tek tek tanımlanır. Cari açılış bakiyesi tek tutar olarak girilmez; cari açılışı yalnız açık kalemlerledir. |
| Kredi limiti `Limitler` | Evet | `--hazirlik-haric` ile CSV'ye dönüştürülür (7 kolon; YOL-D76). `creditLimit = 0` limit tanımsız demektir. |

- Türkçe Excel'in "Farklı kaydet → CSV" çıktısı `;` ayraçlı olur; sistem bu dosyayı reddeder.
- Stok `Sayim` sekmesinde sistemin reddettiği satırları Kontrol kırmızı gösterir: `EXT-` dış depo
  lokasyonu (`location_external`), boş veya sıfır `quantityKg`, sıfır `pieceCount`, `weightBasis =
  Theoretical` olup boş `note`, 500 karakteri aşan ya da satır sonu içeren `note`. ERP'de bulunmayan `productCode` ile
  bulunamayan, belirsiz ya da pasif sahip cari ve müşteri/tedarikçi rolü olmayan sahip (`owner_party_unknown`, `owner_party_ambiguous`,
  `owner_party_inactive`, `owner_party_role_missing`) yüklemede reddedilir;
  Kontrol bunları göremez.
- Finans `Cek_Senet` sekmesinde Kontrol sistemin satır kurallarını gösterir: durum yönle ve türle uyumlu olmalı
  (verilende yalnız `Issued`; `Bounced` yalnız çekte, `Protested` yalnız senette); alınanda `drawer` ve alınan çekte
  `bankName` zorunlu; `collectionBankAccountCode` yalnız `AtBank`, `endorseePartyCode` yalnız `Endorsed`,
  `ownBankAccountCode` yalnız verilende yazılır; verilende `drawer`, `bankName`, `branchName` boştur; dövizli
  evrakta `kur` ve `tlKarsiligi` zorunlu, TL'de boştur; `asOfDate` bütün satırlarda aynıdır; aynı evrak dosyada iki
  kez yazılmaz; metin alanları sekme veya satır sonu içermez. Ciro edilen tedarikçinin müşteriyle aynı firma olması (iki rollü firmada kodlar farklıdır), cari ve banka hesabının sistemde bulunması, rolü ve evrakın sistemde daha önce kayıtlı olup
  olmadığı yüklemede denetlenir; Kontrol bunları göremez.
- **Yükleme sırası (SINAN-CEVAP 7657376509):** önce `Cek_Senet`, sonra `Acik_Alacak` yüklenir. Sistem her
  `KarsiliksizEvrak` satırını aynı carinin açılışta yüklenmiş karşılıksız/protestolu alınan evrakına (aynı seri no, para
  birimi ve tutar) bir kez bağlar; bağlı kaleme tahsilat dağıtıldıkça evrakın riski de düşer, kalem tamamen tahsil
  edilince evrak riskten çıkar (SINAN-CEVAP 7655514554). Eşleşmeyen satır (evrak yok, tutar/para birimi farkı, birden çok
  evrak) yine yüklenir, turuncu uyarı verir (`opening_instrument_not_found`, `opening_instrument_mismatch`) ve açılış
  mutabakat raporunda listelenir (`python3 tools/migration/reconcile_opening_totals.py ... --exceptions`); evrak tam riskte
  kalır. Ters sırada yüklenirse satır bağlanmaz; sonradan bağlama yoktur. Kontrol sütunu aynı dosyadaki `Cek_Senet`
  sekmesine bakarak bu uyarıları önceden gösterir (cari kodunu metin olarak karşılaştırır; sistemin cari çözümlemesini
  göremez). Canlı öncesi kısmen ödenmiş evrakta ilk tutarla (`originalAmount`) karşılaştırma karara bağlandı
  (SINAN-CEVAP 7657376509 md.1) ama sistemde henüz yoktur: o dilim gelene kadar sistem açık tutarı karşılaştırır,
  kısmen ödenmiş evrak bağlanmaz, tam riskte kalır ve mutabakatta listelenir. Kontrol böyle satırda ayrıca geçici
  turuncu uyarı verir.
- `erpUrunKarti` hazırlık kolonudur (S-2 önerilen kart adı, ERP kodu belli olana kadar yardımcı) ve
  CSV'ye yazılmaz. Aynı Mikro kodu farklı ERP kartlarına düşebilir (KIM-D90); her satır kendi
  `productCode`'unu taşır.

```
cd docs/operations/veri/acilis_sablonlari/uretici
python3 xlsx_to_csv.py <dolu_cari.xlsx> counterparties <cari.csv>
python3 xlsx_to_csv.py <dolu_stok.xlsx> Sayim <sayim.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_finans.xlsx> Acik_Alacak <alacak.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_finans.xlsx> Acik_Borc <borc.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_finans.xlsx> Cek_Senet <cek_senet.csv> --hazirlik-haric
python3 xlsx_to_csv.py <dolu_limit.xlsx> Limitler <limit.csv> --hazirlik-haric
```

Araç UTF-8 (BOM'suz), virgül ayraçlı CSV yazar; yalnız dolu satırları yazar, tarihleri
YYYY-MM-DD, ondalıkları noktalı yazar. Yazılacak kolonda formül varsa durur. `counterparties`,
`Sayim`, `Acik_Alacak`, `Acik_Borc`, `Cek_Senet` ve `Limitler` için başlığı sözleşmeyle (sıra dahil) birebir doğrular; uymazsa exit 1 verir.
`Dis_Depo` ve `Banka_Kasa_Hesaplari` sekmelerini çevirmez (exit 1).

## Hazırlık biçimindeki alanlar

Bazı alanlar backend'de henüz yoktur; bu yüzden ilgili dosyalar veya kolonlar hazırlık
biçimindedir ve sistem kolonu sayılmaz:

- Stok açılışında **dış depo** stoğu (`Dis_Depo` sekmesi).
- **Finans** banka/kasa bakiyesi ve kredi sekmeleri (tek tek, onaylı girilir).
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
