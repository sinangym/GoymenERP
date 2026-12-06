import json, sys
from openpyxl import Workbook
from openpyxl.comments import Comment
from common import *

OUTDIR, SEED = sys.argv[1], sys.argv[2]
seed = json.load(open(SEED, encoding="utf-8"))["OrganizationSeed"]
LOCS = [loc["Code"] for s in seed["SiteTemplates"] for loc in s["Locations"]]
CUR = ["TRY", "USD", "EUR", "GBP"]
N = 3000


def build(path, title, intro, sheets):
    wb = Workbook()
    nsh = wb.active
    nsh.title = "Nasil_Doldurulur"
    lw = wb.create_sheet("Listeler")
    lists = {}
    col = 1
    for name, vals in [("loc", LOCS), ("cur", CUR)] + [(f"enum{i}", s) for i, s in enumerate(sorted({tuple(c[2][5:].split("|")) for sh in sheets for c in sh[2] if c[2].startswith("enum:")}))]:
        for j, v in enumerate(vals, start=1):
            lw.cell(j, col, v)
        lists[name if not name.startswith("enum") else "|".join(vals)] = f"=Listeler!${get_column_letter(col)}$1:${get_column_letter(col)}${len(vals)}"
        col += 1
    lw.sheet_state = "hidden"
    for sname, sdesc, cols in sheets:
        ws = wb.create_sheet(sname)
        allcols = cols + [("Kontrol", "calc", "text", False, "Formül: boş = sorun yok", 70)]
        for i, (n, kind, typ, req, hlp, w) in enumerate(allcols, start=1):
            c = ws.cell(1, i, n)
            c.font = HEAD; c.fill = HEAD_FILL if kind != "prep" else PatternFill("solid", fgColor="7F6000"); c.border = BORDER
            c.alignment = Alignment(wrap_text=True, vertical="center")
            c.comment = Comment(("ZORUNLU. " if req else "") + hlp, "Göymen ERP")
            ws.column_dimensions[get_column_letter(i)].width = w
        ws.row_dimensions[1].height = 32
        ws.freeze_panes = "A2"
        L = {n: get_column_letter(i) for i, (n, *_r) in enumerate(allcols, start=1)}
        last = N + 1
        for r in range(2, last + 1):
            for i, (n, kind, typ, req, hlp, w) in enumerate(allcols, start=1):
                cell = ws.cell(r, i); cell.font = BASE
                if typ in ("text", "code") and n != "Kontrol":
                    cell.number_format = "@"
                if typ == "date":
                    cell.number_format = "yyyy-mm-dd"
                if n == "Kontrol":
                    cell.fill = CALC_FILL
            checks = []
            names = [c[0] for c in cols]
            for (n, kind, typ, req, hlp, w) in cols:
                c = f"{L[n]}{r}"
                if req:
                    checks.append(f'IF({c}="","{n} zorunlu; ","")')
                if typ.startswith("dec"):
                    scale = 3 if "kg" in n.lower() or n == "quantityKg" else 2
                    pos = "positive" in typ
                    cond = f"{c}<=0" if pos else f"{c}<0"
                    checks.append(f'IF({c}="","",IF(OR(NOT(ISNUMBER({c})),{cond}),"{n}: {"sıfırdan büyük" if pos else "negatif olmayan"} sayı olmalı; ",IF(ROUND({c},{scale})<>{c},"{n}: en çok {scale} ondalık; ","")))')
                if typ == "int":
                    checks.append(f'IF({c}="","",IF(OR(NOT(ISNUMBER({c})),{c}<0,INT({c})<>{c}),"{n}: tam sayı olmalı (adet ondalıksız, KLN-D119); ",""))')
                if typ == "date":
                    checks.append(f'IF({c}="","",IF(NOT(ISNUMBER({c})),"{n}: tarih YYYY-AA-GG olmalı; ",""))')
                if typ == "cur":
                    checks.append(f'IF({c}="","",IF(COUNTIF(Listeler!$B$1:$B${len(CUR)},{c})=0,"{n}: TRY/USD/EUR/GBP; ",""))')
                if typ == "loc":
                    checks.append(f'IF({c}="","",IF(COUNTIF(Listeler!$A$1:$A${len(LOCS)},{c})=0,"{n}: S-1b lokasyon listesinde yok; ",""))')
                if typ.startswith("enum:"):
                    vals = typ[5:].split("|")
                    checks.append(f'IF({c}="","",IF(OR(' + ",".join(f'{c}="{v}"' for v in vals) + f'),"","{n}: {"/".join(vals)} olmalı; "))')
                if typ == "code" and "max64" in kind:
                    checks.append(f'IF(LEN({c})>64,"{n}: en çok 64 karakter; ","")')
            if "sourceId" in names:
                checks.append(f'IF(AND({L["sourceId"]}{r}<>"",COUNTIFS(${L["sourceSystem"]}$2:${L["sourceSystem"]}${last},{L["sourceSystem"]}{r},${L["sourceId"]}$2:${L["sourceId"]}${last},{L["sourceId"]}{r})>1),"sourceId dosyada tekrar ediyor; ","")')
            if "labelCode" in names:
                checks.append(f'IF(AND({L["labelCode"]}{r}<>"",COUNTIF(${L["labelCode"]}$2:${L["labelCode"]}${last},{L["labelCode"]}{r})>1),"labelCode tekrar ediyor (etiket benzersiz); ","")')
            if "outstandingAmount" in names:
                checks.append(f'IF(AND(ISNUMBER({L["outstandingAmount"]}{r}),ISNUMBER({L["originalAmount"]}{r}),{L["outstandingAmount"]}{r}>{L["originalAmount"]}{r}),"Açık tutar fatura tutarından büyük olamaz; ","")')
                checks.append(f'IF(AND(ISNUMBER({L["dueOn"]}{r}),ISNUMBER({L["documentDate"]}{r}),{L["dueOn"]}{r}<{L["documentDate"]}{r}),"Uyarı: vade fatura tarihinden önce; ","")')
                checks.append(f'IF(AND({L["documentNumber"]}{r}<>"",COUNTIFS(${L["partyCode"]}$2:${L["partyCode"]}${last},{L["partyCode"]}{r},${L["documentNumber"]}$2:${L["documentNumber"]}${last},{L["documentNumber"]}{r})>1),"Aynı cari + belge no tekrar ediyor; ","")')
            if "quantityKg" in names:
                checks.append(f'IF(AND({L["quantityKg"]}{r}="",{L["adet"]}{r}=""),"kg veya adet girilmeli; ","")')
                checks.append(f'IF(AND({L["teorikKg"]}{r}="E",{L["Not"]}{r}=""),"Uyarı: teorik kg — nottaki hesap yazılsın; ","")')
            first = names[0]
            ws[f"{L['Kontrol']}{r}"] = f'=IF(COUNTA({L[first]}{r}:{L[names[-1]]}{r})=0,"",' + "&".join(checks) + ")"
        for (n, kind, typ, req, hlp, w) in cols:
            rng_ = f"{L[n]}2:{L[n]}{last}"
            if typ == "loc":
                list_dv(ws, rng_, lists["loc"])
            elif typ == "cur":
                list_dv(ws, rng_, lists["cur"])
            elif typ.startswith("enum:"):
                list_dv(ws, rng_, lists[typ[5:]])
        severity_cf(ws, f"{L['Kontrol']}2:{L['Kontrol']}{last}", f"{L['Kontrol']}2")
    lines = [intro, "GİZLİLİK: Dolu dosya gerçek işletme verisi içerir (stok, cari, bakiye); GitHub'a, PR'a veya yoruma konmaz.", ""]
    for sname, sdesc, cols in sheets:
        lines.append(f"## {sname}")
        lines.append(sdesc)
        for (n, kind, typ, req, hlp, w) in cols:
            tag = " [HAZIRLIK — sistem kolonu değil]" if kind == "prep" else ""
            lines.append(f"• {n}{' (zorunlu)' if req else ''}: {hlp}{tag}")
        lines.append("")
    lines += ["## Yükleme biçimi: CSV",
              "• Sistem açılış dosyalarını CSV olarak okur: UTF-8, virgül ayraçlı (RFC 4180). Bu xlsx hazırlık ve kontrol içindir; xlsx olarak yüklenmez.",
              "• Yüklemeden önce her sekme ayrı CSV'ye dönüştürülür: python3 xlsx_to_csv.py <dosya.xlsx> <sekme> <cikti.csv> --hazirlik-haric (araç: docs/operations/veri/acilis_sablonlari/uretici/xlsx_to_csv.py). Kahverengi başlıklı hazırlık kolonları ve Kontrol sütunu dönüştürmede kullanılmaz; yalnız dolu satırlar yazılır, tarihler YYYY-MM-DD, ondalık ayıracı noktadır.",
              "• Türkçe Excel'in 'Farklı kaydet → CSV' çıktısı ';' ayraçlı olur; sistem bu dosyayı reddeder. Dönüştürmede bu aracı kullanın.",
              "",
              "Kahverengi başlık = hazırlık kolonu (sistemin bugünkü yükleme biçiminde yok; CSV'ye yazılmaz, ERP'ye aktarımda kullanılır). Mavi başlık = sistem kolonu. Kırmızı = sistem reddeder veya kararlara aykırı, turuncu = uyarı. Kontrol sütunu her satırı denetler.",
              "Tarihler YYYY-AA-GG; ondalık ayıracı yükleme dosyasında noktadır (Excel'de girilen sayı otomatik dönüşür). Açılış tarihi şimdilik boş; her provada o provanın kesim tarihi yazılır (Sinan, 6 Aralık 2026)."]
    text_sheet(nsh, title, lines)
    wb._sheets = [nsh] + [wb[s[0]] for s in sheets] + [lw]
    wb.active = 1
    wb.save(path)


