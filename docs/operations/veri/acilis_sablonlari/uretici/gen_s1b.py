import json, sys
from openpyxl import Workbook
from common import *

OUT, SEED = sys.argv[1], sys.argv[2]
seed = json.load(open(SEED, encoding="utf-8"))["OrganizationSeed"]
N = 200
DURUM = ["Doğru", "Düzelt", "Kaldır", "Yeni"]
EH = ["Evet", "Hayır"]
SITE_TYPE = {"Factory": "Fabrika", "Warehouse": "Depo", "ExternalWarehouse": "Dış depo"}
WC_KIND = {"Paint": "Boyama", "TubeProfile": "Boru / Profil", "Slitting": "Dilme", "ColdRolling": "Soğuk hadde", "CutToLength": "Boy kesme"}
BOLUM = ["Üretim", "Depo", "Satış", "Satınalma", "Finans/Muhasebe", "Yönetim", "Bakım"]

wb = Workbook()
ws = wb.active
ws.title = "Nasil_Doldurulur"
text_sheet(ws, "S-1 Şirket Kurulum Formu — nasıl doldurulur", [
    "Bu form ilk kurulum dosyasının (YOL-D50) ve kurulum ana verisinin kaynağıdır. Satırlar sistemde bugün tanımlı olan bilgilerle ön doludur. Her satırda 'Durum' sütununu seçin:",
    "   • Doğru: satır olduğu gibi kalır.  • Düzelt: 'Düzeltme' sütununa hangi alanın ne olacağını yazın (ör. 'Ad: Hol 2 - Galvaniz').  • Kaldır: satır kurulmaz.  • Yeni: eklediğiniz satır.",
    "Boş bir 'Durum' hücresi kontrol sütununda hata olarak görünür. Göndermeden önce bütün Kontrol hücreleri boş olmalıdır.",
    "",
    "## Sekmeler ve sistemde kullanımı",
    "• Sirketler: şirket kodu, resmî unvan, VKN, yer tutucu ve fatura kesebilir bilgisi. İlk kurulum komutu (YOL-D50) bu alanları denetler: kod zorunlu ve en çok 64 karakter, unvan en çok 250 karakter, VKN 10 rakam ve Gelir İdaresi kontrol hanesi doğru; yer tutucu olmayan şirkette VKN zorunlu; fatura kesebilen şirket yer tutucu olamaz ve VKN taşır (KIM-D28). Kod, VKN ve kimlik dosyada tekrar edemez. Kayıtlı veriden farklı bir dosya reddedilir.",
    "• İlk canlı kullanım yalnız GDC'dedir (YOL-D56). GSP ve GIN satırları bilgi ve sonraki kurulum içindir. GIN gerçek unvan/VKN gelene kadar yer tutucudur ve resmî belgeye kapalıdır (OPEN-001-GIN, DEC-ORG-005). Gerçek değerleri biliyorsanız 'Düzelt' ile yazın; OPEN kaydının kapatılması ayrı insan kapısıdır.",
    "• Tesisler: fabrika, depo ve dış depolar. Tür listesi sistemdekiyle aynıdır: Fabrika / Depo / Dış depo. Kod en çok 64, ad en çok 200 karakter.",
    "• Lokasyonlar: tesis içindeki hol/alan. Stok ve etiketler lokasyonda tutulur. Kod en çok 64, ad en çok 200 karakter; kod tekrar edemez.",
    "• Is_Merkezleri: üretim hatları. Tür listesi sistemdeki beş türdür (Boyama, Boru/Profil, Dilme, Soğuk hadde, Boy kesme). Yeni bir tür gerekiyorsa 'Not' sütununa yazın; yeni tür bir kod değişikliği gerektirir ve ana geliştirme oturumuna iletilir.",
    "• Masraf_Merkezleri: FNS-D145'e göre şirket bazında iki seviye vardır: bölüm (Üretim, Depo, Satış, Satınalma, Finans/Muhasebe, Yönetim, Bakım) ve altında hat/tesis. Gider satırında zorunlu, stok alımında boştur. Proje ayrı ve isteğe bağlı bir alandır. Bölüm listesi kararla sabittir; yeni bölüm ayrı bir karar ister. Ayarlar ekranı YOL-D72 diliminde (İP-15) gelir.",
    "",
    "## Uygulama ayrıntıları (geri alınabilir; karar değildir)",
    "• Masraf merkezlerinde 'Üretim' altına mevcut iş merkezleri, 'Depo' altına mevcut tesisler öneri olarak yazıldı. Durumlarını siz seçin.",
    "• Alt hat/tesis kodu biçimi önerisi: BÖLÜM-KISA (ör. URT-DILME). Kod en çok 64 karakter, boşluksuz.",
    "",
    "Renkler: Mavi = zorunlu · Gri = formül veya sistemden gelen değer · Sarı = SENTETIK örnek · Kırmızı = hata.",
])

