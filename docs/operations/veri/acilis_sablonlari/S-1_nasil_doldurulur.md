# S-1 — Nasıl doldurulur (kısa not)

**Gizlilik:** Doldurulmuş dosyalar gerçek kişi verisi içerir. GitHub'a, PR'a veya yoruma konmaz; yalnız bu oturuma ya da güvenli kanala gönderilir.

## S-1a Kişi–Şirket–Rol–Yedek şablonu (GDC)
Dosya: `S-1a_kisi_rol_sablonu_GDC_v1.1.xlsx`. Kapsam yalnız GDC (YOL-D56).

1. **Kisiler:** Her çalışana bir kişi kodu verin (K001…) ve ad, soyad yazın. Kullanıcı adı `ad.soyad` olarak kendiliğinden önerilir. Aynı ad iki kişide varsa "Kullanıcı adı (değiştir)" sütununa sonuna rakam ekleyerek yazın (ör. `ayse.isik2`). E-posta isteğe bağlıdır.
2. **Atamalar:** Kişi × rol için bir satır açın. Şirket her satırda GDC'dir.
   - **Görev** sütununda:
     - **Sahip:** her rolde tam 1 kişi.
     - **Yedek:** her zorunlu rolde en az 1 kişi. Yedek rolü baştan alır ve UAT'ye katılır (YOL-D67).
     - **Kullanıcı:** aynı rolü kullanan diğer kişiler.
     - **Vekil:** yalnız GM satırında. GM rolü verilmez; vekil bir modül müdürü (SATM/ALMM/OPM/FINM/MUHM) olur, Sistem Yöneticisi olamaz (ROL-D4).
   - **SoD uyarısı** turuncu çıkarsa **Gerekçe** yazın (ROL-D28). "Hazırlayan kendi kaydını onaylayamaz" kuralı sistemde her durumda geçerlidir.
   - **GM + SYS** aynı kişide: GDC ilk paketinde Sinan kararıyla kabul edildi (ROL-D33); gerekçe yazılır. Erişim onayı (`identity.access.approve`) bu kişiye verilmez, SYS yedeğine verilir (ROL-D34); Critical sekmesi buna aykırı seçimi kırmızı gösterir.
3. **Critical:** 17 Critical izin için izni alacak kişi kodunu seçin. Boş bırakılan izin kimseye verilmez. Şirket açma izni hiç atanmaz.
4. **Rol_Kontrol:** Her satır "Tamam" (KNT için "Kullanılmıyor" da olur) ve Özet'teki hata sayıları 0 olmalı. Sonra dosyayı gönderin.
5. **Dosya kimseye yetki vermez.** Dosyadan tek bir atama paketi üretilir. Önizlemede SoD uyarıları ve onaycısı olmayan işler görünür, paketi siz bir kez onaylarsınız (ROL-D30). ROL-D31 (Mikro kodu: MUH/MUHM) ve ROL-D32 (açılış dosyası onayı: GM) pakete kendiliğinden girer.

## S-1b Şirket kurulum formu
Dosya: `S-1b_sirket_kurulum_formu_v1.xlsx`. Satırlar sistemdeki mevcut tanımlarla ön doludur.

1. Her satırda **Durum** seçin: Doğru / Düzelt / Kaldır / Yeni. "Düzelt"te Düzeltme sütununa `alan: yeni değer` yazın.
2. **Sirketler:** VKN kontrol hanesi, yer tutucu ve fatura kuralları ilk kurulum komutunun (YOL-D50) kurallarıyla aynı denetlenir. GIN yer tutucu kalır (OPEN-001-GIN).
3. **Tesisler / Lokasyonlar / Is_Merkezleri:** Fabrika, depo ve dış depolar ile holler ve hatlar. Eksik veya yanlış adları düzeltin. Yeni bir iş merkezi türü gerekiyorsa Not'a yazın: kod değişikliği gerekir.
4. **Masraf_Merkezleri:** Yedi bölüm FNS-D145 ile sabittir. Altına hat/tesis ekleyin. Önerilen alt satırlar uygulama ayrıntısıdır; onaylayın veya kaldırın.
5. Bütün Kontrol hücreleri boş olunca gönderin.

Gönderdiğinizde dosyayı satır satır kontrol edip hata/uyarı raporu ve düzeltme önerisi çıkarırım.
