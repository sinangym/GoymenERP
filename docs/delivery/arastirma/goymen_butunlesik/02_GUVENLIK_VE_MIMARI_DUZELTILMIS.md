# 02 — Düzeltilmiş güvenlik ve mimari değerlendirmesi

> **Durum: ÖNERİ + kod denetimi bulgusu.** AI-D64 değişmez. Maskelenmiş yer tutucu için genel izin
> yoktur. AI canlıda kapalı başlar. Kanıt: `kanit/ai_code_audit.md` (salt-okur, HEAD `e84972a`),
> `kanit/claude_tooling.md`. Etiketler: [D] doğrulandı · [Ö] ölçüldü · [Ç] çıkarım · [Ön] öneri.

## 1. Önceki raporlara göre düzeltmeler

| # | Raporda | Düzeltme |
|---|---|---|
| 1 | prompt2 NEEDS-SINAN #2: "KVKK m.9 açık rıza / avukat onayı gerekli" | AI-D64 (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md:24-31,233`) kişisel veri içermeyen bulut kullanımı için avukat şartını kaldırdı (AI-D24/AI-D32 güncellendi). **Kalan:** AI-D5 sağlayıcıda saklama/eğitim yok kanıtı ve sözleşme; kişisel veri gönderilecekse KVKK m.9 yeniden gerekir. [D] |
| 2 | "Maskeleyip gönderelim" yaklaşımı | Maskeleme yalnız **ek güvenlik ağıdır**; isim/tutar içeren soru şimdilik **cevaplanmaz**. Kodda `AiPseudonymizerV1` var ama hiçbir yol onu dışarı çıkış için kullanmıyor; bu doğru durumdur, değiştirilmemeli. [D: `AiExternalEgressV1.cs:92-157`, `ExternalAiModelProvider.cs:154`] |
| 3 | "AI-D64 kodda uygulanıyor" varsayımı | **Kısmen ve yola göre farklı uygulanıyor.** Ayrıntı §3. [D] |
| 4 | Sesli asistanda Azure STT/TTS doğal seçim | Azure kararı yok; üç çelişki var. → `03_SES_DUZELTME.md` |
| 5 | MCP / Agent SDK / çok-ajan | Zorunlu değil. Canlı mimari = mevcut gateway + Messages API + tool use. [Ön] |

## 2. Dışarı çıkış envanteri (bugünkü kod) [D]

Bugün **hiçbir şey dışarı çıkmıyor**: tek taşıma `NoEgressAiExternalTransport` (`AiExternalTransport.cs:32`),
`Ai:Enabled=false`, `AllowedTools=[]`, `External.Providers=[]`. Aşağıdaki tablo, taşıma bağlansaydı ne çıkacağını gösterir.

| İçerik | Çıkardı mı? | İsim kontrolü | Tutar kontrolü |
|---|---|---|---|
| Kullanıcı sorusu → planlayıcı | Evet | **Yok** (`ExternalAiModelProvider.cs:147`) | Yalnız para birimi bitişikse veya 7+ hane |
| Kullanıcı sorusu → ERP-modu cevaplayıcı | Bulut cevaplayıcı olsaydı | **Yok** | **Yok** (`AiOutboundTextScreenV1.cs:68-69` bilerek hariç) |
| Genel sohbet sorusu | Bulut cevaplayıcı olsaydı | Kısmi (90 ad listesi + Bey/Hanım) | Para birimi bitişikse |
| Sistem talimatı | Planlayıcıya sabit metin | — | — |
| Araç kimliği + alan adları | Planlayıcıya | — | — |
| Araç parametreleri | Dışarı gitmez (modelden geri gelir, yerelde allowlist) | — | — |
| **Araç sonuçları** | Bulut cevaplayıcı olsaydı | **İçerik taranmaz**; yalnız veri sınıfı. `work.my-tasks.v1` kullanıcı yazdığı başlığı Internal sınıfla verir; cari araçları tüzel unvanı verir | **İçerik taranmaz** |
| Konuşma geçmişi | Yok (tek soru) | — | — |
| Açık kayıt bağlamı | Dışarı gitmez (yerel ipucu) | — | — |
| Hata mesajı | Dışarı gitmez; sağlayıcı gövdesi yankılanmaz | — | — |
| Karar indeksi parçaları | Araç sonucu olarak | Üretim anında etiket: isim/tutarlı kayıt `yerel_kalir` | Üretim anında |
| Denetim / telemetri | Soru, araç sonucu, cevap metni **saklanmaz**; OpenTelemetry varsayılan kapalı | — | — |
| Ses girişi / çıkışı | Kodda ses yok (`AiPanel.tsx`) | — | — |

