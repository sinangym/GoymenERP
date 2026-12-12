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

STOCK_COLUMNS = ["sourceSystem", "sourceId", "locationCode", "labelCode", "productCode", "mikroStockCode", "heatNumber",
                 "coilNumber", "quantityKg", "pieceCount", "weightBasis", "ownerPartyCode", "note"]  # InventoryOpeningBatchFormatV1.Columns (v2)


def sayim_extra(L, r, last):
    loc, pc = f"{L['locationCode']}{r}", f"{L['pieceCount']}{r}"
    wb, note = f"{L['weightBasis']}{r}", f"{L['note']}{r}"
    return [
        f'IF(LEFT(UPPER({loc}),4)="EXT-","Dış depo lokasyonu bu sekmeye yazılmaz (location_external; sistem reddeder); Dis_Depo sekmesine yazın; ","")',
        f'IF(AND(ISNUMBER({pc}),{pc}=0),"pieceCount sıfır olamaz: boş bırakın ya da adedi yazın; ","")',
        f'IF(AND({wb}="Theoretical",{note}=""),"weightBasis Theoretical ise note zorunlu (teorik kg hesabı; sistem reddeder); ","")',
        f'IF(AND({wb}<>"",NOT(OR(EXACT({wb},"Weighed"),EXACT({wb},"Theoretical")))),"weightBasis büyük/küçük harfiyle tam Weighed ya da Theoretical yazılır (sistem harf duyarlı); ","")',
        f'IF(LEN({note})>500,"note: en çok 500 karakter; ","")',
        f'IF(OR(ISNUMBER(FIND(CHAR(10),{note})),ISNUMBER(FIND(CHAR(13),{note}))),"note: satır sonu içeremez (tek satır yazın); ","")',
        f'IF(AND({L["labelCode"]}{r}<>"",COUNTIF(Dis_Depo!$B$2:$B${last},{L["labelCode"]}{r})>0),"labelCode Dis_Depo sekmesinde de var; ","")',
    ]


def dis_extra(L, r, last):
    loc, pc = f"{L['locationCode']}{r}", f"{L['pieceCount']}{r}"
    wb, note = f"{L['weightBasis']}{r}", f"{L['note']}{r}"
    return [
        f'IF(AND({loc}<>"",LEFT(UPPER({loc}),4)<>"EXT-"),"Dış depo satırında lokasyon EXT- ile başlar; kendi lokasyonunuzdaki stok Sayim sekmesine yazılır; ","")',
        f'IF(AND(ISNUMBER({pc}),{pc}=0),"pieceCount sıfır olamaz: boş bırakın ya da adedi yazın; ","")',
        f'IF(AND({wb}="Theoretical",{note}=""),"weightBasis Theoretical ise note zorunlu; ","")',
        f'IF(AND({wb}<>"",NOT(OR(EXACT({wb},"Weighed"),EXACT({wb},"Theoretical")))),"weightBasis büyük/küçük harfiyle tam Weighed ya da Theoretical yazılır; ","")',
        f'IF(LEN({note})>500,"note: en çok 500 karakter; ","")',
        f'IF(OR(ISNUMBER(FIND(CHAR(10),{note})),ISNUMBER(FIND(CHAR(13),{note}))),"note: satır sonu içeremez (tek satır yazın); ","")',
        f'IF(AND({L["labelCode"]}{r}<>"",COUNTIF(Sayim!$D$2:$D${last},{L["labelCode"]}{r})>0),"labelCode Sayim sekmesinde de var; ","")',
    ]



