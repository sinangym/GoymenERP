# 07 — Modül bazlı AI yetenekleri ve proaktif otomasyon (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.
> Temel ilke: **önce deterministik ERP servisi, sonra AI anlatımı.** AI hesap yapmaz; servis hesaplar, AI açıklar
> (AGENTS.md "Formula/UI/report aynı deterministic backend calculator'ı kullanır"). Tutar ve kişi adı içeren yanıtlar
> AI-D64 gereği buluta gitmez → deterministik şablon (bkz. 06 §2).

Sütunlar: **Var** = repoda karşılık gelen servis/araç [D]; **Eksik** = önce yazılması gereken deterministik servis;
**Veri kalitesi** = canlıda güvenilirlik koşulu; **AI rolü** = AI'ın gerçekten kattığı değer.

## 1. Finans

| Yetenek | Var | Eksik | Veri kalitesi koşulu | AI rolü | Öncelik |
|---|---|---|---|---|---|
| Vadesi geçen alacak listesi + takip önceliği | `finance.due-open-items`, party-aging | Önceliklendirme kuralı (yaş × risk; politika `OPEN-*`) | Açılış bakiyeleri doğru aktarılmış olmalı | Doğal dil sorgu → araç; şablonlu liste | P1 |
| Müşteri risk özeti (limit, açık sipariş, çek/senet) | Party credit panel, customer-instruments risk | `finance.party-risk-summary.v1` | Limit tanımları girilmiş | Neden-açıklaması (tutarsız) | P1 |
| Nakit akış tahmini (13 hafta) | — | FNS-D135 deterministik servis (canlı sonrası) | Vade, sipariş, satın alma termini güvenilir | Senaryo anlatımı | P3 |
| Banka mutabakat durumu | Ekstre içe aktarma + eşleştirme endpoint'leri | Durum özeti aracı | Ekstre düzenli yükleniyor | Eşleşmeyen satır için olası eşleşme **önerisi** (Seviye 2) | P2 |
| Kur farkı / döviz pozisyonu açıklaması | FNS-D158–164 kur farkı | Pozisyon raporu | TCMB kuru günlük | Açıklama | P3 |
| Cari mutabakat mektubu taslağı | — | Mutabakat özellik kararı (yok) | — | Taslak (Seviye 2) | `NEEDS-SINAN` |

## 2. Muhasebe (yıl 1 Mikro'da — YOL-D3)

Muhasebe defteri/e-Defter ilk yıl Mikro'da kalır; GöymenERP tarafında AI'ın muhasebe fişi üretmesi **kapsam dışıdır**.
Finance plugin'in `journal-entry` / `financial-statements` iş akışları ancak muhasebe GöymenERP'ye geçince (yıl 2+) ve
TDHP/VUK uyarlamasıyla değerlendirilir (bkz. 03 §5).

| Yetenek | Durum | AI rolü |
|---|---|---|
| Mikro'ya aktarım hata açıklaması | Aktarım/entegrasyon kayıtları var | Hata kodunu Türkçe açıklama + çözüm önerisi (Seviye 1) — P2 |
| Hesap planı eşleme kontrolü | Eşleme tabloları | Eşlenmemiş kalemleri listeleme (deterministik) + açıklama — P2 |
| Fiş/belge sınıflandırma önerisi | — | Yıl 2+; AI-D63 (serbest metin kapalı) yeniden değerlendirilmeli |

## 3. Satış ve ihracat

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Günlük satış özeti (sipariş/ton/teklif) | `sales.order-status`, `sales.quote-status`, control center | `sales.daily-summary.v1` | Sabah özeti (`work.morning-summary.v1` kapsamı) | P1 |
| Teklif takibi (süresi dolan, cevapsız) | Teklif durumları | Hatırlatma kuralı | Takip e-posta **taslağı** (`/ai/record-emails/preview`, Seviye 2) | P1 |
| Satır marj açıklaması | `sales.line-margin-explanation` | — | Marjın bileşenlerini açıklama (tutar şablonla) | P1 |
| Ürün/müşteri kârlılığı | — | `sales.margin-summary.v1` (SAT_S12 golden) | Trend anlatımı | P3 |
| İhracat belge kontrol listesi | İhracat modülü kayıtları | Eksik belge kuralı | Eksikleri listeleme | P3 |
| Fiyat önerisi | — | **AI'ya açılmaz** (fiyat politikası; "fiyat/formülü ekran içinde yeniden yazma" yasağı) | — | — |