wl = wb.create_sheet("Listeler")
for col, vals in enumerate([DURUM, EH, list(SITE_TYPE.values()), list(WC_KIND.values()), BOLUM], start=1):
    for i, v in enumerate(vals, start=1):
        wl.cell(row=i, column=col, value=v)
wl.sheet_state = "hidden"
L_DURUM, L_EH, L_SITE, L_WC, L_BOL = (f"=Listeler!${c}$1:${c}${n}" for c, n in
                                      zip("ABCDE", [len(DURUM), len(EH), len(SITE_TYPE), len(WC_KIND), len(BOLUM)]))


def common_checks(r, durum_col):
    return f'IF({durum_col}{r}="","Durum seçin; ","")'


def vkn_ok(cell):
    arr = "{1,2,3,4,5,6,7,8,9}"
    t = f"MOD(MID({cell},{arr},1)+10-{arr},10)"
    total = f"SUMPRODUCT(MOD({t}*2^(10-{arr}),9)+9*({t}=9))"
    return f"AND(LEN({cell})=10,ISNUMBER(--{cell}),ISERROR(FIND(\".\",{cell})),ISERROR(FIND(\"-\",{cell})),MOD(10-MOD({total},10),10)=--RIGHT({cell},1))"


# ---- Sirketler
w = wb.create_sheet("Sirketler")
cols = [("Şirket kodu *", 12, "req"), ("Resmî unvan *", 50, "req"), ("VKN\n(10 rakam)", 14, "opt"),
        ("Yer tutucu mu? *", 12, "req"), ("Fatura kesebilir mi? *", 12, "req"), ("Durum *", 11, "req"),
        ("Düzeltme\n(alan: yeni değer)", 36, "opt"), ("Not", 30, "opt"), ("Kontrol (formül)", 60, "calc")]
header(w, 1, cols)
last = 2 + N
style_body(w, 2, last, cols)
for c, v in zip("ABCDEFGH", ["ORNEK", "SENTETIK Örnek Şirket Ltd. Şti.", "9000000017", "Hayır", "Evet", "Doğru", "", "SENTETIK örnek satır"]):
    w[f"{c}2"] = v
example_row(w, 2, len(cols))
w["I2"] = "Örnek satır kontrol edilmez"
for i, co in enumerate(seed["Companies"], start=3):
    w[f"A{i}"], w[f"B{i}"], w[f"C{i}"] = co["Code"], co["LegalName"], co["Vkn"] or ""
    w[f"D{i}"] = "Evet" if co["IsPlaceholder"] else "Hayır"
    w[f"E{i}"] = "Evet" if co["InvoiceCapable"] else "Hayır"
    w[f"H{i}"] = {"GDC": "İlk canlı kullanım (YOL-D56)", "GSP": "GDC kabulünden sonra", "GIN": "Yer tutucu (OPEN-001-GIN)"}.get(co["Code"], "")
    w[f"C{i}"].number_format = "@"
