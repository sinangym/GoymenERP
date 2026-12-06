import csv, sys
from openpyxl import Workbook
from openpyxl.styles import Font
from common import *

OUT = sys.argv[1]
CSV = sys.argv[2]
NP = 300     # person rows
NA = 1000    # assignment rows
P0 = 3       # first data row (row 2 = example)

ROLES = [
    ("GM", "Genel Müdür", "Zorunlu (sahip + vekil)", "Müdür onaylarının yedek ve yükseltme onaycısı (ROL-D3); açılış dosyalarını onaylar (ROL-D32). Kullanıcı/rol/sistem ayarı yönetmez."),
    ("SAT", "Satış Temsilcisi", "Zorunlu", "Teklif, talep, sipariş taslağı; fiyat ve başlık yazar. Sipariş onaylamaz, fatura kesmez."),
    ("SATM", "Satış Müdürü", "Zorunlu", "Satış siparişi, fiyat/iskonto istisnası, iptal onayı; fiyat listesi hazırlar/yayımlar; irsaliye onaylayabilir."),
    ("ALM", "Satınalma", "Zorunlu", "Alış talebi/siparişi hazırlar, tedarikçi iadesi hazırlar, taslak cari açar (KIM-D63). Onaylamaz."),
    ("ALMM", "Satınalma Müdürü", "Zorunlu", "Alış talebi/siparişi onaylar; mal kabul farkı ve fazla teslim onayı. Fatura farkını onaylamaz (ROL-D10)."),
    ("OPM", "Operasyon Müdürü", "Zorunlu", "Sevk + depo + üretim müdürü: sayım, hurda, transfer, irsaliye, tartım farkı, üretim planı onayları; üretim emri kapatma."),
    ("DEPO", "Depo / Sevk", "Zorunlu", "Yükleme, sevk, irsaliye taslağı, mal kabul, sayım, transfer, hurda kaydı; sevkte tartımı girer. Fiyat görmez."),
    ("KNT", "Kantar", "İsteğe bağlı", "Ayrı kantar personeli varsa tartım kaydı. Yoksa tartımı sevki/üretimi hazırlayan girer (ROL-D14)."),
    ("UPL", "Üretim Planlama", "Zorunlu", "Üretim planı/emri, takvim, kapasite ve profilleri hazırlar. Planı onaylamaz, emri kapatmaz."),
    ("UOP", "Üretim Operatörü", "Zorunlu", "Sahada üretim fiilîsi, etiket dönüşümü, hurda, üretim tartımı; 1./2. kalite etiketi."),
    ("FIN", "Finans", "Zorunlu", "Tahsilat, ödeme, masraf, virman, çek/senet, teminat, kredi işlemlerini oluşturur. Onaylamaz."),
    ("FINM", "Finans Müdürü", "Zorunlu", "Finans işlemlerini onaylar; banka CSV eşlemesi, teminat türleri, finans açılış dönemi."),
    ("MUH", "Muhasebe", "Zorunlu", "Fatura hazırlar/keser/kesinleştirir, fiş taslağı; Mikro kodu düzenler (ROL-D31); dönem/yevmiye salt okur."),
    ("MUHM", "Muhasebe Müdürü", "Zorunlu", "Dönem, fiş kesinleştirme, hesap eşleme, gelen fatura farkı, cari kart yönetimi; Mikro kodu düzenler (ROL-D31)."),
    ("SYS", "Sistem Yöneticisi", "Zorunlu", "Yalnız sistem: kullanıcı yönetimi, kurulum ana verisi, sistem ayarları, eşik/limit ayarı, kritik politika yayımı. İş onayı/kaydı yok (ROL-D6)."),
]
ROLE_CODES = [r[0] for r in ROLES]
MANAGERS = ["SATM", "ALMM", "OPM", "FINM", "MUHM"]
GOREV = ["Sahip", "Yedek", "Kullanıcı", "Vekil", "GM yedeği"]
SIRKET = ["GDC"]
BOLUM = ["Yönetim", "Satış", "Satınalma", "Üretim", "Depo", "Finans/Muhasebe", "Bakım", "Bilgi İşlem", "Diğer"]

