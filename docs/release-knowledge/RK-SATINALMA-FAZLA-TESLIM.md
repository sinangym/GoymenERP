---
kimlik: RK-SATINALMA-FAZLA-TESLIM
baslik: Mal kabulde fazla teslim ve ayrı onayı
durum: yayinda
yetki: purchasing.goods-receipts.approve-overdelivery
kanit: src/backend/GoymenERP.Api/Endpoints/PurchasingEndpoints.GoodsReceiptBatches.cs | ApprovePurchaseGoodsReceiptBatchOverdeliveryV1
kanit: src/backend/GoymenERP.Api/Endpoints/PurchasingEndpoints.GoodsReceiptBatches.cs | RejectPurchaseGoodsReceiptBatchOverdeliveryV1
---
Beklenenden fazla gelen mal, satırın kalan miktarına ya da mal kabulün bağlandığı termin dilimine göre ölçülür. Kilogramla
alınan satırda fazla, Ayarlar'daki uyarı ve onay yüzdeleriyle değerlendirilir; adet ve metre satırında her fazla onaya gider.

Onay isteyen fazla, toplu mal kabul kaydında bekler ve stoğa girmez. Fazla teslim onayı kilogram farkı onayından ayrıdır ve
ayrı yetki ister. İkisi de gerekiyorsa sırası önemli değildir; stok girişi son onayla bir kez yapılır. Malı kaydeden kişi
kendi kaydını onaylayamaz. Ret gerekçe ister, kaydı kapatır ve stok oluşturmaz.

Kayıt beklerken satıra başka mal girip fazla büyürse eski onayla stok girişi yapılmaz; kayıt reddedilip yeniden gönderilir.