w.column_dimensions["C"].number_format = "@"
for r in range(3, last + 1):
    w[f"C{r}"].number_format = "@"
    ch = [
        f'IF(A{r}="","Kod zorunlu; ",IF(COUNTIF($A$3:$A${last},A{r})>1,"Kod tekrar ediyor; ",""))',
        f'IF(LEN(A{r})>64,"Kod en çok 64 karakter; ","")',
        f'IF(B{r}="","Unvan zorunlu; ",IF(LEN(B{r})>250,"Unvan en çok 250 karakter; ",""))',
        f'IF(C{r}="","",IF(IFERROR(NOT({vkn_ok(f"C{r}")}),TRUE),"VKN 10 rakam olmalı ve kontrol hanesi doğru olmalı; ",""))',
        f'IF(AND(C{r}<>"",COUNTIF($C$3:$C${last},C{r})>1),"VKN tekrar ediyor; ","")',
        f'IF(AND(D{r}="Hayır",C{r}=""),"Yer tutucu olmayan şirkette VKN zorunlu (KIM-D28); ","")',
        f'IF(AND(E{r}="Evet",OR(D{r}="Evet",C{r}="")),"Fatura kesen şirket yer tutucu olamaz ve VKN taşımalı; ","")',
        f'IF(OR(D{r}="",E{r}=""),"Yer tutucu ve fatura alanları zorunlu; ","")',
        common_checks(r, "F"),
        f'IF(AND(F{r}="Düzelt",G{r}=""),"Düzeltmeyi yazın; ","")',
    ]
    w[f"I{r}"] = f'=IF(AND(A{r}="",B{r}="",F{r}=""),"",' + "&".join(ch) + ")"
list_dv(w, f"D3:E{last}", L_EH)
list_dv(w, f"F3:F{last}", L_DURUM)
custom_dv(w, f"C3:C{last}", f'=AND(LEN(C3)=10,ISNUMBER(--C3))', "VKN tam 10 rakam olmalı.", "10 rakam; kontrol hanesi Kontrol sütununda denetlenir.")
flag_cf(w, f"I3:I{last}", "I3")

# ---- Tesisler
gdc = next(c["Code"] for c in seed["Companies"] if c.get("ApplyTopologyTemplates"))
w = wb.create_sheet("Tesisler")
cols = [("Şirket kodu *", 11, "req"), ("Tesis kodu *", 16, "req"), ("Tesis adı *", 30, "req"), ("Tür *", 12, "req"),
        ("Durum *", 11, "req"), ("Düzeltme", 32, "opt"), ("Not", 28, "opt"), ("Kontrol (formül)", 50, "calc")]
header(w, 1, cols)
style_body(w, 2, last, cols)
for c, v in zip("ABCDEG", ["ORNEK", "SNT-SITE", "SENTETIK Örnek Depo", "Depo", "Doğru", "SENTETIK örnek satır"]):
    w[f"{c}2"] = v
example_row(w, 2, len(cols)); w["H2"] = "Örnek satır kontrol edilmez"
for i, s in enumerate(seed["SiteTemplates"], start=3):
    w[f"A{i}"], w[f"B{i}"], w[f"C{i}"], w[f"D{i}"] = gdc, s["Code"], s["Name"], SITE_TYPE[s["Type"]]
for r in range(3, last + 1):
    ch = [
        f'IF(COUNTIF(Sirketler!$A$3:$A${last},A{r})=0,"Şirket kodu Sirketler sekmesinde yok; ","")',
        f'IF(B{r}="","Tesis kodu zorunlu; ",IF(COUNTIF($B$3:$B${last},B{r})>1,"Tesis kodu tekrar ediyor; ",""))',
        f'IF(OR(LEN(B{r})>64,ISNUMBER(FIND(" ",B{r}))),"Kod boşluksuz ve en çok 64 karakter; ","")',
        f'IF(C{r}="","Ad zorunlu; ",IF(LEN(C{r})>200,"Ad en çok 200 karakter; ",""))',
        f'IF(D{r}="","Tür zorunlu; ","")', common_checks(r, "E"),
        f'IF(AND(E{r}="Düzelt",F{r}=""),"Düzeltmeyi yazın; ","")',
    ]
    w[f"H{r}"] = f'=IF(AND(A{r}="",B{r}="",E{r}=""),"",' + "&".join(ch) + ")"
list_dv(w, f"A3:A{last}", f"=Sirketler!$A$3:$A${last}")
list_dv(w, f"D3:D{last}", L_SITE)
list_dv(w, f"E3:E{last}", L_DURUM)
flag_cf(w, f"H3:H{last}", "H3")

# ---- Lokasyonlar
w = wb.create_sheet("Lokasyonlar")
cols = [("Tesis kodu *", 16, "req"), ("Lokasyon kodu *", 18, "req"), ("Lokasyon adı *", 32, "req"),
        ("Durum *", 11, "req"), ("Düzeltme", 32, "opt"), ("Not", 28, "opt"), ("Kontrol (formül)", 50, "calc")]
