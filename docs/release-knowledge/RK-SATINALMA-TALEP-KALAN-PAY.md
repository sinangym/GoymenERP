---
kimlik: RK-SATINALMA-TALEP-KALAN-PAY
baslik: Satın alma talebinin satırında kalan pay
durum: yayinda
yetki: purchasing.orders.read
kanit: src/backend/GoymenERP.Api/Endpoints/PurchasingEndpoints.RequestSourcing.cs | GetPurchaseRequestSourcingV1
---
Bir talebin her satırı için istenen, siparişe bağlanan ve kalan miktar ile satıra bağlı siparişler okunur. Kalan miktar,
istenen miktardan onaylı ve iptal edilmiş siparişlerin payı düşülerek bulunur; iptal edilen sipariş talebe miktar geri
vermez. Taslak siparişteki miktar yalnız bilgi olarak gösterilir, kalanı azaltmaz.

Bu bir okumadır. Talep edilenden fazla sipariş, siparişin onayında ayrıca engellenir.
