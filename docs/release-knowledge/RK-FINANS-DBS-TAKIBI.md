---
kimlik: RK-FINANS-DBS-TAKIBI
baslik: DBS hattı takibi: limit, kullanım, açık yansıtmalar ve kalan limit
durum: yayinda
yetki: finance.dbs.read
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.Dbs.cs | /proposals/{id:guid}/approval
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.Dbs.cs | /assignments/{id:guid}/settlement
---
DBS hattı bir bankanın DBS limitidir. İki yönü vardır: müşterinin bankası üzerinden bize yapılan tahsilat ya da bizim
bankamızın tedarikçiye ödemesi. Hat banka, yön, para birimi ve limitle açılır. Tahsilat hattı müşteri carisini adlandırır;
ödeme hattı isterse tek bir tedarikçiyi adlandırır.

Hat açma, limit değiştirme ve hattı kapatma bir öneridir; başka bir kişi onaylar ya da gerekçesiyle reddeder. Öneren
kendi önerisini onaylayamaz. Limit bankanın verdiği tutardır; oran veya kesinti uygulanmaz.

Açık bir fatura kalemi vadesiyle hatta yansıtılır. Kullanım, hattın açık yansıtmalarının toplamıdır; kalan limit
limitten kullanımın düşülmesiyle bulunur. Limit aşılırsa kayıt engellenmez, uyarı gösterilir.

DBS para hareketi üretmez: banka ödemeyi yapana kadar DBS nakit sayılmaz. Banka ödediğinde ödeme mevcut tahsilat ya da
banka ödemesi ekranından kaydedilip kaleme dağıtılır. Yansıtma yalnız bu dağıtımla, aynı kalem ve aynı tutarla kapanır.
Banka reddederse yansıtma gerekçesiyle iptal edilir ve kullanım geri gelir. Kayıtlar silinmez.
