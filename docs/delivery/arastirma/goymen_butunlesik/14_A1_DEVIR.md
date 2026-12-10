# 14 — A1–A7 devir özeti (9 Aralık 2026)

> **Durum: kalıcı devir özeti.** Bu belge, 9 Aralık 2026 kullanıcı kararlarının (U-1…U-13, eşleştirme `13`) A1–A7
> aşamalarında yapılanları ve açık kalanları kaydeder. Karar değildir; sicile işlenmedi. Bağlayıcı olan yalnız Sinan'ın
> kararları ve `docs/decisions/**`'tır.

## 1. Araştırma PR'ları (U-1)

U-1 kapıları:
- güncel head'de gerekli CI tamam,
- iki bağımsız review,
- çakışma yok,
- yalnız araştırma belgesi.

Merge, önerileri bağlayıcı yapmaz.

| PR | İçerik | Durum (10 Aralık 2026 güncellemesi) |
|---|---|---|
| #1267 | Bütünleşik denetim, 00–13 | **Merge edildi**: squash `c224d47`. Review'lar: iki DOCS-REVIEW APPROVE (`bc7fdbd`). Makbuz Issue #1189'da. Lab prototipi merge öncesi ayrı dala taşındı |
| #1268 | Prompt2 araştırması (`docs/delivery/arastirma/anthropic_ai/`) | **Merge edildi**: squash `261d880` (head `0132e8c`, iki DOCS-REVIEW APPROVE). CSV'yi hiçbir CI aracı okumuyor. Makbuz #1189 yorum 7569617988 |
| #1276 | Prompt1 Premium Glass (`docs/ui/premium-glass/`) | **Merge edildi**: squash `7144c43` (head `4740bc5`, altı review turu sonunda iki DOCS-REVIEW APPROVE). Merge teyidi: Sinan 9 Aralık talimatı ve #1189 yorum 7569560891 (soru kartı "Teyit et, kayda geçsin"). Makbuz #1189 yorum 7569595574. Squash, eski dal commit'lerindeki geri çekilmiş satıcı önizleme değerlerini main'e taşımadı; dal silme kararı Sinan'da |
| #1269 | 7 skill | **Taslak kalır** (U-9); değerlendirme `16` |

## 2. Aşamalar

| Aşama | Çıktı | Not |
|---|---|---|
| A0 | `13` | Eşleştirme, kaynak değerlendirmesi, sıra |
| A1 | Bu belge; PR'lar §1 | — |
| A2 | Design Lab ilk teslimat | Dal `claude/goymen-design-lab-cicb91` (PR yok, CI yok, yalnız sentetik veri), `LAB_DEVIR_A2.md`. Ölçümler headless Chromium, GPU yok, tek koşu, yalnız göreli. "Tek bulanık pencere daha ucuz" hipotezi **desteklenmedi**. Spatial L3'te bordo tema üçüncül metin 3,70:1 ile **kaldı** |
| A3 | `15` | Araç değerlendirmesi; kurulum yok |
| A4 | `16` | 7 skill; 4+1 PR'lık onay paketi; test planı |
| A5 | `17` | Uzmanlık kataloğu; paralel bilgi tabanı yok, canlı veri değişmedi |
| A6 | `18` | Data Intelligence planı; Codex paketleri; uygulama yok |
| A7 | `19`, `19b` | Golden set spesifikasyonu; ses, dış erişim ve planla-ve-göster notu |

## 3. Bu takip PR'ında #1267 belgelerine yapılan düzeltmeler

- Özel artifact bağlantısı ve oturum geçici yolları public depodan çıkarıldı (`12`, `kanit/anthropic_expertise.md`).
- `12` §0.5: SDK seçimi D-12'ye bırakıldı. Ayrıca U-4 güncelleme notu eklendi.
- `07`: `EV-P-001` örneğinin şemaya uymadığı not edildi (`19` §3).
- `02`: SDK sürümü (13.18 → 13.19) not edildi.
- `11`: Ba/Bs tarihi düzeltildi (Eylül 2024 dönemi; yürürlük 1 Ekim 2024).
- `kanit/claude_tooling.md`: skill sayısı 11 olarak düzeltildi.
- `kanit/voice_onprem.md`: maskeli yer tutucuların buluta gitmesinin AI-D64'e aykırı olduğu not edildi.
- `00`: dizin satırları eklendi.

## 4. Açık işler

1. **#1268 merge sonrası takip.** #1268 review'larındaki P2'ler:
   - KVKK ön koşulu ile AI-D64 tutarsızlığı
   - bulut Azure STT (`19b` D-21)
   - GET/POST sayıları (gerçek değer 476/536)
   - ROL-D39 atfı
   - `prompt2.md` tekrarı
   - PR açıklaması
2. **#1276 merge sonrası takip.** Varsa 4. tur P2/P3'leri.
3. **A8.** Kalan Lab ekranları, Command Center ve ECharts/visx karşılaştırması. Karşılaştırmadan önce lisans ve güvenlik kontrolü yapılır (U-5).
4. **A9.** Güncel kalan karar listesi: D-10…D-20 (`13` §6) ile D-21…D-26 (`19b` §5) birleşik.
5. **Ayrı governance PR'ları** (her biri iki review):
   - frontend-design vendor (`15` §1)
   - öncelik kural dosyası
   - `review-signatures` açıklamasının YAML'da kesilmesi (`16` K2)
   - skill paketleri P1–P4

## 5. İnsan kararı gereken, kapsam dışı bulgu

`docs/ui/README.md:11,82` (main) depoyu hâlâ **PRIVATE** diye anlatıyor. Aynı dosyaya göre "Şirket İçi Kullanım"
varlıkları yalnız depo private kaldıkça korunuyor ve depo public olmadan önce veri sınıflandırma kontrolü gerekiyor.
`gh api` depoyu bugün **public** gösteriyor. Bu dosya değiştirilmedi. Sınıflandırma kontrolünün yapılıp yapılmadığı
Sinan'ın kararıdır.

## 6. Değişmeyenler

Şunlar değişmedi:
- ERP kodu, bağımlılıklar, ayarlar, yetkiler, iş kuralları
- karar sicili
- canlı AiKnowledge verisi

Ayrıca:
- Gerçek API çağrısı, anahtar ve şirket verisi kullanılmadı.
- Hiçbir şey kurulmadı.
- 1 Ocak 2027 planı ve "AI canlıda kapalı başlar" kuralı korunuyor.