SRC = ("sourceSystem", "sys", "enum:MIKRO|SAYIM", True, "Mikro'dan gelen satır MIKRO; fiziksel sayım satırı SAYIM (Sinan, 6 Aralık 2026).", 11)
SID = ("sourceId", "sys", "text", True, "Kaynak kayıt kimliği (Mikro belge/hesap satır no; sayımda sayım fişi no/satır, ör. SF-012/34). sourceSystem ile birlikte tekil (DEC-MIG-001).", 16)

build(f"{OUTDIR}/Acilis_stok_sayim_maliyet_GDC_v1.xlsx", "Açılış Stok Sayımı ve Maliyeti (GDC) — nasıl doldurulur",
      "Bu dosya açılış stok sayımının ve açılış maliyetinin hazırlık dosyasıdır. Sayım etiket bazındadır: her rulo, sac paketi, profil/boru desteği ayrı satırdır (Sinan, 6 Aralık 2026). Kaydı Operasyon Müdürü yapar, Genel Müdür onaylar; maliyet dosyasını Muhasebe hazırlar, Muhasebe Müdürü veya Genel Müdür onaylar; hazırlayan onaylayamaz (ROL-D32, ROL-D41, YOL-D51). Bazı kolonlar (ERP ürün kartı, adet, sahip cari, dış depo) sistemin bugünkü yükleme biçiminde henüz yok; ana geliştirme oturumuna iletildi, yükleme bu alanlar eklenince yapılır.",
      [("Sayim", "Etiket bazında sayım. Etiketi olmayan stoğa sayım ekibi geçici etiket kodu verir (SAY-0001 …); açılıştan sonra bu koda ERP etiketi basılır. Dış depo stoğu dış deponun açılış tarihli yazılı ekstresiyle, kendi lokasyon koduyla girilir. Emanet/fason malzeme ayrı satırda sahip cari koduyla girilir; stok değerine girmez (Sinan, 6 Aralık 2026).",
        [SRC, SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu (S-1b listesi: OSM-H0…H7, GAZ-DEP, EXT-…).", 12),
         ("labelCode", "sys max64", "code", True, "Etiket kodu; benzersiz. Etiketsizde SAY-0001 gibi geçici kod.", 14),
         ("erpUrunKarti", "prep", "text", True, "ERP ürün kartı: S-2 listesindeki önerilen ad (kartlar açılınca ERP kodu yazılır). Her etiket ERP kartıyla yazılır (KIM-D90).", 34),
         ("productLegacyCode", "sys max64", "code", True, "Mikro stok kodu (sözleşmede zorunlu) — karşılaştırma ve maliyet eşlemesi; Mikro ile toplam kg mutabakatı bu kodla yapılır (KIM-D90).", 16),
         ("heatNumber", "sys max64", "code", False, "Döküm no.", 12),
         ("coilNumber", "sys max64", "code", False, "Bobin/rulo no.", 12),
         ("quantityKg", "sys", "dec-positive", False, "Gerçek kg (tartım), en çok 3 ondalık.", 11),
         ("adet", "prep", "int", False, "Adet (uzun ürün, boru/profil, kesilmiş sac, hasır; KIM-D66). Tam sayı.", 8),
         ("teorikKg", "prep", "enum:E|H", False, "Kg tartılmadıysa E (teorik kg); Not'a hesap yazılır.", 8),
         ("ownerPartyCode", "sys", "code", False, "Emanet/fason malzemede sahibin Mikro cari kodu; kendi stoğunuzda boş.", 14),
         ("Not", "prep", "text", False, "Açıklama (ör. teorik kg hesabı, ekstre no).", 26)]),
       ("Maliyet", "Açılış maliyeti Mikro kodu bazında: o Mikro kodunun açılış tarihindeki Mikro ortalama maliyeti (envanter değeri ÷ kg). Mikro depo bazında tutmuyorsa aynı değer her lokasyon satırına yazılır; o koda düşen her ERP kartına aynen uygulanır (KIM-D100, YOL-D80). Giren ≠ onaylayan (SAT-D304).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu.", 12),
         ("productLegacyCode", "sys max64", "code", True, "Mikro stok kodu.", 16),
         ("unitCostPerKg", "sys", "dec-positive", True, "Kg başına maliyet, TL (şirket para birimi), en çok 2 ondalık.", 12),
         ("Not", "prep", "text", False, "Açıklama.", 26)])])