def ar_extra(L, r, last):
    """KarsiliksizEvrak (P2-e3, YOL-D115): due date required; warn when Cek_Senet holds no matching bounced/protested item."""
    k, due, doc = f"{L['kalemTuru']}{r}", f"{L['dueOn']}{r}", f"{L['documentNumber']}{r}"
    pc, cu, oa = f"{L['partyCode']}{r}", f"{L['currencyCode']}{r}", f"{L['originalAmount']}{r}"
    # Cek_Senet columns (template v2 order): C direction, E status, F serialNumber, J partyCode, N currencyCode, O amount.
    base = (f'Cek_Senet!$J$2:$J${last},""&{pc},Cek_Senet!$F$2:$F${last},""&{doc},Cek_Senet!$C$2:$C${last},"Received"')
    found = f'(COUNTIFS({base},Cek_Senet!$E$2:$E${last},"Bounced")+COUNTIFS({base},Cek_Senet!$E$2:$E${last},"Protested"))'
    same = (f'(COUNTIFS({base},Cek_Senet!$E$2:$E${last},"Bounced",Cek_Senet!$N$2:$N${last},""&{cu},Cek_Senet!$O$2:$O${last},{oa})'
            f'+COUNTIFS({base},Cek_Senet!$E$2:$E${last},"Protested",Cek_Senet!$N$2:$N${last},""&{cu},Cek_Senet!$O$2:$O${last},{oa}))')
    is_k = f'{k}="KarsiliksizEvrak"'
    os_ = f"{L['outstandingAmount']}{r}"
    return [
        f'IF(AND({is_k},{due}=""),"KarsiliksizEvrak satırında dueOn (karşılıksız/protesto günü) zorunlu; ","")',
        f'IF(AND({is_k},{doc}<>"",{found}=0),"Uyarı: Cek_Senet sekmesinde bu cari ve seri no ile karşılıksız/protestolu alınan evrak yok; sistem satırı yükler, evrak bağlanmaz ve mutabakatta listelenir; ","")',
        f'IF(AND({is_k},{doc}<>"",{found}>=1,ISNUMBER({oa}),{same}=0),"Uyarı: Cek_Senet sekmesindeki evrakla para birimi veya tutar (originalAmount) tutmuyor; evrak bağlanmaz ve mutabakatta listelenir; ","")',
        f'IF(AND({is_k},{same}>1),"Uyarı: Cek_Senet sekmesinde bu cari, seri no, para birimi ve tutarla birden çok evrak var; evrak bağlanmaz ve mutabakatta listelenir; ","")',
        f'IF(AND({is_k},ISNUMBER({oa}),ISNUMBER({os_}),{os_}<{oa}),"Uyarı: kısmen ödenmiş evrak; ilk tutarla (originalAmount) bağlama karara bağlandı ama sistemde henüz yok (ayrı dilim). O gelene kadar sistem açık tutarı karşılaştırır, evrak bağlanmaz, tam riskte kalır ve mutabakatta listelenir; ","")',
    ]


