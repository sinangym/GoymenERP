# Frontend ekranları: decoder, durumlar, komutlar, testler

Ajan karşılığı: [`.claude/skills/frontend-screen-states/SKILL.md`](../../.claude/skills/frontend-screen-states/SKILL.md).
Klasör haritası ve komutlar: [`src/frontend/goymen-erp-web/README.md`](../../src/frontend/goymen-erp-web/README.md).

`AGENTS.md` PR kapısı "Error/empty/loading/conflict UI durumları" ister; fiyat/formül/tolerans ekranda yeniden
yazılmaz. Örnek modül: `src/frontend/goymen-erp-web/src/purchasing/` (liste `PurchaseRequestListPage.tsx`, detay
`PurchaseRequestDetailPage.tsx`, decoder `contract.ts`, komut istemcisi `requestSubmissionApi.ts`, bekleyen anahtar
deposu `pendingRequestStore.ts`, metinler `purchasingText.ts`).

## 1. Decoder (katı sözleşme)

- Her cevap çözülene kadar `unknown`'dur. Decoder ya tipli değeri ya `null` döner; kısmi nesne veya varsayılan
  değer dönmez. `null` → "Beklenmeyen yanıt" (malformed).
- Nesnelerde anahtar kümesi OpenAPI şemasına **tam** eşit olmalı; fazla veya eksik anahtar → `null`.
- Para ve miktar ondalıkları kanonik **string** olarak kalır; `Number(...)` hassasiyet kaybettirir.
- Çözdükten sonra kimlik kontrolü: cevaptaki `companyId` aktif şirket, `id` istenen kayıt mı? Değilse malformed.
- OpenAPI değişince decoder alan listeleri aynı PR'da güncellenir; eksik/fazla/yanlış tipli/null alan için decoder
  testi yazılır.

## 2. Okuma → durum

Uzak veri `shell/uiState.ts` içindeki `RemoteViewState` ile sınıflanır ve `shell/StateBlock.tsx` ile gösterilir.
Ayrı durumlar: yükleniyor, yetkili şirket yok, boş, filtre sonucu boş, oturum yok (401), yetki yok (403, bilgi
sızdırmaz), bulunamadı (404, başka şirketin kaydı için de aynı), çakışma (409, `ConflictDiff`), çevrimdışı, ağ
hatası, servis kullanılamıyor (5xx), bozuk cevap, eski cevap reddedildi. Yeniden deneme yalnız çevrimdışı, ağ
hatası, servis kullanılamıyor ve bozuk cevapta sunulur.

- 401/403 ekran tarafından değil kabuk tarafından işlenir (`useAuthBoundary`).
- Sorgu anahtarı şirket bağlamını içerir; şirket değişince bileşen yeniden kurulur, eski cevap düşer.
- Sayfalama: opak `nextCursor`, devam sayfası için ayrı durum ve "aynı sayfayı yeniden dene".

## 3. Komutlar

- Sonuç: `applied` / `failed` (400/401/403/404/409/415/422 + kod) / `unknown` (çevrimdışı, ağ hatası, 5xx,
  çözülemeyen cevap, beklenmeyen durum).
- `Idempotency-Key` gönderilir; 200'de tekrar başlıkları gövdeyle tutarlı olmalıdır.
- `unknown` sonuçta yeniden deneme **aynı anahtarla** yapılır; anahtar bekleyen depoda saklanır, `applied`/`failed`
  olunca silinir. Bilinmeyen sonucun tekrarı için yeni anahtar üretilmez (aynı işlem iki kez kaydolabilir).
- Toplam, limit, tolerans veya risk ekranda hesaplanmaz; sunucunun kararı gösterilir.

## 4. Metin ve arayüz

- Bütün kullanıcı metni `<m>/<m>Text.ts` içinde, Türkçe; TSX'te Türkçe sabit metin yok. Kullanıcı metninde karar
  kimliği bulunmaz (`src/test/userTextDecisionIds.test.ts`).
- Düğmeler `ui/Button`; tablolarda `<caption>`; durum yalnız renkle değil metinle de belirtilir.
- Yetenek kapısı `hasCapability(shell, …)`; rol adı asla.

## 5. Testler (Vitest + Testing Library)

Test dosyası kaynağın yanında (`X.test.tsx`). Her durum için bir test: yükleniyor, boş/filtre boş, 401 bildirimi,
403 metni, 404, 409 çakışma, 503 yeniden deneme, bozuk gövde, eski bağlam, tekrar başlığı uyuşmazlığı, yeniden
denemede aynı anahtar. Test verisi `SENTETIK` işaretlenir. Rota/yetenek değişikliğinde `src/shell/<m>MountDrift.test.ts`
ve `capabilities.test.ts`.

CI'ın `frontend` işinin koştuğu komutlar:

```bash
cd src/frontend/goymen-erp-web
npm ci
npm audit --audit-level=high
npm run lint                                        # oxlint
npm test -- --maxWorkers=1 --no-file-parallelism    # vitest run
npm run build                                       # tsc -b && vite build
npx vitest run src/purchasing/PurchaseRequestSource.test.tsx   # tek dosya
```