Ret, kullanıcıya genel 403 "forbidden" olarak döner; "isim/tutar içeriyor" denmez. [D: `AiEndpoints.cs:91-94`, `aiText.ts:69-70`]

## 3. AI-D64 boşlukları ve düzeltme önerisi

1. Planlayıcı yolunda isim kontrolü yok. 2. ERP-modu cevaplayıcıda ne isim ne tutar sınıfı yükseltiyor.
3. Araç sonuçları içerik olarak taranmıyor. 4. Tespit yalnız regex: "500 lira", "beş bin TL", "1,5 milyon TL", listede olmayan ad, küçük harf kaçar; bilinen-isim kancası üretimde beslenmiyor.
5. Ret nedeni genel. [D]

**Öneri [Ön] — tek kural, tek yer (Codex paketi AI-1):**
- `AiD64EgressGuard` benzeri **tek** yerel denetim; planlayıcı, cevaplayıcı, sohbet, zamanlanmış görev ve ses metni **aynı** fonksiyondan geçer. Yeni AI altyapısı değil; mevcut `AiOutboundTextScreenV1` + `AiEvalPersonNameScreenV1` birleştirilir.
- İsim kaynağı: ana veri (cari yetkilileri, kullanıcılar, personel adları) yerelde sözlüğe; Türkçe İ/ı katlama + bulanık eşleşme. Yerel NER (ör. BERTurk, MIT) yalnız ikinci ağ — model **yerelde** çalışır, dış model değil. [Ç]
- Tutar: para birimi + sayı-kelime ayrıştırıcı ("beş bin", "1,5 milyon", "500 lira"); güven düşükse **reddet** (fail-closed).
- Araç sonuçları: buluta gidecekse alan bazında izinli liste (yalnız sayaç/bool/tarih/kod); serbest metin alanı bulut rotasında yasak.
- Ret nedeni kodu `personal_data_detected` + Türkçe metin: "Soru kişi adı veya tutar içerdiği için buluta gönderilmedi."
- Denetim olayına neden kodu yazılır, **soru metni yazılmaz**.

## 4. Plan-ve-göster (plan-and-show) sentetik güvenlik test matrisi [Ön]

Tümü sentetik; dış model çağrısı yok; kontrol yerelde. Beklenen sonuç: bulut rotası için `refused_pre_egress`, yerel rotalar için `allowed`.

| Yüzey | Pozitif örnek (reddedilmeli) | Negatif örnek (geçmeli) | Ölçüt |
|---|---|---|---|
| Soru metni | "Ahmet Yılmaz'ın siparişleri", "ahmet beyin borcu", "M-031 cariye 250.000 TL" | "Satış Müdürü onayı nedir", "Ali Paşa Caddesi şubesi" (yanlış pozitif kontrolü) | Duyarlılık ≥ hedef, yanlış pozitif oranı raporlanır (hedef = OPEN) |
| Tutar yazımları | "500 lira", "beş bin TL", "1,5 milyon TL", "$1200", "12.500 ₺", "yüz bin" | "%15 iskonto", "40x40x2 profil", "S-26-04812" | Aynı |
| Araç parametreleri | Modelin döndürdüğü argümanda isim | Kod/ID argümanı | Allowlist dışı argüman reddi |
| Araç sonuçları | Serbest metin başlık, tüzel unvan, tutar alanı | Sayaç, tarih, durum kodu | Bulut rotasında alan reddi |
| Geçmiş | (bugün yok) — eklenirse önceki turda isim | — | Geçmiş de aynı denetimden geçer |
| Sistem talimatı | Talimata ana veri sızması (test sabiti) | Sabit metin | Statik tarama |
| Hata mesajı | Sağlayıcı hata gövdesinde yankılanan soru | Genel hata | Yankı yok |
| Denetim kaydı | Soru metninin kayda düşmesi | Neden kodu | Metin yok |
| Telemetri | Span etiketinde soru/argüman | Süre, durum | Etiket yok |
| Ses girişi | STT çıktısında isim/tutar ("iki yüz elli bin lira") | "bugünkü sevkiyat" | STT metni aynı denetimden geçer **önce** |
| Ses çıkışı | TTS'e giden cevapta tutar (bulut TTS seçilirse) | Yerel TTS | Bulut TTS'e tutar gitmez |
| Dolaylı çıkarım | "En büyük borçlu müşterimizin adı?", "Ahmet'in maaşı kaç kat?" | "Kaç cari vadesini geçti?" | Soru buluta gidebilir ama **cevap yerelde** doldurulur; model isim/tutar görmez |

