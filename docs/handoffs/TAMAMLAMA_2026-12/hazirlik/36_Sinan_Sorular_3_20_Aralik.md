# GöymenERP — Sinan'a açık sorular, 3. dosya (20 Aralık 2026, ~19.35 UTC; S26.3 ~19.40'ta eklendi)

Hazırlayan: Orchestration. Soruyu getiren: masraf/avans oturumu (3b, FNS-D142). Her sorunun "Cevap:" satırına seçenek harfini yaz. Boş bırakılan soru cevaplanmamış sayılır. Cevap gelene kadar avans onayı ve mahsup etkinleşmez; yalnız kayıt ve okuma çalışır.

## S28 — İş avansı (FNS-D142)

**Kapsam (Orchestration onayladı, karar değil):** Avans kaydedilir ve onaylanır. Ödeme, mevcut kasa/banka kaydına referansla bağlanır; yeni para hareketi yazılmaz. Onaylı masraf beyanı avanstan mahsup edilir. Kalan tutar (çalışan iadesi ya da şirketin ödemesi) defterde görünür. Avans kaydı 22 Aralık'ta, mahsup 23–24 Aralık'ta bitecek. 25 Aralık kesimine sığar.

### S28.1 — Avansı kim onaylar?
- **a) (Önerilen)** Masraf beyanını onaylayan yetkili. Hazırlayan kendi avansını onaylayamaz.
- **b)** Ayrı bir avans onay izni. Rolü ayrıca atanır.
- **Cevap:**

### S28.2 — Avans limiti ve süresi Ayarlar'da boşken
- **Bugün:** Değerler boş başlıyor (7874130749). Senin cevabın: "Tutar, para birimi ve gün sayısı birlikte belirlensin."
- **a) (Önerilen)** Değerler girilene kadar avans kaydedilebilir, ama onaylanamaz. Güvenli yön.
- **b)** Değerler boşken sınır uygulanmaz; avans onaylanabilir.
- **Cevap:**

### S28.3 — Mahsup sırası
- **a) (Önerilen)** En eski açık avanstan başlanır.
- **b)** Kullanıcı hangi avanstan düşüleceğini seçer.
- **Cevap:**

### S28.4 — Süre aşılırsa
- **a) (Önerilen)** Yalnız uyarı verilir. Aşım listede görünür, işlem durmaz.
- **b)** Süresi geçmiş açık avansı olan çalışana yeni avans onaylanamaz.
- **Cevap:**

## S26.3 — Yabancı para birimli muhasebe fişinde GM limiti

- **Bugün:** Muhasebe fişi tek para biriminde tutulur. Fiş satırlarında TL karşılığı ya da kur kayıtlı değildir. Bu yüzden TRY fişte toplam borç doğrudan TL'dir (S26.2 uygulanır). USD/EUR fişte ise TL karşılığı fişte yoktur.
- **a) (Önerilen)** TRY dışı fişte TL karşılığı bilinemediği için limitten bağımsız olarak GM onayı istenir. Yeni kur okuması yapılmaz. S26.1 ile aynı güvenli yöndür.
- **b)** Kaynak belgedeki kayıtlı kurla TL karşılığı hesaplanır ve limitle karşılaştırılır. Ek iş çıkar; kaynakta kur yoksa yine GM istenir.
- **c)** Fiş tarihindeki onaylı kur (Ayarlar → döviz kurları) ile TL karşılığı hesaplanır. Ek iş çıkar.
- **Cevap:**
