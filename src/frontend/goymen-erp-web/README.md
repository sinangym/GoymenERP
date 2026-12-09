# Göymen ERP Web

Göymen ERP'nin React + TypeScript istemcisi. Bütün modül ekranları (Satış, Satın Alma, Stok, Lojistik, Üretim,
Finans, Muhasebe, Cari, Ürün, Ayarlar, Çalışma Merkezi, Raporlama, AI…) bu uygulamadadır. Genel mimari için kökteki
[`ARCHITECTURE.md`](../../../ARCHITECTURE.md), terimler için [`docs/GLOSSARY.md`](../../../docs/GLOSSARY.md).

Yığın (ADR-013): React 19, Vite, React Router, TanStack Query, CSS Modules; test için Vitest + Testing Library;
lint için oxlint.

## Komutlar

CI'ın koştuğu komutlar (`.github/workflows/ci.yml`):

```bash
npm ci
npm audit --audit-level=high
npm run lint                                        # oxlint
npm test -- --maxWorkers=1 --no-file-parallelism    # vitest run
npm run build                                       # tsc -b && vite build
```

Geliştirme sunucusu:

```bash
npm run dev
```

Vite geliştirme sunucusu `/api` isteklerini `http://localhost:5080` adresine yönlendirir. API ve veritabanını
çalıştırmak için kök [`README.md`](../../../README.md).

## Ortam değişkenleri

| Değişken | Etki |
|---|---|
| `VITE_API_BASE_URL` | API taban yolu; verilmezse `/api/v1`. |
| `VITE_DEV_USER` | Development bootstrap kullanıcısı; verilmezse `company-a-user`. Kullanıcılar API'nin `appsettings.Development.json` dosyasındadır. |
| `VITE_BOOTSTRAP_IDENTITY_ENABLED` | `true` ise `X-Development-User` başlığı gönderilir (yalnız Development/Testing API kabul eder). |
| `VITE_AUTH_MODE=LocalAccount` | Yerel hesap girişi: sunucu 401 döndüğünde giriş ekranı ve "Çıkış yap" denetimi gösterilir; `X-Development-User` hiç gönderilmez. Bayrak yalnız istemcinin ne sunduğunu belirler; hangi kimlik doğrulamanın kabul edildiğine sunucu karar verir. |

## Klasör haritası (`src/`)

| Klasör | İçerik | Backend modülü |
|---|---|---|
| `shell/` | Uygulama kabuğu: şirket seçici, menü, yetenek (capability) tabanlı rota/denetim gizleme, `StateBlock`, komut paleti. Ayrıntı: [`src/shell/README.md`](src/shell/README.md). | (Api `Shell/`) |
| `ui/` | Ortak bileşenler (`Button`, `DataTable`, `Field`, `StatusIndicator`, `ConflictDiff`) ve tasarım token'ları. | — |
| `search/` | Genel arama. | (Api `Search/`) |
| `organization/` | Şirket, tesis, lokasyon. | `Organization` |
| `identity/` | Kullanıcı, rol, erişim talebi. | `Identity` |
| `settings/` | Ayarlar ekranları (güvenlik olayları ekranları dahil). | `Settings`, `SecurityEvents` |
| `audit/` | Denetim kaydı. | `Audit` |
| `cari/` | Cari (tek Türkçe klasör adı). | `Counterparty` |
| `product/` | Ürün, birim, fiyat listesi. | `Product` |
| `sales/` | Satış. | `Sales` |
| `purchasing/` | Satın alma. | `Purchasing` |
| `inventory/` | Stok, tahsis. | `Inventory` |
| `logistics/` | Yükleme, sevkiyat, tartım, transfer. | `Logistics` |
| `manufacturing/` | Üretim. | `Manufacturing` |
| `finance/` | Hazine ve cari finans. | `Finance` |
| `accounting/` | Muhasebe. | `Accounting` |
| `documents/` | Belge Kasası. | `Documents` |
| `work/` | Çalışma Merkezi (görev, onay). | `Work` |
| `reporting/` | Raporlar. | `Reporting` |
| `ai/` | AI paneli. | `AiKnowledge` |
| `test/` | Test kurulumu ve yardımcıları. | — |

## Bir modül klasörünün deseni

Her modül klasörü aşağı yukarı aynı parçalardan oluşur:

- **API istemcisi** (`*Api.ts`): elle yazılmış ince `fetch` katmanı. Komutlarda `Idempotency-Key` gönderir ve
  `Idempotency-Replayed` cevabını okur. Üretilmiş (generated) bir istemci henüz yoktur.
- **Sözleşme / decoder** (`contract.ts`, `*Contract.ts`): sunucu cevabını katı biçimde çözer. Beklenmeyen veya
  eksik alan varsa sonuç `null` olur ve ekran "malformed" durumunu gösterir (fail-closed).
- **Metin dosyası** (`*Text.ts`): kullanıcıya görünen bütün Türkçe metinler. Bileşenlerde sabit metin yazılmaz;
  kullanıcı metninde karar kimliği bulunmaz (Vitest kuralı korur).
- **Sayfalar** (`*Page.tsx`) ve testleri (`*.test.tsx`, `*.states.test.tsx`).

Uzak veri durumu `shell/uiState.ts` içindeki `RemoteViewState` ile sınıflanır ve `shell/StateBlock.tsx` ile
gösterilir: yükleniyor, boş, filtre sonucu boş, oturum yok, yetki yok, bulunamadı, çakışma, çevrimdışı, ağ hatası,
servis kullanılamıyor (503), bozuk cevap, eski veri. Para, miktar, tolerans ve formül değerleri ekranda yeniden
hesaplanmaz; backend hesaplayıcısının sonucu gösterilir.

Yeni ekran yazarken izlenecek kurallar ve örnek dosyalar: `.claude/skills/frontend-screen-states/SKILL.md`.
