---
name: goymen-ui-quality
description: Use after any visual/CSS/layout change in src/frontend/goymen-erp-web or prototypes/goymen-design-lab and before opening its PR - screenshots at 1440/1024/390 with the preinstalled Node Playwright (no playwright install, no Python webapp-testing), axe-core WCAG 2.2 AA scan, keyboard walk, reduced motion/transparency, forced-colors and dark-scheme emulation, worst-case contrast on glass, scroll FPS/long tasks, bundle size, and an honest PASS/FAIL/NOT RUN evidence table in the PR.
---

# Göymen UI kalite kapısı

> **Durum:** Uygulama rehberi; mevcut CI kapılarına ve `frontend-screen-states`'e ek bir şart **koymaz**
> (ÖNERİ — karar değildir). CI'ın koştuğu komutlar için `frontend-screen-states` bağlayıcıdır.

1. **Araç.** Önyüklü Node Playwright: `require('playwright')`, `chromium.launch()`. `playwright install` çalıştırma;
   Python `webapp-testing` yerine bu kullanılır. API'yi `page.route` + sentetik veriyle taklit et ya da
   `tests/e2e` düzeneğini kullan. Kendi incelemen için deviceScaleFactor 1; insana gösterilecek görüntüde 2.
   Görüntüler repoya yalnız istenirse girer.
2. **Görüntü alanları.** 1440×900, 1024×768, 390×844 (e2e sözleşmesi kullanıyorsa +1600×900).
3. **Emülasyon.** `reducedMotion: 'reduce'`, `forcedColors: 'active'`, `colorScheme: 'dark'`, uygulamanın saydamlık
   kapalı ayarı. Her biri tam kullanılabilir ve okunur kalmalı.
4. **Erişilebilirlik.** Değişen her ekranda axe-core (WCAG 2.2 AA etiketleri); yalnız klavyeyle yürüyüş (sekme sırası,
   görünür odak ≥ 3:1, Esc katmanı kapatır); yeni `listFormAudit` baseline girdisi yok.
5. **Cam/saydam yüzeyde kontrast.** Arka planın en açık ve en koyu ucunda en kötü karışımla ölç (4.5:1 metin,
   3:1 büyük metin/odak). Örnek yöntem: `prototypes/goymen-design-lab/tools/measure.js`.
6. **Performans.** `npm run build` parça boyutlarını öncekiyle karşılaştır; cam/animasyon değişikliğinde 1000 satırlık
   sanal tabloda kaydırma + katman aç/kapa ölç (FPS, 50 ms üstü long task). Headless sonucu yalnız görelidir.
7. **Görsel regresyon.** Yalnız onaylı referanslarla karşılaştır; kilitlenmemiş adaylarla değil.
8. **Rapor.** Her kontrol için PASS / FAIL / NOT RUN + komut + çıktı. Koşulmayan kontrol geçti sayılmaz.
