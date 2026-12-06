import sys
from openpyxl import Workbook
from openpyxl.styles import Font, Alignment
from openpyxl.comments import Comment
from common import *

OUT = sys.argv[1]
N = 3000  # data rows

COLS = [  # name, width, required, help, maxlen
    ("sourceSystem", 12, True, "Kaynak sistem: MIKRO.", 32),
    ("sourceId", 16, True, "Mikro'daki cari hesap kodu (120 veya 320 hesabındaki kod). sourceSystem ile birlikte dosyada tekil.", 128),
    ("integrationCode", 16, False, "Mikro cari kodu (genelde sourceId ile aynı). Müşteri satırında Mikro satış koduna, Tedarikçi satırında Mikro alış koduna yazılır (KIM-D92/D101).", 128),
    ("partyKind", 11, True, "Company = tüzel kişi (VKN), Person = gerçek kişi (TCKN).", None),
    ("legalName", 40, True, "Resmî unvan veya ad soyad.", 250),
    ("tradeName", 24, False, "Ticari ad (varsa).", 200),
    ("taxId", 13, False, "VKN (10 hane) veya TCKN (11 hane); metin olarak. Yer tutucu (1111111111, 2222222222, 11111111111) yazılmaz. Yurt dışı caride boş.", None),
    ("taxOffice", 18, False, "Vergi dairesi; yalnız taxId doluysa.", 100),
    ("foreignCountryCode", 10, False, "Yurt dışı caride ülke kodu (2 harf, TR olamaz). taxId ile birlikte yazılamaz (KIM-D79).", None),
    ("foreignTaxNumber", 16, False, "Yurt dışı vergi/şirket numarası; bilinmiyorsa boş (KIM-D77).", 50),
    ("roles", 18, True, "Customer (120 hesabı) veya Supplier (320 hesabı). Fason rolü dosyada yazılmaz; ilk fason işinde kendiliğinden eklenir (KIM-D116). Hizmet rolü kaldırıldı (KIM-D114).", None),
    ("addressPurpose", 12, False, "billing (fatura adresi). Herhangi bir adres hücresi doluysa zorunlu.", 32),
    ("addressLine1", 36, False, "Adres satırı 1; adres varsa zorunlu.", 250),
    ("addressLine2", 24, False, "Adres satırı 2.", 250),
    ("district", 14, False, "İlçe.", 100),
    ("city", 14, False, "İl.", 100),
    ("postalCode", 10, False, "Posta kodu.", 20),
    ("countryCode", 10, False, "Adresin ülke kodu (TR …); adres varsa zorunlu.", None),
    ("phone", 16, False, "Firma telefonu (Mikro'da varsa).", 32),
    ("email", 26, False, "Firma e-postası (Mikro'da varsa).", 254),
]
C = {n: get_column_letter(i + 1) for i, (n, *_) in enumerate(COLS)}

wb = Workbook()
d = wb.active
d.title = "counterparties"
for i, (n, w, req, hlp, mx) in enumerate(COLS, start=1):
    c = d.cell(1, i, n)
    c.font = HEAD; c.fill = HEAD_FILL; c.border = BORDER
    c.comment = Comment(("ZORUNLU. " if req else "") + hlp + (f" En çok {mx} karakter." if mx else ""), "Göymen ERP")
    d.column_dimensions[get_column_letter(i)].width = w
d.freeze_panes = "A2"
for r in range(2, N + 2):
    for i, (n, w, req, hlp, mx) in enumerate(COLS, start=1):
        cell = d.cell(r, i)
        cell.font = BASE
        if n in ("sourceId", "integrationCode", "taxId", "postalCode", "phone", "foreignTaxNumber"):
            cell.number_format = "@"
last = N + 1
list_dv(d, f"{C['sourceSystem']}2:{C['sourceSystem']}{last}", '"MIKRO"')
list_dv(d, f"{C['partyKind']}2:{C['partyKind']}{last}", '"Company,Person"')
list_dv(d, f"{C['roles']}2:{C['roles']}{last}", '"Customer,Supplier,Customer|Supplier"',
        error="Customer, Supplier veya Customer|Supplier. Fason rolü dosyada yazılmaz (KIM-D116); Hizmet rolü yoktur (KIM-D114).")
list_dv(d, f"{C['addressPurpose']}2:{C['addressPurpose']}{last}", '"billing,delivery,operational"')
LIST_COLS = ("sourceSystem", "addressPurpose")  # liste doğrulaması var; Excel hücre başına tek doğrulama uygular
for n, w, req, hlp, mx in COLS:
    if mx and n not in LIST_COLS:
        len_dv(d, f"{C[n]}2:{C[n]}{last}", mx, n)

