"""S-3 Mikro hesap eşleme şablonu (boş + SENTETIK). Backend: AccountPlanMirrorV1 (kod/ad), AccountingPostingAccountMappingV1
(purpose/key/selectors), ApprovedAccountingSourcePackageV1. Gider 7/A, masraf merkezi, leasing 302/402, 159/340 backend'de yok."""
import sys
from openpyxl import Workbook
from openpyxl.comments import Comment
from common import *

OUTDIR = sys.argv[1]
TDZ = {"100": "Kasa", "101": "Alınan Çekler", "102": "Bankalar", "103": "Verilen Çekler ve Ödeme Emirleri (-)", "120": "Alıcılar",
       "121": "Alacak Senetleri", "136": "Diğer Çeşitli Alacaklar", "150": "İlk Madde ve Malzeme", "151": "Yarı Mamuller - Üretim",
       "152": "Mamuller", "153": "Ticari Mallar", "157": "Diğer Stoklar", "159": "Verilen Sipariş Avansları", "191": "İndirilecek KDV",
       "300": "Banka Kredileri", "301": "Finansal Kiralama İşlemlerinden Borçlar", "302": "Ertelenmiş Finansal Kiralama Borçlanma Maliyetleri (-)",
       "320": "Satıcılar", "321": "Borç Senetleri", "336": "Diğer Çeşitli Borçlar", "340": "Alınan Sipariş Avansları",
       "360": "Ödenecek Vergi ve Fonlar", "391": "Hesaplanan KDV", "400": "Banka Kredileri (uzun vadeli)",
       "401": "Finansal Kiralama İşlemlerinden Borçlar (uzun vadeli)", "402": "Ertelenmiş Finansal Kiralama Borçlanma Maliyetleri (-) (uzun vadeli)",
       "600": "Yurt İçi Satışlar", "601": "Yurt Dışı Satışlar", "602": "Diğer Gelirler", "620": "Satılan Mamuller Maliyeti",
       "621": "Satılan Ticari Mallar Maliyeti", "730": "Genel Üretim Giderleri", "760": "Pazarlama Satış ve Dağıtım Giderleri",
       "770": "Genel Yönetim Giderleri", "780": "Finansman Giderleri"}
KEYS = {"sales-invoice": ["receivable", "revenue", "vat-output", "withholding-receivable"],
        "purchase-invoice": ["payable", "inventory", "vat-input", "withholding-payable", "expense"],
        "cost-of-goods-sold": ["trade-goods", "manufactured"]}
VAT = ["20", "10", "1", "0"]
# purpose, key, itemType, linePurpose, isExport, vat, ana hesap, açıklama
MAP = [("sales-invoice", "receivable", "", "", "", "", "120", "Bütün müşteri faturaları (cari bazında ayrım Mikro satış kodundan, KIM-D92)"),
       ("sales-invoice", "revenue", "Steel", "", "", "", "600", "Yurt içi çelik satışı"),
       ("sales-invoice", "revenue", "Service", "", "", "", "600", "Fason/hizmet satışı"),
       ("sales-invoice", "revenue", "Scrap", "", "", "", "602", "Hurda satışı"),
       ("sales-invoice", "revenue", "", "", "true", "", "601", "İhracat — sistem ihracat bilgisini henüz göndermiyor; satır şimdilik eşleşmez"),
       *[("sales-invoice", "vat-output", "", "", "", v, "391", f"Hesaplanan KDV %{v}") for v in VAT],
       ("sales-invoice", "withholding-receivable", "", "", "", "", "", "Satışta tevkifat karşı hesabı: karar bekliyor (NEEDS-SINAN, backend README)"),
       ("purchase-invoice", "payable", "", "", "", "", "320", "Bütün tedarikçi faturaları"),
       ("purchase-invoice", "inventory", "", "production-input", "", "", "150", "Üretimde kullanılacak alım → 150 (Sinan, 6 Aralık 2026; karar kaydı bekliyor)"),
       ("purchase-invoice", "inventory", "", "resale", "", "", "153", "Aynen satılacak alım → 153 (Sinan, 6 Aralık 2026; karar kaydı bekliyor)"),
       ("purchase-invoice", "inventory", "Scrap", "", "", "", "157", "Hurda alımı → 157 Diğer Stoklar (uygulama ayrıntısı, mali müşavir teyit eder)"),
       ("purchase-invoice", "expense", "", "service", "", "", "770", "Hizmet gideri — bugün tek hesap; 7/A bölüm ayrımı backend'e eklenince Gider_7A sekmesi kullanılır"),
       ("purchase-invoice", "expense", "", "expense", "", "", "770", "Gider — bugün tek hesap; 7/A bölüm ayrımı backend'e eklenince Gider_7A sekmesi kullanılır"),
       *[("purchase-invoice", "vat-input", "", "", "", v, "191", f"İndirilecek KDV %{v}") for v in VAT],
       ("purchase-invoice", "withholding-payable", "", "", "", "", "360", "Alışta KDV tevkifatı → 360 Ödenecek Vergi ve Fonlar"),
       ("cost-of-goods-sold", "trade-goods", "", "", "", "", "621", "Ticari mal SMM (sistem varsayılanı 621)"),
       ("cost-of-goods-sold", "manufactured", "", "", "", "", "620", "Mamul SMM (sistem varsayılanı 620)")]