header(w, 1, cols)
style_body(w, 2, last, cols)
for c, v in zip("ABCDF", ["SNT-SITE", "SNT-L1", "SENTETIK Örnek Alan", "Doğru", "SENTETIK örnek satır"]):
    w[f"{c}2"] = v
example_row(w, 2, len(cols)); w["G2"] = "Örnek satır kontrol edilmez"
r = 3
for s in seed["SiteTemplates"]:
    for loc in s["Locations"]:
        w[f"A{r}"], w[f"B{r}"], w[f"C{r}"] = s["Code"], loc["Code"], loc["Name"]
        r += 1
for r in range(3, last + 1):
    ch = [
        f'IF(COUNTIF(Tesisler!$B$3:$B${last},A{r})=0,"Tesis kodu Tesisler sekmesinde yok; ","")',
        f'IF(B{r}="","Lokasyon kodu zorunlu; ",IF(COUNTIF($B$3:$B${last},B{r})>1,"Lokasyon kodu tekrar ediyor; ",""))',
        f'IF(OR(LEN(B{r})>64,ISNUMBER(FIND(" ",B{r}))),"Kod boşluksuz ve en çok 64 karakter; ","")',
        f'IF(C{r}="","Ad zorunlu; ",IF(LEN(C{r})>200,"Ad en çok 200 karakter; ",""))',
        common_checks(r, "D"), f'IF(AND(D{r}="Düzelt",E{r}=""),"Düzeltmeyi yazın; ","")',
        f'IF(AND(D{r}<>"Kaldır",COUNTIFS(Tesisler!$B$3:$B${last},A{r},Tesisler!$E$3:$E${last},"Kaldır")>0),"Tesisi kaldırılan lokasyon; ","")',
    ]
    w[f"G{r}"] = f'=IF(AND(A{r}="",B{r}="",D{r}=""),"",' + "&".join(ch) + ")"
list_dv(w, f"A3:A{last}", f"=Tesisler!$B$3:$B${last}")
list_dv(w, f"D3:D{last}", L_DURUM)
flag_cf(w, f"G3:G{last}", "G3")

# ---- Is_Merkezleri
w = wb.create_sheet("Is_Merkezleri")
cols = [("İş merkezi kodu *", 14, "req"), ("Ad *", 26, "req"), ("Lokasyon kodu *", 16, "req"), ("Tür *", 16, "req"),
        ("Durum *", 11, "req"), ("Düzeltme", 32, "opt"), ("Not", 30, "opt"), ("Kontrol (formül)", 50, "calc")]
header(w, 1, cols)
style_body(w, 2, last, cols)
for c, v in zip("ABCDEG", ["SNT-WC", "SENTETIK Örnek Hat", "SNT-L1", "Dilme", "Doğru", "SENTETIK örnek satır"]):
    w[f"{c}2"] = v
example_row(w, 2, len(cols)); w["H2"] = "Örnek satır kontrol edilmez"
for i, wc in enumerate(seed["WorkCenters"], start=3):
    w[f"A{i}"], w[f"B{i}"], w[f"C{i}"], w[f"D{i}"] = wc["Code"], wc["Name"], wc["LocationCode"], WC_KIND[wc["Kind"]]
for r in range(3, last + 1):
    ch = [
        f'IF(A{r}="","Kod zorunlu; ",IF(COUNTIF($A$3:$A${last},A{r})>1,"Kod tekrar ediyor; ",""))',
        f'IF(OR(LEN(A{r})>64,ISNUMBER(FIND(" ",A{r}))),"Kod boşluksuz ve en çok 64 karakter; ","")',
        f'IF(B{r}="","Ad zorunlu; ",IF(LEN(B{r})>200,"Ad en çok 200 karakter; ",""))',
        f'IF(COUNTIF(Lokasyonlar!$B$3:$B${last},C{r})=0,"Lokasyon kodu Lokasyonlar sekmesinde yok; ","")',
        f'IF(D{r}="","Tür zorunlu; ","")', common_checks(r, "E"),
        f'IF(AND(E{r}="Düzelt",F{r}=""),"Düzeltmeyi yazın; ","")',
    ]
    w[f"H{r}"] = f'=IF(AND(A{r}="",B{r}="",E{r}=""),"",' + "&".join(ch) + ")"
