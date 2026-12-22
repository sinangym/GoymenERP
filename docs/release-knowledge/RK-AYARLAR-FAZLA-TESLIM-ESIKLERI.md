---
kimlik: RK-AYARLAR-FAZLA-TESLIM-ESIKLERI
baslik: Fazla teslim eşiklerini girmek
durum: yayinda
yetki: settings.goods-receipt-overdelivery-policies.manage
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsGoodsReceiptOverdeliveryPolicyEndpoints.cs | /api/v1/settings/goods-receipt-overdelivery-policy
kanit: src/frontend/goymen-erp-web/src/settings/capabilities.ts | /ayarlar/fazla-teslim-esikleri
---
Ayarlar > Satın alma ve depo > Fazla teslim eşikleri ekranında şirketin uyarı ve onay yüzdeleri gerekçesiyle yayımlanır.
Uyarı eşiği onay eşiğinden büyük olamaz; ikisi de 0 ile 100 arasındadır. Her yayın yeni bir sürümdür, eski sürümler
geçmişte görünür.

Eşik yalnız kilogramla alınan satırlarda kullanılır. Hiç eşik yayımlanmamışsa kilogramla alınan satıra, fazla olmasa da,
mal kabul yapılamaz ve ekran eşiğin girilmediğini söyler. Yeni yayın, kaydedilmiş ya da onay bekleyen mal kabulleri
değiştirmez; onlar gönderildikleri andaki sürümle değerlendirilir.
