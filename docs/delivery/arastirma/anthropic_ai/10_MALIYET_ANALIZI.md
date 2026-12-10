# 10 — Maliyet analizi (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **tahmindir, teklif değildir**. Fiyatlar Anthropic liste fiyatları (Aralık 2026,
> claude-api referansı) [D]; kullanım varsayımları [Ç]. Kur dönüşümü yapılmadı (USD). Gerçek maliyet AI-D62 pilot
> ölçümüyle kesinleşir.

## 1. Birim fiyatlar [D]

| Model | Girdi $/MTok | Çıktı $/MTok | Önbellek okuma $/MTok |
|---|---|---|---|
| Haiku 5.5 | 0,10 | 0,50 | 0,01 |
| Sonnet 5.5 | 2 | 10 | 0,10 |
| Opus 5.5 | 4 | 20 | 0,20 |

Batch %50 indirim (ZDR dışı → canlıda yalnız tutarsız rapor anlatısı için, değerlendirilerek). Web arama $10/1000
(kullanılmaz). Claude.ai/Claude Code abonelikleri API kullanımını **kapsamaz**.

## 2. Sorgu başına maliyet [Ç]

| Sorgu tipi | Model | Varsayım | Maliyet |
|---|---|---|---|
| Basit (tek araç) | Haiku | 2 tur, araç kartları önbellekte | ≈ $0,001 |
| Standart (çok araç) | Sonnet | 3 tur | ≈ $0,038 |
| Rapor anlatısı | Opus | 40k girdi / 6k çıktı | ≈ $0,28 (batch $0,14) |

## 3. Aktif kullanıcı başına aylık (22 iş günü) [Ç]

| Profil | Varsayım | LLM | Ses (Azure) | Toplam |
|---|---|---|---|---|
| Düşük | 5 soru/gün (%80 basit), ses yok | $0,92 | — | **$0,92** |
| Orta | 20 soru/gün (%60/40) + haftada 1 rapor + %25 sesli | $8,15 | $0,95 | **$9,10** |
| Yoğun | 60 soru/gün (%50/50) + günde 1 rapor + %50 sesli | $31,78 | $5,70 | **$37,48** |

## 4. Senaryolar — aylık toplam (USD) [Ç]

| Kullanıcı | Düşük | Orta | Yoğun |
|---|---|---|---|
| 5 | 5 | 46 | 187 |
| 10 | 9 | 91 | 375 |
| 25 | 23 | 228 | 937 |
| 50 | 46 | 455 | 1.874 |
| 100 | 92 | 910 | 3.748 |

GDC açılış ölçeği (ROL-D39'a göre ~20–30 kullanıcı; OPEN-015 açık) ve gerçekçi karışım (çoğu düşük, birkaç yönetici
orta/yoğun) için **aylık ≈ $50–250** beklenir. Bütçe defteri (mevcut) kullanıcı/şirket tavanı koyar.

## 5. Diğer kalemler

| Kalem | Tahmin | Not |
|---|---|---|
| Claude Code geliştirici koltukları | Team Premium ≈ $100–125/kişi/ay veya Max $100/$200 | Mevcut kullanımın parçası; API'yi kapsamaz |
| Vektör DB | $0 | Gerekmez (yapısal indeks) |
| Altyapı | Mevcut on-prem | Ek sunucu yok |
| Yerel STT (faster-whisper) seçeneği | GPU ≈ $83/ay amortisman | Azure yerine, ses verisi dışarı çıkmaz |
| Azure Speech | STT ≈ $1/saat, TTS ≈ $15–16/1M karakter | Kullanıma göre |

## 6. Geliştirme eforu (kaba) [Ç]

| Paket | Süre (ajan şeritleriyle) |
|---|---|
| P0 geliştirme araçları (plugin/skill, dokümantasyon) | 1–2 gün |
| P1 gerçek taşıyıcı + iki composer + eval koşumu (AI-D62) | 2–3 hafta |
| P2 ilk 10 yeni READ aracı + proaktif kural iskeleti | 3–4 hafta |
| P3 PTT ses (Azure) + Command Center ekranı | 3–4 hafta |
| P4–P6 rapor paketleri, MCP (opsiyonel), finans yıl-2 uyarlamaları | ölçümden sonra planlanır |

Toplam ilk kullanılabilir paket (P0–P2): **≈ 6–9 hafta**, aylık işletme maliyeti **≈ $50–250**.
