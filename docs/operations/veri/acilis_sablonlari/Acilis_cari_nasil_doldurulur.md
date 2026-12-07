# Cari açılış dosyası — nasıl doldurulur (BT ve Muhasebe için kısa not)

Dosya: `Acilis_cari_GDC_sablon_v1.xlsx`. Bu xlsx hazırlık ve kontrol içindir; sisteme xlsx olarak yüklenmez. Kolon adlarını ve sırasını değiştirmeyin. Veri 2. satırdan başlar.

**Yükleme biçimi:** Sistem cari açılışında yalnız CSV okur (UTF-8, virgül ayraçlı; ekran yalnız `.csv` kabul eder). Yüklemeden önce yalnız ilk sayfa (`counterparties`) CSV'ye dönüştürülür:

```
python3 uretici/xlsx_to_csv.py Acilis_cari_GDC_sablon_v1.xlsx counterparties cari.csv
```

Araç yalnız dolu satırları yazar; tarihler YYYY-MM-DD, ondalık ayıracı noktadır. Türkçe Excel'in "Farklı kaydet → CSV" çıktısı `;` ayraçlı olur; sistem bu dosyayı reddeder.

1. **Kapsam:** Mikro 120 ve 320 hesaplarındaki, son 2 yılda hareketi veya açık bakiyesi olan cariler (KIM-D109/D110). Önce 20–30 cari gönderin, sonra tam döküm (YOL-D77).
2. **Her Mikro hesabı ayrı satırdır.**
   - 120 hesabı: `roles = Customer`.
   - 320 hesabı: `roles = Supplier`.
   - `sourceSystem = MIKRO`; `sourceId` ve `integrationCode` = o hesabın Mikro kodu.
   - Aynı firmanın iki hesabı aynı VKN ile tek cariye bağlanır. Sistem ilk satırın adresini fatura adresi olarak tutar; sonraki satırın adresi teslimat (`delivery`) adresi olarak yazılır, telefon ve e-postası alınmaz (`contact_not_applied` uyarısı). Kontrol bu satırları turuncu bilgiyle gösterir.
3. **Vergi kimliği:** `taxId` alanına VKN (10) veya TCKN (11) metin olarak yazılır. Yer tutucu yazılmaz. Yurt dışı caride `taxId` boş kalır; `foreignCountryCode` zorunlu, `foreignTaxNumber` isteğe bağlı. İkisi birlikte yazılmaz. `taxId`'nin baş/son boşluğunu sistem kırpar (turuncu bilgi).
4. **Adres:** Mikro'daki adres `billing` olarak yazılır. Adres varsa `addressPurpose`, `addressLine1` ve `countryCode` zorunlu. Ülke kodları (`countryCode`, `foreignCountryCode`) iki harf A–Z. Telefon ve e-posta Mikro'da varsa yazılır; e-posta tek `@` ile geçerli bir adres olmalı. Kontrol'deki e-posta kuralı sistem kuralının yaklaşık taklididir; son söz sistem önizlemesindedir. Mikro adresinin billing olarak, telefon/e-postanın taşınması: Sinan, 6 Aralık 2026; karar kaydı bekliyor.
5. **Yazılmayanlar:** Fason ve hizmet rolü yazılmaz; `roles` listesinde yalnız `Customer`, `Supplier`, `Customer|Supplier` vardır. Müşteri grubu, kredi limiti ve bakiye bu dosyada yoktur.
6. **Kontrol sekmesi:** Her satırı sistem kurallarıyla ve kararlarla denetler. Kırmızı = sistem reddeder veya kararlara aykırı (ör. Hizmet rolü KIM-D114, MIKRO dışı `sourceSystem` KIM-D109; bu ikisi şablon kuralıdır, sistem uygulaması bekliyor). Turuncu uyarı veya bilgidir, satır yine yüklenir. Göndermeden önce kırmızı satır kalmasın.
7. **Yükleme ve onay:**
   - Yüklenen dosya ilk sayfadan üretilen CSV'dir (yukarıda).
   - Dosyayı Muhasebe Müdürü önizleyip gönderir; Genel Müdür onaylar.
   - Hazırlayan onaylayamaz.
   - Onay dosyanın tamamına bağlıdır (YOL-D51).
8. **Gizlilik:** Dolu dosya gerçek cari bilgisi içerir. GitHub'a konmaz, yalnız güvenli kanaldan iletilir.

Dolu dosyayı gönderirseniz satır satır hata/uyarı raporu ve düzeltme önerisi çıkarırım.
