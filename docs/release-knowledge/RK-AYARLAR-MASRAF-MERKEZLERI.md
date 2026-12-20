---
kimlik: RK-AYARLAR-MASRAF-MERKEZLERI
baslik: Masraf merkezleri: bölüm ve altında hat/tesis
durum: yayinda
yetki: settings.cost-centers.manage
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsCostCenterEndpoints.cs | "/{costCenterId:guid}/versions"
kanit: src/frontend/goymen-erp-web/src/settings/costCenterText.ts | Masraf merkezleri
---
Ayarlar > Finans > Masraf merkezleri ekranı şirketin masraf merkezlerini iki seviyede tutar: önce bölüm eklenir, sonra
etkin bir bölümün altına hat/tesis eklenir. Liste boş başlar; hiçbir bölüm hazır gelmez. Her kaydın şirkette tekil bir
kodu vardır; kod, seviye ve bağlı olduğu bölüm sonradan değişmez.

Her bölüm için yedi türden biri seçilir: Üretim, Depo, Satış, Satınalma, Finans/Muhasebe, Yönetim veya Bakım. Tür
zorunludur ve sonradan değişmez; gider hesabının ana hesabı bu türden belirlenir. Bölümün kodunu ve adını şirket verir.
Hat/tesisin kendi türü yoktur, bağlı olduğu bölümün türünü taşır.

Kayıt silinmez. Adı değiştirmek veya kaydı pasif/aktif yapmak yeni bir sürüm olarak, gerekçeyle kaydedilir ve denetim
kaydına geçer. Altında etkin hat/tesis olan bölüm pasif yapılamaz; pasif bir bölümün altına hat eklenemez ve hattı
yeniden etkinleştirilemez. Bu kurallar aynı anda yapılan işlemlerde de korunur: bölüm pasif yapılırken altına eklenmek
istenen hat, işlem bitince yeniden denetlenir. Pasif masraf merkezi yeni kayıtlarda seçilemez.

Ekranı yalnız `settings.cost-centers.manage` iznine sahip kişi açar; bu izin hiçbir role hazır verilmez.
