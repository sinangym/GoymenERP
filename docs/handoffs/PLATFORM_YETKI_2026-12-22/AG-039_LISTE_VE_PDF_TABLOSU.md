# AG-039 — "Dışa aktar" düğmesi ve PDF'ler: kapsam ve süre tablosu (22 Aralık 2026)

**AG-039 bitmedi.** Ortak parça ve Cari listesi kodda; aşağıdaki 16 liste ve bütün PDF'ler açıktır. Kapsamın daraltılması R02 Q-22'de Sinan'ın kararıdır.
Mikro muhasebe aktarım dosyası bu kartın içinde değildir.

Süreler dakikadır ve bir Claude oturumunun çalışma süresidir. Dayanak: aynı gün ölçülen AG-046 (migration, üç uç, ekran, testler) yaklaşık
40 dakika sürdü. İnceleme, tren, tam CI ve onay beklemeleri dahil değildir. Sonraki listelerin süresi ortak parça bittikten sonra geçerlidir.

## Ortak parça (sahibi: Yetki ve platform)

| İş | Arka uç | Ekran | İzin | Test | Toplam |
|---|---|---|---|---|---|
| Dosya üretimi, satır sınırı, denetim kaydı, `ExportButton` | 20 | 10 | 5 | 15 | 50 |
| Cari listesi (ilk kullanım) | 10 | 5 | 5 | 15 | 35 |

Yazıldı: `IListExportService`, `ExportButton`, `POST /api/v1/counterparties/export`. Kural KLN-D152'dir:

- Listeyi okuyabilen dışa aktarır; ayrı dışa aktarma izni sorulmaz. Dosya sunucuda üretilir; satırları listenin kendi yetkili okuması verir.
- Fiyat izni olmayanın dosyasında fiyat sütunu hiç yoktur. Okuma sırasında izin kaybolursa dosya çıkmaz.
- Süzgeç ve sıralama ekrandakidir. 10.000 satırdan uzun liste kesilmez, reddedilir (422).
- Her dosya bir kayıt ve bir denetim olayı bırakır: kim, hangi liste, hangi süzgeç, kaç satır, ne zaman.
- Cari listesinde fiyat ve maskeli alan yoktur. Maskesiz alan taşıyan liste `platform.export.sensitive` ister; bu, o listenin işidir.

## Kalan listeler (yalnız Excel)

Modül sahibine göre dakika. Yazılım sütunu kod, ekran ve testlerin yazılmasıdır. İnceleme ve birleşik test tahmindir: dayanak AG-064'ün
yaklaşık bir saatlik incelemesi ve Cari testinin 2,5 dakikalık gerçek SQL koşusudur.

| Sahibi | Liste | Yazılım | İnceleme (iki kişi paralel) | Birleşik test |
|---|---|---|---|---|
| Satış | 6 | 200 | 60 | 23 |
| Satın alma | 2 | 75 | 45 | 11 |
| Üretim | 3 | 95 | 30 | 14 |
| Ürün | 2 | 65 | 30 | 11 |
| Lojistik | 1 | 30 | 20 | 8 |
| Organizasyon | 1 | 20 | 15 | 8 |
| Ayarlar | 1 | 20 | 15 | 8 |
| **Toplam** | **16** | **505** | **215** | **83** |

Yazılımın liste kırılımı:

