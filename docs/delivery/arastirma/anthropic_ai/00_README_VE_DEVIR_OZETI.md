# 00 — Anthropic AI araştırma seti: dizin, devir özeti ve ilk teslim soruları (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir, uygulama başlamamıştır.** Hiçbir paket kurulmadı, API anahtarı
> oluşturulmadı, harici servise bağlanılmadı, şirket verisi paylaşılmadı, commit/push/deploy yapılmadı.
> Kaynak önceliği AGENTS.md'deki gibidir; çelişkide `KARAR_SICILI.md` ve tarihli `SINAN_KARARLARI_*` geçerlidir.

## Gösterim

- **[D] Doğrulanmış** — repo kodu/dokümanı veya resmî kaynakta okunarak teyit edildi.
- **[Ç] Çıkarım** — doğrulanmış bilgiden türetildi; ölçülmedi.
- **[Ö] Öneri** — onay bekleyen tavsiye.

## Dizin

| Dosya | İçerik |
|---|---|
| [01](01_MEVCUT_DURUM_ENVANTERI.md) | Bağlayıcı çerçeve, mevcut AI katmanı (kodda var, kapalı), istenen ↔ mevcut |
| [02](02_ANTHROPIC_EKOSISTEM_KATALOGU.md) | Anthropic skill/plugin/SDK kataloğu, lisans, yüzey matrisi, ZDR/saklama, fiyat |
| [03](03_FINANCE_PLUGIN_ANALIZI.md) | Finance plugin envanteri, yeniden kullanılabilir parçalar, Türkiye uyarlaması |
| [04](04_SMALL_BUSINESS_PLUGIN_ANALIZI.md) | Small Business plugin envanteri, connector soyutlaması, örtüşme |
| [05](05_YENIDEN_KULLANIM_MATRISI.md) + [CSV](05_YENIDEN_KULLANIM_MATRISI.csv) | A–E yeniden kullanım matrisi (30 alan) |
| [06](06_AI_MIMARISI_MCP_GATEWAY_ARAC_KATALOGU.md) | Mimari seçenekler, gateway/MCP/Agent SDK, araç kataloğu, ajan yapısı |
| [07](07_MODUL_AI_YETENEKLERI.md) | Modül bazlı yetenekler, proaktif kural motoru |
| [08](08_SESLI_ASISTAN_VE_AI_KOMUTA_MERKEZI.md) | ULTRON/CodeXR gerçeklik kontrolü, Türkçe ses, Command Center |
| [09](09_GUVENLIK_YETKI_ONAY.md) | Seviye 0–4, yetki katmanları, KVKK, tehdit modeli |
| [10](10_MALIYET_ANALIZI.md) | Birim fiyat, senaryolar, efor |
| [11](11_TEST_KABUL_VE_AI_LAB.md) | AI Integration Lab (15 prototip), test alanları — hiçbiri "geçti" değil |
| [12](12_YOL_HARITASI_VE_ILK_PAKET.md) | P0–P6, NEEDS-SINAN listesi, ilk onaylanabilir paket |

## Erişilemeyen / doğrulanamayan kaynaklar

agentskills.io, privacy.claude.com, academy.claude.com, codexrui.com, elevenlabs.io sayfaları otomatik erişime kapalıydı;
api.github.com hız sınırına takıldı (depolar git ile okundu). "ULTRON" adlı bir Emergent ürünü bulunamadı. CodeXR
"Friday" bileşeninin lisansı doğrulanamadı. `doc-coauthoring` skill lisansı net değil. İstemdeki `/income-statement`
ve `/run-campaign` komutları mevcut plugin sürümlerinde yok (komutlar 2026-03-13'te skill'lere taşındı).

## Faz devir özeti

| Faz | Durum | Çıktı |
|---|---|---|
| 1 Mevcut durum envanteri | Tamam | 01 |
| 2 Anthropic ekosistem taraması | Tamam (bazı siteler erişilemedi) | 02, 03, 04 |
| 3 Yeniden kullanım matrisi | Tamam | 05 (.md + .csv) |
| 4 Mimari + araç kataloğu | Tamam | 06, 07 |
| 5 Ses + Command Center | Tamam (tasarım kararı açık) | 08 |
| 6 Güvenlik, maliyet, test | Tamam (ölçüm yok) | 09, 10, 11 |
| 7 Yol haritası + ilk paket | Tamam, **onay bekliyor** | 12 |

**En önemli bulgu [D]:** GöymenERP'de AI katmanı **kodda büyük ölçüde hazır ama kapalı** (panel, gateway, 33+15 READ
aracı, önizleme/onay/yürütme hattı, bütçe defteri, audit, zamanlı sabah özeti). Eksik olan: gerçek Claude taşıyıcısı,
gerçek composer, rol grant'ları, ses ve Command Center ekranı. Anthropic plugin'leri **kod içermez**; değerleri iş akışı
ve talimat şablonlarıdır.

## İlk teslim sorularının kısa cevabı

