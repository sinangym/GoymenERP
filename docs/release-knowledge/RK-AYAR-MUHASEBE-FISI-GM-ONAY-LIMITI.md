---
kimlik: RK-AYAR-MUHASEBE-FISI-GM-ONAY-LIMITI
baslik: Ayarlar: muhasebe fişi Genel Müdür onay limiti (TL)
durum: yayinda
yetki: settings.accounting-journal-gm-approval-limit.manage
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsCompanyPolicyEndpoints.cs | /accounting-journal-gm-approval-limit
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsCompanyPolicyEndpoints.cs | /accounting-journal-gm-approval-limit/versions
---
Şirket, muhasebe fişlerinde Muhasebe Müdürü onayına ek olarak Genel Müdür onayının hangi tutarın üstünde gerektiğini
Ayarlar'da TL olarak kaydeder. Limit 0 veya pozitif, en çok 2 ondalıklı bir tutardır; her değişiklik gerekçeyle yeni bir
sürüm olarak saklanır, eski sürümler silinmez. Sistem kendiliğinden bir limit koymaz.

Kural şöyledir: limit kaydedilmemişse Genel Müdür onayı her zaman gerekir. Limit kaydedilmişse fişin toplam borcu
limitten kesin olarak büyükse Genel Müdür onayı gerekir; eşit veya küçükse gerekmez. TL dışındaki bir para biriminde
tutulan fiş, limitten bağımsız olarak her zaman Genel Müdür onayı ister; kur okunmaz.

Bu sürümde limit yalnız kaydedilir ve okunur; fiş onay akışlarında kullanımı henüz devrede değildir. Limit kaydetme
yetkisi ve Genel Müdür onay yetkisi tanımlıdır, hiçbir role verilmemiştir.
