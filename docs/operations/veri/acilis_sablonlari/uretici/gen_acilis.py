import json, sys
from openpyxl import Workbook
from openpyxl.comments import Comment
from common import *

OUTDIR, SEED = sys.argv[1], sys.argv[2]
seed = json.load(open(SEED, encoding="utf-8"))["OrganizationSeed"]
LOCS = [loc["Code"] for s in seed["SiteTemplates"] for loc in s["Locations"]]
CUR = ["TRY", "USD", "EUR", "GBP"]
N = 3000


def build(path, title, intro, sheets, upload_lines):
    """sheets: (name, description, cols[, extra]); extra(L, r, last) -> list of extra Kontrol checks."""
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
    for sheet in sheets:
        sname, sdesc, cols = sheet[:3]
        extra = sheet[3] if len(sheet) > 3 else None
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
            handled = getattr(extra, "handles", set()) if extra else set()
            for (n, kind, typ, req, hlp, w) in cols:
                c = f"{L[n]}{r}"
                if n in handled:
                    continue
                if req:
                    checks.append(f'IF({c}="","{n} zorunlu; ","")')
                if typ.startswith("dec"):
                    scale = 3 if "kg" in n.lower() or n == "quantityKg" else 2
                    pos = "positive" in typ
                    cond = f"{c}<=0" if pos else f"{c}<0"
                    checks.append(f'IF({c}="","",IF(OR(NOT(ISNUMBER({c})),{cond}),"{n}: {"sıfırdan büyük" if pos else "negatif olmayan"} sayı olmalı; ",IF(ROUND({c},{scale})<>{c},"{n}: en çok {scale} ondalık; ","")))')
                if typ == "rate":
                    checks.append(f'IF({c}="","",IF(OR(NOT(ISNUMBER({c})),{c}<=0),"{n}: sıfırdan büyük sayı olmalı; ",IF(ROUND({c},10)<>{c},"{n}: en çok 10 ondalık; ","")))')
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
            if "faturaKuru" in names:
                cu, fk, tl, oa = (f"{L[k]}{r}" for k in ("currencyCode", "faturaKuru", "tlKarsiligi", "outstandingAmount"))
                checks.append(f'IF(AND({cu}<>"",{cu}<>"TRY",OR({fk}="",{tl}="")),"Dövizli kalemde faturaKuru ve tlKarsiligi zorunlu; ","")')
                checks.append(f'IF(AND({cu}="TRY",OR({fk}<>"",{tl}<>"")),"TL kalemde faturaKuru ve tlKarsiligi boş olmalı; ","")')
                checks.append(f'IF(AND(ISNUMBER({fk}),ISNUMBER({tl}),ISNUMBER({oa}),ROUND({oa}*{fk},2)<>{tl}),"Uyarı: TL karşılığı kalan × kur ile tutmuyor (ERP kendi hesabını kullanır); ","")')
            if "drawer" in names:
                dw, di = f"{L['drawer']}{r}", f"{L['direction']}{r}"
                checks.append(f'IF(AND({di}="Received",{dw}=""),"Alınan çek/senette drawer (keşideci) zorunlu; ","")')
                checks.append(f'IF(LEN({dw})>200,"drawer: en çok 200 karakter; ","")')
            if extra:
                checks += extra(L, r, last)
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
    for sheet in sheets:
        sname, sdesc, cols = sheet[:3]
        lines.append(f"## {sname}")
        lines.append(sdesc)
        for (n, kind, typ, req, hlp, w) in cols:
            tag = " [HAZIRLIK — sistem kolonu değil]" if kind == "prep" else ""
            lines.append(f"• {n}{' (zorunlu)' if req else ''}: {hlp}{tag}")
        lines.append("")
    lines += ["## Yükleme biçimi"] + upload_lines + [
              "• Türkçe Excel'in 'Farklı kaydet → CSV' çıktısı ';' ayraçlı olur; sistem bu dosyayı reddeder. Dönüştürmede xlsx_to_csv.py aracını kullanın (docs/operations/veri/acilis_sablonlari/uretici/xlsx_to_csv.py): UTF-8, virgül ayraçlı, yalnız dolu satırlar, tarihler YYYY-MM-DD, ondalık ayıracı nokta.",
              "",
              "Kahverengi başlık = hazırlık kolonu (sistemin bugünkü yükleme biçiminde yok; CSV'ye yazılmaz, ERP'ye aktarımda kullanılır). Mavi başlık = sistem kolonu. Kırmızı = sistem reddeder veya kararlara aykırı, turuncu = uyarı. Kontrol sütunu her satırı denetler.",
              "Tarihler YYYY-AA-GG. Açılış tarihi şimdilik boş; her provada o provanın kesim tarihi yazılır (Sinan, 6 Aralık 2026; karar kaydı bekliyor)."]
    text_sheet(nsh, title, lines)
    wb._sheets = [nsh] + [wb[sh[0]] for sh in sheets] + [lw]
    wb.active = 1
    wb.save(path)


