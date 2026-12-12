# 05 — Yönetim finansı kapsamı ve Türk mevzuatı doğrulaması

> **Durum: ÖNERİ.** YOL-D3 (resmî defter ve e-Defter 1. yılda Mikro'da) **değişmez**. Kullanıcı görüşü
> (9 Aralık 2026): yönetim finansı ikinci yıla otomatik ertelenmemeli. Bu doküman her özelliği mevcut kapsam
> kararıyla **tek tek** karşılaştırır; hiçbir `OPEN-*` kapatmaz, eşik/formül seçmez. LLM finansal hesap yapmaz.
> Kanıt: `kanit/plans_inventory.md` §4, `kanit/tr_mevzuat.md`.

## 1. Özellik bazında karşılaştırma

| Özellik | Kullanıcı görüşü (9 Aralık) | Mevcut karar / durum [D] | Çelişki? | Öneri [Ön] |
|---|---|---|---|---|
| Resmî defter, e-Defter, beyanname | Mevcut karar korunur | YOL-D3: Mikro | Yok | Değişmez |
| Nakit akışı / 13 haftalık plan | Beklemesin | FNS-D135: **canlı sonrası, flag**; OPEN-011 (tampon/kaynak önceliği) açık; kod yok | **Var** (zamanlama) | FNS-D135'in "canlı sonrası" ifadesi kullanıcı kararıyla öne çekilebilir; tampon politikası OPEN-011 olarak kalır. Hesap tek servis (06). → karar sorusu |
| Cari mutabakat (dış müşteri, mutabakat mektubu) | Dahil edilsin (öneri) | **Kararsız**; boşluk analizinde P2 (`ERP_BOSLUK_ANALIZI_v1.md:67`). Şirketler arası mutabakat FNS-D132 kararlı (İP-16) | Yok (boşluk) | Yeni kapsam kararı gerekir. Kanuni zorunluluk bulunamadı (iç kontrol/denetim uygulaması) → sıklık/eşik `OPEN-*` |
| Banka mutabakatı | Beklemesin | **Kararlı ve kodda** (WP12, FNS-D130/131) | Yok | Mevcut |
| Müşteri kârlılığı | Beklemesin | **Ertelendi** (DEC-PRDCT-009); satır marjı var (SAT-S12, YOL-D70 düşük marj uyarısı) | **Var** | Satır marjından müşteri toplamı (aynı hesaplayıcı) ilk adım olabilir; detaylı maliyet dağıtımı DEC-PRDCT-009'da kalır. → karar sorusu |
| Ürün kârlılığı | Beklemesin | **Ertelendi** (DEC-PRDCT-009; YOL-D63 dalga 3 maliyet dağıtımına bağlı) | **Var** | Dalga 3 öne alınmadan tam kârlılık mümkün değil [Ç]; ara çözüm "brüt satır marjı ürün kırılımı" etiketiyle |
| Maliyet sapması | Beklemesin | Kısmen kodda (üretim maliyet farkları, satınalma fatura farkları); yönetim analizi kararsız | Kısmen | Standart maliyet sapma spec'i (Anthropic kaynaklarında yok) ChatGPT şeridinde |
| HRC maliyet analizi | Beklemesin | **Kararsız / kısmen dışlandı**: endeks fiyat SAT-D450 ile reddedildi; HRC yalnız ürün ailesi | Kısmen | Endeks değil, **gerçekleşen alım maliyeti** analizi (bobin girişi → mamul) önerilebilir; SAT-D450 değişmez |
| Tahsilat performansı | Beklemesin | Kısmen: yaşlandırma raporu (YOL-D30), uyarı (YOL-D70), yönetim görünümü (YOL-D71/İP-21); DSO tanımı yok | Yok | DSO/ortalama gecikme KPI tanımı (06) — FormulaId onayı insan kapısı |
| Yönetim raporları (genel) | Beklemesin | Kısmen kararlı: FNS-D133 basit konsolidasyon, FNS-D161 kur değerleme, FNS-D137 GRNI, YOL-D71 görünümleri | Yok | İP-21 kapsamında; tek KPI servisi |
| İşletme sermayesi | Beklemesin | **Kararsız**; hiç geçmiyor | Yok (boşluk) | DSO/DIO/DPO formülleri (04 §4) ile yeni kapsam kararı |
| Yönetim gelir tablosu | Veri yeterliyse beklemesin | **Kararsız**; mizan + denetçi paketi var; bütçe 1. yıl yok (YOL-D71) | Yok (boşluk) | Mizan → yönetim sınıflaması eşlemesi (MM ile); "resmî değildir" etiketi zorunlu |

**Sonuç [Ç]:** Gerçek çelişki üç kalemde: nakit planı zamanlaması (FNS-D135), müşteri/ürün kârlılığı (DEC-PRDCT-009).
Diğerleri ya kodda/kararlı ya da karar boşluğu. Hiçbiri tahminle etkinleştirilmez; sorular `11_KALAN_KARARLAR.md`'de.

## 2. Mevzuat doğrulaması (özet)

**Sınırlama [D]:** resmigazete.gov.tr, gib.gov.tr ve mevzuat.gov.tr bu oturumun ağından **açılamadı**. Her satır
"arama ile bulundu, resmî metin açılmadı" niteliğindedir; alıntılar arama özetidir. Bağlayıcı sistem kuralına
dönüşmeden önce **her** oran, eşik, süre ve kur türü mali müşavir/YMM ile teyit edilmeli; KVKK soruları avukatla.

| Konu | Bulgu | Güven | Onay |
|---|---|---|---|
| Form Ba/Bs | **Kaldırıldı** (565 s.n. VUK GT, RG 25.09.2024; Eylül 2024 döneminden itibaren). ERP'de Ba/Bs modülü/eşiği kurulmaz. **Kod bulgusu [D]:** Settings yasal takvim kataloğu hâlâ `BaBsForms = 4` taşıyor (`SettingsLegalDeadlineCalendarV1.cs:27`, YOL-D4 (c)); prompt2 de "5.000 TL Ba/Bs" diyor. Kod değiştirilmedi → MM teyidi + karar (11) | Yüksek | MM + karar |
| KDV 1 / KDV 2 / Muhtasar | 28 / 25 (kaynaklar çelişkili) / 26; GİB sık uzatıyor → takvim parametresi, sabit kod değil | Orta | MM |
| Demir-çelik KDV tevkifatı | **I/C-2.1.3.3.8** (prompt'taki I/C-2.1.3.4.x yanlış), 5/10 (01.11.2022'den); boru ve profil kapsamda; kısmi tevkifat sınırı 2026'da KDV dahil 12.000 TL; 2027 sınırı doğrulanmadı | Oran yüksek, sınır orta | **YMM zorunlu** (ürün bazında kapsam) |
| e-Defter berat | e-Defter GT s.n. 5 (RG 08.11.2024): aylıkta 4. ayın 10'u (GV) / 14'ü (KV); eski "3. ayın sonu" geçersiz; 2025'ten beri bilanço esasındaki herkes e-Defter'de | Orta | Mikro tarafı; ERP'de kural yok |
| Saklama | VUK 253: 5 yıl; TTK 82: 10 yıl → tacir için 10 yıl. Retention/imha ayrı politika (`OPEN-*`) | Yüksek | MM + politika |
| Yıl sonu değerleme | Dövizli alacak/borç TCMB döviz alış, kasa efektif alış (vergi tarafı). Not: FNS-D160 yönetim tarafında TCMB satış kuru diyor — iki defter farkı raporlanmalı | Orta-yüksek | **MM** |
| Kur farkı KDV | Değerleme farkı KDV'siz; tahsilatta gerçekleşen fark KDV matrahına girer, fatura gerekir | Orta | **MM** (FNS-D162 akışıyla birlikte) |
| Enflasyon düzeltmesi | 2025–2027 vergi tarafında yapılmaz: VUK geçici 37, **7571** s. Kanun (RG 25.12.2025); prompt'taki 7566 yanlış atıf. TMS 29/BOBİ tarafı doğrulanmadı | Orta-yüksek | MM |
| Raporlama çerçevesi / bağımsız denetim | 2026 eşikleri (CBK 11066, RG 17.03.2026): aktif 500 m TL, net satış 1 milyar TL, 150 çalışan; 3'ten 2'si art arda 2 dönem | Orta | Denetçi/YMM |
| e-Fatura / e-Arşiv / e-İrsaliye | e-Fatura 3 m TL; demir-çelik imal/ithal/ihraç eden için e-İrsaliye 10 m TL; 2026 e-Arşiv ve 598 s.n. (24.11.2026, 2027 değişiklikleri) **doğrulanmadı** | Orta/düşük | MM |
| Cari mutabakat | Genel kanuni zorunluluk **bulunamadı** (zayıf bulgu); fatura süresi VUK 231/5 azami 7 gün | Orta | MM |
| KVKK yurt dışı aktarım | 7499 s. Kanun, 01.06.2024; kademeli rejim; standart sözleşme imzadan itibaren 5 iş günü içinde bildirim | Yüksek | **Avukat** |
| THP | 120, 191, 320, 360, 391 doğrulandı; ERP–Mikro alt hesap eşlemesi MM ile | Yüksek | MM (eşleme) |

Tam tablo ve kaynak bağlantıları: `kanit/tr_mevzuat.md`. Resmî sitelere erişim açılırsa metinler açılıp alıntılar kelimesi kelimesine yeniden kontrol edilmelidir.
