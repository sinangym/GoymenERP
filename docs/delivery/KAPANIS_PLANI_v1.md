# GöymenERP — Kapanış ve canlıya geçiş planı v1 (2 Aralık 2026)

**Amaç:** `GEREKSINIM_IZLENEBILIRLIK_v1.md` raporundaki 259 açık satırı (143 KISMI, 24 YOK, 25 karar, 36 insan kapısı, 31 ertelenen) kapatmak ve GDC'yi gerçek rollerle işletme kabulünden geçirip canlıya almak.

**Dayanak:** `docs/decisions/SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md` (95 soru, YOL-D55–D75, KIM-D60–D71, FNS-D132–D143, ALS-D136–D139, SAT-D480, URT-D113–D114, KLN-D121–D123, ROL-D28–D30, AI-D60–D61) ve önceki kararlar. Bu plan karar üretmez; açık nokta `NEEDS-SINAN` olarak Issue #1189'a yazılır.

**Takip kuralı:**
- Her iş paketi (İP) bir durum taşır: `BEKLIYOR` · `TASARIM` · `KODDA` · `PR` · `MAIN` · `KABUL`.
- Her PR açıklaması hangi İP ve hangi izlenebilirlik satırlarını kapattığını yazar; merge'den sonra §7'deki tablo aynı PR'da veya izleyen doküman PR'ında güncellenir.
- Sinan'dan beklenen veriler §5'te; gelmeyen veri, bağlı İP'yi `BEKLIYOR` tutar ama diğerlerini durdurmaz (YOL-D57).
- Kod kuralları değişmez: K3'te iki bağımsız exact-head review, gerçek SQL kanıtı, insan kapıları (AGENTS.md).

## 1. Fazlar

| Faz | İçerik | Çıkış koşulu |
|---|---|---|
| A — Pilot ön koşulları (GDC) | İP-01…İP-12, İP-14…İP-20, İP-24 | Prova-1'i koşturacak kod, şablonlar ve araçlar `MAIN`'de; Sinan verileri (§5) geldi |
| B — Prova ve UAT | Prova-1 → eşleme düzeltmesi → prova-2 → UAT (İP-25) | YOL-D67 kabul ölçütü |
| C — Canlıya geçiş | Delta, cutover (YOL-D64), 2 hafta destek | Sinan'ın canlı kararı (insan kapısı) |
| Paralel | İP-13 (P5), İP-21, İP-22, İP-23 (e-Belge temeli, kapalı bayrak) | Bayrakla, kabulden sonra açılır (YOL-D58) |
| Sonra | 13 haftalık nakit planı (FNS-D135), Dalga 2–6 (YOL-D63), GSP/GIN (YOL-D56) | — |

## 2. İş paketleri

Tür: K1/K2/K3 (AGENTS.md), DOC (doküman), SINAN (insan kapısı/veri).

### Açılış ve canlıya geçiş

