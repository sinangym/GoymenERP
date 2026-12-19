---
kimlik: RK-AYARLAR-DEMIRBAS-SINIFLARI
baslik: Demirbaş sınıfları listesi
durum: yayinda
yetki: settings.fixed-asset-classes.manage
kanit: src/backend/GoymenERP.Api/Endpoints/SettingsReferenceListEndpoints.cs | SettingsReferenceListKindsV1.FixedAssetClassSlug
kanit: src/frontend/goymen-erp-web/src/settings/referenceListText.ts | Demirbaş sınıfları
---
Ayarlar > Finans > Demirbaş sınıfları ekranı demirbaş kartında seçilecek sınıf listesini tutar. Her sınıf Mikro'daki sabit
kıymet grubuna karşılık gelir; amortisman ve resmî defter Mikro'da kalır. Liste boş başlar; hiçbir sınıf hazır gelmez.

Sınıfın kodu sonradan değişmez. Ad değiştirmek veya sınıfı pasif/aktif yapmak gerekçeyle yeni sürüm olarak kaydedilir ve
denetim kaydına geçer; kayıt silinmez. Pasif sınıf yeni demirbaş kartında seçilemez.

Ekranı yalnız `settings.fixed-asset-classes.manage` iznine sahip kişi açar; bu izin hiçbir role hazır verilmez.
