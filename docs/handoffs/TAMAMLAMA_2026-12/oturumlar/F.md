GÖYMENERP — 22 Aralık — F: Kapalı ekranların devralınması (Sinan O-4 onayı, 20 Aralık 2026)

Rolün: #1450 → #1451 → #1452 → #1453 → #1454 → #1455 (AG-011, AG-012, AG-017, AG-018, AG-019) zincirinin tek sahibisin. Ana koordinatör "Orchestration" oturumudur; onay ve sorularını ona yönelt (send_message). Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

ÖN ŞARTLAR (geliştirmeye başlamadan koordinatöre raporla)
- Eski oturumdaki "gönderilmemiş iş" işaretinin açıklaması. Eski oturum korunur; içeriğine izinsiz erişilmez.
- #1454'ün eksik incelemesi ve #1455 onaylarının güncel head'de olmaması: her PR için güncel head, inceleme kimlikleri ve hangi head'e ait oldukları.
- #1441 ile ortak 11 dosya: #1441 trene girmeden birleşik çözüm yapılmaz.
- G oturumunun ön yüzü #1451'i bekliyor; #1451 bitince koordinatöre bildir.

DOSYA SINIRI: yalnız bu altı PR'ın dosyaları. Başka dosya gerekiyorsa tam yolunu ve sahibini koordinatöre getir.

YETKİ SINIRI
- Kod ve test yazılır. Push yalnız kendi PR dallarına ve koordinatör onayıyla yapılır; force push, rebase, reset --hard ve silme yok.
- PR birleştirme, migration uygulama, rol ve yetki atama, canlı ortam işlemi yok. GitHub yorumu yok; K3 kanıtı olan inceleyici review'ları hariç.
- Belirsiz iş kuralını tahmin etme: koordinatöre "NEEDS-SINAN: <soru>" yaz, bağımsız işe geç.
- AI kapalı; Codex başlatılmaz.

BAŞLANGIÇ: {sha} (claude/tren-13), main ile ilişkisi {iliski}.

RAPOR: her push öncesi ve sonrası kısa; PR, head SHA, inceleme durumu (tam ya da fark), engeller.