# (roleA, roleB, code, explanation, source)
SOD = [
    ("GM", "SYS", "GM-SYS", "Genel Müdür ile Sistem Yöneticisi aynı kişide: GDC ilk paketinde Sinan kararıyla kabul edildi (ROL-D33; SAT-D190 bu kişiye uygulanmaz, risk bilerek kabul edildi). Gerekçe yazılır. Erişim onayı (identity.access.approve) bu kişiye verilmez, SYS yedeğindedir (ROL-D34). ROL-D6 ve ROL-D4 (SYS GM vekili olamaz) değişmez.", "ROL-D33, ROL-D34, ROL-D6, ROL-D4"),
    ("FIN", "FINM", "SoD-08", "Banka hesabı/IBAN öneren ile ödeme onaylayan aynı kişi. Mecbursa ödeme onayı GM'ye düşer.", "ROL_YETKI_TASLAGI §3.2 (açık risk)"),
    ("DEPO", "OPM", "SoD-11", "Sayım/hurda/transfer kaydı ile onayı aynı kişide. Mecbursa onay GM'ye düşer.", "ROL_YETKI_TASLAGI §3.2 (açık risk)"),
    ("SAT", "MUH", "SoD-15", "Küçük kadro birleşimi: Satış + Muhasebe.", "ROL_YETKI_TASLAGI §3.2 (açık risk)"),
    ("ALM", "DEPO", "SoD-15", "Küçük kadro birleşimi: Satınalma + Depo (sipariş veren malı kabul eder).", "ROL_YETKI_TASLAGI §3.2 (açık risk)"),
    ("ALM", "MUH", "SoD-15", "Küçük kadro birleşimi: Satınalma + Muhasebe.", "ROL_YETKI_TASLAGI §3.2 (açık risk)"),
    ("SAT", "SATM", "HAZ-ONY", "Hazırla + onayla aynı kişide (satış).", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("ALM", "ALMM", "HAZ-ONY", "Hazırla + onayla aynı kişide (satınalma).", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("MUH", "MUHM", "HAZ-ONY", "Hazırla + onayla aynı kişide (muhasebe fişi, FNS-D136).", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("UPL", "OPM", "HAZ-ONY", "Üretim planı hazırlayan ile onaylayan aynı kişide.", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("UOP", "OPM", "HAZ-ONY", "Üretim fiilîsini giren ile tolerans dışı kapanışı onaylayan aynı kişide.", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("ALM", "FIN", "CARI-ODE", "Cari açan (taslak cari) ile ödeme oluşturan aynı kişide.", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
    ("MUHM", "FIN", "CARI-ODE", "Cari kartı yöneten ile ödeme oluşturan aynı kişide.", "ROL-D28 örneği; eşleme uygulama ayrıntısı (geri alınabilir)"),
]

CRIT = [
    ("organization.companies.open", "Yeni şirket açma", "Grup", "— (hiçbir role önerilmez; KIM-D21/D56)", None),
    ("identity.access.approve", "Erişim (rol/izin) talebini onaylama", "Grup", "SYS yedeği (ROL-D34: GM+SYS kişisine verilmez)", None),
    ("identity.roles.manage", "Rol tanımlarını yönetme", "Grup", "SYS (GM+SYS kişisinde kalır; SYS yedeği almaz, ROL-D34)", None),
    ("identity.audit.read", "Kimlik denetim kaydını okuma", "Şirket", "SYS", None),
    ("identity.assignments.read", "Kim hangi role atanmış okuma", "Şirket", "SYS", None),
    ("platform.security-events.read", "Güvenlik olaylarını okuma", "Şirket", "SYS", None),
    ("finance.bank-account.propose", "Banka hesabı önerme", "Şirket", "FIN", None),
    ("finance.bank-account.approve", "Banka hesabı onaylama", "Şirket", "FINM", "finance.bank-account.propose"),
    ("finance.cash-account.propose", "Kasa hesabı önerme", "Şirket", "FIN", None),
    ("finance.cash-account.approve", "Kasa hesabı onaylama", "Şirket", "FINM", "finance.cash-account.propose"),
    ("finance.cash-account.passivation.propose", "Kasa hesabını pasife alma önerisi", "Şirket", "FIN", None),
    ("finance.cash-account.passivation.approve", "Kasa hesabını pasife alma onayı", "Şirket", "FINM", "finance.cash-account.passivation.propose"),
    ("finance.cash-account.reactivation.propose", "Kasa hesabını yeniden açma önerisi", "Şirket", "FIN", None),
    ("finance.cash-account.reactivation.approve", "Kasa hesabını yeniden açma onayı", "Şirket", "FINM", "finance.cash-account.reactivation.propose"),
    ("finance.credit-limits.approve", "Müşteri kredi limiti onayı", "Şirket", "FINM veya GM (SAT-D197)", None),
    ("finance.credits.approve", "Kredi (banka kredisi) onayı", "Şirket", "FINM veya GM", None),
    ("counterparty.parties.tax-identity.approve", "Cari VKN/TCKN ve yurt dışı kimlik değişikliği onayı", "Şirket", "MUHM veya GM (hazırlayandan farklı kişi)", None),
]

# permission counts per role from CSV
counts = {c: 0 for c in ROLE_CODES}
with open(CSV, encoding="utf-8") as f:
    for row in csv.DictReader(f):
        for c in ROLE_CODES:
            if row.get(c, "").strip() in ("+", "K"):
                counts[c] += 1

wb = Workbook()

# ---------------- Nasıl doldurulur
ws = wb.active
ws.title = "Nasil_Doldurulur"
lines = [
    "Bu dosya ilk rol atama paketinin (ROL-D30) kaynağıdır. Doldurulan dosyadan tek bir paket üretilir; paketin önizlemesi etkili yetkileri, görev ayrılığı (SoD) uyarılarını ve onaycısı olmayan işleri gösterir. Sinan paketi bir kez onaylar ve atamalar birlikte uygulanır (audit'li). Bu dosya tek başına kimseye yetki vermez: grant insan kapısıdır.",
    "Kapsam: yalnız Göymen Demir Çelik (GDC) (YOL-D56). GSP ve GIN, GDC'nin işletme kabulünden sonra aynı şablonla eklenir.",
    "GİZLİLİK: Bu dosyada gerçek kişi adı ve e-posta bulunur. Depoya (GitHub), PR'a veya yoruma konmaz; yalnız güvenli kanaldan iletilir.",
    "",
    "## Doldurma sırası",
    "1) Kisiler: her çalışanı bir satıra yazın. Kişi kodunu siz verin (K001, K002 …); kod değişmez ve atamalarda kullanılır. Kullanıcı adı önerisi ad.soyad biçiminde kendiliğinden oluşur. Değiştirmek isterseniz 'Kullanıcı adı (değiştir)' sütununa yazın.",
    "2) Atamalar: kişi × şirket × rol için bir satır. Bir kişiye birden fazla rol verilebilir (SAT-D187); her rol ayrı satırdır.",
    "   • Görev = Sahip: rolün süreç sahibi. GDC'de her rolde tam 1 sahip olmalıdır.",
    "   • Görev = Yedek: sahip yokken işi yürüten kişi. Rolü baştan alır ve işletme kabulüne (UAT) katılır (YOL-D67). Her zorunlu rolde en az 1 yedek olmalıdır.",
    "   • Görev = Kullanıcı: aynı rolü kullanan diğer kişiler (ör. birden fazla satış temsilcisi).",
    "   • Görev = Vekil: yalnız GM satırında kullanılır. GM'nin vekili GM rolünü almaz; kendi modül müdürü izinleriyle vekillik eder (ROL-D4). Vekil bir modül müdürü (SATM, ALMM, OPM, FINM, MUHM) olmalıdır, Sistem Yöneticisi olamaz. GM satırına 'Yedek' yazılmaz.",
    "   • Görev = GM yedeği: GM'nin müdür rollerindeki yedekliği. Yetki vermez (GM rolü müdür onaylarını zaten taşır, ROL-D3); Rol_Kontrol'de yedek sayılır. Yalnız GM sahibi ve SATM/ALMM/OPM/FINM/MUHM satırlarında kullanılır.",
    "   • Uygun onaycı kalmazsa onay, ilgili modül müdürüne ve GM'ye düşer (ROL-D3). Küçük kadro istisnası yoktur.",
    "3) Riskli rol birleşimi (SoD) 'SoD uyarısı' sütununda kendiliğinden görünür. Atama yapılabilir ama 'Gerekçe' sütunu zorunludur (ROL-D28). Kural hangi rol çiftine bakar: SoD_Kurallari sekmesi. 'Hazırlayan kendi kaydını onaylayamaz' kuralı sistemde her durumda zorunludur; gerekçe bu kuralı kaldırmaz.",
    "4) Critical: 17 Critical izin için izni alacak kişiyi seçin (ya da boş bırakın: kimseye verilmez). Aday rol taslaktan gelir. Önerilen kişinin aday rolde olması beklenir; değilse uyarı çıkar. Öneren ile onaylayan aynı kişi olursa uyarı çıkar.",
    "5) Rol_Kontrol: her rolün sahip/yedek sayısını ve durumunu gösterir. Göndermeden önce bütün satırlar 'Tamam' veya 'Kullanılmıyor' olmalıdır.",
    "",
    "## Renkler",
    "Mavi hücre: zorunlu alan · Beyaz hücre: isteğe bağlı · Gri hücre: formül, elle yazılmaz · Sarı satır: SENTETIK örnek (silmeyin veya üstüne yazmayın; kontroller bu satırı saymaz) · Kırmızı: hata, düzeltilmeli · Turuncu: SoD uyarısı, gerekçe yazılmalı.",
    "",
    "## Pakete kendiliğinden giren kararlar (ayrıca yazmayın)",
    "• ROL-D31: Mikro kodu düzenleme izni (counterparty.accounts.integration-code.update) MUH ve MUHM rollerinin içindedir.",
    "• ROL-D32: Cari açılış ve stok sayımı açılış dosyalarının onayı GM rolünün içindedir; hazırlayan onaylayamaz (YOL-D51).",
    "• ROL-D16 / AI-D36: ai.panel.use ve ai.decisions.read bütün rollere önerilir. AI canlıda kapalı başlar; açılması ayrı insan kapısıdır (AI-D6).",
    "• ROL-D20: Kalite (KAL) rolü Dalga 3'e kadar atanmaz; bu yüzden listede yoktur.",
    "• ROL-D29: Acil erişim GM (yoksa vekili) onayıyla verilir: varsayılan 4 saat, en çok 24 saat.",
    "• Sistem Yöneticisi sahibi, ilk kurulumda kurucu komutuyla oluşturulan ilk kişidir (YOL-D50); rolü yine bu paketle verilir.",
    "",
    "## Uygulama ayrıntıları (geri alınabilir; karar değildir)",
    "• Bütün atamalar şirket geneli kapsamla yapılır (izinlerin çoğu yalnız şirket geneli verilebilir); tesis bazlı daraltma ilk pakette yoktur.",
    "• Kullanıcı adı önerisi: Türkçe harfler sadeleşir (ç→c, ğ→g, ı/İ→i, ö→o, ş→s, ü→u), boşluklar silinir, küçük harf. Sistem kullanıcı adını büyük/küçük harf farkı gözetmeden tekil tutar (en çok 256 karakter).",
    "• SoD_Kurallari'ndaki HAZ-ONY ve CARI-ODE çiftleri ROL-D28'deki örneklerin (hazırla+onayla, cari aç+öde) rol eşlemesidir; çiftler önerimizdir. SoD-08/11/15 rol taslağından gelir.",
    "• 'Bölüm' sütunu bilgi amaçlıdır; yetkiyi değiştirmez.",
]
text_sheet(ws, "S-1 Kişi–Şirket–Rol–Yedek Şablonu (GDC) — nasıl doldurulur", lines)

# ---------------- Listeler (hidden)
wl = wb.create_sheet("Listeler")
for i, v in enumerate(ROLE_CODES, start=1):
    wl.cell(row=i, column=1, value=v)
for i, v in enumerate(GOREV, start=1):
    wl.cell(row=i, column=2, value=v)
for i, v in enumerate(SIRKET, start=1):
    wl.cell(row=i, column=3, value=v)
for i, v in enumerate(BOLUM, start=1):
    wl.cell(row=i, column=4, value=v)
wl.sheet_state = "hidden"

# ---------------- Kisiler
wk = wb.create_sheet("Kisiler")
kcols = [
    ("Kişi kodu *\n(K001…)", 12, "req"),
    ("Ad *", 18, "req"),
    ("Soyad *", 18, "req"),
    ("Görünen ad\n(formül)", 26, "calc"),
    ("Kullanıcı adı önerisi\n(formül, ad.soyad)", 24, "calc"),
    ("Kullanıcı adı\n(değiştir; isteğe bağlı)", 22, "opt"),
    ("Kullanılacak\nkullanıcı adı (formül)", 24, "calc"),
    ("E-posta\n(isteğe bağlı)", 28, "opt"),
    ("Bölüm", 16, "opt"),
    ("Unvan / görev\n(serbest)", 22, "opt"),
    ("Not", 24, "opt"),
    ("Kontrol\n(formül)", 50, "calc"),
]
header(wk, 1, kcols)
last_p = P0 + NP - 1
style_body(wk, 2, last_p, kcols)


def norm(x):
    s = x
    for a, b in [("ç", "c"), ("Ç", "C"), ("ğ", "g"), ("Ğ", "G"), ("ı", "i"), ("İ", "I"), ("ö", "o"), ("Ö", "O"),
                 ("ş", "s"), ("Ş", "S"), ("ü", "u"), ("Ü", "U"), (" ", "")]:
        s = f'SUBSTITUTE({s},"{a}","{b}")'
    return f"LOWER(TRIM({s}))"


AR = f"$A${P0}:$A${last_p}"
GR = f"$G${P0}:$G${last_p}"
for r in range(2, last_p + 1):
    wk[f"D{r}"] = f'=IF(AND(B{r}="",C{r}=""),"",TRIM(B{r}&" "&C{r}))'
    wk[f"E{r}"] = f'=IF(OR(B{r}="",C{r}=""),"",{norm(f"B{r}")}&"."&{norm(f"C{r}")})'
    wk[f"G{r}"] = f'=IF(F{r}<>"",LOWER(TRIM(F{r})),E{r})'
    if r >= P0:
        a = f"A{r}"
        checks = [
            f'IF({a}="","Kişi kodu boş; ",IF(COUNTIF({AR},{a})>1,"Kişi kodu tekrar ediyor; ",""))',
            f'IF(OR(B{r}="",C{r}=""),"Ad ve soyad zorunlu; ","")',
            f'IF(LEN(D{r})>200,"Görünen ad en çok 200 karakter; ","")',
            f'IF(AND(G{r}<>"",COUNTIF({GR},G{r})>1),"Kullanıcı adı tekrar ediyor (sonuna rakam ekleyin); ","")',
            f'IF(LEN(G{r})>256,"Kullanıcı adı en çok 256 karakter; ","")',
            f'IF(AND(H{r}<>"",OR(ISERROR(FIND("@",H{r})),ISERROR(FIND(".",H{r},IFERROR(FIND("@",H{r}),1))),ISNUMBER(FIND(" ",H{r})))),"E-posta biçimi hatalı; ","")',
            f'IF(AND(H{r}<>"",COUNTIF($H${P0}:$H${last_p},H{r})>1),"E-posta tekrar ediyor; ","")',
            f'IF(AND({a}<>"",COUNTIF(Atamalar!$A${P0}:$A${P0+NA-1},{a})=0),"Uyarı: hiç ataması yok; ","")',
        ]
        wk[f"L{r}"] = f'=IF(AND({a}="",B{r}="",C{r}=""),"",' + "&".join(checks) + ")"
# example row
for col, v in zip("ABCFHIJK", ["ORNEK", "SENTETIK", "Örnekoğlu", "", "sentetik@example.invalid", "Satış", "Satış uzmanı", "SENTETIK örnek satır — gerçek veri değil"]):
    wk[f"{col}2"] = v
example_row(wk, 2, len(kcols))
wk["L2"] = "Örnek satır kontrol edilmez"
list_dv(wk, f"I2:I{last_p}", f"=Listeler!$D$1:$D${len(BOLUM)}")
custom_dv(wk, f"A{P0}:A{last_p}", f'=AND(LEN(A{P0})<=16,ISERROR(FIND(" ",A{P0})),A{P0}<>"ORNEK")',
          "Kişi kodu boşluksuz, en çok 16 karakter olmalı ve 'ORNEK' olamaz (ör. K001).", "Ör. K001. Kod sonradan değiştirilmez.")
len_dv(wk, f"B{P0}:C{last_p}", 100, "Ad / soyad")
len_dv(wk, f"F{P0}:F{last_p}", 256, "Kullanıcı adı")
flag_cf(wk, f"L{P0}:L{last_p}", f"L{P0}")

# ---------------- Atamalar
wa = wb.create_sheet("Atamalar")
acols = [
    ("Kişi kodu *", 12, "req"),
    ("Görünen ad\n(formül)", 26, "calc"),
    ("Şirket *", 9, "req"),
    ("Rol kodu *", 10, "req"),
    ("Rol adı\n(formül)", 22, "calc"),
    ("Görev *\n(Sahip/Yedek/Kullanıcı/Vekil/GM yedeği)", 18, "req"),
    ("Gerekçe\n(SoD uyarısı varsa zorunlu)", 36, "opt"),
    ("Not", 24, "opt"),
    ("SoD uyarısı\n(formül)", 40, "calc"),
    ("Kontrol\n(formül)", 55, "calc"),
]
header(wa, 1, acols)
last_a = P0 + NA - 1
style_body(wa, 2, last_a, acols)
A = f"$A${P0}:$A${last_a}"
C = f"$C${P0}:$C${last_a}"
D = f"$D${P0}:$D${last_a}"
Fg = f"$F${P0}:$F${last_a}"
role_tbl = f"Roller!$A$2:$B${len(ROLES)+1}"
for r in range(2, last_a + 1):
    wa[f"B{r}"] = f'=IF(A{r}="","",IFERROR(INDEX(Kisiler!$D$2:$D${last_p},MATCH(A{r},Kisiler!$A$2:$A${last_p},0)),"?"))'
    wa[f"E{r}"] = f'=IF(D{r}="","",IFERROR(VLOOKUP(D{r},{role_tbl},2,FALSE),"?"))'
    if r < P0:
        continue
    def has(role, r=r):
        return f'COUNTIFS({A},$A{r},{C},$C{r},{D},"{role}",{Fg},"<>Vekil",{Fg},"<>GM yedeği")>0'
    parts = []
    for a_, b_, code, _, _ in SOD:
        parts.append(f'IF(OR(AND($D{r}="{a_}",{has(b_)}),AND($D{r}="{b_}",{has(a_)})),"{code} ({a_}+{b_}); ","")')
    wa[f"I{r}"] = f'=IF(OR($A{r}="",$D{r}="",$F{r}="Vekil",$F{r}="GM yedeği"),"",' + "&".join(parts) + ")"
    mgr = "+".join(f'COUNTIFS({A},$A{r},{C},$C{r},{D},"{m}",{Fg},"<>Vekil")' for m in MANAGERS)
    checks = [
        f'IF(COUNTIF(Kisiler!$A${P0}:$A${last_p},$A{r})=0,"Kişi kodu Kisiler sekmesinde yok; ","")',
        f'IF(OR($C{r}="",$D{r}="",$F{r}=""),"Şirket, rol ve görev zorunlu; ","")',
        f'IF(AND($D{r}<>"",COUNTIF(Listeler!$A$1:$A${len(ROLES)},$D{r})=0),"Rol kodu geçersiz; ","")',
        f'IF(AND($C{r}<>"",$C{r}<>"GDC"),"İlk pakette yalnız GDC (YOL-D56); ","")',
        f'IF(COUNTIFS({A},$A{r},{C},$C{r},{D},$D{r})>1,"Aynı kişi-şirket-rol tekrar ediyor; ","")',
        f'IF(AND($F{r}="Vekil",$D{r}<>"GM"),"Vekil yalnız GM satırında kullanılır; ","")',
        f'IF(AND($D{r}="GM",$F{r}="Yedek"),"GM için Yedek değil Vekil yazın (ROL-D4); ","")',
        f'IF(AND($F{r}="Vekil",$D{r}="GM",({mgr})=0),"Vekil bir modül müdürü olmalı: SATM/ALMM/OPM/FINM/MUHM (ROL-D4); ","")',
        f'IF(AND($F{r}="Vekil",COUNTIFS({A},$A{r},{C},$C{r},{D},"SYS")>0),"Sistem Yöneticisi GM vekili olamaz (ROL-D4); ","")',
        f'IF(AND($F{r}="Vekil",COUNTIFS({A},$A{r},{C},$C{r},{D},"GM",{Fg},"Sahip")>0),"GM kendi vekili olamaz; ","")',
        f'IF(AND($F{r}="Yedek",COUNTIFS({A},$A{r},{C},$C{r},{D},$D{r},{Fg},"Sahip")>0),"Aynı kişi aynı rolde hem sahip hem yedek olamaz; ","")',
        f'IF(AND($I{r}<>"",TRIM($G{r})=""),"SoD gerekçesi zorunlu (ROL-D28); ","")',
        f'IF(AND($F{r}="GM yedeği",COUNTIFS({A},$A{r},{C},$C{r},{D},"GM",{Fg},"Sahip")=0),"GM yedeği yalnız GM sahibi için kullanılır; ","")',
        f'IF(AND($F{r}="GM yedeği",ISERROR(MATCH($D{r},{{"SATM","ALMM","OPM","FINM","MUHM"}},0))),"GM yedeği yalnız müdür rollerinde (SATM/ALMM/OPM/FINM/MUHM); ","")',
    ]
    wa[f"J{r}"] = f'=IF(AND($A{r}="",$D{r}=""),"",' + "&".join(checks) + ")"
for col, v in zip("ACDFGH", ["ORNEK", "GDC", "SAT", "Sahip", "", "SENTETIK örnek satır — gerçek veri değil"]):
    wa[f"{col}2"] = v
example_row(wa, 2, len(acols))
wa["I2"] = ""
wa["J2"] = "Örnek satır kontrol edilmez"
list_dv(wa, f"A{P0}:A{last_a}", f"=Kisiler!$A${P0}:$A${last_p}", error="Önce kişiyi Kisiler sekmesine ekleyin.")
list_dv(wa, f"C{P0}:C{last_a}", f"=Listeler!$C$1:$C${len(SIRKET)}", error="İlk pakette yalnız GDC (YOL-D56).")
list_dv(wa, f"D{P0}:D{last_a}", f"=Listeler!$A$1:$A${len(ROLES)}", error="Rol listesinden seçin (KAL Dalga 3'e kadar atanmaz).")
list_dv(wa, f"F{P0}:F{last_a}", f"=Listeler!$B$1:$B${len(GOREV)}", error="Sahip, Yedek, Kullanıcı, Vekil veya GM yedeği seçin.")
len_dv(wa, f"G{P0}:G{last_a}", 500, "Gerekçe")
flag_cf(wa, f"J{P0}:J{last_a}", f"J{P0}")
flag_cf(wa, f"I{P0}:I{last_a}", f"I{P0}", ORANGE_FILL)

# ---------------- Critical
wc = wb.create_sheet("Critical")
ccols = [
    ("İzin (sistem adı)", 40, "calc"),
    ("Ne işe yarar", 38, "calc"),
    ("Kapsam", 9, "calc"),
    ("Aday rol (taslak)", 30, "calc"),
    ("Kişi kodu – 1\n(boş = kimseye verilmez)", 16, "opt"),
    ("Kişi kodu – 2\n(isteğe bağlı, ör. yedek)", 16, "opt"),
    ("Not", 26, "opt"),
    ("Kontrol\n(formül)", 60, "calc"),
]
header(wc, 1, ccols)
last_c = 1 + len(CRIT)
style_body(wc, 2, last_c, ccols)
row_of = {}
for i, (perm, desc, scope, cand, pair) in enumerate(CRIT, start=2):
    row_of[perm] = i
for i, (perm, desc, scope, cand, pair) in enumerate(CRIT, start=2):
    wc[f"A{i}"], wc[f"B{i}"], wc[f"C{i}"], wc[f"D{i}"] = perm, desc, scope, cand
    for col in "ABCD":
        wc[f"{col}{i}"].alignment = WRAP
    if perm == "organization.companies.open":
        for col in "EF":
            wc[f"{col}{i}"].fill = GREY_FILL
        custom_dv(wc, f"E{i}:F{i}", f"=LEN(E{i})=0", "Bu izin hiçbir role/kişiye önerilmez (KIM-D21/D56); şirket açma ayrı insan kararıdır.")
        wc[f"H{i}"] = "Atanmaz: şirket açma ayrı insan kararıdır."
        continue
    cand_roles = [c for c in ROLE_CODES if c in cand.replace("(", " ").replace(")", " ").replace(",", " ").split()]
    def in_role(cell):
        s = "+".join(f'COUNTIFS({A.replace("$A", "Atamalar!$A")},{cell},{D.replace("$D", "Atamalar!$D")},"{c}",{Fg.replace("$F", "Atamalar!$F")},"<>Vekil")' for c in cand_roles)
        return s
    checks = [
        f'IF(AND(E{i}<>"",COUNTIF(Kisiler!$A${P0}:$A${last_p},E{i})=0),"Kişi 1 Kisiler sekmesinde yok; ","")',
        f'IF(AND(F{i}<>"",COUNTIF(Kisiler!$A${P0}:$A${last_p},F{i})=0),"Kişi 2 Kisiler sekmesinde yok; ","")',
        f'IF(AND(E{i}<>"",E{i}=F{i}),"Kişi 1 ve 2 aynı; ","")',
        f'IF(AND(E{i}<>"",({in_role(f"E{i}")})=0),"Uyarı: kişi 1 aday rolde değil; ","")',
        f'IF(AND(F{i}<>"",({in_role(f"F{i}")})=0),"Uyarı: kişi 2 aday rolde değil; ","")',
    ]
    if perm == "identity.access.approve":
        def gm_sys(cell):
            def has(role):
                return (f'COUNTIFS({A.replace("$A", "Atamalar!$A")},{cell},{D.replace("$D", "Atamalar!$D")},"{role}",'
                        f'{Fg.replace("$F", "Atamalar!$F")},"<>Vekil")>0')
            return f'AND({cell}<>"",{has("GM")},{has("SYS")})'
        checks.append(f'IF(OR({gm_sys(f"E{i}")},{gm_sys(f"F{i}")}),"Kararlara aykırı: erişim onayı GM+SYS kişisine verilmez, SYS yedeğine verilir (ROL-D34); ","")')
    if pair:
        p = row_of[pair]
        checks.append(
            f'IF(OR(AND(E{i}<>"",OR(E{i}=$E${p},E{i}=$F${p})),AND(F{i}<>"",OR(F{i}=$E${p},F{i}=$F${p}))),"Uyarı: öneren ve onaylayan aynı kişi (SoD-08; kayıtta öneren ≠ onaylayan yine zorunlu); ","")')
    wc[f"H{i}"] = "=" + "&".join(checks)
list_dv(wc, f"E3:F{last_c}", f"=Kisiler!$A${P0}:$A${last_p}", error="Kisiler sekmesindeki bir kişi kodunu seçin.")
flag_cf(wc, f"H3:H{last_c}", "H3")
r = last_c + 2
wc.cell(row=r, column=1, value="Not: Critical izinler ancak Sinan'ın paket onayıyla verilir (ROL-D30; grant insan kapısı). 'Grup' kapsamlı izinler bütün şirketlerde geçerlidir. Kayıt düzeyinde öneren/hazırlayan kendi talebini onaylayamaz; bu kural sistemde her durumda zorunludur.").font = BASE
wc.cell(row=r, column=1).alignment = WRAP
wc.merge_cells(start_row=r, start_column=1, end_row=r, end_column=8)
wc.row_dimensions[r].height = 45

# ---------------- Rol_Kontrol
wr = wb.create_sheet("Rol_Kontrol")
rcols = [("Rol kodu", 10, "calc"), ("Rol adı", 22, "calc"), ("Zorunluluk", 22, "calc"), ("Sahip", 8, "calc"),
         ("Yedek\n(GM yedeği dahil)", 10, "calc"), ("Vekil", 8, "calc"), ("Kullanıcı", 10, "calc"), ("Durum", 60, "calc")]
header(wr, 1, rcols)
style_body(wr, 2, 1 + len(ROLES), rcols)
for i, (code, name, req, _) in enumerate(ROLES, start=2):
    wr[f"A{i}"], wr[f"B{i}"], wr[f"C{i}"] = code, name, req
    for col, g in zip("DEFG", ["Sahip", "Yedek", "Vekil", "Kullanıcı"]):
        wr[f"{col}{i}"] = f'=COUNTIFS(Atamalar!{C},"GDC",Atamalar!{D},$A{i},Atamalar!{Fg},"{g}",Atamalar!{A},"<>ORNEK")'
    wr[f"E{i}"] = f'=COUNTIFS(Atamalar!{C},"GDC",Atamalar!{D},$A{i},Atamalar!{Fg},"Yedek",Atamalar!{A},"<>ORNEK")+COUNTIFS(Atamalar!{C},"GDC",Atamalar!{D},$A{i},Atamalar!{Fg},"GM yedeği",Atamalar!{A},"<>ORNEK")'
    if code == "GM":
        f_ = f'=IF(AND(D{i}=1,F{i}>=1,E{i}=0),"Tamam",TRIM(IF(D{i}=0,"Sahip yok. ",IF(D{i}>1,"Birden fazla sahip. ",""))&IF(F{i}=0,"Vekil yok (ROL-D4). ","")&IF(E{i}>0,"GM için Yedek yerine Vekil yazın. ","")))'
    elif req.startswith("İsteğe"):
        f_ = f'=IF(D{i}+E{i}+G{i}=0,"Kullanılmıyor (isteğe bağlı)",IF(D{i}=1,IF(E{i}=0,"Tamam (uyarı: yedek yok)","Tamam"),IF(D{i}=0,"Kullanılıyorsa 1 sahip yazın","Birden fazla sahip")))'
    else:
        f_ = f'=IF(AND(D{i}=1,E{i}>=1),"Tamam",TRIM(IF(D{i}=0,"Sahip yok. ",IF(D{i}>1,"Birden fazla sahip. ",""))&IF(E{i}=0,"Yedek yok (YOL-D67). ","")))'
    wr[f"H{i}"] = f_
from openpyxl.formatting.rule import FormulaRule
wr.conditional_formatting.add(f"H2:H{1+len(ROLES)}", FormulaRule(formula=['LEFT(H2,5)="Tamam"'], fill=GREEN_FILL))
wr.conditional_formatting.add(f"H2:H{1+len(ROLES)}", FormulaRule(formula=['LEFT(H2,9)="Kullanılm"'], fill=GREEN_FILL))
wr.conditional_formatting.add(f"H2:H{1+len(ROLES)}", FormulaRule(formula=['AND(LEFT(H2,5)<>"Tamam",LEFT(H2,9)<>"Kullanılm")'], fill=RED_FILL))
s = 3 + len(ROLES)
wr.cell(row=s, column=1, value="Özet").font = BOLD
wr.cell(row=s + 1, column=1, value="Kişi sayısı")
wr.cell(row=s + 1, column=4, value=f'=COUNTIFS(Kisiler!$A${P0}:$A${last_p},"<>")')
wr.cell(row=s + 2, column=1, value="Atama satırı")
wr.cell(row=s + 2, column=4, value=f'=COUNTIFS(Atamalar!{A},"<>")')
wr.cell(row=s + 3, column=1, value="Hatalı kişi satırı")
wr.cell(row=s + 3, column=4, value=f'=SUMPRODUCT((LEN(Kisiler!$L${P0}:$L${last_p})>0)*(ISERROR(SEARCH("Uyarı:",Kisiler!$L${P0}:$L${last_p}))))')
wr.cell(row=s + 4, column=1, value="Hatalı atama satırı")
wr.cell(row=s + 4, column=4, value=f'=SUMPRODUCT(--(LEN(Atamalar!$J${P0}:$J${last_a})>0))')
wr.cell(row=s + 5, column=1, value="SoD uyarılı atama")
wr.cell(row=s + 5, column=4, value=f'=SUMPRODUCT(--(LEN(Atamalar!$I${P0}:$I${last_a})>0))')
wr.cell(row=s + 6, column=1, value="Not: Paket önizlemesi ayrıca etkili yetkileri ve onaycısı olmayan işleri sistemde gösterir (ROL-D30); bu sekme yalnız ön kontroldür.")
for rr in range(s, s + 7):
    for cc in range(1, 5):
        wr.cell(row=rr, column=cc).font = BOLD if rr == s else BASE

# ---------------- Roller
wo = wb.create_sheet("Roller")
ocols = [("Rol kodu", 10, "calc"), ("Rol adı", 22, "calc"), ("Zorunluluk", 22, "calc"),
         ("Önerilen izin sayısı (taslak v1.4.3)", 16, "calc"), ("İş tanımı (özet)", 100, "calc")]
header(wo, 1, ocols)
style_body(wo, 2, 1 + len(ROLES), ocols)
for i, (code, name, req, desc) in enumerate(ROLES, start=2):
    wo[f"A{i}"], wo[f"B{i}"], wo[f"C{i}"], wo[f"D{i}"], wo[f"E{i}"] = code, name, req, counts[code], desc
    wo[f"E{i}"].alignment = WRAP
wo.cell(row=3 + len(ROLES), column=1, value="Kaynak: docs/delivery/ROL_YETKI_TASLAGI_v1.md ve .csv (v1.4.3). İzin sayısı '+' ve 'K' hücrelerinin toplamıdır; Critical (IK) adaylar dahil değildir. KAL (Kalite) ROL-D20 gereği listede yoktur.").font = BASE

# ---------------- SoD_Kurallari
wsd = wb.create_sheet("SoD_Kurallari")
scols = [("Rol A", 8, "calc"), ("Rol B", 8, "calc"), ("Kod", 11, "calc"), ("Risk", 70, "calc"), ("Kaynak", 50, "calc")]
header(wsd, 1, scols)
style_body(wsd, 2, 1 + len(SOD), scols)
for i, row in enumerate(SOD, start=2):
    for j, v in enumerate(row, start=1):
        wsd.cell(row=i, column=j, value=v).alignment = WRAP
wsd.cell(row=3 + len(SOD), column=1, value="Uyarı aynı kişinin aynı şirkette iki rolü birlikte taşıdığı her satırda çıkar. Atama yapılabilir; gerekçe zorunludur (ROL-D28). Kayıt düzeyinde 'hazırlayan kendi kaydını onaylayamaz' kuralı sistemde her durumda zorunludur.").font = BASE

order = ["Nasil_Doldurulur", "Kisiler", "Atamalar", "Critical", "Rol_Kontrol", "Roller", "SoD_Kurallari", "Listeler"]
wb._sheets = [wb[n] for n in order]
wb.active = 1
wb.save(OUT)
print("ok", OUT)