GIDER = [("ELEKTRIK", "Elektrik"), ("DOGALGAZ", "Doğalgaz"), ("SU", "Su"), ("AKARYAKIT", "Akaryakıt"), ("NAKLIYE-ALIS", "Nakliye (alış)"),
         ("NAKLIYE-SATIS", "Nakliye (satış)"), ("KIRA", "Kira"), ("BAKIM-ONARIM", "Bakım-onarım"), ("YEDEK-PARCA-SARF", "Yedek parça / sarf"),
         ("IS-GUVENLIGI", "İş güvenliği malzemesi"), ("KIRTASIYE", "Kırtasiye"), ("TELEFON-INTERNET", "Telefon / internet"),
         ("YAZILIM-LISANS", "Yazılım / lisans"), ("SIGORTA", "Sigorta"), ("DANISMANLIK", "Danışmanlık / müşavirlik"), ("TEMSIL", "Temsil-ağırlama"),
         ("YEMEK", "Yemek"), ("PERSONEL-SERVIS", "Personel servis"), ("VERGI-RESIM-HARC", "Vergi-resim-harç"), ("REKLAM", "Reklam")]
BOLUM = [("Üretim", "730"), ("Bakım", "730"), ("Depo", "730"), ("Satış", "760"), ("Satınalma", "770"), ("Finans/Muhasebe", "770"), ("Yönetim", "770")]
LEASING = [("credit.component.vat", "Leasing taksit KDV'si (fatura tarihinde)", "191"), ("credit.component.principal", "Anapara — kısa vadeli", "301"),
           ("—", "Anapara — uzun vadeli (backend'de ayrı slot yok)", "401"), ("—", "Ertelenmiş faiz — kısa vadeli (backend'de slot yok)", "302"),
           ("—", "Ertelenmiş faiz — uzun vadeli (backend'de slot yok)", "402"), ("credit.component.interest", "Leasing faiz gideri", "780"),
           ("credit.bank", "Ödemenin yapıldığı banka hesabı", "102")]
OTHER = [("Müşteriden alınan sipariş avansı", "340", "Sinan, 6 Aralık 2026; karar kaydı bekliyor; backend'de slot yok"), ("Tedarikçiye verilen sipariş avansı", "159", "Sinan, 6 Aralık 2026; karar kaydı bekliyor; backend'de slot yok"),
         ("Kasa (her kasa hesabı ayrı alt hesap)", "100", "Finans hesap tanımlarıyla eşleşir"), ("Bankalar (her banka hesabı ayrı alt hesap)", "102", "Finans hesap tanımlarıyla eşleşir"),
         ("Alınan çekler (portföy)", "101", ""), ("Verilen çekler", "103", ""), ("Alacak senetleri", "121", ""), ("Borç senetleri", "321", ""),
         ("Banka kredileri kısa vade", "300", ""), ("Banka kredileri uzun vade", "400", ""), ("Diğer çeşitli alacaklar", "136", "KAPANIS S-3"),
         ("Diğer çeşitli borçlar", "336", "KAPANIS S-3"), ("Yarı mamul (Mikro'da kalır)", "151", "ERP'de slot yok"), ("Mamul (Mikro'da kalır)", "152", "ERP'de slot yok")]