list_dv(w, f"C3:C{last}", f"=Lokasyonlar!$B$3:$B${last}")
list_dv(w, f"D3:D{last}", L_WC, error="Sistemdeki beş türden birini seçin; yeni tür için Not'a yazın.")
list_dv(w, f"E3:E{last}", L_DURUM)
flag_cf(w, f"H3:H{last}", "H3")

# ---- Masraf_Merkezleri
w = wb.create_sheet("Masraf_Merkezleri")
cols = [("Şirket kodu *", 11, "req"), ("Bölüm * (FNS-D145)", 18, "req"), ("Alt hat/tesis kodu\n(boş = yalnız bölüm)", 20, "opt"),
        ("Alt hat/tesis adı", 30, "opt"), ("Durum *", 11, "req"), ("Düzeltme", 30, "opt"), ("Not", 34, "opt"), ("Kontrol (formül)", 50, "calc")]
header(w, 1, cols)
style_body(w, 2, last, cols)
for c, v in zip("ABCDEG", ["ORNEK", "Üretim", "SNT-URT", "SENTETIK Örnek Hat", "Doğru", "SENTETIK örnek satır"]):
    w[f"{c}2"] = v
example_row(w, 2, len(cols)); w["H2"] = "Örnek satır kontrol edilmez"
r = 3
for b in BOLUM:
    w[f"A{r}"], w[f"B{r}"], w[f"G{r}"] = gdc, b, "Bölüm (FNS-D145)"
    r += 1
short = {"WC-PAINT": "URT-BOYA", "WC-TUBE": "URT-BORU", "WC-SLIT": "URT-DILME", "WC-CR": "URT-SOGUK", "WC-CUT": "URT-BOYKESME"}
for wc in seed["WorkCenters"]:
    w[f"A{r}"], w[f"B{r}"], w[f"C{r}"], w[f"D{r}"] = gdc, "Üretim", short.get(wc["Code"], "URT-" + wc["Code"]), wc["Name"]
    w[f"G{r}"] = f"Öneri: iş merkezi {wc['Code']} (uygulama ayrıntısı)"
    r += 1
for s in seed["SiteTemplates"]:
    if s["Type"] in ("Warehouse", "ExternalWarehouse"):
        w[f"A{r}"], w[f"B{r}"], w[f"C{r}"], w[f"D{r}"] = gdc, "Depo", "DEP-" + s["Code"].replace("SITE-", ""), s["Name"]
        w[f"G{r}"] = f"Öneri: tesis {s['Code']} (uygulama ayrıntısı)"
        r += 1
for r in range(3, last + 1):
    ch = [
        f'IF(COUNTIF(Sirketler!$A$3:$A${last},A{r})=0,"Şirket kodu Sirketler sekmesinde yok; ","")',
        f'IF(B{r}="","Bölüm zorunlu; ","")',
        f'IF(AND(C{r}<>"",COUNTIFS($A$3:$A${last},A{r},$C$3:$C${last},C{r})>1),"Alt kod tekrar ediyor; ","")',
        f'IF(AND(C{r}="",COUNTIFS($A$3:$A${last},A{r},$B$3:$B${last},B{r},$C$3:$C${last},"")>1),"Bölüm satırı tekrar ediyor; ","")',
        f'IF(OR(LEN(C{r})>64,ISNUMBER(FIND(" ",C{r}))),"Kod boşluksuz ve en çok 64 karakter; ","")',
        f'IF(AND(C{r}<>"",D{r}=""),"Alt hat adı zorunlu; ","")',
        common_checks(r, "E"), f'IF(AND(E{r}="Düzelt",F{r}=""),"Düzeltmeyi yazın; ","")',
    ]
    w[f"H{r}"] = f'=IF(AND(A{r}="",B{r}="",E{r}=""),"",' + "&".join(ch) + ")"
list_dv(w, f"A3:A{last}", f"=Sirketler!$A$3:$A${last}")
list_dv(w, f"B3:B{last}", L_BOL, error="Bölüm listesi FNS-D145 ile sabittir; yeni bölüm ayrı karar ister.")
list_dv(w, f"E3:E{last}", L_DURUM)
flag_cf(w, f"H3:H{last}", "H3")

wb._sheets = [wb[n] for n in ["Nasil_Doldurulur", "Sirketler", "Tesisler", "Lokasyonlar", "Is_Merkezleri", "Masraf_Merkezleri", "Listeler"]]
wb.active = 1
wb.save(OUT)
print("ok")