SID = ("sourceId", "sys", "text", True, "Kaynak kayıt kimliği (Mikro belge/hesap satır no; sayımda sayım fişi no/satır, ör. SF-012/34). sourceSystem ile birlikte tekil (DEC-MIG-001).", 16)

STOCK_COLUMNS = ["sourceSystem", "sourceId", "locationCode", "labelCode", "productLegacyCode", "heatNumber", "coilNumber",
                 "quantityKg", "baseQuantity", "ownerPartyCode"]  # InventoryOpeningBatchFormatV1.Columns


def sayim_extra(L, r, last):
    loc, kg = f"{L['locationCode']}{r}", f"{L['quantityKg']}{r}"
    code, card = f"{L['productLegacyCode']}{r}", f"{L['erpUrunKarti']}{r}"
    codes, cards = (f"${L[k]}$2:${L[k]}${last}" for k in ("productLegacyCode", "erpUrunKarti"))
    # KIM-D90: the system resolves a row's product by productLegacyCode only, and an old code is registered on one card.
    other_cards = f'COUNTIFS({codes},{code},{cards},"<>"&{card})-COUNTIFS({codes},{code},{cards},"")'
    return [
        f'IF({L["baseQuantity"]}{r}<>"","baseQuantity: v1 sistem kabul etmiyor, boş bırakın (base_unit_not_supported; bugün sistem reddeder); ","")',
        f'IF({L["ownerPartyCode"]}{r}<>"","ownerPartyCode: emanet/fason malzemeyi v1 sistem kabul etmiyor (owner_party_not_supported; bugün sistem reddeder); Dis_Depo_Emanet sekmesine yazın; ","")',
        f'IF(LEFT(UPPER({loc}),4)="EXT-","Dış depo lokasyonu (location_external; bugün sistem reddeder); Dis_Depo_Emanet sekmesine yazın; ","")',
        f'IF(OR({kg}="",NOT(ISNUMBER({kg})),{kg}<=0),"quantityKg zorunlu ve sıfırdan büyük (quantity_invalid; bugün sistem reddeder); ",IF(ROUND({kg},3)<>{kg},"quantityKg en çok 3 ondalık (quantity_invalid; bugün sistem reddeder); ",""))',
        f'IF(AND({code}<>"",{card}<>"",{other_cards}>0),"Bu Mikro kodu sekmede başka ERP kartıyla da geçiyor: bugün sistem ayıramaz, bir Mikro kodu tek karta bağlanır; ERP ürün kodu kolonu eklenince yüklenir (KIM-D90); ","")',
        f'IF(AND({L["labelCode"]}{r}<>"",COUNTIF(Dis_Depo_Emanet!$C$2:$C${last},{L["labelCode"]}{r})>0),"labelCode Dis_Depo_Emanet sekmesinde de var; ","")',
        f'IF(AND({L["teorikKg"]}{r}="E",{L["Not"]}{r}=""),"Uyarı: teorik kg — nottaki hesap yazılsın; ","")',
    ]


sayim_extra.handles = {"quantityKg"}


