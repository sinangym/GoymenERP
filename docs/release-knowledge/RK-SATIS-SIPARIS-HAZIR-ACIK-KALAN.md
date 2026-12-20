---
kimlik: RK-SATIS-SIPARIS-HAZIR-ACIK-KALAN
baslik: Sipariş 360: Gerçekleşme sekmesinde hazır (tahsis) ve açık kalan
durum: yayinda
yetki: sales.drafts.read
kanit: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs | /{id:guid}/shipment-status
kanit: src/frontend/goymen-erp-web/src/sales/salesText.ts | Hazır (tahsis)
---
Satış siparişinin Gerçekleşme / İrsaliye sekmesindeki "Teslimat durumu" tablosunda her satır için iki sütun daha
görünür: "Açık kalan (sevk edilecek)" ve "Hazır (tahsis)". İkisi de Raporlar → Sevkiyat raporu ile aynı rakamdır ve
sunucuda hesaplanır; ekran yalnız satırla eşleştirir.

Açık kalan, açık sipariş raporunun satır için verdiği sevk edilecek miktardır ve sipariş biriminde gösterilir; raporda
açık görünmeyen satırda 0'dır. Ölçülemeyen satırda neden yazılır, sayı gösterilmez. Onaylanmamış ya da açık olmayan
siparişte bu sütun boş (—) kalır.

Hazır, siparişe ayrılmış aktif fiziksel stok tahsisidir ve tahsisin kendi biriminde gösterilir: kg, adet ve metre
yan yana ayrı yazılır (örneğin "250.5 kg · 12 adet"; sayı, yanındaki miktar sütunları ve Sevkiyat raporuyla aynı biçimde); birimler birbirine çevrilmez ve toplanmaz. Tahsis yoksa 0'dır.
Tahsis birim birim okunamıyorsa ya da kaynak cevap vermezse "Okunamadı" yazılır; hiçbir zaman 0 gösterilmez.

Bu iki sütun ayrı okunur: okunamazlarsa tablonun geri kalanı aynen görünür. Soldaki "Kalan" sütunu ise sipariş − net
teslim edilen miktardır. Yeni bir yetki gerekmez; sipariş okuma yetkisi yeterlidir.