# ---- Kontrol sheet
k = wb.create_sheet("Kontrol")
k["A1"], k["B1"], k["C1"] = "Satır", "Cari (legalName)", "Hata / uyarı (formül; boş = sorun yok)"
for c in ("A1", "B1", "C1"):
    k[c].font = HEAD; k[c].fill = HEAD_FILL
k.column_dimensions["A"].width = 7; k.column_dimensions["B"].width = 40; k.column_dimensions["C"].width = 110
k.freeze_panes = "A2"


def az2(x):
    """İki harf, büyük harfe çevrilince A-Z (sistem: ToUpperInvariant + A-Z)."""
    u = f"UPPER(TRIM({x}))"
    one = lambda i: f"AND(CODE(MID({u},{i},1))>=65,CODE(MID({u},{i},1))<=90)"
    return f"IFERROR(AND(LEN(TRIM({x}))=2,{one(1)},{one(2)}),FALSE)"


def email_ok(em):
    e = f"TRIM({em})"
    bad = [f'ISERROR(FIND("@",{e}))', f'LEN({e})-LEN(SUBSTITUTE({e},"@",""))<>1', f'LEFT({e},1)="@"', f'RIGHT({e},1)="@"',
           f'LEFT({e},1)="."', f'RIGHT({e},1)="."', f'ISNUMBER(FIND("..",{e}))', f'ISNUMBER(FIND(".@",{e}))', f'ISNUMBER(FIND("@.",{e}))']
    bad += [f'ISNUMBER(FIND("{ch}",{e}))' for ch in [" ", ",", ";", "<", ">", "(", ")", "[", "]", "\\"]] + [f'ISNUMBER(FIND(CHAR(34),{e}))']
    return "NOT(OR(" + ",".join(bad) + "))"


def ref(n, r):
    return f"counterparties!${C[n]}{r}"


