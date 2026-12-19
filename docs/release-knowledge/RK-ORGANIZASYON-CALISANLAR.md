---
kimlik: RK-ORGANIZASYON-CALISANLAR
baslik: Çalışan listesi: kod, ad, isteğe bağlı ERP kullanıcısı
durum: yayinda
yetki: organization.employees.manage
kanit: src/backend/GoymenERP.Api/Endpoints/OrganizationEmployeeEndpoints.cs | "/{employeeId:guid}/versions"
kanit: src/frontend/goymen-erp-web/src/organization/employeeText.ts | Çalışanlar
---
Ayarlar > Organizasyon > Çalışanlar ekranında şirketin çalışan listesi tutulur. Masraf beyanı ve iş avansı kayıtlarında
çalışan bu listeden seçilir; ERP kullanıcısı olmayan çalışan için finans sorumlusu kaydı onun adına yapar.

Listede yalnız kod, ad, aktif bilgisi ve isteğe bağlı ERP kullanıcısı bağlantısı bulunur; başka kişisel bilgi tutulmaz.
Kod zorunludur, şirkette tekildir ve sonradan değişmez. Kod olarak şirket içi sicil veya kısa kod kullanılır; TC
kimlik numarası gibi kişisel numara girilmez. Kullanıcı, şirkette aktif kullanıcılar arasında ada göre aranıp
seçilir. Sistem kaydederken kullanıcının şirkette aktif olduğunu yeniden denetler. Bir kullanıcı en fazla bir aktif
çalışana bağlanabilir.

Çalışan silinmez. Ayrılan çalışan pasif yapılır. Her değişiklik gerekçeyle yeni sürüm olarak kaydedilir ve denetim
kaydına geçer.

Ekranı yalnız `organization.employees.manage` iznine sahip kişi açar; bu izin hiçbir role hazır verilmez.
