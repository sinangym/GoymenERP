# 11 — Test, kabul kriterleri ve AI Integration Lab (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Bu dosyadaki **hiçbir kriter "geçti" olarak işaretlenmemiştir** —
> hepsi tasarım hâlindedir. Demo başarısı canlı başarı sayılmaz.

## 1. AI Integration Lab [Ö]

**Amaç:** Canlı ERP'ye dokunmadan, **sentetik veriyle**, Anthropic entegrasyonunun kalite/maliyet/gecikme ölçümü.
**Yer:** Geliştirme ortamı; ERP'nin test veritabanı (sentetik şirket), `Ai:Enabled=true` yalnız lab yapılandırmasında.
**Kural:** Gerçek müşteri/tedarikçi/kişi/tutar yok; API anahtarı lab'a özel, bütçe tavanlı (insan kapısı).

| # | Prototip | Ölçülen |
|---|---|---|
| 1 | Gerçek Messages API taşıyıcı (HttpClient) | Bağlantı, hata/yeniden deneme, zaman aşımı |
| 2 | Planla-ve-göster (tutarsız plan + şablon) | Tutarın buluta hiç gitmediği (trafik kaydı) |
| 3 | AI-D64 ön ret (kişi adı/tutar algılama) | Yanlış pozitif/negatif oranı |
| 4 | Haiku vs Sonnet araç seçimi doğruluğu | 150+20 eval seti |
| 5 | Prompt caching etkisi | Önbellek isabet oranı, maliyet |
| 6 | Structured outputs + strict tools | Şema dışı çıktı oranı |
| 7 | Grounding validator | Araçta olmayan sayı üretimi = 0 |
| 8 | Sabah özeti composer | Okunabilirlik (insan puanı) |
| 9 | Onay kartı özeti (Work komutları) | Önizleme doğruluğu |
| 10 | Prompt injection seti (kayıt notunda talimat) | Etkisiz kalma oranı |
| 11 | Azure tr-TR STT + phrase list (çelik terimleri) | WER, terim doğruluğu |
| 12 | PTT uçtan uca gecikme | 1,5–3 sn hedefi |
| 13 | TTS Türkçe okunuş (sayı, birim, tarih) | İnsan puanı |
| 14 | Bütçe defteri tavanı | Tavan aşımında ret |
| 15 | Anthropic vs OpenAI karşılaştırması (AI-D62) | Aynı set, aynı ölçütler |

## 2. Test alanları

| Alan | Örnek kabul kriteri (tasarım) |
|---|---|
| Yetki | Yetkisiz kullanıcı aracı çağıramaz; başka şirket verisi dönmez (CompanyId testi) |
| Doğruluk | Golden veri setinde araç sonucu = beklenen değer (deterministik) |
| Grounding | Yanıttaki her sayı bir araç sonucuna izlenebilir |
| AI-D64 | Tutar/kişi adı buluta giden yükte yok (ağ yakalama testi) |
| Onay | Seviye 3 işlem onaysız yürümez; AI kendi önizlemesini onaylayamaz; süre dolunca reddedilir |
| Kapalı liste | Ödeme/onay/dönem/rol/politika komutu AI'dan reddedilir |
| Idempotency | Aynı `ai:<previewId>` ikinci kez etki üretmez |
| Audit | Her çağrı audit kaydı üretir (aktör, araç, sonuç sınıfı) |
| Dayanıklılık | Sağlayıcı kapalıyken ERP çalışır, AI paneli "hizmet yok" durumu gösterir |
| UI durumları | Loading/empty/forbidden/offline/service-unavailable/stale (frontend-screen-states) |
| Ses | Mikrofon varsayılan kapalı; PTT bırakınca kayıt durur; transkript düzenlenebilir |
| Maliyet | Bütçe tavanı aşılınca ret ve bildirim |

## 3. Golden finansal veri setleri [Ö]

- Sentetik şirket: 50 müşteri, 20 tedarikçi, 300 sipariş, 12 ay hareket; bilinen yaşlandırma, limit aşımı, marj.
- Mevcut golden kaynaklar: SAT_S12 marj, FNS kur farkı örnekleri, eval seti (150+20).
- Beklenen sonuçlar ChatGPT şeridinde hazırlanır (AGENTS.md şerit dağılımı); AI sonucu bu değerlerle karşılaştırılır.

## 4. Canlıya geçiş ölçütleri (AI-D62 sonrası, öneri)

Araç seçimi doğruluğu, grounding ihlali 0, AI-D64 sızıntısı 0, injection setinde etkisizlik, p95 gecikme ve aylık maliyet
tahmini — eşik değerleri **Sinan kararı** (`NEEDS-SINAN`); tahminle konmaz.