def dis_extra(L, r, last):
    t, loc = f"{L['kayitTuru']}{r}", f"{L['locationCode']}{r}"
    return [
        f'IF(AND({t}="DisDepo",LEFT(UPPER({loc}),4)<>"EXT-"),"Dış depo satırında lokasyon EXT- ile başlar; ","")',
        f'IF(AND({t}="DisDepo",{L["ekstreNo"]}{r}=""),"Dış depo satırında ekstre no zorunlu; ","")',
        f'IF(AND({t}="Emanet",{L["ownerPartyCode"]}{r}=""),"Emanet satırında sahip cari kodu zorunlu; ","")',
        f'IF(AND({t}="Emanet",LEFT(UPPER({loc}),4)="EXT-"),"Emanet satırında lokasyon kendi deponuz olmalı; ","")',
        f'IF(AND({L["labelCode"]}{r}<>"",COUNTIF(Sayim!$D$2:$D${last},{L["labelCode"]}{r})>0),"labelCode Sayim sekmesinde de var; ","")',
        f'IF(AND({L["teorikKg"]}{r}="E",{L["Not"]}{r}=""),"Uyarı: teorik kg — nottaki hesap yazılsın; ","")',
    ]


build(f"{OUTDIR}/Acilis_stok_sayim_maliyet_GDC_v1.xlsx", "Açılış Stok Sayımı ve Maliyeti (GDC) — nasıl doldurulur",
      "Bu dosya açılış stok sayımının ve açılış maliyetinin hazırlık dosyasıdır. Sayım etiket bazındadır: her rulo, sac paketi, profil/boru desteği ayrı satırdır (Sinan, 6 Aralık 2026; karar kaydı bekliyor). Kaydı Operasyon Müdürü yapar, Genel Müdür onaylar; maliyet dosyasını Muhasebe hazırlar, Muhasebe Müdürü veya Genel Müdür onaylar; hazırlayan onaylayamaz (ROL-D32, ROL-D41, YOL-D51). Sayim sekmesi bugün stok açılış partisine CSV olarak yüklenir; yalnız bir Mikro kodunun tek bir ERP kartına karşılık geldiği satırlar için (aşağıda). Dış depo ve emanet stoğunu v1 sistem kabul etmez; bu satırlar Dis_Depo_Emanet sekmesinde tutulur ve açılış alanları sisteme eklenince yüklenir.",
      [("Sayim", "Kendi lokasyonlarınızdaki, kendi stoğunuzun etiket bazında sayımı. Etiketi olmayan stoğa sayım ekibi geçici etiket kodu verir (SAY-0001 …); açılıştan sonra bu koda ERP etiketi basılır. Mavi kolonlar sistemin stok açılış CSV'sinin 10 kolonudur, sıra birebir aynıdır (InventoryOpeningBatchFormatV1). Bugün sistem şunları reddeder ve Kontrol kırmızı gösterir: dolu baseQuantity (base_unit_not_supported), dolu ownerPartyCode (owner_party_not_supported), EXT- dış depo lokasyonu (location_external), boş veya sıfır quantityKg (quantity_invalid). Sistem ürünü yalnız productLegacyCode ile bulur ve bir eski kod tek karta kayıtlıdır; aynı Mikro kodu sekmede farklı ERP kartlarıyla geçiyorsa (KIM-D90) bu satırlar kırmızıdır: bugün sistem ayıramaz, ERP ürün kodu kolonu açılış biçimine eklenince yüklenir.",
        [("sourceSystem", "sys", "enum:MIKRO|SAYIM", True, "Mikro'dan gelen satır MIKRO; fiziksel sayım satırı SAYIM (Sinan, 6 Aralık 2026; karar kaydı bekliyor).", 11), SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu (S-1b listesi: OSM-H0…H7, GAZ-DEP). EXT- dış depolar bu sekmeye yazılmaz.", 12),
         ("labelCode", "sys max64", "code", True, "Etiket kodu; benzersiz. Etiketsizde SAY-0001 gibi geçici kod.", 14),
         ("erpUrunKarti", "prep", "text", True, "ERP ürün kartı: S-2 listesindeki önerilen ad (kartlar açılınca ERP kodu yazılır). Her etiket ERP kartıyla yazılır (KIM-D90).", 34),
         ("productLegacyCode", "sys max64", "code", True, "Mikro stok kodu (sözleşmede zorunlu). Sistem ürünü bu kodla bulur: ürün kartına kayıtlı eski kod olmalıdır (ürün içe aktarımında karta yazılan kod; bir eski kod tek karta kayıtlıdır). Bir Mikro kodu birden çok karta düşüyorsa satır bugün yüklenmez (KIM-D90). Maliyet eşlemesi ve Mikro ile toplam kg mutabakatı da bu kodla yapılır.", 16),
         ("heatNumber", "sys max64", "code", False, "Döküm no.", 12),
         ("coilNumber", "sys max64", "code", False, "Bobin/rulo no.", 12),
         ("quantityKg", "sys", "dec-positive", True, "Kg (tartım veya teorik), sıfırdan büyük, en çok 3 ondalık. Sistem kg'siz satırı reddeder.", 11),
         ("baseQuantity", "sys", "text", False, "Sistem kolonu; v1'de BOŞ kalır (dolu satırı sistem reddeder). Adet hazırlık kolonundadır.", 10),
         ("adet", "prep", "int", False, "Adet (uzun ürün, boru/profil, kesilmiş sac, hasır; KIM-D66). Tam sayı. Yalnız hazırlık; CSV'ye yazılmaz.", 8),
         ("teorikKg", "prep", "enum:E|H", False, "Kg tartılmadıysa E (teorik kg); Not'a hesap yazılır.", 8),
         ("ownerPartyCode", "sys", "code", False, "Sistem kolonu; v1'de BOŞ kalır (dolu satırı sistem reddeder). Emanet malzeme Dis_Depo_Emanet sekmesine yazılır.", 14),
         ("Not", "prep", "text", False, "Açıklama (ör. teorik kg hesabı).", 26)], sayim_extra),
       ("Dis_Depo_Emanet", "HAZIRLIK SEKMESİ — CSV'ye dönüştürülmez, bugün yüklenmez. Dış depo stoğu (dış deponun açılış tarihli yazılı ekstresiyle, kendi EXT- lokasyon koduyla) ve emanet/fason malzeme (sahip cari koduyla; stok değerine girmez) burada tutulur. Sistem v1 bunları reddettiği için (location_external, owner_party_not_supported) açılış alanları eklenince yüklenir (Sinan, 6 Aralık 2026; karar kaydı bekliyor).",
        [("kayitTuru", "prep", "enum:DisDepo|Emanet", True, "DisDepo = dış depodaki kendi stoğumuz; Emanet = müşteri/tedarikçi malı (fason dahil).", 10),
         ("locationCode", "prep", "loc", True, "Dış depoda EXT- lokasyon kodu; emanette malın durduğu kendi lokasyonumuz.", 12),
         ("labelCode", "prep", "code", True, "Etiket kodu (Sayim sekmesiyle birlikte benzersiz).", 14),
         ("erpUrunKarti", "prep", "text", True, "ERP ürün kartı (S-2 önerilen adı).", 34),
         ("productLegacyCode", "prep", "code", True, "Mikro stok kodu.", 16),
         ("heatNumber", "prep", "code", False, "Döküm no.", 12),
         ("coilNumber", "prep", "code", False, "Bobin/rulo no.", 12),
         ("quantityKg", "prep", "dec-positive", True, "Kg, sıfırdan büyük, en çok 3 ondalık.", 11),
         ("adet", "prep", "int", False, "Adet (tam sayı).", 8),
         ("teorikKg", "prep", "enum:E|H", False, "Kg tartılmadıysa E; Not'a hesap yazılır.", 8),
         ("ownerPartyCode", "prep", "code", False, "Emanette sahibin Mikro cari kodu (zorunlu); dış depoda boş.", 14),
         ("ekstreNo", "prep", "text", False, "Dış depo ekstresinin no/tarihi (dış depoda zorunlu).", 14),
         ("Not", "prep", "text", False, "Açıklama.", 26)], dis_extra),
       ("Maliyet", "Açılış maliyeti Mikro kodu bazında: o Mikro kodunun açılış tarihindeki Mikro ortalama maliyeti (envanter değeri ÷ kg). Mikro depo bazında tutmuyorsa aynı değer her lokasyon satırına yazılır; o koda düşen her ERP kartına aynen uygulanır (KIM-D100, YOL-D80). Giren ≠ onaylayan (SAT-D304). Bugün dosyayla yüklenmez: açılış maliyeti sistemde tek tek, onaylı girilir (toplu yol P2-b).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu.", 12),
         ("productLegacyCode", "sys max64", "code", True, "Mikro stok kodu.", 16),
         ("unitCostPerKg", "sys", "dec-positive", True, "Kg başına maliyet, TL (şirket para birimi), en çok 2 ondalık.", 12),
         ("Not", "prep", "text", False, "Açıklama.", 26)])],
      ["• Bugün yüklenen: yalnız Sayim sekmesi ve yalnız 1 Mikro kodu = 1 ERP kartı olan satırlar. productLegacyCode, ürün kartına kayıtlı eski kod olmalıdır. Birden çok karta düşen Mikro kodlarının satırları (KIM-D90) açılış biçimine ERP ürün kodu kolonu eklenince yüklenir; Kontrol bu satırları kırmızı gösterir.",
       "• Sayim dönüştürme: sistem stok açılış partisinde yalnız CSV okur (UTF-8, virgül ayraçlı; ekran yalnız .csv kabul eder): python3 xlsx_to_csv.py <dosya.xlsx> Sayim <sayim.csv> --hazirlik-haric. Araç başlığın sözleşmedeki 10 kolonla sırası dahil birebir aynı olduğunu doğrular; değilse durur (exit 1). Kahverengi hazırlık kolonları ve Kontrol yazılmaz.",
       "• Bugün yüklenmeyen: Dis_Depo_Emanet (v1 sistem dış depo ve emanet kabul etmez; alanlar eklenince yüklenir) ve Maliyet (açılış maliyeti sistemde tek tek, onaylı girilir; toplu yol P2-b)."])