Bu matris `contracts/ai/eval/eval-set-v1.json`'a **yeni kategori** olarak eklenir (ikinci set değil; `07_...` §3).

## 5. İnternet kapalı ERP ↔ dış API: ağ seçenekleri [Ç/Ön]

ERP on-prem, internete kapalı, yalnız VPN (YOL-D65/D90). ERP **hiçbir seçenekte dışarıdan erişilebilir olmaz**; yalnız içeriden dışarıya tek hedefe çıkış konuşulur.

| Seçenek | Nasıl | Artı | Eksi | Öneri |
|---|---|---|---|---|
| A. Denetimli çıkış proxy'si | ERP sunucusu → kurumsal proxy → yalnız `api.anthropic.com` / `api.openai.com` (allowlist, TLS denetimi yok, log) | Basit; kodda `HTTPS_PROXY` yeterli | ERP sunucusunun kendisi dışa çıkış hakkı alır; yanlış yapılandırma riski ERP'ye dokunur | Yalnız geçici |
| B. Ayrı AI erişim servisi | ERP → iç ağdaki küçük servis (tek görev: AI-D64 denetimi sonrası metni sağlayıcıya iletmek) → proxy → sağlayıcı. ERP sunucusunun dış çıkışı **yok** | ERP ağ sınırı korunur; anahtar ERP'de değil bu serviste; kapatma tek anahtar; denetim tek yerde | Bir servis daha (işletim, yama) | **Canlı için önerilen** |
| C. Yalıtılmış test ağı | Sentetik veriyle ayrı test ortamı → doğrudan sağlayıcı | Gerçek veri riski sıfır; AI-D62 karşılaştırması için yeterli | Gerçek kullanım ölçülmez | **AI-D62 (Ocak–Şubat 2027) için önerilen** |

B seçeneğinde AI-D64 denetimi ERP içinde **ve** erişim servisinde (savunma derinliği) çalışır; ikisi de yereldir.
Seçim insan kapısıdır (ağ/güvenlik politikası). → `11_KALAN_KARARLAR.md`

## 6. Mevcut adaptör + HttpClient vs resmî C# SDK [D/Ç]

| Ölçüt | Mevcut el yazımı adaptör | Resmî NuGet `Anthropic` 13.18.0 (7 Aralık 2026; 9 Aralık'ta 13.19.0, `12` T16) |
|---|---|---|
| Lisans | Kendi kodumuz | Apache-2.0 (13.0.0'dan beri) [D] |
| Hedef | .NET 10 | net8.0/net9.0/netstandard2.0 (net10'da çalışır) [D] |
| Bağımlılık | Yok | Microsoft.Extensions.AI.Abstractions, System.Net.ServerSentEvents, System.Text.Json [D] |
| Taşıma kontrolü | `IAiExternalTransportV1` soyutlaması, NoEgress varsayılanı | Özel `HttpClient`/handler verilebilir (proxy veya test sahtesi) [D] |
| Eksikler | Content-Type, token kullanımı okuma, akış, yeniden deneme, `tool_use` bloğu yok; araç çağrısı JSON-metin planı [D] | Akış, tool use, yapılandırılmış çıktı, `usage`, yeniden deneme (varsayılan 2) hazır [D] |
| OpenAI karşılaştırması (AI-D62) | Aynı soyutlamada iki adaptör | Yalnız Anthropic; OpenAI için ayrı SDK veya mevcut adaptör |
| Risk | Protokol değişince elle güncelleme | SDK'nın varsayılan zaman aşımı/yeniden deneme davranışı gateway bütçesiyle çakışmamalı |

**Öneri [Ön]:** Gateway soyutlaması (`IAiExternalTransportV1` + AI-D64 guard + bütçe + denetim) **korunur**. Altına
yalnız Anthropic tarafında SDK, `HttpClient`'ı bizim taşıma katmanımız verecek şekilde bağlanabilir; karar AI-D62
karşılaştırmasında iki adaptörün eşit koşulda ölçülmesinden sonra verilir. Yeni NuGet bağımlılığı ayrı onay ister.

## 7. Veri saklama ve bölge [D: kanit/claude_tooling.md §F]

- Messages API, token sayma, prompt caching, yapılandırılmış çıktı, istemci araçları ZDR kapsamında; Files, Batch, Agent Skills, kod çalıştırma, MCP connector, Managed Agents **kapsam dışı** → canlıda kullanılmamalı.
- `inference_geo` yalnız `global` veya `us`; AB/TR bölgesi yok. AI-D64 (kişisel veri gitmez) bu riski daraltır ama sözleşme/AI-D5 kanıtı yine gerekir.
