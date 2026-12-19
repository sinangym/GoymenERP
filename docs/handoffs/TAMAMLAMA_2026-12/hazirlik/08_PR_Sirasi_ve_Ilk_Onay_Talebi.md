# PR sırası (O-6 bekliyor) ve ilk sınırlı onay talebi

Durum 19 Aralık ~20:00 (İstanbul ~23:00). Devam eden, atlanan, iptal edilen kontrol başarılı sayılmaz.

| Sıra | PR | Hedef | Head | Önde/geride | Kontroller | Açık konu |
|---|---|---|---|---|---|---|
| 1 | #1473 vite 8.3.7 | main | d83458161a | 1 / 0 | 18 başarılı, 13 sürüyor (SQL A1–C3, api-2, api-3, ön yüz shard 1) | SQL kontrolleri tamamlanmadı. 1 bağımsız inceleme (SEC-REVIEW-A). Lockfile main ve tren-13'te 8.3.5 |
| 2 | #1441 virman | tren-13 | 68cd81f926 | 81 / 1 | 22 başarılı, 4 başarısız, 6 sürüyor | Başarısız: npm audit (ön yüz denetim), toplayıcı iş, mimari bağımlılık koruması + 2 parmak izi testi (AiAskService.cs), migration adımları atlandı. tren-13'ün #1465 commit'ini içermiyor. #1473 ve parmak izi yeniden üretimi gerekir |
| 3 | #1440 günlük kasa/banka | tren-13 | 64db77c3bb | 12 / 34 | 3 başarılı, 8 başarısız, 8 atlandı (16 Aralık, eski taban) | Çakışmalı (dirty); yeni koşu yok |
| 4 | #1469 cari bakiye listesi | tren-13 | 0b1437c1ae | 2 / 0 | 19 iptal | Sonuç yok |
| 5 | #1476 mutabakat M1 | tren-13 | a2de2aa6f8 | 1 / 0 | 19 iptal; taslak | K3 iki inceleme yok |
| 6 | #1477 Mikro K1 | tren-13 | d3d68c1a63 | 3 / 0 | 19 iptal; taslak | M1'den sonra; snapshot yeniden üretimi |

#1476 ve #1477 önerilen yeri: #1469'dan sonra, önce M1 sonra K1. #1441 ile dosya ortaklıkları yok (Accounting ↔ Finance/Work); ikisi de K3 ve iki bağımsız inceleme ister.

## İlk sınırlı onay talebi — #1473 (yalnız bu PR)
| Başlık | İçerik |
|---|---|
| Hedef | main ← #1473, head d83458161a (vite ^8.2.2 → ^8.3.7, package.json + package-lock.json) |
| Ön şart | O head'deki bütün zorunlu kontroller "success" ile biter (şu an 13 sürüyor). Başarısız olan olursa durulur, size gelir |
| Gerekli işlemler | (1) Kontrollerin bitmesini izleme — yeni test/CI tetiklenmez. (2) Expected-head ile squash birleştirme (birleştirme izni). (3) main'i tren-13'e mekanik birleştirme ve push (tren dalına yazma izni; push CI tetiklemez) |
| İzinlerin ayrımı | Test/CI izni: gerekmiyor (koşu zaten başlamış). Başarısız iş yeniden çalıştırılacaksa ayrı test/CI izni. Birleştirme izni: (2). Tren yazma izni: (3) |
| Süre | Kontroller bittikten sonra birkaç dakika |
| Ücret | Yok (GitHub'ın barındırdığı koşucular; ek kaynak yok) |
| Geri dönüş | main'de ters commit (revert) ile tek adımda; tren-13'te ters merge commit. Veritabanı etkisi yok |
| İnceleme | K1/K2 (bağımlılık sürümü): tek bağımsız inceleme var |

Onay cümlesi önerisi: "#1473'ü head d83458161a'da bütün zorunlu kontroller başarılı biterse main'e squash birleştir ve main'i tren-13'e mekanik birleştir."