| İP | Kapsam (izlenebilirlik satırları) | Dayanak | Tür | Bağımlılık | Kabul |
|---|---|---|---|---|---|
| İP-01 | Stok açılış partisi P2-b (PR #1212) | YOL-D51, YOL-D54, DEC-MIG-001 | K3 | — | İki K3 review, yeşil CI, Faz 0, makbuz |
| İP-02 | Yarım parti: engelli satır okuması, gerekçeli satır çıkarma, ön yüz; review P3'leri (yarış testinde kaybedenin `stale` alması, gönderme/karar bekleyen anahtar deposu, CSV RFC 4180 sıkılaştırması) | YOL-D55, YOL-D61 | K3 | İP-01 | Gerçek SQL: çıkarma, replay, şirket ayrımı; Vitest |
| İP-03 | P2-c cari açılış partisi (3 PR: temel + servis + ön yüz); vergi dairesi alanı; entegrasyon kodu yazma yolu ("Muhasebe programı (Mikro) cari kodu" önerisi) (P20-9, D3-3, P33-03) | KIM-D60–D62, KIM-D65, YOL-D61 | K3 | İP-01 | P2-c tasarım ve plan ayrıntısı P2-c PR'ında `ACILIS_VERISI_TASARIMI_v1`'e eklenir; create/link/ret/şube/yabancı SQL kanıtı |
| İP-04 | P2-d kasa, banka ve kredi açılış partisi (P20-9) | YOL-D51, FNS-D124–D127 | K3 | İP-03 | Mizan karşılaştırması |
| İP-05 | P2-e açık fatura bazlı açılış: alacak mevcut yol, tedarikçi borcu yeni yol (P20-9, D3-3) | YOL-D52 | K3 | İP-03 | Yaşlandırma ve vade açılış kalemlerini görür |
| İP-06 | P2-f çek/senet portföyü açılışı + ciro, kendi çekimiz, iade (P18-9) | YOL-D53, FNS-D134 | K3 | İP-03 | Tek hareket, ters kayıt SQL kanıtı |
| İP-07 | Geç devir penceresi: süreli, açılış tarihli, "geç devir" işaretli, onaylı (bütün açılış araçları) | YOL-D58 | K3 | İP-02…06 | Pencere kapanınca ret testi |
| İP-08 | Mizan↔alt defter mutabakat aracı, günlük fark raporu, açıklanamayan farkta yazma yolunu durduran mekanizma, şirket/rol kapsamlı genel bayrak (P33-10, P33-13, P33-14, P33-15, D96-3, P20-10, P20-11) | YOL-D58, YOL-D64, FNS-D139 | K3 | İP-03…06 | Fark 0 kabul raporu; durdurma testi |
| İP-09 | Restore sonrası outbox/inbox replay aracı ve tatbikat betiği; OpenTelemetry metrik/iz, sağlık kontrolü, Grafana/Prometheus/Loki ve yedek alarmı (P33-07, P33-08, P33-09, U31) | YOL-D64, YOL-D65, DEC-TEC-009 | K3 + DOC | Ortam (SINAN) | Tatbikat kaydı: RPO 15 dk / RTO 4 saat |
| İP-10 | Runbook: prova-1, eşleme düzeltmesi, prova-2, UAT, delta, cutover, destek; sahipler; geri dönüşte dış etkileri uzlaştırma prosedürü; geçici istisna kaydı (iş kutusu) (P33-02, P33-06, P33-11, P2-3) | YOL-D56, YOL-D64, YOL-D66 | DOC + K2 | İP-08 | Prova-1 runbook'la koşar |
| İP-11 | UAT kayıt şablonu ve senaryo kartları (U01–U32, AT-001…070 eşlemesi; şirket, rol, kaynak kimliği, etki, tarih) (P34-01, P34-02, P3-2) | YOL-D67 | DOC | — | §6 |
| İP-12 | Kalite kapıları: yeni Python testlerini CI'a bağlama (opening_reconciliation, production_migration_package, backup_restore_verifier, delivery_reference_catalog); paket JSON ve referans kataloğunu `main`'e göre tazeleme; MAL/MKS/VAR/EB numara eşleme tablosu (P32-02, P37-02, P2-2) | AGENTS.md 22 Ekim kuralı | K3 (`.github`) + DOC | — | İki review, GitHub-hosted doğrulaması |

### Operasyon

| İP | Kapsam | Dayanak | Tür | Bağımlılık | Kabul |
|---|---|---|---|---|---|
| İP-13 | Normal satış sevkinde fiilî araç çıkışı ayrı olay + e-İrsaliye kanıt kapısı (P17-11, P21-6, U23, D152-1) | W3-LOJISTIK/EXIT-EVIDENCE | K3 | — | Çıkış olmadan kanıt kapısı kapalı |
| İP-14 | Satınalma ekranları: zorunlu amaç kaldırma + muhasebe varsayılanı/kuyruk; talepten sipariş; karma sipariş üyelik ve onay önizlemesi; satır kapatma/yeniden açma; fatura bekleyen kabul listesi (değerlenmiş); mal bekleyen fatura kuyruğu; belirsiz kart bekleme alanı; "Makine/ekipman" metni (P12-02, P12-03, P12-08, P12-12, P13-02, P13-03, P13-07, P13-08, D115-3, U06) | ALS-D137, ALS-D138, ALS-D139, FNS-D137, ROL-D26 | K2/K3 | — | Persona testleri |
| İP-15 | Gider ve onay: sarf/bakım/depo ve yatırım onay rotaları + limitler; rutin gider sözleşmesi + tolerans; çalışan masraf beyanı ve iş avansı; karma siparişte satır bazında onay (ALS-D129); avans ödeme ve proforma (ALS-D50); masraf merkezi/proje boyutu; demirbaş/sabit kıymet kartı (P8-2, P8-3, P8-14, P12-04, P12-06, P12-10, P13-05, P13-06, P18-13, P10-06, P19-11, P15-08, D3-4, D67-2) | ALS-D136, FNS-D142, FNS-D143, YOL-D72 | K3 | Ayrıntı kuralları için `NEEDS-SINAN` (YOL-D72 Sınırlar) | Limitler Ayarlar'da, sabit yok |
| İP-16 | Cari: taslak + tamamlık kapısı; IBAN ekleme/değiştirme/pasife almada CARI-DEC-004 talep + onay akışı (kodda bugün tek izin) ve bekleyen ödeme önerisinde uyarı; yabancı kimlik ve belge anında yer tutucu; grup mutabakatı ekranı; basit konsolidasyon raporu (P10-11, P10-13, P10-14, P10-15, P10-08, P22-12, U02) | KIM-D63–D65, CARI-DEC-004, FNS-D132, FNS-D133 | K3 | İP-03 | Belge/ödeme kapısı SQL kanıtı |
| İP-17 | Finans/muhasebe: fiş yetkisi ve limit; kontrol hesabı koruması + gerekçeli istisna; Mikro aktarım dosyası ve fiş no geri yazımı; şirket bazlı hesap eşleme tablosu; miktarlı mali sınıf virmanı (kg + adet, fiziksel/cari etkisiz; MUH hazırlar, MUHM onaylar); leasing eşlemesi; "resmî defter değildir" ibaresi (P19-3, P19-9, P19-12, P20-6, P20-7, P20-8, P21-10, P14-03, P14-07, U10, P26-6, D53-1) | FNS-D136, FNS-D138–D141 | K3 | Mikro örnek dosyası, eşleme tablosu (SINAN) | Fark raporu 0 |
| İP-18 | Ürün/birim: aile tanım taslağı araştırması ve yayın akışı; uzun ürünlerde çift stok miktarı (kg + adet/metre) tamamlanması; kartta varsayılan satış birimi + siparişte satır bazında değiştirme; fatura sipariş satırının biriminde (adet fiyatlıda sevk adedi, kg fiyatlıda kantar kg'ı). Kod tespiti: satış faturası bugün sipariş satırının biriminde kesiliyor (fiyat birimi = sipariş birimi şartı, `SalesInvoiceService`); aile politikası ise ilk yolda yalnız kg→kg'ye izin veriyor (`ProductFamilyRequirementPolicyV2`), uzun ürün aileleri için adet/metre satış yolu ve sevkte çift miktar eklenecek; kaynak planında temel birim; teorik metre; DEC-PRD-007 dar uzlaştırmasının kodu; ortak gruplu arama; ortak mali kalem kataloğu; eşleme önceliği 1–4 (P11-02…P11-11, P15-03, P15-05, P32-04, U03) | KIM-D66–D68, SAT-D480, KIM-D44–D46 | K3 + DOC | Aile taslağı onayı (SINAN) | Stok uygunluğu 503 yerine gerçek cevap |
| İP-19 | Üretim/fason/stok: satış iptalinde planlayıcı işi; sahip değişimi kaynak belgeyle (belgesiz düzeltme yok, ters belge); giden fasonda kalan + gerekçeli fire; gelen fasonda müşteri malı girişi; şirketler arası transfer engeli testi; iş merkezi duruş kaydı ve yük görünümü; tek paso + yeniden işleme; emir maliyeti etiketi (P16-3, P16-9, P16-11, P17-1, P17-4, P17-5, P17-7, P17-17, P20-2, U21–U22) | URT-D113, URT-D114, KLN-D121–D123 | K3 | — | Zincir SQL/tarayıcı kabulü |
| İP-20 | Yetki: 16 rolü 7 grupta gösterme; çok şirketli atama, şablon kopyalama/yayımlama tek işlem; önizlemede kaldırılan erişim, kendi kaydını onaylama riski, onaycısı olmayan iş, hassas veri ve SoD uyarısı; acil erişim; tek onaylı ilk atama paketi; persona-negatif görünüm testleri (dışa aktarım, AI, URL); ayrılan personelin oturum/iş/bildirim/indirme/AI kapanışı (P6-2, P7-1, P7-2, P7-4, P7-5, P7-7, P7-12, P9-1, P9-5, P9-8, P9-11, P5-2, P5-3, P11-13) | ROL-D28–D30, ROL-D23 | K3 | Q-PEOPLE (SINAN) | Negatif testler yeşil |
| İP-21 | Raporlama/Work/UI: operasyon listelerinde dışa aktarım ve kayıtlı görünüm; Raporlar menü grubu; satınalma/lojistik/üretimde durum eksenleri; İşlerim dört görünüm; dört proaktif uyarı ailesi; tekilleştirme kaynakları; yönetim görünümleri (ciro/tahsilat, nakit riski); WP14/P4 tarihli pozisyon; plan üstü sevk reddi metni; Cari 360 risk doğrulaması; listede ortak özet etiketi (P22-2…P22-8, P25-13, P5-1, P5-5, P29-1, P29-2, P29-7, P29-8, P26-7, D171-1) | YOL-D69–D71 | K2/K3 | — | Ekran envanteri |
| İP-22 | AI: AI-D59 üç Work komutu; AI-D60 zamanlı çağrı kilit dışı + başarısız/tekrar sor; prompt enjeksiyonu eval maddesi; taslak pasifleştirme (90 gün); gizli veri sınıflandırması; taslak süre ölçümü; yeni araçta otomatik kapatma; rol bazlı AI araçları; C3 kapsam önizlemesi (P27-6, P27-7, P30-1…5, P31-8, P31-9, P31-11, P31-13, P31-15, D53-2) | AI-D59–D61, AI-D53 | K3 | AI sağlayıcı (SINAN) | AI canlıda kapalı kalır; test ortamında anahtar girilince açılabilir (YOL-D68) |
| İP-23 | e-Belge temeli: durum modeli, ham kod, ETTN tekilliği, test sağlayıcısı, giden kuyruk/sorgu, gelen kutusu sözleşmesi, imzalı XML arşivi, ayar şeması (D27-1, D30-1, D30-2, D31-1, D31-2, D32-1, D33-1, D33-2, D34-1, D34-2, D35-1, D36-1, D36-2, P21-4, P21-8, P21-9, P13-13) | YOL-D73, YOL-D74, YOL-D14 | K3 | Entegratör seçimi adaptör için (SINAN) | Test sağlayıcısıyla uçtan uca |
| İP-24 | Sinan teslimleri ve veri toplama: S-1 kişi–şirket–rol–yedek şablonu ve kurulum formu, S-2 ürün aile taslağı, S-3 Mikro/leasing eşleme şablonu, S-4 BT istek listesi, S-5 entegratör/AI karşılaştırması, S-6 on-prem izleme notu, S-7 limit/eşik formu, S-8 YOL-D72 ayrıntı soruları, S-9 tarih/kişiler (§5) (P6-1, P7-10, P9-9, P9-11, P10-03, P32-03, P32-04, P35-20, P36-01..12, Q-PEOPLE, Q-SETUP, Q-UNITS, Q-MAPPING, Q-LEASING) | YOL-D50, ROL-D30, KIM-D66–D71, FNS-D140–D141 | DOC + SINAN | — | Sinan onayı |
| İP-26 | Kalite takipleri: #1209/#1210/#1212 review P3 notları; genel "silme yok" guard testi (P4-9); 64 akışın revizyon kuralı doğrulaması (P8-15); dört özgün görselin sistem eşlemesi (D132-1) | — | K1/K2 | — | — |

## 3. YOK satırları için araştırma sonucu uygulama yaklaşımı

| Satır | Yaklaşım | İP |
|---|---|---|
| P6-2 | Plan s.5 tablosundaki 7 grup (Yönetim, Satış, Satınalma, Operasyon, Finans, Muhasebe, Sistem) ile mevcut 16 şablonu eşleyen salt gösterim katmanı; izin modeli değişmez | İP-20 |
| P7-5 | Atama önizlemesine üç alan: kaldırılan erişim, aynı kaydı hazırlayıp onaylama riski, onaycısı kalmayan iş türü; SoD uyarı listesi (ROL-D28) | İP-20 |
| P13-06 | Masraf beyanı belgesi + çalışan adına açık kalem (Finans), yönetici onayı Work'te | İP-15 |
| P17-7 | Kaynak belgenin onay olayına bağlı sahip değişimi komutu; fiziksel hareket yok | İP-19 |
| P20-4 | Dalga 3 maliyet dağıtımında (YOL-D63); ALS-D80 kapsamında kg anahtarı önerisi o dalgada sorulur | Dalga 3 |
| P20-7 | Mikro aktarım satırı durumları: hazır, dosyada, Mikro'da (fiş no), reddedildi | İP-17 |
| P21-4, P21-9, D27-1, D31-2, D32-1, D33-2, D36-1 | Sağlayıcıdan bağımsız e-Belge katmanı (YOL-D73/D74); UBL entegratörde | İP-23 |
| P24-3 | Dijital fabrika şeridinde ölçüm verisi sözleşmesi taslağı (YOL-D60) | Paralel şerit |
| P32-02 | Belgelerdeki MAL/MKS/VAR/EB kimliklerini mevcut iş kimliklerine bağlayan eşleme tablosu; yeni numara üretilmez | İP-12 |
| P33-06, P33-09, P33-11, P33-14, P33-15 | İP-10, İP-09, İP-10, İP-08, İP-08 | — |
| P34-01, U06 | UAT kayıt şablonu (İP-11); mal bekleyen fatura kuyruğu (ALS-D137, İP-14) | — |
| D115-3 | Geçici "Makine/ekipman" metin alanı (ALS-D139) | İP-14 |
| D156-1 | 13 haftalık nakit planı, ilk kullanımdan sonra (FNS-D135) | Sonra |

## 4. Kısmi ve kodda-eksik satırların kapanış kuralı

- KISMI satırlar §2'deki İP'lere veya aşağıdaki ek eşlemeye bağlıdır. Satır, ilgili İP `MAIN` olduğunda "KODDA" sayılır; UAT senaryosu geçince "KABUL" olur.
- Ek eşleme (§2 tablolarında adı geçmeyen satırlar):

  | Satır | Bağlandığı yer |
  |---|---|
  | P4-2 | İP-17 (Mikro aktarımı), İP-23 (e-Belge); makine gateway YOL-D60 şeridi |
  | P5-4, P32-08, D112-2 | İP-25 (gerçek rollerle uçtan uca kabul), İP-11 senaryo kartları |
  | P7-10 | İP-24 (S-1, ilk kurulum dosyası) |
  | P9-12 | İP-20 + İP-25 (test kullanıcılarıyla rota/çift rol/iptal); MFA OPEN-013 açık |
  | P19-4, P19-5 | İP-14 (ALS-D138 varsayılan amaç; FNS-D137 fatura bekleyen kabuller raporu) |
  | P20-5, A-01 | Dalga 3 maliyet dağıtımı (YOL-D63) |
  | P25-12 | YOL-D75: ERP satış faturası PDF'i yapılmaz; sipariş onayı/proforma/irsaliye önizleme PDF'i İP-21 |
  | P28-1..2 | İP-12 (paket ve referans kataloğu tazeleme) + İP-11 |
  | P28-5 | Bu plan (İP-01…İP-26) |
  | P32-06, P32-09, D3-2 | İP-17 + İP-18 (+ D3-2 için İP-15) |
  | P32-11 | İP-02…İP-11 ve İP-25 |
  | P32-16 | İP-18 + İP-25 (TCMB bayrağı test ortamında, YOL-D68); OPEN-004/OPEN-012 açık |
  | P35-20 | İP-24 (S-7 limit/eşik/tolerans formu) |
  | D53-3 | İP-15 (demirbaş/sabit kıymet kartı, YOL-D72) |
  | D96-4, D110-1 | `SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI` (YOL-D56–D60) — karar verildi |
  | P10-18 → KIM-D63 (İP-16); P11-12 → KIM-D67 (İP-18); P21-3 → YOL-D74 (İP-23); P24-2, P24-5, D86-5 → YOL-D60 (paralel şerit); P28-6 → YOL-D63; P32-10, P33-05 → FNS-D138 (İP-17); P33-16 → YOL-D64 (İP-10); D180-2 → FNS-D136 (İP-17); P30-7,9 → YOL-D70 (İP-21) | Kararı bu turda verilen KARAR-GEREKLI satırları |
  | P36-01..12 | İP-24 (S-1…S-5: Q-MAPPING, Q-UNITS, Q-PEOPLE, Q-LEASING, OPEN-016, OPEN-014) ve Dalga 3 (ALS-D80) |
- Kodda ve testte olup kabul kanıtı eksik satırlar (P3-2, P8-15, P14-06, P14-11, P15-02, P16-8, P17-6, P17-8, P25-4, P25-10, T2-01, T2-02, U16–U22, U31) yeni kod istemez; İP-11 senaryo kartlarına ve İP-25 UAT'ye bağlanır.
- Kararla dalga sırasına bırakılan ertelenmiş satırlar (P2-6, P10-07, P14-08, P14-09, P16-13, P17-18, P19-17, P20-3, P21-12, P23-1…6, P24-1, P28-3…4, P30-6, D3-1, D28-1, D35-2, D67-5…8, D112-8, D166-1, A-01) YOL-D63'e göre izlenir.

## 5. Sinan'dan beklenenler ve Claude'un hazırlayacağı teslimler

| No | Teslim (Claude hazırlar) | Sinan'dan beklenen | Bağlı İP |
|---|---|---|---|
| S-1 | Kişi–şirket–rol–yedek–Critical şablonu (16 rol, 7 grup, SoD ve onaycı kontrolleri) + şirket kurulum formu | Doldurma ve onay (Q-PEOPLE, Q-SETUP, YOL-D50) | İP-20, kurulum |
| S-2 | Ürün aile tanım taslağı: 14 ürün maddesi (19 ERP ailesi, KIM-D69) için alanlar, çelik kaliteleri, kaplama türleri, renkler, ölçü aralıkları, standart kg/m ve kg/adet tabloları (KIM-D66) | Üretim/satış düzeltmesi, onay ve yayım | İP-18, P2-b gerçek uygulama |
| S-3 | Mikro hesap eşleme şablonu (şirket bazlı alt hesaplar, 150–153, 7/A gider kalemleri) ve leasing eşleme şablonu | Muhasebe ve mali müşavir doldurur/onaylar (Q-MAPPING, Q-LEASING) | İP-17 |
| S-4 | BT'den istenecekler listesi: Mikro sürümü ve örnek içe aktarım dosyası, Mikro stok kartı/cari dışa aktarımı, sunucu ve VPN bilgisi | BT teslimi (Q-MIKRO) | İP-17, İP-18 |
| S-5 | e-Belge entegratörü ve AI sağlayıcı karşılaştırma/soru listesi | Seçim, sözleşme, anahtar (OPEN-016, OPEN-014/020) | İP-23, İP-22 |
| S-6 | On-prem izleme ve yedek kurulum notu (OpenTelemetry, Grafana/Prometheus/Loki, NAS + dış kopya) | Ortam kurulumu (insan kapısı) | İP-09 |
| S-7 | Onay limitleri ve eşik değerleri formu (ALS-D136, FNS-D136, YOL-D70, FNS-D135 tamponu, KIM-D63) | Değerleri Ayarlar'a girme | İP-15, İP-17, İP-21 |
| S-8 | YOL-D72 kalemleri için ayrıntı soruları (satır onaycısı, avans mahsubu, masraf merkezi listesi, sabit kıymet alanları) | Cevaplar | İP-15 |
| S-9 | Kesin açılış tarihi, destek nöbet listesi, UAT takvimi | Tarih ve kişiler (YOL-D64, YOL-D67) | İP-10, İP-25 |

## 6. Gerçek rollerle uçtan uca işletme kabulü (UAT) planı — İP-25

**Ön koşullar**
1. Test ortamı: şirket sunucusunda canlıdan ayrı veritabanı ve adres, VPN ile erişim (YOL-D65, Sınırlar). Hazır bütün bayraklar açık (YOL-D68); e-Belge test sağlayıcısında, Mikro aktarımı ayrı klasöre, e-posta test kutusuna.
2. Veri: prova-2'de yüklenen GDC verisinin kopyası (YOL-D67).
3. Kullanıcılar: Sinan'ın doldurduğu şablondan (S-1) rol başına bir süreç sahibi + yedeği; tek onaylı atama paketi test ortamında uygulanır (ROL-D30).
4. Senaryo kartları ve kayıt şablonu hazır (İP-11); mutabakat aracı ve fark raporu çalışır (İP-08).

**Senaryo kartı alanları:** kimlik (U/AT), süreç sahibi, rol, şirket, ön koşul verisi, adımlar, beklenen sonuç (ekran, stok kg + adet, cari, muhasebe fişi, Mikro aktarım satırı, audit), kanıt (kayıt numarası, ekran görüntüsü), sonuç (Geçti / Kaldı / İstisna), hata numarası, imza.

**Hafta 1 — süreç bazında tekil senaryolar**
- Satış: teklif, sipariş, onay, tahsis, plan üstü sevk reddi, iptal → planlayıcı işi (URT-D113).
- Satınalma: talep, onay rotaları (ALS-D136), sipariş, kabul, önce fatura (ALS-D137), karma sipariş satır onayı, avans/proforma.
- Depo/sevk: etiket, transfer, sayım, kantar (gerçek kg), araç çıkışı (İP-13), şirketler arası engel (KLN-D121).
- Üretim: beş motor, yeniden işleme (URT-D114), duruş kaydı, fason gelen/giden (KLN-D123).
- Finans: tahsilat, çek ciro/kendi çek/iade, ödeme önerisi, IBAN uyarısı, masraf beyanı ve avans kapama.
- Muhasebe: fiş yetkisi ve limit, kontrol hesabı istisnası, miktarlı mali sınıf virmanı, Mikro aktarım dosyası ve fiş no geri yazımı.
- Yönetim/yetki: atama önizlemesi ve SoD uyarısı, acil erişim, personel ayrılışı, persona-negatif (maliyet/marj/bakiye dışa aktarımda, AI'da, URL'de görünmez).

**Hafta 2 — uçtan uca zincirler**
1. Siparişten nakde: teklif → sipariş → tahsis/üretim → sevk + kantar → fatura (test sağlayıcısı) → tahsilat/çek → Mikro aktarımı → mutabakat.
2. Tedarikten maliyete: talep → sipariş → kabul → fatura eşleşmesi → maliyet → ödeme → Mikro.
3. Fason: gelen (müşteri malı) ve giden (kalan + fire) zinciri.
4. Ay sonu: fatura bekleyen kabuller raporu, grup mutabakatı, basit konsolidasyon, mizan↔alt defter farkı 0.
5. Geç devir: pencere içinde açılış tarihli kayıt ve onay; pencere kapalıyken ret (YOL-D58).
6. Restore tatbikatı ve replay (U31; RPO/RTO ölçümü).
7. "Gerçek iş günü" simülasyonu (U32): bütün süreç sahipleri aynı gün kendi işlerini yapar.

**Hata yönetimi:** P0 (veri bozulması, para/stok çift kaydı, yetki ihlali) ve P1 (iş durduran) aynı gün düzeltilir ve test ortamına yeniden yüklenir; P2 geçici istisna kaydına sahibi ve tarihiyle girer (YOL-D66); P3 dalga planına. Günlük 15 dakikalık durum toplantısı; her düzeltme regresyon senaryosuyla kapanır.

**Çıkış (YOL-D67):** U01–U32 ve kritik AT senaryolarının tamamı geçti; açık P0/P1 yok; P2'ler istisna kaydında; mizan–alt defter ve stok mutabakat farkı 0; her süreç sahibi imzaladı; Sinan canlı kararı verdi.

**Sorumluluklar:** Sinan (karar, takvim, imza, canlı kararı) · süreç sahipleri ve yedekleri (senaryo oynama, imza) · BT (ortam, VPN, yedek, veri kopyası) · Claude şeridi (senaryo kartları, beklenen sonuçlar, mutabakat raporları, hata düzeltmeleri) · bağımsız review oturumları (K3 düzeltmeleri).

## 7. Durum tablosu (her merge'de güncellenir)

| İP | Durum | PR / not |
|---|---|---|
| İP-01 | MAIN | #1212 → main 1cdda7b4 (3 Aralık 2026; CI 46974292822, K3-A 6161877977, K3-B 6161879927, makbuz #1189 7364830848) |
| İP-02 | KODDA | backend, ön yüz paneli, OpenAPI, gerçek SQL/HTTP testleri ve yarış düzeltmesi yazıldı; bu PR'dan sonra ayrı kod PR'ı olarak açılır; kalan P3: bekleyen anahtar deposu, CSV RFC 4180, #1212 review A P3-5…8 |
| İP-03 | TASARIM | plan hazır; kararlar KIM-D60–D62, KIM-D65 |
| İP-04 … İP-12 | BEKLIYOR | Faz A sırası: İP-03 → 04 → 05 → 06 → 07 → 08 → 10 → 11 → 09 → 12 |
| İP-13 | BEKLIYOR | paralel |
| İP-14 … İP-20 | BEKLIYOR | Faz A |
| İP-21 … İP-23 | BEKLIYOR | paralel, kapalı bayrak |
| İP-24 (S-1 … S-9) | TASARIM | S-2 ürün aile taslağı: 19 sorunun hepsi cevaplandı (KIM-D69–D71, 19 aile); S-1 kişi–rol şablonu Sinan'a gönderildi; S-3…S-8 sırada |
| İP-25 | BEKLIYOR | Faz B |
| İP-26 | BEKLIYOR | sürekli |
