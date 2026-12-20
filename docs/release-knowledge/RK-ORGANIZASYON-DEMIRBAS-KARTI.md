---
kimlik: RK-ORGANIZASYON-DEMIRBAS-KARTI
baslik: Demirbaş kartı: numara, ad, sınıf, konum, zimmet, alış bilgisi
durum: yayinda
yetki: organization.fixed-assets.manage
kanit: src/backend/GoymenERP.Api/Endpoints/OrganizationFixedAssetEndpoints.cs | "/{fixedAssetId:guid}/versions"
kanit: src/frontend/goymen-erp-web/src/organization/fixedAssetText.ts | Demirbaş kartları
---
Ayarlar > Organizasyon > Demirbaş kartları ekranında şirketin demirbaşları tutulur. Yeni kart açılırken numarayı sistem
verir (DMB- ve altı haneli sıra numarası); numara sonradan değişmez ve etikete basılabilir. Kartta ad, konum (şirketin
aktif lokasyonlarından biri), isteğe bağlı sınıf (Demirbaş sınıfları listesinden), zimmetli kişi, seri no ve Mikro sabit
kıymet kodu bulunur.

Alış tarihi ve alış tutarı isteğe bağlıdır. Tutar girilirse para birimi ve alış tarihi de girilir. Tutar, Ayarlar >
Para profilleri'ndeki "Demirbaş alış tutarı" profilinin ondalık sayısına tam uymalıdır; yuvarlanmaz. O para birimi ve
tarih için profil tanımlı değilse tutar kabul edilmez, kart tutar girilmeden kaydedilebilir. Alış faturası bağlantısı canlıdan
sonra gelecektir.

Kart silinmez. Değişiklikler gerekçeyle yeni sürüm olarak kaydedilir ve denetim kaydına geçer. Durum kullanımda, arızalı
ya da elden çıkarıldı olabilir; kullanılmayan demirbaş "elden çıkarıldı" olarak kaydedilir. Amortisman ve resmî defter
Mikro'da kalır.

Ekranı yalnız `organization.fixed-assets.manage` iznine sahip kişi açar; bu izin hiçbir role hazır verilmez.
