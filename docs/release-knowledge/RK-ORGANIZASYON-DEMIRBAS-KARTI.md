---
kimlik: RK-ORGANIZASYON-DEMIRBAS-KARTI
baslik: Demirbaş kartı: numara, ad, sınıf, konum, zimmet
durum: yayinda
yetki: organization.fixed-assets.manage
kanit: src/backend/GoymenERP.Api/Endpoints/OrganizationFixedAssetEndpoints.cs | "/{fixedAssetId:guid}/versions"
kanit: src/frontend/goymen-erp-web/src/organization/fixedAssetText.ts | Demirbaş kartları
---
Ayarlar > Organizasyon > Demirbaş kartları ekranında şirketin demirbaşları tutulur. Yeni kart açılırken numarayı sistem
verir (DMB- ve altı haneli sıra numarası); numara sonradan değişmez ve etikete basılabilir. Kartta ad, konum (şirketin
aktif lokasyonlarından biri), isteğe bağlı sınıf (Demirbaş sınıfları listesinden), zimmetli kişi, seri no ve Mikro sabit
kıymet kodu bulunur.

Kart silinmez. Değişiklikler gerekçeyle yeni sürüm olarak kaydedilir ve denetim kaydına geçer. Durum kullanımda, arızalı
ya da elden çıkarıldı olabilir; kullanılmayan demirbaş "elden çıkarıldı" olarak kaydedilir. Amortisman, tutar ve resmî
defter Mikro'da kalır; kartta tutar alanı yoktur. Alış faturası bağı, alış tarihi ve tutarı bu sürümde yoktur.

Ekranı yalnız `organization.fixed-assets.manage` iznine sahip kişi açar; bu izin hiçbir role hazır verilmez.