1. **Claude Code'a eklenebilecek Anthropic çözümleri:** resmî plugin'ler (csharp-lsp, code-review, security-guidance,
   skill-creator, mcp-server-dev), Office skill'leri (docx/xlsx/pptx/pdf, Apache-2.0), Finance/SMB plugin'leri (inceleme
   amaçlı). [D] — 02
2. **Canlı ERP'de kullanılabilecek:** yalnız **Messages API + tool use** (+ prompt caching, structured outputs). Skills
   API, Files, Batch, MCP connector, Managed Agents ZDR dışı ve/veya public internet ister → canlıda yok. [D/Ç] — 02, 06
3. **Yalnız prompt/iş akışı olanlar:** Finance (8 skill) ve Small Business (44 skill) plugin'lerinin tamamı. [D] — 03, 04
4. **Yeniden kullanılabilir kod içerenler:** Office skill'lerinin Python betikleri; resmî C# SDK ve MCP C# SDK
   (Apache-2.0). Finance/SMB'de kod yok. [D] — 05
5. **Finance plugin'den alınabilecekler:** mutabakat/varyans analizi iş akışları, kontrol listeleri, rapor şablonları —
   TDHP/VUK/KDV/TFRS uyarlamasıyla; SOX uygulanmaz. Muhasebe yıl 1 Mikro'da olduğu için çoğu P6. — 03
6. **Small Business plugin'den alınabilecekler:** `shared/` kural dosyaları (ton, onay, güvenlik), müşteri takip ve
   tahsilat hatırlatma akışlarının yapısı; ABD bordro/vergi ve 35 MCP sunucusu alınmaz. — 04
7. **Sıfırdan yazılmayacaklar:** AI panel, gateway, araç kataloğu, onay hattı, audit, bütçe, zamanlı görev (zaten var);
   Claude istemcisi (C# SDK veya mevcut adaptör); skill yapısı (skill-creator). — 05, 06
8. **Yalnız connector değişikliği yetenler / iş mantığı değişikliği isteyenler:** SMB `~~` yer tutucuları ERP aracına
   bağlanabilir; ama Türkiye vergi/muhasebe, onay politikası ve tutar gizliliği iş mantığı değişikliği ister. — 04 §5
9. **ERP'de zaten var olanlar:** bkz. 01 §2–3 (panel, 41 AI endpoint, araçlar, önizleme/onay, eval seti, bilgi indeksi).
10. **MCP / AI Gateway gerekli mi:** Gateway **var ve gerekli**; MCP canlıda **gereksiz**, yalnız opsiyonel iç
    analist kullanımı (P5). — 06 §1, §4
11. **Agent SDK gerekli mi:** **Hayır** (canlı ERP için); geliştirmede Claude Code yeterli. — 06 §5
12. **ULTRON benzeri asistan nasıl eklenir:** mevcut AiPanel'e bas-konuş (PTT) → STT → mevcut AiAskService → READ
    araçları → deterministik şablon → TTS. Sürekli dinleme kapalı, ses onay değildir. — 08
13. **En iyi Türkçe ses çözümü:** Azure Speech tr-TR (phrase list, .NET SDK, container seçeneği); yerel alternatif
    faster-whisper (GPU). ElevenLabs Agents/Emergent uygun değil (ERP'nin internete açılmasını ister). — 08
14. **Türk muhasebesine uyarlanacak alanlar:** TDHP, VUK, KDV/tevkifat (KLN-D12), stopaj, kur farkı (FNS-D158–164),
    e-Belge/e-Defter (Mikro), Ba/Bs, TMS/TFRS/BOBİ FRS. — 03 §5
15. **En yüksek fayda / en düşük maliyet:** sabah özeti, vadesi geçen alacak + risk sorgusu, stok/üretim durum sorguları,
    teklif takip e-posta taslağı — hepsi mevcut araçlarla, Haiku/Sonnet ile ≈ $1–9/kullanıcı/ay. — 07, 10
16. **Canlı öncesi / sonrası:** Öncesi yalnız P0 (geliştirme araçları, doküman) ve AI-D62 hazırlığı; AI canlıda kapalı
    başlar, P1+ canlı sonrası. — 12
17. **Toplam süre ve aylık maliyet:** P0–P2 ≈ 6–9 hafta; işletme ≈ $50–250/ay (GDC ölçeği), senaryo tablosu 10'da. [Ç]
18. **İlk onaylanabilir paket:** "Paket A — Hazırlık": araştırma setini commit + draft PR, resmî geliştirme plugin'leri,
    4 proje skill taslağı, AI Lab tasarımı. ERP'ye, veriye, anahtara dokunmaz. — 12 §4
**Ek — açık kararlar:** 12 §3'teki 10 `NEEDS-SINAN` maddesi (AI-D64 maskeleme, KVKK, ses sağlayıcı, tasarım dili, C# SDK,
    plugin kurulumu, MCP, mutabakat, canlı eşikleri, uyarı eşikleri).