## 4. Satın alma

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| HRC/hammadde fiyat geçmişi | `purchasing.invoice-variances` | `purchasing.price-history.v1` | Trend açıklaması | P2 |
| Fatura-sipariş fark açıklaması | invoice variances | — | Fark nedenini açıklama | P2 |
| Tedarikçi teyit taslağı | `ai.document-drafts.supplier-confirmation` | — | Taslak (Seviye 2) | P1 |
| Satın alma talep taslağı | — | Taslak servisi | Taslak + insan onayı (Seviye 2/3) | P4 |

## 5. Üretim (çelik boru/profil özelinde)

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Üretim emri / plan durumu | `manufacturing.order-status`, `plan-status`, `work-center-queue` | — | Sorgu → araç | P1 |
| Günlük üretim (ton, hat, vardiya, fire) | — | `manufacturing.daily-output.v1` | Özet + sapma açıklaması | P2 |
| Bobin → boru verim/fire analizi | Üretim kayıtları | Fire hesaplayıcı (formül golden; K3) | Açıklama, kök neden **önerisi** | P3 |
| Hat darboğazı uyarısı | İş merkezi kuyruğu | Eşik kuralı (eşik = `OPEN-*`, tahminle konmaz) | Uyarı metni | P3 |

## 6. Stok ve lojistik

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Stok pozisyonu (ürün/ölçü/kalite/lokasyon) | `inventory.stock-positions` | — | Doğal dil sorgu | P1 |
| Negatif stok denemeleri, bekleyen sayımlar | `inventory.negative-stock-attempts`, `pending-stock-counts` | — | Uyarı + açıklama | P1 |
| Yavaş dönen stok | — | `inventory.slow-moving.v1` | Liste + öneri | P3 |
| Geciken sevkiyat | `logistics.pending-shipments`, OTIF | `logistics.at-risk-shipments.v1` | Risk açıklaması, müşteri bilgilendirme **taslağı** | P2 |

## 7. Yönetim (Executive)

| Yetenek | Var | Eksik | AI rolü | Öncelik |
|---|---|---|---|---|
| Sabah özeti | `work.morning-summary.v1` zamanlı görev (kapalı) | Gerçek composer | Tutarsız anlatı + şablonlu rakamlar | P1 |
| Haftalık yönetim raporu | — | Deterministik rapor paketi (İP-21 yönetim görünümleri) | Anlatı (Opus, batch) | P3 |
| "Neden?" soruları (ör. bu ay sevkiyat neden düştü) | Kısmi araçlar | Karşılaştırma araçları | Çok araçlı plan + açıklama | P3 |

## 8. Proaktif otomasyon — kural motoru, sürekli LLM yok [Ö]

Uyarılar **deterministik kurallarla** üretilir (zamanlı görev / outbox olayı). LLM yalnız kullanıcı uyarıyı açıp
"açıkla" dediğinde veya sabah özetinde çağrılır → maliyet ve risk kontrol altında. Eşikler ve kurallar politika
kaydından okunur; **eşik değerleri tahminle konmaz** (`OPEN-*`).

**Uyarı kaydı alanları:**

| Alan | Açıklama |
|---|---|
| Neden (kural kimliği + insan dili) | Hangi kural, hangi koşul |
| Önem | Bilgi / Uyarı / Kritik (kural tanımından) |
| Kayıt | İlgili ERP kaydı bağlantısı (CompanyId kapsamlı) |
| Sorumlu | Rol/kişi (iş kuyruğu atama kuralıyla) |
| Öneri | Sabit metin veya AI açıklaması (Seviye 1) |
| Zaman | Oluşma, son görülme, son tarih |
| Durum | Açık / Görüldü / Ertelendi / Kapandı (audit'li) |

**İlk aday kurallar (eşikler `OPEN-*`):** vadesi X gün geçen alacak; kredi limiti aşımına yaklaşan müşteri; termini
yaklaşan ama üretimi başlamamış sipariş; negatif stok denemesi; bekleyen onayların SLA aşımı; eşleşmeyen banka satırı
yaşlanması; satın alma fatura farkı > tolerans (tolerans politika kaydından).

Mevcut iş kuyruğu (`work.inbox-awaiting-me`, `work.overdue-approvals`) ve zamanlı görev altyapısı (AI-D58–61) bu motorun
iskeletidir; yeni bir "AI ajanı" gerekmez.