build(f"{OUTDIR}/Acilis_finans_GDC_v1.xlsx", "Finans Açılış Dosyaları (GDC) — nasıl doldurulur",
      "Bu dosya finans açılışının hazırlık dosyasıdır: açık alacak ve borçlar fatura bazında (YOL-D52), çek/senet portföyü (YOL-D53), banka/kasa hesap tanımları, kasa/banka açılış bakiyeleri ve kredi anapara bakiyeleri. Cari kodu olarak Mikro cari kodu yazılır (cari açılış dosyasındaki sourceId/integrationCode). Dövizli kalemler kendi dövizinde yazılır; açık alacak/borçta her dövizli kalemin fatura kuru ve TL karşılığı da yazılır: TL karşılığını ERP kalan açık tutar × fatura kuru olarak hesaplar, dosyadaki değer yalnız karşılaştırma içindir, tutmazsa uyarı çıkar (YOL-D103, YOL-D105); yuvarlama kalem bazında kuruşa, yarım yukarı (FNS-D164). TL kalemde iki kolon boş kalır. Açılış bakiyelerini Finans önerir, Finans Müdürü (yoksa Genel Müdür) onaylar; hazırlayan onaylayamaz (ROL-D41, YOL-D51).",
      [("Acik_Alacak", "Müşteri açık kalemleri (Mikro 120). Faturaya bağlanmamış avans/fazla ödeme ayrı satırdır, 'kalemTuru' ile (YOL-D81).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("partyCode", "sys", "code", True, "Müşterinin Mikro cari kodu.", 14),
         ("kalemTuru", "sys", "enum:Fatura|Avans|FazlaOdeme", True, "Fatura satırı veya faturaya bağlanmamış avans/fazla ödeme (YOL-D81).", 11),
         ("documentNumber", "sys", "text", True, "Fatura/belge no.", 16),
         ("documentDate", "sys", "date", True, "Belge tarihi.", 11),
         ("dueOn", "sys", "date", False, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Faturanın kendi para birimi.", 8),
         ("originalAmount", "sys", "dec-positive", True, "Belge tutarı (kendi dövizinde).", 13),
         ("outstandingAmount", "sys", "dec-positive", True, "Açılış tarihindeki açık tutar (kendi dövizinde).", 13),
         ("faturaKuru", "sys", "rate", False, "Dövizli kalemde zorunlu: faturanın kuru (1 döviz = ? TL), en çok 10 ondalık, nokta ayıraç. TL kalemde boş (YOL-D103).", 11),
         ("tlKarsiligi", "sys", "dec-positive", False, "Dövizli kalemde zorunlu: kalan açık tutarın fatura kuruyla TL karşılığı (Mikro değeri). ERP kendisi hesaplar, bu değer yalnız karşılaştırma; tutmazsa uyarı (YOL-D105, FNS-D164). TL kalemde boş.", 13)]),
       ("Acik_Borc", "Tedarikçi açık kalemleri (Mikro 320); verilen avans ayrı satır (YOL-D81).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("partyCode", "sys", "code", True, "Tedarikçinin Mikro cari kodu.", 14),
         ("kalemTuru", "sys", "enum:Fatura|Avans|FazlaOdeme", True, "Fatura satırı veya faturaya bağlanmamış avans/fazla ödeme (YOL-D81).", 11),
         ("documentNumber", "sys", "text", True, "Fatura/belge no.", 16),
         ("documentDate", "sys", "date", True, "Belge tarihi.", 11),
         ("dueOn", "sys", "date", False, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("originalAmount", "sys", "dec-positive", True, "Belge tutarı.", 13),
         ("outstandingAmount", "sys", "dec-positive", True, "Açılış tarihindeki açık tutar.", 13),
         ("faturaKuru", "sys", "rate", False, "Dövizli kalemde zorunlu: faturanın kuru (1 döviz = ? TL), en çok 10 ondalık, nokta ayıraç. TL kalemde boş (YOL-D103).", 11),
         ("tlKarsiligi", "sys", "dec-positive", False, "Dövizli kalemde zorunlu: kalan açık tutarın fatura kuruyla TL karşılığı (Mikro değeri). ERP kendisi hesaplar, bu değer yalnız karşılaştırma; tutmazsa uyarı (YOL-D105, FNS-D164). TL kalemde boş.", 13)]),
       ("Cek_Senet", "Vadesi gelmemiş müşteri çek/senetleri ve verilen çek/senetler (YOL-D53).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("direction", "sys", "enum:Received|Given", True, "Received = müşteriden alınan, Given = tedarikçiye verilen.", 10),
         ("instrumentKind", "sys", "enum:Cheque|Note", True, "Cheque = çek, Note = senet.", 10),
         ("serialNumber", "sys", "text", True, "Çek/senet no.", 14),
         ("bankName", "sys", "text", False, "Banka adı (çekte).", 18),
         ("drawer", "sys", "text", False, "Keşideci: çeki/senedi düzenleyen kişi/firma unvanı (müşteri çekinde müşteriden farklı olabilir), en çok 200 karakter. Alınan (Received) çek/senette zorunlu; sistem serialNumber + drawer + bankName ile tekilliği denetler.", 24),
         ("partyCode", "sys", "code", True, "İlgili carinin Mikro kodu.", 14),
         ("dueOn", "sys", "date", True, "Vade tarihi.", 11),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("amount", "sys", "dec-positive", True, "Tutar.", 13),
         ("status", "sys", "enum:InPortfolio|AtBank|Endorsed", True, "InPortfolio = portföyde, AtBank = bankada (tahsil/teminat), Endorsed = ciro edildi.", 12)]),
       ("Banka_Kasa_Hesaplari", "Açılıştan önce sistemde tek tek tanımlanacak banka ve kasa hesaplarının listesi (Critical: Finans önerir, Finans Müdürü onaylar; Sinan, 6 Aralık 2026; karar kaydı bekliyor). Bakiye sekmesi bu hesap kodlarını kullanır.",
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
         ("asOfDate", "sys", "date", True, "Açılış tarihi.", 11)])],
      ["• Bugün yüklenen: Acik_Alacak ve Acik_Borc sekmeleri, açık kalem açılış partisine CSV olarak (python3 xlsx_to_csv.py <dosya.xlsx> Acik_Alacak <alacak.csv> --hazirlik-haric; Acik_Borc için aynı). Araç başlığı sözleşmedeki 12 kolonla birebir doğrular. Cek_Senet sekmesi çek/senet açılış dosya türü gelince yüklenir (P2-f). Banka/kasa hesabı, bakiye ve kredi tek tek, onaylı girilir. Cari açılış bakiyesi tek tutar olarak girilmez.",
       "• Dosya türleri gelince sistem sekmeleri ayrı CSV'ye dönüştürülür: python3 xlsx_to_csv.py <dosya.xlsx> <sekme> <cikti.csv> --hazirlik-haric. Banka_Kasa_Hesaplari sekmesi CSV'ye çevrilmez: hesaplar sistemde tek tek tanımlanır (bu sekmede tek sistem kolonu currencyCode'dur)."])

print("ok")