def cek_extra(L, r, last):
    v = {k: f"{L[k]}{r}" for k in ("direction", "instrumentKind", "status", "serialNumber", "drawer", "bankName", "branchName",
                                    "partyCode", "issuedOrReceivedOn", "asOfDate", "dueOn", "currencyCode", "amount", "kur",
                                    "tlKarsiligi", "collectionBankAccountCode", "endorseePartyCode", "ownBankAccountCode")}
    rcv, gvn = f'{v["direction"]}="Received"', f'{v["direction"]}="Given"'
    st, kd = v["status"], v["instrumentKind"]
    col = lambda k: f'${L[k]}$2:${L[k]}${last}'
    checks = [
        f'IF(AND({gvn},{st}<>"",{st}<>"Issued"),"Verilen evrakın durumu yalnız Issued olur; ","")',
        f'IF(AND({rcv},{st}="Issued"),"Alınan evrakta Issued olmaz; ","")',
        f'IF(AND({st}="Bounced",{kd}<>"Cheque"),"Bounced yalnız çekte (senette Protested); ","")',
        f'IF(AND({st}="Protested",{kd}<>"Note"),"Protested yalnız senette (çekte Bounced); ","")',
        f'IF(AND({rcv},{kd}="Cheque",{v["bankName"]}=""),"Alınan çekte bankName zorunlu; ","")',
        f'IF(AND({rcv},{st}="AtBank",{v["collectionBankAccountCode"]}=""),"AtBank çekte collectionBankAccountCode zorunlu; ","")',
        f'IF(AND({st}<>"AtBank",{v["collectionBankAccountCode"]}<>""),"collectionBankAccountCode yalnız AtBank satırında yazılır; ","")',
        f'IF(AND({rcv},{st}="Endorsed",{v["endorseePartyCode"]}=""),"Endorsed evrakta endorseePartyCode zorunlu; ","")',
        f'IF(AND({st}<>"Endorsed",{v["endorseePartyCode"]}<>""),"endorseePartyCode yalnız Endorsed satırında yazılır; ","")',
        f'IF(AND({rcv},{v["endorseePartyCode"]}<>"",{v["endorseePartyCode"]}={v["partyCode"]}),"Ciro edilen tedarikçi müşteriyle aynı cari olamaz; ","")',
        f'IF(AND({rcv},{v["ownBankAccountCode"]}<>""),"Alınan evrakta ownBankAccountCode boş olmalı; ","")',
        f'IF(AND({gvn},{v["ownBankAccountCode"]}=""),"Verilen evrakta ownBankAccountCode zorunlu; ","")',
        f'IF(AND({gvn},OR({v["drawer"]}<>"",{v["bankName"]}<>"",{v["branchName"]}<>"")),"Verilen evrakta drawer, bankName ve branchName boş olmalı; ","")',
        f'IF(AND(ISNUMBER({v["issuedOrReceivedOn"]}),ISNUMBER({v["asOfDate"]}),{v["issuedOrReceivedOn"]}>{v["asOfDate"]}),"issuedOrReceivedOn açılış tarihinden sonra olamaz; ","")',
        f'IF(AND(ISNUMBER({v["dueOn"]}),ISNUMBER({v["asOfDate"]}),{v["dueOn"]}<{v["asOfDate"]}),"Uyarı: vade açılış tarihinden önce; ","")',
        f'IF(AND(ISNUMBER({v["asOfDate"]}),COUNTIF({col("asOfDate")},"<>"&{v["asOfDate"]})-COUNTBLANK({col("asOfDate")})>0),"asOfDate dosyadaki bütün satırlarda aynı olmalı; ","")',
        f'IF(AND({v["currencyCode"]}<>"",{v["currencyCode"]}<>"TRY",OR({v["kur"]}="",{v["tlKarsiligi"]}="")),"Dövizli evrakta kur ve tlKarsiligi zorunlu; ","")',
        f'IF(AND({v["currencyCode"]}="TRY",OR({v["kur"]}<>"",{v["tlKarsiligi"]}<>"")),"TL evrakta kur ve tlKarsiligi boş olmalı; ","")',
        f'IF(AND(ISNUMBER({v["kur"]}),ISNUMBER({v["tlKarsiligi"]}),ISNUMBER({v["amount"]}),ROUND({v["amount"]}*{v["kur"]},2)<>{v["tlKarsiligi"]}),"Uyarı: TL karşılığı tutar × kur ile tutmuyor (ERP kendi hesabını kullanır); ","")',
        f'IF(LEN({v["serialNumber"]})>64,"serialNumber: en çok 64 karakter; ","")',
        f'IF(OR(LEN({v["bankName"]})>200,LEN({v["branchName"]})>200,LEN({v["collectionBankAccountCode"]})>200,LEN({v["ownBankAccountCode"]})>200),"Banka/şube/hesap adı en çok 200 karakter; ","")',
        f'IF(OR(LEN({v["partyCode"]})>128,LEN({v["endorseePartyCode"]})>128),"Cari kodu en çok 128 karakter; ","")',
        f'IF(OR(ISNUMBER(FIND(CHAR(9),{v["serialNumber"]}&{v["drawer"]}&{v["bankName"]}&{v["branchName"]}&{v["partyCode"]}&{v["collectionBankAccountCode"]}&{v["endorseePartyCode"]}&{v["ownBankAccountCode"]})),ISNUMBER(FIND(CHAR(10),{v["serialNumber"]}&{v["drawer"]}&{v["bankName"]}&{v["branchName"]}&{v["partyCode"]}&{v["collectionBankAccountCode"]}&{v["endorseePartyCode"]}&{v["ownBankAccountCode"]})),ISNUMBER(FIND(CHAR(13),{v["serialNumber"]}&{v["drawer"]}&{v["bankName"]}&{v["branchName"]}&{v["partyCode"]}&{v["collectionBankAccountCode"]}&{v["endorseePartyCode"]}&{v["ownBankAccountCode"]}))),"Metin alanları sekme veya satır sonu içeremez; ","")',
        f'IF(AND({rcv},{v["serialNumber"]}<>"",COUNTIFS({col("direction")},"Received",{col("instrumentKind")},{kd},{col("serialNumber")},{v["serialNumber"]},{col("drawer")},""&{v["drawer"]},{col("bankName")},""&{v["bankName"]})>1),"Aynı alınan evrak (tür + no + keşideci + banka) dosyada tekrar ediyor; ","")',
        f'IF(AND({gvn},{v["serialNumber"]}<>"",COUNTIFS({col("direction")},"Given",{col("instrumentKind")},{kd},{col("serialNumber")},{v["serialNumber"]},{col("ownBankAccountCode")},""&{v["ownBankAccountCode"]})>1),"Aynı verilen evrak (tür + no + banka hesabı) dosyada tekrar ediyor; ","")',
    ]
    return checks

