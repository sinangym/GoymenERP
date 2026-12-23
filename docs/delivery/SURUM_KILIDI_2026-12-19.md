# Sürüm kilidi kaydı — 19 Aralık 2026, 20:18 (TSİ)

> **Bu belge bir tespit kaydıdır; karar değildir.** Hiçbir dalı dondurmaz, hiçbir merge, yetki ya da
> aktivasyon izni vermez. Dayanak: Sinan'ın 19 Aralık 2026 onayı (orkestrasyon oturumu, "Sürüm kilidi kaydı"
> kartı). Bağımsız denetimin (P15) "kapsam ve sürüm kilidi" görev kartının istediği ilk kayıttır. Denetim
> önerileri kullanıcı kararı sayılmaz; kaynak önceliği `AGENTS.md`'deki gibidir.

## 1. Okuma

- **Zaman:** 2026-12-19 17:18 UTC (20:18 TSİ).
- **Yöntem:** `git ls-remote`, GitHub API (pulls, activity, check-runs). Salt okunur.
- Bu kayıt için test koşulmadı, derleme yapılmadı, pin üretilmedi.

## 2. Kilitlenen sürümler

| Kayıt | SHA | Denetim kesiti | Durum |
|---|---|---|---|
| `main` | `ca8e2c6c978368757d06db7078b72c3fe6de09a4` | K01 | Denetim kesitiyle aynı. Son giriş: tren-12 → main (#1438), 16 Aralık 01:53 TSİ. Bu uçta zorunlu CI koşusu yeşil (koşu 49667945097, 32 iş) |
| `claude/tren-12` | `9e46ba41e7c2013e57a30f07142e5fca7c81ef60` | K02 | Denetim kesitiyle aynı; içeriği `main` ile özdeş |
| `claude/tren-13` (aday) | `507943f12443005ab258921eb249856eb6a6723d` | K03 | Denetim kesitiyle aynı. `main`'in 149 commit önünde, 123 dosya. `main`'e girmedi. Bu uçta CI koşusu yok |

`claude/tren-14` dalı yok.

## 3. Denetim kesitinden (16 Aralık) sonra GitHub'a gelen dallar

Hiçbiri `main`'e ya da bir tren dalına girmedi.

| Dal | SHA | Geliş (TSİ) | İçerik | PR |
|---|---|---|---|---|
| `claude/ai-exif-temizleme` | `27e8767222efc31d34030053063d3ec80e82eceb` | 19 Ara 19:58 | AI-D78: dış modele giden görselin meta verisi temizlenir (6 dosya; taban `71519ef4`) | Yok |
| `claude/ai-t6-belge-butce` | `3fe1f5e965d613ee4d313dd3074f50cea3863eb4` | 19 Ara 20:11 | AI-T6: belge okuyucunun dış çağrısı bütçe defterinden geçer (3 dosya) | #1467 (taslak, taban `claude/tren-13`) |
| `claude/koruma-uat-ip11` | `56af10a2db6e39bdeb8404cc947efa800ae8cc9c` | 19 Ara 20:15 | Kullanıcı kabul testi belgeleri: YOL-D164–D180 karar dosyası, kayıt şablonu, senaryo kartları (4 dosya; koruma kopyası) | Yok |
| `claude/ai-d87-yetki-takip` | `009db348016005b13dac5ea69a7fefa9585cc125` | 19 Ara 20:18 | AI-D87 takip çalışması; bekletmede, yarım | Yok |

## 4. Açık PR'lar (23; 20 taslak, 3 incelemeye hazır)

| PR | Durum | Taban | Baş SHA | Başlık |
|---|---|---|---|---|
| #760 | taslak | `main` | `a15e0fa665665061907f44df05179d4c7fafc305` | [K3] P03.2 exact13: nominal cut-sheet length in Product and Inventory v4 (application donor) |
| #1093 | taslak | `main` | `c8bbafa51da23179adc0210de30100768daf50c2` | feat(security-events): AI-2a güvenlik olay kanalı yazma tarafı (K3) |
| #1097 | taslak | `claude/ai2a-guvenlik-olay-kanali` | `eca20e3afdd905800fb2a48868cfb8e41297529f` | feat(security-events): AI-2b şirket güvenlik olayı okuma (K3, #1093 üstüne yığılı) |
| #1099 | taslak | `main` | `1d17f1011655a1b77955941e5d92766e51aea6f7` | feat(inventory): B-22a proof-bound transfer dispatch + plan/dispatch/get endpoints (K3, migration) |
| #1102 | taslak | `main` | `470e916c0af8d60a803ca4242aafb1378ba5ba86` | feat(finance): F-005 D1 resmî satış faturası kaydı (giriş + onay, maker≠approver) |
| #1109 | taslak | `main` | `c2f19ea069003e06cd1753af956bb3cde7962f2f` | feat(finance): API-30 kasa hesabı master (öner/onay/ret/liste) |
| #1150 | taslak | `claude/finans-api23-odeme-ters-kaydi` | `be5865e9d8069002de61a3074afa173e530b06aa` | [K3][Finans] #1095 P3 takip — FIN-T06 tarih kuralı, yarış sonrası replay testi, API-23 README |
| #1155 | taslak | `main` | `1bd4161c1adf9909edc71adda800aedf7375b725` | feat(uretim,stok): fiziksel stok reddinde reddedilen girdi çıkışı, etiket ve konum (SAT-D318, K3) |
| #1204 | taslak | `main` | `ae9d3ecbbe1ad7fbb003ada721c9e1199b0d893d` | docs(golden): adet/kg formül golden'ları (ALS-D119, SAT-D436, SAT-D438, SAT-D433) |
| #1205 | taslak | `main` | `5c02e6cebe3520d778f5253d64c8379c961ecb70` | docs(golden): adet/kg golden EK1 (SAT-D451–D461, ALS-D122–D124) |
| #1208 | taslak | `main` | `c2c41fcb19473a6a2944528888838a7f5fd42202` | docs(delivery): genel değerlendirme 2026-11-23 — modül, zincir ve özet analizleri |
| #1377 | taslak | `claude/tren-12` | `a95374dcd4660268f5234145c541b7edcf6b7f07` | [K2] H-4: çek listesi sütunları, filtreler, tutar+kalan footer'ı, giriş/çıkış bordrosu |
| #1439 | hazır | `main` | `f4054edae9388d62a3c05543d1c0eae577d61cb4` | docs(operations): canlıya geçiş runbook'u v1 (İP-10) |
| #1440 | hazır | `claude/tren-13` | `64db77c3bb69676fc7d653184510800c56df81ce` | H-3 günlük kasa/banka raporu (FNS-D204/D218/D219, K3) |
| #1441 | hazır | `claude/tren-13` | `f7bf9fc565cf44dfd128f836b3d46bf01baa41ef` | Virman dört göz onayı, ret ters kaydı ve döviz bozdurma (FNS-D208/D213/D215/D220–D223, K3) |
| #1450 | taslak | `claude/tren-13` | `5ddd1be7ef2a2bdf3df5e7cb93044a8f28a5b2aa` | İP-27 (1/6): Finans dokuz staged bildirim yayına alınır (K3) |
| #1451 | taslak | `claude/tren-13` | `a1d45aae76de0de175e465607bf1af404b8723d9` | İP-27 (2/6): Alış faturaları yedi staged bildirim yayına alınır (K3) |
| #1452 | taslak | `claude/tren-13` | `e654b841fbc677083bfdd2cc35dc273e6978aa02` | İP-27 (3/6): Muhasebe stok maliyeti on ekran yayına alınır (K3) |
| #1453 | taslak | `claude/tren-13` | `06c4545539b0d152e5aab37473d3aa323e618996` | İP-27 (4/6): Fason teslim, plan aşımı ve üretim yeniden açma yayına alınır (K3) |
| #1454 | taslak | `claude/tren-13` | `d0d03c83881719d753ccaac51e103aef0d6235c2` | İP-27 (5/6): Muhasebe kurulumu, ters kayıt ve eksik GET okuma servisi (K3) |
| #1455 | taslak | `claude/tren-13` | `4c869f0a886d0ac555e63dbbb6c476fcd19443f9` | İP-27 (6/6): Ayarlar ve Cari hesap bağlama yayına alınır (K3) |
| #1466 | taslak | `claude/tren-13` | `d25d8517db0a7abaa52f79e3a10926646673105b` | Sinan kararları 16 Aralık AI Dijital Ekip EK3: AI-D100 (planlama bütçe kalemi), EK2 yazım notları |
| #1467 | taslak | `claude/tren-13` | `3fe1f5e965d613ee4d313dd3074f50cea3863eb4` | [K3] AI-T6: belge okuyucunun dış çağrısı bütçe defterinden geçer [tren-13] |

## 5. Bu kayıtla doğrulanmayanlar

- **Kurulu sürüm:** hiçbir ortamda kurulu paket ya da sürüm görülmedi.
- **Aday dalın CI'ı:** `claude/tren-13` ucunda (`507943f1`) CI koşusu yok; tam CI tren → main adımında koşar (GOV-D8, GOV-D9).
- **Yerel çalışma kopyaları:** iki yerel geliştirme bilgisayarı okuma anında çevrimdışıydı; içerikleri doğrulanmadı.
- **Bulut oturumlarındaki diğer gönderilmemiş işler:** yalnız oturum kayıtlarından bilinenler listelendi; kap içerikleri incelenmedi.
- **3. bölümdeki dalların içeriği:** yalnız dosya listesi ve commit kimliği okundu; derleme, test ve review bu kaydın kapsamı dışındadır.

## 6. Takvim kaydı (bilgi)

Issue #1189, yorum 7871291061 (19 Aralık 2026): kod kesimi 25 Aralık akşamı; prova-2 26–27 Aralık. Bu belge takvimi
değiştirmez; yalnız okuma anındaki kaydı not eder.

## 7. Güncelleme kuralı

Yeni bir kesit gerektiğinde bu dosya değiştirilmez; yeni tarihli bir `SURUM_KILIDI_<tarih>.md` dosyası eklenir.
