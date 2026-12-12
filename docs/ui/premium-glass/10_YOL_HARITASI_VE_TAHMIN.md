# 10 — Yol haritası, tahmin ve canlıya geçişle ilişki

> **Güncelleme (9 Aralık 2026, review sonrası düzeltmeler):** (1) Depo **public**'tir (`gh api` `visibility: public`); satın alınan/lisanslı kod bu depoya hiçbir koşulda girmez. (2) Bağlayıcı tasarım sistemi `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` olarak kalır; bu paketteki cam değerleri deneyseldir (Sinan U-2/U-3). (3) CodeXR satın alınmayacak, ücretli kod kopyalanmayacak (U-6). U-numaraları bütünleşik oturumun eşleştirme etiketidir, karar siciline işlenmemiştir (`docs/delivery/arastirma/goymen_butunlesik/13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md`).


> **Plan belgesi — karar değildir.** Takvim, `SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` (S59–S66: kesin 1 Ocak 2027, UAT ~21–30 Aralık, geçiş 31 Aralık–3 Ocak, destek nöbeti 4–15 Ocak) ile çakışmayacak şekilde kurulmuştur.

## 1. İlke: canlıyı geciktirme

- **31 Aralık'a kadar ERP üretim koduna Premium Glass değişikliği girmez.** UAT ekranları, kullanıcı eğitimi ve kabul kanıtları bugünkü görünümle alınır.
- Canlıya katkı sağlayan **zaten planlı** işler (UX-01…UX-06, DS-04 HelpTip, MN-01, KLN-D124 menü) olduğu gibi sürer; bunlar Premium Glass'ın ön koşullarıyla aynı yöndedir, yeni görsel dil getirmez.
- Bu dönemde yapılabilecekler ERP'ye dokunmaz: bu belgeler, Lab (ayrı paket), marka/renk girdisi toplama.

## 2. Fazlar

| Faz | Zaman | İş | ERP koduna etkisi |
|---|---|---|---|
| **F0 — Araştırma** | 9 Ara (bu belge) | Rapor, standartlar, skill taslakları | Yok (yalnız `docs/ui/premium-glass/`) |
| **F1 — Lab L1** | Onaydan sonra; frontend şeridi canlı işleriyle çakışmıyorsa Aralık, aksi hâlde 18 Ocak sonrası (U-4: yalıtılmış Lab için 16 Ocak beklenmez) | P1 Enterprise Glass kabuk + yoğun tablo, P2 yönetici ekranı, P3 tema/cam karşılaştırması (sentetik veri) | Yok (ayrı paket) |
| **F2 — Ön koşullar** | 18 Ocak – Şubat başı (destek nöbeti sonrası) | Rota bazlı kod bölme; token genişletmesi + `src/ui/themes/*` + koruma testleri; DS-01 hex baseline; skills'in `.claude/` altına alınması | Düşük risk, davranış değişmez |
| **F3 — Enterprise Glass kabuk** | Şubat | Sidebar/araç çubuğu/komut paleti/modal/toast/HelpTip/StateBlock cam görünümü; "Cam efekti" tercihi; lucide | Yalnız görsel; tüm ekranlar etkilenir |
| **F4 — Form/tablo çekirdeği** | Şubat–Mart | DS-02 (React Aria temelli form kontrolleri), DS-03 PageHeader/FilterBar/EmptyState, DS-05 Tabs/Drawer, DS-07 DataTable + TanStack | Orta; modül modül geçiş |
| **F5 — Data Intelligence** | Mart | KLN-D127 rol iş kartları (gerçek sayı), `07` §4 kartları; grafik kütüphanesi; backend toplama portları (Codex, K3) | Orta; backend bağımlı |
| **F6 — Yönetici ekranı + dock + temalar** | Mart–Nisan | Spatial profil, alt dock, Koyu/Bordo tema (marka kararından sonra) | Düşük–orta |
| **F7 — AI Command Center + mobil** | AI etkinleştirme kararından sonra (S96: karşılaştırma Şubat) | Cam AI paneli, öneri kartları, ses (ayrı karar) ; mobil yönetim paneli | Karar bağımlı |

## 3. Tahmini efor (tek ön yüz geliştiricisi + Claude; iş günü)

| İş | Efor | Not |
|---|---:|---|
| Lab L1 (P1–P3) | 6–8 | Ayrı paket; sentetik veri |
| Kod bölme (React 19.3 U-7 gereği ayrı, canlıdan sonra) | 3–5 | Test/CI ile |
| Tema altyapısı + testler + "Cam efekti" tercihi | 4–6 | |
| Sabit renk → token (≈1.184 kullanım; ürün/organizasyon/üretim/cari ağırlıklı) | 8–12 | DS-01; modül modül |
| Enterprise Glass kabuk | 6–10 | |
| DS-02/03/05 bileşenleri | 15–20 | React Aria sarmalayıcıları |
| DataTable + TanStack, ~25 ana liste geçişi | 10–15 | DS-07 |
| Data Intelligence kartları (ön yüz) | 8–12 | |
| Backend toplama portları (Codex şeridi) | 10–20 | Her biri K3, iki review |
| Yönetici ekranı + dock | 8–12 | |
| Koyu + Bordo tema | 5–8 | Kontrast testleri dahil |
| AI Command Center (ses hariç) | 8–12 | Karar sonrası |
| Mobil yönetim paneli | 8–12 | |
| **Toplam ön yüz** | **≈ 90–135** | ~4,5–6,5 ay tek kişi; paralel şeritle 3–4 ay |

**Para maliyeti:** önerilen yığın tamamen ücretsiz/açık lisanslı. CodeXR satın alınmayacak (U-6, 9 Aralık 2026). AG Grid Enterprise ($999+/geliştirici) yalnız ileride gerekirse. Ek SaaS/abonelik gerekmiyor. İnsan maliyeti şirket iç ücretine göre hesaplanır (bu belge seçmez).

## 4. İlk prototip önerisi

**P1 + P2 + P3 birlikte (Lab L1)** — P1 riskin, P2 vizyonun, P3 tema/marka kararının cevabıdır. Kabul ölçütü: `09` §4 kontrol listesi + 1.000 satırlık tabloda uzun görev yok + kullanıcı onayı.

## 5. Kullanıcıdan beklenen kararlar

1. Bu araştırmanın ve önerilen yönün onayı; Lab L1'in başlatılması ve zamanı (Aralık / Ocak).
2. ~~CodeXR: satın alma (yalnız referans için) ve satıcıdan yazılı lisans teyidi istenmesi.~~ **Karara bağlandı (9 Aralık 2026, U-6): satın alma yok, ücretli kod kopyalanmaz.**
3. Kurumsal renk/logo kaynağı (`OPEN-UI-BRAND-01` adayı).
4. Önerilen asgari yığın (`NEEDS-SINAN`); React 19.3 yükseltmesi U-7 ile karara bağlandı: canlıdan sonra, ön koşul değil.
5. Grafik kütüphanesi (ECharts / visx) — Lab P2 sonrası.
6. CSP politikası (`OPEN-UI-CSP-01` adayı).
7. Sesli asistan: mikrofon/ses verisi, sağlayıcı ve saklama — yeni karar gerektirir (AI-D24, S93 ile ilişkili).
8. Skills'in `.claude/` altına alınması (governance PR'ı, iki review).
9. Backend toplama portları (D-01, D-03 toplamı, F-01 toplamı…) için Codex şeridine iş açılması.