build(f"{OUTDIR}/Acilis_stok_sayim_maliyet_GDC_v1.xlsx", "Açılış Stok Sayımı ve Maliyeti (GDC) — nasıl doldurulur",
      "Bu dosya açılış stok sayımının ve açılış maliyetinin hazırlık dosyasıdır. Sayım etiket bazındadır: her rulo, sac paketi, profil/boru desteği ayrı satırdır (YOL-D82). Kaydı Operasyon Müdürü yapar, Genel Müdür onaylar; maliyet dosyasını Muhasebe hazırlar, Muhasebe Müdürü veya Genel Müdür onaylar; hazırlayan onaylayamaz (ROL-D32, ROL-D41, YOL-D51). Sayim sekmesi stok açılış partisine CSV olarak yüklenir (stok açılış biçimi v2, 13 kolon). Dış depo stoğunu sistem henüz kabul etmez; bu satırlar Dis_Depo sekmesinde tutulur ve dış depo açılışı eklenince yüklenir.",
      [("Sayim", "Kendi lokasyonlarınızdaki stoğun etiket bazında sayımı; emanet/fason (şirkete ait olmayan) stok da burada, sahip cari koduyla ayrı satır olarak yazılır. Etiketi olmayan stoğa sayım ekibi geçici etiket kodu verir (SAY-0001 …); açılıştan sonra bu koda ERP etiketi basılır. Mavi kolonlar stok açılış CSV'sinin 13 kolonudur, sıra birebir aynıdır. Sistem şunları reddeder ve Kontrol kırmızı gösterir: EXT- dış depo lokasyonu (location_external), boş veya sıfır quantityKg, sıfır adet, Theoretical satırda boş note. ERP'de bulunmayan productCode, belirsiz, pasif ya da müşteri/tedarikçi rolü olmayan sahip cari (owner_party_ambiguous, owner_party_inactive, owner_party_role_missing) yüklemede reddedilir; Kontrol bunları göremez.",
        [("sourceSystem", "sys", "enum:MIKRO|SAYIM", True, "Mikro'dan gelen satır MIKRO; fiziksel sayım satırı SAYIM (YOL-D82).", 11), SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu (S-1b listesi: OSM-H0…H7, GAZ-DEP). EXT- dış depolar bu sekmeye yazılmaz. Emanet stokta malın durduğu kendi lokasyonumuz.", 12),
         ("labelCode", "sys max64", "code", True, "Etiket kodu; benzersiz. Etiketsizde SAY-0001 gibi geçici kod (YOL-D82).", 14),
         ("productCode", "sys max64", "code", True, "ERP ürün kodu (kart ERP'de açıldıktan sonraki kod). Her etiket ERP kartıyla yazılır (KIM-D90); aynı Mikro kodu farklı ERP kartlarına düşebilir.", 16),
         ("mikroStockCode", "sys max64", "code", True, "Mikro stok kodu. Karta çözülmez; Maliyet sekmesi ve Mikro ile lokasyon bazında kg/etiket/adet mutabakatı bu kodla yapılır (KIM-D100, YOL-D80). Etiketsiz stok da bir Mikro koduna bağlanır.", 16),
         ("heatNumber", "sys max64", "code", False, "Döküm no.", 12),
         ("coilNumber", "sys max64", "code", False, "Bobin/rulo no.", 12),
         ("quantityKg", "sys", "dec-positive", True, "Kg (tartım veya teorik), sıfırdan büyük, en çok 3 ondalık.", 11),
         ("pieceCount", "sys", "int", False, "Adet: uzun ürün, boru/profil, kesilmiş sac, hasır (KIM-D128). Boş ya da sıfırdan büyük tam sayı.", 9),
         ("weightBasis", "sys", "enum:Weighed|Theoretical", True, "Weighed = tartıldı; Theoretical = tartılmadı, kg teoriktir ve note'a hesap yazılır (YOL-D82).", 12),
         ("ownerPartyCode", "sys max64", "code", False, "Emanet/fason/konsinye stokta sahibin (müşteri ya da tedarikçi) Mikro cari kodu (cari açılış dosyasındaki kod); şirket malında boş. Sahip adına kaydedilir, stok değerine girmez (YOL-D82).", 14),
         ("note", "sys", "text", False, "Not, en çok 500 karakter. Theoretical satırda teorik kg hesabı zorunlu.", 30),
         ("erpUrunKarti", "prep", "text", False, "Hazırlık: S-2 listesindeki önerilen kart adı (ERP kodu belli olana kadar yardımcı). CSV'ye yazılmaz.", 30)], sayim_extra),
       ("Dis_Depo", "HAZIRLIK SEKMESİ — CSV'ye dönüştürülmez, bugün yüklenmez. Dış depodaki kendi stoğumuz: dış deponun açılış tarihli yazılı ekstresiyle, kendi EXT- lokasyon koduyla. Sistem dış depo lokasyonunu henüz reddediyor (location_external); dış depo açılışı eklenince bu sekme Sayim biçimine taşınır. Emanet/fason stok artık Sayim sekmesine yazılır.",
        [("kaynakNo", "prep", "text", True, "Kaynak kayıt no (ör. ekstre no/satır).", 16),
         ("labelCode", "prep", "code", True, "Etiket kodu (Sayim sekmesiyle birlikte benzersiz).", 14),
         ("locationCode", "prep", "code", True, "EXT- ile başlayan dış depo lokasyon kodu.", 14),
         ("productCode", "prep", "code", True, "ERP ürün kodu.", 16),
         ("mikroStockCode", "prep", "code", True, "Mikro stok kodu.", 16),
         ("heatNumber", "prep", "code", False, "Döküm no.", 12),
         ("coilNumber", "prep", "code", False, "Bobin/rulo no.", 12),
         ("quantityKg", "prep", "dec-positive", True, "Kg, sıfırdan büyük, en çok 3 ondalık.", 11),
         ("pieceCount", "prep", "int", False, "Adet (boş ya da sıfırdan büyük tam sayı).", 9),
         ("weightBasis", "prep", "enum:Weighed|Theoretical", True, "Weighed / Theoretical (Theoretical'da note zorunlu).", 12),
         ("ekstreNo", "prep", "text", True, "Dış depo ekstresinin no/tarihi.", 14),
         ("note", "prep", "text", False, "Not, en çok 500 karakter.", 30),
         ("erpUrunKarti", "prep", "text", False, "Hazırlık: S-2 önerilen kart adı.", 30)], dis_extra),
       ("Maliyet", "Açılış maliyeti Mikro kodu bazında: o Mikro kodunun açılış tarihindeki Mikro ortalama maliyeti (envanter değeri ÷ kg). Mikro depo bazında tutmuyorsa aynı değer her lokasyon satırına yazılır; o koda düşen her ERP kartına aynen uygulanır (KIM-D100, YOL-D80). Giren ≠ onaylayan (SAT-D304). Bugün dosyayla yüklenmez: açılış maliyeti sistemde tek tek, onaylı girilir (toplu yol P2-b).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("locationCode", "sys max64", "loc", True, "Lokasyon kodu.", 12),
         ("mikroStockCode", "sys max64", "code", True, "Mikro stok kodu (Sayim sekmesindeki mikroStockCode).", 16),
         ("unitCostPerKg", "sys", "dec-positive", True, "Kg başına maliyet, TL (şirket para birimi), en çok 2 ondalık.", 12),
         ("Not", "prep", "text", False, "Açıklama.", 26)])],
      ["• Bugün yüklenen: Sayim sekmesi (şirket malı ve emanet/fason satırları). productCode ERP'deki ürün kodudur; mikroStockCode mutabakat ve maliyet anahtarıdır.",
       "• Sayim dönüştürme: sistem stok açılış partisinde yalnız CSV okur (UTF-8, virgül ayraçlı; ekran yalnız .csv kabul eder): python3 xlsx_to_csv.py <dosya.xlsx> Sayim <sayim.csv> --hazirlik-haric. Araç başlığın sözleşmedeki 13 kolonla sırası dahil birebir aynı olduğunu doğrular; değilse durur (exit 1). Kahverengi hazırlık kolonları ve Kontrol yazılmaz.",
       "• Bugün yüklenmeyen: Dis_Depo (sistem dış depo lokasyonunu henüz kabul etmez; dış depo açılışı eklenince yüklenir) ve Maliyet (açılış maliyeti sistemde tek tek, onaylı girilir; toplu yol P2-b)."])

