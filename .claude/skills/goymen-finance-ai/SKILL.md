---
name: goymen-finance-ai
description: Use when designing or reviewing finance, accounting, tax, management-finance or cash features in Göymen ERP, or adapting Anthropic finance/SMB plugin workflows (reconciliation, close, variance, cash forecast, counterparty reconciliation) to Turkey - TDHP/VUK/KDV/e-Fatura context, deterministic backend calculators, the rule that the LLM never does financial math, legislation items that need YMM/mali müşavir confirmation, and which foreign GAAP/SOX patterns must not be applied directly.
---

# Göymen finans + AI (Türkiye uyarlaması)

> **Durum:** Mevzuat satırları tarih ve kaynakla doğrulanmadıkça **çıkarım**dır; oran, eşik, süre ve kur türü
> mali müşavir/YMM ile teyit edilmeden koda veya Ayarlar varsayılanına dönüşmez. Bu skill **ÖNERİ — karar
> değildir**; kilitli kararlar `docs/decisions/**` içindedir (FNS-*, KLN-*, YOL-*).

## Sert kurallar

1. LLM finansal hesap yapmaz: toplam, fark, oran, kur çevrimi, vergi, yaşlandırma, tahmin — hepsi deterministik
   backend calculator'ında. AI yalnız aracın döndürdüğü sayıyı alıntılar (gateway "numbers only from tools").
2. Tutar geçen içerik bulut modele gitmez (AI-D64). Finans soruları bu yüzden bugün cevaplanmayabilir; bu beklenen
   davranıştır, maske ile aşılmaz.
3. Formül/tolerans/eşik sabit kodlanmaz; Ayarlar'dan sürümlü okunur. Açık politika `OPEN-*` olarak kalır.
4. Para birimleri karıştırılmaz; `Money`/`ExchangeRate` value object'leri; kur türü (alış/satış/efektif) açık.
5. Yabancı GAAP/SOX kuralları doğrudan uygulanmaz; iş akışı fikri alınır, kural TDHP/VUK'a göre yazılır.
6. Yeni yönetim finansı özelliği önce mevcut kapsam kararlarıyla karşılaştırılır (DEC-GOV-007 ertelenenler, FNS-*).

## Türkiye bağlamı (doğrulama gerektirir)

| Konu | Durum | Not |
|---|---|---|
| Form Ba/Bs | 565 s.n. VUK GT ile kaldırıldı (Eylül 2024 döneminden) | Ba/Bs modülü/eşiği kurulmaz; Settings yasal takviminde kalan kayıt ayrıca incelenir |
| Demir-çelik KDV tevkifatı | KDV GUT I/C-2.1.3.3.8, 5/10 | Kısmi tevkifat sınırı yıllık güncellenir — YMM teyidi |
| Bağımsız denetim eşikleri | Yıllık CBK ile değişir | Denetçi/YMM teyidi |
| Hesap planı | TDHP; eşleme Ayarlar'dan değiştirilebilir (KLN-D7) | FNS-D149/FNS-D150 eşleme kararları |

## Anthropic finans iş akışlarını uyarlarken

- Mutabakat/kapanış/varyans adımlarını ERP verisiyle eşle; hesap backend'de, anlatım AI'da.
- Eklentiler canlı sisteme olduğu gibi yüklenmez; üçüncü taraf MCP açılmaz. Uzmanlık içeriği AiKnowledge
  hattına "uzmanlık" kaynağı olarak, grup onayıyla girer (ikinci bilgi tabanı yok).
- Apache-2.0 kaynaktan uyarlanan metin atıfla işaretlenir.
