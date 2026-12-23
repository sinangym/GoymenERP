---
kimlik: RK-STOK-MUSTERI-MALI-KABULU
baslik: Müşteri malı kabulü
durum: yayinda
yetki: inventory.labels.read, inventory.balances.read
kanit: src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Application/InventoryCustomerGoodsReceiptContractsV1.cs | /api/v1/inventory/customer-goods-receipts
kanit: src/frontend/goymen-erp-web/src/inventory/capabilities.ts | /stok/musteri-mali
---
Müşterinin fason işlem için getirdiği kendi malı Stok & Lojistik > Müşteri malı ekranından kabul edilir. Kabulde müşteri,
müşterinin irsaliye numarası ve tarihi, kantar fişi numarası, lokasyon ve geliş tarihi yazılır; her parça için ürün, etiket
kodu ve kantar kg'ı girilir. Boru, profil, uzun ürün ve hasırda adet de zorunludur. Kayıtla birlikte her parça kendi etiketiyle stoğa girer.

İrsaliye ve doğrulanmış tartı birlikte olmadan mal stoğa alınmaz. Biri eksikse "Eksik gelen mal kaydet" ile bekleme kaydı
açılır: geliş zamanı, geçici referans, müşteri, eksik olan, sorumlu ve bekleme yeri yazılır. Müşterinin söylediği kg yalnız
bilgidir. Bekleyen malın stoğu, etiketi ve değeri yoktur; satılamaz, üretimde kullanılamaz ve belgesiz sevk edilemez. Eksik
tamamlanınca listedeki "Kabul et" ile aynı mal bir kez kabul edilir.

Mal müşterinindir: şirketin stok değerine girmez, satış siparişine ayrılamaz ve fason siparişte yalnız aynı müşterinin
siparişi için seçilebilir. Basılan etikette mal sahibinin adı yazar.

Yanlış girilen parça, kabul ayrıntısındaki geri alma ile neden yazılarak stoktan çıkarılır; kayıt silinmez. Parça
taşındıysa, bloke edildiyse, kullanıldıysa veya bir siparişe ayrıldıysa kabul geri alınamaz.

Kabul ve geri alma ayrı izinlerdir (inventory.customer-goods-receipt.record ve inventory.customer-goods-receipt.reverse).
