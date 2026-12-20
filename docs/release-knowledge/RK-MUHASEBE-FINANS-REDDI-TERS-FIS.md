---
kimlik: RK-MUHASEBE-FINANS-REDDI-TERS-FIS
baslik: Finansın reddettiği masraf ödemesi muhasebede ters fiş önerisine döner
durum: yayinda
yetki: accounting.journals.read
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.FinanceRejections.cs | "/finance-rejections"
kanit: src/backend/GoymenERP.Api/Endpoints/AccountingEndpoints.FinanceRejections.cs | "/finance-rejections/{eventId:guid}/reversal-proposals"
---
Finans kaydedilmiş bir masraf ödemesini reddettiğinde muhasebe bu reddi bir kez alır. Ödemenin muhasebe fişi kesinleşmişse
ret gününe tarihli bir ters fiş önerisi hazırlanır; öneriyi hazırlayan reddeden kişidir. Ters fişi reddeden, ödemeyi
kaydeden ve öneriyi hazırlayan kişi onaylayamaz; başka bir muhasebeci onaylar.

Asıl fiş henüz kesinleşmemişse ret bekler; taslak iptal edilmez ve değiştirilmez. Fiş kesinleşince öneri kendiliğinden
hazırlanır. Ret gününün dönemi kapalıysa ya da yoksa öneri kendiliğinden hazırlanmaz: muhasebeci finans retleri
listesinden reddi seçer, açık bir dönem ve o dönem içinde bir tarih belirleyerek öneriyi hazırlar. Bu durumda öneriyi
hazırlayan muhasebeci de onaylayamaz.
