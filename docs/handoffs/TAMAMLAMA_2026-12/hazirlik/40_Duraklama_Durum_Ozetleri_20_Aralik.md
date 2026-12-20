# Duraklama durum özetleri — 20 Aralık 2026 (Sinan'ın 20.11 UTC talimatı)

Kaynak: oturumların Orchestration'a gönderdiği özetler (oturumun kendi beyanı; [B]). Orchestration'ın doğruladıkları [İ] ile ayrıca işaretlenir.

| Oturum | Durum | Dallar / SHA | Bekleyen (devam sonrası) | Açık sorular / insan kapıları |
|---|---|---|---|---|
| Tren | özet geldi (21.22); aday yayımlandı, bekliyor | aday 3b057dd9 (ağaç b33909c1, ebeveyn 8fcf3a8c → 7040b66c, imzalı); yerel: generator exit 0, recovery 51, release 16, manifest exit 0; PR/CI yok | #1441 yazarı B/C ekler → #1465 sahibi D (üç AI kaydı) → son birleşik ağaç kontrolü → iki tam inceleme + tek PR + ilk CI → Sinan'a tren-13 kartı; tren-14 başlanmadı | #1491 rol kime (cevapsız); S29–S32 tren kaydında cevapsız görünüyordu → 20.04'te cevaplandığı bildirildi |
| Koordinatör | durdu, açık iş yok | — | — | kart ekstresi kesim/son ödeme günü kuralı; Mikro sentetik örnek dosyası (Sinan'dan) |
| AI arka uç | durdu | ai-t6-belge-butce 3fe1f5e9 (#1467, iki K3 onayı); ai-d87-yetki-takip 009db348; ai-exif-temizleme 27e87672 | R17 AI pin'leri tren devrinden sonra | — |
| B (belge/yazdırma) | durdu | belge-yazdirma-20261220 5255bb60 | Printing tüketici aboneliği (Finans gönderim olayı kesinleşince) | OPEN-PRINT-01/02/04/06; beş baskı izninin rol ataması; baskı geçmişi saklama süresi |
| İP-27 | durdu | #1491 97aacf46 (K3 ×2); #1489 e0843354 (K2); #1483/#1486; F #1450–#1455 | F başlangıcı 22 Ara 06:00 (devam şartlı) | logistics.weighing-differences.read rol ataması |
| Finans | durdu | #1501 e62f96a6 (zincir K3 ×2 + DELTA-OK); FNS-D201 zinciri #1470…#1496 | S22 (#1469 merge'ünü bekliyor); R10 liste onayı | — |
| SQL kapanışı | durdu | #1439 f4054eda (CI 35/35, iki APPROVE + GOV-D7); koruma-uat-ip11 56af10a2; rol-taslagi-s1a yalnız yerel e5bb388a | #1439 Faz 0 + R10 kartı (21 Ara 06:00); UAT PR'ı; rol taslağı push + taslak PR | sıra önerisi #1439 → UAT → rol |
| A | işi bitti | S15 4440dea1, S16 3bd885a1 (uzak, doğrulandı) | — (devir A2'ye) | — |
| Masraf | durdu (89cf176) | #1500 b023e087 (DELTA-OK ×2); #1503 f198a8b5 (delta ×2 CHANGES: Work tekrarında 404, inbox sayfalama); fiş okuma 5e45c5a0 (A APPROVE / B CHANGES → S33 kararı); 3b-1 claude/ip15-is-avansi yalnız yerel 89cf176 | #1503 iki P2; S33 uygulaması; 3b-1 Finance tarafı (52617), Settings testleri, rol taslağı YOK satırı, ekran, KAPSAM/RK | S34 avans limiti (Sinan) |
| A2 (satış) | DURDU (21.09; duraklama aşıldı, sapma kaydı) | pay-talep-kilit yerel cf7b7f9 (eff4b36 merge → 9eb42d7 S15 SQL fact → 290e823 S31 → cf7b7f9 A4+S29 başka birim), uzak 3bd885a1; ağaç temiz; Sales unit 3390/3390; SQL R18/S5/S16/S3-S2/S7 5/5, S31 2/2, S15 2/2 | push onayı; merge için iki delta + S31/A4 K3 incelemeleri; birim dönüşümü kaynağı sorusu (Sinan); S30 kod gerekmedi | — |
| Mikro/mutabakat | durdu | #1502 e75510a2 (K3 ×2); m3b 4451916b, m3c f64e7fb4 (K3 ×2); K1c 7525cd88 (tam ×2 + delta ×2); K1d uzak 674958b0 (K3 ×2), yerel a6b7f822 (merge + P3, incelenmedi); #1476 8b8a4e64, #1499 6e0e1487 | K1d a6b7f822 delta ×2 + push; m3b/m3c P3 commit'i tren adayında; K2 (#1441 S26a portu); M4; İP-17 K3 dosya yazıcı | Mikro sentetik örnek dosyası (Sinan) |
