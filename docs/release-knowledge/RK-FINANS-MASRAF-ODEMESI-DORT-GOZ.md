---
kimlik: RK-FINANS-MASRAF-ODEMESI-DORT-GOZ
baslik: Masraf ödemesi: önce kayıt, sonra başka kişinin onayı
durum: yayinda
yetki: finance.expense-payment.approve
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs | /{paymentId:guid}/recorded-approval
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs | /{paymentId:guid}/recorded-rejection
---
Yeni hazırlanan masraf ödemesi önce kaydedilir; para hareketi kayıtta bir kez yazılır. Kayıttan sonra ödeme Onaylarım'a
düşer ve başka bir kişi onaylar ya da reddeder. Kaydeden, hazırlayan ve taslağı değiştiren kişi bu ödemeyi onaylayamaz
ve reddedemez.

Onay ödemenin tutarını veya tarihini değiştirmez. Ret, asıl hareketi silmez: ret gününe tarihli ayrı bir ters kayıt
yazılır ve para kasaya ya da bankaya geri döner. Banka kaynaklı retlerde şimdilik banka kanıtı istenmez.

Kural yürürlüğe girmeden önce var olan taslaklar ve eski düzende onaylanmış ama kaydedilmemiş ödemeler eski "önce onay,
sonra kayıt" sırasıyla tamamlanır.
