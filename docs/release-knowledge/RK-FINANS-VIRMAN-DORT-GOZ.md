---
kimlik: RK-FINANS-VIRMAN-DORT-GOZ
baslik: Virman: kayıttan sonra başka kişinin onayı, ret ters kayıtla
durum: yayinda
yetki: finance.cash-transfers.approve
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs | /{transferId:guid}/approval
kanit: src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs | /{transferId:guid}/rejection
---
Bundan sonra kaydedilen her virman (aynı para birimi veya döviz alım-satımı) kayıtta bir kez yazılır ve iki hesabın
bakiyesi o anda değişir. Kayıttan sonra virman Onaylarım'a düşer ve kaydedenden farklı bir kişi onaylar ya da reddeder.
Kaydeden kişi kendi virmanını onaylayamaz ve reddedemez. Bir virmana tek karar verilir.

Onay virmanın tutarını, kurunu veya tarihini değiştirmez. Ret için gerekçe zorunludur ve tarih seçilmez: asıl virman
silinmez, ret gününe tarihli ayrı bir ters kayıt yazılır ve para giriş hesabından çıkış hesabına geri döner. Döviz
alım-satımı kayıttaki tutarlar ve kayıttaki kurla geri çevrilir; kur farkı oluşmaz. Para giriş hesabından çıkmışsa
(ret günü bakiyesi yetmiyorsa) ret yapılamaz ve virman beklemeye devam eder.

Kural yürürlüğe girmeden önce kaydedilmiş virmanlar onaylanmış sayılır ve Onaylarım'a düşmez.