rng = lambda n: f"counterparties!${C[n]}$2:${C[n]}${last}"
arr = "{1,2,3,4,5,6,7,8,9}"
for r in range(2, last + 1):
    raw_tx = ref("taxId", r)
    tx = f"TRIM({raw_tx})"  # sistem hücreyi kırpar
    t = f"MOD(MID({tx},{arr},1)+10-{arr},10)"
    vkn_ok = f"MOD(10-MOD(SUMPRODUCT(MOD({t}*2^(10-{arr}),9)+9*({t}=9)),10),10)=--RIGHT({tx},1)"
    D = lambda i: f"--MID({tx},{i},1)"
    tckn_ok = (f"AND({D(1)}<>0,MOD(({D(1)}+{D(3)}+{D(5)}+{D(7)}+{D(9)})*7-({D(2)}+{D(4)}+{D(6)}+{D(8)}),10)={D(10)},"
               f"MOD({D(1)}+{D(2)}+{D(3)}+{D(4)}+{D(5)}+{D(6)}+{D(7)}+{D(8)}+{D(9)}+{D(10)},10)={D(11)})")
    digits = f"AND(ISNUMBER(--{tx}),ISERROR(FIND(\".\",{tx})),ISERROR(FIND(\",\",{tx})),ISERROR(FIND(\"-\",{tx})),ISERROR(FIND(\" \",{tx})))"
    tax_valid = f"IFERROR(AND({digits},IF(LEN({tx})=10,{vkn_ok},IF(LEN({tx})=11,{tckn_ok},FALSE))),FALSE)"
    ph = f"OR({tx}=\"1111111111\",{tx}=\"2222222222\",{tx}=\"11111111111\")"
    fph = f"OR({ref('foreignTaxNumber', r)}=\"1111111111\",{ref('foreignTaxNumber', r)}=\"2222222222\",{ref('foreignTaxNumber', r)}=\"11111111111\")"
    roles = ref("roles", r)
    addr_any = "OR(" + ",".join(f'{ref(n, r)}<>""' for n in ["addressPurpose", "addressLine1", "addressLine2", "district", "city", "postalCode", "countryCode"]) + ")"
    em = ref("email", r)
    checks = [
        f'IF({ref("sourceSystem", r)}="","sourceSystem zorunlu; ",IF({ref("sourceSystem", r)}<>"MIKRO","sourceSystem MIKRO olmalı; ",""))',
        f'IF({ref("sourceId", r)}="","sourceId zorunlu; ",IF(COUNTIFS({rng("sourceSystem")},{ref("sourceSystem", r)},{rng("sourceId")},{ref("sourceId", r)})>1,"sourceId dosyada tekrar ediyor (duplicate_in_file); ",""))',
        f'IF(OR({ref("partyKind", r)}="Company",{ref("partyKind", r)}="Person"),"","partyKind Company veya Person olmalı; ")',
        f'IF({ref("legalName", r)}="","legalName zorunlu; ","")',
        f'IF({tx}="","",IF({ph},"taxId yer tutucu olamaz (tax_identity_placeholder); ",IF(NOT({tax_valid}),"taxId geçersiz: VKN 10 / TCKN 11 hane ve kontrol hanesi doğru olmalı (tax_identity_invalid); ","")))',
        f'IF(AND({tx}<>"",{ref("partyKind", r)}="Company",LEN({tx})=11),"Uyarı: tüzel kişide TCKN; ",IF(AND({tx}<>"",{ref("partyKind", r)}="Person",LEN({tx})=10),"Uyarı: gerçek kişide VKN (şahıs şirketi olabilir); ",""))',
        f'IF(AND({ref("taxOffice", r)}<>"",{tx}=""),"Vergi dairesi yalnız taxId ile yazılır (tax_office_requires_tax_identity); ","")',
        f'IF(AND({ref("foreignTaxNumber", r)}<>"",{ref("foreignCountryCode", r)}=""),"Yurt dışı numara ülke koduyla yazılır (foreign_identity_incomplete); ","")',
        f'IF({ref("foreignCountryCode", r)}="","",IF(OR(NOT({az2(ref("foreignCountryCode", r))}),UPPER(TRIM({ref("foreignCountryCode", r)}))="TR"),"foreignCountryCode iki harf A–Z ve TR dışı olmalı (foreign_country_invalid); ",""))',
        f'IF(AND({ref("foreignCountryCode", r)}<>"",{tx}<>"",NOT({ph})),"VKN/TCKN ve yurt dışı kimlik birlikte yazılamaz (tax_identity_kind_conflict, KIM-D79); ","")',
        f'IF(AND({ref("foreignTaxNumber", r)}<>"",{fph}),"Uyarı: yer tutucu yabancı numara boş sayılır (KIM-D81); ","")',
        f'IF({roles}="","roles zorunlu; ",IF(ISNUMBER(SEARCH("Service",{roles})),"Hizmet rolü kaldırıldı (KIM-D114); ",IF(AND(ISNUMBER(SEARCH("Tolling",{roles})),ISERROR(SEARCH("Customer",{roles})),ISERROR(SEARCH("Supplier",{roles}))),"Fason satırında Customer veya Supplier da olmalı (direction_role_required); ","")))',
        f'IF(ISNUMBER(SEARCH("Tolling",{roles})),"Fason rolü dosyada yazılmaz; ilk fason işinde kendiliğinden eklenir (KIM-D116); ","")',
        f'IF({addr_any},IF(OR({ref("addressPurpose", r)}="",{ref("addressLine1", r)}="",{ref("countryCode", r)}=""),"Adres varsa addressPurpose, addressLine1 ve countryCode zorunlu (address_incomplete); ",""),"Uyarı: adres yok — cari resmî belge için taslak kalır (KIM-D63); ")',
        f'IF(AND({ref("countryCode", r)}<>"",NOT({az2(ref("countryCode", r))})),"countryCode iki harf A–Z olmalı (value_invalid); ","")',
        f'IF(AND({ref("addressPurpose", r)}<>"",{ref("addressPurpose", r)}<>"billing",{ref("addressPurpose", r)}<>"delivery",{ref("addressPurpose", r)}<>"operational"),"addressPurpose billing, delivery veya operational olmalı (value_invalid); ","")',
        f'IF({em}="","",IF(NOT({email_ok(em)}),"E-posta biçimi hatalı (contact_invalid); ",""))',
        f'IF(AND({raw_tx}<>"",{raw_tx}<>{tx}),"Bilgi: taxId baş/son boşluğu sistemde kırpılır; ","")',
        *[f'IF(LEN(TRIM({ref(n, r)}))>{mx},"{n} en çok {mx} karakter (too_long); ","")' for n, w, req, hlp, mx in COLS if mx and n in LIST_COLS],
        f'IF(AND({tx}<>"",NOT({ph}),COUNTIF({rng("taxId")},{tx})>1),"Bilgi: aynı VKN/TCKN başka satırda — tek cariye bağlanır (KIM-D61); ","")',
        f'IF(AND({tx}<>"",NOT({ph}),COUNTIF(counterparties!${C["taxId"]}$2:${C["taxId"]}{r},{tx})>1),"Bilgi: aynı VKN\'nin sonraki satırı — adresi teslimat (delivery) adresi olarak yazılır, telefon ve e-postası alınmaz (contact_not_applied); ","")',
        f'IF(AND({tx}="",{ref("foreignCountryCode", r)}=""),"Uyarı: VKN/TCKN yok — her zaman yeni cari açılır ve resmî belge için taslak kalır (KIM-D61, KIM-D63); ","")',
    ]
    k[f"A{r}"] = r
    k[f"B{r}"] = f'=IF({ref("legalName", r)}="","",{ref("legalName", r)})'
    k[f"C{r}"] = f'=IF(AND({ref("sourceId", r)}="",{ref("legalName", r)}=""),"",' + "&".join(checks) + ")"
    for c in ("A", "B", "C"):
        k[f"{c}{r}"].font = BASE
