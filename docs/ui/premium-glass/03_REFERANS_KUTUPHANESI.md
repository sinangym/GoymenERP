# 03 — Global tasarım referans kütüphanesi

> **Araştırma belgesi — karar değildir.** Tam tablo (58 referans; idiom, güçlü/zayıf yön, teknik temel, lisans, ERP uygulanabilirliği, A–E sınıfı) ve alıntıların tamamı: `research/design-references.md` (İngilizce, kaynak URL'leriyle).

## 1. Erişim durumu (dürüst kayıt)

Bu oturumun ağ izin listesi kısıtlıdır. **Birinci elden okunan:** Apple HIG (Materials, Accessibility, visionOS Windows/Ornaments/Eyes), WWDC25 "Meet Liquid Glass" dökümü, Apple Liquid Glass geliştirici belgeleri; Microsoft Fluent Acrylic/Mica belge kaynakları (GitHub); IBM Carbon site kaynağı (tema, renk, hareket, tablo); Material 3 hareket token'ları (Flutter `motion.dart`); Siemens iX README; MDN tarayıcı uyumluluk verisi (8.1.12, 3 Aralık 2026) ve npm lisansları.

**Ağ tarafından engellenen (yalnız arama özetleri, "via search" işaretli):** learn.microsoft.com, m3.material.io, MDN sitesi, caniuse, web.dev, w3.org, nngroup.com, axesslab.com, carbondesignsystem.com, SAP, Atlassian, Ant Design, Vercel, Linear, Stripe, Codrops, Awwwards, Godly, Land-book, Dribbble, Behance, Mobbin, Refero. Galerilerin giriş duvarı test edilemedi; hiçbir galeri ekran görüntüsü incelenmedi.

**Belirlenemeyen:** "xiaobima", "ShipRadar", "Systems that hold up" ve "We build systems, not just software" ifadeleri — her biri için iki arama yapıldı, özgün proje/stüdyo bulunamadı (zayıf, doğrulanmamış eşleşme: Anika Labs). Videonun kendisi veya bağlantısı verilirse yeniden araştırılabilir.

## 2. Kurumsal cam kuralları (R1–R13, kaynak alıntılı)

| # | Kural | Kaynak | Göymen karşılığı |
|---|---|---|---|
| R1 | Cam gezinme/kontrol katmanıdır, içerik değil; tablo görünümü yanlış yer | Apple HIG Materials, WWDC25-219 | Tablo, form, KPI değeri, grafik alanı, belge önizlemesi **asla** cam değil |
| R2 | Cam geçici yüzeyler içindir; kalıcı bölme panelleri opak | Fluent Acrylic | Sabit menü renk tonlu opak; yalnız kayan overlay cam |
| R3 | Cam üstüne cam yok; yan yana cam paneller yok | WWDC25, Fluent | Yığılma yolunda tek blur |
| R4 | Az kullan, yalnız en önemli kontrollerde | Apple, NN/g | ≤ 3 görünür blur, ≤ ~%15 alan (`ASSUMPTION`) |
| R5 | Buzlu (regular) varsayılan; şeffaf (clear) yalnız medya üstünde | Apple | Clear cam yasak |
| R6 | Renk içerik katmanında; yalnız birincil eylem renklenir; cam üstünde vurgu renkli metin yok | WWDC25, Fluent | Kabuk nötr; marka rengi yalnız ana eylem + odak halkası |
| R7 | İçerik içinde yükseklik ton/opak katmanla, blur'la değil | Fluent Mica, Carbon, M3, Atlassian | `sunken/base/raised/overlay` yüzey ölçeği |
| R8 | Zorunlu opak yedek (şeffaflık kapalı, pil tasarrufu, zayıf donanım, yüksek kontrast) | Fluent, Apple | Uygulama içi "Saydamlığı azalt / Performans modu" + medya sorguları |
| R9 | Kaydırılan içerik üstünde kenar efekti, tam blur değil | Apple, Linear | Yapışkan başlıkta gradyan solma |
| R10 | Hareket varsayılan "üretken" (productive), nadiren "etkileyici"; azaltılmış hareket yolu | Carbon, M3, Apple | Carbon eğrileri motion token'ı; blur canlandırılmaz |
| R11 | Saydam üstünde kontrast en kötü arka plana göre | WebAIM, Axess Lab, Apple | Metin taşıyan cam ≥ ~%72 opak (hesap tablosu `research` §3 R11) |
| R12 | Yüzen kontrollerde hover/odak, içerikten dar ve görünür kalır | Apple visionOS Eyes/Ornaments | Toplu işlem çubuğu, dock |
| R13 | Endüstriyel ekran: gri taban, renk yalnız istisna | ISA-101 | Üretim/lojistik canlı panoları opak düşük doygunluk |

## 3. En uygulanabilir 15 referans

| # | Referans | Neden | Sınıf |
|---|---|---|---|
| 1 | Apple HIG Materials + WWDC25 "Meet Liquid Glass" | "Kontrollü Liquid Glass"ın çekirdek kuralları | B |
| 2 | Fluent Acrylic + Mica | Geçici yüzey kuralı, tam opak yedek listesi, "bir kez örnekle" tekniği | A/B |
| 3 | IBM Carbon (tema katmanları, hareket, tablo, veri görselleştirme) | Repo ile aynı yazı ailesi (IBM Plex); doğrudan taşınabilir değerler | A/B |
| 4 | SAP Fiori (Horizon, Overview Page kartları, Object/Dynamic Page, yoğunluk) | ERP'ye özgü sayfa kalıpları; kurumsal bento'nun atası | B |
| 5 | Siemens iX (MIT) | Endüstriyel tasarım sistemi, tam koyu tema; üretim/lojistiğe en yakın alan | B/C |
| 6 | Linear — "How we redesigned the Linear UI" | Üç tema değişkeniyle (LCH) premium kurumsal görünüm; 1.184 sabit rengi yeniden token'lamanın planı | B |
| 7 | Linear — iOS Liquid Glass uygulaması | Gerçek dünyada **kontrollü** Liquid Glass: kenar blur'u ve kontrast konturu var, kırılma yok | B |
| 8 | Atlassian yükseklik yüzeyleri | Dört seviyeli yüzey adlandırması | A |
| 9 | Vercel Geist materyalleri | Yüzey/yüzen katman ve yarıçap kademeleri | B |
| 10 | Material 3 hareket token'ları + tonal yüzeyler | Doğrulanmış süre/eğri ölçeği | A/B |
| 11 | ISA-101 HPHMI | Üretim panoları için renk disiplini | B |
| 12 | Palantir Blueprint | Yoğun masaüstü veri arayüzü desenleri | C |
| 13 | Josh Comeau backdrop-filter + web.dev | Standart, tarayıcılar arası buzlu cam tekniği | B |
| 14 | NN/g glassmorphism + Liquid Glass eleştirisi, WebAIM, Axess Lab | Kabul ölçütleri ve iOS 26'da başarısız olanların listesi | A |
| 15 | Ant Design Pro / ProComponents | Yoğun arka ofis etkileşim yapıları (sorgu formu + tablo + araç çubuğu) — kütüphane olarak değil | C |

Diğer sistemler (Material 3 bileşenleri, shadcn/ui, Radix, Base UI, Magic UI, Aceternity, React Bits, 21st.dev, Motion, GSAP, Three.js, Spline, LottieFiles) `08_YENIDEN_KULLANIM_MATRISI.md`'de sınıflandırıldı.

## 4. Tasarım anlayışlarının ERP'ye uygulanabilirliği

| Anlayış | ERP'de yeri | Not |
|---|---|---|
| Premium Enterprise | Bütün sistem | Sakin yüzey, net hiyerarşi, tutarlı token |
| Spatial UI | Yönetici ekranı, AI paneli | Yüzen pencere, dock, katman derinliği |
| Glassmorphism | Kabuk ve geçici yüzeyler | R1–R11 sınırları içinde |
| Liquid Glass | Dock/ana eylem (Lab), sunum | Kırılma yalnız Chromium → üretimde yok |
| Bento Grid | Yönetici ve analiz panoları | Opak/tonlu kartlar, tek arka plan |
| Data Intelligence | Analiz ekranları, iş kartları | Yalnız gerçek sunucu verisi (`07`) |
| Modern Minimalism, Editorial | Detay sayfaları, raporlar | Tipografi ölçeği, boşluk ritmi |
| Gradient Mesh | Ambient arka plan | Statik, önceden bulanıklaştırılmış |
| Luxury Corporate | Bordo tema | Marka kararına bağlı |
| Creative Cinematic, Kinetic Typography, Scrollytelling, 3D | Kurumsal tanıtım, giriş/marka açılışı | İş ekranlarında **yok** |
| Motion Design | Her yerde, amaçlı ve kısa | `05` §8 |

## 5. Kaçınılacak anti-desenler (özet)

İçerik katmanında cam; N adet blur'lu kart; düşük opaklıklı "Dribbble camı" (`rgba(255,255,255,.1)` + 20 px blur); cam üstünde vurgu/bağlantı metni; her şeyi renklendirmek; uzun kaydırılan tablo üstünde büyük `backdrop-filter`; blur yarıçapını canlandırmak; `@supports (backdrop-filter: url(#f))` testine güvenmek; üretimde SVG kırılma kütüphanesi; yalnız işletim sistemi erişilebilirlik ayarına güvenmek; içeriği örten yüzen cam; iş ekranında pazarlama idiomları; operasyon ekranında gökkuşağı KPI kutuları; aynı hiyerarşide yoğunluk karıştırmak; Apple Design Resources varlıklarını web ERP'de kullanmak (lisans Apple platformu maketleriyle sınırlı).