build(f"{OUTDIR}/Acilis_finans_GDC_v1.xlsx", "Finans Açılış Dosyaları (GDC) — nasıl doldurulur",
      "Bu dosya finans açılışının hazırlık dosyasıdır: açık alacak ve borçlar fatura bazında (YOL-D52), çek/senet portföyü (YOL-D53), banka/kasa hesap tanımları, kasa/banka açılış bakiyeleri ve kredi anapara bakiyeleri. Cari kodu olarak Mikro cari kodu yazılır (cari açılış dosyasındaki sourceId/integrationCode). Dövizli faturalar kendi dövizinde yazılır; TL karşılığı ve kur farkı Mikro'da kalır (Sinan, 6 Aralık 2026; YOL-D3). Açılış bakiyelerini Finans önerir, Finans Müdürü (yoksa Genel Müdür) onaylar; hazırlayan onaylayamaz (ROL-D41, YOL-D51).",
      [("Acik_Alacak", "Müşteri açık kalemleri (Mikro 120). Faturaya bağlanmamış avans/fazla ödeme ayrı satırdır, 'kalemTuru' ile (YOL-D81; kolon adı ve değerleri P2-e diliminde kesinleşir).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("partyCode", "sys", "code", True, "Müşterinin Mikro cari kodu.", 14),
         ("kalemTuru", "prep", "enum:Fatura|Avans|FazlaOdeme", True, "Fatura satırı veya faturaya bağlanmamış avans/fazla ödeme (YOL-D81).", 11),
         ("documentNumber", "sys", "text", True, "Fatura/belge no.", 16),
         ("documentDate", "sys", "date", True, "Belge tarihi.", 11),
         ("dueOn", "sys", "date", False, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Faturanın kendi para birimi.", 8),
         ("originalAmount", "sys", "dec-positive", True, "Belge tutarı (kendi dövizinde).", 13),
         ("outstandingAmount", "sys", "dec-positive", True, "Açılış tarihindeki açık tutar (kendi dövizinde).", 13)]),
       ("Acik_Borc", "Tedarikçi açık kalemleri (Mikro 320); verilen avans ayrı satır (YOL-D81).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("partyCode", "sys", "code", True, "Tedarikçinin Mikro cari kodu.", 14),
         ("kalemTuru", "prep", "enum:Fatura|Avans|FazlaOdeme", True, "Fatura satırı veya faturaya bağlanmamış avans/fazla ödeme (YOL-D81).", 11),
         ("documentNumber", "sys", "text", True, "Fatura/belge no.", 16),
         ("documentDate", "sys", "date", True, "Belge tarihi.", 11),
         ("dueOn", "sys", "date", False, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("originalAmount", "sys", "dec-positive", True, "Belge tutarı.", 13),
         ("outstandingAmount", "sys", "dec-positive", True, "Açılış tarihindeki açık tutar.", 13)]),
       ("Cek_Senet", "Vadesi gelmemiş müşteri çek/senetleri ve verilen çek/senetler (YOL-D53).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("direction", "sys", "enum:Received|Given", True, "Received = müşteriden alınan, Given = tedarikçiye verilen.", 10),
         ("instrumentKind", "sys", "enum:Cheque|Note", True, "Cheque = çek, Note = senet.", 10),
         ("serialNumber", "sys", "text", True, "Çek/senet no.", 14),
         ("bankName", "sys", "text", False, "Banka adı (çekte).", 18),
         ("partyCode", "sys", "code", True, "İlgili carinin Mikro kodu.", 14),
         ("dueOn", "sys", "date", True, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("amount", "sys", "dec-positive", True, "Tutar.", 13),
         ("status", "sys", "enum:InPortfolio|AtBank|Endorsed", True, "InPortfolio = portföyde, AtBank = bankada (tahsil/teminat), Endorsed = ciro edildi.", 12)]),
       ("Banka_Kasa_Hesaplari", "Açılıştan önce sistemde tek tek tanımlanacak banka ve kasa hesaplarının listesi (Critical: Finans önerir, Finans Müdürü onaylar; Sinan, 6 Aralık 2026). Bakiye sekmesi bu hesap kodlarını kullanır.",
        [("hesapKodu", "prep", "code", True, "Önerilen kısa kod (ör. BNK-ZRT-TL-01, KASA-OSM-TL).", 16),
         ("tur", "prep", "enum:Cash|Bank", True, "Cash = kasa, Bank = banka.", 8),
         ("bankaAdi", "prep", "text", False, "Banka adı (bankada).", 18),
         ("sube", "prep", "text", False, "Şube adı/kodu.", 14),
         ("iban", "prep", "text", False, "IBAN (bankada; TR + 24 hane). Sistem biçim ve kontrol hanesini doğrular; bu dosya denetlemez.", 30),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("Not", "prep", "text", False, "Açıklama (ör. kredi kartı/POS bağlantısı).", 24)]),
       ("Kasa_Banka_Bakiye", "Açılış tarihindeki kasa ve banka bakiyeleri (pozitif).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("targetKind", "sys", "enum:Cash|Bank", True, "Cash/Bank.", 8),
         ("accountCode", "sys", "code", True, "Banka_Kasa_Hesaplari sekmesindeki hesap kodu.", 16),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("amount", "sys", "dec-positive", True, "Açılış tutarı (pozitif).", 13),
         ("asOfDate", "sys", "date", True, "Açılış (şirket iş günü) tarihi; provada kesim tarihi.", 11)]),
       ("Krediler", "Açılış tarihindeki banka kredisi anapara bakiyeleri; kredi hesabı önce tanımlanır (FNS-D129).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("creditAccountCode", "sys", "code", True, "Kredi hesabı kodu.", 16),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("principalOutstanding", "sys", "dec-positive", True, "Anapara bakiyesi.", 14),
         ("asOfDate", "sys", "date", True, "Açılış tarihi.", 11)])])
print("ok")