severity_cf(k, f"C2:C{last}", "C2")
k.sheet_properties.tabColor = "C00000"

# ---- Ornek (SENTETIK)
o = wb.create_sheet("Ornek_SENTETIK")
for i, (n, *_ ) in enumerate(COLS, start=1):
    c = o.cell(1, i, n); c.font = HEAD; c.fill = HEAD_FILL
    o.column_dimensions[get_column_letter(i)].width = COLS[i - 1][1]
ex = ["MIKRO", "120.01.SNT001", "120.01.SNT001", "Company", "SENTETIK Örnek Ticaret Ltd. Şti.", "SENTETIK", "9000000017", "SENTETIK VD",
      "", "", "Customer", "billing", "SENTETIK Mah. Örnek Sok. No:1", "", "Merkez", "Osmaniye", "80000", "TR", "", "ornek@sentetik.invalid"]
for i, v in enumerate(ex, start=1):
    c = o.cell(2, i, v); c.font = EX; c.fill = EX_FILL
o.cell(4, 1, "SENTETIK örnek satır — gerçek veri değildir; bu sekme yüklenmez. Sistem yalnız CSV okur: yüklemeden önce yalnız ilk sayfa (counterparties) CSV'ye dönüştürülür.").font = BOLD

# ---- Nasil
nsh = wb.create_sheet("Nasil_Doldurulur")
text_sheet(nsh, "Cari Açılış Dosyası (GDC) — nasıl doldurulur", [
    "Bu dosya ERP'nin cari açılış partisinin (P2-c) hazırlık ve kontrol dosyasıdır; xlsx olarak yüklenmez. Kolon adları ve sırası değiştirilmez, satır 1 başlıktır, veri 2. satırdan başlar. 'Kontrol' sekmesi her satırı önceden denetler; 'Ornek_SENTETIK' yalnız örnektir.",
    "GİZLİLİK: Dolu dosya gerçek müşteri/tedarikçi bilgisi içerir; GitHub'a, PR'a veya yoruma konmaz.",
    "",
    "## Yükleme biçimi: CSV",
    "• Sistem cari açılışında yalnız CSV okur: UTF-8, virgül ayraçlı (RFC 4180). Ekran yalnız .csv dosyası kabul eder.",
    "• Yüklemeden önce yalnız İLK SAYFA (counterparties) CSV'ye dönüştürülür: python3 xlsx_to_csv.py <dosya.xlsx> counterparties <cari.csv> (araç: docs/operations/veri/acilis_sablonlari/uretici/xlsx_to_csv.py). Araç yalnız dolu satırları yazar; tarihler YYYY-MM-DD, ondalık ayıracı noktadır.",
    "• Türkçe Excel'in 'Farklı kaydet → CSV' çıktısı ';' ayraçlı olur; sistem bu dosyayı reddeder (file_invalid / header_invalid). Dönüştürmede bu aracı kullanın.",
    "",
    "## Kapsam (Sinan kararları)",
    "• Yalnız Mikro 120 (alıcılar) ve 320 (satıcılar) hesaplarındaki cariler (KIM-D109); son 2 yılda hareketi olan veya açık bakiyesi olanlar (KIM-D110). Personel vb. diğer hesaplar girmez.",
    "• Önce 20–30 carilik küçük örnek gönderilir; önizleme hataları düzeltildikten sonra tam döküm gelir (YOL-D77).",
    "• Her Mikro hesabı ayrı satırdır: 120 hesabı → roles = Customer, 320 hesabı → roles = Supplier; sourceId = o hesabın Mikro kodu. Aynı firmanın iki satırı aynı VKN ile tek cariye bağlanır ve kodlar doğru alana yazılır (KIM-D61, KIM-D92) (Sinan, 6 Aralık 2026; karar kaydı bekliyor).",
    "• Aynı VKN'li ikinci (ve sonraki) satır: sistem ilk satırın adresini fatura adresi olarak tutar; sonraki satırın adresi teslimat (delivery) adresi olarak yazılır, telefon ve e-postası alınmaz (contact_not_applied uyarısı). Kontrol bu satırları turuncu bilgiyle gösterir.",
    "• Fason rolü dosyada yazılmaz; ilk fason işinde kendiliğinden eklenir (KIM-D116). Hizmet rolü yoktur (KIM-D114).",
    "• Her caride Mikro'daki adres fatura adresi (addressPurpose = billing) olarak taşınır; teslimat adresleri sonra kartta eklenir. Telefon ve e-posta Mikro'da varsa taşınır (Sinan, 6 Aralık 2026; karar kaydı bekliyor).",
    "• Müşteri (fiyat) grubu bu dosyayla taşınmaz; gruplar tanımlandıktan sonra kartta atanır (KIM-D111). Kredi limitleri ayrı dosyadadır (YOL-D76). Bakiyeler açık alacak/borç dosyalarındadır (YOL-D52).",
    "",
    "## Sistem kuralları (Kontrol sekmesi bunları uygular)",
    "• sourceSystem + sourceId dosyada tekil. legalName zorunlu (≤ 250), tradeName ≤ 200, vergi dairesi ≤ 100, yabancı numara ≤ 50, adres satırı ≤ 250, ilçe/il ≤ 100, posta kodu ≤ 20, telefon ≤ 32, e-posta ≤ 254.",
    "• taxId: VKN 10 hane (Gelir İdaresi kontrol hanesi) veya TCKN 11 hane (NVİ kontrol haneleri); metin olarak girin (baştaki sıfır kaybolmasın). Yer tutucu yazılmaz (KIM-D65). VKN'siz satır her zaman yeni cari açar (KIM-D61).",
    "• Vergi dairesi yalnız taxId ile; ERP'de doluysa dosyadaki değer yazılmaz, fark uyarıdır (KIM-D62/D75).",
    "• Yurt dışı cari: foreignCountryCode (2 harf, TR değil) zorunlu, foreignTaxNumber isteğe bağlı; VKN/TCKN ile birlikte yazılamaz (KIM-D77, KIM-D79). Yer tutucu yabancı numara boş sayılır (KIM-D81).",
    "• Ülke kodları (countryCode, foreignCountryCode) iki harf A–Z. E-posta tek bir @ ile geçerli bir adres olmalı (contact_invalid); Kontrol'deki e-posta kuralı sistem kuralının yaklaşık taklididir, son söz sistem önizlemesindedir. taxId'nin baş/son boşluğunu sistem kırpar (turuncu bilgi).",
    "• Adres: bir adres hücresi doluysa addressPurpose, addressLine1 ve countryCode zorunlu. Adresi veya kimliği eksik cari taslak kalır; fatura/irsaliye ve ödeme için tamamlanır (KIM-D63).",
    "• Kırmızı = sistem reddeder veya kararlara aykırı (ör. Hizmet rolü KIM-D114 ve MIKRO dışı sourceSystem KIM-D109: şablon kuralı, sistem uygulaması bekliyor); turuncu = uyarı/bilgi (satır yüklenir).",
    "",
    "## Yükleme ve onay",
    "• Hazırlayan: Muhasebe Müdürü (yedeği Finans Müdürü) önizler ve gönderir; onaylayan: Genel Müdür. Hazırlayan onaylayamaz; onay dosyanın tamamına ve hash'ine bağlıdır (YOL-D51, ROL-D32, ROL-D41).",
    "• Kalıcı sebeple uygulanamayan satırlar onaylayan tarafından gerekçeyle çıkarılabilir ve düzeltilmiş dosyayla yeniden yüklenir; satır düzenleme yoktur (YOL-D55, YOL-D61).",
    "• Dosya en çok 20.000 satır ve 8 MB.",
])
wb._sheets = [wb["counterparties"], wb["Kontrol"], wb["Nasil_Doldurulur"], wb["Ornek_SENTETIK"]]
wb.active = 0
wb.save(OUT)
print("ok")
