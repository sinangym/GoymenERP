# Sinan Kararları — 6 Aralık 2026 EK1 (GM+SYS kişisinin acil erişim onayı, açılış dosyalarının hazırlayıcı ve onaycı rolleri, iki adımlı giriş)

Bu belge önceki karar dosyalarını silmez; ROL-D40–ROL-D42'yi ekler. ROL-D3, ROL-D4, ROL-D23, ROL-D28, ROL-D30–ROL-D39,
YOL-D51, SAT-D304 ve FNS-D136 geçerlidir. Değişen tek önceki hüküm: ROL-D29'daki "işlemler ertesi gün GM'nin iş kutusuna
rapor olarak düşer" hükmü, GM+SYS kişisinin kendi acil erişimi için ROL-D40 ile talebi onaylayan GM vekiline döner (S8);
ROL-D29'un geri kalanı geçerlidir. ROL-D40, ROL-D29'daki "GM, yoksa vekili"
onayını GM+SYS kişisinin (ROL-D33) kendi talebine uygular; ROL-D41, ROL-D32'deki GM onayının yanına hazırlayıcı rolleri
ve finans/maliyet dosyalarının onaycılarını yazar.

**Kaynak:** Sinan, 6 Aralık 2026, Claude oturumu `session_015Usc2pjuUUJToLvVbBKCHL` (S-1 teslimi devamı), AskUserQuestion (S1–S7; S8 PR #1221 review bulgusu üzerine aynı gün soruldu).
"(Önerilen)" işaretleri soranındır; S7'de seçilen seçenek öneri değildi. Depo herkese açık olduğu için kişi adı yazılmaz;
yalnız rol düzeyinde anlatılır. Kişi–rol eşlemesinin kendisi depoya girmez; yalnız Sinan'a verilen şablon dosyasında durur.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| S1 | GM+SYS kişisi kendi acil erişim talebini (ör. SYS yedeğinin erişim talebini onaylamak için) kendisi onaylayamaz. Kim onaylasın? (ROL-D29: GM, yoksa vekili; varsayılan 4 saat, en çok 24 saat) | GM vekillerinden biri (Önerilen) | Dört müdürden (Satış/Satınalma Müdürü, Finans Müdürü, Operasyon Müdürü, Muhasebe Müdürü rollerindeki GM vekilleri) herhangi biri onaylar; işlemler ertesi gün rapora düşer. Seçilmeyenler: "Yalnız Muhasebe Müdürü" (satış/finans görevi olmayan kişi; yoksa talep bekler); "SYS yedeği" (erişim onayı zaten onda, GM talebini de onaylamış olur). |
| S2 | Muhasebe uzmanının yedeği olarak Finans uzmanı önerildi | Finans uzmanı yedek kalsın (Önerilen) | Finans (FIN) ↔ Muhasebe (MUH) çapraz yedek; SoD uyarısı yok; yedek fatura ve Mikro kodu izinlerini de alır (ROL-D31). Seçilmeyenler: "Yedek Muhasebe Müdürü olsun" (hazırla + onayla uyarısı; FNS-D136 gereği kendi fişini kesinleştiremez); "Başka biri". |
| S3 | Açılış dosyalarını kim hazırlayıp yüklesin? (Cari ve stok sayım dosyalarını GM onaylar, ROL-D32; cari yükleme izni `counterparty.parties.create` GM ve MUHM'de; stok sayımı kaydı `inventory.opening-stock.record` OPM'de) | Cari: Muhasebe Müdürü, stok: Operasyon Müdürü (Önerilen) | Cari açılışı Muhasebe Müdürü (MUHM; yedeği) yükler, stok sayımını Operasyon Müdürü (OPM; yedekleri) kaydeder, ikisini GM onaylar; yeni izin gerekmez. Seçilmeyen: "Cari: Muhasebe uzmanı, stok: Depo" (MUH'a cari oluşturma ve DEPO'ya açılış stok kaydı izni eklenmesi gerekir; taslak değişikliği). |
| S4 | Finans açılışı ve stok maliyet dosyasını kim hazırlayıp kim onaylasın? (Taslak: `finance.opening-balances.propose` FIN, approve FINM/GM K; `inventory.opening-cost.submit` MUH, approve GM +, MUHM K) | Taslağı uygula (Önerilen) | Açılış bakiyelerini Finans (FIN) önerir, Finans Müdürü (FINM; yoksa GM) onaylar; maliyet dosyasını Muhasebe (MUH) hazırlar, Muhasebe Müdürü (MUHM; yoksa GM) onaylar; hazırlayan onaylayamaz (YOL-D51, SAT-D304). Seçilmeyen: "İkisini de yalnız GM onaylasın". |
| S5 | Üretim sahasındaki operatörler sisteme kendileri kayıt girecek mi? | Başlangıçta iki kişi girer (Önerilen) | Saha kaydını Üretim Operatörü (UOP) rolündeki sahip ve yedeği girer; operatörler işletme kabulünden sonra Kullanıcı olarak eklenebilir. Seçilmeyen: "Hat başına bir operatör baştan". |
| S6 | Gaziantep deposunda sevk/yükleme/mal kabul yapan başka biri var mı? | Yok (Önerilen) | Gaziantep depo işlerini gerektiğinde mal kabul yapan muhasebe kişisi (ROL-D38 (c)) ve Depo/Sevk rolündekiler yapar; atamalar şirket geneli (ROL-D39). Seçilmeyen: "Var". |
| S7 | Kritik yetkisi olanlar için iki adımlı giriş zorunlu olsun mu? (güvenlik politikası) | Şimdilik kimseye zorunlu değil | Öneri değildi. Seçilmeyenler: "Critical ve SYS sahiplerinde zorunlu (Önerilen)"; "Herkese zorunlu". |
| S8 | GM+SYS kişisinin acil erişimle yaptığı işlemlerin ertesi günkü raporu kime gitsin? (ROL-D29'da rapor GM'nin iş kutusuna düşer; GM+SYS kişisi kendi işlemlerini kendisi denetlemiş olur.) | Talebi onaylayan GM vekiline (Önerilen) | Acil erişimi onaylayan müdür, ertesi gün o süredeki işlemlerin raporunu kendi iş kutusunda görür; onaylayan ve denetleyen aynı kişi. Seçilmeyenler: "Muhasebe Müdürüne" (rapor her zaman Muhasebe Müdürüne); "SYS yedeğine". |

S2, S5 ve S6 personel eşlemesidir; ayrı karar numarası almaz, ROL-D39 (S-1 şablonu: sahip + yedek, şirket geneli
kapsam) uygulaması olarak şablonda işlenir. S2'deki çapraz yedek ROL-D31'deki MUH izinlerini yedeğe de verir; bu bir
rol içeriği değişikliği değildir, yedek MUH rolünü baştan alır (ROL-D39).

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ROL-D40 | GM+SYS kişisinin kendi acil erişim talebi (S1, S8; ROL-D23, ROL-D29, ROL-D4, ROL-D33, ROL-D34'ü uygular) | GM+SYS kişisinin (ROL-D33) kendi acil erişim talebini — örneğin SYS yedeğinin erişim talebini onaylamak için ROL-D34'te öngörülen süreli `identity.access.approve` erişimi — GM vekillerinden (ROL-D4, ROL-D35: Satış/Satınalma Müdürü, Finans Müdürü, Operasyon Müdürü, Muhasebe Müdürü rollerindeki GM vekilleri) herhangi biri onaylar. Talep eden kendi talebini onaylayamaz. Süreler ROL-D29'daki gibidir (varsayılan 4 saat, en çok 24 saat, süre bitince kendiliğinden kalkar). Bu karar ROL-D29'daki rapor alıcısı hükmünü bu durum için günceller. Bu acil erişimle yapılan işlemlerin ertesi günkü raporu GM'nin değil, talebi onaylayan GM vekilinin iş kutusuna düşer (ROL-D29'un rapor hükmü bu durumda böyle uygulanır). SYS yedeği bu talebi onaylamaz; SYS vekil olamaz kuralı (ROL-D4) sürer. | Acil erişim akışı (ROL-D29), ilk atama paketi (ROL-D30) |
| ROL-D41 | Açılış dosyalarının hazırlayıcı ve onaycı rolleri (S3, S4; ROL-D32, YOL-D51, SAT-D304'ü uygular) | (a) Cari açılış dosyasını Muhasebe Müdürü (MUHM; yedeği) hazırlar ve yükler (`counterparty.parties.create`), stok açılış sayımını Operasyon Müdürü (OPM; yedekleri) kaydeder (`inventory.opening-stock.record`); ikisini GM onaylar (ROL-D32 sürer). (b) Finans açılış bakiyelerini Finans (FIN) önerir (`finance.opening-balances.propose`), Finans Müdürü (FINM; yoksa GM) onaylar (`finance.opening-balances.approve`). (c) Açılış stok maliyeti dosyasını Muhasebe (MUH) hazırlar (`inventory.opening-cost.submit`); GM (`+`) veya hazırlayan değilse Muhasebe Müdürü (MUHM, `K`) onaylar (`inventory.opening-cost.approve`; taslaktaki öneriyle aynı). Her dosyada hazırlayan onaylayamaz (YOL-D51, SAT-D304). Rol–yetki taslağındaki mevcut önerilerle karşılanır; yeni izin veya taslak değişikliği gerekmez. | Açılış yükleme araçları (P2), ilk atama paketi (ROL-D30) |
| ROL-D42 | İki adımlı giriş (S7) | İlk canlı kullanımda iki adımlı giriş hiçbir kullanıcıya (Critical ve SYS sahipleri dahil) zorunlu tutulmaz. Sinan kararıdır; önerilen seçenek ("Critical ve SYS sahiplerinde zorunlu") seçilmedi. KIM-D3 (`SINAN_KARARLARI_2026-11-12_KIMLIK_VE_DENETIM.md`: 2FA şimdilik kimseye zorunlu değil, herkese isteğe bağlı) ile aynı yöndedir ve onu Critical/SYS sahipleri için de teyit eder. Uygulama ayrıntısı (geri alınabilir): zorunluluk sonra Ayarlar'dan değiştirilebilir. Bu karar `OPEN-013`'ü (production OIDC/SSO sağlayıcısı, MFA ve dış erişim politikası) kapatmaz; yalnız ilk canlı kullanımdaki MFA zorunluluğu tercihini kaydeder. | Kimlik/giriş politikası, Ayarlar; `OPEN-013` (referans) |

## Sınırlar

- Kişi–rol eşlemesi, kişi adları ve iletişim bilgileri bu dosyada ve depoda yer almaz.
- Bu kararlar hiçbir role, kişiye veya kullanıcıya izin vermez; grant ilk atama paketinde Sinan'ın açık paket onayıyla uygulanır (ROL-D30).
- ROL-D42 `OPEN-013`'ü kapatmaz; production kimlik sağlayıcısı ve dış erişim politikası açık kalır.
- Bu dosya kod veya rol–yetki taslağı değiştirmez; ROL-D36 taslak güncellemesi `docs/delivery/ROL_YETKI_TASLAGI_v1.md` v1.4.4'tedir.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
