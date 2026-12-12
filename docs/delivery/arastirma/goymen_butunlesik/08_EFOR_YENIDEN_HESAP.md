# 08 — Efor ve süre yeniden hesabı

> **Durum: ÇIKARIM [Ç], taahhüt değildir.** Ölçülmüş tek veri bu oturumun kendi çıktısıdır (Lab L1 ve bu doküman seti,
> 9 Aralık 2026, tek oturum) [Ö]. Diğer tüm rakamlar kaba aralıktır; geliştirici-gün = 1 deneyimli geliştirici + ajan × 1 gün.
> Önceki tahminler: prompt1 ön yüz ≈ 90–135 iş günü + backend 10–20; prompt2 P0–P2 ≈ 6–9 hafta.

## 1. Neden önceki rakamlar şişkin

| Kalem | Önceki tahminde | Gerçek durum [D] | Etki |
|---|---|---|---|
| Tasarım sistemi token/bileşen işi | prompt1 ön yüz toplamında | DS-01…DS-11, UX-03/05 zaten planlı | **Mükerrer** — çıkarıldı; yalnız tema katmanı ek |
| AI taşıyıcı + composer + eval | prompt2 P1 2–3 hafta | Gateway, koşucu, `CompareAsync`, 170 madde main'de; eksik: taşıma, harici composer, metrikler | Daralır |
| 10 yeni READ aracı | prompt2 P2 3–4 hafta | ≈ 48 okuma aracı main'de (kapalı) | Çoğu mevcut; yalnız KPI aracı (DI-04) ek |
| Azure ses | prompt2 P3 3–4 hafta | Azure kararı yok; AI-D64 ile çelişir | Yerel ses pilotu ile **değişti** (donanım + lisans belirsiz) |
| İki ayrı KPI/dashboard işi | Her iki raporda | EK-26 tek spec | Tek servis |
| İki ayrı skill seti (4 + 3) | Her iki raporda | 7 birleşik, 11 mevcutla çakışmasız | Tek paket |

## 2. Yeniden sınıflandırma

| Kalem | Sınıf | Şerit | Geliştirici-gün [Ç] | Review [Ç] | Zorunlu mu |
|---|---|---|---|---|---|
| Lab L1 (bu teslimat) | Gerçek ek | Claude | **bitti** [Ö] | — | — |
| Bütünleşik dokümanlar (bu set) | Gerçek ek | Claude | **bitti** [Ö] | kullanıcı | — |
| Skill paketi (7) + yükleme/tetikleme testi | Gerçek ek | Claude | 1–2 | 2 bağımsız (governance) | İsteğe bağlı (verim) |
| Lab L2 (5 ekran + grafik kütüphanesi ölçümü + cihaz/RDP FPS) | Gerçek ek | Claude | 5–8 | 0,5 | Tema kararı için **gerekli** |
| Premium Glass tema katmanı (DS-01 üstüne, karar sonrası) | Gerçek ek | Claude | 10–20 | 1–2 | Karara bağlı |
| DS-01…11, UX-05…10 | **Zaten planlı** | Claude | (mevcut planda) | — | Mevcut plan |
| KPI servisi DI-01…DI-05 | Gerçek ek (EK-26'nın uygulanması) | Codex | 12–20 | K3: 2 bağımsız × 3 paket | İP-21 yönetim görünümleri için **gerekli** |
| KPI ön yüz (kart, drill-down, durumlar) | Gerçek ek | Claude | 4–6 | 0,5 | DI ile birlikte |
| AI-1 AI-D64 tek kural | Gerçek ek (güvenlik açığı kapatma) | Codex | 4–6 | K3: 2 bağımsız | AI test ortamında açılmadan **önce zorunlu** |
| AI-2 eval eksikleri + ≈ 30 madde | Gerçek ek | Codex + ChatGPT | 3–5 + 2–3 | 1 | AI-D62 için **zorunlu** |
| AI-3 test ağı taşıması | Gerçek ek | Codex | 3–5 | K3: 2 bağımsız | AI-D62 için **zorunlu** |
| AiKnowledge uzmanlık notları (12) | Gerçek ek | ChatGPT + Codex | 4–6 + 2–3 | 1 | İsteğe bağlı |
| Yerel ses pilotu (sentetik) | Gerçek ek | Codex + Claude | 8–12 | 1 | İsteğe bağlı; donanım ayrı |
| Mobil yönetim ekranı | Gerçek ek (karar yok) | Claude | 8–12 | 0,5 | Karara bağlı |
| Yönetim finansı ekranları (nakit planı, kârlılık, işletme sermayesi) | Karara bağlı | Codex + Claude | Kapsam kararı olmadan hesaplanamaz | — | Karara bağlı |

## 3. Toplam ve takvim [Ç]

- **Zorunlu çekirdek** (AI-D62 + KPI + AI-D64): Codex ≈ 22–36, Claude ≈ 4–6, ChatGPT ≈ 2–3 geliştirici-gün; K3 review ≈ 4–6 gün (bağımsız reviewer).
- **Tema yolu** (karar olumluysa): Claude ≈ 15–28.
- **İsteğe bağlı** (ses, mobil, uzmanlık notları, skill): ≈ 25–40.
- **Paralellik:** Codex (KPI + AI) ile Claude (Lab L2 → tema/KPI ön yüz) aynı dilimin farklı katmanında; takvimi belirleyen Codex çekirdeği ve K3 review kuyruğu. Zorunlu çekirdek için takvim ≈ 4–7 hafta (Ocak–Şubat 2027), 1 Ocak canlı işinden kapasite çekmemek şartıyla.
- **Araç tasarrufu:** frontend-design skill, yerleşik `/code-review` ve `/security-review`, skill-creator — tasarruf **ölçülmedi**; rakam verilmez.

Hiçbir rakam ölçülmeden taahhüt değildir; Lab L2 ve DI-01 sonrası gerçek süreyle yeniden hesaplanır.