build(f"{OUTDIR}/Acilis_finans_GDC_v1.xlsx", "Finans Açılış Dosyaları (GDC) — nasıl doldurulur",
      "Bu dosya finans açılışının hazırlık dosyasıdır: açık alacak ve borçlar fatura bazında (YOL-D52), çek/senet portföyü (YOL-D53), banka/kasa hesap tanımları, kasa/banka açılış bakiyeleri ve kredi anapara bakiyeleri. Cari kodu olarak Mikro cari kodu yazılır (cari açılış dosyasındaki sourceId/integrationCode). Dövizli kalemler kendi dövizinde yazılır; açık alacak/borçta her dövizli kalemin fatura kuru ve TL karşılığı da yazılır: TL karşılığını ERP kalan açık tutar × fatura kuru olarak hesaplar, dosyadaki değer yalnız karşılaştırma içindir, tutmazsa uyarı çıkar (YOL-D103, YOL-D105); yuvarlama kalem bazında kuruşa, yarım yukarı (FNS-D164). TL kalemde iki kolon boş kalır. Açılış bakiyelerini Finans önerir, Finans Müdürü (yoksa Genel Müdür) onaylar; hazırlayan onaylayamaz (ROL-D41, YOL-D51).",
      [("Acik_Alacak", "Müşteri açık kalemleri (Mikro 120). Faturaya bağlanmamış avans/fazla ödeme ayrı satırdır, 'kalemTuru' ile (YOL-D81). Açılışta elde bulunan karşılıksız çekin / protestolu senedin alacağı 'KarsiliksizEvrak' kalem türüyle bu sekmeye yazılır: belge no = çek/senet seri no, vade = karşılıksız/protesto günü (zorunlu). Sistem satırı aynı carinin Cek_Senet sekmesindeki karşılıksız/protestolu evrakına (aynı seri no, para birimi ve tutar) bir kez bağlar. Canlı öncesi kısmen ödenmiş evrakta ilk tutarla (originalAmount) karşılaştırma karara bağlandı (SINAN-CEVAP 7657376509 md.1) ama sistemde henüz yoktur; o dilim gelene kadar sistem açık tutarı karşılaştırır ve kısmen ödenmiş evrak bağlanmaz (Kontrol bunu turuncu uyarıyla gösterir); tahsilat bu kaleme dağıtıldıkça evrakın riski de düşer. Eşleşmeyen satır yine yüklenir, turuncu uyarı verir ve açılış mutabakat raporunda listelenir (YOL-D115; SINAN-CEVAP 7654029844, 7655514554, 7657376509).",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("partyCode", "sys", "code", True, "Müşterinin Mikro cari kodu.", 14),
         ("kalemTuru", "sys", "enum:Fatura|Avans|FazlaOdeme|KarsiliksizEvrak", True, "Fatura satırı, faturaya bağlanmamış avans/fazla ödeme (YOL-D81) veya açılışta elde bulunan karşılıksız çekin/protestolu senedin alacağı (KarsiliksizEvrak, YOL-D115).", 11),
         ("documentNumber", "sys", "text", True, "Fatura/belge no. KarsiliksizEvrak satırında çek/senet seri no (Cek_Senet sekmesindeki serialNumber).", 16),
         ("documentDate", "sys", "date", True, "Belge tarihi.", 11),
         ("dueOn", "sys", "date", False, "Vade tarihi. KarsiliksizEvrak satırında zorunlu: çekin karşılıksız / senedin protesto olduğu gün.", 11),
         ("currencyCode", "sys", "cur", True, "Faturanın kendi para birimi.", 8),
         ("originalAmount", "sys", "dec-positive", True, "Belge tutarı (kendi dövizinde).", 13),
         ("outstandingAmount", "sys", "dec-positive", True, "Açılış tarihindeki açık tutar (kendi dövizinde).", 13),
         ("faturaKuru", "sys", "rate", False, "Dövizli kalemde zorunlu: faturanın kuru (1 döviz = ? TL), en çok 10 ondalık, nokta ayıraç. TL kalemde boş (YOL-D103).", 11),
         ("tlKarsiligi", "sys", "dec-positive", False, "Dövizli kalemde zorunlu: kalan açık tutarın fatura kuruyla TL karşılığı (Mikro değeri). ERP kendisi hesaplar, bu değer yalnız karşılaştırma; tutmazsa uyarı (YOL-D105, FNS-D164). TL kalemde boş.", 13)], ar_extra),
       ("Acik_Borc", "Tedarikçi açık kalemleri (Mikro 320); verilen avans ayrı satır (YOL-D81). KarsiliksizEvrak kalem türü bu sekmede yoktur; sistem reddeder (item_kind_not_in_template).",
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
       ("Cek_Senet", "Şablon v2 (P2-f2, 20 kolon, FinanceInstrumentOpeningBatchFormatV1): açılış tarihinde elde bulunan müşteri çek/senetleri (Received) ve tedarikçiye verilmiş, vadesi gelmemiş kendi çek/senetlerimiz (Given) (YOL-D53). Portföydeki ve bankadaki müşteri çeki/senedi açılış alacağını yazıp aynı anda kapatır; verilen çek/senet tedarikçinin açılış borcunu yazıp kapatır; cari bakiye Mikro ile aynı kalır (YOL-D107, YOL-D110). Ciro edilmiş (Endorsed) evrak yalnız takip ve evraklı risk içindir (YOL-D111). Karşılıksız (Bounced, yalnız çek) ve protestolu (Protested, yalnız senet) evrakın alacağı Acik_Alacak sekmesinde KarsiliksizEvrak kalem türüyle yazılır; evrak satırı ikinci kez yazmaz (YOL-D112, YOL-D115). Bu sekme Acik_Alacak'tan önce yüklenir. Aynı evrak (alınanda tür + no + keşideci + banka; verilende tür + no + banka hesabı) dosyada veya sistemde ikinci kez yüklenemez. Dosyadaki bütün satırların asOfDate'i aynıdır.",
        [("sourceSystem", "sys", "enum:MIKRO", True, "MIKRO.", 11), SID,
         ("direction", "sys", "enum:Received|Given", True, "Received = müşteriden alınan, Given = tedarikçiye verilen kendi çek/senedimiz.", 10),
         ("instrumentKind", "sys", "enum:Cheque|Note", True, "Cheque = çek, Note = senet.", 10),
         ("status", "sys", "enum:InPortfolio|AtBank|Endorsed|Bounced|Protested|Issued", True, "Alınanda: InPortfolio = portföyde, AtBank = tahsil için bankada, Endorsed = tedarikçiye ciro edildi, Bounced = karşılıksız (yalnız çek), Protested = protestolu (yalnız senet). Verilende yalnız Issued (verildi).", 12),
         ("serialNumber", "sys", "text", True, "Çek/senet no (en çok 64 karakter).", 14),
         ("drawer", "sys", "text", False, "Keşideci: çeki/senedi düzenleyen kişi/firma unvanı (müşteri çekinde müşteriden farklı olabilir), en çok 200 karakter. Alınanda zorunlu, verilende boş.", 24),
         ("bankName", "sys", "text", False, "Çekin muhatap bankası (alınan çekte zorunlu, alınan senette isteğe bağlı, verilende boş; en çok 200 karakter).", 18),
         ("branchName", "sys", "text", False, "Muhatap bankanın şubesi (alınanda isteğe bağlı, verilende boş; en çok 200 karakter). Çekin tahsile verildiği kendi banka hesabımız ayrıca collectionBankAccountCode kolonundadır (YOL-D118).", 16),
         ("partyCode", "sys", "code", True, "Alınanda müşteri, verilende tedarikçi: ERP cari kodu veya Mikro kodu (120 satış / 320 alış). Carinin o rolü olmalıdır.", 14),
         ("issuedOrReceivedOn", "sys", "date", True, "Alış (alınanda) veya veriliş (verilende) tarihi; asOfDate'ten sonra olamaz.", 11),
         ("asOfDate", "sys", "date", True, "Açılış tarihi (provada kesim tarihi). Dosyadaki bütün satırlarda aynıdır.", 11),
         ("dueOn", "sys", "date", True, "Vade tarihi. asOfDate'ten önceyse sistem uyarır, reddetmez.", 11),
         ("currencyCode", "sys", "cur", True, "Para birimi.", 8),
         ("amount", "sys", "dec-positive", True, "Tutar (pozitif; para birimindeki ondalık haneyi aşamaz, yuvarlanmaz).", 13),
         ("kur", "sys", "rate", False, "Dövizli evrakta zorunlu: evrakın Mikro'daki kuru (1 döviz = ? TL), en çok 10 ondalık. TL evrakta boş (YOL-D103).", 10),
         ("tlKarsiligi", "sys", "dec-positive", False, "Dövizli evrakta zorunlu: Mikro TL karşılığı; yalnız karşılaştırma, fark uyarıdır (YOL-D105). TL evrakta boş.", 13),
         ("collectionBankAccountCode", "sys", "text", False, "Yalnız AtBank'ta zorunlu: çekin tahsile verildiği kendi banka hesabımızın sistemdeki kısa kodu (YOL-D118, SINAN-CEVAP 7657376509; kod alanı sisteme eklenene kadar hesabın sistemdeki adı yazılır). Hesap onaylı, para hareketine açık ve aynı para biriminde olmalı. Başka durumda boş.", 20),
         ("endorseePartyCode", "sys", "code", False, "Yalnız Endorsed'ta zorunlu: çekin ciro edildiği tedarikçinin kodu (ERP veya Mikro 320). Müşteriyle aynı cari olamaz. Başka durumda boş.", 14),
         ("ownBankAccountCode", "sys", "text", False, "Yalnız verilende zorunlu: evrakın bağlı olduğu kendi banka hesabımızın sistemdeki kısa kodu (YOL-D118; kod alanı sisteme eklenene kadar hesabın sistemdeki adı yazılır). Alınanda boş.", 20)], cek_extra),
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
      ["• Bugün yüklenen: Acik_Alacak ve Acik_Borc sekmeleri, açık kalem açılış partisine CSV olarak (python3 xlsx_to_csv.py <dosya.xlsx> Acik_Alacak <alacak.csv> --hazirlik-haric; Acik_Borc için aynı). Araç başlığı sözleşmedeki 12 kolonla birebir doğrular. Cek_Senet sekmesi çek/senet açılış partisine CSV olarak yüklenir (şablon v2, 20 kolon: python3 xlsx_to_csv.py <dosya.xlsx> Cek_Senet <cek_senet.csv> --hazirlik-haric); Açılış bakiyeleri ekranında Finans önizler ve gönderir, başka bir yetkili onaylar, yanlış yüklenen evrakı yükleyen dışında bir yetkili ters kaydeder (YOL-D117). Banka hesabı kolonlarına (collectionBankAccountCode, ownBankAccountCode) hesabın sistemdeki kısa kodu yazılır (YOL-D118, SINAN-CEVAP 7657376509); kod alanı sisteme eklenene kadar hesabın sistemdeki adı yazılır. Hesap önce tanımlanıp onaylanmış olmalıdır. YÜKLEME SIRASI: önce Cek_Senet, sonra Acik_Alacak yüklenir; ters sırada KarsiliksizEvrak satırı evraka bağlanmaz, evrak tam riskte kalır ve mutabakatta uyarı olarak görünür (SINAN-CEVAP 7657376509). Banka/kasa hesabı, bakiye ve kredi tek tek, onaylı girilir. Cari açılış bakiyesi tek tutar olarak girilmez.",
       "• Banka_Kasa_Hesaplari sekmesi CSV'ye çevrilmez: hesaplar sistemde tek tek tanımlanır (bu sekmede tek sistem kolonu currencyCode'dur)."])

print("ok")
