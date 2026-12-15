# Sinan Kararları — 15 Aralık 2026 (Kasa EK2: günlük kasa/banka raporu)

Bu belge önceki karar dosyalarını silmez; FNS-D218 ve FNS-D219'u ekler. FNS-D204 (günlük kasa raporu canlıdan önce;
`SINAN_KARARLARI_2026-12-14_EKRAN_DEGERLENDIRMESI.md`) ve FNS-D206–FNS-D217 aynen geçerlidir.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular H-3
günlük kasa/banka raporu diliminin açık noktalarından doğdu. "(Önerilen)" işareti soranındır; seçenekler açıklamalarıyla
aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K14 | H-3 günlük kasa/banka raporu her hesabın günlük hareket satırlarını da gösteriyor (belge no, cari adı, açıklama, tutar). Bu raporu kim görebilsin? | **Hazine bakiyesini gören (Önerilen)** | Mevcut 'hazine bakiyesi okuma' izni (H-2 hazine masasıyla aynı) raporu ve hareket satırlarını da açar; yeni izin adı yok. Rol ataması yine sizin onayınızla. (Seçilmeyen: "Ayrı rapor izni": Hareket satırları için yeni bir okuma izni açılır; bakiyeyi gören herkes satırları göremez. İzin adı ve rol ataması yetki kartında sorulur.) |
| K15 | Tek bir günde çok fazla hareket varsa rapor ne yapsın? (Şu an 2000 satır üstünde 'hareket çok fazla' uyarısıyla duruyor.) | **2000 sınırı kalsın (Önerilen)** | Günde 2000'den fazla kasa/banka hareketi olursa rapor uyarı verir; mevcut iş hacmi için yeterli, gerekirse sonra yükseltilir. (Seçilmeyen: "Sınır olmasın, sayfalı göster": Tüm hareketler sayfa sayfa gösterilir; toplamlar yine tam günü kapsar. Biraz daha iş.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D218 | Günlük kasa/banka raporunun izni (K14) | Günlük kasa/banka raporu ve hareket satırları (belge no, cari adı, açıklama, tutar) mevcut hazine bakiyesi okuma izniyle (`finance.treasury-balance.read`, H-2 hazine masasıyla aynı) görülür; yeni izin adı açılmaz. Rol ataması insan kapısıdır (grant kartında `NEEDS-SINAN`). | H-3 günlük kasa/banka raporu |
| FNS-D219 | Günlük rapor satır sınırı (K15) | Bir günde 2000'den fazla kasa/banka hareketi varsa rapor o gün için durur; eksik (kesik) rapor göstermez ve "hareket çok fazla" uyarısı verir (bugünkü davranış aynen kalır). Sınır gerekirse sonra yükseltilir. | H-3 günlük kasa/banka raporu |

## Sınırlar

- Rapor yalnız okur; para, stok veya yetki kaydı değiştirmez. Tutarlar backend hesaplamasından gelir.
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