| Liste | Ekran dosyası | Sahibi (modül) | Arka uç | Ekran | İzin | Test | Toplam |
|---|---|---|---|---|---|---|---|
| Siparişler | `sales/SalesDraftListPage.tsx` | Satış | 15 | 5 | 10 (fiyat sütunu, AG-006) | 15 | 45 |
| Teklifler | `sales/SalesQuoteListPage.tsx` | Satış | 10 | 5 | 10 (fiyat sütunu, AG-006) | 15 | 40 |
| Satış talepleri | `sales/SalesRequestListPage.tsx` | Satış | 10 | 5 | 5 (AG-006) | 10 | 30 |
| Satış sevkleri | `sales/SalesDispatchListPage.tsx` | Satış | 10 | 5 | 5 (AG-006) | 10 | 30 |
| Müşteri iadeleri | `sales/SalesCustomerReturnListPage.tsx` | Satış | 10 | 5 | 10 (fiyat sütunu, AG-006) | 10 | 35 |
| Satış faturaları (Excel çıktısı var, düğme ortaklaşır) | `sales/SalesInvoiceListPage.tsx` | Satış | 5 | 5 | 0 | 10 | 20 |
| Satın alma siparişleri | `purchasing/PurchaseOrderListPage.tsx` | Satın alma | 15 | 5 | 10 (fiyat sütunu, AG-006) | 15 | 45 |
| Satın alma talepleri | `purchasing/PurchaseRequestListPage.tsx` | Satın alma | 10 | 5 | 5 (AG-006) | 10 | 30 |
| Ürünler | `product/ProductListPage.tsx` | Ürün | 10 | 5 | 5 | 10 | 30 |
| Fiyat listeleri | `product/priceLists/PriceListListPage.tsx` | Ürün | 10 | 5 | 10 (fiyat) | 10 | 35 |
| Yükleme talimatları | `logistics/InstructionListPage.tsx` | Lojistik | 10 | 5 | 5 | 10 | 30 |
| Üretim emirleri | `manufacturing/OrderListPage.tsx` | Üretim | 10 | 5 | 5 | 10 | 30 |
| Üretim planları | `manufacturing/PlanListPage.tsx` | Üretim | 10 | 5 | 5 | 10 | 30 |
| Hurda fiyatları | `manufacturing/ScrapPriceListPage.tsx` | Üretim | 10 | 5 | 10 (fiyat) | 10 | 35 |
| İş merkezleri | `organization/WorkCenterListPage.tsx` | Organizasyon | 5 | 5 | 5 | 5 | 20 |
| Referans listeleri | `settings/ReferenceListPage.tsx` | Ayarlar | 5 | 5 | 5 | 5 | 20 |
| **Ara toplam** | | | 155 | 80 | 105 | 165 | **505 (≈8,5 saat)** |

Adı "liste" olmayan ama tablo gösteren Finans, Muhasebe ve Stok ekranları (çek portföyü, cari hareketleri, stok durumu ve benzeri) bu
toplama girmedi; kartta sayılıp sayılmayacakları Q-22 cevabına bağlıdır.

## PDF'ler (ayrı iş; Excel bunları beklemez)

Düzen onayı bekleyen, Sinan'a sorulacak taslaklar: sevk raporu, cari ekstresi, çek bordrosu, üretim fişi. Hiçbiri için düzen seçilmedi.
Ortak düğme düzen istemez.

| PDF | Bugün | Sahibi (modül) | Arka uç | Ekran | İzin | Test | Toplam |
|---|---|---|---|---|---|---|---|
| Ortak PDF düğmesi (üç ayrı düğme birleşir) | sipariş, satın alma siparişi ve irsaliyede ayrı ayrı var | Yetki ve platform | 0 | 20 | 0 | 15 | 35 |
| Sevk raporu | irsaliye PDF'i var, rapor yok | Lojistik | 30 | 5 | 5 | 20 | 60 |
| Cari ekstresi | yok | Finans | 40 | 5 | 10 (tutar) | 25 | 80 |
| Çek bordrosu | yok | Finans | 35 | 5 | 10 (tutar) | 25 | 75 |
| Üretim fişi | yok | Üretim | 30 | 5 | 5 | 20 | 60 |
| **Ara toplam** | | | 135 | 40 | 30 | 105 | **310 (≈5 saat)** |

**Bütün kart:** ortak parça + Cari 85, listeler 505, PDF'ler 310 = 900 dakika (15 saat) tek oturumda; modül sahipleri paralel çalışırsa en uzun
kol Satış listeleridir (200 dakika). PDF süreleri en belirsiz olanlardır: belge düzenleri onaylı değildir.
