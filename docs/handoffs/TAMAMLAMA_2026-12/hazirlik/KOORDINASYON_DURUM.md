# Merkezi koordinasyon durumu

Orchestration tutar. Son güncelleme 20 Aralık 2026 ~14.15 UTC. Sınır: toplam açık ≤22, aktif ≤13.
İnceleme sütunu: **tam** = uçtaki ağacın tamamı; **fark** = yalnız son düzeltme farkı.

| İş / PR | Uç | Durum | İnceleme | Bekleyen | Bağımlılık |
|---|---|---|---|---|---|
| Kalıcı aday (9 dosya) | uzakta yok | yerel | — | 21.01 A+E yayını | tren-13 7040b66c |
| #1477 | a0bd4214 | açık | — | R10 tekil onay | — |
| #1497 | 72e9a355 | açık | tam ×2 (72e9a355) | R10 tekil onay | — |
| #1499 | 6e0e1487 | açık | — | üç seçimin kart dayanağı yok | — |
| K1c dalı | uzak 8a1cb9e9 (19.47 push), yerel 7525cd88 | PR yok | 8a1cb9e9: iki tam K3 APPROVE (rk1c2-a, rk1c2-b), THROW 52675 tek | 7525cd88 (S27 atfı + P3): iki K3 delta incelemesi sürüyor, sonra push onayı | #1499 |
| m3b | uzak 4451916b (19.47 push) | PR yok | tam ×2 APPROVE (rm3b2-a, rm3b2-b) | P3 belge commit'i tren adayında | #1502 e75510a2 |
| m3c | uzak f64e7fb4 (19.47 push) | PR yok | tam ×2 APPROVE (rm3c2-a, rm3c2-b) | P3 belge commit'i tren adayında | m3b |
| K1d | uzak 674958b0 (19.47 push) | PR yok | tam ×2 APPROVE (rk1d-a, rk1d-b); 6 P3 | P3'ler tren adayında | K1c |
| #1500 | b023e087 | CI kırmızı (RecordFirst ×5, tren payı) | tam ×2 (6430866479, 6430872842) | tren head yeşil CI | #1445 |
| #1501 | e62f96a6 | CI: pin kırmızıları (trende) | tam ×2 zincir (6431558694, 6431574385) | tren-14 liste adayı | karar 13 |
| #1502 | e75510a2 | CI iptal (C-01, C006) | tam ×2: A 6430716257, B 6430796227 | e75510a2 dondu; düzeltme + M1–M3 (15.15) yığın dalda; M4 cevapsız | NEEDS-SINAN 7885736810 m.4 |
| #1503 | 4c167ae0 (3 madde eklendi; fiş dosyası ayrı dilim) | açık | 781aaca: A onay 6431041317, B CHANGES 6431041243 | B P1 + fiş kilidi + salt okunur görünüm (15.15) + 5 P2; yeni baş 2 tam K3 | #1500 |
| #1439 | — | main bekliyor | — | 21 Ara tek işlem onayı | R10 |
| İP-27 (#1483→#1486, #1491→#1489, #1450–#1455) | — | hazır beyanı | — | tekil değerlendirme 21.05 | — |
| #1466 (AI) | — | taslak, durduruldu | — | yok (K-01) | — |
| C/D/E | — | 21 Ara 06.00 açılış | — | kontrol sonrası başlama | tren-13 |
| G/H | — | 22 Ara 06.00 açılış | — | kontrol sonrası başlama | #1451 (G ön yüz) |
| F | — | 22 Ara 06.00 açılış (O-4 onaylı) | — | ön şartlar raporu | #1441 ortak dosyalar |
| O-5 | — | R15'te durur | — | — | — |
| "Sayfalama ve GPT" yerel işi | 42a7b9c5 (#1425, main'de) | kapandı; eski kapsayıcı içeriği bilinmiyor | — | yok | — |
