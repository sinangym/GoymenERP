---
kimlik: RK-FINANS-BANKA-ODEMESI-ONAYA-GONDER
baslik: Giden banka ödemesi: kontrol et ve onaya gönder
durum: yayinda
yetki: finance.manual-bank-payment.draft.save
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs | /{paymentId:guid}/submission
kanit: src/frontend/goymen-erp-web/src/finance/manualBankPaymentText.ts | Kontrol ettim ve onaya gönder
---
Kaydedilen giden banka ödemesi ve kasa tediyesi taslağı kendiliğinden onaya düşmez. Ödemeyi hazırlayan kişi kontrol eder ve
"Kontrol ettim ve onaya gönder" düğmesiyle onaya gönderir; taslağı yalnız düzenleyen başka bir kişi gönderemez; ödeme bundan sonra "Onaya gönderildi" durumunda Onaylarım'da
görünür. Onaylarım yalnız onaya gönderilmiş ödemeleri listeler; gönderilmemiş taslak onaylanamaz.

Ödemeyi hazırlayan, taslağı değiştiren ve onaya gönderen kişi bu ödemeyi onaylayamaz; onayı başka bir kişi verir.
Onaya gönderilmiş ödeme düzenlenirse yeniden taslağa döner ve tekrar onaya gönderilmesi gerekir.

Onaya göndermek para hareketi yazmaz; para hareketi yine onaydan sonraki kesin kayıtta bir kez yazılır. Bu adımdan önce
kaydedilmiş taslaklar kendiliğinden işaretlenmez; onaylanabilmeleri için onlar da bu düğmeyle onaya gönderilir.

Kesin kayıttan önce bankada "Banka sonucu gerçekleşti", kasada "Kasa çıkışı gerçekleşti" teyidi işaretlenir; kutu boş gelir.