SYN = {}  # SENTETIK sub-accounts: ana -> list of (code, name)
def syn_code(ana, suffix, name):
    code = f"{ana}.{suffix}"
    SYN.setdefault(ana, []).append((code, name))
    return code


def build(path, synthetic):
    SYN.clear()
    wb = Workbook()
    nsh = wb.active; nsh.title = "Nasil_Doldurulur"
    # Hesaplar
    h = wb.create_sheet("Hesaplar")
    hc = [("accountCode *", 18, "req"), ("accountName *", 46, "req"), ("Ana hesap (bilgi)", 10, "calc"), ("accountId (ERP doldurur)", 38, "calc"), ("Not", 30, "opt"), ("Kontrol (formül)", 50, "calc")]
    header(h, 1, hc)
    NH = 600
    style_body(h, 2, NH + 1, hc)
    rows = []
    if synthetic:
        for ana, nm in TDZ.items():
            rows.append((ana, nm.upper(), ana, "SENTETIK ana hesap"))
        add = lambda ana, suf, nm: rows.append((syn_code(ana, suf, nm), nm, ana, "SENTETIK alt hesap"))
        add("120", "01", "SENTETIK ALICILAR TL"); add("120", "02", "SENTETIK ALICILAR DÖVİZ")
        add("320", "01", "SENTETIK SATICILAR TL"); add("320", "02", "SENTETIK SATICILAR DÖVİZ")
        add("600", "01", "SENTETIK YURT İÇİ ÇELİK SATIŞLARI"); add("600", "02", "SENTETIK FASON/HİZMET SATIŞLARI")
        add("601", "01", "SENTETIK İHRACAT SATIŞLARI"); add("602", "01", "SENTETIK HURDA SATIŞLARI")
        for i, v in enumerate(VAT, start=1):
            add("391", f"{i:02d}", f"SENTETIK HESAPLANAN KDV %{v}"); add("191", f"{i:02d}", f"SENTETIK İNDİRİLECEK KDV %{v}")
        add("150", "01", "SENTETIK HAMMADDE ÇELİK"); add("153", "01", "SENTETIK TİCARİ MAL ÇELİK"); add("157", "01", "SENTETIK HURDA STOKU")
        add("360", "01", "SENTETIK KDV TEVKİFATI"); add("621", "01", "SENTETIK SATILAN TİCARİ MAL MALİYETİ"); add("620", "01", "SENTETIK SATILAN MAMUL MALİYETİ")
        for ana in ("730", "760", "770"):
            for i, (gc, gn) in enumerate(GIDER, start=1):
                add(ana, f"{i:02d}", f"SENTETIK {gn.upper()}")
        add("340", "01", "SENTETIK ALINAN SİPARİŞ AVANSLARI"); add("159", "01", "SENTETIK VERİLEN SİPARİŞ AVANSLARI")
        add("100", "01", "SENTETIK KASA OSMANİYE TL")
        for i, b in enumerate(["BNK-SNTA-TL-01", "BNK-SNTA-USD-01", "BNK-SNTB-TL-01", "BNK-SNTB-EUR-01"], start=1):
            add("102", f"{i:02d}", f"SENTETIK {b}")
        add("101", "01", "SENTETIK PORTFÖYDEKİ ÇEKLER"); add("103", "01", "SENTETIK VERİLEN ÇEKLER")
        add("300", "01", "SENTETIK BANKA KREDİSİ TL"); add("300", "02", "SENTETIK BANKA KREDİSİ USD")
        add("301", "01", "SENTETIK LEASING BORCU KV"); add("401", "01", "SENTETIK LEASING BORCU UV"); add("302", "01", "SENTETIK ERT. LEASING FAİZİ KV")
        add("402", "01", "SENTETIK ERT. LEASING FAİZİ UV"); add("780", "01", "SENTETIK LEASING FAİZ GİDERİ"); add("780", "02", "SENTETIK KREDİ FAİZ GİDERİ")
        add("136", "01", "SENTETIK DİĞER ÇEŞİTLİ ALACAKLAR"); add("336", "01", "SENTETIK DİĞER ÇEŞİTLİ BORÇLAR")
    for i, (c, n_, a, note) in enumerate(rows, start=2):
        h[f"A{i}"], h[f"B{i}"], h[f"C{i}"], h[f"E{i}"] = c, n_, a, note
    for r in range(2, NH + 2):
        h[f"A{r}"].number_format = "@"
        if not synthetic or r >= 2 + len(rows):
            h[f"C{r}"] = f'=IF(A{r}="","",IFERROR(LEFT(A{r},FIND(".",A{r})-1),A{r}))'
        h[f"F{r}"] = (f'=IF(AND(A{r}="",B{r}=""),"",IF(A{r}="","accountCode zorunlu; ","")&IF(B{r}="","accountName zorunlu; ","")'
                      f'&IF(AND(A{r}<>"",TRIM(A{r})<>A{r}),"kodda baş/son boşluk olamaz; ","")'
                      f'&IF(AND(A{r}<>"",COUNTIF($A$2:$A${NH + 1},A{r})>1),"kod tekrar ediyor (duplicate_account); ",""))')
    flag_cf(h, f"F2:F{NH + 1}", "F2")
    # Fatura_Esleme
    f = wb.create_sheet("Fatura_Esleme")
    fc = [("Purpose *", 18, "req"), ("MappingKey *", 22, "req"), ("ItemType", 10, "opt"), ("LinePurpose", 16, "opt"), ("IsExport", 9, "opt"),
          ("VatRateCode", 10, "opt"), ("Ana hesap önerisi", 10, "calc"), ("accountCode *\n(Hesaplar'dan alt hesap)", 18, "req"), ("Açıklama", 60, "calc"), ("Kontrol (formül)", 60, "calc")]
    header(f, 1, fc)
    NF = 300
    style_body(f, 2, NF + 1, fc)
    def syn_acc(ana, hint, exact_end=False):
        if not ana:
            return ""
        for c, n_ in SYN.get(ana, []):
            if (n_.endswith(hint) if exact_end else hint in n_):
                return c
        raise ValueError(f"SENTETIK hesap bulunamadı: {ana} {hint}")
    for i, (p, k, it, lp, ex, vat, ana, desc) in enumerate(MAP, start=2):
        for col, v in zip("ABCDEFGI", [p, k, it, lp, ex, vat, ana, desc]):
            if v != "": f[f"{col}{i}"] = v
        if synthetic and ana:
            hint = {"Steel": "ÇELİK", "Service": "FASON", "Scrap": "HURDA"}.get(it, "")
            if k == "expense": hint = "DANI" if lp == "service" else "KIRTAS"
            if ana == "120" or ana == "320": hint = "TL"
            if ana in ("601", "157", "360", "620", "621", "150", "153"): hint = ""
            f[f"H{i}"] = syn_acc(ana, f"%{vat}", exact_end=True) if vat else syn_acc(ana, hint)
    for r in range(2, NF + 2):
        f[f"F{r}"].number_format = "@"; f[f"H{r}"].number_format = "@"
        A, B, C, D, E, F_, H = (f"{c}{r}" for c in "ABCDEFH")
        keyok = "OR(" + ",".join(f'AND({A}="{p}",OR(' + ",".join(f'{B}="{k}"' for k in ks) + "))" for p, ks in KEYS.items()) + ")"
        sel = lambda c: f'IF({c}="","",IF(OR(LEN({c})>64,ISNUMBER(FIND(" ",{c}))),"{c[0]}: seçici en çok 64 karakter, boşluksuz; ",""))'
        checks = [f'IF(OR({A}="sales-invoice",{A}="purchase-invoice",{A}="cost-of-goods-sold"),"","Purpose geçersiz (purpose_unknown); ")',
                  f'IF({keyok},"","MappingKey bu Purpose için geçersiz (key_unknown); ")',
                  f'IF(AND({C}<>"",{C}<>"Steel",{C}<>"Scrap",{C}<>"Service",{C}<>"Expense"),"ItemType Steel/Scrap/Service/Expense; ","")',
                  f'IF(AND({D}<>"",{D}<>"production-input",{D}<>"resale",{D}<>"service",{D}<>"expense"),"LinePurpose production-input/resale/service/expense; ","")',
                  f'IF(AND({F_}<>"",{B}<>"vat-output",{B}<>"vat-input"),"VatRateCode yalnız KDV satırında; ","")',
                  f'IF(AND(OR({B}="vat-output",{B}="vat-input"),{F_}<>"",ISERROR(MATCH({F_},{{"20","10","1","0"}},0))),"VatRateCode 20/10/1/0 (metin); ","")',
                  f'IF(AND({A}="cost-of-goods-sold",COUNTA({C},{D},{E},{F_})>0),"SMM satırında seçici olmaz; ","")',
                  f'IF(AND({E}<>"",{E}<>"true",{E}<>"false"),"IsExport true/false; ","")',
                  f'IF(AND({A}<>"",COUNTIFS($A$2:$A${NF + 1},{A},$B$2:$B${NF + 1},{B},$C$2:$C${NF + 1},{C}&"",$D$2:$D${NF + 1},{D}&"",$E$2:$E${NF + 1},{E}&"",$F$2:$F${NF + 1},{F_}&"")>1),"Aynı Purpose/Key/seçici tekrar ediyor (duplicate_row); ","")',
                  f'IF({H}="",IF(G{r}="","Uyarı: hesap karar bekliyor; ","accountCode zorunlu; "),IF(COUNTIF(Hesaplar!$A$2:$A${NH + 1},{H})=0,"accountCode Hesaplar sekmesinde yok (account_unknown); ",""))',
                  f'IF(AND({H}<>"",G{r}<>"",LEFT({H},LEN(G{r}))<>G{r}),"Uyarı: hesap önerilen ana hesabın altında değil; ","")']
        f[f"J{r}"] = f'=IF(AND({A}="",{B}=""),"",' + "&".join(checks) + ")"
    list_dv(f, f"A2:A{NF + 1}", '"sales-invoice,purchase-invoice,cost-of-goods-sold"')
    list_dv(f, f"B2:B{NF + 1}", '"receivable,revenue,vat-output,withholding-receivable,payable,inventory,vat-input,withholding-payable,expense,trade-goods,manufactured"')
    list_dv(f, f"C2:C{NF + 1}", '"Steel,Scrap,Service,Expense"'); list_dv(f, f"D2:D{NF + 1}", '"production-input,resale,service,expense"')
    list_dv(f, f"E2:E{NF + 1}", '"true,false"'); list_dv(f, f"F2:F{NF + 1}", '"20,10,1,0"')
    f.conditional_formatting.add(f"J2:J{NF + 1}", FormulaRule(formula=['AND(LEN(J2)>0,ISERROR(SEARCH("Uyarı",J2)))'], fill=RED_FILL))
    f.conditional_formatting.add(f"J2:J{NF + 1}", FormulaRule(formula=['ISNUMBER(SEARCH("Uyarı",J2))'], fill=ORANGE_FILL))
    # Gider_Kalemleri + Gider_7A
    g = wb.create_sheet("Gider_Kalemleri")
    gc_ = [("Kod * (≤32, A-Z 0-9 . _ -)", 22, "req"), ("Ad *", 30, "req"), ("Not", 30, "opt"), ("Kontrol", 40, "calc")]
    header(g, 1, gc_); style_body(g, 2, 101, gc_)
    for i, (c, n_) in enumerate(GIDER, start=2):
        g[f"A{i}"], g[f"B{i}"] = c, n_
    for r in range(2, 102):
        g[f"D{r}"] = (f'=IF(AND(A{r}="",B{r}=""),"",IF(OR(A{r}="",B{r}=""),"kod ve ad zorunlu; ","")&IF(LEN(A{r})>32,"kod en çok 32; ","")'
                      f'&IF(EXACT(A{r},UPPER(A{r})),"","kod büyük harf olmalı; ")&IF(COUNTIF($A$2:$A$101,A{r})>1,"kod tekrar ediyor; ",""))')
    flag_cf(g, "D2:D101", "D2")
    a7 = wb.create_sheet("Gider_7A")
    hdr7 = [("Gider kalemi kodu", 20, "calc"), ("Gider kalemi", 26, "calc")] + [(f"{b} → {a} alt hesabı", 16, "opt") for b, a in BOLUM] + [("Kontrol", 50, "calc")]
    header(a7, 1, hdr7); style_body(a7, 2, 101, hdr7)
    for i, (c, n_) in enumerate(GIDER, start=2):
        a7[f"A{i}"] = f"=Gider_Kalemleri!A{i}"; a7[f"B{i}"] = f"=Gider_Kalemleri!B{i}"
        if synthetic:
            for j, (b, ana) in enumerate(BOLUM):
                if c == "NAKLIYE-SATIS" and ana != "760":
                    continue
                if c == "NAKLIYE-ALIS" and ana == "760":
                    continue
                a7.cell(i, 3 + j, f"{ana}.{GIDER.index((c, n_)) + 1:02d}")
    for i in range(2, 102):
        a7[f"A{i}"] = f'=IF(Gider_Kalemleri!A{i}="","",Gider_Kalemleri!A{i})'; a7[f"B{i}"] = f'=IF(Gider_Kalemleri!B{i}="","",Gider_Kalemleri!B{i})'
        parts = []
        for j, (b, ana) in enumerate(BOLUM):
            cl = f"{get_column_letter(3 + j)}{i}"
            parts.append(f'IF({cl}="","",IF(COUNTIF(Hesaplar!$A$2:$A${NH + 1},{cl})=0,"{b}: hesap Hesaplar\'da yok; ",IF(LEFT({cl},3)<>"{ana}","{b}: {ana} altında olmalı; ","")))')
        a7[f"{get_column_letter(3 + len(BOLUM))}{i}"] = f'=IF(A{i}="","",' + "&".join(parts) + ")"
    flag_cf(a7, f"{get_column_letter(3 + len(BOLUM))}2:{get_column_letter(3 + len(BOLUM))}101", f"{get_column_letter(3 + len(BOLUM))}2")
    # Leasing + Diger
    le = wb.create_sheet("Leasing")
    lc = [("Sistem anahtarı", 26, "calc"), ("Kalem", 46, "calc"), ("Ana hesap (FNS-D141)", 12, "calc"), ("Alt hesap kodu *", 18, "req"), ("Not", 40, "opt")]
    header(le, 1, lc); style_body(le, 2, 1 + len(LEASING), lc)
    for i, (k, n_, a) in enumerate(LEASING, start=2):
        le[f"A{i}"], le[f"B{i}"], le[f"C{i}"] = k, n_, a
        if synthetic:
            le[f"D{i}"] = SYN[a][0][0] if a != "780" else "780.01"
    le.cell(3 + len(LEASING), 1, "FNS-D141: KDV fatura tarihinde 191'e; anapara 301/401'i azaltır; faiz 780'e (ertelenmiş faiz 302/402 ile); dövizli leasing kur farkı ay sonunda Mikro'da değerlenir. Backend'de uzun/kısa vade ve 302/402 için ayrı yer yok (ana oturuma iletildi).").font = BASE
    dg = wb.create_sheet("Diger_Hesaplar")
    dc = [("Kalem", 46, "calc"), ("Ana hesap", 10, "calc"), ("Alt hesap kodu(ları)", 30, "opt"), ("Not", 46, "calc")]
    header(dg, 1, dc); style_body(dg, 2, 1 + len(OTHER), dc)
    for i, (n_, a, note) in enumerate(OTHER, start=2):
        dg[f"A{i}"], dg[f"B{i}"], dg[f"D{i}"] = n_, a, note
        if synthetic and a in SYN:
            dg[f"C{i}"] = ", ".join(c for c, _ in SYN[a])
    # Onay
    on = wb.create_sheet("Onay")
    for i, (k, v) in enumerate([("Şirket", "GDC"), ("Hazırlayan (rol)", "Muhasebe Uzmanı (MUH)"), ("Etkinleştiren (rol)", "Muhasebe Müdürü (MUHM) — hazırlayan etkinleştiremez"),
                                ("Mali müşavir onayı (ad, tarih)", "SENTETIK Mali Müşavir — 2026-11-30" if synthetic else ""), ("Geçerlilik başlangıcı (EffectiveFrom)", "2026-11-30" if synthetic else ""),
                                ("Not", "FNS-D140: eşleme tablosunu muhasebe ve mali müşavir onaylar. Sistemde izinler (accounting.posting-mappings.prepare/activate) ilk atama paketinde önerilir; grant Sinan onayıyla.")], start=1):
        on.cell(i, 1, k).font = BOLD; on.cell(i, 2, v).font = BASE
    on.column_dimensions["A"].width = 36; on.column_dimensions["B"].width = 100
    text_sheet(nsh, "S-3 Mikro Hesap Eşleme Şablonu (GDC)" + (" — SENTETIK örnek" if synthetic else ""), [
        ("SENTETIK: bu dosyadaki hesap kodları ve adları uydurmadır; deneme içindir. " if synthetic else "") +
        "Bu dosya ERP'nin hesap planı yansısının ve fatura/SMM hesap eşlemesinin kaynağıdır (S-3; FNS-D140, FNS-D141). Resmî defter Mikro'da kalır (YOL-D3); ERP muhasebe fişini Mikro'ya aktarılacak biçimde hazırlar (FNS-D138).",
        "GİZLİLİK: Dolu dosya şirketin hesap planını içerir; GitHub'a konmaz (SENTETIK örnek hariç).", "",
        "## Sinan cevapları (6 Aralık 2026; karar kaydı bekliyor)",
        "• Hesap planı: GDC'nin Mikro'daki mevcut planı aynen (BT dökümünden kod + ad). Üç şirket aynı Tekdüzen ana planı, şirkete özel alt hesaplarla kullanır (FNS-D140).",
        "• Stok: üretimde kullanılacak alım 150, aynen satılacak alım 153; mamul (152) ve yarı mamul (151) Mikro'da kalır. SMM: ticari mal 621, mamul 620.",
        "• Gelir: yurt içi çelik ve fason/hizmet 600, hurda 602, ihracat 601. KDV: her oran (%20, %10, %1, %0) için 391 ve 191 altında ayrı alt hesap.",
        "• Gider (7/A): ana hesap masraf merkezi bölümünden (Üretim/Bakım/Depo 730, Satış 760, Satınalma/Finans-Muhasebe/Yönetim 770), alt hesap gider kaleminden. Başlangıç gider kalemi listesi 20 kalem; mali müşavir ekler/çıkarır.",
        "• Avans: alınan sipariş avansı 340, verilen 159. Leasing: FNS-D141.",
        "• Hazırlayan Muhasebe Uzmanı, etkinleştiren Muhasebe Müdürü; mali müşavir sistem dışında onaylar.", "",
        "## Sekmeler ve sistem kuralları",
        "• Hesaplar → sistemin hesap planı dosyası (accountCode, accountName). Kod boş olamaz, baş/son boşluk olmaz, tekrar edemez; seviye/biçim kuralı yoktur.",
        "• Fatura_Esleme → sistemin hesap eşleme satırları: Purpose (sales-invoice, purchase-invoice, cost-of-goods-sold), MappingKey, seçiciler (ItemType: Steel/Scrap/Service/Expense; LinePurpose: production-input/resale/service/expense; IsExport; VatRateCode yalnız KDV satırında, oran metin olarak). Boş seçici her şeyi kapsar; en çok seçicisi tutan satır kazanır; eşit tutan iki satır 'belirsiz' olur. SMM satırında seçici olmaz. En çok 1000 satır.",
        "• Gider_Kalemleri → Ayarlar'daki gider türleri listesi (kod ≤ 32, A-Z 0-9 . _ -). Gider_7A → kalem × bölüm alt hesap tablosu (FNS-D140/D145; backend'de henüz kullanılmaz, karar verisi olarak hazırlanır).",
        "• Leasing ve Diger_Hesaplar → backend'de kısmen olan veya henüz olmayan eşlemeler (302/402, 159/340, 151/152, banka/kasa alt hesapları); karar verisi olarak hazırlanır.",
        "• Kırmızı = hata, turuncu = uyarı/karar bekliyor.", "",
        "## Açık noktalar",
        "• Satışta tevkifat karşı hesabı (withholding-receivable): karar bekliyor (NEEDS-SINAN). • İhracat bilgisi sistemden henüz gelmiyor; 601 satırı şimdilik eşleşmez. • Mikro içe aktarım dosya biçimi ve Mikro sürümü BT'den bekleniyor (FNS-D138, Q-MIKRO).",
        "## Uygulama ayrıntıları (geri alınabilir)",
        "• Hurda alımı 157 Diğer Stoklar önerisi; mali müşavir teyit eder. • Bugün sistemde hizmet/gider alımı tek 'expense' satırına gider; 770 öneri olarak yazıldı, 7/A bölüm ayrımı backend'e eklenince Gider_7A kullanılır.",
    ])
    wb._sheets = [nsh, h, f, g, a7, le, dg, on]
    wb.active = 1
    wb.save(path)


build(f"{OUTDIR}/S-3_mikro_hesap_esleme_GDC_v1.xlsx", False)
build(f"{OUTDIR}/SENTETIK_S-3_mikro_hesap_esleme_GDC.xlsx", True)
print("ok")
